using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>One monotonic budget is carried through document analysis and all OCR passes.</summary>
public sealed class DocumentDeadline
{
    private readonly long started;
    private readonly TimeSpan timeout;
    public TimeProvider Clock { get; }
    public DocumentDeadline(TimeProvider clock,TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if(timeout<TimeSpan.Zero)throw new ArgumentOutOfRangeException(nameof(timeout));
        Clock=clock;this.timeout=timeout;started=clock.GetTimestamp();
    }
    public TimeSpan Remaining => TimeSpan.FromTicks(Math.Max(0,(timeout-Clock.GetElapsedTime(started)).Ticks));
}

public sealed record DocumentProcessLimits(TimeSpan Timeout,long MemoryBytes,int MaxStdoutBytes,int MaxStderrBytes);
public sealed record DocumentProcessResult(int? ExitCode,string Stdout,string Stderr)
{
    public bool TimedOut { get; init; }
    public bool Cancelled { get; init; }
    public bool OutputLimitExceeded { get; init; }
    public bool InvalidUtf8 { get; init; }
    public string? Error { get; init; }
    public bool Success => ExitCode==0&&!TimedOut&&!Cancelled&&!OutputLimitExceeded&&!InvalidUtf8&&Error==null;
}

/// <summary>Windows children start suspended, join the bounded job, then execute.
/// Closing the job kills all descendants; stdout/stderr are byte-bounded before strict UTF-8 decoding.</summary>
public class DocumentProcessRunner
{
    private readonly SemaphoreSlim serial=new(1,1);
    public virtual async Task<DocumentProcessResult> RunAsync(ProcessStartInfo start,DocumentProcessLimits limits,DocumentDeadline deadline,CancellationToken ct)
    {
        if(ct.IsCancellationRequested)return new(null,"",""){Cancelled=true};
        TimeSpan duration=deadline.Remaining<limits.Timeout?deadline.Remaining:limits.Timeout;
        if(duration<=TimeSpan.Zero)return new(null,"",""){TimedOut=true};
        if(!Path.IsPathFullyQualified(start.FileName)||start.Arguments.Length!=0||limits.MemoryBytes<=0||limits.MaxStdoutBytes<0||limits.MaxStderrBytes<0)
            return new(null,"",""){Error="Invalid bounded process configuration"};
        using var budget=new CancellationTokenSource(duration,deadline.Clock);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct,budget.Token);
        bool entered=false,overflow=false;
        SafeFileHandle? job=null;
        try
        {
            await serial.WaitAsync(stop.Token).ConfigureAwait(false);entered=true;
            if(deadline.Remaining<=TimeSpan.Zero)return new(null,"",""){TimedOut=true};
            job=Native.CreateJobObject(IntPtr.Zero,null);
            if(job.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
            var info=new Native.ExtendedLimits { Basic=new Native.BasicLimits { LimitFlags=0x2000|0x100|0x200|0x400 }, ProcessMemoryLimit=(UIntPtr)limits.MemoryBytes,JobMemoryLimit=(UIntPtr)limits.MemoryBytes };
            if(!Native.SetInformationJobObject(job,9,ref info,(uint)Marshal.SizeOf<Native.ExtendedLimits>()))throw new Win32Exception(Marshal.GetLastWin32Error());
            using var output=Native.Pipe();using var errors=Native.Pipe();
            using var input=Native.CreateFile("NUL",0x80000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
            // Child input is NUL; unlike pipe readers it must be explicitly inheritable.
            if(!Native.SetHandleInformation(input,1,1))throw new Win32Exception(Marshal.GetLastWin32Error());
            using var inherited=new Native.InheritedHandles(input,output.Write,errors.Write);
            var startup=new Native.StartupInfoEx { Startup=new Native.StartupInfo { Size=Marshal.SizeOf<Native.StartupInfoEx>(),Flags=0x100|1,StdInput=input.DangerousGetHandle(),StdOutput=output.Write.DangerousGetHandle(),StdError=errors.Write.DangerousGetHandle(),ShowWindow=0 }, Attributes=inherited.List };
            string environment=string.Join('\0',start.Environment.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Select(x=>x.Key+"="+x.Value))+"\0\0";
            IntPtr environmentPtr=Marshal.StringToHGlobalUni(environment);
            Native.ProcessInfo child=default;
            try
            {
                var command=new StringBuilder(Quote(start.FileName)+" "+string.Join(" ",start.ArgumentList.Select(Quote)));
                if(!Native.CreateProcess(start.FileName,command,IntPtr.Zero,IntPtr.Zero,true,0x4|0x400|0x80000|0x08000000,environmentPtr,
                    string.IsNullOrWhiteSpace(start.WorkingDirectory)?Path.GetDirectoryName(start.FileName):start.WorkingDirectory,ref startup,out child))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                // Nothing from the child has executed before job assignment, including any descendant creation.
                if(!Native.AssignProcessToJobObject(job,child.Process))throw new Win32Exception(Marshal.GetLastWin32Error());
                using var process=Process.GetProcessById((int)child.ProcessId);
                output.Write.Dispose();errors.Write.Dispose();
                using var captureStop=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                using var registration=stop.Token.Register(()=>{Native.TerminateJobObject(job,1);});
                Task<byte[]> readOut=Capture(output.Read,limits.MaxStdoutBytes),readErr=Capture(errors.Read,limits.MaxStderrBytes);
                if(Native.ResumeThread(child.Thread)==uint.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
                bool terminationFailed=false;
                try { await process.WaitForExitAsync(stop.Token).ConfigureAwait(false); }
                catch(OperationCanceledException)
                {
                    Native.TerminateJobObject(job,1);
                    try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);}
                    catch(TimeoutException){terminationFailed=true;}
                }
                // A successful direct child may still leave descendants holding pipe handles; terminate those too.
                Native.TerminateJobObject(job,1);
                captureStop.Cancel();
                byte[] outBytes=await readOut.ConfigureAwait(false),errBytes=await readErr.ConfigureAwait(false);
                var utf8=new UTF8Encoding(false,true);
                bool invalid=false;string outText="",errText="";
                try{outText=utf8.GetString(outBytes);errText=utf8.GetString(errBytes);}catch(DecoderFallbackException){invalid=true;}
                return new(terminationFailed?null:process.ExitCode,outText,errText){Cancelled=ct.IsCancellationRequested,TimedOut=budget.IsCancellationRequested||deadline.Remaining<=TimeSpan.Zero,OutputLimitExceeded=overflow,InvalidUtf8=invalid,Error=terminationFailed?"Child did not terminate within cleanup bound":null};
                async Task<byte[]> Capture(SafeFileHandle pipe,int max)
                {
                    using var captured=new MemoryStream();byte[] buffer=new byte[8192];
                    while(true)
                    {
                        if(stop.IsCancellationRequested)break;
                        // Anonymous pipes use synchronous handles. Peek before reading, with no
                        // competing reader, so a retained foreign writer cannot block a ReadAsync.
                        if(!Native.PeekNamedPipe(pipe,IntPtr.Zero,0,IntPtr.Zero,out uint available,IntPtr.Zero))
                        {int error=Marshal.GetLastWin32Error();if(error is 109 or 233)break;throw new Win32Exception(error);}
                        if(available==0)
                        {
                            if(captureStop.IsCancellationRequested)break;
                            // Cleanup cancellation wakes the poll, then the next peek drains
                            // any final bytes already written before the direct child's exit.
                            try{await Task.Delay(10,captureStop.Token).ConfigureAwait(false);}catch(OperationCanceledException){}
                            continue;
                        }
                        if(!Native.ReadFile(pipe,buffer,Math.Min((uint)buffer.Length,available),out uint received,IntPtr.Zero))
                        {int error=Marshal.GetLastWin32Error();if(error is 109 or 233)break;throw new Win32Exception(error);}
                        int read=(int)received;if(read==0)break;
                        int take=Math.Min(read,Math.Max(0,max-(int)captured.Length));
                        if(take>0)captured.Write(buffer,0,take);
                        if(take<read){overflow=true;Native.TerminateJobObject(job,1);break;}
                    }
                    return captured.ToArray();
                }
            }
            finally
            {
                Marshal.FreeHGlobal(environmentPtr);
                if(child.Process!=IntPtr.Zero){Native.TerminateJobObject(job,1);Native.TerminateProcess(child.Process,1);Native.CloseHandle(child.Process);}
                if(child.Thread!=IntPtr.Zero)Native.CloseHandle(child.Thread);
            }
        }
        catch(OperationCanceledException){return new(null,"",""){Cancelled=ct.IsCancellationRequested,TimedOut=!ct.IsCancellationRequested};}
        catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {return new(null,"",""){Error=ex.Message,Cancelled=ct.IsCancellationRequested,TimedOut=budget.IsCancellationRequested};}
        finally{job?.Dispose();if(entered)serial.Release();}
    }

