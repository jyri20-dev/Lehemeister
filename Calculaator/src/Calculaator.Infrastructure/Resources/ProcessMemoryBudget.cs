using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using FinestSteelCalculator.Core.Services;
namespace FinestSteelCalculator.Infrastructure.Resources;

/// <summary>Windows committed-memory limit for this runtime and its inherited child processes, including the solver.</summary>
public sealed class ProcessMemoryBudget : IDisposable
{
    readonly SafeFileHandle _job;
    public long LimitBytes { get; }
    ProcessMemoryBudget(SafeFileHandle job,long bytes){_job=job;LimitBytes=bytes;}
    public static ProcessMemoryBudget AttachCurrent(int limitGb)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Programmi koondmälupiir nõuab Windowsi tööobjekti.");
        if(limitGb<=0)throw new ArgumentOutOfRangeException(nameof(limitGb),"0 tähendab fikseeritud piirita režiimi; sellele ei looda mälupiiriga tööobjekti.");
        long bytes=PerformanceSettings.AppMemoryLimitBytes(limitGb);
        var job=CreateJobObject(IntPtr.Zero,null);
        if(job.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error(),"Mälupiiri tööobjekti ei saanud luua.");
        try {
            var info=new ExtendedLimits { Basic=new BasicLimits { LimitFlags=0x200 }, JobMemoryLimit=(UIntPtr)(ulong)bytes };
            if(!SetInformationJobObject(job,9,ref info,(uint)Marshal.SizeOf<ExtendedLimits>()))throw new Win32Exception(Marshal.GetLastWin32Error(),"Programmi mälupiiri ei saanud seada.");
            using var self=Process.GetCurrentProcess();
            if(!AssignProcessToJobObject(job,self.Handle))throw new Win32Exception(Marshal.GetLastWin32Error(),"Programmi ei saanud mälupiiri alla panna. Kontrolli Windowsi olemasolevaid tööobjekti piiranguid.");
            return new(job,bytes);
        }catch{job.Dispose();throw;}
    }
    public static int ReadLimitGb(string configDir)
    {
        var path=Path.Combine(configDir,"settings.json");if(!File.Exists(path))return PerformanceSettings.AppMemoryGbDefault;
        using var document=JsonDocument.Parse(File.ReadAllText(path));
        if(!document.RootElement.TryGetProperty(PerformanceSettings.KeyAppMemoryGb,out var value))return PerformanceSettings.AppMemoryGbDefault;
        if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out var number))return PerformanceSettings.AppMemoryGbDefault;
        return Math.Clamp(number,PerformanceSettings.AppMemoryGbMin,PerformanceSettings.AppMemoryGbMax);
    }
    public void Dispose()=>_job.Dispose();
    [StructLayout(LayoutKind.Sequential)] struct BasicLimits { public long PerProcessUserTimeLimit,PerJobUserTimeLimit;public uint LimitFlags;public UIntPtr MinimumWorkingSetSize,MaximumWorkingSetSize;public uint ActiveProcessLimit;public UIntPtr Affinity;public uint PriorityClass,SchedulingClass; }
    [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount; }
    [StructLayout(LayoutKind.Sequential)] struct ExtendedLimits { public BasicLimits Basic;public IoCounters Io;public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed; }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool SetInformationJobObject(SafeFileHandle job,int infoClass,ref ExtendedLimits info,uint length);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
}
