namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>
/// 2.7.16 (w2-settings) ingliskeelsed tõlked: Seadete vahekaart „Lõikeaeg ja inimfaktor” (CutTimeHumanFactorTab), SettingsPage
/// uued tekstid (vahekaardi päis, nest_patience_s), Masinad lehe inimfaktori plokk (ainult lugemiseks) ja Lõikeparameetrite lehe
/// LST-import. UiLanguage leiab väljad English2716* ja Prefixes2716* peegeldusega (UiLanguage.cs lõpp). Tehnilised sõned (O2, N2,
/// AIR, Id, MdAPE %) on siin samasusena, et Ui.Smoke tõlkekontroll näeks, et need on teadlikult tõlkimata.
/// </summary>
public static partial class UiLanguage
{
    private static readonly Dictionary<string, string> English2716Settings = new(StringComparer.Ordinal)
    {
        // SettingsPage
        ["Lõikeaeg ja inimfaktor"] = "Cutting time and human factor",
        ["Automaatse aja kannatus (s)"] = "Automatic time patience (s)",
        ["nest_patience_s: materjaligrupi nesting lõpeb, kui nii mitu sekundit paremat paigutust ei leita (0–600; 0 = väljas, vaikimisi 10)."] =
            "nest_patience_s: a material group's nesting ends after this many seconds without a better layout (0–600; 0 = off, default 10).",
        ["Lõikeaja allikas ja inimfaktor"] = "Cutting time source and human factor",
        ["Lõikeaja allikas, masinate järjekord, lõikeaja profiil 2.7.16 / 2.7.15, TRUMPFi ja BySofti parameetrid, inimfaktor ja lõppkontroll on vahekaardil „Lõikeaeg ja inimfaktor”."] =
            "The cutting time source, machine order, cutting time profile 2.7.16 / 2.7.15, TRUMPF and BySoft parameters, human factor and final check are on the „Cutting time and human factor” tab.",

        // Plokk 1
        ["1. Lõikeaja allikas ja profiil"] = "1. Cutting time source and profile",
        ["ÜLDINE ALLIKAS (settings.json cut_time_source)"] = "GENERAL SOURCE (settings.json cut_time_source)",
        ["Millest detaili lõikeaeg arvutatakse. Valik salvestub automaatselt koos teiste seadetega ja kalkulatsiooni read arvutatakse kohe ümber."] =
            "What the part's cutting time is calculated from. The choice is saved automatically with the other settings and the calculation rows are recalculated at once.",
        ["Automaatne (masina järjekord)"] = "Automatic (machine order)",
        ["Iga masin kasutab oma järjekorda (allpool). Masinal, millel järjekorda pole: TruTops LTT → BySofti kalibreering → tehnoloogiareeglid (2.7.15)."] =
            "Every machine uses its own order (below). A machine without an order: TruTops LTT → BySoft calibration → technology rules (2.7.15).",
        ["MASINA JÄRJEKORD (settings.json cut_time_source_by_machine)"] = "MACHINE ORDER (settings.json cut_time_source_by_machine)",
        ["Vali masin plokis 2."] = "Select a machine in block 2.",
        ["▲ Üles"] = "▲ Up", ["▼ Alla"] = "▼ Down", ["Eemalda"] = "Remove", ["Lisa"] = "Add",
        ["Allikad: ltt = TruTops LTT tabel, calibration = BySofti kalibreering, bysoft_par = BySofti PAR-mudel (vajab kohalikku PAR-vahemälu), rules = tehnoloogiareeglid. Esimene kasutatav allikas võidab; „rules” on alati viimane ja seda ei saa eemaldada."] =
            "Sources: ltt = TruTops LTT table, calibration = BySoft calibration, bysoft_par = BySoft PAR model (needs the local PAR cache), rules = technology rules. The first usable source wins; „rules” is always last and cannot be removed.",
        ["LÕIKEAJA PROFIIL (masina kaupa, ptk 1.6: ltt_model, ltt_class_mode, ltt_table_source + masina järjekord)"] =
            "CUTTING TIME PROFILE (per machine, ch. 1.6: ltt_model, ltt_class_mode, ltt_table_source + machine order)",
        ["2.7.16 (masina programmeerimissüsteemi aeg)"] = "2.7.16 (machine programming system time)",
        ["Tarnitud väärtused ConfigDefaults-ist: BySoft (Star 12, Fiiber), TruTops Boost (Disc, Laser 1), TruTops V09 (Gaas). Salvestub kohe machines.json-i ja settings.json-i."] =
            "Shipped values from ConfigDefaults: BySoft (Star 12, Fiiber), TruTops Boost (Disc, Laser 1), TruTops V09 (Gaas). Saved at once to machines.json and settings.json.",
        ["2.7.15 (TruTops Calculate ühilduv)"] = "2.7.15 (TruTops Calculate compatible)",
        ["calculate + rules_area + rpt ja 2.7.15 järjekord (fiiber ltt → rules, teised ltt → calibration → rules): ajad täpselt nagu 2.7.15-s. Boost-parameetrid ja variandi reeglid jäävad alles."] =
            "calculate + rules_area + rpt and the 2.7.15 order (fiiber ltt → rules, others ltt → calibration → rules): times exactly as in 2.7.15. Boost parameters and variant rules are kept.",
        ["Taasta tarnitud"] = "Restore shipped",
        ["Kirjutab masina LTT mudeli, klassireegli, tabeli allika, boost-parameetrid, variandi reeglid ja järjekorra tarnitud vaikefailist (ConfigDefaults) üle."] =
            "Overwrites the machine's LTT model, class rule, table source, boost parameters, variant rules and order from the shipped default file (ConfigDefaults).",
        ["Madal täpsus"] = "Low accuracy",
        ["Madala täpsuse lävi % (low_accuracy_mdape_pct, 1–200)"] = "Low accuracy threshold % (low_accuracy_mdape_pct, 1–200)",
        ["Kalibreeringu või PAR-kihi kontrollvalimi mediaanviga üle selle → aeg on märgitud „madal täpsus”. 25 = 2.7.15."] =
            "A calibration or PAR layer whose hold-out median error is above this → the time is marked „low accuracy”. 25 = 2.7.15.",

        // Plokk 2
        ["2. MASINA VALIK"] = "2. MACHINE SELECTION",
        ["Masin valimata."] = "No machine selected.",
        ["Plokid 1 (järjekord, profiil), 3, 4, 5 ja masina erandid plokkides 6–8 näitavad valitud masina väärtusi. Loend on machines.json (ka peidetud ja välja lülitatud masinad)."] =
            "Blocks 1 (order, profile), 3, 4, 5 and the machine overrides in blocks 6–8 show the selected machine's values. The list is machines.json (hidden and disabled machines too).",

        // Plokk 3
        ["3. TRUMPF LTT ja boost-mudel (machines.json, masina kaupa)"] = "3. TRUMPF LTT and boost model (machines.json, per machine)",
        ["LTT seos"] = "LTT link",
        ["LTT grupp (ltt_group)"] = "LTT group (ltt_group)",
        ["TruTopsi LTT masinagrupp (TC30, TC41, TC44, TC16); tühi = LTT aega ei arvutata."] = "TruTops LTT machine group (TC30, TC41, TC44, TC16); empty = no LTT time.",
        ["LTT võimsus W (ltt_power_w)"] = "LTT power W (ltt_power_w)",
        ["LTT tabeli võimsus vattides (0–100 000), nt 8000 või 24000."] = "LTT table power in watts (0–100 000), e.g. 8000 or 24000.",
        ["Vaikegaas (ltt_gas)"] = "Default gas (ltt_gas)",
        ["automaatne"] = "automatic", ["O2"] = "O2", ["N2"] = "N2", ["AIR"] = "AIR",
        ["Objektiiv toll (ltt_lens)"] = "Lens inch (ltt_lens)",
        ["Eelistatud objektiiv tollides (1–20) duplikaatridade valikul; tühi = grupi sagedasim."] = "Preferred lens in inches (1–20) when choosing among duplicate rows; empty = the group's most common.",
        ["LTT lubatud (ltt_enabled)"] = "LTT enabled (ltt_enabled)",
        ["LTT mudel"] = "LTT model",
        ["LTT mudel (ltt_model)"] = "LTT model (ltt_model)",
        ["calculate = 2.7.15 TruTops Calculate'i sobitus (bitt-täpselt); boost = TruTops Boosti LST aja järgi sobitatud mudel (parameetrid allpool)."] =
            "calculate = the 2.7.15 TruTops Calculate fit (bit-exact); boost = the model fitted to TruTops Boost LST times (parameters below).",
        ["calculate (2.7.15)"] = "calculate (2.7.15)", ["boost (TruTops Boost)"] = "boost (TruTops Boost)",
        ["Klassireegel (ltt_class_mode)"] = "Class rule (ltt_class_mode)",
        ["rules_area = kontuuriklass reeglistiku pindala järgi (2.7.15); size = auk on KK, kui suurim külg ≤ k·t (boost)."] =
            "rules_area = contour class by the rule set area (2.7.15); size = a hole is KK when its largest side ≤ k·t (boost).",
        ["rules_area (pindala)"] = "rules_area (area)", ["size (ava suurus × t)"] = "size (hole size × t)",
        ["LTT tabeli allikas (ltt_table_source)"] = "LTT table source (ltt_table_source)",
        ["rpt = cutting_parameters.json (imporditud loikeparameetrid.rpt); lst = kohalik ltt_lst.json masina LST-failidest (puudumisel rpt + „LTT kontrollimata”)."] =
            "rpt = cutting_parameters.json (imported loikeparameetrid.rpt); lst = the local ltt_lst.json from the machine's LST files (missing → rpt + „LTT unverified”).",
        ["rpt (loikeparameetrid.rpt)"] = "rpt (loikeparameetrid.rpt)", ["lst (ltt_lst.json)"] = "lst (ltt_lst.json)",
        ["Calculate-mudel ja TruTops Calculate"] = "Calculate model and TruTops Calculate",
        ["Nurga kiirendus m/s² (ltt_corner_accel)"] = "Corner acceleration m/s² (ltt_corner_accel)",
        ["calculate-mudel: täispeatuse mudel v/a nurga kohta, 0,1–100 (sobitatud 1,8)."] = "calculate model: full-stop model v/a per corner, 0.1–100 (fitted 1.8).",
        ["Kontuuri lisaaeg s (ltt_contour_overhead_s)"] = "Contour overhead s (ltt_contour_overhead_s)",
        ["calculate-mudel: lisaaeg iga kontuuri kohta, 0–5 s."] = "calculate model: overhead per contour, 0–5 s.",
        ["Nurgamudel (ltt_corner_model)"] = "Corner model (ltt_corner_model)",
        ["stop = täispeatus nurga kiirendusega; cycle = v/a_rida (LTT rea kiirendus) + NC-tsükkel nurga kohta."] =
            "stop = full stop with the corner acceleration; cycle = v/a_row (the LTT row's acceleration) + NC cycle per corner.",
        ["stop (täispeatus)"] = "stop (full stop)", ["cycle (NC-tsükkel)"] = "cycle (NC cycle)",
        ["NC-tsükkel nurga kohta s (ltt_corner_cycle_s)"] = "NC cycle per corner s (ltt_corner_cycle_s)",
        ["Mudelis „cycle”: NC-tsükli püsikulu nurga kohta, 0–2 s (disc/fiiber 0,138, gaas 0,147, laser1/star12 0,09)."] =
            "In the „cycle” model: the NC cycle's fixed cost per corner, 0–2 s (disc/fiiber 0.138, gaas 0.147, laser1/star12 0.09).",
        ["Aktiivsusfaktor % (activity_factor)"] = "Activity factor % (activity_factor)",
        ["TruTops Calculate'i Tätigkeitsfaktor 0…100 %: mõjutab operaatori kulu, ei muuda lõikeaega (STAR12/FIBER1 50, teised 100)."] =
            "TruTops Calculate's Tätigkeitsfaktor 0…100 %: affects the operator cost, does not change the cutting time (STAR12/FIBER1 50, others 100).",
        ["LTT aja korrektsioon % (ltt_time_correction_pct)"] = "LTT time correction % (ltt_time_correction_pct)",
        ["LTT aeg × pct/100; 100 = TruTopsi aeg. Väljaspool 10…300 % hoiatus (Monitori ajad erinevad TruTopsist)."] =
            "LTT time × pct/100; 100 = the TruTops time. Outside 10…300 % a warning (Monitor times differ from TruTops).",
        ["Gaasi tunnihind €/h (gas_hourly_rate)"] = "Gas hourly rate €/h (gas_hourly_rate)",
        ["Lõikegaasi kulu tunnis, ≥ 0 €/h."] = "Cutting gas cost per hour, ≥ 0 €/h.",
        ["Kulumaterjalide tunnihind €/h (consumables_hourly_rate)"] = "Consumables hourly rate €/h (consumables_hourly_rate)",
        ["Düüsid, kaitseklaasid jm kulumaterjalid tunnis, ≥ 0 €/h."] = "Nozzles, protective glasses and other consumables per hour, ≥ 0 €/h.",
        ["Pealesõit (ltt_lead_in)"] = "Lead-in (ltt_lead_in)",
        ["calculate-mudel: reeglistiku pealesõit (m_anfahrWeg) lõikepikkusesse; vaikimisi väljas."] = "calculate model: the rule set lead-in (m_anfahrWeg) added to the cut length; off by default.",
        ["PierceLine PCS (ltt_option_pcs)"] = "PierceLine PCS (ltt_option_pcs)",
        ["Torkesensor masinal: reeglistiku variantidest eelistatakse sama optionPCS-iga varianti."] = "Pierce sensor on the machine: among rule set variants the one with the same optionPCS is preferred.",
        ["KK tegur × t, calculate varureegel (ltt_kk_factor)"] = "KK factor × t, calculate fallback rule (ltt_kk_factor)",
        ["settings.json: reeglistiku puudumisel on auk Kleinkontur, kui suurim külg ≤ k × paksus (0–50, vaikimisi 5)."] =
            "settings.json: without a rule set a hole is Kleinkontur when its largest side ≤ k × thickness (0–50, default 5).",
        ["MK tegur × t, calculate varureegel (ltt_mk_factor)"] = "MK factor × t, calculate fallback rule (ltt_mk_factor)",
        ["settings.json: reeglistiku puudumisel on auk Mittelkontur, kui suurim külg ≤ k × paksus (0–100, ≥ KK tegur, vaikimisi 15)."] =
            "settings.json: without a rule set a hole is Mittelkontur when its largest side ≤ k × thickness (0–100, ≥ KK factor, default 15).",
        ["VARIANDI REEGLID (ltt_variant_rules, ainult boost-mudelis)"] = "VARIANT RULES (ltt_variant_rules, boost model only)",
        ["LTT duplikaatide (sama materjal, gaas, paksus) eelistus: muster on tõstutundetu regulaaravaldis rea nimel, gaas tühi = iga gaas, paksus min…max mm, skoor −100…100 (suurim Σ skoor võidab). Tühi loend = 2.7.15 järjekord."] =
            "Preference among LTT duplicates (same material, gas, thickness): the pattern is a case-insensitive regex on the row name, empty gas = any gas, thickness min…max mm, score −100…100 (the highest Σ score wins). Empty list = the 2.7.15 order.",
        ["Muster (regex)"] = "Pattern (regex)", ["Gaas"] = "Gas", ["Paksus min mm"] = "Thickness min mm", ["Paksus max mm"] = "Thickness max mm",
        ["Skoor"] = "Score", ["Märkus"] = "Note", ["+ Lisa reegel"] = "+ Add rule", ["− Eemalda valitud"] = "− Remove selected",
        ["BOOST-MUDELI PARAMEETRID (ltt_boost)"] = "BOOST MODEL PARAMETERS (ltt_boost)",
        ["Tarnitud sobitusparameetrid on efektiivsed (w1-trumpf sobitus TruTops Boosti aegadele), mitte masina füüsikalised kiirendused: disc a 33,3 m/s² c 0,61 s, laser1 16,6 / 0,40, gaas 2,8 / 0,63."] =
            "The shipped fit parameters are effective (w1-trumpf fit to TruTops Boost times), not the machine's physical accelerations: disc a 33.3 m/s² c 0.61 s, laser1 16.6 / 0.40, gaas 2.8 / 0.63.",
        ["Nurga kiirendus m/s² (corner_accel)"] = "Corner acceleration m/s² (corner_accel)",
        ["v/a nurga kohta, 0,1–100 m/s²."] = "v/a per corner, 0.1–100 m/s².",
        ["Alguse kiirendus m/s² (start_accel)"] = "Start acceleration m/s² (start_accel)",
        ["Kontuuri alguse kiirendus 0–100; 0 = nurga kiirendus."] = "Contour start acceleration 0–100; 0 = the corner acceleration.",
        ["Nurga lisaaeg s (corner_s)"] = "Corner extra time s (corner_s)",
        ["Püsikulu nurga kohta, 0–2 s."] = "Fixed cost per corner, 0–2 s.",
        ["Kontuuri lisaaeg s (contour_s)"] = "Contour extra time s (contour_s)",
        ["Torge-sisse/välja ja pea liikumine kontuuri kohta, 0–5 s."] = "Pierce in/out and head movement per contour, 0–5 s.",
        ["Ettenihke kordaja (feed_factor)"] = "Feed factor (feed_factor)",
        ["Lõikeaja kordaja × L/v, 0,5–2 (1 = neutraalne)."] = "Cutting time factor × L/v, 0.5–2 (1 = neutral).",
        ["Torke kordaja (pierce_factor)"] = "Pierce factor (pierce_factor)",
        ["LTT torkeaja kordaja 0–5 (1 = neutraalne)."] = "LTT pierce time factor 0–5 (1 = neutral).",
        ["Pealesõidu kordaja (lead_in_factor)"] = "Lead-in factor (lead_in_factor)",
        ["× pealesõidu pikkus / v_GK, 0–10; 0 = pealesõit välja."] = "× lead-in length / v_GK, 0–10; 0 = lead-in off.",
        ["Detaili sisene kiirkäik m/min (rapid_m_min)"] = "Rapid traverse inside the part m/min (rapid_m_min)",
        ["Kontuuride vahelise kiirkäigu efektiivne kiirus 0–400 m/min; 0 = välja."] = "Effective rapid traverse speed between contours 0–400 m/min; 0 = off.",
        ["KK piir × t (kk_size_factor)"] = "KK limit × t (kk_size_factor)",
        ["Auk on Kleinkontur, kui kasti suurim külg ≤ k × paksus, 0–10 (vaikimisi 1,0)."] = "A hole is Kleinkontur when the box's largest side ≤ k × thickness, 0–10 (default 1.0).",
        ["MK piir × t (mk_size_factor)"] = "MK limit × t (mk_size_factor)",
        ["Mittelkontur kuni k × paksus, 0–20; 0 = MK-d ei kasutata."] = "Mittelkontur up to k × thickness, 0–20; 0 = MK not used.",
        ["Nurgajahutuse kordaja (corner_cool_factor)"] = "Corner cooling factor (corner_cool_factor)",
        ["× nurgad × LST rea fs_corner_cool_s, 0–5; 0 = välja."] = "× corners × the LST row's fs_corner_cool_s, 0–5; 0 = off.",
        ["Rea kiirendusega materjalid (row_accel_materials)"] = "Row acceleration materials (row_accel_materials)",
        ["LTT materjalid komaga eraldatult (1.0038, 1.4301, AlMg3, Cu, CuZn, Ti), millel LTT rea kiirendus piirab nurga ja alguse kiirendust; tühi = ei piira."] =
            "Comma-separated LTT materials (1.0038, 1.4301, AlMg3, Cu, CuZn, Ti) whose LTT row acceleration limits the corner and start acceleration; empty = no limit.",
        ["KK tabel (kk_size_table): KK piir k × t LTT materjali ja paksuse järgi (esimene sobiv rida võidab kk_size_factor-i üle)."] =
            "KK table (kk_size_table): the KK limit k × t by LTT material and thickness (the first matching row wins over kk_size_factor).",
        ["LTT materjal"] = "LTT material", ["k × t"] = "k × t", ["+ Lisa rida"] = "+ Add row",
        ["Torke varuväärtus (pierce_fallback): kui LTT reas torkeaeg puudub (≤ 1 ms või −1), kasutatakse gaasi ja paksuse järgi seda torkeaega (0–60 s)."] =
            "Pierce fallback (pierce_fallback): when the LTT row has no pierce time (≤ 1 ms or −1), this pierce time by gas and thickness is used (0–60 s).",
        ["Torge s"] = "Pierce s",
        ["LST-FAILID (settings.json lst_import_folders, ltt_lst.json)"] = "LST FILES (settings.json lst_import_folders, ltt_lst.json)",
        ["LST kaust (masina programmid, ainult lugemiseks)"] = "LST folder (machine programs, read only)",
        ["Masina LST-failide kaust (nt \\\\192.168.0.5\\Data\\Laser1). Faile ainult loetakse. Salvestub automaatselt; olematu kaust on hoiatus."] =
            "The machine's LST file folder (e.g. \\\\192.168.0.5\\Data\\Laser1). Files are only read. Saved automatically; a missing folder is a warning.",
        ["⬆ Impordi LTT LST-failidest…"] = "⬆ Import LTT from LST files…",
        ["Loeb masina LST-failid taustal (ainult lugemine), näitab kokkuvõtet (tabelid, programmid, kuupäevad) ja salvestab kinnitusel ConfigData\\ltt_lst.json (asendatakse ainult sama grupi ja võimsuse read). Serverirežiimis keelatud."] =
            "Reads the machine's LST files in the background (read only), shows a summary (tables, programs, dates) and on confirmation saves ConfigData\\ltt_lst.json (only rows of the same group and power are replaced). Not available in server mode.",
        ["Katkesta"] = "Cancel",
        ["Salvesta masin"] = "Save machine",
        ["Kontrollib plokkide 3 masina väljad ja kirjutab need machines.json-i (kõik masinad laetakse failist, muudetud masin asendatakse id järgi; vana fail jääb varukoopiaks)."] =
            "Checks the machine fields of block 3 and writes them to machines.json (all machines are loaded from the file, the changed machine is replaced by id; the old file is kept as a backup).",
        ["settings.json väljad (KK/MK tegur, LST kaust) salvestuvad automaatselt; masina väljad ainult selle nupuga."] =
            "settings.json fields (KK/MK factor, LST folder) are saved automatically; the machine fields only with this button.",

        // Plokk 4
        ["4. BySoft: PAR-kaustad, PAR-tabel, PAR-mudel ja kalibreering (masina kaupa)"] = "4. BySoft: PAR folders, PAR table, PAR model and calibration (per machine)",
        ["KAUSTAD (settings.json)"] = "FOLDERS (settings.json)",
        ["PAR-kaust (bysoft_par_folders, masina kaupa)"] = "PAR folder (bysoft_par_folders, per machine)",
        ["BySofti .PAR failide kaust (nt …\\BySoft7\\Parameter\\ByLaser_12000_Fiber\\…). Ainult lugemiseks."] = "BySoft .PAR file folder (e.g. …\\BySoft7\\Parameter\\ByLaser_12000_Fiber\\…). Read only.",
        ["Reeglistike kaust (bysoft_rule_folder, ühine)"] = "Rule set folder (bysoft_rule_folder, shared)",
        ["BySofti lõikereeglistikud ByFiber_N2.box, ByFiber_O2.box (…\\BySoft7\\System\\CuttingRuleSets). Ainult lugemiseks."] = "BySoft cutting rule sets ByFiber_N2.box, ByFiber_O2.box (…\\BySoft7\\System\\CuttingRuleSets). Read only.",
        ["PAR-vahemälu fail (bysoft_par_cache_path)"] = "PAR cache file (bysoft_par_cache_path)",
        ["Tühi = ConfigData\\bysoft_par.json. Suhteline tee on ConfigData suhtes."] = "Empty = ConfigData\\bysoft_par.json. A relative path is relative to ConfigData.",
        ["Loe PAR-id"] = "Read PARs",
        ["Loeb masina PAR-failid ja reeglistikud taustal (ainult lugemine), näitab kokkuvõtet ja asendab kinnitusel PAR-vahemälus selle masina read."] =
            "Reads the machine's PAR files and rule sets in the background (read only), shows a summary and on confirmation replaces this machine's rows in the PAR cache.",
        ["PAR-TABEL (bysoft_par.json rows, masina read)"] = "PAR TABLE (bysoft_par.json rows, the machine's rows)",
        ["Perekond"] = "Family", ["Paksus mm"] = "Thickness mm", ["Komplekt S"] = "Set S", ["Kiirus mm/min"] = "Speed mm/min", ["Fail"] = "File",
        ["Salvesta PAR-tabel"] = "Save PAR table",
        ["Kirjutab PAR-vahemälu (kiirus > 0, torge ≥ 0) atomaarselt varukoopiaga ja laeb kalibreeringu uuesti."] = "Writes the PAR cache (speed > 0, pierce ≥ 0) atomically with a backup and reloads the calibration.",
        ["PAR-MUDEL (cut_time_calibration.json par_model, masina kaupa)"] = "PAR MODEL (cut_time_calibration.json par_model, per machine)",
        ["t = Σ [ L/(k_v·v_S) + tp_S + c_pierce + nurgad·v_S/a_corner + v_S/a_start + c_contour ] + c_part. Tühjad väljad = masinal PAR-mudelit pole (PAR-allikas ei kehti)."] =
            "t = Σ [ L/(k_v·v_S) + tp_S + c_pierce + corners·v_S/a_corner + v_S/a_start + c_contour ] + c_part. Empty fields = the machine has no PAR model (the PAR source does not apply).",
        ["k_v (PAR kiiruse kordaja, 0,3–3)"] = "k_v (PAR speed factor, 0.3–3)", ["a_corner m/s² (0,1–100)"] = "a_corner m/s² (0.1–100)", ["a_start m/s² (0,1–100)"] = "a_start m/s² (0.1–100)",
        ["c_pierce s/kontuur (0–10)"] = "c_pierce s/contour (0–10)", ["c_contour s/kontuur (0–10)"] = "c_contour s/contour (0–10)", ["c_part s/detail (0–60)"] = "c_part s/part (0–60)",
        ["KALIBREERINGU KIHID (cut_time_calibration.json entries, masina kaupa)"] = "CALIBRATION LAYERS (cut_time_calibration.json entries, per machine)",
        ["Kiht = perekond × gaas × paksus. Muudetavad: kiirus mm/min (> 0), torge s ja detaili aeg s (≥ 0), „Väljas” (disabled = kiht jäetakse vahele, järjekord läheb järgmise allika juurde)."] =
            "Layer = family × gas × thickness. Editable: speed mm/min (> 0), pierce s and part time s (≥ 0), „Off” (disabled = the layer is skipped and the order moves to the next source).",
        ["Detaili aeg s"] = "Part time s", ["n"] = "n", ["MdAPE %"] = "MdAPE %", ["Väljas"] = "Off",
        ["Salvesta kalibreering"] = "Save calibration",
        ["Kirjutab kihid ja PAR-mudeli cut_time_calibration.json-i (tundmatud võtmed jäävad, atomaarne, varukoopia) ja laeb tabeli uuesti."] =
            "Writes the layers and the PAR model to cut_time_calibration.json (unknown keys are kept, atomic, backup) and reloads the table.",
        ["Loeb tarnitud ConfigDefaults\\cut_time_calibration.json-i ja taastab valitud masina kirjed või terve faili (küsitakse)."] =
            "Reads the shipped ConfigDefaults\\cut_time_calibration.json and restores the selected machine's entries or the whole file (you are asked).",
        ["Impordi kalibreering…"] = "Import calibration…",
        ["Asendab valitud masina kirjed JSON-failist (sama machine_id, kihid unikaalsed)."] = "Replaces the selected machine's entries from a JSON file (same machine_id, unique layers).",
        ["Lehe aeg sobitusel s (sheet_time_s, ainult lugemiseks)"] = "Sheet time in the fit s (sheet_time_s, read only)",
        ["PAR-kihi täpsus (par_accuracy, ainult lugemiseks)"] = "PAR layer accuracy (par_accuracy, read only)",

        // human_factor.json toimingud
        ["INIMFAKTOR JA TÖÖ KOGUAEG (human_factor.json): plokid 5–8 ja 10"] = "HUMAN FACTOR AND TOTAL JOB TIME (human_factor.json): blocks 5–8 and 10",
        ["Salvesta inimfaktor"] = "Save human factor",
        ["Kontrollib plokkide 5–8 ja 10 väljad ja kirjutab human_factor.json-i (atomaarne, varukoopia). Masina erand salvestab ainult üldisest erinevad väljad."] =
            "Checks the fields of blocks 5–8 and 10 and writes human_factor.json (atomic, backup). A machine override saves only the fields that differ from the general ones.",
        ["Kinnita inimfaktori ajad"] = "Confirm human factor times",
        ["Täidab updated_by (Windowsi kasutaja) ja updated (tänane kuupäev) ja salvestab. Kinnitamata aegu Monitori xlsx-i ei lisata."] =
            "Fills updated_by (Windows user) and updated (today) and saves. Unconfirmed times are not added to the Monitor xlsx.",
        ["Ekspordi inimfaktor…"] = "Export human factor…",
        ["Kirjutab salvestatud human_factor.json-i valitud faili (kontroll enne kirjutust)."] = "Writes the saved human_factor.json to the chosen file (checked before writing).",
        ["Impordi inimfaktor…"] = "Import human factor…",
        ["Kontrollib faili (skeem, vahemikud) ja asendab human_factor.json-i varukoopiaga; vigast faili ei impordita."] = "Checks the file (schema, ranges) and replaces human_factor.json with a backup; an invalid file is not imported.",

        // Plokk 5
        ["5. Masinapoolne aeg (human_factor.json machines.<id>.machine_side)"] = "5. Machine-side time (human_factor.json machines.<id>.machine_side)",
        ["Lehe tsükkel ja detailidevaheline aeg on MASINAAEG (mitte inimfaktor): masinaaeg = Σ puhas lõikeaeg + lehti × lehe tsükkel + Σ q × detailidevaheline aeg + detailitüüpe × seadistus."] =
            "The sheet cycle and the time between parts are MACHINE TIME (not human factor): machine time = Σ net cutting time + sheets × sheet cycle + Σ q × time between parts + part types × setup.",
        ["Lehe tsükkel s lehe kohta (sheet_cycle_s, 0–600)"] = "Sheet cycle s per sheet (sheet_cycle_s, 0–600)",
        ["Automaatlaadimine ja paletivahetus: Disc 28 s, Laser 1 38 s, Fiiber 52 s, Star 12 0 s, Gaas 0 s (TruTops Calculate'i mall 30 s, K8)."] =
            "Automatic loading and pallet change: Disc 28 s, Laser 1 38 s, Fiiber 52 s, Star 12 0 s, Gaas 0 s (TruTops Calculate template 30 s, K8).",
        ["Detailidevaheline aeg s tüki kohta (between_parts_s, 0–60)"] = "Time between parts s per piece (between_parts_s, 0–60)",
        ["[L] korpuse tükiekvivalent: disc 0,36, laser1 0,44, gaas 0,38 s; Bystronicu kalibreering sisaldab seda (0)."] =
            "[L] corpus piece equivalent: disc 0.36, laser1 0.44, gaas 0.38 s; the Bystronic calibration includes it (0).",
        ["Paletivahetaja (pallet_changer)"] = "Pallet changer (pallet_changer)",
        ["jah = masin vahetab paleti, inimtegevused ei blokeeri masinat; ei/teadmata = käsitsi laadimine blokeerib ja lehe tsükkel on 0."] =
            "yes = the machine changes the pallet, human activities do not block the machine; no/unknown = manual loading blocks and the sheet cycle is 0.",
        ["jah"] = "yes", ["ei"] = "no", ["teadmata"] = "unknown",
        ["Automaatne laadur – inimese lehe peale panemist ei arvestata (auto_loader)"] = "Automatic loader – no human sheet loading is counted (auto_loader)",
        ["Nt LiftMaster: masin laeb ise, sheet_load = 0 (rida jääb nähtavaks märkega). Vaikimisi väljas (K11)."] = "E.g. LiftMaster: the machine loads itself, sheet_load = 0 (the line stays visible with a note). Off by default (K11).",
        ["Lehe tsükkel ka käsitsi laadimisel (sheet_cycle_with_manual_load)"] = "Sheet cycle also with manual loading (sheet_cycle_with_manual_load)",
        ["Paletivahetajata masinal arvestatakse lehe tsükkel ikkagi masinaajas."] = "On a machine without a pallet changer the sheet cycle is still counted in the machine time.",

        // Plokk 6
        ["6. Inimfaktor – tegevused, tingimused ja masina režiim"] = "6. Human factor – activities, conditions and machine mode",
        ["Masin arvutab 2.7.15 valemiga (legacy-režiim): N_lehed × (peale + maha + puhastus + paletivahetus) + Σ q × detaili s / 60."] =
            "The machine calculates with the 2.7.15 formula (legacy mode): N_sheets × (load + unload + clean + pallet change) + Σ q × part s / 60.",
        ["Legacy-väärtused on 2.7.15 machines.json handling_* ajad; muutmisel kirjutatakse mõlemasse faili. „Vaheta kaalupõhisele” kaardistab need uude mudelisse nii, et esimene tulemus jääb samaks."] =
            "The legacy values are the 2.7.15 machines.json handling_* times; a change is written to both files. „Switch to weight-based” maps them to the new model so that the first result stays the same.",
        ["Lehe pealepanek min"] = "Sheet loading min", ["Mahavõtt + restvõre min"] = "Unloading + skeleton min", ["Laua puhastus min"] = "Table cleaning min",
        ["Paleti/laua vahetus min"] = "Pallet/table change min", ["Detaili käsitsemine s/tk"] = "Part handling s/pc",
        ["Vaheta kaalupõhisele"] = "Switch to weight-based",
        ["Kaardistus ptk 2.6: pealepanek → lehe klasside τ, mahavõtt → restvõre lisaaeg, puhastus → paksusklassid, paletivahetus → lehe tsükkel (masinaaeg), detaili s → lisaaeg detaili kohta. Pärast vahetust machines.json handling_* = 0."] =
            "Mapping ch. 2.6: loading → sheet class τ, unloading → skeleton extra time, cleaning → thickness classes, pallet change → sheet cycle (machine time), part s → extra time per part. After the switch machines.json handling_* = 0.",
        ["Masina režiim (machines.<id>.mode)"] = "Machine mode (machines.<id>.mode)",
        ["Muudan valitud masina erandit (salvestatakse ainult üldisest erinevad väljad; linnukeseta muudan üldist seadistust)"] =
            "Edit the selected machine's override (only fields differing from the general ones are saved; unticked = edit the general configuration)",
        ["Masina plokk kirjutab üldise seadistuse sügavalt üle: objektid võtme kaupa, massiivid (klassid, tingimused, astmed) tervikuna."] =
            "The machine block deeply overrides the general configuration: objects key by key, arrays (classes, conditions, steps) as a whole.",
        ["TEGEVUSED (activities)"] = "ACTIVITIES (activities)",
        ["1. Lehe otsimine laost ja ettevalmistus – min lehetüübi kohta (sheet_search)"] = "1. Finding the sheet in stock and preparation – min per sheet type (sheet_search)",
        ["0–120 min lehetüübi (materjal + paksus + formaat) kohta; vaikimisi 5,0."] = "0–120 min per sheet type (material + thickness + format); default 5.0.",
        ["2. Lehe ettevalmistus masina juures – min lehe kohta (sheet_prepare)"] = "2. Sheet preparation at the machine – min per sheet (sheet_prepare)",
        ["0–60 min lehe kohta; vaikimisi 0,5."] = "0–60 min per sheet; default 0.5.",
        ["3. Lehe peale panemine – lehe klass (sheet_load)"] = "3. Sheet loading – sheet class (sheet_load)",
        ["4. Lehe mahavõtmine – lehe klass, mahavõtu viis (sheet_unload)"] = "4. Sheet unloading – sheet class, unload mode (sheet_unload)",
        ["pick_on_pallet = detailid korjatakse paletilt (lehe mahavõtt 0 min, vihje); whole_sheet = terve leht võetakse maha (lehe klassi aeg)."] =
            "pick_on_pallet = the parts are picked from the pallet (sheet unloading 0 min, hint); whole_sheet = the whole sheet is taken off (sheet class time).",
        ["pick_on_pallet (paletilt)"] = "pick_on_pallet (from the pallet)", ["whole_sheet (terve leht)"] = "whole_sheet (whole sheet)",
        ["5. Restvõre eemaldamine – lehe klass restvõre kaalu järgi (skeleton_remove)"] = "5. Skeleton removal – sheet class by skeleton weight (skeleton_remove)",
        ["6. Laua / lehe koristamine – paksuse järgi, min lehe kohta (table_clean)"] = "6. Table / sheet cleaning – by thickness, min per sheet (table_clean)",
        ["7. Detailide käsitsemine – detaili klass + lisaaeg s detaili kohta (part_handling)"] = "7. Part handling – part class + extra s per part (part_handling)",
        ["0–600 s detaili kohta lisaks klassi ajale; vaikimisi 0."] = "0–600 s per part in addition to the class time; default 0.",
        ["8. Mikrosildade murdmine – s mikrosilla kohta (microjoint_break)"] = "8. Breaking microjoints – s per microjoint (microjoint_break)",
        ["0–60 s mikrosilla kohta (ainult MicrotabsEnabled); vaikimisi 1,0."] = "0–60 s per microjoint (only with MicrotabsEnabled); default 1.0.",
        ["9. Tõsteabivahendi seadistus – min töö kohta, kui mõni detail on klassis lift (lift_setup)"] = "9. Lifting aid setup – min per job when some part is in a lift class (lift_setup)",
        ["0–120 min töö kohta; vaikimisi 3,0."] = "0–120 min per job; default 3.0.",
        ["10. Detailitüüpide sorteerimine – s detailitüübi kohta lehel (part_sort, vaikimisi väljas)"] = "10. Sorting part types – s per part type per sheet (part_sort, off by default)",
        ["0–600 s detailitüübi kohta lehel; vaikimisi 0."] = "0–600 s per part type per sheet; default 0.",
        ["Laua puhastus paksuse järgi (table_clean.by_thickness): esimene rida, mille „kuni mm” ≥ paksus; viimasel real tühi = piiramatu."] =
            "Table cleaning by thickness (table_clean.by_thickness): the first row whose „up to mm” ≥ thickness; empty on the last row = unlimited.",
        ["Kuni mm"] = "Up to mm", ["min lehe kohta"] = "min per sheet", ["+ Lisa aste"] = "+ Add step",
        ["Süvapuhastus min (deep_clean_min, 0–120)"] = "Deep cleaning min (deep_clean_min, 0–120)",
        ["iga N lehe järel (deep_clean_every_sheets, 0–10 000)"] = "every N sheets (deep_clean_every_sheets, 0–10 000)",
        ["TINGIMUSED (conditions): sobiva tingimuse korral korrutatakse tegevuse aeg teguriga ja lisatakse s ühiku kohta"] =
            "CONDITIONS (conditions): when a condition matches, the activity time is multiplied by the factor and s per unit is added",
        ["Materjalirühm"] = "Material group", ["Kaal min kg"] = "Weight min kg", ["Kaal max kg"] = "Weight max kg", ["Tegevus"] = "Activity",
        ["Tegur"] = "Factor", ["Lisa s"] = "Add s", ["+ Lisa tingimus"] = "+ Add condition",

        // Plokk 7
        ["7. Kaaluklassid (sheet_classes, part_classes)"] = "7. Weight classes (sheet_classes, part_classes)",
        ["Klass on esimene, mille max kg ≥ kaal (viimasel klassil tühi = piiramatu); kui suurim mõõt ületab „suurim mõõt mm”, võetakse järgmine klass. Inimesi annab inimminutid τ·p."] =
            "The class is the first whose max kg ≥ weight (empty on the last class = unlimited); when the largest dimension exceeds „largest dimension mm”, the next class is taken. Persons give the person minutes τ·p.",
        ["LEHE KLASSID (peale panemine, mahavõtt, restvõre) – τ min lehe kohta"] = "SHEET CLASSES (loading, unloading, skeleton) – τ min per sheet",
        ["Id"] = "Id", ["Nimetus"] = "Name", ["Max kg"] = "Max kg", ["Suurim mõõt mm"] = "Largest dimension mm", ["Inimesi"] = "Persons",
        ["τ min"] = "τ min", ["Tõsteabivahend"] = "Lifting aid", ["+ Lisa klass"] = "+ Add class",
        ["DETAILI KLASSID (detailide käsitsemine) – τ s tüki kohta"] = "PART CLASSES (part handling) – τ s per piece",
        ["τ s/tk"] = "τ s/pc",

        // Plokk 8
        ["8. Lehtede hinnang enne nestingut (estimate)"] = "8. Sheet estimate before nesting (estimate)",
        ["Lehtede arv (sheet_count_mode)"] = "Sheet count (sheet_count_mode)",
        ["ceil = täisarv lehti (ülespoole); fractional = murdarv (lehe tegevused × N_lehed)."] = "ceil = a whole number of sheets (rounded up); fractional = a fraction (sheet activities × N_sheets).",
        ["ceil (täisarv)"] = "ceil (whole number)", ["fractional (murdarv)"] = "fractional (fraction)",
        ["Üldine vaikeleht W×H (default_sheet)"] = "General default sheet W×H (default_sheet)",
        ["Nt 3000x1500; kasutatakse, kui masinal vaikelehti pole."] = "E.g. 3000x1500; used when the machine has no default sheets.",
        ["Mahtuvuse kontroll (bbox_check)"] = "Fit check (bbox_check)",
        ["N_bbox = Σ q/k, k = mitu detaili lehele mahub; detail, mis ei mahu → hoiatus ja lõppkontroll H16."] = "N_bbox = Σ q/k, k = how many parts fit on the sheet; a part that does not fit → warning and final check H16.",
        ["Kasutus paksuse järgi (utilization_by_thickness): η % lehe pindalast, esimene rida mille „kuni mm” ≥ paksus."] =
            "Utilization by thickness (utilization_by_thickness): η % of the sheet area, the first row whose „up to mm” ≥ thickness.",
        ["Kasutus %"] = "Utilization %",
        ["MASINA VAIKELEHED (machines.<id>.estimate.default_sheets): esimene rida mille „kuni mm” ≥ paksus"] = "MACHINE DEFAULT SHEETS (machines.<id>.estimate.default_sheets): the first row whose „up to mm” ≥ thickness",
        ["Laius mm"] = "Width mm", ["Kõrgus mm"] = "Height mm", ["+ Lisa leht"] = "+ Add sheet",

        // Plokk 9
        ["9. Näidisarvutus (JobTime, ei salvestu)"] = "9. Sample calculation (JobTime, not saved)",
        ["Elav arvutus valitud masina ja plokkide 5–8 (salvestamata) väärtustega: kaal/tk, klassid, iga tegevuse minutid, masinaaeg ja koguaeg. Leht on antud eraldi (masina vaikelehte ei kasutata)."] =
            "A live calculation with the selected machine and the (unsaved) values of blocks 5–8: weight/pc, classes, minutes per activity, machine time and total time. The sheet is given separately (the machine's default sheet is not used).",
        ["Materjal (tihedus g/cm³)"] = "Material (density g/cm³)", ["Kogus tk"] = "Quantity pcs", ["Leht W×H mm"] = "Sheet W×H mm",
        ["Jüri näide 1"] = "Jüri's example 1", ["10 × 100×100×2 mm AlMg3, leht 3000×1500 → inimfaktor 9,3 min."] = "10 × 100×100×2 mm AlMg3, sheet 3000×1500 → human factor 9.3 min.",
        ["Jüri näide 2"] = "Jüri's example 2", ["10 × 1000×1000×10 mm must teras, leht 3000×1500 → inimfaktor 53,0 min (4 lehte)."] = "10 × 1000×1000×10 mm mild steel, sheet 3000×1500 → human factor 53.0 min (4 sheets).",
        ["Arvuta uuesti"] = "Recalculate",
        ["Inimfaktor Σ τ"] = "Human factor Σ τ", ["Masinaaeg"] = "Machine time", ["Töö koguaeg"] = "Total job time", ["Inimminutid Σ τ·p"] = "Person minutes Σ τ·p",
        ["Rida"] = "Line", ["Ühikud"] = "Units", ["Klass"] = "Class", ["Minutid"] = "Minutes", ["Inimmin"] = "Person min",

        // Plokk 10
        ["10. Väljundid, hind ja lõppkontroll"] = "10. Outputs, price and final check",
        ["VÄLJUNDID (settings.json, salvestuvad automaatselt)"] = "OUTPUTS (settings.json, saved automatically)",
        ["Töö koguaeg hinda (total_time_in_price)"] = "Total job time into the price (total_time_in_price)",
        ["Vaikimisi väljas = 2.7.15 hind. Sees: operaatori kulu arvutatakse masinaaja + inimfaktori järgi (ptk 3)."] = "Off by default = the 2.7.15 price. On: the operator cost is calculated from machine time + human factor (ch. 3).",
        ["HIND (human_factor.json pricing)"] = "PRICE (human_factor.json pricing)",
        ["Inimminutite tegur % (operator_factor_pct, 0–200)"] = "Person minutes factor % (operator_factor_pct, 0–200)",
        ["Inimminutid × tegur/100 operaatori kulus; 100 = muutmata."] = "Person minutes × factor/100 in the operator cost; 100 = unchanged.",
        ["Blokeeriv aeg masina tunnihinnaga (blocking_to_machine_rate)"] = "Blocking time at the machine hourly rate (blocking_to_machine_rate)",
        ["Paletivahetajata masinal blokeerivad inimtegevused masinat: see aeg hinnatakse masina tunnihinnaga."] = "On a machine without a pallet changer human activities block the machine: that time is priced at the machine hourly rate.",
        ["Inimeste arv inimminutites (count_persons)"] = "Number of persons in person minutes (count_persons)",
        ["Sees: inimminutid = τ × inimesi (kahe inimese klass loeb kaks korda); väljas: inimminutid = τ."] = "On: person minutes = τ × persons (a two-person class counts twice); off: person minutes = τ.",
        ["LÕPPKONTROLL (human_factor.json final_check)"] = "FINAL CHECK (human_factor.json final_check)",
        ["on_change = aken avaneb sisendi muutusel; always = alati; warnings_only = ainult hoiatuste korral. Väljalülitust ei ole."] =
            "on_change = the window opens when the input changes; always = always; warnings_only = only with warnings. There is no off switch.",
        ["on_change (muutusel)"] = "on_change (on change)", ["always (alati)"] = "always (always)", ["warnings_only (ainult hoiatustega)"] = "warnings_only (warnings only)",
        ["Lõppkontrolli režiim (mode)"] = "Final check mode (mode)",
        ["Kohustuslikud valikud (require): materjal ja paksus on alati kohustuslikud, neid ei saa eemaldada."] = "Required selections (require): material and thickness are always required and cannot be removed.",
        ["materjal"] = "material", ["paksus"] = "thickness", ["masin"] = "machine", ["gaas"] = "gas", ["kogus"] = "quantity",
        ["Näita ka (also_show):"] = "Also show (also_show):",
        ["lõikeaja allikas"] = "cutting time source", ["lehe formaat"] = "sheet format", ["rasked detailid"] = "heavy parts",
        ["Raske detaili klass (heavy_part_warn_class)"] = "Heavy part class (heavy_part_warn_class)",
        ["Detail selles või raskemas klassis annab lõppkontrollis raske detaili hoiatuse (vaikimisi P3)."] = "A part in this or a heavier class gives a heavy part warning in the final check (default P3).",
        ["2.7.15 aeg võrdluseks (show_legacy_time)"] = "2.7.15 time for comparison (show_legacy_time)",
        ["Üleminekuaeg: lõppkontrolli aken näitab ka 2.7.15 profiili aega."] = "Transition period: the final check window also shows the 2.7.15 profile time.",
        ["Failinime mustrid (filename_patterns, H20): regulaaravaldis failinimel annab materjali või paksuse (liik material / thickness)."] =
            "File name patterns (filename_patterns, H20): a regex on the file name gives the material or thickness (kind material / thickness).",
        ["Regex"] = "Regex", ["Liik"] = "Kind", ["+ Lisa muster"] = "+ Add pattern",

        // Plokk 11
        ["11. Seadete pakett ja varukoopiad"] = "11. Settings package and backups",
        ["Samad toimingud mis vahekaardil „Server ja failid” (kogu ConfigData kaust zip-failina eelvaate, kontrolli ja automaatse varukoopiaga; paroole ega serveri võtit paketis ei ole)."] =
            "The same actions as on the „Server ja failid” tab (the whole ConfigData folder as a zip with preview, checks and an automatic backup; no passwords or server key in the package).",

        // Masinad leht (inimfaktori plokk ainult lugemiseks)
        ["Inimfaktori ajad on human_factor.json-is ja neid muudetakse Seadetes; siin on need ainult lugemiseks."] = "The human factor times are in human_factor.json and are edited in Settings; here they are read only.",
        ["Seaded → Lõikeaeg ja inimfaktor"] = "Settings → Cutting time and human factor",
        ["Avab Seadete vahekaardi „Lõikeaeg ja inimfaktor” valitud masinaga."] = "Opens the Settings tab „Cutting time and human factor” with the selected machine.",
        ["Masin arvutab 2.7.15 valemiga (legacy-režiim): allolevad ajad kehtivad."] = "The machine calculates with the 2.7.15 formula (legacy mode): the times below apply.",
        ["Masin arvutab kaalupõhise mudeliga (human_factor.json): allolevad 2.7.15 ajad on 0."] = "The machine calculates with the weight-based model (human_factor.json): the 2.7.15 times below are 0.",

        // Lõikeparameetrite leht (LST-import)
        ["⬆  Impordi LTT LST-failidest…"] = "⬆  Import LTT from LST files…",
        ["Loeb masinate LST-failid (Seaded → Lõikeaeg ja inimfaktor → LST kaust) ainult lugemiseks ja teeb kohaliku tabeli ConfigData\\ltt_lst.json (Laser 1 LTT). Enne salvestamist näidatakse kokkuvõtet. Serverirežiimis keelatud."] =
            "Reads the machines' LST files (Settings → Cutting time and human factor → LST folder) read-only and makes the local table ConfigData\\ltt_lst.json (Laser 1 LTT). A summary is shown before saving. Not available in server mode.",
        ["Katkestab LST-failide lugemise; midagi ei salvestata."] = "Cancels reading the LST files; nothing is saved.",
    };

