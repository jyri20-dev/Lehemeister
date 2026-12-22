using FinestSteelCalculator.Infrastructure.Persistence;
using System.Diagnostics;
using System.IO;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Kus Tesseract asub: programmiga kaasas (ImportTools\Ocr, kui ehituses oli) või selle kasutaja paigaldus
/// (%LOCALAPPDATA%\Calculaator\ocr), mille teeb Setup-Ocr.ps1 esimese vajaduse korral.</summary>
public static class OcrRuntime
{
    private static string Version(string root)=>Path.Combine(root,"tesseract-5.5.3","win-x64");
    public static string Bundled=>Version(Path.Combine(WorkspacePaths.Assets,"ImportTools","Ocr"));
    public static string UserInstall=>Version(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Calculaator","ocr"));
    public static string Root=>File.Exists(Path.Combine(Bundled,"tesseract.exe"))?Bundled:UserInstall;
    public static string SetupScript=>Path.Combine(WorkspacePaths.Assets,"ImportTools","OcrSetup","Setup-Ocr.ps1");

    /// <summary>Laeb ja paigaldab tekstituvastuse. Administraatori õigusi ei ole vaja. Log = skripti väljund.</summary>
    public static async Task<(bool Ok,string Log)> InstallAsync()
    {
        if(!File.Exists(SetupScript))return (false,"Setup-Ocr.ps1: "+SetupScript);
        try
        {
            var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe"))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(string arg in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",SetupScript,"-Target",UserInstall})start.ArgumentList.Add(arg);
            // PowerShell 7 keskkonnamuutuja ajab Windows PowerShell 5.1 mooduliotsingu segi.
            start.Environment.Remove("PSModulePath");
            using var process=Process.Start(start)??throw new InvalidOperationException("powershell.exe");
            Task<string> output=process.StandardOutput.ReadToEndAsync(),errors=process.StandardError.ReadToEndAsync();
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(20));
            try{await process.WaitForExitAsync(limit.Token);}
            catch(OperationCanceledException){process.Kill(true);return (false,"Timeout");}
            string log=(await output)+Environment.NewLine+(await errors);
            return (process.ExitCode==0,log.Trim());
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException){return (false,ex.Message);}
    }
}
