namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.17 ingliskeelsed tõlked: Seadete vahekaart „Jõudlus” (PerformanceTab) ja uuenduse-eelse varukoopia nimetus
/// (BackupRestoreDialog „enne uuendust 2.7.17”). UiLanguage leiab väljad English27* ja Prefixes27* peegeldusega (UiLanguage.cs
/// lõpp) – sama register mis 2.7.16 osafailidel. Read „Praegu lubatud: …”, „Mootor kasutab kuni N tuuma …” ja arvuti andmed
/// kirjutab kood kohe õiges keeles (Core.Services.PerformanceSettings.Describe*), neid siin ei ole.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2717Perf = new(StringComparer.Ordinal)
    {
        ["GB (0 = fikseeritud piirita; 1–256 = ülempiir)"] = "GB (0 = no fixed cap; 1–256 = cap)",
        ["Kasuta arvuti ressursse"] = "Use PC resources",
        ["Koondpiirita; mootor kuni 90% RAM-ist, kõik loogilised tuumad, normal prioriteet. Koondpiiri muutus rakendub järgmisel käivitamisel."] = "No aggregate cap; solver up to 90% of RAM, all logical cores, normal priority. Aggregate cap changes apply at next startup.",
        ["0 jätab fikseeritud koondpiiri ära. Mootori enda mälu- ja vaba RAM-i kontroll jääb alles. Ülempiir ei eralda mälu ette ega taga kiiruse kasvu."] = "0 removes the fixed aggregate cap. Solver memory and free-RAM checks remain. A cap does not reserve memory or guarantee faster calculations.",
        // SettingsPage
        ["PROGRAMMI MAKSIMAALNE MÄLU"] = "MAXIMUM APPLICATION MEMORY",
        ["Koondmälupiir"] = "Aggregate memory limit",
        ["GB (1–256; vaikimisi 10)"] = "GB (1\u2013256; default 10)",
        ["Piir hõlmab arvutiprogrammi ja selle käivitatud arvutusabiprogramme kokku. Rakendub järgmisel käivitamisel. 1 GB = 1024 MB. Serveri piir rakendub peaarvuti serveri paigaldamisel/uuendamisel ja taaskäivitamisel."] = "The limit covers the desktop app and its calculation child processes together. Applies at next startup. 1 GB = 1024 MB. The server limit applies after installing/updating and restarting the host server.",
        ["See on ülempiir, mitte ette eraldatud mälu. Väiksema RAM-iga arvutis jäävad kehtima ka mootori automaatsed piirid. Suurem piir võimaldab suuremaid töid, kuid ei taga kiiremat arvutust."] = "This is a cap, not reserved memory. Automatic solver limits still apply on low-memory PCs. A larger cap permits larger jobs but does not guarantee faster calculation.",
        ["32 GB piir: vali Kindel maht ja sisesta 32768 MB. 64 GB piir: 65536 MB. Mootori piir ei saa ületada programmi koondmälupiiri. Suurem mälupiir lubab mahukamaid otsinguid; kiirus sõltub ka protsessorist ja detailide kujust."] = "For 32 GB select Fixed amount and enter 32768 MB; for 64 GB enter 65536 MB. The solver cannot exceed the aggregate application cap. More memory permits larger searches; speed also depends on the CPU and part shapes.",
        ["Jõudlus"] = "Performance",

        // Arvuti
        ["ARVUTI"] = "THIS PC",
        ["Värskenda"] = "Refresh",
        ["Loeb arvuti andmed uuesti (vaba mälu muutub töö käigus)."] = "Reads the PC's data again (free memory changes while you work).",
        ["Selle arvuti andmed, mille järgi allolevad piirid arvutatakse. Ainult lugemiseks."] = "This PC's data, from which the limits below are calculated. Read only.",
        ["Mälu (RAM)"] = "Memory (RAM)",
        ["Loogilisi tuumi"] = "Logical cores",
        ["Graafikakaart"] = "Graphics card",
        ["WPF renderdusaste"] = "WPF render tier",
        ["Windowsi teade selle kohta, kui palju akna joonistamisest saab graafikakaart teha: 0 = mitte midagi, 2 = kõik."] =
            "What Windows reports about how much of the window drawing the graphics card can do: 0 = nothing, 2 = everything.",
        ["Praegune renderdusrežiim"] = "Current render mode",

        // Nesting-mootori mälu
        ["NESTING-MOOTORI MÄLU"] = "NESTING ENGINE MEMORY",
        ["Kui mootor jõuab piirini, peatatakse nesting selge teatega – arvuti mälu ei kasutata lõpuni ära."] =
            "When the engine reaches the limit, nesting is stopped with a clear message – the PC's memory is not used up.",
        ["Automaatne: väiksem kahest – 50 % arvuti mälust või vaba mälu miinus 1 GB (soovitatav)"] =
            "Automatic: the smaller of 50 % of the PC's memory and the free memory less 1 GB (recommended)",
        ["Protsent arvuti mälust"] = "Percentage of the PC's memory",
        ["% (10–90)"] = "% (10–90)",
        ["Kindel maht"] = "Fixed amount",
        ["MB (512–262144)"] = "MB (512–262144)",
        ["Automaatne piir on vähemalt 2 GB, kui arvutis on 8 GB mälu või rohkem (väiksemas arvutis veerand mälust): nii ei peatu tavalised tööd siis, kui teised programmid on vaba mälu enda alla võtnud. Piir ei ole kunagi alla 512 MB ega üle arvuti mälu."] =
            "The automatic limit is at least 2 GB when the PC has 8 GB of memory or more (a quarter of the memory on a smaller PC), so ordinary jobs are not stopped when other programs have taken the free memory. The limit is never below 512 MB or above the PC's memory.",

        // Protsessor
        ["PROTSESSOR"] = "PROCESSOR",
        ["Nesting-mootor kasutab mitut tuuma korraga. Vähem tuumi ja madalam prioriteet = nesting on aeglasem, aga arvuti jääb töö ajal kasutatavaks."] =
            "The nesting engine uses several cores at once. Fewer cores and a lower priority = nesting is slower, but the PC stays usable while it runs.",
        ["Automaatne: kõik tuumad miinus"] = "Automatic: all cores minus",
        ["tuuma arvutile (0–8)"] = "cores for the PC (0–8)",
        ["Kindel arv loogilisi tuumi"] = "Fixed number of logical cores",
        ["loogilist tuuma (1–256)"] = "logical cores (1–256)",
        ["Mootori prioriteet"] = "Engine priority",
        ["Tavaline"] = "Normal",
        ["Alla tavalise (soovitatav)"] = "Below normal (recommended)",
        ["Madalaim (ainult siis, kui arvuti on vaba)"] = "Lowest (only when the PC is idle)",
        ["Tuumad on siin loogilised tuumad (Windowsi „loogilised protsessorid”): hüperlõimega protsessoril on ühel füüsilisel tuumal kaks loogilist tuuma, nii et 4 loogilist tuuma võib olla 2 füüsilist. Mootor saab madalaima numbriga loogilised tuumad."] =
            "Cores here are logical cores (Windows \"logical processors\"): on a hyper-threaded processor one physical core has two logical cores, so 4 logical cores may be 2 physical ones. The engine gets the lowest-numbered logical cores.",
        ["Mootoril endal lõimede arvu seadet ei ole: piirang tehakse Windowsi protsessori afiinsusega (mootori lõimed töötavad ainult lubatud tuumadel). Üle 64 loogilise tuumaga arvutis kehtib ainult prioriteet."] =
            "The engine itself has no thread count setting: the limit is made with the Windows processor affinity (the engine's threads run only on the allowed cores). On a PC with more than 64 logical cores only the priority applies.",

        // Graafika
        ["GRAAFIKA"] = "GRAPHICS",
        ["Graafikakaarti kasutatakse ainult akna joonistamiseks. Nestingu ja lõikeaja arvutus käib protsessoril – graafikakaart seda ei kiirenda."] =
            "The graphics card is used only for drawing the window. Nesting and the cutting time calculation run on the processor – the graphics card does not make them faster.",
        ["Akna joonistamine"] = "Window drawing",
        ["Automaatne (WPF otsustab)"] = "Automatic (WPF decides)",
        ["Riistvaraline (graafikakaart, kui WPF seda lubab)"] = "Hardware (graphics card when WPF allows it)",
        ["Tarkvaraline (protsessor)"] = "Software (processor)",
        ["Muudatus rakendub järgmisel käivitusel."] = "The change takes effect at the next start.",
        ["Automaatne ja riistvaraline: WPF joonistab graafikakaardiga, kui draiver seda lubab – riistvaralist joonistamist ei saa peale sundida. Tarkvaraline on suurte lehejooniste korral aeglasem, kuid aitab graafikadraiveri vigade ja kaugtöölaua (RDP) korral."] =
            "Automatic and hardware: WPF draws with the graphics card when the driver allows it – hardware drawing cannot be forced. Software is slower with large sheet drawings but helps with graphics driver faults and remote desktop (RDP).",

        // Joonistamine ja logi
        ["JOONISTAMINE JA LOGI"] = "DRAWING AND LOG",
        ["Nestingu vahetulemuste ümberjoonistuste vähim vahe"] = "Minimum interval between redraws of intermediate nesting results",
        ["Mida suurem vahe, seda vähem koormab vahetulemuste joonistamine arvutit suure töö ajal; lõpptulemus joonistatakse alati."] =
            "The longer the interval, the less the drawing of intermediate results loads the PC during a large job; the final result is always drawn.",
        ["ms (100–5000)"] = "ms (100–5000)",
        ["Nestingu logi elumärgi vahe"] = "Nesting log heartbeat interval",
        ["Nii tihti kirjutab töötav nesting logisse rea (kulunud aeg, mootori mälu). Selle järgi on hiljem näha, kus töö katkes."] =
            "How often a running nesting writes a line to the log (elapsed time, engine memory). It shows later where the job broke off.",
        ["s (0 = väljas, 5–600)"] = "s (0 = off, 5–600)",
        ["Ebaõnnestunud nestingu tõendikaustu hoitakse alles"] = "Evidence folders of failed nesting runs to keep",
        ["Ebaõnnestunud nestingu sisend ja mootori väljund salvestatakse logide kausta; alles jääb nii mitu viimast. 0 = uusi ei salvestata, olemasolevaid kaustu ei kustutata."] =
            "The input and the engine output of a failed nesting run are saved in the log folder; this many of the latest are kept. 0 = new ones are not saved, existing folders are not deleted.",
        ["kausta (0–50)"] = "folders (0–50)",

        // Nupp ja olek
        ["Taasta vaikeväärtused"] = "Restore defaults",
        ["Taastab ainult selle vahekaardi seaded (mälu, protsessor, graafika, joonistamine ja logi) vaikeväärtustele."] =
            "Restores only this tab's settings (memory, processor, graphics, drawing and log) to their defaults.",
        ["Paranda punasega märgitud väljad – muudatusi ei salvestata enne."] = "Correct the fields marked in red – the changes are not saved until then.",
        ["Vaikeväärtused taastatud – salvestatakse automaatselt."] = "Defaults restored – saved automatically.",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2717Perf =
    {
        // Välja kontrolli teated (punase välja vihje)
        ("Mälu protsent peab olema täisarv ", "The memory percentage must be a whole number "),
        ("Mälu maht peab olema täisarv ", "The memory amount must be a whole number "),
        ("Arvutile jäetavate tuumade arv peab olema täisarv ", "The number of cores left to the PC must be a whole number "),
        ("Loogiliste tuumade arv peab olema täisarv ", "The number of logical cores must be a whole number "),
        ("Ümberjoonistuste vahe peab olema täisarv ", "The redraw interval must be a whole number "),
        ("Elumärgi vahe peab olema 0 (väljas) või täisarv ", "The heartbeat interval must be 0 (off) or a whole number "),
        ("Alles hoitavate kaustade arv peab olema täisarv ", "The number of folders to keep must be a whole number "),
        // BackupRestoreDialog: pre-<versioon> varukoopia nimetus („enne uuendust 2.7.16” on sõnastikus, teised versioonid siit)
        ("enne uuendust ", "before upgrade "),
    };
}
