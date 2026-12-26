Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' 1.28.2 (kasutaja 24.12.2026: "mul oleks vaja ka, et ma saaks siin avatud viia otse CAD-i, mis Lehemeistris olemas on … kui vaja mingeid
' muudatusi teha, nii saaksin kiirelt seda teha"): Painutuses avatud detail otse Joonestusse.
' "Lahtilaotus" kirjutab laotuse paindejoonte kihiga DXF-ina (FlatSketch.BendLayerDxf: kontuur kihil 0, painded kihtidel
' Bend Lines Up / Down, nurk ja raadius tekstina joone kõrval, paksus t=…) ja avab selle Joonestuse 2D joonisena. Sealt toob
' "Edasi Painutusse" joonise tagasi: Painutus loeb selle nagu iga teise paindejoonte kihiga laotuse, painded jäävad alles.
' "3D-mudel" avab painutatud detaili STEP-ina Joonestuse 3D mudelina.
Partial Friend Class BendCheckForm
    ''' <summary>Detail on kirjutatud ajutisse faili ja tuleb avada Joonestuses: flat = True → 2D joonis, False → 3D mudel.</summary>
    Public Event OpenInSketch(part As SketchHandover)

    Private ReadOnly toSketchFlatButton As New Button With {.Text = "Lahtilaotus", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Tag = "compact",
        .Enabled = False, .AccessibleName = "Ava lahtilaotus Joonestuses"}
    Private ReadOnly toSketchSolidButton As New Button With {.Text = "3D mudel", .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Tag = "compact",
        .Enabled = False, .AccessibleName = "Ava 3D mudel Joonestuses"}
    Private toSketchRow As FlowLayoutPanel
    Private toSketchChecked As Date

    ''' <summary>Kaardi "Detail" rida "Ava Joonestuses": näha ainult kasutajale, kellel on Joonestus lubatud (õigus sketch).</summary>
    Private Function BuildToSketchRow() As Control
        toSketchRow = New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = True, .MaximumSize = New Size(406, 0),
            .Margin = Padding.Empty, .Visible = NasAccount.Visible("sketch")}
        Dim rowCaption As New Label With {.Text = "Ava Joonestuses", .AutoSize = True, .Tag = "muted", .Margin = New Padding(2, 8, 6, 0)}
        toSketchRow.Controls.Add(rowCaption)
        toSketchRow.Controls.Add(toSketchFlatButton)
        toSketchRow.Controls.Add(toSketchSolidButton)
        Dim hints As New ToolTip()
        ' Hallil nupul vihjet ei näidata: mis millal saadaval on, ütleb rea silt.
        hints.SetToolTip(rowCaption, DxfSorter.UiText.Translate("Lahtilaotus: joonisest (PDF, DXF, DWG) avatud detail või mõõtudega profiil. 3D mudel: joonisest avatud detail, mõõtudega profiil või STEP-fail."))
        hints.SetToolTip(toSketchFlatButton, DxfSorter.UiText.Translate("Avab lahtilaotuse koos paindejoontega Joonestuses 2D joonisena. Pärast muutmist toob nupp ""Edasi Painutusse"" selle samade painetega tagasi."))
        hints.SetToolTip(toSketchSolidButton, DxfSorter.UiText.Translate("Avab painutatud detaili Joonestuses 3D mudelina."))
        AddHandler toSketchFlatButton.Click, Sub() SendFlatToSketch()
        AddHandler toSketchSolidButton.Click, Sub() SendSolidToSketch()
        AddHandler Application.Idle, AddressOf RefreshToSketch
        AddHandler Disposed, Sub()
                                 RemoveHandler Application.Idle, AddressOf RefreshToSketch
                                 hints.Dispose()
                             End Sub
        Return toSketchRow
    End Function

    ' Nuppude olek käib detaili järgi (avati, puhastati, arvutus ebaõnnestus): kontrollitakse jõudeajal, mitte igas kohas, kus detail muutub.
    Private Sub RefreshToSketch(sender As Object, e As EventArgs)
        If toSketchRow Is Nothing OrElse IsDisposed OrElse Not Visible Then Return
        If (Date.UtcNow - toSketchChecked).TotalMilliseconds < 300 Then Return
        toSketchChecked = Date.UtcNow
        Dim allowed = NasAccount.Visible("sketch")
        If toSketchRow.Visible <> allowed Then toSketchRow.Visible = allowed
        If Not allowed Then Return
        Dim flatReady = FlatSourceForSketch() <> "", solidReady = SolidSourceForSketch() <> ""
        If toSketchFlatButton.Enabled <> flatReady Then toSketchFlatButton.Enabled = flatReady
        If toSketchSolidButton.Enabled <> solidReady Then toSketchSolidButton.Enabled = solidReady
    End Sub

    ''' <summary>Mis laotus on praegu avatud: "drawing" (joonisest avatud detail: lõikekontuur ja paindemärked), "blank" (paindejoonteta
    ''' laotus), "profile" (mõõtudest profiil, vt ProfileForSketch) või "". STEP-mudeli ja karbi laotust siit ei saadeta: see on töökoja lahtilaotus (valitud
    ''' tööriistade mahaarvamistega), mille Painutus loeks tagasi tulles joonise laotusena ja arvutaks mahaarvamise teist korda –
    ''' detail tuleks teiste mõõtudega (proovis ääred 34 → 33,43 mm). STEP-detail läheb Joonestusse 3D-mudelina.</summary>
    Private Function FlatSourceForSketch() As String
        If IsDrawingDerived() AndAlso lastFlatMarks.Count > 0 AndAlso lastFlatThickness > 0 Then Return "drawing"
        If loadedBlank IsNot Nothing Then Return "blank"
        If ProfileForSketch() Then Return "profile"
        Return ""
    End Function

    ''' <summary>1.40.0 ("vastupidi painutusest Joonistusse"): mõõtudest või visandist tehtud profiil. Joonestusse läheb detail ise (välismõõdud,
    ''' nurgad, raadiused, pikkus) lehtdetailina, mitte töökoja lahtilaotus: nii tuleb see tagasi täpselt samade mõõtudega.</summary>
    Private Function ProfileForSketch() As Boolean
        Return (inputMode = "manual" OrElse inputMode = "sketch" OrElse inputMode = "drawing") AndAlso current IsNot Nothing AndAlso current.BendCount > 0 AndAlso current.Thickness > 0 AndAlso partWidthBox.Value > 0
    End Function

    Private Function ProfileSheet() As SheetPart
        Return SheetPart.FromProfile(current, CDbl(partWidthBox.Value))
    End Function

    ''' <summary>Mis 3D-detail on praegu avatud: "drawing" (joonisest tehtud tahkis), "step" (avatud STEP-fail) või "".</summary>
    Private Function SolidSourceForSketch() As String
        If IsDrawingDerived() AndAlso lastFlatMarks.Count > 0 AndAlso lastFlatThickness > 0 Then Return "drawing"
        If inputMode = "step" AndAlso stepModel IsNot Nothing AndAlso OpenedStepFile() IsNot Nothing Then Return "step"
        If ProfileForSketch() Then Return "profile"
        Return ""
    End Function

    Private Function OpenedStepFile() As String
        Return openedFiles.FirstOrDefault(Function(name) (name.EndsWith(".step", StringComparison.OrdinalIgnoreCase) OrElse name.EndsWith(".stp", StringComparison.OrdinalIgnoreCase)) AndAlso File.Exists(name))
    End Function

    ' Ajutise faili nimi detaili nimest (Joonestus näitab seda ja tagasi tulles on see detaili nimi).
    Private Function SketchFileName() As String
        Dim clean = DxfSorter.Drawing.CleanName(nameBox.Text.Trim()).Trim()
        Return If(clean = "" OrElse DxfSorter.Drawing.NameProblem(clean) IsNot Nothing, "detail", clean)
    End Function

    ' Paindeteksti kõrgus joonisel: suurel detailil suurem, et nurk ja raadius oleksid Joonestuses loetavad.
    Private Shared Function SketchTextHeight(largest As Double) As Double
        Return Math.Max(2.5, Math.Min(12.0, Math.Round(largest / 200.0, 1)))
    End Function

    ' Lahtilaotuse fail Joonestuse jaoks; tagastab faili nime.
    Private Function WriteFlatForSketch(source As String) As String
        Dim document As netDxf.DxfDocument
        Dim bends As Integer
        Dim blank = If(source = "drawing", lastFlatBlank, loadedBlank)
        Dim extent = 0.0
        If source <> "profile" Then
            Dim outline = blank.Contour
            extent = Math.Max(outline.Max(Function(s) Math.Max(s.X1, s.X2)) - outline.Min(Function(s) Math.Min(s.X1, s.X2)),
                              outline.Max(Function(s) Math.Max(s.Y1, s.Y2)) - outline.Min(Function(s) Math.Min(s.Y1, s.Y2)))
        End If
        ' Paksus kirjutatakse joonisele (t=…) ainult siis, kui see on jooniselt loetud või kasutaja ise valinud. Vaikimisi jäänud
        ' paksus (hoiatus "Paksust jooniselt ei leitud" on peal) ja paindejoonteta laotuse paksus jäävad kirjutamata – muidu tuleks
        ' see tagasi kui joonise paksus ja hoiatus kaoks.
        If source = "drawing" Then
            document = FlatSketch.BendLayerDxf(blank, lastFlatMarks, If(drawingThicknessUnknown, 0, lastFlatThickness), SketchTextHeight(extent))
            bends = lastFlatMarks.Count
        ElseIf source = "profile" Then
            document = ProfileSheet().ToDxf(SketchTextHeight(Math.Max(CDbl(partWidthBox.Value), current.OuterSegments.Sum())))
            bends = current.BendCount
        Else
            document = FlatSketch.BendLayerDxf(blank, Array.Empty(Of DrawingBendMark)(), 0, SketchTextHeight(extent))
        End If
        Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "painutusest")
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, SketchFileName() & ".dxf")
        Using stream As New FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None)
            If Not document.Save(stream) Then Throw New IOException("DXF-i kirjutamine ebaõnnestus: " & target)
        End Using
        Diagnostics.EventInfo("Painutus: lahtilaotus Joonestusse", "allikas=" & source & "; paindeid " & bends.ToString(CultureInfo.InvariantCulture), target)
        Return target
    End Function

    Private Function Handover(fileName As String, flat As Boolean) As SketchHandover
        Return New SketchHandover With {.FileName = fileName, .Flat = flat, .Material = If(SelectedMaterial()?.Name, "")}
    End Function

    Private Sub SendFlatToSketch()
        Dim source = FlatSourceForSketch()
        If source = "" OrElse Not NasAccount.Visible("sketch") Then Return
        Try
            Cursor = Cursors.WaitCursor
            RaiseEvent OpenInSketch(Handover(WriteFlatForSketch(source), True))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Lahtilaotuse avamine Joonestuses", ex, lastFolder)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Sub SendSolidToSketch()
        Dim source = SolidSourceForSketch()
        If source = "" OrElse Not NasAccount.Visible("sketch") Then Return
        Try
            Cursor = Cursors.WaitCursor
            Dim simplified = "", folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "painutusest")
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, SketchFileName() & ".step")
            Dim part As SketchHandover
            If source = "step" Then
                part = Handover(OpenedStepFile(), False)
            ElseIf source = "profile" Then
                ProfileSheet().Fold(target, SketchFileName())
                part = Handover(target, False)
            Else
                ' 1.44.1 (Jüri 26.12.2026: "tõin Painutusest joonestamisse 3d mudeli ja sealt panin ta 2d … peaks olema lahtilaotatud
                ' pinnalaotus … pean seda detaili saama muuta"): Joonestusse läheb laotus ja 3D detail tehakse sellest, nii on 2D joonis
                ' kohe olemas. Kui Joonestus seda voltida ei saa, avatakse sama mudel, mida Painutus ise näitab (ristuvate painete nurk on
                ' lihtsustatud, painde tsooni ulatuvad väljalõiked võivad puududa).
                part = Handover(WriteFlatForSketch(source), False)
                part.Thickness = lastFlatThickness
                part.SolidFile = Function()
                                     Dim report As New BentSolidReport With {.SimplifyCorners = True}
                                     BentSolidStep.Write(target, SketchFileName(), lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, report, lastFlatBlank.Cutouts)
                                     simplified = String.Join(" ", report.Notes)
                                     Return target
                                 End Function
            End If
            Diagnostics.EventInfo("Painutus: 3D-mudel Joonestusse", "allikas=" & source, part.FileName)
            RaiseEvent OpenInSketch(part)
            ' Mudeli lihtsustused peavad olema näha ka Joonestuses: lõikekontuuriks sobib laotus, mitte see mudel.
            If simplified <> "" Then UiToast.Notify(Me, DxfSorter.UiText.Translate("3D-mudel on lihtsustatud – lõikekontuuri võta lahtilaotusest.") & Environment.NewLine & DxfSorter.UiText.Translate(simplified), ToastKind.Warning)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "3D-mudeli avamine Joonestuses", ex, lastFolder)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub
End Class
