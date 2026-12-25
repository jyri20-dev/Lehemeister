Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

Namespace Bending

    ''' <summary>Lõikefaili kontuur ilma paindejoonteta: suletud väliskontuur ja avad (nt SolidWorksi lahtilaotuse DXF/DWG,
    ''' kus paindejooni ei eksporditud). Annab lahtilaotuse mõõdu (väikseima pindalaga ristkülik, nagu CAD-i tükiloend),
    ''' avade loendi ja puhta lõike-DXF-i. Paindeid siit tuletada ei saa: need tulevad joonise tekstist või kasutajalt.</summary>
    Public NotInheritable Class FlatBlank
        ' Lõikude ühendamise lubatud vahe (CAD-ide ümardused) ja splaini asendamise lubatud hälve.
        Private Const JoinTolerance As Double = 0.05
        Private Const ArcTolerance As Double = 0.05

        Public Class Hole
            Public Property Diameter As Double
            Public Property X As Double
            Public Property Y As Double
        End Class

        ''' <summary>Väliskontuuri lõigud (sirged ja kaared); splainid on asendatud kaarte või lühikeste sirgetega.</summary>
        Public ReadOnly Property Contour As List(Of DrawSegment)
        Public ReadOnly Property Holes As List(Of Hole)
        ''' <summary>Lahtilaotuse pikkus ja laius mm: väikseima pindalaga ristkülik ümber kontuuri.</summary>
        Public ReadOnly Property Length As Double
        Public ReadOnly Property Width As Double
        ''' <summary>Selle ristküliku pöördenurk kraadides (0 = kontuur on telgedega kohakuti).</summary>
        Public ReadOnly Property RectAngle As Double
        ''' <summary>Telgedega rööpne ümbritsev ristkülik mm (CAD-i tükiloend annab laotuse mõõdu tavaliselt nii).</summary>
        Public ReadOnly Property BoxLength As Double
        Public ReadOnly Property BoxWidth As Double
        ''' <summary>Kontuuri pindala mm² (avad maha arvatud).</summary>
        Public ReadOnly Property Area As Double
        ''' <summary>Kaarteks asendatud splainide arv ja lühikeste sirgetega asendatud splainide arv.</summary>
        Public ReadOnly Property SplinesAsArcs As Integer
        Public ReadOnly Property SplinesAsLines As Integer
        ''' <summary>Kontuuri ja avade kõrvale jäänud suletud silmused (nt sisemised väljalõiked, mis ei ole ringid).</summary>
        Public ReadOnly Property InnerLoops As Integer
        ''' <summary>Muukujulised sisemised väljalõiked (aknad, pilud): suletud ahelad väliskontuuri sees, ringid on Holes-is.
        ''' Väljalõike sees olevad saared jäävad välja.</summary>
        Public ReadOnly Property Cutouts As New List(Of List(Of DrawSegment))

        ''' <summary>Mitu eraldi detaili (suletud kontuuri) on joonisel suurima kontuuri kõrval; neid laotus ei sisalda.</summary>
        Public Property Separate As Integer

        Private Sub New(contour As List(Of DrawSegment), holes As List(Of Hole), length As Double, width As Double, angle As Double,
                        area As Double, arcs As Integer, lines As Integer, inner As Integer, boxLength As Double, boxWidth As Double)
            Me.Contour = contour
            Me.Holes = holes
            Me.Length = length
            Me.Width = width
            RectAngle = angle
            Me.BoxLength = boxLength
            Me.BoxWidth = boxWidth
            Me.Area = area
            SplinesAsArcs = arcs
            SplinesAsLines = lines
            InnerLoops = inner
        End Sub

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ''' <summary>Kokkuvõte kasutajale.</summary>
        Public Function Describe() As String
            Dim text = "Lahtilaotus " & Fmt(Length) & " × " & Fmt(Width) & " mm, kontuuris " & Contour.Count.ToString(CultureInfo.CurrentCulture) & " lõiku"
            If Holes.Count > 0 Then
                Dim groups = Holes.GroupBy(Function(h) Math.Round(h.Diameter, 2)).OrderBy(Function(g) g.Key).
                    Select(Function(g) g.Count().ToString(CultureInfo.CurrentCulture) & " × ⌀" & Fmt(g.Key))
                text &= ", avad " & String.Join(", ", groups)
            End If
            If InnerLoops > 0 Then text &= ", sisemisi väljalõikeid " & InnerLoops.ToString(CultureInfo.CurrentCulture)
            If Separate > 0 Then text &= ". Joonisel on veel " & Separate.ToString(CultureInfo.CurrentCulture) & " eraldi kontuuri, mida ei loetud"
            If SplinesAsArcs > 0 OrElse SplinesAsLines > 0 Then
                text &= ". Splaine kaarteks " & SplinesAsArcs.ToString(CultureInfo.CurrentCulture) &
                    ", murdjoonteks " & SplinesAsLines.ToString(CultureInfo.CurrentCulture)
            End If
            Return text & "."
        End Function

        ''' <summary>Joonis, millest laotus loeti. Vajalik joonise tekstide lugemiseks (paksus, materjal, nurgad).</summary>
        Public Property Document As DxfDocument

        ''' <summary>Loeb lahtilaotuse DXF-ist või DWG-ist. Viskab InvalidDataException, kui suletud kontuuri ei ole.</summary>
        Public Shared Function Load(fileName As String) As FlatBlank
            Return FromDocument(BendProfileDetector.LoadDocument(fileName), IsOwnDrawing(fileName))
        End Function

        ''' <summary>Joonestusest saadetud detail: väliskontuur on kindlasti detail, ka siis, kui plaat on juhtumisi A4 suurune.</summary>
        Friend Shared Function IsOwnDrawing(fileName As String) As Boolean
            Return Path.GetFullPath(fileName).StartsWith(Path.Combine(Path.GetTempPath(), "Lehemeister"), StringComparison.OrdinalIgnoreCase)
        End Function

        Public Shared Function FromDocument(document As DxfDocument) As FlatBlank
            Return FromDocument(document, False)
        End Function

        Private Shared Function FromDocument(document As DxfDocument, ownDrawing As Boolean) As FlatBlank
            If document Is Nothing Then Throw New InvalidDataException("Joonis on tühi.")
            Dim holes As New List(Of Hole)
            Dim asArcs = 0, asLines = 0
            For Each circle In document.Entities.Circles
                If circle.Radius > 0 Then holes.Add(New Hole With {.Diameter = 2 * circle.Radius, .X = circle.Center.X, .Y = circle.Center.Y})
            Next
            Dim segments = CollectSegments(document, asArcs, asLines)
            If segments.Count = 0 Then Throw New InvalidDataException("Joonisel ei ole kontuuri jooni: lahtilaotust ei saa lugeda.")
            Dim loops = Chains(segments)
            Dim closedLoops = loops.Where(Function(chain) IsClosed(chain)).ToList()
            If closedLoops.Count = 0 Then
                Throw New InvalidDataException("Joonise kontuur ei ole suletud (" & segments.Count.ToString(CultureInfo.CurrentCulture) &
                    " lõiku). Lahtilaotuse lugemiseks peab väliskontuur olema suletud.")
            End If
            Dim outer = closedLoops.OrderByDescending(AddressOf LoopArea).First()
            Dim inner = closedLoops.Count - 1
            Dim points2 = Outline(outer)
            Dim length As Double, width As Double, angle As Double
            MinimalRectangle(points2, length, width, angle)
            Dim boxLength = points2.Max(Function(p) p.X) - points2.Min(Function(p) p.X)
            Dim boxWidth = points2.Max(Function(p) p.Y) - points2.Min(Function(p) p.Y)
            If boxWidth > boxLength Then
                Dim swap = boxLength : boxLength = boxWidth : boxWidth = swap
            End If
            ' Joonisleht (A4…A0 raam) ei ole lahtilaotus: muidu loeks programm paberi serva detaili kontuuriks.
            ' Tühi või ainult avadega ristkülik on paberi raam ainult siis, kui see on täpselt paberi mõõdus; veerisega raami sees on joonis.
            Dim filled = inner > 0 OrElse segments.Count - outer.Count >= 8
            Dim sheet = If(ownDrawing, Nothing, SheetName(outer, boxLength, boxWidth, inner, If(filled, 45, 6)))
            If sheet IsNot Nothing Then
                Throw New InvalidDataException("See on joonisleht (" & sheet & "): väliskontuur on paberi raam, mitte detaili kontuur. " &
                    "Lahtilaotuse lugemiseks ava laotuse DXF (CAD-i lehtmetalli laotuse eksport) või vali joonisel külgvaade.")
            End If
            ' Joonisleht, mille raam on plokis (raami siin ei nähta): suurim suletud kontuur on siis nurgatempli lahter või üks vaade ja
            ' suurem osa joontest jääb sellest välja (kasutaja 18.12.2026: nurgatempli lahter 365,72 × 23,99 loeti lahtilaotuseks).
            ' Lahtilaotuse ekspordis on kõik jooned kontuuril või selle sees.
            Dim loMinX = points2.Min(Function(p) p.X), loMaxX = points2.Max(Function(p) p.X), loMinY = points2.Min(Function(p) p.Y), loMaxY = points2.Max(Function(p) p.Y)
            Dim margin = 0.01 * Math.Max(loMaxX - loMinX, loMaxY - loMinY) + 0.05
            ' Lõikefail, kus sama detail on mitu korda kõrvuti (kasutaja 18.12.2026: 4 ühesugust detaili), ei ole joonisleht:
            ' sama pindalaga (±1 %) kontuuride ümbrises olevaid jooni ei loeta.
            Dim outerArea = LoopArea(outer)
            Dim twins = closedLoops.Where(Function(c) c IsNot outer AndAlso Math.Abs(LoopArea(c) - outerArea) <= 0.01 * outerArea).
                Select(Function(c)
                           Dim o = Outline(c)
                           Return (MinX:=o.Min(Function(p) p.X) - margin, MaxX:=o.Max(Function(p) p.X) + margin, MinY:=o.Min(Function(p) p.Y) - margin, MaxY:=o.Max(Function(p) p.Y) + margin)
                       End Function).ToList()
            Dim outside = segments.Where(Function(s) (s.X1 + s.X2) / 2 < loMinX - margin OrElse (s.X1 + s.X2) / 2 > loMaxX + margin OrElse
                                                     (s.Y1 + s.Y2) / 2 < loMinY - margin OrElse (s.Y1 + s.Y2) / 2 > loMaxY + margin).
                Where(Function(s) Not twins.Any(Function(b) (s.X1 + s.X2) / 2 >= b.MinX AndAlso (s.X1 + s.X2) / 2 <= b.MaxX AndAlso
                                                            (s.Y1 + s.Y2) / 2 >= b.MinY AndAlso (s.Y1 + s.Y2) / 2 <= b.MaxY)).Count()
            If outside >= 20 AndAlso outside > 0.3 * segments.Count Then
                Throw New InvalidDataException("See on joonisleht, mitte lahtilaotuse fail: suurima suletud kontuuri (" &
                    length.ToString("0.##", CultureInfo.CurrentCulture) & " × " & width.ToString("0.##", CultureInfo.CurrentCulture) & " mm) kõrval on veel " &
                    outside.ToString(CultureInfo.CurrentCulture) & " joont (teised vaated, nurgatempel).")
            End If
            Dim cutouts = InnerCutouts(outer, closedLoops)
            ' Suurima kontuuri kõrval olev kontuur on teine detail ja selle avad ei kuulu siia (enne loeti need väljalõikeks ja avadeks).
            Dim outerPolygon = Outline(outer)
            Dim others = closedLoops.Where(Function(c) c IsNot outer AndAlso Not Outline(c).Any(Function(p) InPolygon(outerPolygon, p.X, p.Y))).ToList()
            Dim apart = others.Select(AddressOf Outline).ToList()
            Dim rings = holes.Where(Function(h) Not InPolygon(outerPolygon, h.X, h.Y)).ToList()
            holes = holes.Except(rings).ToList()
            inner -= others.Count
            Dim separate = apart.Where(Function(c) Not apart.Any(Function(o) o IsNot c AndAlso InPolygon(o, c(0).X, c(0).Y))).Count() +
                rings.Where(Function(h) Not apart.Any(Function(o) InPolygon(o, h.X, h.Y))).Count()
            Dim area = LoopArea(outer) - holes.Sum(Function(h) Math.PI * h.Diameter * h.Diameter / 4) - cutouts.Sum(Function(c) LoopArea(c))
            Dim blank = New FlatBlank(outer, holes.OrderBy(Function(h) h.X).ThenBy(Function(h) h.Y).ToList(), length, width, angle, area, asArcs, asLines, If(twins.Count > 0, cutouts.Count, inner),
                                 boxLength, boxWidth) With {.Document = document, .Separate = separate}
            blank.Cutouts.AddRange(cutouts)
            Return blank
        End Function

        ''' <summary>Väliskontuuri sees olevad suletud ahelad, mis ei ole teise sellise ahela sees (saar väljalõike sees ei ole väljalõige).</summary>
        Friend Shared Function InnerCutouts(outer As List(Of DrawSegment), loops As IEnumerable(Of List(Of DrawSegment))) As List(Of List(Of DrawSegment))
            Dim outerPolygon = Outline(outer)
            Dim inside = loops.Where(Function(c) c IsNot outer AndAlso Outline(c).All(Function(p) InPolygon(outerPolygon, p.X, p.Y))).ToList()
            Return inside.Where(Function(c) Not inside.Any(Function(o) o IsNot c AndAlso LoopArea(o) > LoopArea(c) AndAlso
                InPolygon(Outline(o), Outline(c)(0).X, Outline(c)(0).Y))).ToList()
        End Function

        Private Shared Function InPolygon(polygon As List(Of Vector2), x As Double, y As Double) As Boolean
            Dim inside = False
            Dim j = polygon.Count - 1
            For i = 0 To polygon.Count - 1
                If (polygon(i).Y > y) <> (polygon(j).Y > y) AndAlso
                    x < (polygon(j).X - polygon(i).X) * (y - polygon(i).Y) / (polygon(j).Y - polygon(i).Y) + polygon(i).X Then inside = Not inside
                j = i
            Next
            Return inside
        End Function

        ''' <summary>Laotus juba leitud suletud kontuurist (nt joonislehe lahtilaotuse vaatest, mõõtkavaga teisendatud): mõõdud nagu <see cref="FromDocument"/>.</summary>
        Friend Shared Function FromChain(outer As List(Of DrawSegment), holes As List(Of Hole), innerLoops As Integer, document As DxfDocument,
                                         Optional cutouts As List(Of List(Of DrawSegment)) = Nothing) As FlatBlank
            Dim points2 = Outline(outer)
            Dim length As Double, width As Double, angle As Double
            MinimalRectangle(points2, length, width, angle)
            Dim boxLength = points2.Max(Function(p) p.X) - points2.Min(Function(p) p.X)
            Dim boxWidth = points2.Max(Function(p) p.Y) - points2.Min(Function(p) p.Y)
            If boxWidth > boxLength Then
                Dim swap = boxLength : boxLength = boxWidth : boxWidth = swap
            End If
            Dim inner = If(cutouts, New List(Of List(Of DrawSegment)))
            Dim area = LoopArea(outer) - holes.Sum(Function(h) Math.PI * h.Diameter * h.Diameter / 4) - inner.Sum(Function(c) LoopArea(c))
            Dim blank = New FlatBlank(outer, holes.OrderBy(Function(h) h.X).ThenBy(Function(h) h.Y).ToList(), length, width, angle, area, 0, 0, innerLoops,
                                 boxLength, boxWidth) With {.Document = document}
            blank.Cutouts.AddRange(inner)
            Return blank
        End Function

        Friend Shared Function ChainsOf(segments As List(Of DrawSegment)) As List(Of List(Of DrawSegment))
            Return Chains(segments)
        End Function

        Friend Shared Function ChainIsClosed(chain As List(Of DrawSegment)) As Boolean
            Return IsClosed(chain)
        End Function

        ''' <summary>Standardse joonislehe nimi, kui kontuur on paberi raam (nelinurk, mõõt kuni 6 mm standardist); muidu Nothing.
        ''' Raam võib olla joonistatud ka mõõtkavas (1:5 joonisel A3 raam 2100 × 1485 ühikut); siis peab raami sees olema joonise sisu
        ''' (vähemalt 5 suletud kujundit: vaated, nurgatempli lahtrid), et suurt ristkülikplaati ei peetaks joonislehaks.</summary>
        Friend Shared Function SheetName(chain As List(Of DrawSegment), boxLength As Double, boxWidth As Double, Optional innerLoops As Integer = 0, Optional margin As Double = 45) As String
            If chain.Count > 8 OrElse chain.Any(Function(segment) segment.IsArc) Then Return Nothing
            Dim sheets = New (Name As String, L As Double, W As Double)() {("A4 297 x 210 mm", 297, 210), ("A3 420 x 297 mm", 420, 297),
                ("A2 594 x 420 mm", 594, 420), ("A1 841 x 594 mm", 841, 594), ("A0 1189 x 841 mm", 1189, 841)}
            For Each scale In {1.0, 2.0, 2.5, 3.0, 4.0, 5.0, 10.0, 20.0}
                If scale > 1 AndAlso innerLoops < 5 Then Exit For
                Dim l = boxLength / scale, w = boxWidth / scale
                For Each sheet In sheets
                    ' Raam on tavaliselt paberist veidi väiksem (serva veeris), seepärast lubatud vahe on ühepoolne.
                    If l <= sheet.L + 6 AndAlso l >= sheet.L - margin AndAlso w <= sheet.W + 6 AndAlso w >= sheet.W - margin Then
                        Return sheet.Name & If(scale > 1, ", mõõtkavas 1:" & scale.ToString("0.#", CultureInfo.InvariantCulture), "")
                    End If
                Next
            Next
            Return Nothing
        End Function

        ''' <summary>Joonise sirged, kaared, murdjooned, splainid ja ellipsid kontuuri lõikudeks (ringid on avad, neid siin ei ole).</summary>
        ' Paindejoonte kiht lahtilaotuse ekspordis (1.20.0, kasutaja 23.12.2026: käsitsi tehtud laotus õppimiseks): SpaceClaim ja
        ' TruTops Boost „Bend Lines Up“ / „Bend Lines Down“, Inventor IV_BEND / IV_BEND_DOWN, Lehemeistri enda eksport BEND.
        ' Mõõtude ja märkuste kiht („Bend Dimensions“) ei ole paindejoonte kiht.
        Private Shared ReadOnly BendLayerPattern As New System.Text.RegularExpressions.Regex("(?i)(bend|painde|paine|taiv|bieg)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant)
        Private Shared ReadOnly AnnotationLayerPattern As New System.Text.RegularExpressions.Regex(
            "(?i)(dim|text|tekst|note|vormistus|m[oõ][oõ]t|marker|hidden|defpoints|cent(er|re)|telg|^forms?$)", System.Text.RegularExpressions.RegexOptions.CultureInvariant)
        Private Shared ReadOnly DownLayerPattern As New System.Text.RegularExpressions.Regex("(?i)(down|alla|unten)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant)
        Private Shared ReadOnly UpLayerPattern As New System.Text.RegularExpressions.Regex("(?i)((?<![a-zõäöü])up(?![a-zõäöü])|[üu]les|oben)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant)

        ''' <summary>Kihi nimi ütleb, et sellel on paindejooned (mitte lõikekontuur).</summary>
        Friend Shared Function IsBendLineLayer(name As String) As Boolean
            Return Not String.IsNullOrEmpty(name) AndAlso BendLayerPattern.IsMatch(name) AndAlso Not AnnotationLayerPattern.IsMatch(name)
        End Function

        ''' <summary>Mõõtude, tekstide, telgjoonte ja abijoonte kiht: ei ole lõikekontuur.</summary>
        Friend Shared Function IsAnnotationLayer(name As String) As Boolean
            Return Not String.IsNullOrEmpty(name) AndAlso AnnotationLayerPattern.IsMatch(name)
        End Function

        ''' <summary>Paindejoonte kihi suund nimest: True = alla (… Down).</summary>
        Friend Shared Function IsDownBendLayer(name As String) As Boolean
            Return Not String.IsNullOrEmpty(name) AndAlso DownLayerPattern.IsMatch(name)
        End Function

        ''' <summary>Paindejoonte kihi suund nimest: True = üles (… Up).</summary>
        Friend Shared Function IsUpBendLayer(name As String) As Boolean
            Return Not String.IsNullOrEmpty(name) AndAlso UpLayerPattern.IsMatch(name)
        End Function

        ''' <summary>Nähtavad sirged paindejoonte kihil (üle 1 ühiku pikad).</summary>
        Friend Shared Function BendLayerLines(document As DxfDocument) As List(Of Line)
            Dim result As New List(Of Line)
            If document Is Nothing Then Return result
            For Each line In document.Entities.Lines
                If Not line.IsVisible OrElse line.Layer Is Nothing OrElse Not IsBendLineLayer(line.Layer.Name) Then Continue For
                If Math.Sqrt((line.EndPoint.X - line.StartPoint.X) ^ 2 + (line.EndPoint.Y - line.StartPoint.Y) ^ 2) <= 1 Then Continue For
                result.Add(line)
            Next
            Return result
        End Function

        Private Shared Function CollectSegments(document As DxfDocument, ByRef asArcs As Integer, ByRef asLines As Integer) As List(Of DrawSegment)
            Dim segments As New List(Of DrawSegment)
            For Each line In document.Entities.Lines
                ' Paindejoon ei ole lõikekontuur: muidu jagab see kontuuri eraldi kinnisteks ahelateks (äär loeti lahtilaotuseks).
                If line.Layer IsNot Nothing AndAlso IsBendLineLayer(line.Layer.Name) Then Continue For
                segments.Add(DrawSegment.Line(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y))
            Next
            For Each arc In document.Entities.Arcs
                segments.Add(ArcSegment(arc))
            Next
            For Each polyline In document.Entities.Polylines2D
                For Each piece In polyline.Explode()
                    Dim line = TryCast(piece, Line)
                    If line IsNot Nothing Then
                        segments.Add(DrawSegment.Line(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y))
                        Continue For
                    End If
                    Dim arc = TryCast(piece, Arc)
                    If arc IsNot Nothing Then segments.Add(ArcSegment(arc))
                Next
            Next
            ' Splain (SolidWorksi laotuses on nurgakaared splainidena) asendatakse kaarega, kui punktid on ühel ringil;
            ' muidu murdjoonega. Hälve jääb alla 0,05 mm, mis on lõikamisel märkamatu.
            For Each spline In document.Entities.Splines
                Dim points = SamplePoints(spline)
                If points.Count < 2 Then Continue For
                Dim arc = TryFitArc(points)
                If arc IsNot Nothing Then
                    segments.Add(arc)
                    asArcs += 1
                Else
                    For i = 0 To points.Count - 2
                        segments.Add(DrawSegment.Line(points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y))
                    Next
                    asLines += 1
                End If
            Next
            For Each ellipse In document.Entities.Ellipses
                Dim points = Sample(ellipse)
                For i = 0 To points.Count - 2
                    segments.Add(DrawSegment.Line(points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y))
                Next
            Next
            segments.RemoveAll(Function(s) Not s.IsArc AndAlso Math.Abs(s.X2 - s.X1) < 0.0001 AndAlso Math.Abs(s.Y2 - s.Y1) < 0.0001)
            Return segments
        End Function

        ''' <summary>
        ''' 1.13.59 (kasutaja 21.12.2026: ORFERi PDF-i joonisleht, mis "enne avas, nüüd enam ei ava"): PDF-i lahtilaotuse vaate kastiks
        ''' tuli lehe raam, vaates olid ka külgvaade, 3D-vaade ja nurgatempel ning FromDocument lükkas selle joonislehena tagasi.
        ''' Kui suurim suletud kontuur on täpselt tükiloendi laotuse mõõdus (PL8 767x464.7, ±1 %), võetakse ainult see vaade:
        ''' jooned ja ringid, mis on kontuuri ümbrises, nihutatuna nii, et ümbrise vasak alumine nurk on 0,0. offsetX/offsetY =
        ''' ümbrise nurk algses joonises. Nothing, kui sellist kontuuri ei ole.
        ''' </summary>
        Public Shared Function FlatViewInSheet(document As DxfDocument, expectedLength As Double, expectedWidth As Double,
                                               ByRef offsetX As Double, ByRef offsetY As Double) As DxfDocument
            If document Is Nothing OrElse Not (expectedLength > 0) OrElse Not (expectedWidth > 0) Then Return Nothing
            Dim arcs = 0, lines = 0
            Dim segments = CollectSegments(document, arcs, lines)
            Dim closedLoops = Chains(segments).Where(Function(chain) IsClosed(chain)).ToList()
            If closedLoops.Count = 0 Then Return Nothing
            Dim outer = closedLoops.OrderByDescending(AddressOf LoopArea).First()
            Dim points = Outline(outer)
            Dim length As Double, width As Double, angle As Double
            MinimalRectangle(points, length, width, angle)
            Dim wantLong = Math.Max(expectedLength, expectedWidth), wantShort = Math.Min(expectedLength, expectedWidth)
            If Math.Abs(length - wantLong) > 0.01 * wantLong OrElse Math.Abs(width - wantShort) > 0.01 * wantShort Then Return Nothing
            Dim minX = points.Min(Function(p) p.X), maxX = points.Max(Function(p) p.X), minY = points.Min(Function(p) p.Y), maxY = points.Max(Function(p) p.Y)
            Dim margin = 0.01 * Math.Max(maxX - minX, maxY - minY) + 0.05
            Dim inside = Function(x As Double, y As Double) x >= minX - margin AndAlso x <= maxX + margin AndAlso y >= minY - margin AndAlso y <= maxY + margin
            Dim result As New DxfDocument()
            result.DrawingVariables.InsUnits = document.DrawingVariables.InsUnits
            For Each circle In document.Entities.Circles
                If inside(circle.Center.X, circle.Center.Y) Then result.Entities.Add(New Circle(New Vector2(circle.Center.X - minX, circle.Center.Y - minY), circle.Radius))
            Next
            For Each line In document.Entities.Lines
                If inside(line.StartPoint.X, line.StartPoint.Y) AndAlso inside(line.EndPoint.X, line.EndPoint.Y) Then
                    result.Entities.Add(New Line(New Vector2(line.StartPoint.X - minX, line.StartPoint.Y - minY), New Vector2(line.EndPoint.X - minX, line.EndPoint.Y - minY)))
                End If
            Next
            For Each arc In document.Entities.Arcs
                If inside(arc.Center.X, arc.Center.Y) Then result.Entities.Add(New Arc(New Vector2(arc.Center.X - minX, arc.Center.Y - minY), arc.Radius, arc.StartAngle, arc.EndAngle))
            Next
            For Each polyline In document.Entities.Polylines2D
                If Not polyline.Vertexes.All(Function(v) inside(v.Position.X, v.Position.Y)) Then Continue For
                result.Entities.Add(New Polyline2D(polyline.Vertexes.Select(Function(v) New Polyline2DVertex(v.Position.X - minX, v.Position.Y - minY, v.Bulge)), polyline.IsClosed))
            Next
            offsetX = minX
            offsetY = minY
            Return result
        End Function

        Private Shared Function ArcSegment(arc As Arc) As DrawSegment
            If arc.Normal.Z < 0 Then
                ' Ümberpööratud kaar: nurgad on objekti koordinaatides, kus x on vastupidi (sama teisendus mis külgvaate lugejal).
                Return DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, (180 - arc.EndAngle) * Math.PI / 180, (180 - arc.StartAngle) * Math.PI / 180)
            End If
            Return DrawSegment.Arc(arc.Center.X, arc.Center.Y, arc.Radius, arc.StartAngle * Math.PI / 180, arc.EndAngle * Math.PI / 180)
        End Function

        Friend Shared Function SamplePoints(spline As Spline) As List(Of Vector2)
            Dim points As New List(Of Vector2)
            For Each p In spline.PolygonalVertexes(64)
                points.Add(New Vector2(p.X, p.Y))
            Next
            Return points
        End Function

        Private Shared Function Sample(ellipse As Ellipse) As List(Of Vector2)
            Dim points As New List(Of Vector2)
            For Each p In ellipse.PolygonalVertexes(64)
                points.Add(New Vector2(p.X, p.Y))
            Next
            Return points
        End Function

        ''' <summary>Ringi sobitus punktidesse (algebraline); kaar, kui hälve alla 0,05 mm. Muidu Nothing.</summary>
        Friend Shared Function TryFitArc(points As List(Of Vector2)) As DrawSegment
            If points.Count < 4 Then Return Nothing
            Dim n = points.Count
            Dim sxx = 0.0, sxy = 0.0, syy = 0.0, sx = 0.0, sy = 0.0, sxz = 0.0, syz = 0.0, sz = 0.0
            For Each p In points
                Dim z = p.X * p.X + p.Y * p.Y
                sxx += p.X * p.X : sxy += p.X * p.Y : syy += p.Y * p.Y
                sx += p.X : sy += p.Y : sxz += p.X * z : syz += p.Y * z : sz += z
            Next
            Dim m = {{sxx, sxy, sx}, {sxy, syy, sy}, {sx, sy, CDbl(n)}}
            Dim b = {sxz, syz, sz}
            Dim solved = Solve3(m, b)
            If solved Is Nothing Then Return Nothing
            Dim cx = solved(0) / 2, cy = solved(1) / 2
            Dim r2 = solved(2) + cx * cx + cy * cy
            If r2 <= 0 Then Return Nothing
            Dim r = Math.Sqrt(r2)
            If r < 0.1 OrElse r > 10000 Then Return Nothing
            For Each p In points
                If Math.Abs(Math.Sqrt((p.X - cx) ^ 2 + (p.Y - cy) ^ 2) - r) > ArcTolerance Then Return Nothing
            Next
            Dim first = points(0), last = points(points.Count - 1), middle = points(points.Count \ 2)
            Dim a0 = Math.Atan2(first.Y - cy, first.X - cx)
            Dim a1 = Math.Atan2(last.Y - cy, last.X - cx)
            Dim am = Math.Atan2(middle.Y - cy, middle.X - cx)
            ' Kaare suund: keskmine punkt peab jääma algus- ja lõpunurga vahele vastupäeva.
            If Not Between(a0, am, a1) Then
                Dim swap = a0 : a0 = a1 : a1 = swap
            End If
            Return DrawSegment.Arc(cx, cy, r, a0, a1)
        End Function

        Private Shared Function Between(a0 As Double, middle As Double, a1 As Double) As Boolean
            Dim span = Normalize(a1 - a0)
            Dim part = Normalize(middle - a0)
            Return part <= span
        End Function

        Private Shared Function Normalize(angle As Double) As Double
            Dim value = angle Mod (2 * Math.PI)
            If value < 0 Then value += 2 * Math.PI
            Return value
        End Function

        Private Shared Function Solve3(m As Double(,), b As Double()) As Double()
            Dim a(2, 3) As Double
            For i = 0 To 2
                For j = 0 To 2
                    a(i, j) = m(i, j)
                Next
                a(i, 3) = b(i)
            Next
            For i = 0 To 2
                Dim pivot = i
                For r = i To 2
                    If Math.Abs(a(r, i)) > Math.Abs(a(pivot, i)) Then pivot = r
                Next
                If Math.Abs(a(pivot, i)) < 0.000000001 Then Return Nothing
                If pivot <> i Then
                    For c = 0 To 3
                        Dim swap = a(i, c) : a(i, c) = a(pivot, c) : a(pivot, c) = swap
                    Next
                End If
                For r = 0 To 2
                    If r = i Then Continue For
                    Dim factor = a(r, i) / a(i, i)
                    For c = i To 3
                        a(r, c) -= factor * a(i, c)
                    Next
                Next
            Next
            Return New Double() {a(0, 3) / a(0, 0), a(1, 3) / a(1, 1), a(2, 3) / a(2, 2)}
        End Function

        ''' <summary>Lõigud ahelateks: järgmine lõik algab eelmise lõpust (kuni 0,05 mm vahe).</summary>
        Private Shared Function Chains(segments As List(Of DrawSegment)) As List(Of List(Of DrawSegment))
            Dim left As New List(Of DrawSegment)(segments)
            Dim result As New List(Of List(Of DrawSegment))
            While left.Count > 0
                Dim chain As New List(Of DrawSegment) From {left(0)}
                left.RemoveAt(0)
                Dim grew = True
                While grew
                    grew = False
                    ' Ahelat kasvatatakse mõlemast otsast: CAD-i failis ei ole lõigud alati järjekorras ja ühest otsast
                    ' kasvatamine jätaks osa kontuurist välja (mõõt tuleks väiksem).
                    Dim tail = chain(chain.Count - 1)
                    For i = 0 To left.Count - 1
                        Dim candidate = left(i)
                        If Near(tail.X2, tail.Y2, candidate.X1, candidate.Y1) Then
                            chain.Add(candidate)
                        ElseIf Near(tail.X2, tail.Y2, candidate.X2, candidate.Y2) Then
                            chain.Add(Reverse(candidate))
                        Else
                            Continue For
                        End If
                        left.RemoveAt(i)
                        grew = True
                        Exit For
                    Next
                    If grew Then Continue While
                    Dim head = chain(0)
                    For i = 0 To left.Count - 1
                        Dim candidate = left(i)
                        If Near(head.X1, head.Y1, candidate.X2, candidate.Y2) Then
                            chain.Insert(0, candidate)
                        ElseIf Near(head.X1, head.Y1, candidate.X1, candidate.Y1) Then
                            chain.Insert(0, Reverse(candidate))
                        Else
                            Continue For
                        End If
                        left.RemoveAt(i)
                        grew = True
                        Exit For
                    Next
                End While
                result.Add(chain)
            End While
            Return result
        End Function

        ' Kaar jääb alati vastupäeva (A0 → A1) nagu DXF-is; ahela suuna jaoks vahetatakse ainult otspunktid.
        ' Nurkade vahetamine annaks vastupidise ehk vale kaare (ring täiendiks) ja mõõt tuleks valesti.
        Private Shared Function Reverse(segment As DrawSegment) As DrawSegment
            If Not segment.IsArc Then Return DrawSegment.Line(segment.X2, segment.Y2, segment.X1, segment.Y1)
            Return New DrawSegment With {.IsArc = True, .CX = segment.CX, .CY = segment.CY, .R = segment.R,
                .A0 = segment.A0, .A1 = segment.A1, .X1 = segment.X2, .Y1 = segment.Y2, .X2 = segment.X1, .Y2 = segment.Y1}
        End Function

        ''' <summary>True: ahelas käiakse seda kaart lõpust algusesse (otspunktid on vahetatud).</summary>
        Private Shared Function Flipped(segment As DrawSegment) As Boolean
            Return Math.Abs(segment.X1 - (segment.CX + segment.R * Math.Cos(segment.A0))) > 0.000001 OrElse
                Math.Abs(segment.Y1 - (segment.CY + segment.R * Math.Sin(segment.A0))) > 0.000001
        End Function

        Private Shared Function Near(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As Boolean
            Return Math.Abs(x1 - x2) <= JoinTolerance AndAlso Math.Abs(y1 - y2) <= JoinTolerance
        End Function

        Private Shared Function IsClosed(chain As List(Of DrawSegment)) As Boolean
            If chain.Count < 2 Then Return False
            Return Near(chain(chain.Count - 1).X2, chain(chain.Count - 1).Y2, chain(0).X1, chain(0).Y1)
        End Function

        ''' <summary>Ahela punktid: kaared jagatakse umbes 2° sammuga.</summary>
        Friend Shared Function Outline(chain As List(Of DrawSegment)) As List(Of Vector2)
            Dim points As New List(Of Vector2)
            For Each segment In chain
                If Not segment.IsArc Then
                    points.Add(New Vector2(segment.X1, segment.Y1))
                    Continue For
                End If
                Dim span = Normalize(segment.A1 - segment.A0)
                Dim steps = Math.Max(2, CInt(Math.Ceiling(span / (2 * Math.PI / 180))))
                Dim back = Flipped(segment)
                For i = 0 To steps - 1
                    Dim a = If(back, segment.A1 - span * i / steps, segment.A0 + span * i / steps)
                    points.Add(New Vector2(segment.CX + segment.R * Math.Cos(a), segment.CY + segment.R * Math.Sin(a)))
                Next
            Next
            If points.Count > 0 Then points.Add(points(0))
            Return points
        End Function

        Private Shared Function LoopArea(chain As List(Of DrawSegment)) As Double
            Dim points = Outline(chain)
            Dim sum = 0.0
            For i = 0 To points.Count - 2
                sum += points(i).X * points(i + 1).Y - points(i + 1).X * points(i).Y
            Next
            Return Math.Abs(sum) / 2
        End Function

        ''' <summary>Väikseima pindalaga ristkülik: CAD-i tükiloend annab lahtilaotuse mõõdu samamoodi.</summary>
        Friend Shared Sub MinimalRectangle(points As List(Of Vector2), ByRef length As Double, ByRef width As Double, ByRef angle As Double)
            length = 0 : width = 0 : angle = 0
            If points.Count = 0 Then Return
            Dim best = Double.MaxValue
            For step10 = 0 To 900
                Dim a = step10 / 10.0 * Math.PI / 180
                Dim c = Math.Cos(a), s = Math.Sin(a)
                Dim minU = Double.MaxValue, maxU = Double.MinValue, minV = Double.MaxValue, maxV = Double.MinValue
                For Each p In points
                    Dim u = p.X * c + p.Y * s, v = -p.X * s + p.Y * c
                    If u < minU Then minU = u
                    If u > maxU Then maxU = u
                    If v < minV Then minV = v
                    If v > maxV Then maxV = v
                Next
                Dim w = maxU - minU, h = maxV - minV
                If w * h < best Then
                    best = w * h
                    length = Math.Max(w, h)
                    width = Math.Min(w, h)
                    angle = step10 / 10.0
                End If
            Next
        End Sub

        ''' <summary>Kirjutab puhta lõike-DXF-i: väliskontuur ja avad kihil 0, millimeetrites. Olemasolevat faili üle ei kirjutata.</summary>
        Public Function WriteCutDxf(folder As String, baseName As String) As String
            Directory.CreateDirectory(folder)
            Dim clean = Drawing.CleanName(If(String.IsNullOrWhiteSpace(baseName), "laotus", baseName.Trim()))
            Dim target = Path.Combine(folder, clean & "_loige_L" & Length.ToString("0.##", CultureInfo.InvariantCulture) & ".dxf")
            If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
            Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
            document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
            Dim written = 0
            For Each segment In Contour.Concat(Cutouts.SelectMany(Function(c) c))
                If segment.IsArc Then
                    Dim sweep = Normalize(segment.A1 - segment.A0)
                    If sweep < 0.0001 Then Continue For
                    document.Entities.Add(New Arc(New Vector2(segment.CX, segment.CY), segment.R,
                                                  segment.A0 * 180 / Math.PI, segment.A1 * 180 / Math.PI))
                Else
                    document.Entities.Add(New Line(New Vector2(segment.X1, segment.Y1), New Vector2(segment.X2, segment.Y2)))
                End If
                written += 1
            Next
            For Each hole In Holes
                document.Entities.Add(New Circle(New Vector2(hole.X, hole.Y), hole.Diameter / 2))
            Next
            Using stream As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                If Not document.Save(stream) Then Throw New IOException("DXF-i kirjutamine ebaõnnestus: " & target)
            End Using
            Dim reopened = DxfDocument.Load(target)
            If reopened Is Nothing OrElse reopened.Entities.Circles.Count() <> Holes.Count OrElse
                reopened.Entities.Lines.Count() + reopened.Entities.Arcs.Count() <> written Then
                File.Delete(target)
                Throw New IOException("Kirjutatud lõike-DXF-i kontroll ebaõnnestus: " & target)
            End If
            Return target
        End Function
    End Class
End Namespace
