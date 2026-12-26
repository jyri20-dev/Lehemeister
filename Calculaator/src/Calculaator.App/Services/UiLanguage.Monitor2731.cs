namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// Monitor ERP otseühendus: Seadete vahekaardi „Monitor ERP” (MonitorErpTab.xaml) ja Ekspordi menüü kirje staatilised tekstid inglise keeles.
/// UiLanguage leiab välja English27* peegeldusega; koodis kirjutatud tekstid tulevad L(et, en) / Tr kaudu.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2731Monitor = new(StringComparer.Ordinal)
    {
        ["Saada Monitori (pakkumine)…"] = "Send to Monitor (quote)…",
        ["Loob Monitoris pakkumise otse API kaudu (samad read mis Monitori XLSX-is). Ühendus: Seaded → Monitor ERP."] =
            "Creates a quote in Monitor directly through the API (the same rows as the Monitor XLSX). Connection: Settings → Monitor ERP.",
        ["Ekspordi menüü „Saada Monitori (pakkumine)…” loob Monitori pakkumise otse API kaudu – XLSX faili ei pea käsitsi importima. Monitori API kirjutamiseks on vaja Monitor ERP API (Full Access) litsentsi ja igale integratsiooni kasutajale API kasutajalitsentsi (küsi Monitori müügist, sales@monitor.se). Soovitatav on eraldi API kasutaja, kellel on õigused kliente ja artikleid vaadata, artikleid luua ning pakkumisi luua ja muuta."] =
            "The Export menu item „Send to Monitor (quote)…” creates the Monitor quote directly through the API – no XLSX file has to be imported by hand. Writing through the Monitor API needs the Monitor ERP API (Full Access) licence and an API user licence for every user of the integration (ask Monitor sales, sales@monitor.se). A separate API user is recommended, with rights to view customers and parts, create parts and create and modify quotes.",
        ["Ühendus"] = "Connection",
        ["Server"] = "Server",
        ["Monitori serveri nimi või IP-aadress, ilma https:// ja pordita."] = "Monitor server name or IP address, without https:// and the port.",
        ["Port"] = "Port",
        ["Monitori API port (vaikimisi 8001)."] = "Monitor API port (default 8001).",
        ["Keel"] = "Language",
        ["kahetäheline kood (en, sv, fi …) – Monitori vastuste ja veateadete keel"] = "two-letter code (en, sv, fi …) – language of Monitor responses and error messages",
        ["Ettevõtte number"] = "Company number",
        ["nt 004.1 (andmebaasi number . ettevõtte id)"] = "e.g. 004.1 (database number . company id)",
        ["Kasutaja"] = "User",
        ["Parool"] = "Password",
        ["Hoitakse ainult selles arvutis selle Windowsi kasutaja jaoks krüpteerituna (DPAPI)."] = "Stored only on this computer, encrypted for this Windows user (DPAPI).",
        ["Sertifikaat"] = "Certificate",
        ["Usaldatud serveri sertifikaadi SHA-256 sõrmejälg. Täidab nupp „Usalda sertifikaati”."] = "SHA-256 fingerprint of the trusted server certificate. Filled in by „Trust certificate”.",
        ["Logi sama kasutaja teised Monitori seansid välja (ForceRelogin)"] = "Log out this user's other Monitor sessions (ForceRelogin)",
        ["Monitoris saab kasutajal olla ainult üks aktiivne seanss. Sees: sisselogimine sulgeb selle kasutaja seansi mujal (nt kellegi avatud Monitori). Väljas: kui kasutaja on mujal sisse logitud, võib sisselogimine ebaõnnestuda."] =
            "A Monitor user can have only one active session. On: logging in closes this user's session elsewhere (e.g. someone's open Monitor). Off: logging in may fail while the user is logged in elsewhere.",
        ["Monitori server kasutab isetehtud sertifikaati: vajuta „Usalda sertifikaati”, võrdle sõrmejälge Monitori serveri omaga ja kinnita. Hiljem ühendatakse ainult sama sertifikaadiga serveriga."] =
            "The Monitor server uses a self-signed certificate: press „Trust certificate”, compare the fingerprint with the Monitor server's and confirm. Afterwards only a server with the same certificate is connected.",
        ["Pakkumise read"] = "Quote rows",
        ["Tundmatu artikli korral"] = "When the part is unknown",
        ["Lisa vabateksti reana (artiklit ei looda)"] = "Add as a free-text row (no part is created)",
        ["Loo uus artikkel"] = "Create a new part",
        ["Katkesta saatmine"] = "Cancel sending",
        ["Uue artikli tüüp"] = "New part type",
        ["Valmistatav (Manufactured)"] = "Manufactured",
        ["Ostetav (Purchased)"] = "Purchased",
        ["Allhange (Subcontract)"] = "Subcontract",
        ["Teenus (Service)"] = "Service",
        ["Ühik (id)"] = "Unit (id)",
        ["Monitori ühiku id (Common/Units), nt tükk. Vajalik uue artikli loomiseks; lisareal rea ühik."] =
            "Monitor unit id (Common/Units), e.g. piece. Needed to create a new part; the row unit on an additional row.",
        ["Näita ühikuid"] = "Show units",
        ["Loeb Monitorist ühikute nimekirja (id, kood, kirjeldus)."] = "Reads the list of units from Monitor (id, code, description).",
        ["Pakkumise tüüp (id)"] = "Quote type (id)",
        ["tühi = Monitor kasutab viimati kasutatud tüüpi"] = "empty = Monitor uses the last used type",
        ["Pakkumise rida = Monitori XLSX-i detailirida: kood on detaili nimi (kuni 20 märki), kirjeldus on materjal, kogus ja tüki kaal nagu failis; hind on kalkulatsiooni tüki hind (puudumisel arvutab Monitor). Monitoris olemas olev artikkel leitakse koodi järgi."] =
            "Quote row = part row of the Monitor XLSX: the code is the part name (up to 20 characters), the description is the material, quantity and unit weight as in the file; the price is the calculation unit price (Monitor calculates it if missing). A part that exists in Monitor is found by its code.",
        ["Testi ühendust"] = "Test connection",
        ["Logib Monitori sisse ja loeb ettevõtte andmed (GetMonitorConfiguration). Midagi ei muudeta."] =
            "Logs in to Monitor and reads the company data (GetMonitorConfiguration). Nothing is changed.",
        ["Usalda sertifikaati"] = "Trust certificate",
        ["Loeb serveri sertifikaadi ja näitab sõrmejälge, omanikku ja kehtivust enne usaldamist."] =
            "Reads the server certificate and shows its fingerprint, owner and validity before trusting it.",
        ["Salvesta"] = "Save",
    };
}
