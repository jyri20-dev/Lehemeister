Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.39.0 (Jüri 25.12.2026): mis hiire juures näha on.
'   "mõõtmise tööriistad … kui ma sinna klikkan, siis aktiveerib, kui lähen mingi joonele, näitab seda, ni kaua kuni ma esc vajutan" –
'   väärtus on hiire kõrval ja element lilla, täpselt nagu tema 2D CAD-is (seal 25.12.2026 kõik seitse mõõtmise nuppu läbi proovitud);
'   "kui klikkan mõõdule ja kuskile peale lähen, siis võiks see seda juba ka näidata" – mõõt on hiire all kohe valmis kujul;
'   "trimmimine võiks töötada nagu AutoCAD-il" – kaduv osa tuhmub ja hiire juures on punane rist.
Partial Friend NotInheritable Class CadWorkspace

    ' ---------- väärtus hiire kõrval ----------

    ' Tähed ja numbrid joontena (laius 5, kõrgus 10 ühikut): sama teravad iga suurenduse juures ja ei sõltu ekraani kirjadest.
    Private Shared ReadOnly GlyphData As New Dictionary(Of Char, (Wide As Double, Strokes As String)) From {
        {"0"c, (5, "0,2 0,8 1.5,10 3.5,10 5,8 5,2 3.5,0 1.5,0 0,2")},
        {"1"c, (4, "0.5,8 2.5,10 2.5,0")},
        {"2"c, (5, "0,8 1.5,10 3.5,10 5,8 5,6.5 0,0 5,0")},
        {"3"c, (5, "0,8.5 1.5,10 3.5,10 5,8.5 5,6.8 3.5,5.4 1.8,5.4;3.5,5.4 5,4 5,1.5 3.5,0 1.5,0 0,1.5")},
        {"4"c, (5, "4,0 4,10 0,3 5,3")},
        {"5"c, (5, "5,10 0.6,10 0,5.5 1.5,6.4 3.5,6.4 5,5 5,1.5 3.5,0 1.5,0 0,1.5")},
        {"6"c, (5, "4.5,10 2,8 0,4.5 0,1.5 1.5,0 3.5,0 5,1.5 5,4.2 3.5,5.7 1.5,5.7 0,4.2")},
        {"7"c, (5, "0,10 5,10 2,0")},
        {"8"c, (5, "1.5,5.4 0,6.9 0,8.5 1.5,10 3.5,10 5,8.5 5,6.9 3.5,5.4 1.5,5.4 0,4 0,1.5 1.5,0 3.5,0 5,1.5 5,4 3.5,5.4")},
        {"9"c, (5, "0.5,0 3,2 5,5.5 5,8.5 3.5,10 1.5,10 0,8.5 0,5.8 1.5,4.3 3.5,4.3 5,5.8")},
        {"."c, (1, "0,0 0.9,0 0.9,0.9 0,0.9 0,0")},
        {","c, (1, "0.8,1 0.8,0 0,-1.8")},
        {"-"c, (4, "0,4.6 4,4.6")},
        {"+"c, (5, "0,4.6 5,4.6;2.5,2.1 2.5,7.1")},
        {"="c, (5, "0,6 5,6;0,3 5,3")},
        {"/"c, (4, "0,0 4,10")},
        {"°"c, (3, "0,8.7 1.3,10 2.6,8.7 1.3,7.4 0,8.7")},
        {"×"c, (5, "0.8,1.5 4.2,6.5;0.8,6.5 4.2,1.5")},
        {"Ø"c, (6, "0,3 0,7 1.7,9 4.3,9 6,7 6,3 4.3,1 1.7,1 0,3;-0.4,0 6.4,10")},
        {"Δ"c, (6, "0,0 3,9.5 6,0 0,0")},
        {"∠"c, (6, "6,0 0,0 4.6,7.5")},
        {"R"c, (5, "0,0 0,10 3.5,10 5,8.6 5,6.4 3.5,5 0,5;2.6,5 5,0")},
        {"L"c, (4.5, "0,10 0,0 4.5,0")},
        {"X"c, (5, "0,0 5,10;0,10 5,0")},
        {"Y"c, (5, "0,10 2.5,5 5,10;2.5,5 2.5,0")},
        {"↑"c, (4, "2,0 2,10;0,6.6 2,10 4,6.6")},
        {"↓"c, (4, "2,10 2,0;0,3.4 2,0 4,3.4")},
        {"?"c, (5, "0.3,8 1.5,10 3.8,10 5,8.4 5,6.8 2.6,4.6 2.6,2.8;2.2,0 3,0 3,0.8 2.2,0.8 2.2,0")},
        {" "c, (3, "")}}

    Private Shared ReadOnly glyphs As New Dictionary(Of Char, (Wide As Double, Strokes As DPoint()()))

    Private Shared Function GlyphOf(letter As Char) As (Wide As Double, Strokes As DPoint()())
        Dim known As (Wide As Double, Strokes As DPoint()()) = Nothing
        If glyphs.TryGetValue(letter, known) Then Return known
        Dim raw As (Wide As Double, Strokes As String) = Nothing
        If GlyphData.TryGetValue(letter, raw) Then
            Dim culture = Globalization.CultureInfo.InvariantCulture
            known = (raw.Wide, raw.Strokes.Split(";"c, StringSplitOptions.RemoveEmptyEntries).Select(
                Function(line) line.Split(" "c).Select(Function(pair)
                                                           Dim cut = pair.IndexOf(","c)
                                                           Return New DPoint(Double.Parse(pair.Substring(0, cut), culture), Double.Parse(pair.Substring(cut + 1), culture))
                                                       End Function).ToArray()).ToArray())
        Else
            known = (3, Array.Empty(Of DPoint())())
        End If
        glyphs(letter) = known
        Return known
    End Function

    ''' <summary>Teksti laius sama ühikuga, millega see joonistatakse.</summary>
    Private Shared Function TextWide(text As String) As Double
        Return text.Sum(Function(letter) GlyphOf(letter).Wide + 2.0)
    End Function

    ''' <summary>Tekst joontena; corner on alumine vasak nurk, unit ühe ühiku pikkus millimeetrites (täht on 10 ühikut kõrge).</summary>
    Private Shared Sub PaintStrokes(paint As IPaintTo3D, text As String, corner As DPoint, unit As Double)
        Dim left = corner.X
        For Each letter In text
            Dim glyph = GlyphOf(letter)
            Dim x = left
            For Each line In glyph.Strokes
                paint.Polyline(line.Select(Function(p) New GeoPoint(x + p.X * unit, corner.Y + p.Y * unit, 0)).ToArray())
            Next
            left += (glyph.Wide + 2.0) * unit
        Next
    End Sub

    Private Sub PaintReading(paint As IPaintTo3D, lines As IList(Of String), at As DPoint)
        If lines Is Nothing OrElse lines.Count = 0 Then Return
        Dim unit = PixelsToMm(1.25), row = PixelsToMm(18)
        ' Haaratud punkti märk on hiire ümber: tekst algab sellest väljast.
        Dim left = at.X + PixelsToMm(24), top = at.Y + PixelsToMm(18) + (lines.Count - 1) * row
        ' Lõuendi serva juures tuleb tekst teisele poole hiirt.
        Dim view = TryCast(cad.CadFrame.ActiveView, ModelView)
        If view IsNot Nothing Then
            Dim seen = view.GetVisibleBoundingRect()
            Dim wide = lines.Max(Function(line) TextWide(line)) * unit
            If left + wide > seen.Right Then left = at.X - PixelsToMm(24) - wide
            If top + 10 * unit > seen.Top Then top = at.Y - PixelsToMm(36)
        End If
        paint.SetLineWidth(ScreenWidth(1.4))
        paint.SetColor(If(darkCanvas, Color.White, Color.Black))
        For index = 0 To lines.Count - 1
            PaintStrokes(paint, lines(index), New DPoint(left, top - index * row), unit)
        Next
    End Sub

    ' ---------- mis suurus hiire juurde tuleb ----------

    Private Shared Function LineAngle(curve As DraftCurve) As String
        Return Degrees(curve.Heading(0).Angle)
    End Function

    ''' <summary>Elemendi mõõt lühidalt: joonel pikkus, ringil läbimõõt ja raadius, kaarel raadius ja pikkus.</summary>
    Private Shared Function SizeOf_(curve As DraftCurve) As List(Of String)
        If curve Is Nothing Then Return Nothing
        If Not curve.IsArc Then Return New List(Of String) From {If(curve.Endless, "∠ " & LineAngle(curve), Mm(curve.Length))}
        If curve.IsCircle Then Return New List(Of String) From {"Ø " & Mm(2 * curve.Radius), "R " & Mm(curve.Radius)}
        Return New List(Of String) From {"R " & Mm(curve.Radius), "L " & Mm(curve.Length)}
    End Function

    ' Väärtus hiire juures käib joonistamise ajal sisse ja välja lülitiga „Mõõt hiirel“ (mõõtmise käskudel on see alati näha).
    Private liveSizes As Boolean = True

    ''' <summary>Joonistamise ajal: eelvaates oleva kuju suurus (joone pikkus ja nurk, ringi läbimõõt, ristküliku laius ja kõrgus).</summary>
    Private Function SizeOfGhost(ghost As IList(Of DraftCurve)) As List(Of String)
        If Not liveSizes OrElse ghost Is Nothing OrElse ghost.Count = 0 Then Return Nothing
        If ghost.Any(Function(curve) curve.Endless OrElse curve.Length > AuxReach * 0.9) Then Return Nothing
        If ghost.Count = 1 Then
            Dim only = ghost(0)
            If only.Length < 0.0000001 Then Return Nothing
            Return If(only.IsArc, SizeOf_(only), New List(Of String) From {Mm(only.Length), "∠ " & LineAngle(only)})
        End If
        If ghost.Count = 4 AndAlso ghost.All(Function(curve) Not curve.IsArc) Then
            Dim xs = ghost.SelectMany(Function(curve) {curve.A.X, curve.B.X}).ToList(), ys = ghost.SelectMany(Function(curve) {curve.A.Y, curve.B.Y}).ToList()
            Dim wide = xs.Max() - xs.Min(), tall = ys.Max() - ys.Min()
            If ghost.All(Function(curve) Math.Abs(curve.A.X - curve.B.X) < 0.0000001 OrElse Math.Abs(curve.A.Y - curve.B.Y) < 0.0000001) Then Return New List(Of String) From {Mm(wide) & " × " & Mm(tall)}
        End If
        Return Nothing
    End Function

    ' ---------- kaduv osa ----------

    Private Sub PaintFading(paint As IPaintTo3D, gone As IEnumerable(Of DraftCurve), at As DPoint)
        Dim any = False
        paint.SetLineWidth(ScreenWidth(3))
        For Each curve In gone
            any = True
            Trace_(paint, curve, If(darkCanvas, Color.FromArgb(62, 66, 72), Color.FromArgb(206, 210, 216)))
        Next
        If Not any Then Return
        Dim s = PixelsToMm(4.5), x = at.X + PixelsToMm(13), y = at.Y + PixelsToMm(13)
        paint.SetLineWidth(ScreenWidth(2.4))
        paint.SetColor(Color.FromArgb(240, 50, 50))
        Stroke(paint, New GeoPoint(x - s, y - s, 0), New GeoPoint(x + s, y + s, 0))
        Stroke(paint, New GeoPoint(x - s, y + s, 0), New GeoPoint(x + s, y - s, 0))
    End Sub

    ''' <summary>Katkendlik joon ekraani pikslites (lõikejoon).</summary>
    Private Sub PaintDashes(paint As IPaintTo3D, route As IList(Of DPoint), colour As Color)
        paint.SetColor(colour)
        Dim dash = PixelsToMm(6), gap = PixelsToMm(4)
        For index = 1 To route.Count - 1
            Dim a = route(index - 1), b = route(index)
            Dim length = a.DistanceTo(b)
            If length <= 0 OrElse length / (dash + gap) > 2000 Then Continue For
            Dim u = (b - a).Unit()
            Dim t = 0.0
            While t < length
                Stroke(paint, Gp(a + t * u), Gp(a + Math.Min(length, t + dash) * u))
                t += dash + gap
            End While
        Next
    End Sub

    ' ---------- trimmimine nagu AutoCAD-is ----------

    Private Shared ReadOnly NoCurves As New List(Of DraftCurve)

    ''' <summary>
    ''' Lõikeservad ühele elemendile: joonise teised elemendid ja nähtavad abijooned (teljed nullpunktis mitte). Kontuuri ei lõika
    ''' paindejoon ega märkus: muidu jääks laotuse küljest iga paindejoone juures tükk alles.
    ''' </summary>
    Private Function EdgesFor(target As Piece) As List(Of DraftCurve)
        Return AllPieces().Where(Function(found) found.Curve IsNot Nothing AndAlso Not found.Same(target) AndAlso
            If(found.Guide, auxShown AndAlso Not IsAxisGuide(found.Item), target.Kind <> DraftLayers.Contour OrElse found.Kind = DraftLayers.Contour)).Select(Function(found) found.Curve).ToList()
    End Function

    Private Shared Function ShiftHeld() As Boolean
        Return (System.Windows.Forms.Control.ModifierKeys And System.Windows.Forms.Keys.Shift) <> 0
    End Function

    ''' <summary>Kõik, mida lõikejoon läbib: element ja mis temast alles jääb.</summary>
    Private Function CutByFence(fence As IList(Of DPoint)) As List(Of (Target As Piece, Outcome As TrimCut, Struck As List(Of DPoint), Edges As List(Of DraftCurve)))
        Dim result As New List(Of (Target As Piece, Outcome As TrimCut, Struck As List(Of DPoint), Edges As List(Of DraftCurve)))
        If fence Is Nothing OrElse fence.Count < 2 Then Return result
        For Each found In DrawnPieces()
            Dim hits = DraftTrim.Struck(found.Curve, fence)
            If hits.Count = 0 Then Continue For
            Dim edges = EdgesFor(found)
            result.Add((found, DraftTrim.CutAll(found.Curve, hits, edges), hits, edges))
        Next
        Return result
    End Function

    ''' <summary>Täpselt samal kohal olevad topelt jooned, millest kaob sama osa: muidu paistaks, nagu trimmimine ei teinud midagi.</summary>
    Private Function Twins(target As Piece, removed As DraftCurve) As List(Of (Target As Piece, Outcome As TrimCut))
        Dim result As New List(Of (Target As Piece, Outcome As TrimCut))
        For Each found In DrawnPieces()
            If found.Same(target) OrElse Not DraftOverlap.Lies(removed, found.Curve) Then Continue For
            Dim cut = DraftTrim.Cut(found.Curve, removed.At(0.5), EdgesFor(found))
            If Math.Abs(cut.Removed.Length - removed.Length) <= 0.01 Then result.Add((found, cut))
        Next
        Return result
    End Function

    ' Element, mille otsa lõikejoon läbib, ja see osa, mis pikendades juurde tuleb.
    Private Function StretchedByFence(fence As IList(Of DPoint)) As List(Of (Source As Piece, Longer As DraftCurve, Added As DraftCurve))
        Dim result As New List(Of (Source As Piece, Longer As DraftCurve, Added As DraftCurve))
        If fence Is Nothing OrElse fence.Count < 2 Then Return result
        For Each found In DrawnPieces()
            Dim hits = DraftTrim.Struck(found.Curve, fence)
            If hits.Count = 0 Then Continue For
            Dim added As DraftCurve = Nothing
            Dim longer = DraftTrim.Reach(found.Curve, hits(0), EdgesFor(found), added)
            If longer IsNot Nothing Then result.Add((found, longer, added))
        Next
        Return result
    End Function

    ''' <summary>
    ''' Trimmi: klõps eemaldab hiire all oleva osa lähimate lõikumisteni; lõikejoon üle mitme elemendi (kaks klõpsu tühjas kohas või
    ''' lohistamine) korraga. Shift vahetab trimmimise ja pikendamise. Element, mis millegagi ei lõiku, kaob tervikuna.
    ''' </summary>
    Private Iterator Function StepsTrim(extends As Boolean) As IEnumerable(Of CadStep)
        Do
            Dim stretching = Function() extends <> ShiftHeld()
            Dim ask As New CadStep With {.WantsItem = True, .WantsFence = True, .Quiet = True, .Accept = AddressOf IsDrawnCurve,
                .Prompt = If(extends, "Klõpsa elemendi otsa lähedal: see pikeneb järgmise jooneni. Shift trimmib.",
                             "Klõpsa osa, mille tahad ära lõigata, või tõmba lõikejoon üle mitme elemendi. Shift pikendab.")}
            ask.Preview = Function(p)
                              Dim hover = RunningSteps().Hover
                              Dim added As DraftCurve = Nothing
                              If stretching() AndAlso RunningSteps().Fence IsNot Nothing Then Return StretchedByFence(RunningSteps().Fence).Select(Function(one) one.Added).ToList()
                              If stretching() AndAlso hover.Found Then DraftTrim.Reach(hover.Curve, RunningSteps().RawPointer, EdgesFor(hover), added)
                              Return Ghosts(added)
                          End Function
            ask.Fading = Function(action)
                             If stretching() Then Return NoCurves
                             If action.Fence IsNot Nothing Then Return CutByFence(action.Fence).SelectMany(Function(one) one.Struck.Select(Function(spot) DraftTrim.Cut(one.Target.Curve, spot, one.Edges).Removed)).ToList()
                             If Not action.Hover.Found Then Return NoCurves
                             Return New List(Of DraftCurve) From {DraftTrim.Cut(action.Hover.Curve, action.RawPointer, EdgesFor(action.Hover)).Removed}
                         End Function
            Yield ask
            If ask.Gave = StepAnswer.Frame Then
                If stretching() Then
                    StretchByFence(ask.Route)
                Else
                    Dim cut = CutByFence(ask.Route)
                    If cut.Count = 0 Then
                        Say("Lõikejoon ei läbinud ühtegi elementi.")
                    Else
                        Rework(cut.Select(Function(one) New Reshaped(one.Target, one.Outcome.Kept.ToArray())))
                        ReportChanged(cut.Count)
                    End If
                End If
                Continue Do
            End If
            If stretching() Then
                Dim added As DraftCurve = Nothing
                Dim longer = DraftTrim.Reach(ask.Hit.Curve, ask.Spot, EdgesFor(ask.Hit), added)
                If longer Is Nothing Then Say("Selles suunas ei ole joont, milleni pikendada.") Else Rework({New Reshaped(ask.Hit, longer)})
                Continue Do
            End If
            Dim outcome = DraftTrim.Cut(ask.Hit.Curve, ask.Spot, EdgesFor(ask.Hit))
            Dim same = Twins(ask.Hit, outcome.Removed)
            Rework(same.Select(Function(one) New Reshaped(one.Target, one.Outcome.Kept.ToArray())).Prepend(New Reshaped(ask.Hit, outcome.Kept.ToArray())))
            If same.Count > 0 Then
                Report(DxfSorter.UiText.Translate("Samal kohal oli topeltjoon: sama osa kadus mõlemast."))
                Continue Do
            End If
            Report(If(outcome.Whole, DxfSorter.UiText.Translate("Element ei lõiku millegagi: see kustutati tervikuna (Ctrl+Z toob tagasi)."), ""))
        Loop
    End Function

    ''' <summary>
    ''' Topeltjooned: elemendid, mis on tervikuna teise elemendi all (laser lõikaks sama koha kaks korda). Näidatakse esile tõstetult;
    ''' kustutatakse alles siis, kui kasutaja vajutab Enter. Jooned, mis kattuvad ainult osaliselt või mille kustutamine avaks kinnise
    ''' kontuuri, näidatakse eraldi: neid programm ei kustuta.
    ''' </summary>
    Private Iterator Function StepsDoubles() As IEnumerable(Of CadStep)
        Dim known = ContourPieces()
        Dim found_ = DraftOverlap.Find(known.Select(Function(found) found.Curve).ToList())
        Dim extra = found_.Extra.Select(Function(index) known(index)).ToList()
        Dim awkward = found_.Doubtful.Concat(found_.Partly.SelectMany(Function(pair) {pair.First, pair.Second})).Distinct().Select(Function(index) known(index).Curve).ToList()
        If extra.Count = 0 AndAlso awkward.Count = 0 Then
            Report(DxfSorter.UiText.Translate("Topeltjooni ei ole."))
            Return
        End If
        Dim number = Function(count As Integer) " " & count.ToString(Globalization.CultureInfo.CurrentCulture)
        Dim summary = DxfSorter.UiText.Translate("Topeltjooni:") & number(extra.Count)
        If found_.Partly.Count > 0 Then summary &= "   " & DxfSorter.UiText.Translate("kattub osaliselt:") & number(found_.Partly.Count)
        If found_.Doubtful.Count > 0 Then summary &= "   " & DxfSorter.UiText.Translate("kustutamine avaks kontuuri:") & number(found_.Doubtful.Count)
        Report(summary)
        If extra.Count > 0 Then
            Yield New CadStep With {.Prompt = "Esile tõstetud jooned on teise joone all topelt. Enter või OK kustutab need, Esc jätab alles.", .WantsBlank = True, .Holds = True,
                .Chosen = extra.Select(Function(found) found.Curve).ToList()}
            Rework(extra.Select(Function(found) New Reshaped(found)))
            ReportChanged(extra.Count)
        End If
        If awkward.Count > 0 Then
            Yield New CadStep With {.Prompt = "Esile tõstetud jooned kattuvad osaliselt või hoiavad kontuuri kinni: neid programm ei kustuta, paranda käsitsi. Enter või Esc lõpetab.", .WantsBlank = True, .Holds = True,
                .Chosen = awkward}
        End If
    End Function

    Private Sub StretchByFence(fence As IList(Of DPoint))
        Dim changes = StretchedByFence(fence).Select(Function(one) New Reshaped(one.Source, one.Longer)).ToList()
        If changes.Count = 0 Then
            Say("Selles suunas ei ole joont, milleni pikendada.")
        Else
            Rework(changes)
            ReportChanged(changes.Count)
        End If
    End Sub

    ' ---------- mõõt valmis kujul ----------

    ''' <summary>Pikkusmõõt punktist a punkti b; u on mõõtjoone siht, place koht, mida mõõtjoon läbib.</summary>
    Private Function LinearDimension(a As DPoint, b As DPoint, u As DPoint, place As DPoint) As Dimension
        If Math.Abs((b - a).Dot(u)) < 0.0000001 Then Return Nothing
        Dim item = NewDimension(Dimension.EDimType.DimPoints)
        item.DimLineDirection = New GeoVector(u.X, u.Y, 0)
        item.DimLineRef = Gp(place)
        item.AddPoint(Gp(a))
        item.AddPoint(Gp(b))
        Return item
    End Function

    Private Function RoundDimension(round As DraftCurve, place As DPoint, diameter As Boolean) As Dimension
        If place.DistanceTo(round.Center) < 0.0000001 Then Return Nothing
        Dim item = NewDimension(If(diameter, Dimension.EDimType.DimDiameter, Dimension.EDimType.DimRadius))
        item.AddPoint(Gp(round.Center))
        item.Radius = round.Radius
        item.DimLineRef = Gp(place)
        item.SetPrefix(0, If(diameter, "Ø", "R"))
        Return item
    End Function

    Private Function AngleDimension(v As DPoint, one As DPoint, two As DPoint, place As DPoint) As Dimension
        If one.Cross(two) < 0 Then
            Dim keep = one
            one = two
            two = keep
        End If
        If v.DistanceTo(place) < 0.0000001 OrElse Math.Abs(one.Cross(two)) < 0.0000001 Then Return Nothing
        Dim item = NewDimension(Dimension.EDimType.DimAngle)
        Dim far = Math.Max(1, v.DistanceTo(place))
        item.AddPoint(Gp(v))
        item.AddPoint(Gp(v + far * one))
        item.AddPoint(Gp(v + far * two))
        item.DimLineRef = Gp(place)
        Return item
    End Function

    Private Shared Function AxisHeading(axis As String, a As DPoint, b As DPoint) As DPoint
        Return If(axis = "X", New DPoint(1, 0), If(axis = "Y", New DPoint(0, 1), (b - a).Unit()))
    End Function

    ''' <summary>Koht mõõtjoonele enne, kui see on klõpsatud: joonisest väljapoole, kolme teksti kõrguse kaugusele.</summary>
    Private Function OutsideOf(a As DPoint, b As DPoint, u As DPoint) As DPoint
        Dim middle = 0.5 * (a + b), n = u.Left()
        Dim drawn = DrawnBounds()
        Dim outward = If(drawn.IsEmpty(), 1.0, (middle - New DPoint((drawn.Left + drawn.Right) / 2, (drawn.Bottom + drawn.Top) / 2)).Dot(n))
        Return middle + If(outward < 0, -3.0, 3.0) * DimensionHeight() * n
    End Function

    ' Joonise ulatus (ilma abijoonteta) ja mõõdu teksti kõrgus selle järgi; arvutatakse uuesti ainult siis, kui joonis muutub.
    Private drawnFor As List(Of Piece)
    Private drawnRect As BoundingRect

    Private Function DrawnBounds() As BoundingRect
        Dim known = AllPieces()
        If drawnFor Is known Then Return drawnRect
        Dim rect = BoundingRect.EmptyBoundingRect
        For Each found In known
            If found.Guide OrElse found.Curve Is Nothing Then Continue For
            For Each spot In found.Curve.Outline(Math.PI / 4)
                rect.MinMax(New GeoPoint2D(spot.X, spot.Y))
            Next
        Next
        drawnFor = known
        drawnRect = rect
        Return rect
    End Function

    Private Function DimensionHeight() As Double
        Dim rect = DrawnBounds()
        If rect.IsEmpty() Then Return 2.5
        Dim side = Math.Max(rect.Width, rect.Height)
        For Each candidate In {2.5, 3.5, 5.0, 7.0, 10.0, 15.0, 20.0, 30.0, 50.0}
            If candidate >= side / 36 Then Return candidate
        Next
        Return 100.0
    End Function

    Private Sub PaintShape(paint As IPaintTo3D, item As IGeoObject)
        If item Is Nothing Then Return
        item.PrePaintTo3D(paint)
        item.PaintTo3D(paint)
        paint.SetLineWidth(Nothing)
        paint.SetLinePattern(Nothing)
    End Sub
End Class
