Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

''' <summary>
''' Laserivalmis väljund puhastatud joonisest (kasutaja 19.12.2026, kettad A:\ puhastatud ja Z:\ algsed: "analüüsi kuidas peaksid
''' joonised lõpptulemusel puhastatud olema"). Käsitsi puhastatud arhiivi 17 paari järgi on valmis detail selline:
''' ainult lõikekontuur ühel kihil pidevjoonega, ainult sirged / kaared / ringid, nullpunkt vasakus alumises nurgas, samal sirgel
''' järjestikused lõigud liidetud. Paindejooned jäävad kasutaja soovil alles eraldi kihil kollase katkendjoonena
''' ("kui saab siis kollane või roheline ... ja katkendjoonena"); vormingu versioon ja detaili pööramine ei oma tähtsust.
''' Sisend on juba puhastatud joonis (mõõdud ja tekstid eemaldatud); siin geomeetriat ei lisata ega kustutata peale peidetud joonte.
''' </summary>
Public NotInheritable Class LaserReady
    Private Sub New()
    End Sub

    ''' <summary>Lõikekontuuri kiht (nagu käsitsi puhastatud failides).</summary>
    Public Const CutLayer As String = "WHITE"
    ''' <summary>Paindejoonte kiht: kollane katkendjoon, laser seda ei lõika.</summary>
    Public Const BendLayer As String = "YELLOW"

    Private Shared ReadOnly BendLayerName As New Regex("(?i)(centerline|bend|painde|paine|taiv|bieg)", RegexOptions.CultureInvariant)
    Private Shared ReadOnly BendLinetype As New Regex("(?i)^(center|centre)", RegexOptions.CultureInvariant)
    ' Joonise raam ja kirjanurk plokina (kasutaja 19.12.2026: SOLIDWORKS/GOST lehe DXF "Borders ISO Border", "Title Blocks ISO" läksid
    ' lõikekontuuri, väljund 840 × 594 mm). Ainult mudeliruumi otsene plokk; nimi peab sisaldama ühte neist sõnadest.
    Private Shared ReadOnly FrameBlockName As New Regex("(?i)(border|title|frame|format|raam|kirjanurk|tiitel|rahmen|schriftfeld|stamp)", RegexOptions.CultureInvariant)
    Private Shared ReadOnly HiddenLinetype As New Regex("(?i)(hidden|hidn|dash|phantom|peidetud)", RegexOptions.CultureInvariant)
    ''' <summary>Üle selle sirgete arvu kattuvaid sirgeid ei liideta (aeg kasvab ruutu); kokkuvõte ütleb seda (1.13.32).</summary>
    Public Const OverlapLimit As Integer = 6000
    ''' <summary>Üle selle otspunktide arvu lahtisi otsi ei loeta; kokkuvõte ütleb seda (1.13.32).</summary>
    Public Const OpenEndLimit As Integer = 8000

    Public Class Summary
        Public Property CutCount As Integer
        Public Property BendCount As Integer
        ''' <summary>Mitu lõiku kadus samal sirgel olevate lõikude liitmisel.</summary>
        Public Property Merged As Integer
        ''' <summary>Mitu lõiku kadus kohakuti (üksteise peal) olevate lõikude ühendamisel; muidu lõikaks laser sama koha kaks korda.</summary>
        Public Property Overlapping As Integer
        ''' <summary>Eemaldatud peidetud / katkendjooned, mis ei ole paindejooned.</summary>
        Public Property HiddenRemoved As Integer
        ''' <summary>Kujud, mida ei saanud sirgeks / kaareks / ringiks teisendada (splain, ellips) ja mis jäid lõikekihile nagu on.</summary>
        Public Property Unconverted As Integer
        ''' <summary>Splainid ja ellipsid, mis asendati kaarte ja sirgetega (hälve kuni CurveTolerance, 1.13.30).</summary>
        Public Property CurvesConverted As Integer
        ''' <summary>Eemaldatud raami- ja kirjanurga plokid (1.13.30).</summary>
        Public Property FramesRemoved As Integer
        ''' <summary>Lõikekontuuri lahtised otsad: sirge või kaare ots, mille juures (0,01 mm) ei alga ühtegi teist lõiku. 0 = kõik kontuurid
        ''' on suletud; -1 = ei kontrollitud (liiga palju objekte).</summary>
        Public Property OpenEnds As Integer
        Public Property Width As Double
        Public Property Height As Double
        ' 1.13.32: mis jäi välja või kontrollimata (ohutus: programm näitab, ei jäta vaikselt välja).
        ''' <summary>Välja jäetud objektid liigi kaupa, mida ei saa lõikejooneks teha (3D-polüjoon, MLINE, SOLID, liiga sügav plokk …).</summary>
        Public ReadOnly Property LeftOut As New SortedDictionary(Of String, Integer)(StringComparer.Ordinal)
        ''' <summary>Väljalülitatud või külmutatud kihil olnud ja nähtamatud objektid: lõikekihile neid ei viida.</summary>
        Public Property HiddenLayerSkipped As Integer
        ''' <summary>Eemaldatud topeltkaared ja -ringid (sama keskpunkt, raadius ja ulatus 0,001 mm täpsusega).</summary>
        Public Property DuplicatesRemoved As Integer
        ''' <summary>Kattuvate sirgete liitmine jäi tegemata, sest sirgeid on üle OverlapLimit.</summary>
        Public Property OverlapNotMerged As Boolean
        ''' <summary>Lähtejoonise ühik, kui see ei ole mm ega määramata (nt toll); tühi = korras. Ühikut ei teisendata.</summary>
        Public Property SourceUnits As String = ""
        ''' <summary>Mitu puhastatud joonise objekti eelvaate dokumenti ei jõudnud (sobituspunktidega splain, vana DXF-i plokk/splain/ellips).</summary>
        Public Property PreviewMissing As Integer

        Public Function Text() As String
            Dim parts As New List(Of String) From {
                "lõikekontuur " & CutCount.ToString(CultureInfo.InvariantCulture) & " objekti kihil " & CutLayer,
                Width.ToString("0.##", CultureInfo.InvariantCulture) & " × " & Height.ToString("0.##", CultureInfo.InvariantCulture) & " mm, nullpunkt nurgas"}
            If BendCount > 0 Then parts.Add(BendCount.ToString(CultureInfo.InvariantCulture) & " paindejoont kihil " & BendLayer & " (katkendjoon)")
            If Merged > 0 Then parts.Add("liidetud " & Merged.ToString(CultureInfo.InvariantCulture) & " samal sirgel lõiku")
            If Overlapping > 0 Then parts.Add("ühendatud " & Overlapping.ToString(CultureInfo.InvariantCulture) & " kohakuti lõiku")
            If FramesRemoved > 0 Then parts.Add("eemaldatud " & FramesRemoved.ToString(CultureInfo.InvariantCulture) & " raami/kirjanurga plokki")
            If HiddenRemoved > 0 Then parts.Add("eemaldatud " & HiddenRemoved.ToString(CultureInfo.InvariantCulture) & " peidetud joont")
            If DuplicatesRemoved > 0 Then parts.Add("eemaldatud " & DuplicatesRemoved.ToString(CultureInfo.InvariantCulture) & " topeltkaart/-ringi")
            If HiddenLayerSkipped > 0 Then parts.Add("peidetud kihtidelt " & HiddenLayerSkipped.ToString(CultureInfo.InvariantCulture) & " objekti välja jäetud")
            If OpenEnds > 0 Then parts.Add("KONTROLLI: " & OpenEnds.ToString(CultureInfo.InvariantCulture) & " lahtist otsa, kontuur ei ole suletud")
            If OpenEnds < 0 Then parts.Add("KONTROLLI: lahtisi otsi ei kontrollitud: liiga palju jooni")
            If OverlapNotMerged Then parts.Add("KONTROLLI: kattuvaid sirgeid ei liidetud: üle " & OverlapLimit.ToString(CultureInfo.InvariantCulture) & " joone")
            If LeftOut.Count > 0 Then parts.Add("KONTROLLI: jäeti välja " & LeftOut.Values.Sum().ToString(CultureInfo.InvariantCulture) & " objekti: " &
                String.Join(", ", LeftOut.Select(Function(item) item.Key & " " & item.Value.ToString(CultureInfo.InvariantCulture))))
            If PreviewMissing > 0 Then parts.Add("KONTROLLI: " & PreviewMissing.ToString(CultureInfo.InvariantCulture) & " puhastatud joonise objekti ei jõudnud laserivalmis faili (eelvaade ei loe neid: sobituspunktidega splain, vana DXF-i plokk/splain/ellips)")
            If SourceUnits <> "" Then parts.Add("KONTROLLI: lähtejoonise ühik on " & SourceUnits & ", mitte mm; ühikut ei teisendatud")
            If CurvesConverted > 0 Then parts.Add(CurvesConverted.ToString(CultureInfo.InvariantCulture) & " splaini/ellipsit asendati kaarte ja sirgetega (hälve kuni " & CurveTolerance.ToString("0.###", CultureInfo.InvariantCulture) & " mm)")
            If Unconverted > 0 Then parts.Add(Unconverted.ToString(CultureInfo.InvariantCulture) & " splaini/ellipsit jäi teisendamata")
            Return String.Join("; ", parts)
        End Function
    End Class

    Private Shared Function EffectiveLinetype(entity As EntityObject) As String
        Dim name = If(entity.Linetype?.Name, "")
        If name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) OrElse name = "" Then name = If(entity.Layer?.Linetype?.Name, "")
        Return name
    End Function

    ''' <summary>Teisendab puhastatud joonise laserivalmis jooniseks. Sisendit ei muudeta.</summary>
    Public Shared Function Convert(source As DxfDocument, ByRef summary As Summary) As DxfDocument
        If source Is Nothing Then Throw New ArgumentNullException(NameOf(source))
        summary = New Summary()
        source.Entities.ActiveLayout = "Model"
        Dim cut As New List(Of EntityObject), bends As New List(Of EntityObject)
        ' 1.13.32: ühikut ei teisendata vaikselt; kui lähtejoonis ei ole mm (ega määramata), ütleb kokkuvõte KONTROLLI.
        summary.SourceUnits = UnitName(source.DrawingVariables.InsUnits)
        For Each entity In source.Entities.All.ToList()
            Collect(entity, cut, bends, summary, 0, Nothing)
        Next
        If cut.Count = 0 Then Throw New InvalidDataException("Laserivalmis väljund: lõikekontuuri ei leitud (kõik objektid on painde- või peidetud jooned).")

        ' Samal sirgel järjestikused lõigud üheks (ainult lõikekihil; paindejooni ei liideta).
        Dim lines = cut.OfType(Of Line)().ToList()
        Dim others = cut.Where(Function(e) Not TypeOf e Is Line).ToList()
        ' 1.13.32: sama kaar või ring kaks korda → üks (laser lõikaks sama koha kaks korda ja topeltkaar peidaks lahtise otsa).
        summary.DuplicatesRemoved = RemoveDuplicateCurves(others)
        summary.OverlapNotMerged = lines.Count > OverlapLimit
        summary.Overlapping = MergeOverlapping(lines)
        summary.Merged = MergeCollinear(lines, others)
        cut = lines.Cast(Of EntityObject)().Concat(others).ToList()
        summary.OpenEnds = CountOpenEnds(cut)

        ' Nullpunkt lõikekontuuri piirdekasti vasakusse alumisse nurka.
        Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
        For Each entity In cut
            Extend(entity, minX, minY, maxX, maxY)
        Next
        If minX = Double.MaxValue Then Throw New InvalidDataException("Laserivalmis väljund: kontuuri suurust ei saanud arvutada.")
        Dim shift As New Vector3(-minX, -minY, 0)
        summary.Width = maxX - minX
        summary.Height = maxY - minY

        Dim result As New DxfDocument(netDxf.Header.DxfVersion.AutoCad2000)
        result.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim cutLayerItem As New Layer(CutLayer) With {.Color = AciColor.Default}
        Dim bendLayerItem As New Layer(BendLayer) With {.Color = AciColor.Yellow, .Linetype = Linetype.Dashed}
        result.Layers.Add(cutLayerItem)
        result.Layers.Add(bendLayerItem)
        For Each entity In cut
            Place(result, entity, cutLayerItem, shift)
        Next
        For Each entity In bends
            Place(result, entity, bendLayerItem, shift)
        Next
        summary.CutCount = cut.Count
        summary.BendCount = bends.Count
        Return result
    End Function

    Private Shared Sub Place(result As DxfDocument, entity As EntityObject, layer As Layer, shift As Vector3)
        entity.Layer = layer
        entity.Color = AciColor.ByLayer
        entity.Linetype = Linetype.ByLayer
        entity.TransformBy(Matrix3.Identity, shift)
        result.Entities.Add(entity)
    End Sub

    ' 1.13.32: lähtejoonise ühik eesti keeles; tühi, kui mm või määramata.
    Private Shared Function UnitName(units As Units.DrawingUnits) As String
        Select Case units
            Case netDxf.Units.DrawingUnits.Millimeters, netDxf.Units.DrawingUnits.Unitless : Return ""
            Case netDxf.Units.DrawingUnits.Inches : Return "toll"
            Case netDxf.Units.DrawingUnits.Feet : Return "jalg"
            Case netDxf.Units.DrawingUnits.Centimeters : Return "cm"
            Case netDxf.Units.DrawingUnits.Meters : Return "m"
            Case Else : Return units.ToString()
        End Select
    End Function

    ' 1.13.32: märkused ja täited ei ole lõikegeomeetria (puhastaja eemaldab need valikute järgi); neid välja jäetuks ei loeta.
    Private Shared Function IsAnnotation(entity As EntityObject) As Boolean
        Return TypeOf entity Is Text OrElse TypeOf entity Is MText OrElse TypeOf entity Is Dimension OrElse TypeOf entity Is Leader OrElse
               TypeOf entity Is Hatch OrElse TypeOf entity Is netDxf.Entities.Point OrElse TypeOf entity Is Tolerance OrElse TypeOf entity Is Image OrElse
               TypeOf entity Is Wipeout OrElse TypeOf entity Is Viewport OrElse TypeOf entity Is Underlay
    End Function

    Private Shared Sub CountLeftOut(summary As Summary, kind As String)
        Dim count = 0
        summary.LeftOut.TryGetValue(kind, count)
        summary.LeftOut(kind) = count + 1
    End Sub

    Private Shared Function LeftOutName(entity As EntityObject) As String
        If TypeOf entity Is Polyline3D Then Return "3D-polüjoon"
        If TypeOf entity Is Insert Then Return "liiga sügav plokk"
        If TypeOf entity Is Polyline2D Then Return "liiga sügav polüjoon"
        Return entity.Type.ToString().ToUpperInvariant()
    End Function

    ' Jagab objekti lõike- või paindejooneks; polüjooned ja plokid lõhutakse sirgeteks ja kaarteks.
    ' blockLayer (1.13.32): ploki sees kihil 0 olev objekt on nähtav ploki enda kihi järgi.
    Private Shared Sub Collect(entity As EntityObject, cut As List(Of EntityObject), bends As List(Of EntityObject), summary As Summary, depth As Integer, blockLayer As Layer)
        ' 1.13.32: väljalülitatud / külmutatud kihi ja nähtamatuid objekte lõikekihile ei viida; arv läheb kokkuvõttesse.
        Dim shown = entity.Layer
        If blockLayer IsNot Nothing AndAlso shown IsNot Nothing AndAlso shown.Name = "0" Then shown = blockLayer
        If Not entity.IsVisible OrElse (shown IsNot Nothing AndAlso (Not shown.IsVisible OrElse shown.IsFrozen)) OrElse
           (TypeOf entity Is Insert AndAlso entity.Layer IsNot Nothing AndAlso entity.Layer.IsFrozen) Then
            If Not IsAnnotation(entity) Then summary.HiddenLayerSkipped += 1
            Return
        End If
        Dim linetype = EffectiveLinetype(entity)
        Dim layerName = If(entity.Layer?.Name, "")
        Dim bend = BendLayerName.IsMatch(layerName) OrElse BendLinetype.IsMatch(linetype)
        ' 1.13.32: programmi enda väljund (kiht YELLOW, katkendjoon) on paindejoon, mitte peidetud joon: laserivalmis faili võib uuesti läbi lasta.
        If Not bend AndAlso layerName.Equals(BendLayer, StringComparison.OrdinalIgnoreCase) AndAlso HiddenLinetype.IsMatch(linetype) Then bend = True
        If Not bend AndAlso HiddenLinetype.IsMatch(linetype) Then
            summary.HiddenRemoved += 1
            Return
        End If
        Dim target = If(bend, bends, cut)
        If TypeOf entity Is Line Then
            Dim line = DirectCast(entity, Line)
            If (line.EndPoint - line.StartPoint).Modulus() < 0.000001 Then Return
            target.Add(New Line(New Vector2(line.StartPoint.X, line.StartPoint.Y), New Vector2(line.EndPoint.X, line.EndPoint.Y)))
        ElseIf TypeOf entity Is Circle AndAlso entity.Normal.Z > 0 Then
            Dim circle = DirectCast(entity, Circle)
            target.Add(New Circle(New Vector2(circle.Center.X, circle.Center.Y), circle.Radius))
        ElseIf TypeOf entity Is Arc AndAlso entity.Normal.Z > 0 Then
            Dim arc = DirectCast(entity, Arc)
            target.Add(New Arc(New Vector2(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle, arc.EndAngle))
        ElseIf TypeOf entity Is Polyline2D AndAlso depth < 8 Then
            For Each piece In DirectCast(entity, Polyline2D).Explode()
                piece.Layer = entity.Layer
                piece.Linetype = entity.Linetype
                Collect(piece, cut, bends, summary, depth + 1, blockLayer)
            Next
        ElseIf TypeOf entity Is Insert AndAlso depth = 0 AndAlso FrameBlockName.IsMatch(If(DirectCast(entity, Insert).Block?.Name, "")) Then
            summary.FramesRemoved += 1
        ElseIf TypeOf entity Is Insert AndAlso IsDimensionBlock(DirectCast(entity, Insert)) Then
            ' 1.39.0: Joonestuse mõõt on DXF-is plokk kihil Dimension (mõõtjooned, nooled, tekst): lõikekihile see ei lähe. Loetakse kokku,
            ' et ükski plokk ei jääks laserifailist vaikselt välja.
            CountLeftOut(summary, "mõõt plokina")
        ElseIf TypeOf entity Is Insert AndAlso depth < 8 Then
            For Each piece In DirectCast(entity, Insert).Explode()
                Collect(piece, cut, bends, summary, depth + 1, If(shown, entity.Layer))
            Next
        ElseIf (TypeOf entity Is Spline OrElse TypeOf entity Is Ellipse) AndAlso Math.Abs(entity.Normal.Z - 1) < 0.000001 Then
            ' Splain ja ellips → kaared ja sirged (kasutaja 19.12.2026: laser loeb ainult LINE/ARC/CIRCLE; splain jäi varem
            ' teisendamata ja kontuur lahtiseks). Otspunktid on täpselt splaini otsad, nii et naabritega kontuur jääb suletuks.
            Dim pieces = CurveToArcs(CurvePoints(entity))
            If pieces.Count = 0 Then
                target.Add(DirectCast(entity.Clone(), EntityObject))
                If Not bend Then summary.Unconverted += 1
            Else
                target.AddRange(pieces)
                If Not bend Then summary.CurvesConverted += 1
            End If
        ElseIf TypeOf entity Is Spline OrElse TypeOf entity Is Ellipse OrElse TypeOf entity Is Circle OrElse TypeOf entity Is Arc Then
            ' Peegeldatud (normaal −Z) kaar/ring ja 3D-s kaldu splain/ellips: jääb muutmata kujul.
            target.Add(DirectCast(entity.Clone(), EntityObject))
            If Not bend Then summary.Unconverted += 1
        ElseIf Not IsAnnotation(entity) Then
            ' 1.13.32: tundmatu geomeetria (3D-polüjoon, MLINE, SOLID, liiga sügav plokk …) loetakse kokku; varem jäi vaikselt välja.
            CountLeftOut(summary, LeftOutName(entity))
        End If
        ' Märkused (punkt, tekst, mõõt, täide …) ei ole lõikegeomeetria ja jäävad välja.
    End Sub

    ''' <summary>Joonestuse mõõt plokina: täpselt kihil Dimension, sees tekst ja ainult selle kihi või kihi 0 osad. Muu nimega kihil olev
    ''' tekstiga plokk võib olla detail ise ja läheb lõikekihile.</summary>
    Public Shared Function IsDimensionBlock(item As Insert) As Boolean
        Dim ours = Function(layer As Layer) If(layer?.Name, "").Equals("Dimension", StringComparison.OrdinalIgnoreCase)
        If item.Block Is Nothing OrElse Not ours(item.Layer) Then Return False
        If item.Block.Entities.Any(Function(part) Not ours(part.Layer) AndAlso If(part.Layer?.Name, "0") <> "0") Then Return False
        Return item.Block.Entities.Any(Function(part) TypeOf part Is Text OrElse TypeOf part Is MText)
    End Function

    ''' <summary>Splaini/ellipsi asendamise lubatud hälve (mm): iga proovipunkt on kaarest või sirgest kuni nii kaugel.</summary>
    Public Const CurveTolerance As Double = 0.01

    ' Kõvera proovipunktid joonise koordinaatides; samm umbes 0,25 mm (64…4000 lõiku).
    Private Shared Function CurvePoints(entity As EntityObject) As List(Of Vector2)
        Dim points As New List(Of Vector2)
        If TypeOf entity Is Spline Then
            Dim spline = DirectCast(entity, Spline)
            Dim rough = spline.PolygonalVertexes(64)
            Dim length = 0.0
            For i = 1 To rough.Count - 1
                length += (rough(i) - rough(i - 1)).Modulus()
            Next
            Dim count = CInt(Math.Max(64, Math.Min(4000, Math.Ceiling(length / 0.25))))
            For Each point In spline.PolygonalVertexes(count)
                points.Add(New Vector2(point.X, point.Y))
            Next
        Else
            Dim ellipse = DirectCast(entity, Ellipse)
            Dim perimeter = Math.PI * (ellipse.MajorAxis + ellipse.MinorAxis) / 2
            Dim count = CInt(Math.Max(64, Math.Min(4000, Math.Ceiling(perimeter / 0.25))))
            For Each point In ellipse.PolygonalVertexes(count)
                points.Add(New Vector2(point.X + ellipse.Center.X, point.Y + ellipse.Center.Y))
            Next
        End If
        ' Kinnine kõver (täisellips, suletud splain): punktide loend ei pruugi algusesse tagasi tulla; muidu jääks kontuuri pilu.
        Dim closed = (TypeOf entity Is Ellipse AndAlso DirectCast(entity, Ellipse).IsFullEllipse) OrElse (TypeOf entity Is Spline AndAlso DirectCast(entity, Spline).IsClosed)
        If closed AndAlso points.Count > 2 AndAlso (points(0) - points(points.Count - 1)).Modulus() > 0.000001 Then points.Add(points(0))
        ' Kõrvuti olevad samad punktid välja (otspunktid jäävad).
        Dim result As New List(Of Vector2)
        For Each point In points
            If result.Count = 0 OrElse (point - result(result.Count - 1)).Modulus() > 0.000001 Then result.Add(point)
        Next
        Return result
    End Function

    ' Proovipunktid → järjestikused sirged ja kaared. Ahne: igast alguspunktist võetakse pikim lõik, mis sobib sirgeks või kolme
    ' punkti (algus, keskmine, lõpp) kaudu läbivaks kaareks nii, et kõik vahepunktid on kuni CurveTolerance kaugusel.
    ' Kaar läbib alguse ja lõpu täpselt, nii et järjestikused tükid ja naabrid jäävad ühendatuks. Tühi = ei saanud.
    Friend Shared Function CurveToArcs(points As List(Of Vector2)) As List(Of EntityObject)
        Dim result As New List(Of EntityObject)
        If points.Count < 2 Then Return result
        Dim start = 0
        While start < points.Count - 1
            Dim best = start + 1
            Dim bestPiece As EntityObject = New Line(points(start), points(start + 1))
            Dim probe = start + 2
            Dim stepSize = 1
            ' Pikendatakse, kuni sobib; siis kahendotsing viimase sobiva ja esimese mittesobiva vahel.
            Dim lastGood = start + 1, firstBad = -1
            While probe <= points.Count - 1
                Dim piece = FitPiece(points, start, probe)
                If piece Is Nothing Then firstBad = probe : Exit While
                lastGood = probe : bestPiece = piece
                stepSize *= 2
                probe = Math.Min(points.Count - 1, lastGood + stepSize)
                If probe = lastGood Then Exit While
            End While
            If firstBad > 0 Then
                Dim lo = lastGood, hi = firstBad
                While hi - lo > 1
                    Dim mid = (lo + hi) \ 2
                    Dim piece = FitPiece(points, start, mid)
                    If piece Is Nothing Then hi = mid Else lo = mid : bestPiece = piece
                End While
                lastGood = lo
            End If
            best = lastGood
            result.Add(bestPiece)
            start = best
        End While
        Return result
    End Function

    Private Shared Function FitPiece(points As List(Of Vector2), first As Integer, last As Integer) As EntityObject
        Dim a = points(first), b = points(last)
        Dim chord = b - a
        Dim length = chord.Modulus()
        If length < 0.000001 Then Return Nothing
        ' Sirge: kõik vahepunktid kõõlust kuni tolerantsi kaugusel.
        Dim straight = True
        For i = first + 1 To last - 1
            Dim p = points(i) - a
            If Math.Abs(chord.X * p.Y - chord.Y * p.X) / length > CurveTolerance Then straight = False : Exit For
        Next
        If straight Then Return New Line(a, b)
        If last - first < 2 Then Return Nothing
        ' Kaar läbi alguse, keskmise ja lõpu.
        Dim m = points((first + last) \ 2)
        Dim d = 2 * (a.X * (m.Y - b.Y) + m.X * (b.Y - a.Y) + b.X * (a.Y - m.Y))
        If Math.Abs(d) < 0.000000001 Then Return Nothing
        Dim aa = a.X * a.X + a.Y * a.Y, mm = m.X * m.X + m.Y * m.Y, bb = b.X * b.X + b.Y * b.Y
        Dim cx = (aa * (m.Y - b.Y) + mm * (b.Y - a.Y) + bb * (a.Y - m.Y)) / d
        Dim cy = (aa * (b.X - m.X) + mm * (a.X - b.X) + bb * (m.X - a.X)) / d
        Dim center As New Vector2(cx, cy)
        Dim radius = (a - center).Modulus()
        If radius > 100000 Then Return Nothing
        ' 1.13.32: vastupäeva, kui algus → keskmine → lõpp pöörab vasakule (risttoode > 0, nagu LaserCurve.ArcThrough). Varem oli märk
        ' vastupidi: ükski kaar ei sobinud ja splain/ellips andis ainult lühikesi sirgeid.
        Dim ccw = (m.X - a.X) * (b.Y - a.Y) - (m.Y - a.Y) * (b.X - a.X) > 0
        Dim startAngle = Math.Atan2(a.Y - cy, a.X - cx), endAngle = Math.Atan2(b.Y - cy, b.X - cx)
        Dim sweep = If(ccw, endAngle - startAngle, startAngle - endAngle)
        While sweep <= 0 : sweep += 2 * Math.PI : End While
        If sweep > 2 * Math.PI - 0.0001 Then Return Nothing
        ' Vahepunktid peavad olema ringil ja kaare ulatuses (samas järjekorras).
        For i = first + 1 To last - 1
            Dim p = points(i)
            If Math.Abs((p - center).Modulus() - radius) > CurveTolerance Then Return Nothing
            Dim angle = Math.Atan2(p.Y - cy, p.X - cx)
            Dim offset = If(ccw, angle - startAngle, startAngle - angle)
            While offset < 0 : offset += 2 * Math.PI : End While
            If offset > sweep + 0.000001 Then Return Nothing
        Next
        ' Kõõlu keskpunkt kahe järjestikuse proovipunkti vahel võib ringist kõrvale jääda ainult siis, kui samm on suur; samm on 0,25 mm.
        Dim fromDeg = If(ccw, startAngle, endAngle) * 180 / Math.PI, toDeg = If(ccw, endAngle, startAngle) * 180 / Math.PI
        Return New Arc(center, radius, fromDeg, toDeg)
    End Function

    Private Shared Function Key(point As Vector3) As (Long, Long)
        Return (CLng(Math.Round(point.X * 10000)), CLng(Math.Round(point.Y * 10000)))
    End Function

    ' Kohakuti lõigud (samal sirgel ja osaliselt või täielikult üksteise peal) üheks lõiguks: tulemus on nende ühend.
    ' Ainult otsapidi puutuvad lõigud jäävad MergeCollinear-ile, mis kontrollib, et ühenduskohast ei hargne midagi.
    Private Shared Function MergeOverlapping(lines As List(Of Line)) As Integer
        If lines.Count > OverlapLimit Then Return 0
        Dim merged = 0
        Dim i = 0
        While i < lines.Count
            Dim j = i + 1
            While j < lines.Count
                Dim a = lines(i), b = lines(j)
                Dim dx = a.EndPoint.X - a.StartPoint.X, dy = a.EndPoint.Y - a.StartPoint.Y
                Dim length = Math.Sqrt(dx * dx + dy * dy)
                dx /= length : dy /= length
                Dim off1 = (b.StartPoint.X - a.StartPoint.X) * dy - (b.StartPoint.Y - a.StartPoint.Y) * dx
                Dim off2 = (b.EndPoint.X - a.StartPoint.X) * dy - (b.EndPoint.Y - a.StartPoint.Y) * dx
                If Math.Abs(off1) > 0.001 OrElse Math.Abs(off2) > 0.001 Then
                    j += 1
                    Continue While
                End If
                Dim t1 = (b.StartPoint.X - a.StartPoint.X) * dx + (b.StartPoint.Y - a.StartPoint.Y) * dy
                Dim t2 = (b.EndPoint.X - a.StartPoint.X) * dx + (b.EndPoint.Y - a.StartPoint.Y) * dy
                Dim low = Math.Min(t1, t2), high = Math.Max(t1, t2)
                If Math.Min(high, length) - Math.Max(low, 0) <= 0.001 Then
                    j += 1
                    Continue While
                End If
                ' Ühend: otsad võetakse olemasolevatest punktidest, et koordinaadid ei nihkuks.
                Dim first = If(low < 0, If(t1 < t2, b.StartPoint, b.EndPoint), a.StartPoint)
                Dim last = If(high > length, If(t1 < t2, b.EndPoint, b.StartPoint), a.EndPoint)
                lines(i) = New Line(New Vector2(first.X, first.Y), New Vector2(last.X, last.Y))
                lines.RemoveAt(j)
                merged += 1
                j = i + 1
            End While
            i += 1
        End While
        Return merged
    End Function

    ' Liidab lõigud A–B ja B–C üheks A–C, kui punktis B kohtuvad ainult need kaks otsa ja lõigud on samal sirgel samas suunas.
    Private Shared Function MergeCollinear(lines As List(Of Line), others As List(Of EntityObject)) As Integer
        Dim merged = 0
        Dim changed = True
        While changed
            changed = False
            Dim ends As New Dictionary(Of (Long, Long), List(Of Line))
            Dim busy As New HashSet(Of (Long, Long))
            For Each item In others.OfType(Of Arc)()
                busy.Add(Key(ArcPoint(item, item.StartAngle)))
                busy.Add(Key(ArcPoint(item, item.EndAngle)))
            Next
            For Each line In lines
                For Each point In {line.StartPoint, line.EndPoint}
                    Dim k = Key(point)
                    If Not ends.ContainsKey(k) Then ends(k) = New List(Of Line)
                    ends(k).Add(line)
                Next
            Next
            For Each pair In ends
                If pair.Value.Count <> 2 OrElse busy.Contains(pair.Key) OrElse pair.Value(0) Is pair.Value(1) Then Continue For
                Dim first = pair.Value(0), second = pair.Value(1)
                Dim a = If(Key(first.StartPoint).Equals(pair.Key), first.EndPoint, first.StartPoint)
                Dim b = If(Key(first.StartPoint).Equals(pair.Key), first.StartPoint, first.EndPoint)
                Dim c = If(Key(second.StartPoint).Equals(pair.Key), second.EndPoint, second.StartPoint)
                Dim ux = b.X - a.X, uy = b.Y - a.Y, vx = c.X - b.X, vy = c.Y - b.Y
                Dim lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy)
                If lu < 0.000001 OrElse lv < 0.000001 Then Continue For
                ' Ristkorrutis = kõrvalekalle sirgest; lubatud 0,001 mm pikema lõigu kohta. Skalaarkorrutis > 0: sama suund (mitte tagasipööre).
                If Math.Abs(ux * vy - uy * vx) / Math.Max(lu, lv) > 0.001 OrElse ux * vx + uy * vy <= 0 Then Continue For
                lines.Remove(first)
                lines.Remove(second)
                lines.Add(New Line(New Vector2(a.X, a.Y), New Vector2(c.X, c.Y)))
                merged += 1
                changed = True
                Exit For
            Next
        End While
        Return merged
    End Function

    ' 1.13.32: topeltkaared ja -ringid välja (keskpunkt, raadius ja otspunktid 0,001 täpsusega). Tagastab eemaldatute arvu.
    Private Shared Function RemoveDuplicateCurves(others As List(Of EntityObject)) As Integer
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        Dim removed = 0
        Dim grid = Function(value As Double) Math.Round(value * 1000).ToString(CultureInfo.InvariantCulture)
        For index = 0 To others.Count - 1
            Dim item = others(index)
            If item Is Nothing OrElse item.Normal.Z <= 0 Then Continue For
            Dim key As String
            If TypeOf item Is Arc Then
                Dim arc = DirectCast(item, Arc)
                Dim first = ArcPoint(arc, arc.StartAngle), last = ArcPoint(arc, arc.EndAngle)
                ' Otspunktid (mitte nurgad): 360° ja 0° on sama koht. Kaar on alati vastupäeva, nii et järjekord eristab täiendkaare.
                key = "A" & grid(arc.Center.X) & "," & grid(arc.Center.Y) & "," & grid(arc.Radius) & "," & grid(first.X) & "," & grid(first.Y) & "," & grid(last.X) & "," & grid(last.Y)
            ElseIf TypeOf item Is Circle Then
                Dim circle = DirectCast(item, Circle)
                key = "C" & grid(circle.Center.X) & "," & grid(circle.Center.Y) & "," & grid(circle.Radius)
            Else
                Continue For
            End If
            If Not seen.Add(key) Then
                others(index) = Nothing
                removed += 1
            End If
        Next
        others.RemoveAll(Function(item) item Is Nothing)
        Return removed
    End Function

    ' Lahtine ots = sirge või kaare otspunkt, millele ühegi teise lõigu otspunkt ei ole lähemal kui 0,01 mm.
    Private Shared Function CountOpenEnds(cut As List(Of EntityObject)) As Integer
        Dim ends As New List(Of (X As Double, Y As Double, Owner As Integer))
        For i = 0 To cut.Count - 1
            If TypeOf cut(i) Is Line Then
                Dim line = DirectCast(cut(i), Line)
                ends.Add((line.StartPoint.X, line.StartPoint.Y, i))
                ends.Add((line.EndPoint.X, line.EndPoint.Y, i))
            ElseIf TypeOf cut(i) Is Arc AndAlso cut(i).Normal.Z > 0 Then
                Dim arc = DirectCast(cut(i), Arc)
                Dim first = ArcPoint(arc, arc.StartAngle), last = ArcPoint(arc, arc.EndAngle)
                ends.Add((first.X, first.Y, i))
                ends.Add((last.X, last.Y, i))
            End If
        Next
        If ends.Count > OpenEndLimit Then Return -1
        Dim open = 0
        For i = 0 To ends.Count - 1
            Dim joined = False
            For j = 0 To ends.Count - 1
                If ends(j).Owner = ends(i).Owner Then Continue For
                If Math.Abs(ends(j).X - ends(i).X) <= 0.01 AndAlso Math.Abs(ends(j).Y - ends(i).Y) <= 0.01 Then
                    joined = True
                    Exit For
                End If
            Next
            If Not joined Then open += 1
        Next
        Return open
    End Function

    Private Shared Function ArcPoint(arc As Arc, degrees As Double) As Vector3
        Dim radians = degrees * Math.PI / 180
        Return New Vector3(arc.Center.X + arc.Radius * Math.Cos(radians), arc.Center.Y + arc.Radius * Math.Sin(radians), 0)
    End Function

    Private Shared Sub Extend(entity As EntityObject, ByRef minX As Double, ByRef minY As Double, ByRef maxX As Double, ByRef maxY As Double)
        Dim points As New List(Of Vector3)
        If TypeOf entity Is Line Then
            points.Add(DirectCast(entity, Line).StartPoint)
            points.Add(DirectCast(entity, Line).EndPoint)
        ElseIf TypeOf entity Is Circle Then
            Dim circle = DirectCast(entity, Circle)
            points.Add(New Vector3(circle.Center.X - circle.Radius, circle.Center.Y - circle.Radius, 0))
            points.Add(New Vector3(circle.Center.X + circle.Radius, circle.Center.Y + circle.Radius, 0))
        ElseIf TypeOf entity Is Arc Then
            Dim arc = DirectCast(entity, Arc)
            points.Add(ArcPoint(arc, arc.StartAngle))
            points.Add(ArcPoint(arc, arc.EndAngle))
            ' Kaare äärmised punktid telgede suunas, kui need jäävad kaare sisse.
            Dim sweep = ((arc.EndAngle - arc.StartAngle) Mod 360 + 360) Mod 360
            If sweep = 0 Then sweep = 360
            For Each quadrant In {0.0, 90.0, 180.0, 270.0}
                Dim offset = ((quadrant - arc.StartAngle) Mod 360 + 360) Mod 360
                If offset <= sweep Then points.Add(ArcPoint(arc, quadrant))
            Next
        ElseIf TypeOf entity Is Spline Then
            For Each point In DirectCast(entity, Spline).PolygonalVertexes(64)
                points.Add(point)
            Next
        ElseIf TypeOf entity Is Ellipse Then
            For Each point In DirectCast(entity, Ellipse).PolygonalVertexes(64)
                points.Add(New Vector3(point.X + DirectCast(entity, Ellipse).Center.X, point.Y + DirectCast(entity, Ellipse).Center.Y, 0))
            Next
        End If
        For Each point In points
            minX = Math.Min(minX, point.X) : minY = Math.Min(minY, point.Y)
            maxX = Math.Max(maxX, point.X) : maxY = Math.Max(maxY, point.Y)
        Next
    End Sub

    ''' <summary>Kirjutab puhastusplaani tulemuse laserivalmis DXF-ina. Algfaili ja olemasolevat faili üle ei kirjutata.</summary>
    Public Shared Function Export(plan As CleaningPlan, filename As String) As Summary
        If plan Is Nothing Then Throw New ArgumentNullException(NameOf(plan))
        If plan.KeptCount = 0 Then Throw New InvalidOperationException("Kõik mudeliruumi objektid eemaldataks. Muuda puhastusvalikuid.")
        filename = Path.GetFullPath(filename)
        If String.Equals(filename, plan.SourcePath, StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei tohi üle kirjutada. Vali uus väljundfail.")
        If File.Exists(filename) Then Throw New IOException("Väljundfail on juba olemas: " & filename)
        Dim summary As Summary = Nothing
        Dim preview = plan.CreatePreviewDocument()
        preview.Entities.ActiveLayout = "Model"
        Dim previewCount = preview.Entities.All.Count()
        Dim document = Convert(preview, summary)
        ' 1.13.32: eelvaate dokumendis ei ole sobituspunktidega splaine ega vana DXF-i plokke, splaine ja ellipseid (CleaningPlan).
        ' Need ei jõua ka laserivalmis faili: kokkuvõte ütleb, mitu puhastatud joonise objekti puudu jäi.
        summary.PreviewMissing = Math.Max(0, plan.KeptCount - previewCount)
        Directory.CreateDirectory(Path.GetDirectoryName(filename))
        Using buffer As New MemoryStream()
            If Not document.Save(buffer) Then Throw New IOException("Laserivalmis DXF-i ei saanud kirjutada.")
            Using output As New FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                Dim bytes = Drawing.NormalizeTableOwners(buffer.ToArray())
                output.Write(bytes, 0, bytes.Length)
            End Using
        End Using
        Return summary
    End Function
End Class
