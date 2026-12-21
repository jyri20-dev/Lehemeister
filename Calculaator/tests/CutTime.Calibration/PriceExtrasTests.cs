using System.Text.Json;
using FinestSteelCalculator.Core.Models;
using FinestSteelCalculator.Infrastructure.Services;

/// <summary>
/// 2.7.16 töö koguaeg hinnas (w2-total-ui, spetsifikatsioon ptk 3 „Hind”): <c>PricingService.Calculate(..., int quantity, ...)</c>
/// valikulised parameetrid <c>extraMachineMinPerPart</c>, <c>extraPersonMinPerPart</c>, <c>operatorFactorPct</c>, <c>extraBlockingMinPerPart</c>.
/// <list type="bullet">
/// <item>lisaminutid 0 → kõik väljad (sh <c>TotalPriceEur</c>, <c>OperatorCostEur</c>) bitt-täpselt samad mis ilma parameetriteta, kõigil
///   masinatel, operaatori tunnihind 0 ja 30 €/h;</item>
/// <item>tunnihind 30, aktiivsus 50 %, inimminutid 2 → operaatori kulu + 2 · 1,00 · 30/60 = 1,00 € (enne üldkulusid ja marginaali);</item>
/// <item>masina lisaminut 1 → masina kulu + <c>HourlyRate</c>/60 (ka gaas ja kulumaterjalid oma tunnihinnaga);</item>
/// <item>legacy inimfaktor s/tk ei lisandu teist korda, operaatori tegur ja blokeeriv aeg;</item>
/// <item>boost-mudel klassiga „size”: allikatekstis pole „reeglistik puudub, klass 5×t/15×t” (aeg sama).</item>
/// </list>
/// </summary>
internal static class PriceExtrasTests
{
    public static void Run(Action<bool, string> check, IReadOnlyList<TechnologyRule> rules, IReadOnlyDictionary<string, MachineConfig> machines,
        CutTimeCalibration cal)
    {
        MaterialConfig Mat(string group, string mark, double t) =>
            new() { Key = $"{group}__{mark}__{t}", Group = group, Mark = mark, ThicknessMm = t, Density = 7.85, PricePerKg = 1.2 };
        var parts = new (double W, double H, double Area, double Perim, double T, int Pierces, int Qty, MaterialConfig Mat)[]
        {
            (300, 200, 52_000, 1_400, 3, 4, 1, Mat("must_teras", "S355", 3)),
            (1000, 1000, 1_000_000, 4_000, 10, 1, 10, Mat("must_teras", "S355", 10)),
            (120, 80, 8_900, 520, 2, 3, 7, Mat("roostevaba", "1.4301", 2)),
            (500, 250, 110_000, 1_900, 4, 6, 3, Mat("alumiinium", "AW5754", 4)),
        };
        string J(CalcResult r) => JsonSerializer.Serialize(r);
        CalcResult Price(MachineConfig m, AppSettings s, (double W, double H, double Area, double Perim, double T, int Pierces, int Qty, MaterialConfig Mat) p,
            double em = 0, double ep = 0, double factor = 100, double blocking = 0, bool noArgs = false)
            => noArgs
                ? PricingService.Calculate(p.W, p.H, p.Area, p.Perim, p.T, p.Pierces, p.Qty, p.Mat, m, s, rules, cal, "")
                : PricingService.Calculate(p.W, p.H, p.Area, p.Perim, p.T, p.Pierces, p.Qty, p.Mat, m, s, rules, cal, "",
                    extraMachineMinPerPart: em, extraPersonMinPerPart: ep, operatorFactorPct: factor, extraBlockingMinPerPart: blocking);

        // ── (a) lisaminutid 0 → bitt-täpselt nagu ilma parameetriteta (kõik masinad, tunnihind 0 ja 30, aktiivsus 100 ja 50) ─────
        int vectors = 0, diffs = 0, reapplyDiffs = 0;
        foreach (var machine in machines.Values)
            foreach (double rate in new[] { 0.0, 30.0 })
                foreach (int activity in new[] { 100, 50 })
                    foreach (double handling in new[] { 0.0, 45.0 })
                    {
                        var m = Clone(machine);
                        m.ActivityFactorPct = activity;
                        m.HandlingPerPartS = handling;
                        var s = new AppSettings { OperatorHourlyRate = rate, OverheadPct = 12, MarginPct = 18 };
                        foreach (var p in parts)
                        {
                            vectors++;
                            var baseline = Price(m, s, p, noArgs: true);
                            var zero = Price(m, s, p, 0, 0);
                            var zeroFactor = Price(m, s, p, 0, 0, factor: 35, blocking: 0);
                            if (J(baseline) != J(zero) || J(baseline) != J(zeroFactor)
                                || baseline.TotalPriceEur != zero.TotalPriceEur || baseline.OperatorCostEur != zero.OperatorCostEur)
                                diffs++;
                            // Teine käik (ApplyQuantityCosts sama tulemuse peale) ei muuda midagi.
                            var again = PricingService.ApplyQuantityCosts(baseline.Clone(), p.Qty, m, s);
                            if (J(again) != J(baseline)) reapplyDiffs++;
                        }
                    }
        check(vectors == machines.Count * 8 * parts.Length && diffs == 0,
            $"PriceExtras (a): lisaminutid 0 → CalcResult bitt-täpselt sama mis ilma parameetriteta ({vectors} vektorit: {machines.Count} masinat × tunnihind 0/30 € × aktiivsus 100/50 % × handling 0/45 s; erinevusi {diffs})");
        check(reapplyDiffs == 0, $"PriceExtras (a): ApplyQuantityCosts sama tulemuse peale on idempotentne ({vectors} vektorit, erinevusi {reapplyDiffs})");
        var plain = Price(machines["disc"], new AppSettings(), parts[0]);
        check(plain.ExtraMachineMin == 0 && plain.ExtraPersonMin == 0, "PriceExtras (a): lisaminutiteta ExtraMachineMin = ExtraPersonMin = 0");

        // ── (b) tunnihind 30 €/h, aktiivsus 50 %, inimminutid 2 → operaatori kulu + 1,00 € ────────────────────────────────
        var disc = Clone(machines["disc"]);
        disc.ActivityFactorPct = 50;
        disc.HandlingPerPartS = 0;
        var s30 = new AppSettings { OperatorHourlyRate = 30, OverheadPct = 10, MarginPct = 20, MinPartPrice = 0 };
        var p0 = parts[1];
        var b0 = Price(disc, s30, p0);
        var b2 = Price(disc, s30, p0, 0, 2);
        double opDelta = b2.OperatorCostEur - b0.OperatorCostEur;
        check(Math.Abs(opDelta - 1.00) <= 2e-4 && Math.Abs(b2.NetCostEur - b0.NetCostEur - 1.00) <= 2e-4
              && Math.Abs(b2.TotalPriceEur - b0.TotalPriceEur - 1.00 * 1.10 * 1.20) <= 5e-4
              && b2.CutCostEur == b0.CutCostEur && b2.ExtraPersonMin == 2 && b2.ExtraMachineMin == 0,
            $"PriceExtras (b): 30 €/h, aktiivsus 50 %, inimminutid 2 → operaatori kulu +{opDelta:0.0000} € (oodatud 2 · 1,00 · 30/60 = 1,00), neto +1,00, hind +1,00 · 1,10 · 1,20");

        // ── (c) masina lisaminut 1 → masina kulu + HourlyRate/60 (gaas, kulumaterjalid oma tunnihinnaga) ────────────────────
        var rated = Clone(machines["disc"]);
        rated.HandlingPerPartS = 0;
        rated.GasHourlyRate = 12;
        rated.ConsumablesHourlyRate = 6;
        var s0 = new AppSettings { OperatorHourlyRate = 0 };
        var c0 = Price(rated, s0, p0);
        var c1 = Price(rated, s0, p0, 1, 0);
        check(Math.Abs(c1.CutCostEur - c0.CutCostEur - rated.HourlyRate / 60.0) <= 1e-4
              && Math.Abs(c1.GasCostEur - c0.GasCostEur - 12 / 60.0) <= 1e-4
              && Math.Abs(c1.ConsumablesCostEur - c0.ConsumablesCostEur - 6 / 60.0) <= 1e-4
              && c1.OperatorCostEur == 0 && c0.OperatorCostEur == 0 && c1.CutTimeMin == c0.CutTimeMin && c1.ExtraMachineMin == 1,
            $"PriceExtras (c): masina lisaminut 1 → lõikamise kulu +{c1.CutCostEur - c0.CutCostEur:0.0000} € (HourlyRate/60 = {rated.HourlyRate / 60.0:0.0000}), gaas +0,2, kulumaterjalid +0,1; lõikeaeg sama");
        var c1op = Price(disc, s30, p0, 1, 0);
        check(Math.Abs(c1op.OperatorCostEur - b0.OperatorCostEur - 1 * 0.5 * 30 / 60.0) <= 2e-4,
            "PriceExtras (c): masina lisaminut 1 läheb ka operaatori masinaaja ossa (1 · 50 % · 30/60 = 0,25 €)");

        // ── (d) legacy inimfaktor s/tk ei lisandu teist korda (inimminutid sisaldavad seda juba) ─────────────────────────────
        var handled = Clone(disc);
        handled.HandlingPerPartS = 30; // HumanFactorMin 0,5 min/tk
        var d0 = Price(handled, s30, p0);
        var d2 = Price(handled, s30, p0, 0, 2);
        double machineMin = d0.CutTimeMin + handled.SetupTimeMin / p0.Qty;
        check(Math.Abs(d0.OperatorCostEur - (machineMin + 0.5) * 0.5 * 30 / 60.0) <= 1e-4
              && Math.Abs(d2.OperatorCostEur - (machineMin * 0.5 + 2) * 30 / 60.0) <= 1e-4 && d2.HumanFactorMin == 0.5,
            $"PriceExtras (d): lüliti väljas (masinaMin + inimfaktor 0,5) · 50 % · 30/60; sees (masinaMin · 50 % + 2 · 100 %) · 30/60 – legacy s/tk ei lisandu ({d0.OperatorCostEur:0.0000} → {d2.OperatorCostEur:0.0000} €)");

        // ── (e) operaatori tegur (pricing.operator_factor_pct) ja (f) blokeeriv inimaeg masina tunnihinnaga ─────────────────
        var e50 = Price(disc, s30, p0, 0, 2, factor: 50);
        check(Math.Abs(e50.OperatorCostEur - b0.OperatorCostEur - 2 * 0.5 * 30 / 60.0) <= 2e-4,
            "PriceExtras (e): operaatori tegur 50 % → inimminutite osa pool (2 · 0,5 · 30/60 = 0,50 €)");
        var f1 = Price(disc, s30, p0, 1, 2, blocking: 1);
        check(Math.Abs(f1.CutCostEur - b2.CutCostEur - disc.HourlyRate / 60.0) <= 1e-4 && Math.Abs(f1.OperatorCostEur - b2.OperatorCostEur) <= 1e-4,
            "PriceExtras (f): blokeeriv inimaeg 1 min masina lisades → masina kulu +HourlyRate/60, operaatori kulu sama (inimene on inimminutites)");
        var neg = Price(disc, s30, p0, -3, double.NaN);
        check(neg.ExtraMachineMin == 0 && neg.ExtraPersonMin == 0 && neg.CutCostEur == b0.CutCostEur
              && Math.Abs(neg.OperatorCostEur - b0.OperatorCostEur) <= 1e-4,
            "PriceExtras (f): negatiivne või NaN lisaaeg loetakse 0-ks (masina ega operaatori kulu ei vähene)");

        // ── (g) boost-mudel klassiga size: „reeglistik puudub, klass 5×t/15×t” jääb ära, aeg ei muutu ───────────────────────
        var table = SyntheticLtt(out var lstTable);
        var ss4 = new MaterialConfig { Key = "ss4", Group = "roostevaba", Mark = "1.4301", ThicknessMm = 4, Density = 7.9 };
        var emptyRules = new TruTopsRules();
        MachineConfig Tc41(string model, string classMode = "", string source = LttTableSources.Rpt)
        {
            var m = new MachineConfig { Id = "disc", Name = "Disc", HourlyRate = 100, LttGroup = "TC41", LttPowerW = 8000, LttModel = model, LttTableSource = source };
            if (classMode.Length > 0) m.LttClassMode = classMode;
            return m;
        }
        CalcResult Ltt(MachineConfig m, TruTopsRules? rr)
            => PricingService.Calculate(200, 100, 18_000, 700, 4, 3, 1, ss4, m, new AppSettings(), rules, null, "", table, null, rr);
        var calcNoRule = Ltt(Tc41(LttModels.Calculate), emptyRules);
        var boostSize = Ltt(Tc41(LttModels.Boost), emptyRules);
        var boostSizeNoFile = Ltt(Tc41(LttModels.Boost), null);
        var boostArea = Ltt(Tc41(LttModels.Boost, LttClassModes.RulesArea), emptyRules);
        var boostLst = Ltt(Tc41(LttModels.Boost, source: LttTableSources.Lst), emptyRules);
        check(calcNoRule.CutTimeLtt && calcNoRule.CutTimeSource.Contains("; reeglistik puudub, klass 5×t/15×t"),
            $"PriceExtras (g): calculate-mudel, reeglistik puudub → märkus alles (2.7.15): {calcNoRule.CutTimeSource}");
        check(boostSize.CutTimeLtt && !boostSize.CutTimeSource.Contains("reeglistik puudub") && !boostSize.CutTimeSource.Contains("5×t/15×t")
              && boostSize.CutTimeMin == boostSizeNoFile.CutTimeMin && boostSize.CutTimeSource == boostSizeNoFile.CutTimeSource,
            $"PriceExtras (g): boost + klass size → märkust „reeglistik puudub, klass 5×t/15×t” pole, aeg ja tekst nagu reeglistikufailita: {boostSize.CutTimeSource}");
        check(boostLst.CutTimeLtt && boostLst.LttRowId == 9_000_001 && !boostLst.CutTimeSource.Contains("5×t/15×t"),
            $"PriceExtras (g): boost + LST-rida (id 9 000 001) → märkust pole: {boostLst.CutTimeSource}");
        check(boostArea.CutTimeLtt && boostArea.CutTimeSource.Contains("reeglistik puudub, klass 5×t/15×t"),
            "PriceExtras (g): boost + klass rules_area kasutab varureeglit 5×t/15×t → märkus jääb");
        _ = lstTable;
    }