    private static readonly (string Prefix, string Translation)[] Prefixes2716Settings =
    {
        ("Praegu: profiil 2.7.15", "Current: profile 2.7.15"),
        ("Praegu: profiil 2.7.16", "Current: profile 2.7.16"),
        ("Järjekord masinal ", "Order on machine "),
        ("Ei salvestatud: ", "Not saved: "),
        ("Paranda punasega märgitud väljad", "Correct the fields marked in red"),
        ("Hoiatus: ", "Warning: "),
        ("Serverirežiimis tulevad LTT tabelid serverist", "In server mode the LTT tables come from the server"),
        ("LST-failidest ei leitud ühtegi LTT tabelit.", "No LTT table was found in the LST files."),
        ("Salvestada kohalikku faili ConfigData\\ltt_lst.json?", "Save to the local file ConfigData\\ltt_lst.json?"),
        ("Taastada masina ", "Restore machine "),
        ("Vahetada masin ", "Switch machine "),
        ("Asenda human_factor.json failiga ", "Replace human_factor.json with file "),
        ("Faili ei imporditud – praegune human_factor.json jääb alles.", "The file was not imported – the current human_factor.json is kept."),
        ("Kalibreeringut ei imporditud:", "The calibration was not imported:"),
        ("Taastada tarnitud kalibreering", "Restore the shipped calibration"),
        ("PAR-kaust ja reeglistike kaust peavad olema seatud.", "The PAR folder and the rule set folder must be set."),
        ("LST kaust on seadmata", "The LST folder is not set"),
    };
}
