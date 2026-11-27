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
        Return If(part.NeedsContourChoice, "Vali kontuur…", If(part.ContourChosenManually OrElse part.Note IsNot Nothing OrElse part.IsUnlabelled, "Muuda…", ""))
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
        If Not (part.NeedsContourChoice OrElse part.ContourChosenManually OrElse part.Note IsNot Nothing OrElse part.IsUnlabelled) Then Return
        Dim items = current.Parts.Where(Function(p) p.NeedsContourChoice OrElse p Is part).ToList()
        Using window As New ValikuAken(current, items, items.IndexOf(part), AddressOf RefreshRow)
            window.ShowDialog(Me)
        End Using
        For Each p In items : RefreshRow(p) : Next
        UpdateSave()
        grid.Columns("Status").ToolTipText = String.Join(Environment.NewLine, current.Warnings)
        Diagnostics.EventInfo("Kontuuri valik", "Salvestamiseks valmis=" & current.Parts.Where(Function(p) p.IsReady).Count().ToString() & "; valikut ootab=" & current.ChoiceParts.Count.ToString(), source.Text)
    End Sub

    ' ---- sildita režiim (1.6.0): Detail, Kogus ja Paksus on tabelis muudetavad, "Kinnita detailid" kinnitab kõik täidetud read ----

    Private Sub SetUpUnlabelledEditing()
        AddHandler grid.CellEndEdit, AddressOf CellEdited
        AddHandler grid.DataError, Sub(sender, e) e.ThrowException = False
        AddHandler confirmButton.Click, AddressOf ConfirmAll
    End Sub

    ' Pärast laadimist: sildita režiimis on nime, koguse ja paksuse lahtrid muudetavad ja nupp "Kinnita detailid" lubatud; muidu tabel on kirjutuskaitstud.
    Private Sub ApplyModeToGrid(drawing As DxfSorter.Drawing)
        Dim unlabelled = drawing.Mode = DxfSorter.DrawingMode.Unlabelled
        grid.ReadOnly = Not unlabelled
        If unlabelled Then
            For Each column As DataGridViewColumn In grid.Columns
                column.ReadOnly = Not {"Name", "Quantity", "Thickness"}.Contains(column.Name)
            Next
            grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
        End If
        confirmButton.Enabled = unlabelled AndAlso Not busy
        If unlabelled AndAlso Not SmokeMode Then
            Dim waiting = drawing.Parts.Where(Function(p) p.Status = DxfSorter.Part.ConfirmStatus).Count()
            MessageBox.Show(Me, $"Joonisel ei ole PART_NAME- ega positsioonimärkeid. Leiti {drawing.Parts.Count} suletud kontuuri (sildita režiim)." & Environment.NewLine & Environment.NewLine &
                            "Kontrolli tabelis nimi, kogus ja paksus (paksus failinimest, kui seal oli nt 's4'), topeltklõps real näitab kontuuri. Seejärel vajuta 'Kinnita detailid' ja 'Salvesta detailid'." &
                            If(waiting > 0, "", Environment.NewLine & "Ühtegi kinnitamist ootavat detaili ei ole; vaata veergu Kontroll."), "Sildita joonis", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End If
    End Sub

    ' Lahtri muutmine sildita režiimis: nimi, kogus ja paksus salvestatakse detaili ja detail kinnitatakse kohe (ConfirmPart); vea korral jääb vana väärtus.
    Private Sub CellEdited(sender As Object, e As DataGridViewCellEventArgs)
        If current Is Nothing OrElse current.Mode <> DxfSorter.DrawingMode.Unlabelled OrElse e.RowIndex < 0 Then Return
        Dim part = PartOfRow(e.RowIndex)
        If part Is Nothing Then Return
        Dim row = grid.Rows(e.RowIndex)
        Dim name = If(row.Cells("Name").Value, "").ToString()
        Dim quantityText = If(row.Cells("Quantity").Value, "").ToString().Trim()
        Dim thickness = If(row.Cells("Thickness").Value, "").ToString()
        Dim quantity As Integer
        If Not Integer.TryParse(quantityText, quantity) Then quantity = 0
        Dim result = current.ConfirmPart(part, name, quantity, thickness)
        If Not result.Success Then
            Diagnostics.Warn("Detaili kinnitus", part.Name & ": " & result.Message, source.Text)
            MessageBox.Show(Me, result.Message, "Detaili kinnitus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Else
            Diagnostics.EventInfo("Detaili kinnitus", result.Message, source.Text)
        End If
        RefreshRow(part)
        UpdateSave()
    End Sub

    ' Kinnitab kõik sildita detailid, mille rida on täidetud (kogus > 0); paksuseta rida läheb kausta "Paksuseta".
    Private Sub ConfirmAll(sender As Object, e As EventArgs)
        If busy OrElse current Is Nothing OrElse current.Mode <> DxfSorter.DrawingMode.Unlabelled Then Return
        grid.EndEdit()
        Dim confirmed = 0, problems As New List(Of String)
        For Each row As DataGridViewRow In grid.Rows
            Dim part = TryCast(row.Tag, DxfSorter.Part)
            If part Is Nothing OrElse Not part.IsUnlabelled OrElse part.IsReady Then Continue For
            Dim quantity As Integer
            If Not Integer.TryParse(If(row.Cells("Quantity").Value, "").ToString().Trim(), quantity) Then quantity = part.Quantity
            Dim result = current.ConfirmPart(part, If(row.Cells("Name").Value, part.Name).ToString(), quantity, If(row.Cells("Thickness").Value, "").ToString())
            If result.Success Then confirmed += 1 Else problems.Add(part.Name & ": " & result.Message)
            RefreshRow(part)
        Next
        UpdateSave()
        Diagnostics.EventInfo("Detailide kinnitus", "Kinnitatud=" & confirmed.ToString() & "; probleeme=" & problems.Count.ToString() & Environment.NewLine & String.Join(Environment.NewLine, problems), source.Text)
        If problems.Count > 0 Then MessageBox.Show(Me, $"Kinnitatud {confirmed} detaili. Kinnitamata jäi {problems.Count}:" & Environment.NewLine & String.Join(Environment.NewLine, problems.Take(10)), "Kinnita detailid", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ' Detail, mille faili operatsioonisüsteem ei lasknud kirjutada, saab veaoleku (teised on salvestatud): näita seda tabelis ja teates.
    Private Sub ReportFailedSaves(drawing As DxfSorter.Drawing)
        Dim failed = drawing.Parts.Where(Function(p) p.Status.StartsWith("Salvestamine ebaõnnestus", StringComparison.Ordinal)).ToList()
        If failed.Count = 0 Then Return
        For Each p In failed : RefreshRow(p) : Next
        MessageBox.Show(Me, $"Salvestamine ebaõnnestus {failed.Count} detailil, teised salvestati (vt veerg Kontroll).", "Salvestamine", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub
End Class
