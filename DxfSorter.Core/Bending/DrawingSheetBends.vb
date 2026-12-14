Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities

Namespace Bending

    ''' <summary>Pinnalaotus otse DWG/DXF joonislehelt (ilma PDF-ita ja ilma eraldi laotuse DXF-ita): lahtilaotuse vaate kontuur,
    ''' avad, katkendjoonega paindejooned ja nende kõrval olevad märked "DOWN 89° R 12". Joonise mõõtkava (1:3) järgi
    ''' teisendatakse kõik millimeetriteks. Joonis loetakse sama DWG lugejaga mis mujal, ainult tekstid jäetakse alles.</summary>
    Public NotInheritable Class DrawingSheetBends

        Private Shared ReadOnly NotePattern As New Regex("(?<dir>DOWN|UP)\s*(?<a>\d+(?:[.,]\d+)?)\s*[°º˚]\s*R\s?(?<r>\d+(?:[.,]\d+)?)",
                                                         RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

        ''' <summary>Fail, millest loeti.</summary>
        Public Property SourceFile As String
        ''' <summary>Lahtilaotus mm-des (lahtilaotuse vaate kontuur × mõõtkava); Nothing, kui vaadet ei leitud.</summary>
        Public Property Blank As FlatBlank
        ''' <summary>Märkega paindejooned mm-des, samas koordinaadistikus mis <see cref="Blank"/>.</summary>
        Public ReadOnly Property Marks As New List(Of DrawingBendMark)
        ''' <summary>Joonise tekstidest loetud andmed (paksus, materjal, mõõtkava, laotuse mõõt).</summary>
        Public Property Facts As DrawingFacts
        ''' <summary>Joonise mm ühe joonise ühiku kohta (1:3 → 3).</summary>
        Public Property Scale As Double = 1
        ''' <summary>Mida leiti ja mida mitte (logi ja kasutaja jaoks).</summary>
        Public ReadOnly Property Notes As New List(Of String)
        ''' <summary>True: joonisel lahtilaotust ei olnud, laotus tuletati vaadetest (ViewsDrawing, K-teguriga). Painutus annab
        ''' siis töökoja laotuse STEP-i teed; joonise laotust lõike-DXF-iks otse ei pakuta.</summary>
        Public Property Derived As Boolean

        Private Sub New()
        End Sub

        Private Class Piece
            Public Segment As DrawSegment
            Public Dashed As Boolean
        End Class

        Private Class Note
            Public Text As String
            Public X As Double
            Public Y As Double
            Public Rotation As Double
            Public Height As Double
            Public Angle As Double
            Public Up As Boolean
            Public Radius As Double
            Public Used As Boolean
        End Class

        Private Class Circle2
            Public X As Double
            Public Y As Double
            Public R As Double
        End Class

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        Private Shared Function Num(text As String) As Double
            Return Double.Parse(text.Replace(","c, "."c), CultureInfo.InvariantCulture)
        End Function

        ''' <summary>Joonis koos tekstidega: DWG sama lugejaga mis puhastajal (tekstid alles, mõõdud välja), DXF netDxf-iga.</summary>
        Public Shared Function LoadWithTexts(fileName As String) As DxfDocument
            If String.Equals(Path.GetExtension(fileName), ".dwg", StringComparison.OrdinalIgnoreCase) Then
                Dim cleaned = DwgCleaningInput.Read(Drawing.ReadInputBytes(fileName), New CleaningOptions With {.RemoveText = False, .RemoveDimensions = True})
                Return DxfStructureCheck.Load(cleaned.Data)
            End If
            Try
                Return DxfStructureCheck.Load(fileName)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is IOException
                ' Vanad R10-R14 DXF-id: tekstideta lugeja (märkmeid siis ei leita).
                Return BendDxf.Load(fileName, strict:=False)
            End Try
        End Function

        ''' <summary>Loeb joonislehelt lahtilaotuse ja paindemärked. Ei viska vigu: kui midagi ei leita, on Marks tühi ja põhjus Notes-is.
        ''' extraText = kõrvaloleva PDF-i tekst (paksus, materjal, mõõtkava), kui see on olemas.</summary>
        Public Shared Function Read(fileName As String, Optional extraText As String = "") As DrawingSheetBends
            Dim result As New DrawingSheetBends With {.SourceFile = fileName}
            Dim document As DxfDocument
            Try
                document = LoadWithTexts(fileName)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
                result.Notes.Add("Joonist ei saanud tekstidega lugeda: " & ex.Message)
                Return If(FromMeasuredView(fileName, Nothing, result), result)
            End Try
            If document Is Nothing Then
                result.Notes.Add("Joonis on tühi.")
                Return result
            End If
            result.Facts = DrawingFacts.FromText(If(extraText, "") & Environment.NewLine & DrawingFacts.TextFromDocument(document))

            Dim pieces As New List(Of Piece)
            Dim circles As New List(Of Circle2)
            Dim notes As New List(Of Note)
            Dim texts = 0
            Collect(document, pieces, circles, notes, texts)
            result.Notes.Add("Joonisel: " & pieces.Count.ToString(CultureInfo.InvariantCulture) & " joont/kaart (" &
                             pieces.Where(Function(p) p.Dashed).Count().ToString(CultureInfo.InvariantCulture) & " katkendjoonega), " &
                             circles.Count.ToString(CultureInfo.InvariantCulture) & " ringi, " & texts.ToString(CultureInfo.InvariantCulture) & " teksti, " &
                             notes.Count.ToString(CultureInfo.InvariantCulture) & " paindemärget (" & String.Join("; ", notes.Select(Function(n) n.Text)) & ").")
            If notes.Count = 0 Then
                result.Notes.Add("Joonise tekstides ei ole märkeid kujul DOWN/UP 89° R 12.")
                Return If(FromMeasuredView(fileName, document, result), If(FromViews(fileName, document, result), result))
            End If

            ' Paindejooned: katkendjoonega sirged (CAD võib need anda kriipsudena, need liidetakse) või pidevjoonega sirged
            ' (liidetakse ainult kokkupuutuvad tükid: sälkudega tükeldatud paindejoone igal tükil on oma märge).
            Dim dashedLines = MergeCollinear(pieces.Where(Function(p) p.Dashed AndAlso Not p.Segment.IsArc).Select(Function(p) p.Segment).ToList())
            Dim solidLines = MergeCollinear(pieces.Where(Function(p) Not p.Dashed AndAlso Not p.Segment.IsArc).Select(Function(p) p.Segment).ToList(), 0.05)

            ' 1. ring: esialgne paaridus ainult lahtilaotuse vaate leidmiseks.
            Dim chosen = MatchNotes(dashedLines, notes)
            If chosen.Count < notes.Count Then
                Dim solidPieces = pieces.Where(Function(p) Not p.Dashed).Select(Function(p) p.Segment).ToList()
                Dim open = FlatBlank.ChainsOf(solidPieces).Where(Function(c) Not FlatBlank.ChainIsClosed(c)).SelectMany(Function(c) c).Where(Function(segment) Not segment.IsArc).ToList()
                chosen.AddRange(MatchNotes(MergeCollinear(open, 0.05), notes.Where(Function(n) Not n.Used).ToList()))
            End If
            Dim view = FindView(pieces, chosen.Select(Function(c) c.Line).ToList(), chosen.Select(Function(c) Middle(c.Line)).ToList())
            If view Is Nothing Then view = FindView(pieces, New List(Of DrawSegment), notes.Select(Function(n) New Vector2(n.X, n.Y)).ToList())
            If view Is Nothing Then
                result.Notes.Add("Paindemärkmeid ümbritsevat suletud kontuuri (lahtilaotuse vaadet) ei leitud.")
                Return If(FromMeasuredView(fileName, document, result), result)
            End If

            ' 2. ring: paindejoon on vaate sees, ei ole vaate serv ja katab suurema osa vaatest (ava keskmärgi rist ei kata).
            For Each note In notes
                note.Used = False
            Next
            Dim spanning = Function(lines As List(Of DrawSegment)) lines.Where(Function(line) SpansView(line, view)).ToList()
            chosen = MatchNotes(spanning(dashedLines), notes)
            If chosen.Count < notes.Count Then
                Dim extra = MatchNotes(spanning(solidLines), notes.Where(Function(n) Not n.Used).ToList())
                If extra.Count > 0 Then result.Notes.Add("Pidevjoonega paindejooni: " & extra.Count.ToString(CultureInfo.InvariantCulture) & ".")
                chosen.AddRange(extra)
            End If
            If chosen.Count = 0 Then
                result.Notes.Add("Märkmete kõrval ei leitud paindejooni (joont märkega paralleelselt üle lahtilaotuse).")
                Return If(FromMeasuredView(fileName, document, result), result)
            End If
            If chosen.Count < notes.Count Then result.Notes.Add("Paindemärkeid " & notes.Count.ToString(CultureInfo.InvariantCulture) & ", paindejooni leiti " & chosen.Count.ToString(CultureInfo.InvariantCulture) & ".")

            ' Vaade uuesti ilma paindejoonteta: sälgud ja paindejooned võivad koos moodustada suletud ahelaid.
            Dim final = FindView(pieces, chosen.Select(Function(c) c.Line).ToList(), chosen.Select(Function(c) Middle(c.Line)).ToList())
            If final IsNot Nothing Then view = final
            Dim outer = view.Chain
            Dim outerPolygon = view.Polygon
            Dim loops = view.Loops

            ' Mõõtkava: joonise laotusmõõt (tükiloend) kontrollib; muidu joonise mõõtkava; muidu 1:1.
            Dim length As Double, width As Double, angle As Double
            FlatBlank.MinimalRectangle(outerPolygon, length, width, angle)
            Dim scaleChecked As Boolean
            result.Scale = ChooseScale(result.Facts, length, result.Notes, scaleChecked)
            ' Mõõtkava ainult eeldatud (lehe silt või 1:1): joonise mõõdud otsustavad, kui need näitavad teist mõõtkava.
            If Not scaleChecked Then
                Dim measured = FromMeasuredView(fileName, document, result)
                If measured IsNot Nothing AndAlso Math.Abs(measured.Scale - result.Scale) > 0.000001 Then Return measured
            End If

            Dim s = result.Scale
            Dim holes As New List(Of FlatBlank.Hole)
            For Each circle In circles
                If circle.R <= 0 OrElse Not Inside(outerPolygon, circle.X, circle.Y) Then Continue For
                holes.Add(New FlatBlank.Hole With {.X = circle.X * s, .Y = circle.Y * s, .Diameter = 2 * circle.R * s})
            Next
            Dim innerLoops = loops.Where(Function(c) c IsNot outer AndAlso FlatBlank.Outline(c).All(Function(p) Inside(outerPolygon, p.X, p.Y))).Count()
            Dim cutouts = FlatBlank.InnerCutouts(outer, loops).Select(Function(c) Simplify(c.Select(Function(segment) ScaleSegment(segment, s)).ToList())).ToList()
            result.Blank = FlatBlank.FromChain(Simplify(outer.Select(Function(segment) ScaleSegment(segment, s)).ToList()), holes, innerLoops, document, cutouts)
            For Each item In chosen.OrderBy(Function(c) Math.Min(c.Line.X1, c.Line.X2)).ThenBy(Function(c) Math.Min(c.Line.Y1, c.Line.Y2))
                Dim line = item.Line
                Dim mark As New DrawingBendMark With {.X1 = line.X1 * s, .Y1 = line.Y1 * s, .X2 = line.X2 * s, .Y2 = line.Y2 * s,
                                                      .Angle = item.Note.Angle, .Up = item.Note.Up, .Radius = item.Note.Radius,
                                                      .Length = Math.Sqrt((line.X2 - line.X1) ^ 2 + (line.Y2 - line.Y1) ^ 2) * s}
                DrawingBendCheck.ClipToContour(mark, result.Blank.Contour, ownStretch:=True)
                If result.Marks.Any(Function(m) SameLine(m, mark)) Then
                    result.Notes.Add("Sama paindejoon kaks korda (" & item.Note.Text & "): teine jäeti välja.")
                    Continue For
                End If
                result.Marks.Add(mark)
            Next
            result.Notes.Add("Lahtilaotuse vaade joonisel " & Fmt(length) & " × " & Fmt(width) & " → mõõtkavaga 1:" & Fmt(s) & " " & result.Blank.Describe())
            Return result
        End Function

        ''' <summary>Lahtilaotus samamoodi nagu „Laserile“ (Laser.LaserPrep): vaade, mille juures on paindemärked, mõõtkava joonise mõõtudest
        ''' (DIMENSION või mõõdujoon + arv), paindejooned märgete kõrvalt, paksus ja materjal tükitabelist. Nothing, kui ei leitud
        ''' või mõõtkava ei ole mõõtudega kinnitatud. Teated lisatakse previous.Notes-i.</summary>
        Private Shared Function FromMeasuredView(fileName As String, document As DxfDocument, previous As DrawingSheetBends) As DrawingSheetBends
            Dim part As Laser.LaserPart
            Try
                part = Laser.LaserPrep.FlatPatternOf(fileName)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
                previous.Notes.Add("Mõõtude järgi lahtilaotust ei leitud: " & ex.Message)
                Return Nothing
            End Try
            If part Is Nothing Then
                previous.Notes.Add("Mõõtude järgi: lahtilaotuse vaadet (paindemärked + paindejooned) ei leitud.")
                Return Nothing
            End If
            If part.AgreeingDimensions = 0 Then
                previous.Notes.Add("Mõõtude järgi leitud lahtilaotuse mõõtkava ei ole joonise mõõtudega kinnitatud: ei kasuta.")
                Return Nothing
            End If
            Dim s = part.Factor
            Dim result As New DrawingSheetBends With {.SourceFile = fileName, .Scale = s, .Facts = If(previous.Facts, DrawingFacts.FromText(""))}
            result.Notes.AddRange(previous.Notes)
            If Double.IsNaN(result.Facts.Thickness) AndAlso part.Thickness.HasValue Then result.Facts.Thickness = part.Thickness.Value
            If String.IsNullOrEmpty(result.Facts.MaterialToken) AndAlso part.Material <> "" Then result.Facts.MaterialToken = part.Material
            Dim outer = Simplify(part.OutlineCurves.Select(Function(c) ToSegment(c, s)).ToList())
            Dim holes As New List(Of FlatBlank.Hole)
            Dim cutouts As New List(Of List(Of DrawSegment))
            For Each hole In part.HoleCurves
                If hole.Count = 1 AndAlso hole(0).Kind = Laser.LaserCurveKind.Circle Then
                    holes.Add(New FlatBlank.Hole With {.X = hole(0).CX * s, .Y = hole(0).CY * s, .Diameter = 2 * hole(0).Radius * s})
                Else
                    cutouts.Add(Simplify(hole.Select(Function(c) ToSegment(c, s)).ToList()))
                End If
            Next
            result.Blank = FlatBlank.FromChain(outer, holes, cutouts.Count, document, cutouts)
            For Each bend In part.SourceBends
                Dim mark As New DrawingBendMark With {.X1 = bend.X1 * s, .Y1 = bend.Y1 * s, .X2 = bend.X2 * s, .Y2 = bend.Y2 * s,
                                                      .Angle = bend.Angle, .Up = bend.Up, .Radius = bend.Radius,
                                                      .Length = Math.Sqrt((bend.X2 - bend.X1) ^ 2 + (bend.Y2 - bend.Y1) ^ 2) * s}
                DrawingBendCheck.ClipToContour(mark, result.Blank.Contour, ownStretch:=True)
                result.Marks.Add(mark)
            Next
            result.Notes.Add("Lahtilaotus joonise mõõtude järgi (nagu Laserile): mõõtkava " & part.ScaleText & " (" & part.ScaleSource & "), " &
                             result.Marks.Count.ToString(CultureInfo.InvariantCulture) & " painet, " & result.Blank.Describe() &
                             If(part.Thickness.HasValue, ", paksus " & Fmt(part.Thickness.Value) & " mm (" & part.ThicknessSource & ")", "") & ".")
            Return result
        End Function

        ''' <summary>Joonisel lahtilaotust ega paindemärkeid ei ole, aga on painutatud detaili vaated (eestvaade = profiil, pealt- ja
        ''' külgvaade): lahtilaotus tuletatakse vaadetest (ViewsDrawing). Nothing, kui selliseid vaateid ei leitud.</summary>
        Private Shared Function FromViews(fileName As String, document As DxfDocument, previous As DrawingSheetBends) As DrawingSheetBends
            If document Is Nothing Then Return Nothing
            Dim facts = If(previous.Facts, DrawingFacts.FromText(""))
            ' Joonisel on lahtilaotuse vaade (märgeteta, nt LEVITYSKUVA / TAITE): vaadetest ei tuletata, see oleks teine laotus.
            Dim flatWords As New Regex("(?i)(lahtilaotus|pinnalaotus|flat\s*pattern|levityskuva|avattu|abwicklung|utbredning|developed|\btaite\b)", RegexOptions.CultureInvariant)
            If flatWords.IsMatch(DrawingFacts.TextFromDocument(document)) Then
                previous.Notes.Add("Joonisel on lahtilaotuse vaade (tekst), aga paindemärkeid ei leitud: vaadetest ei tuletata.")
                Return Nothing
            End If
            Dim built As ProfileDrawingResult
            Try
                built = ViewsDrawing.Read(document, facts, MentionsThroughAll(fileName, document))
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
                previous.Notes.Add("Vaadetest lahtilaotust ei saanud teha: " & ex.Message)
                Return Nothing
            End Try
            If built Is Nothing OrElse built.Blank Is Nothing OrElse built.Marks.Count = 0 Then
                previous.Notes.Add("Vaadetest: painutatud profiili koos pealt- või külgvaatega ei leitud.")
                Return Nothing
            End If
            Dim result As New DrawingSheetBends With {.SourceFile = fileName, .Scale = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0),
                .Facts = facts, .Blank = built.Blank, .Derived = True}
            result.Notes.AddRange(previous.Notes)
            If Not (Double.IsFinite(result.Facts.Thickness) AndAlso result.Facts.Thickness > 0) Then result.Facts.Thickness = built.Thickness
            result.Marks.AddRange(built.Marks)
            result.Notes.AddRange(built.Notes)
            Return result
        End Function

        ''' <summary>Ava märge „THRU ALL“ (läbi kõigi) joonise tekstis või mõõtudes: külgvaate ava läbib mõlemat äärikut.</summary>
        Private Shared Function MentionsThroughAll(fileName As String, document As DxfDocument) As Boolean
            Dim pattern As New Regex("(?i)\b(THRU|THROUGH)\s*ALL\b|\bl[äa]bi\s+k[õo]igi", RegexOptions.CultureInvariant)
            If pattern.IsMatch(DrawingFacts.TextFromDocument(document)) Then Return True
            If document.Entities.Dimensions.Any(Function(d) pattern.IsMatch(If(d.UserText, ""))) Then Return True
            ' Mõõdu tekst võib olla ainult mõõdu plokis: DXF-i tekstist otse.
            Try
                If fileName IsNot Nothing AndAlso fileName.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) AndAlso New FileInfo(fileName).Length < 50000000 Then
                    Return pattern.IsMatch(File.ReadAllText(fileName, System.Text.Encoding.Latin1))
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
            Return False
        End Function

        ''' <summary>Laseri kõver joonise koordinaatides → DrawSegment millimeetrites (kaar alati vastupäeva A0 → A1; päripäeva kaarel otspunktid vahetuses = Flipped).</summary>
        Private Shared Function ToSegment(curve As Laser.LaserCurve, s As Double) As DrawSegment
            Select Case curve.Kind
                Case Laser.LaserCurveKind.Line
                    Return DrawSegment.Line(curve.X1 * s, curve.Y1 * s, curve.X2 * s, curve.Y2 * s)
                Case Laser.LaserCurveKind.Circle
                    Return DrawSegment.Arc(curve.CX * s, curve.CY * s, curve.Radius * s, 0, 2 * Math.PI)
                Case Else
                    Dim a0 = Math.Atan2(curve.Y1 - curve.CY, curve.X1 - curve.CX), a1 = Math.Atan2(curve.Y2 - curve.CY, curve.X2 - curve.CX)
                    If curve.Ccw Then Return DrawSegment.Arc(curve.CX * s, curve.CY * s, curve.Radius * s, a0, a1)
                    Return New DrawSegment With {.IsArc = True, .CX = curve.CX * s, .CY = curve.CY * s, .R = curve.Radius * s, .A0 = a1, .A1 = a0,
                        .X1 = curve.X1 * s, .Y1 = curve.Y1 * s, .X2 = curve.X2 * s, .Y2 = curve.Y2 * s}
            End Select
        End Function

        Private Class View
            Public Chain As List(Of DrawSegment)
            Public Polygon As List(Of Vector2)
            Public Loops As List(Of List(Of DrawSegment))
        End Class

        Private Shared Function Middle(line As DrawSegment) As Vector2
            Return New Vector2((line.X1 + line.X2) / 2, (line.Y1 + line.Y2) / 2)
        End Function

        ''' <summary>Lahtilaotuse vaade: väikseim suletud pidevkontuur, mille sees on kõik antud punktid. Paindejoontel olevad tükid jäetakse välja.</summary>
        Private Shared Function FindView(pieces As List(Of Piece), bendLines As List(Of DrawSegment), points As List(Of Vector2)) As View
            If points.Count = 0 Then Return Nothing
            Dim solid = pieces.Where(Function(p) Not p.Dashed AndAlso Not bendLines.Any(Function(line) OnLine(p.Segment, line))).Select(Function(p) p.Segment).ToList()
            Dim loops = FlatBlank.ChainsOf(solid).Where(Function(c) FlatBlank.ChainIsClosed(c)).ToList()
            Dim best As View = Nothing
            Dim bestArea = Double.MaxValue
            For Each chain In loops
                Dim polygon = FlatBlank.Outline(chain)
                If Not points.All(Function(m) Inside(polygon, m.X, m.Y)) Then Continue For
                Dim area = PolygonArea(polygon)
                If area < bestArea Then
                    best = New View With {.Chain = chain, .Polygon = polygon, .Loops = loops}
                    bestArea = area
                End If
            Next
            Return best
        End Function

        ''' <summary>Sirge tükk on paindejoonel (samal sirgel ja selle ulatuses).</summary>
        Private Shared Function OnLine(segment As DrawSegment, line As DrawSegment) As Boolean
            If segment.IsArc OrElse line.IsArc Then Return False
            Dim len = Math.Sqrt((line.X2 - line.X1) ^ 2 + (line.Y2 - line.Y1) ^ 2)
            If len < 0.000001 Then Return False
            Dim ux = (line.X2 - line.X1) / len, uy = (line.Y2 - line.Y1) / len
            Dim a = Project(line, ux, uy, segment.X1, segment.Y1), b = Project(line, ux, uy, segment.X2, segment.Y2)
            Return Math.Abs(a.Across) < 0.05 AndAlso Math.Abs(b.Across) < 0.05 AndAlso
                   Math.Min(a.Along, b.Along) > -0.05 AndAlso Math.Max(a.Along, b.Along) < len + 0.05
        End Function

        ''' <summary>Paindejoone kandidaat: keskpunkt vaate sees, ei ole vaate serv ja katab vähemalt poole oma lõigust kontuurist kontuurini.</summary>
        Private Shared Function SpansView(line As DrawSegment, view As View) As Boolean
            Dim len = Math.Sqrt((line.X2 - line.X1) ^ 2 + (line.Y2 - line.Y1) ^ 2)
            If len < 1 Then Return False
            Dim m = Middle(line)
            If Not Inside(view.Polygon, m.X, m.Y) Then Return False
            If view.Chain.Any(Function(segment) OnLine(line, segment)) Then Return False
            Dim probe As New DrawingBendMark With {.X1 = line.X1, .Y1 = line.Y1, .X2 = line.X2, .Y2 = line.Y2}
            If Not DrawingBendCheck.ClipToContour(probe, view.Chain, ownStretch:=True) Then Return False
            Dim clipped = Math.Sqrt((probe.X2 - probe.X1) ^ 2 + (probe.Y2 - probe.Y1) ^ 2)
            Return clipped > 0 AndAlso len >= 0.5 * clipped
        End Function

        Private Shared Function SameLine(a As DrawingBendMark, b As DrawingBendMark) As Boolean
            Dim near = Function(x1 As Double, y1 As Double, x2 As Double, y2 As Double) Math.Abs(x1 - x2) < 0.5 AndAlso Math.Abs(y1 - y2) < 0.5
            Return (near(a.X1, a.Y1, b.X1, b.Y1) AndAlso near(a.X2, a.Y2, b.X2, b.Y2)) OrElse (near(a.X1, a.Y1, b.X2, b.Y2) AndAlso near(a.X2, a.Y2, b.X1, b.Y1))
        End Function

        Private Shared Function ChooseScale(facts As DrawingFacts, sheetLength As Double, notes As List(Of String), ByRef checked As Boolean) As Double
            checked = False
            Dim drawingScale = If(facts IsNot Nothing AndAlso Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, Double.NaN)
            Dim flatLength = If(facts IsNot Nothing AndAlso Double.IsFinite(facts.FlatLength) AndAlso facts.FlatLength > 0, facts.FlatLength, Double.NaN)
            If sheetLength > 0 AndAlso Not Double.IsNaN(flatLength) Then
                Dim candidates As New List(Of Double)
                If Not Double.IsNaN(drawingScale) Then candidates.Add(drawingScale)
                candidates.AddRange({1.0, 2.0, 3.0, 4.0, 5.0, 10.0, 1.5, 2.5, 20.0, 0.5})
                For Each candidate In candidates
                    If Math.Abs(sheetLength * candidate - flatLength) / flatLength < 0.01 Then
                        If Not Double.IsNaN(drawingScale) AndAlso Math.Abs(candidate - drawingScale) > 0.0001 Then
                            notes.Add("Laotuse vaate mõõtkava 1:" & Fmt(candidate) & " (lehe mõõtkava 1:" & Fmt(drawingScale) & "), kontrollitud laotusmõõduga " & Fmt(flatLength) & " mm.")
                        End If
                        checked = True
                        Return candidate
                    End If
                Next
                notes.Add("Laotuse mõõt " & Fmt(flatLength) & " mm ei klapi joonise vaatega (" & Fmt(sheetLength) & " joonise ühikut) ühegi tavalise mõõtkavaga.")
            End If
            If Not Double.IsNaN(drawingScale) Then Return drawingScale
            notes.Add("Joonisel ei ole mõõtkava ega laotuse mõõtu: kasutan 1:1.")
            Return 1
        End Function

        ''' <summary>Joonislehe kontuur puhtaks: CAD-i splaini jäägid (kümned mikroskoopilised sirged) ja sama sirge tükid üheks sirgeks,
        ''' vahed kinni. Lõike-DXF ja 3D mudel saavad siis sama kontuuri mis laotuse DXF-ist.</summary>
        Private Shared Function Simplify(chain As List(Of DrawSegment)) As List(Of DrawSegment)
            Dim items = chain.Where(Function(segment) segment.IsArc OrElse Math.Sqrt((segment.X2 - segment.X1) ^ 2 + (segment.Y2 - segment.Y1) ^ 2) > 0.000001).ToList()
            Dim changed = True
            Do While changed AndAlso items.Count > 3
                changed = False
                For i = 0 To items.Count - 1
                    Dim p = items(i), q = items((i + 1) Mod items.Count)
                    If p.IsArc OrElse q.IsArc Then Continue For
                    Dim length = Math.Sqrt((q.X2 - p.X1) ^ 2 + (q.Y2 - p.Y1) ^ 2)
                    If length < 0.000001 Then Continue For
                    Dim offA = Math.Abs((q.X2 - p.X1) * (p.Y2 - p.Y1) - (q.Y2 - p.Y1) * (p.X2 - p.X1)) / length
                    Dim offB = Math.Abs((q.X2 - p.X1) * (q.Y1 - p.Y1) - (q.Y2 - p.Y1) * (q.X1 - p.X1)) / length
                    If offA > 0.005 OrElse offB > 0.005 Then Continue For
                    If (p.X2 - p.X1) * (q.X2 - p.X1) + (p.Y2 - p.Y1) * (q.Y2 - p.Y1) < 0 Then Continue For
                    If Math.Sqrt((q.X1 - p.X2) ^ 2 + (q.Y1 - p.Y2) ^ 2) > 0.5 Then Continue For
                    items(i) = DrawSegment.Line(p.X1, p.Y1, q.X2, q.Y2)
                    items.RemoveAt((i + 1) Mod items.Count)
                    changed = True
                    Exit For
                Next
            Loop
            ' Vahed kinni: sirge ots naabri otspunkti (kaart ei muudeta).
            For i = 0 To items.Count - 1
                Dim p = items(i), q = items((i + 1) Mod items.Count)
                If Math.Abs(p.X2 - q.X1) < 0.000000001 AndAlso Math.Abs(p.Y2 - q.Y1) < 0.000000001 Then Continue For
                If Not q.IsArc Then
                    items((i + 1) Mod items.Count) = DrawSegment.Line(p.X2, p.Y2, q.X2, q.Y2)
                ElseIf Not p.IsArc Then
                    items(i) = DrawSegment.Line(p.X1, p.Y1, q.X1, q.Y1)
                End If
            Next
            Return items
        End Function

        Private Shared Function ScaleSegment(segment As DrawSegment, s As Double) As DrawSegment
            Return New DrawSegment With {.IsArc = segment.IsArc, .X1 = segment.X1 * s, .Y1 = segment.Y1 * s, .X2 = segment.X2 * s, .Y2 = segment.Y2 * s,
                                         .CX = segment.CX * s, .CY = segment.CY * s, .R = segment.R * s, .A0 = segment.A0, .A1 = segment.A1}
        End Function

        ' ---- Objektide kogumine (plokid lahti, joonetüüp kihist) ----

        Private Shared Sub Collect(document As DxfDocument, pieces As List(Of Piece), circles As List(Of Circle2), notes As List(Of Note), ByRef texts As Integer)
            Dim all As New List(Of EntityObject)
            all.AddRange(document.Entities.Lines)
            all.AddRange(document.Entities.Arcs)
            all.AddRange(document.Entities.Circles)
            all.AddRange(document.Entities.Polylines2D)
            all.AddRange(document.Entities.Splines)
            all.AddRange(document.Entities.Ellipses)
            all.AddRange(document.Entities.Texts)
            all.AddRange(document.Entities.MTexts)
            all.AddRange(document.Entities.Inserts)
            Dim count = 0
            For Each entity In all
                AddEntity(entity, False, 0, pieces, circles, notes, count)
            Next
            texts = count
        End Sub

        Private Shared Sub AddEntity(entity As EntityObject, parentDashed As Boolean, depth As Integer, pieces As List(Of Piece), circles As List(Of Circle2), notes As List(Of Note), ByRef texts As Integer)
            If entity Is Nothing OrElse Not entity.IsVisible Then Return
            Dim dashed = IsDashed(entity, parentDashed)
            Select Case True
                Case TypeOf entity Is Line
                    Dim line = DirectCast(entity, Line)
                    If Math.Abs(line.EndPoint.X - line.StartPoint.X) < 0.000001 AndAlso Math.Abs(line.EndPoint.Y - line.StartPoint.Y) < 0.000001 Then Return
                    pieces.Add(New Piece With {.Segment = DrawSegment.Line(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y), .Dashed = dashed})
                Case TypeOf entity Is Arc
                    pieces.Add(New Piece With {.Segment = ArcSegment(DirectCast(entity, Arc)), .Dashed = dashed})
                Case TypeOf entity Is Circle
                    Dim circle = DirectCast(entity, Circle)
                    If Not dashed Then circles.Add(New Circle2 With {.X = circle.Center.X, .Y = circle.Center.Y, .R = circle.Radius})
                Case TypeOf entity Is Polyline2D
                    For Each part In DirectCast(entity, Polyline2D).Explode()
                        AddEntity(part, dashed, depth, pieces, circles, notes, texts)
                    Next
                Case TypeOf entity Is Spline
                    Dim points = FlatBlank.SamplePoints(DirectCast(entity, Spline))
                    If points.Count < 2 Then Return
                    Dim fitted = FlatBlank.TryFitArc(points)
                    If fitted IsNot Nothing Then
                        pieces.Add(New Piece With {.Segment = fitted, .Dashed = dashed})
                    Else
                        For i = 0 To points.Count - 2
                            pieces.Add(New Piece With {.Segment = DrawSegment.Line(points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y), .Dashed = dashed})
                        Next
                    End If
                Case TypeOf entity Is Ellipse
                    Dim points = DirectCast(entity, Ellipse).PolygonalVertexes(64)
                    For i = 0 To points.Count - 2
                        pieces.Add(New Piece With {.Segment = DrawSegment.Line(points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y), .Dashed = dashed})
                    Next
                Case TypeOf entity Is netDxf.Entities.Text
                    Dim text = DirectCast(entity, netDxf.Entities.Text)
                    texts += 1
                    AddNote(text.Value, text.Position.X, text.Position.Y, text.Rotation, text.Height, notes)
                Case TypeOf entity Is MText
                    Dim text = DirectCast(entity, MText)
                    texts += 1
                    AddNote(text.PlainText(), text.Position.X, text.Position.Y, text.Rotation, text.Height, notes)
                Case TypeOf entity Is Insert
                    If depth > 8 Then Return
                    ' Ava keskmärk (SolidWorks SW_CENTERMARKSYMBOL): telgjoonte rist, mitte paindejoon.
                    Dim block = DirectCast(entity, Insert).Block
                    If block IsNot Nothing AndAlso block.Name.IndexOf("CENTERMARK", StringComparison.OrdinalIgnoreCase) >= 0 Then Return
                    For Each part In DirectCast(entity, Insert).Explode()
                        AddEntity(part, dashed, depth + 1, pieces, circles, notes, texts)
                    Next
            End Select
        End Sub

        Private Shared Function ArcSegment(arc As Arc) As DrawSegment
            If arc.Normal.Z < 0 Then
                Return DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, (180 - arc.EndAngle) * Math.PI / 180, (180 - arc.StartAngle) * Math.PI / 180)
            End If
            Return DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartAngle * Math.PI / 180, arc.EndAngle * Math.PI / 180)
        End Function

        ''' <summary>Katkendjoon: joonetüüp (otse või kihist) ei ole pidev. ByBlock võtab ploki oma.</summary>
        Private Shared Function IsDashed(entity As EntityObject, parentDashed As Boolean) As Boolean
            Dim name = If(entity.Linetype?.Name, "")
            If name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) Then name = If(entity.Layer?.Linetype?.Name, "")
            If name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase) Then Return parentDashed
            If name = "" OrElse name.Equals("Continuous", StringComparison.OrdinalIgnoreCase) OrElse name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) Then Return False
            Return True
        End Function

        Private Shared Sub AddNote(raw As String, x As Double, y As Double, rotation As Double, height As Double, notes As List(Of Note))
            If String.IsNullOrWhiteSpace(raw) Then Return
            Dim text = raw.Replace("%%d", "°").Replace("%%D", "°").Replace("\U+00B0", "°").Replace("\u+00b0", "°")
            Dim compact = Regex.Replace(text, "\s+", "")
            Dim m = NotePattern.Match(compact)
            If Not m.Success Then Return
            notes.Add(New Note With {.Text = text.Trim(), .X = x, .Y = y, .Rotation = rotation, .Height = If(height > 0, height, 3.5),
                                     .Angle = Num(m.Groups("a").Value), .Up = m.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase),
                                     .Radius = Num(m.Groups("r").Value)})
        End Sub

        ' ---- Paindejoon ja märge ----

        ''' <summary>Kriipsudeks jagatud joon üheks: paralleelsed, samal sirgel (alla 0,05 ühiku), vahe kuni maxGap ühikut (kriipsud 15, pidevjoon 0,05).</summary>
        Private Shared Function MergeCollinear(lines As List(Of DrawSegment), Optional maxGap As Double = 15) As List(Of DrawSegment)
            Dim left = lines.Where(Function(l) Math.Sqrt((l.X2 - l.X1) ^ 2 + (l.Y2 - l.Y1) ^ 2) > 0.000001).ToList()
            Dim merged As New List(Of DrawSegment)
            While left.Count > 0
                Dim seed = left(0)
                left.RemoveAt(0)
                Dim len = Math.Sqrt((seed.X2 - seed.X1) ^ 2 + (seed.Y2 - seed.Y1) ^ 2)
                Dim ux = (seed.X2 - seed.X1) / len, uy = (seed.Y2 - seed.Y1) / len
                Dim t0 = 0.0, t1 = len
                Dim grew = True
                While grew
                    grew = False
                    For i = left.Count - 1 To 0 Step -1
                        Dim other = left(i)
                        Dim ol = Math.Sqrt((other.X2 - other.X1) ^ 2 + (other.Y2 - other.Y1) ^ 2)
                        Dim ox = (other.X2 - other.X1) / ol, oy = (other.Y2 - other.Y1) / ol
                        If Math.Abs(ux * oy - uy * ox) > 0.002 Then Continue For
                        Dim a = Project(seed, ux, uy, other.X1, other.Y1), b = Project(seed, ux, uy, other.X2, other.Y2)
                        If Math.Abs(a.Across) > 0.05 OrElse Math.Abs(b.Across) > 0.05 Then Continue For
                        Dim lo = Math.Min(a.Along, b.Along), hi = Math.Max(a.Along, b.Along)
                        If lo > t1 + maxGap OrElse hi < t0 - maxGap Then Continue For
                        t0 = Math.Min(t0, lo) : t1 = Math.Max(t1, hi)
                        left.RemoveAt(i)
                        grew = True
                    Next
                End While
                merged.Add(DrawSegment.Line(seed.X1 + ux * t0, seed.Y1 + uy * t0, seed.X1 + ux * t1, seed.Y1 + uy * t1))
            End While
            Return merged
        End Function

        Private Shared Function Project(origin As DrawSegment, ux As Double, uy As Double, x As Double, y As Double) As (Along As Double, Across As Double)
            Dim px = x - origin.X1, py = y - origin.Y1
            Return (px * ux + py * uy, -px * uy + py * ux)
        End Function

        ''' <summary>Iga märge lähima paralleelse joone juurde (märge on joone kõrval, joonega samas suunas). Üks joon = üks märge.</summary>
        Private Shared Function MatchNotes(lines As List(Of DrawSegment), notes As List(Of Note)) As List(Of (Line As DrawSegment, Note As Note))
            Dim candidates As New List(Of (Distance As Double, Line As DrawSegment, Note As Note))
            For Each note In notes
                If note.Used Then Continue For
                Dim rad = note.Rotation * Math.PI / 180
                Dim nx = Math.Cos(rad), ny = Math.Sin(rad)
                Dim reach = Math.Max(14, 5 * note.Height)
                Dim textLength = Math.Max(30, note.Text.Length * note.Height)
                For Each line In lines
                    Dim len = Math.Sqrt((line.X2 - line.X1) ^ 2 + (line.Y2 - line.Y1) ^ 2)
                    If len < 1 Then Continue For
                    Dim ux = (line.X2 - line.X1) / len, uy = (line.Y2 - line.Y1) / len
                    If Math.Abs(ux * ny - uy * nx) > 0.06 Then Continue For
                    Dim p = Project(line, ux, uy, note.X, note.Y)
                    If Math.Abs(p.Across) > reach OrElse p.Along < -textLength OrElse p.Along > len + textLength Then Continue For
                    candidates.Add((Math.Abs(p.Across), line, note))
                Next
            Next
            Dim result As New List(Of (Line As DrawSegment, Note As Note))
            Dim usedLines As New HashSet(Of DrawSegment)
            For Each candidate In candidates.OrderBy(Function(c) c.Distance)
                If candidate.Note.Used OrElse usedLines.Contains(candidate.Line) Then Continue For
                candidate.Note.Used = True
                usedLines.Add(candidate.Line)
                result.Add((candidate.Line, candidate.Note))
            Next
            Return result
        End Function

        Private Shared Function Inside(polygon As List(Of Vector2), x As Double, y As Double) As Boolean
            Dim result = False
            Dim j = polygon.Count - 1
            For i = 0 To polygon.Count - 1
                Dim a = polygon(i), b = polygon(j)
                If (a.Y > y) <> (b.Y > y) AndAlso x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X Then result = Not result
                j = i
            Next
            Return result
        End Function

        Private Shared Function PolygonArea(polygon As List(Of Vector2)) As Double
            Dim sum = 0.0
            For i = 0 To polygon.Count - 2
                sum += polygon(i).X * polygon(i + 1).Y - polygon(i + 1).X * polygon(i).Y
            Next
            Return Math.Abs(sum) / 2
        End Function
    End Class
End Namespace