    private static MachineConfig Clone(MachineConfig m)
        => JsonSerializer.Deserialize<MachineConfig>(JsonSerializer.Serialize(m))!;

    // ── Sünteetiline LTT tabel (TruTopsi ekspordi veerunimed, välja mõeldud väärtused – ükski rida ei korda TRUMPFi tabelit) ──
    private static readonly string[] Names =
    {
        "m_id", "m_bezeichnung", "m_gruppe", "m_laserLeistung", "m_werkstoffName", "m_werkstoff_id", "m_blechdicke", "m_linsenBrennweite",
        "m_duesenDurchmesser", "m_gasspuehlzeit_eins_schn", "m_gasspuehlzeit_schn_eins", "m_schnBeschleuRed", "m_schnBeschleu", "m_schneidgas_id",
        "m_schnittspalt_GK", "m_schnLeistung_GK", "m_schnVorschub_GK", "m_schnDuesenAbstand_GK", "m_schnGasdruck_GK", "m_schnLeistungRed_GK",
        "m_schnVorschubRed_GK", "m_schnDuesenAbstandRed_GK", "m_schnGasdruckRed_GK", "m_schnittspalt_MK", "m_schnLeistung_MK", "m_schnVorschub_MK",
        "m_schnDuesenAbstand_MK", "m_schnGasdruck_MK", "m_schnLeistungRed_MK", "m_schnVorschubRed_MK", "m_schnDuesenAbstandRed_MK", "m_schnGasdruckRed_MK",
        "m_schnittspalt_KK", "m_schnLeistung_KK", "m_schnVorschub_KK", "m_schnDuesenAbstand_KK", "m_schnGasdruck_KK", "m_schnLeistungRed_KK",
        "m_schnVorschubRed_KK", "m_schnDuesenAbstandRed_KK", "m_schnGasdruckRed_KK", "m_einstTNorm", "m_einstDuesenAbstand", "m_einstGasNorm_id",
        "m_einstGasdruckNorm", "m_einstTPCS", "m_einstTRed", "m_einstDuesenAbstandRed", "m_einstGasRed_id", "m_einstGasdruckRed", "m_abdPunktZeit",
        "m_abdDuesenAbstand", "m_abdLeistung", "m_abdVorschub", "m_abdGas_id", "m_abdGasdruck", "m_kennzDuesenAbstand", "m_kennzLeistung",
        "m_kennzVorschub", "m_kennzGas_id", "m_kennzGasdruck", "m_koeDuesenAbstandGeo", "m_koeLeistung", "m_koeVorschubGeo", "m_koeGasGeo_id",
        "m_koeGasdruckGeo", "m_koePunktZeit", "m_koeDuesenAbstandPkt", "m_koeGasPkt_id", "m_koeGasdruckPkt", "m_beschlSonder", "m_einstTSprintLas",
        "m_einstDuesenAbstandPCS", "m_einstGasPCS_id", "m_einstGasdruckPCS", "m_einstTPCSRed", "m_einstDuesenAbstandPCSRed", "m_einstGasPCSRed_id",
        "m_einstGasdruckPCSRed", "m_laserOnly", "m_istInch", "m_ltt_variante", "m_einstTPCS_Tops", "m_einstTPCSRed_Tops", "m_materialStandard", "m_isTubeLtt",
    };

