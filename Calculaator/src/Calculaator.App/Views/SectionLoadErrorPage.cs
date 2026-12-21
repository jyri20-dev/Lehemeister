using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FinestSteelCalculator.App.Wpf.Views;

public sealed class SectionLoadErrorPage : Page
{
    public SectionLoadErrorPage(string sectionTitle, Exception ex)
    {
        SetResourceReference(BackgroundProperty, "Theme.Named.BgBrush");

        var title = new TextBlock
        {
            Text = $"Sektsioon '{sectionTitle}' ei avanenud.",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.TextBrush");

        var description = new TextBlock
        {
            Text = "Programm jäi tööle, aga selle vaate laadimisel tekkis viga. See on nüüd eraldatud, et ülejäänud sektsioonid avaneksid edasi.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 12)
        };
        description.SetResourceReference(TextBlock.ForegroundProperty, "Theme.Named.MutedBrush");

        var details = new TextBox
        {
            Text = ex.ToString(),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 220,
            Padding = new Thickness(10),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12
        };
        details.SetResourceReference(TextBox.BackgroundProperty, "Theme.Named.PanelBrush");
        details.SetResourceReference(TextBox.ForegroundProperty, "Theme.Named.TextBrush");
        details.SetResourceReference(TextBox.BorderBrushProperty, "Theme.Named.BorderBrush");

        var panel = new StackPanel
        {
            Margin = new Thickness(32),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxWidth = 900
        };

        // Jüri 03.11: punane kaart teema võtmetest (vahetuvad ☀ nupuga), tekst ja taust samast teemast.
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18),
            Child = new StackPanel
            {
                Children =
                {
                    title,
                    description,
                    details
                }
            }
        };
        card.SetResourceReference(Border.BackgroundProperty, "Theme.Named.DangerBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "Theme.Named.DangerBrush");
        panel.Children.Add(card);

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = panel
        };
    }
}
