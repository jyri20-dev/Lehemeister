Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Windows.Forms
Imports DxfSorter.Bending

' 1.13.54 (kasutaja 21.12.2026: "edasta painutus"): Painutuse detail koos küsimusega teisele kasutajale (NasShare, ShareSendForm).
' Kaasa lähevad avatud joonis(ed) ja seadistus: pink, materjal, paksus, tööriistad, välis-/sisemõõdud, äärte tabel, painde pikkus, nimi.
' Saaja avab sõnumi postkastist: joonis avatakse nagu tavaliselt, siis rakendatakse saatja seadistus (parima pingi automaatvalik ei
' muuda seda). Saadud detailil on nupp "Vasta …": vastus läheb saatjale; muutmata joonist uuesti üles ei laadita.
Partial Friend Class BendCheckForm
    Private ReadOnly shareButton As New Button With {.Text = "Edasta vestlusesse", .AutoSize = True, .AccessibleName = "Edasta painutus teisele kasutajale"}
    ' Viimati avatud joonis(ed) (OpenDrawingFiles); puhastamisel tühi.
    Private openedFiles As String() = Array.Empty(Of String)()
    ' Saadud sõnum, mille detail on avatud (vastuse saaja ja lõim).
    Private shareContext As NasShare.ShareMessage
    Private openingShare As Boolean

    ''' <summary>1.16.0: "Edasta vestlusesse" ainult NAS-i kasutajale, kellel on vestlused lubatud.</summary>
    Friend Sub ApplyShareAccess()
        shareButton.Visible = NasAccount.Required AndAlso NasAccount.Visible("chat")
    End Sub

    Private Sub SetUpSharing()
        ApplyShareAccess()
        AddHandler shareButton.Click, Sub() ShareCurrent()
        UpdateShareButton()
    End Sub

    Private Sub UpdateShareButton()
        shareButton.Text = If(shareContext Is Nothing, "Edasta vestlusesse", "Vasta " & If(shareContext.Mine, shareContext.Receiver, shareContext.Sender) & "…")
    End Sub

    Private Sub ShareCurrent()
        If Not NasAccount.Required OrElse Not NasAccount.Visible("chat") Then Return
        Dim files = openedFiles.Where(Function(f) File.Exists(f)).ToList()
        ' Saadud joonis, mida ei vahetatud: NAS kopeerib selle eelmisest sõnumist.
        Dim reuse = shareContext IsNot Nothing AndAlso files.Count > 0 AndAlso
            files.All(Function(f) Path.GetDirectoryName(f).EndsWith(Path.DirectorySeparatorChar & shareContext.Id, StringComparison.OrdinalIgnoreCase))
        Dim job = CaptureShareJob()
        ' 1.13.61: vastuses eeltäidetud "Mis muutus" (saadud seadistus → praegune) ja detaili pilt.
        Dim changes = If(shareContext Is Nothing, Nothing, NasShare.DescribeJobChanges(shareContext.Job, job))
        ' 1.13.64: laotusele märgitud kohad (ring + märkus) tekstina; pildil on need punaselt.
        If flatCanvas.DrawingMarks.Count > 0 Then
            If changes Is Nothing Then changes = New List(Of String)
            For i = 0 To flatCanvas.DrawingMarks.Count - 1
                Dim mark = flatCanvas.DrawingMarks(i)
                changes.Add("Märge " & (i + 1).ToString() & " laotusel" & If(mark.Note = "", " (vt pilt)", ": " & mark.Note))
            Next
        End If
        Using dialog As New ShareSendForm(nameBox.Text.Trim(), job, files, shareContext, reuse, CaptureSharePreview(), changes)
            If dialog.ShowDialog(Me) = DialogResult.OK Then
                stepLabel.Text &= Environment.NewLine & "Saadetud NAS-i kaudu: " & dialog.SentTo
                ' 1.13.57: kinnitus saatjale ja kust saaja selle leiab.
                UiToast.Notify(Me, "Saadetud: " & dialog.SentTo & "." & Environment.NewLine &
                    "Saaja näeb seda päises nupul ""Vestlused"", kui tema Lehemeister on lahti.")
            End If
        End Using
    End Sub

    ''' <summary>
    ''' 1.13.61 (kasutaja: "siia võiks saada ka pildi ja probleemi"): Painutuse vaated (3D/külgvaade ja lahtilaotus) pildina, et saaja
    ''' näeks postkastis detaili ilma programmis avamata. Nothing, kui vaade ei ole nähtav või pilti ei saanud teha.
    ''' </summary>
    Private Function CaptureSharePreview() As String
        Try
            If Not viewArea.Visible OrElse viewArea.Width < 50 OrElse viewArea.Height < 50 Then Return Nothing
            Using full As New Bitmap(viewArea.Width, viewArea.Height)
                viewArea.DrawToBitmap(full, New Rectangle(Point.Empty, viewArea.Size))
                Dim scale = Math.Min(1.0, 1400.0 / full.Width)
                Using small As New Bitmap(Math.Max(1, CInt(full.Width * scale)), Math.Max(1, CInt(full.Height * scale)))
                    Using g = Graphics.FromImage(small)
                        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
                        g.DrawImage(full, 0, 0, small.Width, small.Height)
                    End Using
                    Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister-jagamine")
                    Directory.CreateDirectory(folder)
                    Dim target = Path.Combine(folder, NasShare.SharePreviewName)
                    small.Save(target, Imaging.ImageFormat.Png)
                    Return target
                End Using
            End Using
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is Runtime.InteropServices.ExternalException
            Diagnostics.EventInfo("Edasta painutus", "Detaili pilti ei saanud teha: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Painutuse seadistus JSON-ina (sõnumi "job").</summary>
    Private Function CaptureShareJob() As JsonObject
        Dim job As New JsonObject From {
            {"version", 1}, {"mode", inputMode}, {"name", nameBox.Text}, {"machine", SelectedMachine()},
            {"material", If(SelectedMaterial()?.Name, "")}, {"die", SelectedDieName()}, {"punch", SelectedPunchName()},
            {"inner", innerOption.Checked}, {"width", CDbl(partWidthBox.Value)}, {"total", totalBox.Text},
            {"files", New JsonArray(openedFiles.Select(Function(f) CType(JsonValue.Create(Path.GetFileName(f)), JsonNode)).ToArray())},
            {"summary", If(lastStatus?.ToString(), "")},
            {"verdict", summaryVerdict.Text}, {"reason", summaryReason.Text}, {"tools", summaryTools.Text}, {"flat", summaryFlat.Text}}
        Dim marks As New JsonArray()
        For Each mark In flatCanvas.DrawingMarks
            marks.Add(New JsonObject From {{"x1", mark.X1}, {"y1", mark.Y1}, {"x2", mark.X2}, {"y2", mark.Y2}, {"note", mark.Note}})
        Next
        job("marks") = marks
        Dim t = Thickness()
        If Double.IsFinite(t) AndAlso t > 0 Then job("thickness") = t
        Dim rows As New JsonArray()
        For Each gridRow As DataGridViewRow In flangeGrid.Rows
            If gridRow.IsNewRow Then Continue For
            rows.Add(New JsonObject From {
                {"length", CellText(gridRow, "Pikkus")}, {"angle", CellText(gridRow, "Nurk")}, {"direction", CellText(gridRow, "Suund")},
                {"straight", TypeOf gridRow.Cells("Sirgelt").Value Is Boolean AndAlso CBool(gridRow.Cells("Sirgelt").Value)}})
        Next
        job("rows") = rows
        Return job
    End Function

    ''' <summary>Postkastist: saadud painutus Painutusse. files = allalaaditud joonised (võib olla tühi).</summary>
    Friend Sub OpenShareMessage(message As NasShare.ShareMessage, files As List(Of String))
        If message Is Nothing Then Return
        ' 1.22.0: kui Painutust ei ole selles töökorras veel avatud, on tööriistaandmed laadimata – saadetud seadistus rakendatakse pärast laadimist.
        If Not bendDataLoaded Then
            shareWaiting = (message, files)
            Return
        End If
        openingShare = True
        Try
            If files IsNot Nothing AndAlso files.Count > 0 Then
                OpenDrawingFiles(files.ToArray())
                ' Kasutaja loobus asendamisest või joonist ei saanud avada: seadistust ei rakendata.
                If Not openedFiles.SequenceEqual(files, StringComparer.OrdinalIgnoreCase) Then Return
            Else
                If Not ConfirmDiscard("Kas asendan praeguse detaili saadetud painutusega?", includeSketch:=True) Then Return
                ResetDetail()
            End If
            ApplyShareJob(message.Job, files Is Nothing OrElse files.Count = 0)
        Finally
            openingShare = False
        End Try
        shareContext = message
        UpdateShareButton()
        RecalculateNow()
        ' 1.13.64: saatja märgid laotusel (ring + märkus).
        Dim marks = TryCast(message.Job?("marks"), JsonArray)
        If marks IsNot Nothing Then
            flatCanvas.SetDrawingMarks(marks.OfType(Of JsonNode)().Select(Function(m) New BendFlatCanvas.FlatMark With {
                .X1 = JobNumber(m, "x1"), .Y1 = JobNumber(m, "y1"), .X2 = JobNumber(m, "x2"), .Y2 = JobNumber(m, "y2"), .Note = JobText(m, "note")}).
                Where(Function(m) Double.IsFinite(m.X1) AndAlso Double.IsFinite(m.Y2)).ToList())
        End If
        Dim lines As New List(Of String) From {
            If(message.Mine, "Sinu saadetud", "Saatis " & message.Sender) & " · " & message.Sent.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) & " · " & message.Title}
        If message.Question <> "" Then lines.Add(message.Question)
        stepLabel.Text = If(stepLabel.Text = "", "", stepLabel.Text & Environment.NewLine) & String.Join(Environment.NewLine, lines)
        Diagnostics.EventInfo("Painutus avatud postkastist", message.Sender & " · " & message.Title)
    End Sub

    Private Sub ApplyShareJob(job As JsonObject, withoutDrawing As Boolean)
        If job Is Nothing Then Return
        Dim machine = JobText(job, "machine")
        If machine <> "" AndAlso machineBox.Items.Contains(machine) Then machineBox.SelectedItem = machine
        Dim materialName = JobText(job, "material")
        Dim material = materialBox.Items.OfType(Of BendMaterial)().FirstOrDefault(Function(m) String.Equals(m.Name, materialName, StringComparison.OrdinalIgnoreCase))
        If material IsNot Nothing Then materialBox.SelectedItem = material
        Dim t = JobNumber(job, "thickness")
        If Double.IsFinite(t) AndAlso t > 0 AndAlso inputMode <> "step" Then thicknessBox.Text = Fmt(t)
        SelectToolsByName(JobText(job, "die"), JobText(job, "punch"))
        If JobFlag(job, "inner") Then innerOption.Checked = True Else outerOption.Checked = True
        Dim mode = JobText(job, "mode")
        Dim rows = TryCast(job("rows"), JsonArray)
        Dim editable = mode = "manual" OrElse mode = "sketch" OrElse mode = "flat-dxf" OrElse mode = "drawing"
        If rows IsNot Nothing AndAlso rows.Count > 0 AndAlso editable AndAlso (withoutDrawing OrElse mode = inputMode) Then ApplyShareRows(rows)
        Dim width = JobNumber(job, "width")
        If Double.IsFinite(width) AndAlso width >= CDbl(partWidthBox.Minimum) AndAlso width <= CDbl(partWidthBox.Maximum) Then partWidthBox.Value = CDec(width)
        If withoutDrawing Then totalBox.Text = JobText(job, "total")
        Dim partName = JobText(job, "name")
        If partName <> "" Then nameBox.Text = partName
    End Sub

    Private Sub ApplyShareRows(rows As JsonArray)
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Clear()
            ForgetOrder()
            For Each item In rows
                Dim direction = JobText(item, "direction")
                Dim index = flangeGrid.Rows.Add("", JobText(item, "length"), JobText(item, "angle"), If(direction = "Alla", "Alla", "Üles"), "", "")
                flangeGrid.Rows(index).Cells("Sirgelt").Value = JobFlag(item, "straight")
            Next
            StyleRows()
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    Private Shared Function JobText(node As JsonNode, key As String) As String
        Dim value = node?(key)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.String Then Return ""
        Return value.GetValue(Of String)()
    End Function

    Private Shared Function JobNumber(node As JsonNode, key As String) As Double
        Dim value = node?(key)
        If value Is Nothing OrElse value.GetValueKind() <> JsonValueKind.Number Then Return Double.NaN
        Return value.GetValue(Of Double)()
    End Function

    Private Shared Function JobFlag(node As JsonNode, key As String) As Boolean
        Dim value = node?(key)
        Return value IsNot Nothing AndAlso value.GetValueKind() = JsonValueKind.True
    End Function
End Class
