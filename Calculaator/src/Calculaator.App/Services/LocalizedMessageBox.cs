using System.Windows;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Applies the active UI language to application dialogs before showing a native WPF MessageBox.</summary>
public static class LocalizedMessageBox
{
    public static MessageBoxResult Show(string messageBoxText, string caption = "",
        MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var language = SharedState.Settings?.Language;
        return System.Windows.MessageBox.Show(UiLanguage.Translate(messageBoxText, language),
            UiLanguage.Translate(caption, language), button, icon, defaultResult);
    }

    public static MessageBoxResult Show(Window? owner, string messageBoxText, string caption = "",
        MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var language = SharedState.Settings?.Language;
        string message = UiLanguage.Translate(messageBoxText, language);
        string title = UiLanguage.Translate(caption, language);
        return owner == null ? System.Windows.MessageBox.Show(message, title, button, icon, defaultResult)
            : System.Windows.MessageBox.Show(owner, message, title, button, icon, defaultResult);
    }
}
