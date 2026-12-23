Imports System.Globalization
Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Header

' DXF-i ettevalmistus netDxf-iga (1.6.0; asendab Pythoni cad_worker.py "normalize"): plokid (INSERT) avatakse rekursiivselt, atribuudid
' muutuvad tekstiks, SPLINE ja ELLIPSE lähendatakse sirglõikudeks, kaarega polüjoon jagatakse täpselt LINE/ARC-ideks, teistpidi
' normaaliga ringid/kaared/polüjooned viiakse XY-tasandile; täited, pildid, abipunktid ning mõõdud ja viited jäetakse välja (loendatakse).
' Infotekstid (TEXT, MTEXT) säilivad. Väljund on AutoCAD 2000 DXF samade ühikutega.
Public NotInheritable Class DxfNormalization
    Private Sub New()
    End Sub

    Private Shared ReadOnly AnnotationTypes As EntityType() = {EntityType.Dimension, EntityType.Leader, EntityType.MLine, EntityType.Tolerance}
    Private Shared ReadOnly DroppedTypes As EntityType() = {EntityType.Hatch, EntityType.Solid, EntityType.Trace, EntityType.Image, EntityType.Wipeout, EntityType.Point, EntityType.Underlay, EntityType.Viewport, EntityType.Ray, EntityType.XLine, EntityType.Mesh, EntityType.Face3D, EntityType.PolyfaceMesh, EntityType.PolygonMesh, EntityType.Shape}

    Public Class Result
        Public Property Entities As Integer
        Public Property Approximated As Integer
        Public Property Dropped As Integer
        Public Property Skipped As New SortedDictionary(Of String, Integer)(StringComparer.Ordinal)
        Public Property Warnings As New List(Of String)
    End Class

    ' Valmistab faili source ette faili output; tolerance = lähenduse lubatud hälve jooniseühikutes.
    Public Shared Function Normalize(source As String, output As String, Optional tolerance As Double = 0.01) As Result
        If Path.GetFullPath(source).Equals(Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei tohi üle kirjutada.")
        Dim document = DxfStructureCheck.Load(source)
        If document Is Nothing Then Throw New InvalidDataException("netDxf ei lugenud DXF-i: fail on vigane või sisaldab objekti, mida lugeja ei toeta.")
        document.Entities.ActiveLayout = "Model"
        Dim target As New DxfDocument(DxfVersion.AutoCad2000)
        target.DrawingVariables.InsUnits = document.DrawingVariables.InsUnits
        Dim result As New Result
        Dim sourceDefault = document.Layers("0")
        Dim targetDefault = target.Layers("0")
        targetDefault.IsVisible = sourceDefault.IsVisible
        targetDefault.IsFrozen = sourceDefault.IsFrozen
        targetDefault.IsLocked = sourceDefault.IsLocked
        Dim layerOf = Function(sourceLayer As netDxf.Tables.Layer) As netDxf.Tables.Layer
                          Dim existing = target.Layers(sourceLayer.Name)
                          If existing IsNot Nothing Then Return existing
                          Return target.Layers.Add(DirectCast(sourceLayer.Clone(), netDxf.Tables.Layer))
                      End Function
        Dim add = Sub(entity As EntityObject)
                      Dim copy = DirectCast(entity.Clone(), EntityObject)
                      copy.Layer = layerOf(entity.Layer)
                      target.Entities.Add(copy)
                      result.Entities += 1
                  End Sub
        Dim addLine = Sub(a As Vector3, b As Vector3, layer As netDxf.Tables.Layer)
                          If Vector3.Distance(a, b) <= 1e-12 Then Return
                          target.Entities.Add(New Line(New Vector2(a.X, a.Y), New Vector2(b.X, b.Y)) With {.Layer = layerOf(layer)})
                          result.Entities += 1
                      End Sub
        For Each entity In Expand(document.Entities.All.ToList(), result, 0)
            Select Case entity.Type
                Case EntityType.Text, EntityType.MText
                    add(entity)
                Case EntityType.Line
                    Dim line = DirectCast(entity, Line)
                    addLine(line.StartPoint, line.EndPoint, line.Layer)
                Case EntityType.Circle
                    Dim circle = DirectCast(entity, Circle)
                    If IsFlat(circle.Normal) Then
                        ' netDxf annab keskpunkti juba maailma koordinaatides ka -Z normaali korral.
                        Dim centre = circle.Center
                        target.Entities.Add(New Circle(New Vector2(centre.X, centre.Y), circle.Radius) With {.Layer = layerOf(circle.Layer)})
                        result.Entities += 1
                    Else
                        Segments(circle.ToPolyline2D(Precision(circle.Radius, tolerance, 2 * Math.PI)), addLine, circle.Layer) : result.Approximated += 1
                    End If
                Case EntityType.Arc
                    Dim arc = DirectCast(entity, Arc)
                    If IsFlat(arc.Normal) AndAlso arc.Normal.Z > 0 Then
                        target.Entities.Add(New Arc(New Vector2(arc.Center.X, arc.Center.Y), arc.Radius, arc.StartAngle, arc.EndAngle) With {.Layer = layerOf(arc.Layer)})
                        result.Entities += 1
                    Else
                        ' Teistpidi normaal: Explode teisendab tipud WCS-i, kaar jääb täpne LINE-idena lähendatult.
                        Segments(arc.ToPolyline2D(Precision(arc.Radius, tolerance, Sweep(arc))), addLine, arc.Layer) : result.Approximated += 1
                    End If
                Case EntityType.Polyline2D
                    Dim polyline = DirectCast(entity, Polyline2D)
                    Dim hasBulge = polyline.Vertexes.Any(Function(v) Math.Abs(v.Bulge) > 1e-12)
                    If IsFlat(polyline.Normal) AndAlso polyline.Normal.Z > 0 AndAlso Not hasBulge Then
                        add(entity)
                    Else
                        ' Kaarega polüjoon: täpne jaotus LINE/ARC-ideks (Explode viib tipud WCS-i; ARC teistpidi normaaliga lähendatakse).
                        For Each piece In polyline.Explode()
                            If TypeOf piece Is Line Then
                                Dim l = DirectCast(piece, Line) : addLine(l.StartPoint, l.EndPoint, polyline.Layer)
                            ElseIf TypeOf piece Is Arc Then
                                Dim a = DirectCast(piece, Arc)
                                If IsFlat(a.Normal) AndAlso a.Normal.Z > 0 Then
                                    target.Entities.Add(New Arc(New Vector2(a.Center.X, a.Center.Y), a.Radius, a.StartAngle, a.EndAngle) With {.Layer = layerOf(polyline.Layer)}) : result.Entities += 1
                                Else
                                    Segments(a.ToPolyline2D(Precision(a.Radius, tolerance, Sweep(a))), addLine, polyline.Layer)
                                End If
                            End If
                        Next
                        result.Approximated += 1
                    End If
                Case EntityType.Polyline3D
                    Dim polyline = DirectCast(entity, Polyline3D)
                    Dim pts = polyline.Vertexes.ToList()
                    If pts.Any(Function(p) Math.Abs(p.Z) > 1e-7) Then Throw New InvalidDataException("3D-polüjoont ei projitseerita automaatselt XY-tasandile.")
                    For i = 0 To pts.Count - 2 : addLine(pts(i), pts(i + 1), polyline.Layer) : Next
                    If polyline.IsClosed AndAlso pts.Count > 2 Then addLine(pts(pts.Count - 1), pts(0), polyline.Layer)
                    result.Approximated += 1
                Case EntityType.Spline
                    Dim spline = DirectCast(entity, Spline)
                    Dim count = Math.Clamp(Math.Max(spline.ControlPoints.Count, spline.FitPoints.Count) * 24, 48, 4096)
                    Dim vertices = spline.ToPolyline3D(count).Vertexes.ToList()
                    If vertices.Any(Function(p) Math.Abs(p.Z) > 1e-7 OrElse Not (Double.IsFinite(p.X) AndAlso Double.IsFinite(p.Y))) Then Throw New InvalidDataException("Kõver ei ole XY-tasandil või koordinaadid ei ole kehtivad.")
                    Dim simplified = Simplify(vertices.Select(Function(p) (p.X, p.Y)).ToList(), tolerance)
                    For i = 0 To simplified.Count - 2 : addLine(New Vector3(simplified(i).X, simplified(i).Y, 0), New Vector3(simplified(i + 1).X, simplified(i + 1).Y, 0), spline.Layer) : Next
                    Dim closesItself = simplified.Count > 2 AndAlso Math.Abs(simplified(0).X - simplified(simplified.Count - 1).X) < 1e-9 AndAlso Math.Abs(simplified(0).Y - simplified(simplified.Count - 1).Y) < 1e-9
                    If (spline.IsClosed OrElse spline.IsClosedPeriodic) AndAlso simplified.Count > 2 AndAlso Not closesItself Then addLine(New Vector3(simplified(simplified.Count - 1).X, simplified(simplified.Count - 1).Y, 0), New Vector3(simplified(0).X, simplified(0).Y, 0), spline.Layer)
                    result.Approximated += 1
                Case EntityType.Ellipse
                    Dim ellipse = DirectCast(entity, Ellipse)
                    Segments(ellipse.ToPolyline2D(Precision(ellipse.MajorAxis / 2, tolerance, 2 * Math.PI)), addLine, ellipse.Layer)
                    result.Approximated += 1
                Case Else
                    If DroppedTypes.Contains(entity.Type) Then
                        result.Dropped += 1
                    Else
                        Throw New InvalidDataException("DXF-i ettevalmistus ei toeta objekti " & entity.Type.ToString().ToUpperInvariant() & ". Eemalda see puhastajas.")
                    End If
            End Select
        Next
        If result.Entities = 0 Then Throw New InvalidDataException("DXF-is puudub toetatud mudeliruumi geomeetria.")
        If Not target.Save(output) Then Throw New IOException("Ettevalmistatud DXF-i kirjutamine ebaõnnestus: " & output)
        File.WriteAllBytes(output, Drawing.NormalizeTableOwners(File.ReadAllBytes(output)))
        result.Warnings.Add(String.Format(CultureInfo.InvariantCulture, "Plokid avati; {0} kõverat/polüjoont jagati lõikudeks või lähendati tolerantsiga {1} jooniseühikut. {2} täite-, pildi- või abipunktiobjekti jäeti välja. Infotekstid säilivad.", result.Approximated, tolerance, result.Dropped))
        If result.Skipped.Count > 0 Then result.Warnings.Add(result.Skipped.Values.Sum().ToString(CultureInfo.InvariantCulture) & " mõõtu või viidet jäeti välja, neid ei lõigata (" & String.Join(", ", result.Skipped.Select(Function(s) s.Key & " " & s.Value.ToString(CultureInfo.InvariantCulture))) & ").")
        Return result
    End Function

    ' Plokkide rekursiivne avamine; mõõdud, viited ja *D-plokid loendatakse Skipped-i; atribuudid muutuvad tekstiks.
    Private Shared Iterator Function Expand(entities As IEnumerable(Of EntityObject), result As Result, depth As Integer) As IEnumerable(Of EntityObject)
        If depth > 32 Then Throw New InvalidDataException("Plokid viitavad üksteisele liiga sügavalt.")
        For Each entity In entities
            If AnnotationTypes.Contains(entity.Type) Then
                Count(result, entity.Type.ToString().ToUpperInvariant())
            ElseIf entity.Type = EntityType.Insert Then
                Dim insert = DirectCast(entity, Insert)
                If insert.Block.Name.StartsWith("*D", StringComparison.OrdinalIgnoreCase) Then
                    Count(result, "*D")
                    Continue For
                End If
                ' Insert.Explode muudab nähtavad atribuudid ise TEXT-iks.
                For Each inner In Expand(insert.Explode(), result, depth + 1)
                    Yield inner
                Next
            Else
                Yield entity
            End If
        Next
    End Function

    Private Shared Sub Count(result As Result, key As String)
        result.Skipped(key) = If(result.Skipped.ContainsKey(key), result.Skipped(key), 0) + 1
    End Sub

    Private Shared Function IsFlat(normal As Vector3) As Boolean
        Return Math.Abs(normal.X) < 1e-9 AndAlso Math.Abs(normal.Y) < 1e-9
    End Function

    Private Shared Function Sweep(arc As Arc) As Double
        Dim span = (arc.EndAngle - arc.StartAngle) * Math.PI / 180
        If span <= 0 Then span += 2 * Math.PI
        Return span
    End Function

    ' Lõikude arv, et kõõlu hälve (sagitta) jääks alla tolerance.
    Private Shared Function Precision(radius As Double, tolerance As Double, sweep As Double) As Integer
        If Not (radius > 0) OrElse Not (tolerance > 0) OrElse tolerance >= radius Then Return 8
        Dim angle = 2 * Math.Acos(1 - tolerance / radius)
        Return CInt(Math.Clamp(Math.Ceiling(sweep / angle), 8, 4096))
    End Function

    ' Polüjoone (juba WCS-is pärast Explode) tipud joonteks.
    Private Shared Sub Segments(polyline As Polyline2D, addLine As Action(Of Vector3, Vector3, netDxf.Tables.Layer), layer As netDxf.Tables.Layer)
        For Each piece In polyline.Explode()
            If TypeOf piece Is Line Then
                Dim l = DirectCast(piece, Line)
                addLine(l.StartPoint, l.EndPoint, layer)
            End If
        Next
    End Sub

    ' Douglas–Peucker lahtisele punktireale.
    Friend Shared Function Simplify(points As List(Of (X As Double, Y As Double)), tolerance As Double) As List(Of (X As Double, Y As Double))
        If points.Count < 3 OrElse Not (tolerance > 0) Then Return points
        Dim keep(points.Count - 1) As Boolean
        keep(0) = True : keep(points.Count - 1) = True
        Dim stack As New Stack(Of (First As Integer, Last As Integer))
        stack.Push((0, points.Count - 1))
        While stack.Count > 0
            Dim seg = stack.Pop()
            Dim a = points(seg.First), b = points(seg.Last)
            Dim dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy
            Dim far = -1, farDist = 0.0
            For i = seg.First + 1 To seg.Last - 1
                Dim p = points(i)
                Dim dist As Double
                If len2 = 0 Then
                    dist = Math.Sqrt((p.X - a.X) ^ 2 + (p.Y - a.Y) ^ 2)
                Else
                    Dim t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1)
                    dist = Math.Sqrt((p.X - (a.X + t * dx)) ^ 2 + (p.Y - (a.Y + t * dy)) ^ 2)
                End If
                If dist > farDist Then farDist = dist : far = i
            Next
            If far >= 0 AndAlso farDist > tolerance Then
                keep(far) = True
                stack.Push((seg.First, far)) : stack.Push((far, seg.Last))
            End If
        End While
        Return Enumerable.Range(0, points.Count).Where(Function(i) keep(i)).Select(Function(i) points(i)).ToList()
    End Function
End Class
