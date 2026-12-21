namespace FinestSteelCalculator.Core.Models;

/// <summary>
/// Klient/ettevõte, kellele kalkulatsioon tehakse. Salvestatakse clients.json-i; kasutatakse
/// Kalkulatsiooni lehe "Klient" valikus ja Monitor-ekspordi (Table p. 1) veerus H.
/// </summary>
public class ClientConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
}
