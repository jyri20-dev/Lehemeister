Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text.RegularExpressions
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.40.0 (Jüri 25.12.2026: "kui joonist tehtud, saab saata painutusse, või vastupidi painutusest Joonistusse"): paindejoon 2D joonisel.
' Joon on kihil Bend Lines Up või Bend Lines Down (need kihid loevad Painutus, 3D ja laseri fail), nurk ja raadius on joone enda küljes –
' joont saab nihutada, trimmida, kopeerida ja peegeldada, andmed käivad kaasas. Faili kirjutatakse need tekstina joone kõrvale, nagu
' Painutus ja teised programmid seda teevad; avamisel loetakse sama tekst jälle joone külge.
Partial Friend NotInheritable Class CadWorkspace

    Private Const BendUpLayer As String = "Bend Lines Up"
    Private Const BendDownLayer As String = "Bend Lines Down"
    Private Const BendTextLayer As String = "Bend Dimensions"
    Private Const BendDataKey As String = "Lehemeister.Paine"
    Private Const BendPatternName As String = "Paindejoon"

    Private Shared ReadOnly BendNotePattern As New Regex("^\s*(?:(?<d>UP|DOWN|ÜLES|ALLA)\s*)?(?<a>\d+(?:[.,]\d+)?)\s*[°º˚](?:\s*R\s?(?<r>\d+(?:[.,]\d+)?))?\s*$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly NeutralNotePattern As New Regex("^\s*K\s*=\s*(?<k>0?[.,]\d+)\s*$", RegexOptions.CultureInvariant)
    Private Shared ReadOnly StockNotePattern As New Regex("^\s*t\s*=\s*(?<t>\d+(?:[.,]\d+)?)\s*(mm)?\s*$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

    ''' <summary>Paindejoone andmed. Raadius 0: tuleb Painutuses tööriistast.</summary>
    Private Structure BendNote
        Public Up As Boolean
        Public Angle As Double
        Public Radius As Double
        ''' <summary>Nurk on teada (jooniselt loetud paindejoonel võib see puududa).</summary>
        Public Known As Boolean

        Public Overrides Function ToString() As String
            Return Angle.ToString("0.##", CultureInfo.InvariantCulture) & "°" & If(Radius > 0, " R" & Radius.ToString("0.##", CultureInfo.InvariantCulture), "")
        End Function
    End Structure

    ' Viimati antud paine kehtib järgmistele, kuni seda muudetakse.
    Private newBend As New BendNote With {.Up = True, .Angle = 90, .Radius = 0, .Known = True}
    ''' <summary>2D joonise lehe paksus (0 = teadmata): jooniselt, Painutusest või Painutusse saatmisel küsitud.</summary>
    Private drawnThickness As Double
    ' Laotuse K-tegur (tekst K=… paindejoonte kõrval); 0 = teadmata, kehtib vaikimisi tegur.
    Private drawnNeutral As Double

    Private Shared Function IsBendLine(item As IGeoObject) As Boolean
        Return item.Layer IsNot Nothing AndAlso TypeOf item Is Line AndAlso DraftLayers.KindOf(item.Layer.Name) = DraftLayers.Bend
    End Function

    Private Shared Function BendNoteOf(item As IGeoObject) As BendNote
        Dim note As New BendNote With {.Up = Not item.Layer.Name.Contains("Down", StringComparison.OrdinalIgnoreCase)}
        Dim parts = TryCast(item.UserData.GetData(BendDataKey), String)?.Split(";"c)
        If parts Is Nothing OrElse parts.Length < 2 Then Return note
        note.Known = Double.TryParse(parts(0), NumberStyles.Float, CultureInfo.InvariantCulture, note.Angle)
        Double.TryParse(parts(1), NumberStyles.Float, CultureInfo.InvariantCulture, note.Radius)
        Return note
    End Function

    Private Sub SetBendNote(item As IGeoObject, note As BendNote)
        Dim name = If(note.Up, BendUpLayer, BendDownLayer)
        Dim project = cad.CadFrame.Project
        item.Layer = project.LayerList.CreateOrFind(name)
        Dim colours = TryCast(item, CADability.Attribute.IColorDef)
        If colours IsNot Nothing Then colours.ColorDef = project.ColorList.CreateOrFind(If(note.Up, "Paine üles", "Paine alla"), If(note.Up, Color.FromArgb(0, 200, 80), Color.FromArgb(70, 150, 255)))
        Dim pattern = TryCast(item, CADability.Attribute.ILinePattern)
        If pattern IsNot Nothing Then
            ' 1.44.1: kriipsud on ekraanil alati sama pikad. Joonise ühikutes kriips (1 mm) näis kaugemalt vaadates pideva joonena.
            Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
            Dim dashed = project.LinePatternList.CreateOrFind(BendPatternName, 9 * ratio, 5 * ratio)
            dashed.Scale = CADability.Attribute.LinePattern.Scaling.Device
            pattern.LinePattern = dashed
        End If
        ' Kasutaja andmeid tagasivõtmine ei taasta: olemasoleva joone muutmisel tehakse uus joon (StepsBendChange).
        If note.Known Then
            item.UserData(BendDataKey) = note.Angle.ToString("R", CultureInfo.InvariantCulture) & ";" & note.Radius.ToString("R", CultureInfo.InvariantCulture)
        Else
            item.UserData.Remove(BendDataKey)
        End If
    End Sub

    Private Function BendLines() As List(Of IGeoObject)
        Return SceneItems().Where(AddressOf IsBendLine).ToList()
    End Function

    Private Sub PlaceBend(curve As DraftCurve, note As BendNote)
        Dim item = MakeShape(curve)
        cad.CadFrame.Project.SetDefaults(item)
        SetBendNote(item, note)
        DrawingModel.Add(item)
        lastStructureCount = -1
    End Sub

    ' ---------- käsud ----------

    Private Function BendLead() As String
        Return DxfSorter.UiText.Translate(If(newBend.Up, "Paine üles", "Paine alla")) & " " & newBend.ToString()
    End Function

    ' Trükitud paine: nurk ja soovi korral raadius (90 2); miinusega nurk on paine alla.
    Private Function TakeBend(numbers As IList(Of Double)) As Boolean
        If numbers.Count = 0 Then Return False
        Dim angle = Math.Abs(numbers(0))
        If angle < 0.5 OrElse angle >= 180 Then
            Say("Painde nurk peab olema 0,5 kuni 180 kraadi.")
            Return False
        End If
        If numbers.Count > 1 AndAlso numbers(1) < 0 Then
            Say("Raadius ei saa olla negatiivne.")
            Return False
        End If
        newBend = New BendNote With {.Up = numbers(0) > 0, .Angle = angle, .Radius = If(numbers.Count > 1, numbers(1), newBend.Radius), .Known = True}
        Return True
    End Function

    ''' <summary>Paindejoon servaga paralleelselt nagu paralleelne abijoon: nurk, kaugus ja klõps serval (või serv enne ja kaugus pärast). Joon
    ''' tuleb kohe kontuurist kontuurini; sama kaugus kehtib järgmistele servadele kuni Esc.</summary>
    Private Iterator Function StepsBendLine() As IEnumerable(Of CadStep)
        Dim kept = 0.0
        ' Nurk on antud (trükitud või Enteriga samaks jäetud): järgmine arv on kaugus.
        Dim angled = False
        Do
            Dim outlines = DraftParts.Find(ContourPieces().Select(Function(found) found.Curve).ToList())
            ' Kontuurist kontuurini; kui kontuur ei ole veel kinni, jääb joon serva pikkuseks.
            Dim across = Function(edge As DraftCurve, value As Double, near As DPoint) As DraftCurve
                             Dim line = edge.Offset(value)
                             For Each part In outlines
                                 Dim inside = DraftParts.Across(part.Outer, line, near)
                                 If inside IsNot Nothing AndAlso inside.Distance(line.Nearest(near)) < inside.Length + line.Length Then Return inside
                             Next
                             Return line
                         End Function
            ' Pool, kuhu joon tuleb: hiire pool. Detaili välisserval on paine ainult detaili sees, ka siis, kui hiir oli veidi väljas.
            Dim signed = Function(edge As DraftCurve, value As Double, p As DPoint) As Double
                             Dim across_ = edge.Heading(0).Left(), way = If((p - edge.A).Dot(across_) < 0, -1, 1)
                             Dim held_ = Function(turn As Integer) outlines.Any(Function(part) part.Holds(edge.At(0.5) + turn * 0.3 * across_))
                             Return value * If(held_(-way) AndAlso Not held_(way), -way, way)
                         End Function
            Dim outside = Function(edge As DraftCurve, line As DraftCurve) line IsNot Nothing AndAlso outlines.Any(Function(part) part.Holds(edge.At(0.5))) AndAlso Not outlines.Any(Function(part) part.Holds(line.At(0.5)))
            Dim held = kept
            Dim pick = AskItem(If(held > 0, "Klõpsa serva detaili pool: paindejoon tuleb kohe. Uus arv muudab kaugust, kaks arvu nurka ja kaugust (45 30). Esc lõpetab.",
                               If(angled, "Sisesta kaugus servast või klõpsa serva.",
                                          "Sisesta painde nurk või nurk ja kaugus servast (90 30; miinus = alla), või klõpsa kohe serva. Enter jätab nurga samaks.")),
                               Function(found) IsStraight(found) AndAlso Not found.Guide, "Siin ei ole sirget serva.")
            pick.WantsSeveral = True
            pick.WantsBlank = held = 0 AndAlso Not angled
            pick.Lead = BendLead() & If(held = 0, "", " · " & Mm(held))
            If held > 0 Then
                pick.Grip = 40
                ' Trükitud uus kaugus on eelvaates kohe näha.
                Dim shown = Function() Math.Abs(If(RunningSteps()?.TypedNumbers()?.FirstOrDefault(), held))
                pick.Preview = Function(p)
                                   Dim over = RunningSteps().Hover
                                   If Not over.Found OrElse shown() < 0.0000001 Then Return NoCurves
                                   Dim mouse = RunningSteps().RawPointer
                                   Return Ghosts(across(over.Curve, signed(over.Curve, shown(), mouse), mouse))
                               End Function
                pick.Reading = Function(action) If(action.Hover.Found, New List(Of String) From {Mm(shown())}, Nothing)
            End If
            Yield pick
            If pick.Gave = StepAnswer.Blank Then
                angled = True
                Continue Do
            End If
            If pick.Gave = StepAnswer.Value Then
                ' Üks arv: enne nurk, siis kaugus. Mitu arvu: nurk, kaugus ja soovi korral raadius.
                Dim given = pick.Numbers, turned = given.Count > 1 OrElse (held = 0 AndAlso Not angled)
                If turned AndAlso Not TakeBend(If(given.Count > 2, {given(0), given(2)}, {given(0)})) Then Continue Do
                If turned Then angled = True
                If given.Count = 1 AndAlso turned Then Continue Do
                Dim far_ = Math.Abs(given(If(turned, 1, 0)))
                If far_ < 0.0000001 Then Say("Kaugus peab olema nullist erinev.") Else kept = far_
                Continue Do
            End If
            Dim source = pick.Hit.Curve
            If held > 0 Then
                Dim ready = across(source, signed(source, held, pick.Spot), pick.Spot)
                If outside(source, ready) Then Say("Selle kaugusega jääb paindejoon detailist välja.") Else AddBend(ready)
                Continue Do
            End If
            Dim n = source.Heading(0).Left()
            Dim gap = Function(p As DPoint) (p - source.A).Dot(n)
            Dim far As New CadStep With {.Prompt = "Sisesta paindejoone kaugus servast või klõpsa koht.", .Lead = BendLead(), .WantsSpot = True, .WantsValue = True,
                .Chosen = New List(Of DraftCurve) From {source}, .Preview = Function(p) Ghosts(If(Math.Abs(gap(p)) < 0.0000001, Nothing, across(source, gap(p), p))),
                .Reading = Function(action) {Mm(Math.Abs(gap(action.Pointer)))}, .PlaceFor = Function(value, mouse) mouse + (If(gap(mouse) < 0, -value, value) - gap(mouse)) * n}
            Yield far
            Dim distance As Double
            Dim place As DPoint
            If far.Gave = StepAnswer.Value Then
                place = If(RunningSteps()?.RawPointer, source.At(0.5) + n)
                distance = signed(source, Math.Abs(far.Number), place)
                kept = Math.Abs(far.Number)
            Else
                place = far.Spot
                distance = gap(far.Spot)
            End If
            If Math.Abs(distance) < 0.0000001 Then
                Say("Kaugus peab olema nullist erinev.")
                kept = 0
                Continue Do
            End If
            Dim made = across(source, distance, place)
            If outside(source, made) Then
                Say("Selle kaugusega jääb paindejoon detailist välja.")
                kept = 0
            Else
                AddBend(made)
            End If
        Loop
    End Function

    ''' <summary>Paindejoon kahe punkti vahel (kaldu paine või ainult osa servast).</summary>
    Private Iterator Function StepsBendTwoPoints() As IEnumerable(Of CadStep)
        Do
            Dim first = AskSpot("Sisesta paindejoone algus. Arv muudab nurka ja raadiust: 90 2, miinusega on paine alla.")
            first.WantsSeveral = True
            first.Lead = BendLead()
            Yield first
            If first.Gave = StepAnswer.Value Then
                TakeBend(first.Numbers)
                Continue Do
            End If
            Dim a = first.Spot
            Dim second = AskSpot("Sisesta paindejoone lõpp (arv = pikkus hiire suunas).", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
            second.Lead = BendLead()
            Yield second
            If a.DistanceTo(second.Spot) < 0.0000001 Then Say("Punktid on samas kohas.") Else AddBend(DraftCurve.Line(a, second.Spot))
        Loop
    End Function

    ''' <summary>Olemasoleva painde muutmine: nurk ja raadius, siis klõpsud paindejoontel. Tavaline joon saab samuti paindejooneks.</summary>
    Private Iterator Function StepsBendChange() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskItem("Klõpsa joonel, mis saab selle painde. Arv muudab nurka ja raadiust: 90 2, miinusega on paine alla.", Function(found) IsStraight(found) AndAlso Not found.Guide, "Siin ei ole sirget.")
            pick.WantsSeveral = True
            pick.Lead = BendLead()
            Yield pick
            If pick.Gave = StepAnswer.Value Then
                TakeBend(pick.Numbers)
                Continue Do
            End If
            Dim target = pick.Hit
            If TypeOf target.Item Is Line Then
                AsOneStep(Sub()
                              DrawingModel.Remove(target.Item)
                              PlaceBend(target.Curve, newBend)
                          End Sub)
            Else
                ' Murdjoone või ristküliku külg: muu kontuur jääb alles, sellest küljest saab omaette paindejoon.
                AsOneStep(Sub()
                              Rework({New Reshaped(target)})
                              PlaceBend(target.Curve, newBend)
                          End Sub)
            End If
            AfterBends()
        Loop
    End Function

    Private Sub AddBend(curve As DraftCurve)
        If curve Is Nothing OrElse curve.Length < 0.01 Then Return
        If BendLines().Any(Function(item) PiecesOf(item).Any(Function(found) DraftOverlap.Lies(curve, found.Curve))) Then
            Say("See joon on juba olemas.")
            Return
        End If
        AsOneStep(Sub() PlaceBend(curve, newBend))
        AfterBends()
    End Sub

    Private Sub AfterBends()
        Report(DxfSorter.UiText.Translate("Paindejooni joonisel:") & " " & BendLines().Count.ToString(CultureInfo.CurrentCulture) & ". " & DxfSorter.UiText.Translate("Painutatud kuju näitab nupp Tee 3D."))
        ShowPartBar()
        RefreshMarks()
    End Sub

    ' ---------- lõuendil ----------

    ' Nurk ja raadius iga paindejoone keskel: nool üles või alla, tundmatu nurk on küsimärgiga.
    Private Sub PaintBendNotes(paint As IPaintTo3D)
        Dim unit = PixelsToMm(1.05)
        For Each item In BendLines()
            If Not item.IsVisible Then Continue For
            Dim line = DirectCast(item, Line)
            Dim a = Dp(line.StartPoint), b = Dp(line.EndPoint)
            If a.DistanceTo(b) < PixelsToMm(24) Then Continue For
            Dim note = BendNoteOf(item)
            PaintRolling(paint, a, b, note)
            paint.SetColor(If(note.Up, If(darkCanvas, Color.FromArgb(60, 230, 120), Color.FromArgb(0, 130, 50)), If(darkCanvas, Color.FromArgb(120, 180, 255), Color.FromArgb(20, 90, 200))))
            Dim label = If(note.Up, "↑", "↓") & If(note.Known, note.ToString(), "?")
            Dim u = (b - a).Unit()
            Dim mid = a + 0.5 * (b - a)
            ' Püstjoonel paremale, muidu joone kohale.
            Dim steep = Math.Abs(u.Y) > 0.7
            PaintStrokes(paint, label, If(steep, New DPoint(mid.X + PixelsToMm(6), mid.Y - 5 * unit), New DPoint(mid.X - TextWide(label) * unit / 2, mid.Y + PixelsToMm(5))), unit)
        Next
    End Sub

    ' ---------- fail ----------

    ''' <summary>Avatud joonise paindetekstid (90° R2 kihil Bend Dimensions) joonte külge ja paksus (t=2) mällu. Tekst, mis ühegi
    ''' paindejoone kõrval ei ole, jääb joonisele.</summary>
    Private Sub AbsorbBendNotes()
        drawnThickness = 0
        drawnNeutral = 0
        Dim lines = BendLines()
        Dim texts = SceneItems().OfType(Of CADability.GeoObject.Text)().Where(Function(item) item.Layer IsNot Nothing AndAlso DraftLayers.KindOf(item.Layer.Name) = DraftLayers.Note).ToList()
        If texts.Count = 0 AndAlso lines.Count = 0 Then Return
        Dim model = DrawingModel
        For Each item In texts
            Dim stock = StockNotePattern.Match(If(item.TextString, ""))
            If stock.Success Then
                If ReadNumber(stock.Groups("t").Value, drawnThickness) Then model.Remove(item)
                Continue For
            End If
            Dim factor = NeutralNotePattern.Match(If(item.TextString, ""))
            If factor.Success Then
                If ReadNumber(factor.Groups("k").Value, drawnNeutral) Then model.Remove(item)
                Continue For
            End If
            Dim found = BendNotePattern.Match(If(item.TextString, "").Replace("%%d", "°").Replace("%%D", "°"))
            If Not found.Success Then Continue For
            Dim box = item.GetBoundingBox()
            Dim place As New DPoint((box.Xmin + box.Xmax) / 2, (box.Ymin + box.Ymax) / 2)
            Dim reach = 3 * Math.Max(2.5, item.TextSize) + (box.Xmax - box.Xmin) / 2
            Dim near = lines.Where(Function(line) Not BendNoteOf(line).Known).Select(Function(line) (Line:=line, Gap:=MidGap(line, place))).Where(Function(one) one.Gap <= reach).OrderBy(Function(one) one.Gap).FirstOrDefault()
            If near.Line Is Nothing Then Continue For
            Dim note = BendNoteOf(near.Line)
            note.Known = ReadNumber(found.Groups("a").Value, note.Angle)
            If found.Groups("r").Success Then ReadNumber(found.Groups("r").Value, note.Radius)
            SetBendNote(near.Line, note)
            model.Remove(item)
        Next
        ' Nurgata paindejoon: värv ja kriips samad, nurk jääb teadmata.
        For Each line In lines
            If Not BendNoteOf(line).Known Then SetBendNote(line, BendNoteOf(line))
        Next
        cad.CadFrame.Project.Undo.Clear()
    End Sub

    ''' <summary>Avatud joonise paksus tekstist või failinimest, kui see on ühene. Tagastab märkuse olekureale ("" = paksust ei leitud või see
    ''' oli joonisel juba kirjas).</summary>
    Private Function GuessStock(fileName As String, Optional written As Boolean = True) As String
        GuessedThickness(False)
        If drawnThickness > 0 Then Return ""
        Dim texts As New List(Of String)
        If written Then CollectTexts(SceneItems(), texts, 0)
        Dim guess = DxfSorter.StockGuess.Find(fileName, texts)
        If Not (guess.Thickness > 0) Then Return ""
        drawnThickness = guess.Thickness
        GuessedThickness(guess.FromName)
        Return ". " & DxfSorter.UiText.Translate(If(guess.FromName, "Paksus failinimest, kontrolli:", "Paksus joonise tekstist, kontrolli:")) & " " & guess.Thickness.ToString("0.##", CultureInfo.CurrentCulture) & " mm"
    End Function

    Private Shared Sub CollectTexts(items As IEnumerable(Of IGeoObject), texts As List(Of String), depth As Integer)
        For Each item In items
            Dim text = TryCast(item, CADability.GeoObject.Text), block = TryCast(item, Block)
            If text IsNot Nothing Then texts.Add(text.TextString)
            If block IsNot Nothing AndAlso depth < 4 AndAlso texts.Count < 5000 Then CollectTexts(Enumerable.Range(0, block.NumChildren).Select(Function(index) block.Child(index)), texts, depth + 1)
        Next
    End Sub

    Private Shared Function MidGap(item As IGeoObject, place As DPoint) As Double
        Dim line = DirectCast(item, Line)
        Dim a = Dp(line.StartPoint), b = Dp(line.EndPoint)
        Return place.DistanceTo(a + 0.5 * (b - a))
    End Function

    Private Shared Function ReadNumber(text As String, ByRef value As Double) As Boolean
        Return Double.TryParse(text.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value)
    End Function

    ''' <summary>Faili minevad tekstid: iga painde nurk ja raadius joone keskkoha kõrvale, paksus joonise alla.</summary>
    Private Sub AddBendTexts(target As Model, project As Project, size As Double)
        Dim notes As New List(Of (Value As String, Place As DPoint, Height As Double))
        Dim radii As New List(Of Double)
        Dim low = Double.MaxValue, left = Double.MaxValue
        For index = 0 To target.Count - 1
            Dim box = target(index).GetBoundingBox()
            low = Math.Min(low, box.Ymin)
            left = Math.Min(left, box.Xmin)
            If Not IsBendLine(target(index)) Then Continue For
            Dim note = BendNoteOf(target(index))
            If Not note.Known Then Continue For
            If sentTool.Radius > 0 AndAlso Not (note.Radius > 0) AndAlso Not DxfSorter.Bending.ClosedHem.IsHem(note.Angle) Then
                note = New BendNote With {.Up = note.Up, .Angle = note.Angle, .Radius = Math.Round(sentTool.Radius, 2), .Known = True}
            End If
            If Not DxfSorter.Bending.ClosedHem.IsHem(note.Angle) Then radii.Add(note.Radius)
            Dim line = DirectCast(target(index), Line)
            Dim a = Dp(line.StartPoint), b = Dp(line.EndPoint)
            notes.Add((note.ToString(), a + 0.5 * (b - a) + 0.6 * size * (b - a).Unit().Left(), size))
        Next
        If notes.Count = 0 Then Return
        If drawnThickness > 0 Then notes.Add(("t=" & drawnThickness.ToString("0.##", CultureInfo.InvariantCulture), New DPoint(left, low - 4 * size), 1.4 * size))
        ' K-tegur, millega laotus tehti; kinnipressitud äärel (180°) alati, sest ainult siis loetakse 180° tagasi.
        Dim closed = Enumerable.Range(0, target.Count).Any(Function(index) IsBendLine(target(index)) AndAlso BendNoteOf(target(index)).Angle >= DxfSorter.Bending.ClosedHem.MinAngle)
        Dim neutral = If(drawnNeutral > 0 OrElse Not (sentTool.Neutral > 0), drawnNeutral, DxfSorter.Bending.SheetPart.NeutralFor(radii, drawnThickness, sentTool.Radius, sentTool.Neutral, AddressOf DeductionFor))
        If neutral > 0 OrElse closed Then notes.Add(("K=" & If(neutral > 0, neutral, DxfSorter.Bending.BentSolidStep.KFactor).ToString("0.####", CultureInfo.InvariantCulture), New DPoint(left, low - 6.5 * size), size))
        Dim layer = project.LayerList.CreateOrFind(BendTextLayer)
        For Each entry In notes
            Dim item = CADability.GeoObject.Text.Construct()
            project.SetDefaults(item)
            If String.IsNullOrEmpty(item.Font) Then item.Font = "Arial"
            item.TextString = entry.Value
            item.SetDirections(GeoVector.XAxis, GeoVector.YAxis)
            item.TextSize = entry.Height
            item.Location = Gp(entry.Place)
            item.Alignment = CADability.GeoObject.Text.AlignMode.Baseline
            item.LineAlignment = CADability.GeoObject.Text.LineAlignMode.Left
            item.Layer = layer
            target.Add(item)
        Next
    End Sub

    ' ---------- Painutusse ----------

    ''' <summary>Detail, mis läheb Painutusse. Mitme detailiga joonisel küsitakse klõpsuga; ülal valitud detail läheb kohe.</summary>
    Private Sub SendDrawingToBending()
        ChoosePart("Edasi Painutusse", "Joonisel on mitu detaili: klõpsa sellel, mis läheb Painutusse.", AddressOf SendPart)
    End Sub

    ' Detaili jooned: tagasi toodud raam, mõõdud ja muu vormistus ei ole detail.
    Private Function PartPieces() As List(Of Piece)
        Return DrawnPieces().Where(Function(found) ImportRole(found.Item) Is Nothing).ToList()
    End Function

    ' Ühe detailiga joonisel kohe, mitme korral valitud detailiga või küsitakse klõpsuga.
    Private Sub ChoosePart(name As String, prompt As String, work As Action(Of List(Of Piece), DraftPart))
        Dim pieces = PartPieces()
        Dim parts = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList())
        If parts.Count = 0 Then
            UiMessage.Show(Me, "Joonisel ei ole kinnist kontuuri. Painutus vajab detaili väliskontuuri, mis on igalt poolt kinni: lahtised otsad näitab käsk ""Lahtised otsad"" sakil Vaade.",
                           "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If parts.Count > 1 Then
            Dim chosen = SelectedPieces()
            Dim picked = parts.Where(Function(part) part.Members.Any(Function(index) chosen.Any(Function(found) found.Same(pieces(index))))).ToList()
            If picked.Count <> 1 Then
                StartSteps(name, Function() StepsPickPart(prompt, work))
                Return
            End If
            parts = picked
        End If
        work(pieces, parts(0))
    End Sub

    Private Iterator Function StepsPickPart(prompt As String, work As Action(Of List(Of Piece), DraftPart)) As IEnumerable(Of CadStep)
        Dim pieces = PartPieces()
        Dim parts = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList())
        Do
            Dim over = Function(p As DPoint) parts.FirstOrDefault(Function(part) part.Holds(p, PixelsToMm(6)))
            Dim place = AskSpot(prompt, Nothing, Function(p) If(over(p) Is Nothing, NoCurves, over(p).Outer))
            place.FreeSpot = True
            place.WantsFloor = Not draftStyle
            place.Reading = Function(action) Nothing
            Yield place
            Dim target = over(place.Spot)
            If target Is Nothing Then
                Say("Siin ei ole detaili.")
                Continue Do
            End If
            BeginInvoke(New System.Action(Sub() work(pieces, target)))
            Return
        Loop
    End Function

    ' Painutusse minev fail: tööriist, mille raadiuse ja K-teguriga Joonestus sama joonise 3D-s voldiks. Ilma selleta arvaks Painutus raadiuse
    ' paksuse järgi, valiks teise tööriista ja lahtilaotus tuleks teine kui joonisel.
    Private sentTool As (Radius As Double, Neutral As Double)

    ''' <summary>Joonise paksus ja materjal lehe omaks: tööriist, siseraadius ja mahaarvamine. Eelmise detaili jaoks trükitud raadius uuele
    ''' joonisele ei kehti; joonise enda raadius on paindejoone juures kirjas.</summary>
    Private Sub TakeDrawnStock()
        If drawnThickness > 0 Then sheetThickness = drawnThickness
        radiusTyped = False
        Suggest()
    End Sub

    Private Sub SendPart(pieces As List(Of Piece), part As DraftPart)
        Dim members As New HashSet(Of IGeoObject)(part.Members.Select(Function(index) pieces(index).Item))
        Dim bends = members.Where(AddressOf IsBendLine).ToList()
        If bends.Count = 0 Then
            Dim answer = UiMessage.Show(Me, "Detailil ei ole ühtegi paindejoont, seega ei ole Painutusel midagi painutada." & Environment.NewLine & Environment.NewLine &
                                        "Kas lisan paindejoone kohe? Jah = käsk Paindejoon. Ei = saada ainult kontuur, painded lisad Painutuses.", "Joonestus", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question)
            If answer = DialogResult.Yes Then StartSteps("Paindejoon", Function() StepsBendLine())
            If answer <> DialogResult.No Then Return
        ElseIf AskMissingAngles(bends) Then
            Return
        End If
        If bends.Count > 0 AndAlso Not (drawnThickness > 0) Then
            Do
                Dim text = UiMessage.AskText("Lehe paksus (mm):", "Edasi Painutusse", If(sheetThickness > 0, sheetThickness.ToString("0.##", CultureInfo.CurrentCulture), ""))
                If String.IsNullOrWhiteSpace(text) Then Return
                If ReadNumber(text.Trim(), drawnThickness) AndAlso drawnThickness >= 0.3 AndAlso drawnThickness <= 50 Then Exit Do
                drawnThickness = 0
                UiMessage.Show(Me, "Paksus peab olema 0,3 kuni 50 mm.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Loop
        End If
        Try
            Cursor = Cursors.WaitCursor
            Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "Lehemeister", "joonestus")
            Directory.CreateDirectory(folder)
            Dim target = IO.Path.Combine(folder, If(openedName = "", "joonis", openedName) & ".dxf")
            exportOnly = members
            TakeDrawnStock()
            If toolRadius > 0 Then sentTool = (sheetRadius, sheetNeutral)
            Dim leftOut = ExportDrawing(target, True)
            Diagnostics.EventInfo("Joonestus 2D/3D: joonis edasi Painutusse", "painded " & bends.Count.ToString(CultureInfo.InvariantCulture) & "; paksus " &
                                  drawnThickness.ToString("0.##", CultureInfo.InvariantCulture) & "; abijooni välja jäetud " & leftOut.ToString(CultureInfo.InvariantCulture), target)
            RaiseEvent OpenInBending(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: joonise saatmine Painutusse", ex)
        Finally
            exportOnly = Nothing
            sentTool = Nothing
            Cursor = Cursors.Default
        End Try
    End Sub

    ''' <summary>Ainult need objektid lähevad faili (üks detail mitmest); Nothing = kogu joonis.</summary>
    Private exportOnly As HashSet(Of IGeoObject)

    ' Paindejoon ilma nurgata: arvata ei tohi (90° üles oleks vaikne viga). True: nurk küsitakse enne.
    Private Function AskMissingAngles(bends As IEnumerable(Of IGeoObject)) As Boolean
        If bends.All(Function(item) BendNoteOf(item).Known) Then Return False
        UiMessage.Show(Me, "Mõnel paindejoonel ei ole nurka (joonisel küsimärk). Anna see käsuga ""Muuda painet"": trüki nurk ja klõpsa joonel.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        StartSteps("Muuda painet", Function() StepsBendChange())
        Return True
    End Function

    ''' <summary>2D joonis kohe volditud lehtdetailiks: kontuur, avad ja paindejooned. Ctrl+Z toob joonise tagasi.</summary>
    Private Sub FoldDrawing()
        ChoosePart("Volditud 3D", "Joonisel on mitu detaili: klõpsa sellel, mis volditakse.", AddressOf FoldPart)
    End Sub

    Private Sub FoldPart(pieces As List(Of Piece), part As DraftPart)
        FoldNow(pieces, part, False)
    End Sub

    ''' <summary>quiet: ühtegi küsimust ega teadet ei näidata; False, kui detaili ei saanud teha.</summary>
    Private Function FoldNow(pieces As List(Of Piece), part As DraftPart, quiet As Boolean) As Boolean
        Dim members As New HashSet(Of IGeoObject)(part.Members.Select(Function(index) pieces(index).Item))
        If AskMissingAngles(members.Where(AddressOf IsBendLine).ToList()) Then Return False
        Dim inside = part.Members.Select(Function(index) pieces(index)).Where(Function(found) Not IsBendLine(found.Item)).ToList()
        Dim open = DraftContours.Groups(inside.Select(Function(found) found.Curve).ToList()).Where(Function(group) DraftContours.Ordered(group.Select(Function(index) inside(index).Curve).ToList()) Is Nothing).Sum(Function(group) group.Count)
        If open > 0 AndAlso (quiet OrElse UiMessage.Show(Me, "Detaili sees on lahtisi jooni (pilu, märgistus või poolik ava), mida 3D-detailis ei ole." & Environment.NewLine & Environment.NewLine &
                                           "Kas voldin ilma nendeta?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes) Then Return False
        Dim left = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList()).Count - 1
        ' Selle paksuse tööriist: siseraadius ja mahaarvamine.
        TakeDrawnStock()
        RaiseEvent WantsSolidStyle()
        exportOnly = members
        Try
            If Not PlateFromDrawing(quiet) Then Return False
            Report("")
        Finally
            exportOnly = Nothing
        End Try
        If left > 0 Then Report(DxfSorter.UiText.Translate("Joonisele jäi voltimata detaile:") & " " & left.ToString(CultureInfo.CurrentCulture) & ". " & DxfSorter.UiText.Translate("Ctrl+Z toob joonise tagasi."))
        Return True
    End Function

    ''' <summary>Joonis volditi: aken läheb 3D mudeli režiimi.</summary>
    Public Event WantsSolidStyle()
End Class
