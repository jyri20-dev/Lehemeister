namespace DxfSorter.Web.Services;

/// <summary>
/// Vigade logi NAS-is (kasutaja soov 15.12.2026): kui joonise avamine või töötlemine ebaõnnestub, saadetakse NAS-i kirje
/// (kasutaja, tööülesanne, faili nimi, veateade, üksikasjad). Joonist ennast ei saadeta. Sama loend mis Windowsi programmil.
/// </summary>
public static class ErrorLog
{
    public static void Report(string task, string context, string file, Exception error) =>
        Report(task, context, file, error?.Message ?? "", error?.ToString() ?? "");

    public static void Report(string task, string context, string file, string message, string details = "")
    {
        _ = Auth.ReportErrorAsync(new
        {
            source = "veeb",
            time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            computer = "",
            version = WebApp.Version,
            task,
            context,
            file = file ?? "",
            message = message ?? "",
            details = details ?? "",
            log = ""
        });
    }
}
