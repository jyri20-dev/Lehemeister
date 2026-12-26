Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' 1.42.0: mida GEO- või IGES-failist loeti (ForeignDrawing). Kokkuvõte läheb alati logisse; kui midagi jäi lugemata või mõõt ei klapi,
''' tuleb hoiatusaken, ja paindejoonteks loetud jooned öeldakse teates – vaikselt ei otsustata midagi.
''' </summary>
Friend Module ForeignNotice
    Friend Function IsWarning(note As String) As Boolean
        Return DxfSorter.ForeignDrawing.IsWarning(note)
    End Function

    Friend Sub Tell(owner As Control, fileName As String, note As String)
        If String.IsNullOrEmpty(note) Then Return
        Diagnostics.EventInfo("Joonis teisendati DXF-iks", note, fileName)
        If IsWarning(note) Then
            UiMessage.Show(owner, Path.GetFileName(fileName) & Environment.NewLine & Environment.NewLine & note & Environment.NewLine & Environment.NewLine &
                           DxfSorter.UiText.Translate("Võrdle avanenud joonist algse joonisega."), "Joonise lugemine", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        ElseIf note.Contains("paindejoonteks", StringComparison.Ordinal) Then
            UiToast.Notify(owner, note, ToastKind.Warning)
        End If
    End Sub
End Module
