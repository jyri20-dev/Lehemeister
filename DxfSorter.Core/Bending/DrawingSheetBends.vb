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

            ' 1.20.0: laotuse eksport, kus paindejooned on omaette kihil, loetakse kihi järgi (märget DOWN/UP … R … ei ole vaja).
            Dim layered = FromBendLayers(fileName, document, result)
            If layered IsNot Nothing Then Return layered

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
                Return If(FromMeasuredView(fileName, document, result), If(FromViews(fileName, document, result),
                          If(FromPlainBendLines(fileName, document, result), result)))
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

        Private Shared ReadOnly LayerAnglePattern As New Regex("(?<a>\d+(?:[.,]\d+)?)\s*[°º˚]", RegexOptions.CultureInvariant)
        Private Shared ReadOnly NeutralPattern As New Regex("^\s*K\s*=\s*(?<k>0?[.,]\d+)\s*$", RegexOptions.CultureInvariant)
        Private Shared ReadOnly LayerRadiusPattern As New Regex("(?i)(?<![a-z])R\s?(?<r>\d+(?:[.,]\d+)?)", RegexOptions.CultureInvariant)

        ''' <summary>True: joonisel on sirgeid paindejoonte kihil (Bend Lines Up / Down, IV_BEND, BEND …): laotus loetakse kihi järgi.</summary>
        Public Shared Function HasBendLayers(document As DxfDocument) As Boolean
            Return FlatBlank.BendLayerLines(document).Count > 0
        End Function

        Private Class LayerText
            Public Text As String
            Public X As Double
            Public Y As Double
        End Class

        ''' <summary>Lahtilaotuse eksport, kus paindejooned on omaette kihil (SpaceClaim, TruTops Boost, Inventor, Lehemeistri enda
        ''' eksport): kontuur on ülejäänud kihtidel, painde suund tuleb kihi nimest (… Up / … Down), nurk joone kõrval olevast
        ''' tekstist (90°). Raadiust sellises failis tavaliselt ei ole (tuleb tööriistast). Nothing, kui paindekihti ei ole või
        ''' paindejooni ümbritsevat suletud kontuuri ei leitud (teated lisatakse previous.Notes-i).</summary>
        Private Shared Function FromBendLayers(fileName As String, document As DxfDocument, previous As DrawingSheetBends) As DrawingSheetBends
            Dim layerLines = FlatBlank.BendLayerLines(document)
            If layerLines.Count = 0 Then Return Nothing
            Dim layerNames = layerLines.Select(Function(l) l.Layer.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            Dim lead = "Paindejoonte kiht (" & String.Join(", ", layerNames) & "): "

            ' Kontuur: nähtav geomeetria, mis ei ole paindejoonte ega märkuste kihil (laotuse ekspordis plokke ei ole).
            Dim pieces As New List(Of Piece)
            Dim circles As New List(Of Circle2)
            Dim unusedNotes As New List(Of Note)
            Dim counted = 0
            Dim geometry As New List(Of EntityObject)
            geometry.AddRange(document.Entities.Lines)
            geometry.AddRange(document.Entities.Arcs)
            geometry.AddRange(document.Entities.Circles)
            geometry.AddRange(document.Entities.Polylines2D)
            geometry.AddRange(document.Entities.Splines)
            geometry.AddRange(document.Entities.Ellipses)
            For Each entity In geometry
                Dim layerName = If(entity.Layer?.Name, "")
                If FlatBlank.IsBendLineLayer(layerName) OrElse FlatBlank.IsAnnotationLayer(layerName) Then Continue For
                AddEntity(entity, False, 0, pieces, circles, unusedNotes, counted)
            Next

            ' Paindejooned kihi kaupa (suund kihi nimest); kokkupuutuvad tükid samal sirgel on üks joon.
            Dim bendLines As New List(Of DrawSegment)
            Dim bendUp As New List(Of Boolean)
            Dim unknownDirection = 0
            For Each group In layerLines.GroupBy(Function(l) l.Layer.Name, StringComparer.OrdinalIgnoreCase)
                Dim down = FlatBlank.IsDownBendLayer(group.Key)
                Dim known = down OrElse FlatBlank.IsUpBendLayer(group.Key)
                For Each merged In MergeCollinear(group.Select(Function(l) DrawSegment.Line(l.StartPoint.X, l.StartPoint.Y, l.EndPoint.X, l.EndPoint.Y)).ToList(), 0.05)
                    bendLines.Add(merged)
                    bendUp.Add(Not down)
                    If Not known Then unknownDirection += 1
                Next
            Next
            Dim view = FindView(pieces, New List(Of DrawSegment), bendLines.Select(Function(line) Middle(line)).ToList())
            If view Is Nothing Then
                previous.Notes.Add(lead & bendLines.Count.ToString(CultureInfo.InvariantCulture) & " joont, aga neid ümbritsevat suletud kontuuri ei leitud.")
                Return Nothing
            End If

            Dim facts = If(previous.Facts, DrawingFacts.FromText(""))
            Dim result As New DrawingSheetBends With {.SourceFile = fileName, .Facts = facts}
            result.Notes.AddRange(previous.Notes)
            Dim length As Double, width As Double, angle As Double
            FlatBlank.MinimalRectangle(view.Polygon, length, width, angle)
            Dim s = 1.0
            If (Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0) OrElse (Double.IsFinite(facts.FlatLength) AndAlso facts.FlatLength > 0) Then
                Dim scaleChecked As Boolean
                s = ChooseScale(facts, length, result.Notes, scaleChecked)
            End If
            If document.DrawingVariables.InsUnits = Units.DrawingUnits.Inches Then
                s *= 25.4
                result.Notes.Add("Joonise ühik on toll: mõõdud on teisendatud millimeetriteks (× 25,4).")
            End If
            result.Scale = s

            Dim outer = view.Chain
            Dim holes As New List(Of FlatBlank.Hole)
            For Each circle In circles
                If circle.R <= 0 OrElse Not Inside(view.Polygon, circle.X, circle.Y) Then Continue For
                holes.Add(New FlatBlank.Hole With {.X = circle.X * s, .Y = circle.Y * s, .Diameter = 2 * circle.R * s})
            Next
            Dim innerLoops = view.Loops.Where(Function(c) c IsNot outer AndAlso FlatBlank.Outline(c).All(Function(p) Inside(view.Polygon, p.X, p.Y))).Count()
            Dim cutouts = FlatBlank.InnerCutouts(outer, view.Loops).Select(Function(c) Simplify(c.Select(Function(segment) ScaleSegment(segment, s)).ToList())).ToList()
            result.Blank = FlatBlank.FromChain(Simplify(outer.Select(Function(segment) ScaleSegment(segment, s)).ToList()), holes, innerLoops, document, cutouts)

            ' Nurk: joone kõrval olev tekst (90°); kui kõrval ei ole, aga kõik joonise nurgatekstid on samad, siis see.
            Dim texts As New List(Of LayerText)
            For Each item In document.Entities.Texts
                If item.IsVisible AndAlso Not String.IsNullOrWhiteSpace(item.Value) Then texts.Add(New LayerText With {.Text = item.Value, .X = item.Position.X, .Y = item.Position.Y})
            Next
            For Each item In document.Entities.MTexts
                If item.IsVisible Then texts.Add(New LayerText With {.Text = item.PlainText(), .X = item.Position.X, .Y = item.Position.Y})
            Next
            For Each item In texts
                item.Text = If(item.Text, "").Replace("%%d", "°").Replace("%%D", "°").Replace("\U+00B0", "°").Replace("\u+00b0", "°")
            Next
            ' 1.40.0: Joonestuse kirjutatud K-tegur; ilma selleta kehtib vaikimisi tegur.
            Dim neutral = Double.NaN
            For Each item In texts
                Dim own = NeutralPattern.Match(item.Text)
                If own.Success Then neutral = Num(own.Groups("k").Value)
            Next
            If Not (neutral >= 0.1 AndAlso neutral <= 0.6) Then neutral = Double.NaN
            texts = texts.Where(Function(t) LayerAnglePattern.IsMatch(t.Text)).ToList()
            Dim common = texts.Select(Function(t) Num(LayerAnglePattern.Match(t.Text).Groups("a").Value)).Distinct().ToList()
            Dim assumedAngle = 0, outsideView = 0, up = 0, down2 = 0
            For i = 0 To bendLines.Count - 1
                Dim line = bendLines(i)
                If Not SpansView(line, view) Then
                    outsideView += 1
                    Continue For
                End If
                Dim lineLength = Math.Sqrt((line.X2 - line.X1) ^ 2 + (line.Y2 - line.Y1) ^ 2)
                Dim reach = Math.Max(10, 0.1 * lineLength)
                Dim nearest = texts.Select(Function(t) (Item:=t, Distance:=PointToSegment(t.X, t.Y, line))).
                    Where(Function(t) t.Distance <= reach).OrderBy(Function(t) t.Distance).Select(Function(t) t.Item).FirstOrDefault()
                Dim bendAngle = Double.NaN, bendRadius = Double.NaN
                If nearest IsNot Nothing Then
                    bendAngle = Num(LayerAnglePattern.Match(nearest.Text).Groups("a").Value)
                    Dim r = LayerRadiusPattern.Match(nearest.Text)
                    If r.Success Then bendRadius = Num(r.Groups("r").Value)
                ElseIf common.Count = 1 Then
                    bendAngle = common(0)
                End If
                ' 180° (kinnipressitud äär) ainult oma joonisel: võõral on 180° tavaliselt sirge või muu mõõt.
                If Double.IsNaN(bendAngle) OrElse bendAngle <= 0 OrElse bendAngle > 180 OrElse (bendAngle = 180 AndAlso Double.IsNaN(neutral)) Then
                    bendAngle = 90
                    assumedAngle += 1
                End If
                Dim mark As New DrawingBendMark With {.X1 = line.X1 * s, .Y1 = line.Y1 * s, .X2 = line.X2 * s, .Y2 = line.Y2 * s,
                                                      .Angle = bendAngle, .Up = bendUp(i), .Radius = bendRadius, .Length = lineLength * s, .KFactor = neutral}
                DrawingBendCheck.ClipToContour(mark, result.Blank.Contour, ownStretch:=True)
                If result.Marks.Any(Function(m) SameLine(m, mark)) Then Continue For
                result.Marks.Add(mark)
                If mark.Up Then up += 1 Else down2 += 1
            Next
            If result.Marks.Count = 0 Then
                previous.Notes.Add(lead & "ükski joon ei ulatu üle lahtilaotuse kontuuri.")
                Return Nothing
            End If
            result.Marks.Sort(Function(a, b)
                                  Dim byX = Math.Min(a.X1, a.X2).CompareTo(Math.Min(b.X1, b.X2))
                                  Return If(byX <> 0, byX, Math.Min(a.Y1, a.Y2).CompareTo(Math.Min(b.Y1, b.Y2)))
                              End Function)
            result.Notes.Add(lead & result.Marks.Count.ToString(CultureInfo.InvariantCulture) & " painet (üles " & up.ToString(CultureInfo.InvariantCulture) &
                             ", alla " & down2.ToString(CultureInfo.InvariantCulture) & "), " & result.Blank.Describe())
            If outsideView > 0 Then result.Notes.Add("Paindejoonte kihil on " & outsideView.ToString(CultureInfo.InvariantCulture) & " joont, mis ei ulatu üle kontuuri: jäeti välja.")
            If unknownDirection > 0 Then result.Notes.Add("Kihi nimest ei selgu painde suund (üles/alla): eeldatud üles. Kontrolli suunda.")
            If assumedAngle > 0 Then result.Notes.Add("Nurka paindejoone kõrval ei ole (" & assumedAngle.ToString(CultureInfo.InvariantCulture) & " joont): eeldatud 90°. Kontrolli nurka.")
            If result.Marks.All(Function(m) Double.IsNaN(m.Radius)) Then result.Notes.Add("Siseraadiust failis ei ole: see tuleb valitud tööriistast.")
            Return result
        End Function

        Private Shared Function PointToSegment(x As Double, y As Double, line As DrawSegment) As Double
            Dim dx = line.X2 - line.X1, dy = line.Y2 - line.Y1
            Dim lengthSquared = dx * dx + dy * dy
            Dim along = If(lengthSquared < 0.000000000001, 0.0, Math.Max(0.0, Math.Min(1.0, ((x - line.X1) * dx + (y - line.Y1) * dy) / lengthSquared)))
            Return Math.Sqrt((x - line.X1 - along * dx) ^ 2 + (y - line.Y1 - along * dy) ^ 2)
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

        ' ---- Märgeteta paindejoon + teravnurgaga külgvaade (kasutaja 18.12.2026, AutoCAD Mechanicu joonis "Knife in unfolded position") ----

        Private Shared ReadOnly FlatHint As New Regex("(unfold|flat\s*pattern|lahtilaotus|pinnalaotus|abwicklung|abgewickelt|utbrett|utfold|levitys|developed|avattu)",
                                                      RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

        Private Class Strip
            Public A As DrawSegment
            Public B As DrawSegment
            Public Gap As Double
        End Class

        Private Class Kink
            Public Angle As Double
            Public X As Double
            Public Y As Double
            Public X2 As Double
            Public Y2 As Double
            Public P As Strip
            Public FarP As Vector2
            Public FarQ As Vector2
            Public Turn As Integer
        End Class

        ''' <summary>Lahtilaotuse vaade, mille paindejoonel UP/DOWN märget ei ole (vaate juures silt "unfolded", "lahtilaotus" …), ja
        ''' painutatud detaili külgvaade, kus paine on joonistatud teravnurgana: lehe kaks paralleelset serva paksuse kaugusel murduvad
        ''' samas kohas. Nurk tuleb külgvaatest, suund on suhteline (esimene üles), raadiust joonisel ei ole (tööriistade järgi).
        ''' Lõikab välja jooned, mis algavad kontuuri teravast nurgast (faas, lõikeserv). Nothing, kui midagi ei leitud (põhjus Notes-is).</summary>
        Private Shared Function FromPlainBendLines(fileName As String, document As DxfDocument, previous As DrawingSheetBends) As DrawingSheetBends
            Dim facts = If(previous.Facts, DrawingFacts.FromText(""))
            ' Sama lugeja mis Laserile: plokid lahti, telje- ja kriipsjooned eraldi, tekstid ja mõõdud asukohaga.
            Dim sheet As Laser.LaserSheet
            Try
                sheet = Laser.LaserReader.Read(fileName).FirstOrDefault()
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
                previous.Notes.Add("Märgeteta paindejoon: joonist ei saanud lugeda (" & ex.Message & ").")
                Return Nothing
            End Try
            If sheet Is Nothing Then Return Nothing
            Dim hints = sheet.Texts.Where(Function(t) FlatHint.IsMatch(If(t.Text, ""))).ToList()
            If hints.Count = 0 Then
                previous.Notes.Add("Märgeteta paindejoon: joonisel ei ole lahtilaotuse silti (unfolded, flat pattern, lahtilaotus …).")
                Return Nothing
            End If

            ' Vaade: sildile lähim suletud kontuur, mille sees on vähemalt üks servast servani ulatuv sirge. Silti ennast see ei ümbritse
            ' (raam ja nurgatempel ümbritsevad). Joonis ei ole lõikefail: kontuuris võib olla väike vahe, seepärast ka 0,2 täpsusega.
            Dim straight = sheet.Curves.Concat(sheet.AuxLines).Where(Function(c) c.Kind = Laser.LaserCurveKind.Line AndAlso c.Length() > 1).ToList()
            Dim view As Laser.LaserLoop = Nothing
            Dim loops As List(Of Laser.LaserLoop) = Nothing
            Dim bendLines As New List(Of Laser.LaserCurve)
            Dim joinTolerance = 0.05
            Dim bestDistance = Double.MaxValue
            For Each tolerance In {0.05, 0.2}
                Dim reach = Math.Max(0.3, 3 * tolerance)
                Dim built = Laser.LaserLoops.Build(sheet.Curves, tolerance)
                For Each item In built
                    Dim candidate = item
                    If candidate.IsCircle OrElse candidate.Curves.Count < 3 Then Continue For
                    Dim size = Math.Max(candidate.Width, candidate.Height)
                    If size < 5 OrElse hints.Any(Function(h) candidate.ContainsPoint(h.X, h.Y)) Then Continue For
                    Dim distance = hints.Min(Function(h) Math.Sqrt(Math.Max(0, Math.Max(candidate.MinX - h.X, h.X - candidate.MaxX)) ^ 2 +
                                                                   Math.Max(0, Math.Max(candidate.MinY - h.Y, h.Y - candidate.MaxY)) ^ 2))
                    If distance > size OrElse distance >= bestDistance Then Continue For
                    Dim spanning = straight.Where(Function(line) SpansLoop(line, candidate, reach)).ToList()
                    If spanning.Count = 0 Then Continue For
                    view = candidate
                    loops = built
                    bendLines = spanning
                    bestDistance = distance
                    joinTolerance = tolerance
                Next
            Next
            If view Is Nothing Then
                previous.Notes.Add("Märgeteta paindejoon: lahtilaotuse sildi juures ei leitud suletud kontuuri, mille sees oleks servast servani joon.")
                Return Nothing
            End If
            Dim polygon = view.Points.Select(Function(p) New Vector2(p.X, p.Y)).ToList()
            ' Joon kontuuri teravast nurgast (lõikeserva faas, tipp) ei ole paindejoon.
            Dim corners = bendLines.Where(Function(line) EndsAtCorner(line, polygon, Math.Max(0.3, 3 * joinTolerance))).ToList()
            If corners.Count > 0 Then
                bendLines = bendLines.Except(corners).ToList()
                previous.Notes.Add("Lahtilaotuse vaates " & corners.Count.ToString(CultureInfo.InvariantCulture) & " joon(t) algab kontuuri nurgast (faas/serv): ei ole paindejoon.")
            End If
            If bendLines.Count = 0 Then
                previous.Notes.Add("Märgeteta paindejoon: lahtilaotuse vaates ei ole servast servani paindejoont.")
                Return Nothing
            End If

            ' Mõõtkava: joonise mõõdud (DIMENSION) otsustavad; lehe silt (1:2) võib käia ainult raami kohta.
            Dim length As Double, width As Double, rectAngle As Double
            FlatBlank.MinimalRectangle(polygon, length, width, rectAngle)
            Dim notesList As New List(Of String)
            Dim s = DimensionScale(sheet.Dimensions)
            If Double.IsNaN(s) Then
                Dim checkedScale As Boolean
                s = ChooseScale(facts, length, notesList, checkedScale)
            ElseIf Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0 AndAlso Math.Abs(facts.DrawingScale - s) > 0.0001 Then
                notesList.Add("Lehe mõõtkava on 1:" & Fmt(facts.DrawingScale) & ", aga joonise mõõdud näitavad 1:" & Fmt(s) & ": kasutan mõõte.")
            End If

            ' Nurk külgvaatest: lehe servad paksuse kaugusel (paksus joonise tekstist, nt PL.8x129x307).
            If Not (Double.IsFinite(facts.Thickness) AndAlso facts.Thickness > 0) Then
                previous.Notes.Add("Märgeteta paindejoon: joonisel ei ole paksust (PL 8x… või t=8), külgvaadet ei saa otsida.")
                Return Nothing
            End If
            Dim gap = facts.Thickness / s
            Dim outsideLines = MergeCollinear(sheet.Curves.Where(Function(c) c.Kind = Laser.LaserCurveKind.Line AndAlso
                                                                 Not view.ContainsPoint((c.X1 + c.X2) / 2, (c.Y1 + c.Y2) / 2)).
                                              Select(Function(c) DrawSegment.Line(c.X1, c.Y1, c.X2, c.Y2)).ToList(), joinTolerance)
            Dim profiles = EdgeProfiles(outsideLines, 0.85 * gap, 1.15 * gap, Math.Max(joinTolerance, 0.02 * gap))
            Dim profile = profiles.FirstOrDefault(Function(p) p.Count = bendLines.Count)
            If profile Is Nothing Then
                previous.Notes.Add("Märgeteta paindejoon: lahtilaotuses " & bendLines.Count.ToString(CultureInfo.InvariantCulture) & " paindejoont, külgvaates (lehe servad " &
                                   Fmt(facts.Thickness) & " mm vahega) leiti murdekohti: " &
                                   If(profiles.Count = 0, "0", String.Join(" / ", profiles.Select(Function(p) p.Count.ToString(CultureInfo.InvariantCulture)))) & ".")
                Return Nothing
            End If

            Dim result As New DrawingSheetBends With {.SourceFile = fileName, .Scale = s, .Facts = facts}
            result.Notes.AddRange(previous.Notes)
            result.Notes.AddRange(notesList)
            If joinTolerance > 0.05 Then result.Notes.Add("Lahtilaotuse vaate kontuuris oli kuni " & Fmt(joinTolerance) & " ühiku vahe: suletud lähima otspunktiga.")
            Laser.LaserLoops.Nest(loops)
            Dim holes As New List(Of FlatBlank.Hole)
            Dim cutouts As New List(Of List(Of DrawSegment))
            For Each child In view.Children
                If child.IsCircle Then
                    holes.Add(New FlatBlank.Hole With {.X = child.Curves(0).CX * s, .Y = child.Curves(0).CY * s, .Diameter = 2 * child.Curves(0).Radius * s})
                Else
                    cutouts.Add(Simplify(child.Curves.Select(Function(c) ToSegment(c, s)).ToList()))
                End If
            Next
            result.Blank = FlatBlank.FromChain(Simplify(view.Curves.Select(Function(c) ToSegment(c, s)).ToList()), holes, cutouts.Count, document, cutouts)

            ' Paindejooned laotuse pikkuse suunas järjekorda, külgvaate murdekohad profiili järjekorras.
            Dim ax = Math.Cos(rectAngle), ay = Math.Sin(rectAngle)
            Dim ordered = bendLines.OrderBy(Function(line) ((line.X1 + line.X2) / 2) * ax + ((line.Y1 + line.Y2) / 2) * ay).ToList()
            Dim firstTurn = profile(0).Turn
            For i = 0 To ordered.Count - 1
                Dim bendLine = ordered(i)
                ' Siseraadius: külgvaate murdekoha juures olev väikseim kaar (kui paine on joonistatud ümaralt).
                Dim kinkNow = profile(i)
                Dim arcRadii = sheet.Curves.Where(Function(c) c.Kind = Laser.LaserCurveKind.Arc AndAlso c.Radius <= 5 * gap AndAlso
                    (Math.Sqrt((c.PointAt(0.5).X - kinkNow.X) ^ 2 + (c.PointAt(0.5).Y - kinkNow.Y) ^ 2) <= 2 * gap OrElse
                     Math.Sqrt((c.PointAt(0.5).X - kinkNow.X2) ^ 2 + (c.PointAt(0.5).Y - kinkNow.Y2) ^ 2) <= 2 * gap)).Select(Function(c) c.Radius).ToList()
                Dim mark As New DrawingBendMark With {.X1 = bendLine.X1 * s, .Y1 = bendLine.Y1 * s, .X2 = bendLine.X2 * s, .Y2 = bendLine.Y2 * s,
                                                      .Angle = Math.Round(profile(i).Angle, 1), .Up = profile(i).Turn = firstTurn,
                                                      .Radius = If(arcRadii.Count > 0, Math.Round(arcRadii.Min() * s, 2), Double.NaN),
                                                      .Length = Math.Sqrt((bendLine.X2 - bendLine.X1) ^ 2 + (bendLine.Y2 - bendLine.Y1) ^ 2) * s}
                DrawingBendCheck.ClipToContour(mark, result.Blank.Contour, ownStretch:=True)
                result.Marks.Add(mark)
            Next
            result.Notes.Add("Märgeteta paindejoon(ed) lahtilaotuse vaates (" & Fmt(length * s) & " × " & Fmt(width * s) & " mm), nurk külgvaatest: " &
                             String.Join(", ", result.Marks.Select(Function(m) Fmt(m.Angle) & "°")) & ". Suund joonisel puudub: kontrolli 3D-st (esimene paine üles). " &
                             If(result.Marks.Any(Function(m) Double.IsNaN(m.Radius)), "Siseraadiust joonisel ei ole: tuleb tööriistadest.", "Siseraadius külgvaate kaarest.") &
                             If(ordered.Count > 1 AndAlso profile.Select(Function(k) Math.Round(k.Angle)).Distinct().Count() > 1, " Painete järjekord on eeldatud – kontrolli nurgad.", ""))
            Return result
        End Function

        ''' <summary>Sirge on vaate sees ja ulatub servast servani (mõlemad otsad kontuuril), aga ei ole ise kontuuri serv.</summary>
        Private Shared Function SpansLoop(line As Laser.LaserCurve, target As Laser.LaserLoop, reach As Double) As Boolean
            Dim mx = (line.X1 + line.X2) / 2, my = (line.Y1 + line.Y2) / 2
            If Not target.ContainsPoint(mx, my) Then Return False
            If target.Curves.Min(Function(c) Laser.LaserLoop.CurveDistance(c, line.X1, line.Y1)) > reach Then Return False
            If target.Curves.Min(Function(c) Laser.LaserLoop.CurveDistance(c, line.X2, line.Y2)) > reach Then Return False
            Return target.Curves.Min(Function(c) Laser.LaserLoop.CurveDistance(c, mx, my)) > reach
        End Function

        ''' <summary>Joone ots on kontuuri tipus, kus kontuur pöörab üle 25° (nurk, mitte sile kaar või sirge jätk).</summary>
        Private Shared Function EndsAtCorner(line As Laser.LaserCurve, polygon As List(Of Vector2), tolerance As Double) As Boolean
            Dim points = polygon.ToList()
            If points.Count > 3 AndAlso Math.Abs(points(0).X - points(points.Count - 1).X) < 0.000001 AndAlso Math.Abs(points(0).Y - points(points.Count - 1).Y) < 0.000001 Then points.RemoveAt(points.Count - 1)
            Dim n = points.Count
            For i = 0 To n - 1
                Dim p = points(i)
                Dim nearest = Math.Min(Math.Sqrt((p.X - line.X1) ^ 2 + (p.Y - line.Y1) ^ 2), Math.Sqrt((p.X - line.X2) ^ 2 + (p.Y - line.Y2) ^ 2))
                If nearest > tolerance Then Continue For
                Dim before = points((i - 1 + n) Mod n), after = points((i + 1) Mod n)
                Dim ax = p.X - before.X, ay = p.Y - before.Y, bx = after.X - p.X, by = after.Y - p.Y
                Dim la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by)
                If la < 0.000001 OrElse lb < 0.000001 Then Continue For
                If (ax * bx + ay * by) / (la * lb) < Math.Cos(25 * Math.PI / 180) Then Return True
            Next
            Return False
        End Function

        ''' <summary>Joonise mõõtkava mõõtudest (mm joonise ühiku kohta): väärtus, millega klapib vähemalt kaks mõõtu. NaN, kui ei leitud.</summary>
        Private Shared Function DimensionScale(dimensions As IEnumerable(Of Laser.LaserDimension)) As Double
            Dim ratios = dimensions.Where(Function(d) d.Ratio.HasValue AndAlso d.Ratio.Value > 0).Select(Function(d) d.Ratio.Value).ToList()
            Dim best = Double.NaN, bestCount = 0
            For Each r In ratios
                Dim count = ratios.Where(Function(o) Math.Abs(o - r) <= 0.01 * r).Count()
                If count > bestCount Then best = r : bestCount = count
            Next
            If bestCount < 2 Then Return Double.NaN
            For Each standard In {1.0, 2.0, 2.5, 3.0, 4.0, 5.0, 10.0, 20.0, 0.5, 0.2, 0.1}
                If Math.Abs(best - standard) <= 0.01 * standard Then Return standard
            Next
            Return best
        End Function

        ''' <summary>Teravnurgaga külgvaated: sirged paarideks (paralleelsed, vahe gapLo…gapHi, kattuvad), paarid ahelaks, kus mõlemad servad
        ''' murduvad samas kohas. Iga ahel = murdekohad profiili järjekorras.</summary>
        Private Shared Function EdgeProfiles(lines As List(Of DrawSegment), gapLo As Double, gapHi As Double, tolerance As Double) As List(Of List(Of Kink))
            Dim found As New List(Of Strip)
            For i = 0 To lines.Count - 1
                Dim a = lines(i)
                Dim la = Math.Sqrt((a.X2 - a.X1) ^ 2 + (a.Y2 - a.Y1) ^ 2)
                If la < gapLo Then Continue For
                Dim ux = (a.X2 - a.X1) / la, uy = (a.Y2 - a.Y1) / la
                For j = i + 1 To lines.Count - 1
                    Dim b = lines(j)
                    Dim lb = Math.Sqrt((b.X2 - b.X1) ^ 2 + (b.Y2 - b.Y1) ^ 2)
                    If lb < gapLo Then Continue For
                    Dim vx = (b.X2 - b.X1) / lb, vy = (b.Y2 - b.Y1) / lb
                    If Math.Abs(ux * vy - uy * vx) > 0.01 Then Continue For
                    Dim p = Project(a, ux, uy, b.X1, b.Y1), q = Project(a, ux, uy, b.X2, b.Y2)
                    If Math.Abs(p.Across - q.Across) > 0.02 * gapHi + tolerance Then Continue For
                    Dim between = Math.Abs(p.Across + q.Across) / 2
                    If between < gapLo OrElse between > gapHi Then Continue For
                    Dim lo = Math.Max(0, Math.Min(p.Along, q.Along)), hi = Math.Min(la, Math.Max(p.Along, q.Along))
                    If hi - lo < 0.5 * Math.Min(la, lb) Then Continue For
                    found.Add(New Strip With {.A = a, .B = b, .Gap = between})
                Next
            Next
            Dim links As New Dictionary(Of Strip, List(Of (Other As Strip, Bend As Kink)))
            For Each item In found
                links(item) = New List(Of (Other As Strip, Bend As Kink))
            Next
            For i = 0 To found.Count - 1
                For j = i + 1 To found.Count - 1
                    Dim bend = Joint(found(i), found(j), 3 * gapHi)
                    If bend Is Nothing Then Continue For
                    links(found(i)).Add((found(j), bend))
                    links(found(j)).Add((found(i), bend))
                Next
            Next
            Dim result As New List(Of List(Of Kink))
            Dim seen As New HashSet(Of Strip)
            For Each start In found
                If seen.Contains(start) OrElse links(start).Count <> 1 Then Continue For
                Dim chain As New List(Of Kink)
                Dim currentStrip = start
                Dim cameFrom As Strip = Nothing
                seen.Add(currentStrip)
                Dim ok = True
                Do
                    Dim here = currentStrip, back = cameFrom
                    Dim onward = links(here).Where(Function(l) l.Other IsNot back).ToList()
                    If onward.Count = 0 Then Exit Do
                    If onward.Count > 1 Then
                        ok = False
                        Exit Do
                    End If
                    Dim bend = onward(0).Bend
                    ' Pöörde märk käigu suunas: sama märk = sama suund (U), vastupidine = Z.
                    Dim v As New Vector2(bend.X, bend.Y)
                    Dim inX As Double, inY As Double, outX As Double, outY As Double
                    If bend.P Is here Then
                        inX = v.X - bend.FarP.X : inY = v.Y - bend.FarP.Y : outX = bend.FarQ.X - v.X : outY = bend.FarQ.Y - v.Y
                    Else
                        inX = v.X - bend.FarQ.X : inY = v.Y - bend.FarQ.Y : outX = bend.FarP.X - v.X : outY = bend.FarP.Y - v.Y
                    End If
                    bend.Turn = Math.Sign(inX * outY - inY * outX)
                    chain.Add(bend)
                    cameFrom = here
                    currentStrip = onward(0).Other
                    If seen.Contains(currentStrip) Then
                        ok = False
                        Exit Do
                    End If
                    seen.Add(currentStrip)
                Loop
                If ok AndAlso chain.Count > 0 Then result.Add(chain)
            Next
            Return result
        End Function

        ''' <summary>Kaks lehe lõiku murduvad samas kohas: mõlema serva jooned kohtuvad otspunktis. Kink = kõrvalekalle sirgest (0…180°).</summary>
        Private Shared Function Joint(p As Strip, q As Strip, reach As Double) As Kink
            If Math.Abs(p.Gap - q.Gap) > 0.1 * Math.Max(p.Gap, q.Gap) Then Return Nothing
            Dim lp = Math.Sqrt((p.A.X2 - p.A.X1) ^ 2 + (p.A.Y2 - p.A.Y1) ^ 2), lq = Math.Sqrt((q.A.X2 - q.A.X1) ^ 2 + (q.A.Y2 - q.A.Y1) ^ 2)
            Dim cross = ((p.A.X2 - p.A.X1) * (q.A.Y2 - q.A.Y1) - (p.A.Y2 - p.A.Y1) * (q.A.X2 - q.A.X1)) / (lp * lq)
            If Math.Abs(cross) < 0.017 Then Return Nothing
            Dim pairs = {(p.A, q.A, p.B, q.B), (p.A, q.B, p.B, q.A)}
            For Each pair In pairs
                Dim v1 = Corner(pair.Item1, pair.Item2, reach), v2 = Corner(pair.Item3, pair.Item4, reach)
                If Not v1.HasValue OrElse Not v2.HasValue Then Continue For
                Dim farP = FarEnd(pair.Item1, v1.Value), farQ = FarEnd(pair.Item2, v1.Value)
                Dim d1x = farP.X - v1.Value.X, d1y = farP.Y - v1.Value.Y, d2x = farQ.X - v1.Value.X, d2y = farQ.Y - v1.Value.Y
                Dim cosine = (d1x * d2x + d1y * d2y) / (Math.Sqrt(d1x * d1x + d1y * d1y) * Math.Sqrt(d2x * d2x + d2y * d2y))
                Dim interior = Math.Acos(Math.Max(-1, Math.Min(1, cosine))) * 180 / Math.PI
                Return New Kink With {.Angle = 180 - interior, .X = v1.Value.X, .Y = v1.Value.Y, .X2 = v2.Value.X, .Y2 = v2.Value.Y, .P = p, .FarP = farP, .FarQ = farQ}
            Next
            Return Nothing
        End Function

        ' Kahe servajoone murdepunkt: pikenduste lõikepunkt, kui kummagi joone lähem ots on sellest kuni reach kaugusel
        ' (teravnurk = otsad koos; ümardatud nurk = vahel väike kaar).
        Private Shared Function Corner(a As DrawSegment, b As DrawSegment, reach As Double) As Vector2?
            Dim adx = a.X2 - a.X1, ady = a.Y2 - a.Y1, bdx = b.X2 - b.X1, bdy = b.Y2 - b.Y1
            Dim det = adx * bdy - ady * bdx
            If Math.Abs(det) < 0.000000001 Then Return Nothing
            Dim u = ((b.X1 - a.X1) * bdy - (b.Y1 - a.Y1) * bdx) / det
            Dim x = a.X1 + u * adx, y = a.Y1 + u * ady
            Dim nearA = Math.Min(Math.Sqrt((a.X1 - x) ^ 2 + (a.Y1 - y) ^ 2), Math.Sqrt((a.X2 - x) ^ 2 + (a.Y2 - y) ^ 2))
            Dim nearB = Math.Min(Math.Sqrt((b.X1 - x) ^ 2 + (b.Y1 - y) ^ 2), Math.Sqrt((b.X2 - x) ^ 2 + (b.Y2 - y) ^ 2))
            If nearA > reach OrElse nearB > reach Then Return Nothing
            ' Lõikepunkt peab olema joonte otste juures, mitte joone keskel (ristuvad jooned ei ole murdekoht).
            Dim la = Math.Sqrt(adx * adx + ady * ady), lb = Math.Sqrt(bdx * bdx + bdy * bdy)
            Dim alongA = u * la, alongB = ((x - b.X1) * bdx + (y - b.Y1) * bdy) / lb
            If (alongA > reach AndAlso alongA < la - reach) OrElse (alongB > reach AndAlso alongB < lb - reach) Then Return Nothing
            Return New Vector2(x, y)
        End Function

        Private Shared Function FarEnd(line As DrawSegment, vertex As Vector2) As Vector2
            Dim d1 = (line.X1 - vertex.X) ^ 2 + (line.Y1 - vertex.Y) ^ 2, d2 = (line.X2 - vertex.X) ^ 2 + (line.Y2 - vertex.Y) ^ 2
            Return If(d1 > d2, New Vector2(line.X1, line.Y1), New Vector2(line.X2, line.Y2))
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
