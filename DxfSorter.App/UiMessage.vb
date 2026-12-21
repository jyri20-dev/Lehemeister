Imports System.Windows.Forms

' 1.13.48 (kasutaja 21.12.2026: keelevalik, 2. etapp): teateaknad valitud keeles. MessageBox.Show asemel UiMessage.Show;
' tekst ja pealkiri tõlgitakse rida-realt (DxfSorter.UiText). Eesti keeles läheb tekst muutmata edasi.
' 1.13.49: failidialoogide pealkirjad (DialogTitle), filtrite nimed (DialogFilter) ja sisestusaken (AskText = InputBox) samuti.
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

    ''' <summary>Failidialoogi pealkiri või kirjeldus valitud keeles.</summary>
    Friend Function DialogTitle(text As String) As String
        Return DxfSorter.UiText.Translate(text)
    End Function

    ''' <summary>Failidialoogi filter: tõlgitakse ainult nimed ("Joonised (*.dxf)"), mustrid ("*.dxf") jäävad.</summary>
    Friend Function DialogFilter(text As String) As String
        If DxfSorter.UiText.Language = "et" OrElse String.IsNullOrEmpty(text) Then Return text
        Dim parts = text.Split("|"c)
        For i = 0 To parts.Length - 1 Step 2
            parts(i) = DxfSorter.UiText.Translate(parts(i))
        Next
        Return String.Join("|", parts)
    End Function

    ''' <summary>Sisestusaken (InputBox) valitud keeles; vastus jääb nagu kasutaja selle kirjutas.</summary>
    Friend Function AskText(prompt As String, Optional title As String = "", Optional defaultResponse As String = "") As String
        Return Microsoft.VisualBasic.Interaction.InputBox(DxfSorter.UiText.Translate(prompt), DxfSorter.UiText.Translate(title), defaultResponse)
    End Function
End Module