    // CommandLineToArgvW / Microsoft CRT quoting; arguments never pass through a shell.
    private static string Quote(string value)
    {
        var result=new StringBuilder("\"");int slashes=0;
        foreach(char c in value)
        {
            if(c=='\\'){slashes++;continue;}
            result.Append('\\',c=='"'?slashes*2+1:slashes);result.Append(c);slashes=0;
        }
        result.Append('\\',slashes*2);return result.Append('"').ToString();
    }
    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]internal struct Security { internal int Length;internal IntPtr Descriptor;[MarshalAs(UnmanagedType.Bool)]internal bool Inherit; }
        [StructLayout(LayoutKind.Sequential)]internal struct BasicLimits { internal long ProcessTime,JobTime;internal uint LimitFlags;internal UIntPtr MinWorkingSet,MaxWorkingSet;internal uint ActiveProcessLimit;internal UIntPtr Affinity;internal uint PriorityClass,SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)]internal struct IoCounters { internal ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes; }
        [StructLayout(LayoutKind.Sequential)]internal struct ExtendedLimits { internal BasicLimits Basic;internal IoCounters Io;internal UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemory,PeakJobMemory; }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]internal struct StartupInfo { internal int Size;internal string? Reserved,Desktop,Title;internal int X,Y,XSize,YSize,XChars,YChars,Fill,Flags;internal short ShowWindow,Reserved2;internal IntPtr ReservedPointer,StdInput,StdOutput,StdError; }
        [StructLayout(LayoutKind.Sequential)]internal struct StartupInfoEx { internal StartupInfo Startup;internal IntPtr Attributes; }
        [StructLayout(LayoutKind.Sequential)]internal struct ProcessInfo { internal IntPtr Process,Thread;internal uint ProcessId,ThreadId; }
        internal sealed class PipeHandles(SafeFileHandle read,SafeFileHandle write):IDisposable
        {internal SafeFileHandle Read=read,Write=write;public void Dispose(){Read.Dispose();Write.Dispose();}}
        internal static PipeHandles Pipe()
        {
            var attributes=new Security { Length=Marshal.SizeOf<Security>(),Inherit=true };
            if(!CreatePipe(out var read,out var write,ref attributes,0))throw new Win32Exception(Marshal.GetLastWin32Error());
            if(!SetHandleInformation(read,1,0)){read.Dispose();write.Dispose();throw new Win32Exception(Marshal.GetLastWin32Error());}
            return new(read,write);
        }
        internal sealed class InheritedHandles:IDisposable
        {
            internal IntPtr List {get;private set;}
            private IntPtr values;
            private bool initialized;
            internal InheritedHandles(params SafeFileHandle[] handles)
            {
                UIntPtr bytes=UIntPtr.Zero;InitializeProcThreadAttributeList(IntPtr.Zero,1,0,ref bytes);
                try
                {
                    List=Marshal.AllocHGlobal(checked((int)bytes.ToUInt64()));
                    if(!InitializeProcThreadAttributeList(List,1,0,ref bytes))throw new Win32Exception(Marshal.GetLastWin32Error());
                    initialized=true;values=Marshal.AllocHGlobal(checked(handles.Length*IntPtr.Size));
                    for(int i=0;i<handles.Length;i++)Marshal.WriteIntPtr(values,i*IntPtr.Size,handles[i].DangerousGetHandle());
                    if(!UpdateProcThreadAttribute(List,0,(IntPtr)0x20002,values,(UIntPtr)(handles.Length*IntPtr.Size),IntPtr.Zero,IntPtr.Zero))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                catch{Dispose();throw;}
            }
            public void Dispose()
            {
                if(initialized){DeleteProcThreadAttributeList(List);initialized=false;}
                if(List!=IntPtr.Zero){Marshal.FreeHGlobal(List);List=IntPtr.Zero;}
                if(values!=IntPtr.Zero){Marshal.FreeHGlobal(values);values=IntPtr.Zero;}
            }
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]internal static extern SafeFileHandle CreateJobObject(IntPtr attr,string? name);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref ExtendedLimits limits,uint size);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool TerminateJobObject(SafeFileHandle job,uint code);
        [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool TerminateProcess(IntPtr process,uint code);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool CreatePipe(out SafeFileHandle read,out SafeFileHandle write,ref Security attributes,uint size);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool SetHandleInformation(SafeFileHandle handle,uint mask,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]internal static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref UIntPtr bytes);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool UpdateProcThreadAttribute(IntPtr list,uint flags,IntPtr attribute,IntPtr value,UIntPtr bytes,IntPtr previous,IntPtr returned);
        [DllImport("kernel32.dll")]internal static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool PeekNamedPipe(SafeFileHandle pipe,IntPtr buffer,uint size,IntPtr read,out uint available,IntPtr remaining);
        [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ReadFile(SafeFileHandle handle,byte[] buffer,uint size,out uint read,IntPtr overlapped);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool CreateProcess(string application,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,bool inherit,uint flags,IntPtr environment,string? directory,ref StartupInfoEx startup,out ProcessInfo process);
        [DllImport("kernel32.dll",SetLastError=true)]internal static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll")]internal static extern bool CloseHandle(IntPtr handle);
    }
}
