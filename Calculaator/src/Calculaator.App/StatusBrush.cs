using System.Windows.Controls;

namespace FinestSteelCalculator.App.Wpf;

/// <summary>27.10 disain: olekuteksti tähendus. Värv tuleb teemast (hele/tume), mitte koodist.</summary>
public enum StatusKind { Info, Ok, Warn, Error }

/// <summary>27.10 disain: olekuteksti värv teema ressursist – kontrast on mõlemas teemas korras.</summary>
public static class StatusBrush
{
    public static string Key(StatusKind kind) => kind switch
    {
        StatusKind.Ok => "Theme.Named.SuccessBrush",
        StatusKind.Warn => "Theme.Named.WarningBrush",
        StatusKind.Error => "Theme.Named.DangerBrush",
        _ => "Theme.Named.Text2Brush",
    };

    public static void Apply(TextBlock tb, StatusKind kind) => tb.SetResourceReference(TextBlock.ForegroundProperty, Key(kind));
}
