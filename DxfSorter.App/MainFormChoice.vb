Imports System.Windows.Forms

' Peaakna osa, mis tuli 1.0.5-st (Jüri otsus JC): segase tuvastusega detaili kontuuri valik joonisel (ValikuAken),
' tabeli rida seotud detailiga, "Valmis (käsitsi valitud)" lubab salvestada, salvestamise viga ühel failil näidatakse real.
' Eraldi failis, et Program.vb (MainForm) muutuks võimalikult vähe.
Partial Public Class MainForm
    ' --smoke-test režiimis ei avata kontuuri valiku akent ega küsimust.
    Friend Property SmokeMode As Boolean

    ' Tabeli veerg "Kontuur" (link "Vali kontuur…") ning topeltklõps real avavad valikuakna.
    Private Sub SetUpContourChoice()
        grid.Columns.Add(New DataGridViewLinkColumn With {.Name = "Choice", .HeaderText = "Kontuur", .AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells, .TrackVisitedState = False})
        grid.Columns("Status").FillWeight = 250
        AddHandler grid.CellDoubleClick, Sub(sender, e) If e.RowIndex >= 0 Then OpenChoice(PartOfRow(e.RowIndex))
        AddHandler grid.CellContentClick, Sub(sender, e) If e.RowIndex >= 0 AndAlso grid.Columns(e.ColumnIndex).Name = "Choice" Then OpenChoice(PartOfRow(e.RowIndex))
    End Sub

    Private Sub UpdateSave()
        save.Enabled = Not busy AndAlso current IsNot Nothing AndAlso current.Parts.Any(Function(p) p.IsReady)
    End Sub

    ' Detaili rida: paksuseta detailil "puudub" (J6), olekus märkus, rida seotud detailiga (Tag).
    Private Sub AddPartRow(part As DxfSorter.Part)
        Dim row = grid.Rows.Add(part.Name, part.Quantity, If(part.Thickness, "puudub"), part.EntityCount, StatusText(part), ChoiceText(part))
        grid.Rows(row).Tag = part
        grid.Rows(row).Cells("Status").ToolTipText = part.Note
    End Sub

    Private Shared Function ChoiceText(part As DxfSorter.Part) As String
        Return If(part.NeedsContourChoice, "Vali kontuur…", If(part.ContourChosenManually OrElse part.Note IsNot Nothing, "Muuda…", ""))
    End Function

    ' Rida on seotud detailiga (Tag), seega tabeli sortimine päise klõpsuga ei sega valikut ega rea uuendamist.
    Private Function PartOfRow(rowIndex As Integer) As DxfSorter.Part
        Return If(rowIndex >= 0 AndAlso rowIndex < grid.Rows.Count, TryCast(grid.Rows(rowIndex).Tag, DxfSorter.Part), Nothing)
    End Function

    ' Oleku lahter: olek ja (kui automaatne valik tugines eeldusele) märkus, et operaator näeks seda kohe.
    Private Shared Function StatusText(part As DxfSorter.Part) As String
        Return If(part.Note Is Nothing, part.Status, part.Status & " (" & part.Note & ")")
    End Function

    ' Uuendab tabeli rea pärast kontuuri käsitsi valikut või salvestamist.
    Private Sub RefreshRow(part As DxfSorter.Part)
        For Each row As DataGridViewRow In grid.Rows
            If Not ReferenceEquals(row.Tag, part) Then Continue For
            row.Cells("Name").Value = part.Name : row.Cells("Quantity").Value = part.Quantity : row.Cells("Thickness").Value = If(part.Thickness, "puudub") : row.Cells("EntityCount").Value = part.EntityCount
            row.Cells("Status").Value = StatusText(part) : row.Cells("Status").ToolTipText = part.Note : row.Cells("Choice").Value = ChoiceText(part)
            Return
        Next
    End Sub

    ' Pärast laadimist: kui tuvastus jäi segaseks, küsitakse, kas avada joonis kontuuride valimiseks.
    Private Sub OfferContourChoice()
        If SmokeMode OrElse current Is Nothing OrElse Not current.SupportsContourChoice Then Return
        Dim unclear = current.ChoiceParts
        If unclear.Count = 0 Then Return
        If MessageBox.Show(Me, $"{unclear.Count} detaili tuvastus jäi segaseks – vali joonisel." & Environment.NewLine & "Kas avada joonis kontuuride valimiseks?", "Segased detailid", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then OpenChoice(unclear(0))
    End Sub

    ' Avab joonise kontuuri valiku akna: segased detailid ja valitud detail (topeltklõps või "Vali kontuur…" real).
    Private Sub OpenChoice(part As DxfSorter.Part)
        If busy OrElse current Is Nothing OrElse part Is Nothing OrElse Not current.SupportsContourChoice Then Return
        If Not (part.NeedsContourChoice OrElse part.ContourChosenManually OrElse part.Note IsNot Nothing) Then Return
        Dim items = current.Parts.Where(Function(p) p.NeedsContourChoice OrElse p Is part).ToList()
        Using window As New ValikuAken(current, items, items.IndexOf(part), AddressOf RefreshRow)
            window.ShowDialog(Me)
        End Using
        For Each p In items : RefreshRow(p) : Next
        UpdateSave()
        grid.Columns("Status").ToolTipText = String.Join(Environment.NewLine, current.Warnings)
        Diagnostics.EventInfo("Kontuuri valik", "Salvestamiseks valmis=" & current.Parts.Where(Function(p) p.IsReady).Count().ToString() & "; valikut ootab=" & current.ChoiceParts.Count.ToString(), source.Text)
    End Sub

    ' Detail, mille faili operatsioonisüsteem ei lasknud kirjutada, saab veaoleku (teised on salvestatud): näita seda tabelis ja teates.
    Private Sub ReportFailedSaves(drawing As DxfSorter.Drawing)
        Dim failed = drawing.Parts.Where(Function(p) p.Status.StartsWith("Salvestamine ebaõnnestus", StringComparison.Ordinal)).ToList()
        If failed.Count = 0 Then Return
        For Each p In failed : RefreshRow(p) : Next
        MessageBox.Show(Me, $"Salvestamine ebaõnnestus {failed.Count} detailil, teised salvestati (vt veerg Kontroll).", "Salvestamine", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub
End Class
