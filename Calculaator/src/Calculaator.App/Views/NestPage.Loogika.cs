using FinestSteelCalculator.Core.Geometry;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// 2.7.32 (Lehe kiri p 3 „Nestimis loogika lisad”, Jüri 27.10): nupp „Nestingu loogika” parema paani ülaosas ja hüpikaken piltidega kaartidega –
/// ladumise suund / jääk jääb (p 3.1), alguse nurk (Jüri 28.10), pööramine koos „Pikem külg piki lehte” (p 3.2) ja jäägi äralõige (p 3.3).
/// Kaardid oma olekut ei hoia: klõps seab samad Reeglite väljad (<c>CbLayingDirection</c>, <c>CbStartCorner</c>, <c>CbRotation</c>, <c>CbTrimMode</c>), nii et
/// automaatne nesting, projekti salvestus/avamine ja Reeglite vahekaart jäävad samaks. Väljade muutus (ka Reeglites või projekti avamisel)
/// värskendab nupu kokkuvõtte ja kaartide märgistuse.
/// </summary>
public partial class NestPage
{
    private void InitNestLogic()
    {
        // XAML-i SelectionChanged käsitlejad (CbTrimMode_SelectionChanged, CbRotation_SelectionChanged) on enne lisatud ja jooksevad esimesena.
        CbLayingDirection.SelectionChanged += (_, _) => UpdateNestLogicUi();
        CbStartCorner.SelectionChanged += (_, _) => UpdateNestLogicUi();
        CbTrimMode.SelectionChanged += (_, _) => UpdateNestLogicUi();
        CbRotation.SelectionChanged += (_, _) => UpdateNestLogicUi();
        TxtAllowedAngles.TextChanged += (_, _) => UpdateNestLogicUi();   // „Käsitsi” nurgad kokkuvõttes
        foreach (var card in NestLogicCards()) card.Click += NestLogicCard_Click;
        NestLogicPopup.Opened += (_, _) => Dispatcher.BeginInvoke(new Action(TranslateNestLogicPopup), DispatcherPriority.Loaded);
        // Teine klõps nupul sulgeb akna (StaysOpen=False), mitte ei ava kohe uuesti – nupp on avatud akna ajal klõpsamatu.
        NestLogicPopup.Closed += (_, _) => Dispatcher.BeginInvoke(new Action(() => BtnNestLogic.IsHitTestVisible = true), DispatcherPriority.Input);
        NestLogicPopup.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            NestLogicPopup.IsOpen = false;
            e.Handled = true;
        };
        Loaded += (_, _) => UpdateNestLogicUi();   // keele vahetus / tagasi lehele: kokkuvõte uuesti
        Unloaded += (_, _) => NestLogicPopup.IsOpen = false;   // teisele lehele minnes ei jää aken hõljuma
        UpdateNestLogicUi();
    }

    private IEnumerable<RadioButton> NestLogicCards()
        => new Panel?[] { NestLogicDirCards, NestLogicCornerPicks, NestLogicRotCards, NestLogicTrimCards }
            .Where(p => p != null).SelectMany(p => p!.Children.OfType<RadioButton>());

    private void BtnNestLogic_Click(object sender, RoutedEventArgs e)
    {
        if (NestLogicPopup == null || BtnNestLogic == null) return;
        UpdateNestLogicUi();
        BtnNestLogic.IsHitTestVisible = false;
        NestLogicPopup.IsOpen = true;
    }

    private void BtnNestLogicClose_Click(object sender, RoutedEventArgs e)
    {
        if (NestLogicPopup != null) NestLogicPopup.IsOpen = false;
    }

    /// <summary>Kaart → sama Reeglite väli; väljade SelectionChanged teeb ülejäänu (uus nesting, kulu, kokkuvõte).</summary>
    private void NestLogicCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        if (tag.StartsWith("dir:", StringComparison.Ordinal) && Enum.TryParse<NestLayingDirection>(tag.Substring(4), out var direction))
            SelectLayingDirection(direction);
        else if (tag.StartsWith("corner:", StringComparison.Ordinal) && Enum.TryParse<NestStartCorner>(tag.Substring(7), out var corner))
            SelectStartCorner(corner);
        else if (tag.StartsWith("trim:", StringComparison.Ordinal) && Enum.TryParse<TrimMode>(tag.Substring(5), out var trim))
            SelectTrimMode(trim);
        else if (tag.StartsWith("rot:", StringComparison.Ordinal) && CbRotation != null && RotationItem(tag.Substring(4)) is { } rotationItem)
            CbRotation.SelectedItem = rotationItem;
        UpdateNestLogicUi();   // sama kaardi uus klõps: märgistus jääb väljade järgi
    }

    /// <summary>Väljad → nupu kokkuvõte, ikoon ja kaartide märgistus.</summary>
    private void UpdateNestLogicUi()
    {
        if (TxtNestLogicSummary == null || CbRotation == null || CbTrimMode == null || CbLayingDirection == null) return;
        var direction = SelectedLayingDirection();
        var corner = SelectedStartCorner();
        string rotationTag = (CbRotation.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        string rotation = NestLogicRotationLabel();

        CheckNestLogicCards(NestLogicDirCards, "dir:" + direction);
        CheckNestLogicCards(NestLogicTrimCards, "trim:" + _trimMode);
        CheckNestLogicCards(NestLogicCornerPicks, "corner:" + corner);
        UpdateNestLogicCorner(corner, direction);
        bool rotationCard = CheckNestLogicCards(NestLogicRotCards, "rot:" + rotationTag);
        if (TxtNestLogicRotNote != null)
        {
            // Käsitsi nurgad või muu samm (nt Vaba 15°) – kaarti pole, näidatakse praegust valikut.
            TxtNestLogicRotNote.Text = rotationCard ? "" : L($"Praegu: {rotation}. Muuda vahekaardil „Reeglid”.", $"Currently: {rotation}. Change it on the Rules tab.");
            TxtNestLogicRotNote.Visibility = rotationCard ? Visibility.Collapsed : Visibility.Visible;
        }

        TxtNestLogicSummary.Text = string.Join(" · ", NestLogicDirectionShort(direction), NestLogicCornerShort(NestCorner.Effective(corner, direction)),
            NestLogicTrimShort(_trimMode), rotation);
        if (ImgNestLogicIcon != null && TryFindResource("NlImgDir" + direction) is ImageSource icon) ImgNestLogicIcon.Source = icon;
    }

    private static bool CheckNestLogicCards(Panel? panel, string tag)
    {
        if (panel == null) return false;
        bool found = false;
        foreach (var card in panel.Children.OfType<RadioButton>())
        {
            bool on = card.Tag as string == tag;
            card.IsChecked = on;
            found |= on;
        }
        return found;
    }

    /// <summary>„Pööramine” valiku tekst (ComboBoxItem on juba tõlgitud); „Käsitsi” koos nurkadega.</summary>
    private string NestLogicRotationLabel()
    {
        var selected = CbRotation?.SelectedItem as ComboBoxItem;
        string text = (selected?.Content as string ?? "").TrimEnd('…').Trim();
        string angles = TxtAllowedAngles?.Text.Trim() ?? "";
        if (selected?.Tag as string == "custom" && angles.Length > 0) text += $" ({angles})";
        return text.Length > 0 ? text : "—";
    }

    private static string NestLogicDirectionShort(NestLayingDirection direction) => direction switch
    {
        NestLayingDirection.Y => L("Jääk paremale", "Remnant right"),
        NestLayingDirection.X => L("Jääk üles", "Remnant top"),
        _ => L("Jääk automaatne", "Remnant auto"),
    };

    /// <summary>Jüri 28.10: alguse nurga kaart – joonis tegeliku nurgaga ja selgitus; kui valitud jäägi suund võidab ühel teljel, öeldakse seda.</summary>
    private void UpdateNestLogicCorner(NestStartCorner corner, NestLayingDirection direction)
    {
        var effective = NestCorner.Effective(corner, direction);
        if (ImgNestLogicCorner != null && TryFindResource("NlImgCorner" + effective) is ImageSource image) ImgNestLogicCorner.Source = image;
        if (TxtNestLogicCorner == null) return;
        string start = NestLogicCornerShort(effective);
        TxtNestLogicCorner.Text = effective == corner
            ? L($"Ladumine algab {start}, jääk jääb vastasküljele.", $"Laying starts {start}, the remnant stays on the opposite side.")
            : direction == NestLayingDirection.Y
            ? L($"„Paremale” hoiab jäägi paremal – ladumine algab {start}.", $"“Right” keeps the remnant on the right – laying starts {start}.")
            : L($"„Üles” hoiab jäägi üleval – ladumine algab {start}.", $"“Top” keeps the remnant at the top – laying starts {start}.");
    }

    private static string NestLogicCornerShort(NestStartCorner corner) => corner switch
    {
        NestStartCorner.TopLeft => L("ülevalt vasakult", "from top left"),
        NestStartCorner.BottomRight => L("alt paremalt", "from bottom right"),
        NestStartCorner.TopRight => L("ülevalt paremalt", "from top right"),
        _ => L("alt vasakult", "from bottom left"),
    };

    private static string NestLogicTrimShort(TrimMode mode) => mode switch
    {
        TrimMode.TwoCommonCuts => L("Kaks lõiget", "Two cuts"),
        TrimMode.Graded => L("Astmeline", "Graded"),
        TrimMode.NoRemainder => L("Jääki ei eraldata", "No remainder"),
        _ => L("Üks lõige", "One cut"),
    };

    /// <summary>Hüpikakna sisu pole lehe visuaalpuus – UiLanguage.Apply ei jõua sinna lehe tõlkimisel, seega avamisel eraldi.</summary>
    private void TranslateNestLogicPopup()
    {
        if (NestLogicPopup?.Child is DependencyObject child)
            FinestSteelCalculator.App.Wpf.Services.UiLanguage.Apply(child, SharedState.Settings?.Language);
    }
}
