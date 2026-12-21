using System.Windows.Controls;
using FinestSteelCalculator.App.Wpf.Views.Settings;
using FinestSteelCalculator.Core.Models;

/// <summary>
/// 2.7.17 integraator (rühma nc soovitus): Seaded → „Lõikeaeg ja inimfaktor” PAR-mudeli väljade lugemine ei kaota augureeglite
/// tõlgendust (par_model.&lt;masin&gt;.rule_o2_source / rule_upper_bound / rule_diameter), mida vahekaardil ei ole. Ainult mälus,
/// faile ei kirjutata.
/// </summary>
sealed class ParRuleKeepSmoke : ISmokeSection
{
    public string Title => "PAR model fields keep the hole-rule interpretation of the machine (2.7.17 integrator, nc)";

    public void Run(SmokeContext ctx)
    {
        var check = ctx.Check;
        var tab = new CutTimeHumanFactorTab();
        ctx.Exercise(tab);
        var calibration = new CutTimeCalibration();
        calibration.ParModel["star12"] = new BySoftParParams
        {
            KV = 1.1, ACorner = 4, AStart = 4, RuleO2Source = BySoftParParams.O2N2, RuleUpperBound = BySoftParParams.BoundExclusive, RuleDiameter = BySoftParParams.DiameterBBox
        };
        NestSmokeData.Set(tab, "_machine", new MachineConfig { Id = "star12", Name = "Star 12" });
        NestSmokeData.Set(tab, "_calibration", calibration);
        foreach (var (name, value) in new[] { ("TxtParKv", "1,2"), ("TxtParACorner", "4,5"), ("TxtParAStart", "4,5"), ("TxtParCPierce", "0,3"), ("TxtParCContour", "0,2"), ("TxtParCPart", "0,4") })
            ((TextBox)tab.FindName(name)).Text = value;
        var args = new object?[] { null };
        bool ok = NestSmokeData.Invoke(tab, "TryReadParModel", args) is true;
        var model = args[0] as BySoftParParams;
        check(ok && model != null && Math.Abs(model.KV - 1.2) < 1e-9 && model.RuleO2Source == BySoftParParams.O2N2
              && model.RuleUpperBound == BySoftParParams.BoundExclusive && model.RuleDiameter == BySoftParParams.DiameterBBox,
            $"PAR model fields: the typed constants are read and the machine's rule_* choice (n2 / exclusive / bbox) is kept ({model?.RuleO2Source} / {model?.RuleUpperBound} / {model?.RuleDiameter})");

        NestSmokeData.Set(tab, "_machine", new MachineConfig { Id = "fiiber", Name = "Fiiber" });
        args = new object?[] { null };
        ok = NestSmokeData.Invoke(tab, "TryReadParModel", args) is true;
        model = args[0] as BySoftParParams;
        check(ok && model != null && model.RuleO2Source == BySoftParParams.O2Own && model.RuleUpperBound == BySoftParParams.BoundInclusive
              && model.RuleDiameter == BySoftParParams.DiameterArea,
            "PAR model fields: a machine without a model gets the shipped interpretation (own / inclusive / area)");
    }
}
