using System.Text;
namespace Calculaator.Server;

// Käsurealt esimese administraatori loomine või unustatud parooli taastamine (NAS/Docker, kus Windowsi paigaldajat pole):
//   docker compose run --rm -it server --create-admin admin
// Kasutaja salvestatakse otse shared.sqlite tabelisse users; olemasolev kasutaja muudetakse aktiivseks administraatoriks uue parooliga.
public static class AdminTool
{
    public static int Run(string[] args)
    {
        var dataDir = Environment.GetEnvironmentVariable("FS_SERVER_DATA") ?? Path.Combine(AppContext.BaseDirectory, "Data");
        var name = args.Length > 1 ? args[1].Trim() : Prompt("Administraatori kasutajanimi: ");
        var password = Secret("Parool (vähemalt 10 märki): ");
        if (Secret("Korda parooli: ") != password) { Console.Error.WriteLine("Paroolid ei kattu. Midagi ei muudetud."); return 1; }
        Directory.CreateDirectory(dataDir);
        var store = new UserStore(Path.Combine(dataDir, "shared.sqlite"));
        var existing = store.Get(name);
        try { store.Save(new UserUpdate(existing?.Username ?? name, "admin", true, password, existing?.Revision ?? 0)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException) { Console.Error.WriteLine(ex.Message); return 1; }
        Console.WriteLine(existing == null ? $"Administraator {name} loodud." : $"Kasutaja {existing.Username} on nüüd aktiivne administraator uue parooliga.");
        return 0;
    }
    static string Prompt(string text) { Console.Write(text); return (Console.ReadLine() ?? "").Trim(); }
    // Parooli ei kuvata terminalis; suunatud sisendiga (skript) loetakse tavalise reana.
    static string Secret(string text)
    {
        Console.Write(text);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; continue; }
            if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
        Console.WriteLine();
        return value.ToString();
    }
}
