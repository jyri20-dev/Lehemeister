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
    Private Shared ReadOnly HiddenLinetype As New Regex("(?i)(hidden|hidn|dash|phantom|peidetud)", RegexOptions.CultureInvariant)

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
        ''' <summary>Lõikekontuuri lahtised otsad: sirge või kaare ots, mille juures (0,01 mm) ei alga ühtegi teist lõiku. 0 = kõik kontuurid
        ''' on suletud; -1 = ei kontrollitud (liiga palju objekte).</summary>
        Public Property OpenEnds As Integer
        Public Property Width As Double
        Public Property Height As Double

        Public Function Text() As String
            Dim parts As New List(Of String) From {
                "lõikekontuur " & CutCount.ToString(CultureInfo.InvariantCulture) & " objekti kihil " & CutLayer,
                Width.ToString("0.##", CultureInfo.InvariantCulture) & " × " & Height.ToString("0.##", CultureInfo.InvariantCulture) & " mm, nullpunkt nurgas"}
            If BendCount > 0 Then parts.Add(BendCount.ToString(CultureInfo.InvariantCulture) & " paindejoont kihil " & BendLayer & " (katkendjoon)")
            If Merged > 0 Then parts.Add("liidetud " & Merged.ToString(CultureInfo.InvariantCulture) & " samal sirgel lõiku")
            If Overlapping > 0 Then parts.Add("ühendatud " & Overlapping.ToString(CultureInfo.InvariantCulture) & " kohakuti lõiku")
            If HiddenRemoved > 0 Then parts.Add("eemaldatud " & HiddenRemoved.ToString(CultureInfo.InvariantCulture) & " peidetud joont")
            If OpenEnds > 0 Then parts.Add("KONTROLLI: " & OpenEnds.ToString(CultureInfo.InvariantCulture) & " lahtist otsa, kontuur ei ole suletud")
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
        For Each entity In source.Entities.All.ToList()
            Collect(entity, cut, bends, summary, 0)
        Next
        If cut.Count = 0 Then Throw New InvalidDataException("Laserivalmis väljund: lõikekontuuri ei leitud (kõik objektid on painde- või peidetud jooned).")

        ' Samal sirgel järjestikused lõigud üheks (ainult lõikekihil; paindejooni ei liideta).
        Dim lines = cut.OfType(Of Line)().ToList()
        Dim others = cut.Where(Function(e) Not TypeOf e Is Line).ToList()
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

    ' Jagab objekti lõike- või paindejooneks; polüjooned ja plokid lõhutakse sirgeteks ja kaarteks.
    Private Shared Sub Collect(entity As EntityObject, cut As List(Of EntityObject), bends As List(Of EntityObject), summary As Summary, depth As Integer)
        Dim linetype = EffectiveLinetype(entity)
        Dim bend = BendLayerName.IsMatch(If(entity.Layer?.Name, "")) OrElse BendLinetype.IsMatch(linetype)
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
                Collect(piece, cut, bends, summary, depth + 1)
            Next
        ElseIf TypeOf entity Is Insert AndAlso depth < 8 Then
            For Each piece In DirectCast(entity, Insert).Explode()
                Collect(piece, cut, bends, summary, depth + 1)
            Next
        ElseIf TypeOf entity Is Spline OrElse TypeOf entity Is Ellipse OrElse TypeOf entity Is Circle OrElse TypeOf entity Is Arc Then
            ' Splain, ellips ja peegeldatud (normaal −Z) kaar/ring: jääb muutmata kujul.
            target.Add(DirectCast(entity.Clone(), EntityObject))
            If Not bend Then summary.Unconverted += 1
        End If
        ' Muud tüübid (punkt, tekst, täide …) ei ole lõikegeomeetria ja jäävad välja.
    End Sub

    Private Shared Function Key(point As Vector3) As (Long, Long)
        Return (CLng(Math.Round(point.X * 10000)), CLng(Math.Round(point.Y * 10000)))
    End Function

    ' Kohakuti lõigud (samal sirgel ja osaliselt või täielikult üksteise peal) üheks lõiguks: tulemus on nende ühend.
    ' Ainult otsapidi puutuvad lõigud jäävad MergeCollinear-ile, mis kontrollib, et ühenduskohast ei hargne midagi.
    Private Shared Function MergeOverlapping(lines As List(Of Line)) As Integer
        If lines.Count > 6000 Then Return 0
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
        If ends.Count > 8000 Then Return -1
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
        Dim document = Convert(plan.CreatePreviewDocument(), summary)
        Directory.CreateDirectory(Path.GetDirectoryName(filename))
        Using buffer As New MemoryStream()
            If Not document.Save(buffer) Then Throw New IOException("Laserivalmis DXF-i ei saanud kirjutada.")
            Using output As New FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                buffer.WriteTo(output)
            End Using
        End Using
        Return summary
    End Function
End Class
