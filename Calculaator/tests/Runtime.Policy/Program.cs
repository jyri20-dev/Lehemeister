using System.Diagnostics;
using FinestSteelCalculator.Infrastructure.Resources;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;
const long Gb=1024L*1024*1024;
void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
if(args.Contains("--native-probe"))
{
    using var budget=ProcessMemoryBudget.AttachCurrent(1);
    var current=PackingSolverNestingService.MemoryBudget();
    Check(budget.LimitBytes==Gb && current.InJob && current.TotalBytes<=Gb,"Native current process is in an actual 1 GB job");
    return;
}
Check(new AppSettings().PerfAppMemoryLimitGb==0,"Default aggregate policy has no fixed 10 GB cap");
Check(PerformanceSettings.AppMemoryLimitBytes(10)==10*Gb,"10 GB byte conversion");
Check(PerformanceSettings.AppMemoryLimitBytes(0)==0,"Zero means no fixed cap");
var tight=PerformanceSettings.NestLimitsWithinBudget(new AppSettings(),64*Gb,40*Gb,8,9*Gb);
Check(tight.MemoryLimitBytes==9*Gb-256*PerformanceSettings.BytesPerMb,"Aggregate limit is a final ceiling, not halved as physical RAM");
Check(PerformanceSettings.NestLimitsWithinBudget(new AppSettings{PerfNestMemoryMode="percent",PerfNestMemoryPct=90},64*Gb,40*Gb,8,null).MemoryLimitBytes>50*Gb,"Resource profile can exceed the former 10 GB cap");
var temp=Path.Combine(Path.GetTempPath(),"CalculaatorRuntime-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
try{Check(ProcessMemoryBudget.ReadLimitGb(temp)==0,"Absent setting uses no fixed cap");
    File.WriteAllText(Path.Combine(temp,"settings.json"),"{\"perf_app_memory_limit_gb\":16}");Check(ProcessMemoryBudget.ReadLimitGb(temp)==16,"Explicit cap survives startup load");
    File.WriteAllText(Path.Combine(temp,"settings.json"),"{\"perf_app_memory_limit_gb\":null}");Check(ProcessMemoryBudget.ReadLimitGb(temp)==0,"Null setting uses default");
}finally{Directory.Delete(temp,true);}
if(OperatingSystem.IsWindows())
{
    // Probe in an isolated child, so the test runner's future tests are not memory-limited.
    var executable=Environment.ProcessPath!;var start=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
    if(Path.GetFileNameWithoutExtension(executable).Equals("dotnet",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(typeof(Program).Assembly.Location);
    start.ArgumentList.Add("--native-probe");using var child=Process.Start(start)!;
    // No console window for the child (CreateNoWindow), so its output is read here and shown in the log.
    var childOutput=child.StandardOutput.ReadToEndAsync();
    if(!child.WaitForExit(15000)){child.Kill(true);throw new Exception("Memory probe timed out");}Console.Write(childOutput.GetAwaiter().GetResult());Check(child.ExitCode==0,"Native Windows budget probe");
}