    private static Dictionary<string, string> Row(int id, string name, string vGK, string vKK, string tPcs)
    {
        var r = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in Names)
            r[n] = n.Contains("Zeit") || n.StartsWith("m_einstT") ? "-1000" : "-1";
        r["m_id"] = id.ToString(); r["m_bezeichnung"] = name; r["m_gruppe"] = "TC41"; r["m_laserLeistung"] = "8000";
        r["m_werkstoffName"] = "1.4301"; r["m_werkstoff_id"] = "20002"; r["m_blechdicke"] = "4";
        r["m_linsenBrennweite"] = "7,9"; r["m_duesenDurchmesser"] = "EAA20";
        r["m_gasspuehlzeit_eins_schn"] = "0"; r["m_gasspuehlzeit_schn_eins"] = "0";
        r["m_schnBeschleuRed"] = "6"; r["m_schnBeschleu"] = "6"; r["m_schneidgas_id"] = "2";
        r["m_schnittspalt_GK"] = "0,4"; r["m_schnittspalt_MK"] = "0,4"; r["m_schnittspalt_KK"] = "0,4";
        r["m_schnLeistung_GK"] = "8000"; r["m_schnLeistung_KK"] = "8000";
        r["m_schnVorschub_GK"] = vGK; r["m_schnVorschub_MK"] = "-1"; r["m_schnVorschub_KK"] = vKK;
        r["m_schnDuesenAbstand_GK"] = "1"; r["m_schnGasdruck_GK"] = "12";
        r["m_einstTPCS"] = tPcs; r["m_einstTPCSRed"] = tPcs;
        r["m_einstGasNorm_id"] = "2"; r["m_einstGasPCS_id"] = "2";
        r["m_laserOnly"] = "1"; r["m_istInch"] = "0"; r["m_ltt_variante"] = "1"; r["m_materialStandard"] = "0"; r["m_isTubeLtt"] = "0";
        r["m_beschlSonder"] = "15";
        return r;
    }

    private static CuttingParameterTable Table(IEnumerable<Dictionary<string, string>> rows)
    {
        var cols = Names.Concat(CuttingParameterTable.LstExtraColumns).ToArray();
        var t = new CuttingParameterTable { ColumnNames = cols };
        t.RebuildRows(rows.Select(d => cols.Select(c => d.TryGetValue(c, out var v) ? v : string.Empty).ToArray()));
        t.Fingerprint = t.ComputeFingerprint();
        return t;
    }

    private static CuttingParameterTable SyntheticLtt(out CuttingParameterTable lst)
    {
        var table = Table(new[] { Row(1, "SS040MD0-N2S0-30-2", "17,5", "3", "100") });
        var lstRow = Row(9_000_001, "SS040MD0-N2H0-30-2", "16", "3", "100");
        lstRow["fs_source"] = "LST";
        lst = Table(new[] { lstRow });
        table.Lst = lst;
        return table;
    }
}
