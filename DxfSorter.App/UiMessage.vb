Imports System.Windows.Forms

' 1.13.48 (kasutaja 21.12.2026: keelevalik, 2. etapp): teateaknad valitud keeles. MessageBox.Show asemel UiMessage.Show;
' tekst ja pealkiri tõlgitakse rida-realt (DxfSorter.UiText). Eesti keeles läheb tekst muutmata edasi.
Friend Module UiMessage
    Friend Function Show(owner As IWin32Window, text As String, Optional caption As String = "",
                         Optional buttons As MessageBoxButtons = MessageBoxButtons.OK,
                         Optional icon As MessageBoxIcon = MessageBoxIcon.None,
                         Optional defaultButton As MessageBoxDefaultButton = MessageBoxDefaultButton.Button1) As DialogResult
        Return MessageBox.Show(owner, DxfSorter.UiText.Translate(text), DxfSorter.UiText.Translate(caption), buttons, icon, defaultButton)
    End Function

    Friend Function Show(text As String, Optional caption As String = "",
                         Optional buttons As MessageBoxButtons = MessageBoxButtons.OK,
                         Optional icon As MessageBoxIcon = MessageBoxIcon.None,
                         Optional defaultButton As MessageBoxDefaultButton = MessageBoxDefaultButton.Button1) As DialogResult
        Return MessageBox.Show(DxfSorter.UiText.Translate(text), DxfSorter.UiText.Translate(caption), buttons, icon, defaultButton)
    End Function
End Module
