Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting
Imports DxfSorter.StepImport

' 1.44.1 (Jüri 26.12.2026: "tõin Painutusest joonestamisse 3d mudeli ja sealt panin ta 2d. siis kui ma tegelt selle 2d viin peaks olema
' lahtilaotatud pinnalaotus … pean seda detaili saama muuta joonistada"): iga 3D lehtdetaili 2D joonis on selle lahtilaotus. Painutusest tulnud
' detailil on see laotus ise, avatud STEP-il ja 3D-s muudetud detailil tehakse see 2D-sse minnes. Kui joonist ei muudetud, tuleb 3D-sse
' tagasi täpselt sama detail (seinad jäävad muudetavaks); muudetud joonis volditakse uuesti.
Partial Friend NotInheritable Class CadWorkspace

    ' 3D keha, mille laotus on praegu joonisel, ja joonise kuju sel hetkel.
    Private bodyBehind As (Owner As Project, Item As IGeoObject, Print As String)

    ''' <summary>Avab Painutusest tulnud detaili: laotuse 2D joonisena või 3D detailina koos oma joonisega.</summary>
    Friend Sub OpenHanded(part As SketchHandover)
        Dim before = cad?.CadFrame.Project
        OpenFile(part.FileName, asIs:=True, material:=part.Material)
        If part.Flat OrElse part.SolidFile Is Nothing OrElse cad Is Nothing OrElse cad.CadFrame.Project Is before Then Return
        If Not FoldHanded(part.Thickness) Then
            Diagnostics.EventInfo("Joonestus 3D: laotusest ei saanud detaili, avatakse valmis mudel", "", part.FileName)
            OpenFile(part.SolidFile.Invoke(), asIs:=True, material:=part.Material, replace:=True)
            Return
        End If
        ' Detail avati: Ctrl+Z ei tohi seda tagasi joonteks teha.
        cad.CadFrame.Project.Undo.Clear()
        statusLabel.Text = DxfSorter.UiText.Translate("Avatud lehtdetailina:") & " " & openedName
    End Sub

    Private Function FoldHanded(thickness As Double) As Boolean
        If Not (drawnThickness > 0) AndAlso thickness > 0 Then
            ' Joonisel paksust ei olnud, Painutus arvutas oma väärtusega: riba näitab seda kollasena, kasutaja kontrollib.
            drawnThickness = thickness
            GuessedThickness(True)
        End If
        If Not (drawnThickness > 0) OrElse BendLines().Any(Function(item) Not BendNoteOf(item).Known) Then Return False
        Dim pieces = PartPieces()
        Dim parts = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList())
        Return parts.Count = 1 AndAlso FoldNow(pieces, parts(0), True)
    End Function

    ''' <summary>Detaili lahtilaotus uute joonistena, samasugused nagu käsuga joonestatud: neid saab lõigata, nihutada ja mõõta.</summary>
    Private Function DrawingFromPart(part As SheetPart, plain As Boolean) As List(Of IGeoObject)
        Dim flat = part.Flatten()
        If flat.Problem <> "" Then Throw New InvalidDataException(flat.Problem)
        Dim project = cad.CadFrame.Project, result As New List(Of IGeoObject)
        For Each curve In flat.Outline.Concat(flat.Cutouts.SelectMany(Function(cut) cut))
            Dim item = MakeShape(curve)
            project.SetDefaults(item)
            result.Add(item)
        Next
        For Each mark In flat.Marks
            Dim item = MakeShape(DraftCurve.Line(New DPoint(mark.X1, mark.Y1), New DPoint(mark.X2, mark.Y2)))
            project.SetDefaults(item)
            Dim own = Not plain OrElse part.KeepsRadius(mark.Angle, mark.Radius)
            SetBendNote(item, New BendNote With {.Up = mark.Up, .Angle = Math.Round(mark.Angle, 4), .Radius = If(own AndAlso Not Double.IsNaN(mark.Radius), Math.Round(mark.Radius, 4), 0), .Known = True})
            result.Add(item)
        Next
        Return result
    End Function

    ''' <summary>3D keha asemele selle lahtilaotus. body Nothing: tavaline keha, mille laotus loeti STEP-ist.</summary>
    Private Sub ShowFlatOf(item As IGeoObject, part As SheetPart, body As SheetBody)
        ' Tööriista oma raadiust joonisele ei kirjutata: teise paksusega tuleb see uuesti tööriistast, nagu joonestatud detailil.
        Dim plain = body IsNot Nothing AndAlso toolRadius > 0 AndAlso Not body.RadiusTyped AndAlso Not Differs(part, toolRadius, toolNeutral)
        Dim drawn As List(Of IGeoObject)
        Try
            drawn = DrawingFromPart(part, plain)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
            Diagnostics.EventInfo("Joonestus 2D: detailist ei saanud lahtilaotust", ex.Message)
            Say(DxfSorter.UiText.Translate("Detailist ei saanud lahtilaotust:") & " " & DxfSorter.UiText.Translate(ex.Message))
            Return
        End Try
        PickNothing()
        AsOneStep(Sub()
                      DrawingModel.Remove(item)
                      For Each one In drawn
                          DrawingModel.Add(one)
                      Next
                  End Sub)
        flatStock.AddOrUpdate(item, New FlatRecord With {.Thickness = part.Thickness, .Neutral = If(plain, 0, part.KFactor)})
        GuessedThickness(False)
        DrawingBehind(item)
        TryCast(cad.CadFrame.ActiveView, ModelView)?.ZoomTotal(1.1)
        RefreshMarks()
        RefreshStructure()
        ' Avatud mudeli laotus on mudeli enda raadiuse ja K-teguriga: kui see ei ole valitud tööriista oma, öeldakse see välja.
        ' Painutusest tulnud mudel (ToolFlat) on oma raadiusega, aga tööriista mahaarvamisega: siis teadet ei ole.
        Dim foreign = body IsNot Nothing AndAlso toolRadius > 0 AndAlso Differs(part, If(body.RadiusTyped, body.Radius, toolRadius), If(body.RadiusTyped, body.Neutral, toolNeutral)) AndAlso ToolFlat(part) IsNot part
        Report(DxfSorter.UiText.Translate("3D detaili lahtilaotus. Muuda joonist ja vajuta 3D: detail volditakse uuesti.") &
               If(foreign, " " & DxfSorter.UiText.Translate("Laotus on mudeli enda raadiuse ja K-teguriga, mitte valitud tööriista järgi: Painutuse PL võib erineda. Tööriista järgi arvutab 3D paneeli nupp Arvuta tööriista järgi ümber."), ""))
    End Sub

    ''' <summary>Mudelis on üks tavaline keha (STEP, mida ei saanud seinteks jagada, või väljapressitud plaat): kui see on ühe paksusega leht,
    ''' näitab 2D selle lahtilaotust.</summary>
    Private Sub UnfoldSolid()
        Dim items = SceneItems()
        If items.Count <> 1 OrElse Not TypeOf items(0) Is Solid Then Return
        Dim part As SheetPart
        Try
            Cursor = System.Windows.Forms.Cursors.WaitCursor
            Dim target = TempFile("keha.step"), leftOut = 0
            WriteStep(target, leftOut)
            part = SheetPart.FlatOfStep(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 2D: kehast ei saanud lahtilaotust", ex.Message)
            Say("Sellest kehast ei saanud siin lahtilaotust teha: 2D-s on näha selle pealtvaade. Lehtdetaili lahtilaotuse saab Painutusest.")
            Return
        Finally
            Cursor = System.Windows.Forms.Cursors.Default
        End Try
        ShowFlatOf(items(0), part, Nothing)
    End Sub

    ' Keha → selle laotuse paksus ja K-tegur (0 = tööriistast).
    Private NotInheritable Class FlatRecord
        Public Property Thickness As Double
        Public Property Neutral As Double
    End Class
    Private ReadOnly flatStock As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, FlatRecord)

    ''' <summary>Joonisel on nüüd selle keha laotus: paksus, K-tegur ja keha, mis muutmata joonise korral 3D-sse tagasi tuleb. Need ei ole
    ''' joonise elemendid, seepärast seatakse need ka tagasivõtmisel ja uuesti tegemisel.</summary>
    Private Sub DrawingBehind(item As IGeoObject)
        Dim source = OriginOf(item), stock As FlatRecord = Nothing, sheet = SheetOf(item)
        If source IsNot Nothing Then
            drawnThickness = sheet.Part.Thickness
            drawnNeutral = If(source.OwnRadius, 0, source.Neutral)
        ElseIf flatStock.TryGetValue(item, stock) Then
            drawnThickness = stock.Thickness
            drawnNeutral = stock.Neutral
            bodyBehind = (cad.CadFrame.Project, item, DrawingPrint())
        End If
    End Sub

    ' Ainus objekt mudelis, kui see on lehtdetail või keha, mille laotus on joonisel olnud; muidu Nothing.
    Private Function BodyAlone() As IGeoObject
        Dim items = SceneItems(), stock As FlatRecord = Nothing
        Return If(items.Count = 1 AndAlso (SheetOf(items(0)) IsNot Nothing OrElse flatStock.TryGetValue(items(0), stock)), items(0), Nothing)
    End Function

    ''' <summary>Tagasivõtmine üle 2D ja 3D vahetuse võtab tagasi ka vaate: muidu oleks 2D-s näha detaili pealtvaade, mida muuta ei saa,
    ''' ja 3D-s joonise jooned. folded: 3D detail, mis oli mudelis enne käsku.</summary>
    Private Sub FollowView(folded As IGeoObject)
        If folded IsNot Nothing AndAlso OnlyDrawing() Then
            DrawingBehind(folded)
            If Not draftStyle Then RaiseEvent WantsDraftStyle()
        ElseIf draftStyle AndAlso folded Is Nothing AndAlso BodyAlone() IsNot Nothing Then
            RaiseEvent WantsSolidStyle()
        Else
            Return
        End If
        ShowPartBar()
    End Sub

    ''' <summary>Joonist ei muudetud: 3D-sse tuleb tagasi seesama keha.</summary>
    Private Function BodyBack() As Boolean
        If bodyBehind.Item Is Nothing OrElse bodyBehind.Owner IsNot cad.CadFrame.Project OrElse DrawingPrint() <> bodyBehind.Print Then Return False
        Dim drawn = SceneItems(), body = bodyBehind.Item
        AsOneStep(Sub()
                      For Each item In drawn
                          DrawingModel.Remove(item)
                      Next
                      DrawingModel.Add(body)
                  End Sub)
        FollowSheet()
        FitScene()
        RefreshMarks()
        RefreshStructure()
        Report("")
        Return True
    End Function

    ' Joonise kuju tekstina (järjekorrast sõltumata): elemendid 0,001 mm täpsusega, painded, paksus ja materjal.
    Private Function DrawingPrint() As String
        Dim number = Function(value As Double) (Math.Round(value, 3) + 0.0).ToString("0.###", CultureInfo.InvariantCulture)
        Dim rows As New List(Of String)
        For Each item In SceneItems()
            Dim row = item.GetType().Name
            If IsBendLine(item) Then
                Dim note = BendNoteOf(item)
                row &= If(note.Up, " ü", " a") & number(note.Angle) & "/" & number(note.Radius) & note.Known
            End If
            For Each found In RawPieces(item)
                If found.Curve Is Nothing Then
                    Dim box = item.GetBoundingBox()
                    row &= " " & number(box.Xmin) & "," & number(box.Ymin) & "," & number(box.Xmax) & "," & number(box.Ymax)
                Else
                    Dim a = found.Curve.At(0), m = found.Curve.At(0.5), b = found.Curve.At(1)
                    row &= " " & String.Join(",", {a.X, a.Y, m.X, m.Y, b.X, b.Y}.Select(number))
                End If
            Next
            rows.Add(row)
        Next
        rows.Sort(StringComparer.Ordinal)
        Return number(drawnThickness) & "|" & sheetMaterial & "|" & number(drawnNeutral) & "|" & String.Join(";", rows)
    End Function

    ''' <summary>Suure raadiusega paine tehakse pingis sammudega: joonisel on näha painde ala ja sammude jooned (nagu Painutuse laotusel).
    ''' Need on ainult pildil, mitte joonise elemendid – painde andmed on keskmisel joonel.</summary>
    Private Sub PaintRolling(paint As IPaintTo3D, a As DPoint, b As DPoint, note As BendNote)
        If Not note.Known OrElse Not (drawnThickness > 0) OrElse Not (note.Radius > SheetMetalModel.RolledRadiusFactor * drawnThickness) Then Return
        Dim zone = note.Angle * Math.PI / 180 * (note.Radius + If(drawnNeutral > 0, drawnNeutral, BentSolidStep.KFactor) * drawnThickness)
        Dim count = StepBending.DefaultRolledSteps(note.Angle, note.Radius, drawnThickness)
        If count < 2 OrElse zone / count < PixelsToMm(3) Then Return
        paint.SetColor(If(darkCanvas, Color.FromArgb(255, 165, 60), Color.FromArgb(200, 100, 0)))
        Dim along = (b - a).Unit(), across = along.Left(), length = a.DistanceTo(b)
        Dim dash = PixelsToMm(3), pitch = PixelsToMm(9)
        Dim seen = TryCast(cad.CadFrame.ActiveView, ModelView)?.GetVisibleBoundingRect()
        If seen Is Nothing Then Return
        For index = 0 To count - 1
            Dim shift = ((index + 0.5) / count - 0.5) * zone * across
            Dim start = a + shift, place = 0.0
            ' Ainult see osa, mis on aknas: suure suurenduse korral oleks kogu joonel sadu tuhandeid punkte.
            Dim first = 0.0, last = length
            For Each side In {(start.X, along.X, seen.Value.Left, seen.Value.Right), (start.Y, along.Y, seen.Value.Bottom, seen.Value.Top)}
                If Math.Abs(side.Item2) < 0.000001 Then
                    If side.Item1 < side.Item3 OrElse side.Item1 > side.Item4 Then last = -1
                Else
                    Dim t0 = (side.Item3 - side.Item1) / side.Item2, t1 = (side.Item4 - side.Item1) / side.Item2
                    first = Math.Max(first, Math.Min(t0, t1))
                    last = Math.Min(last, Math.Max(t0, t1))
                End If
            Next
            place = Math.Floor(first / pitch) * pitch
            While place < last
                Dim p = start + place * along, q = start + Math.Min(length, place + dash) * along
                paint.Polyline({New GeoPoint(p.X, p.Y, 0), New GeoPoint(q.X, q.Y, 0)})
                place += pitch
            End While
        Next
    End Sub
End Class
