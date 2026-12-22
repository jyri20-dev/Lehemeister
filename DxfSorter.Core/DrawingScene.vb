Imports System.Globalization
Imports netDxf
Imports netDxf.Entities
Imports DxfSorter.Laser

' Joonise vaataja andmed (kasutaja 18.12.2026: ABVieweri funktsioonid, 1. etapp; 1.13.11): mõõtmine (kaugus, pindala, kontuuri ja
' lõike pikkus), kihtide näitamine/peitmine ja tekstiotsing. Geomeetria tuleb puhastaja netDxf-dokumendist (CleaningPlan), plokid
' lahti; sirged, kaared ja ringid on täpsed (LaserCurve), ellips ja splain murdjoonena. Kontuurid aheldab LaserLoops (0,05).
' Sama klassi kasutavad Windowsi eelvaade (DrawingPreviewForm) ja veebi puhastaja, et tulemus oleks sama.

''' <summary>Üks joonise objekt lihtsa geomeetriana.</summary>
Public Class SceneEntity
    Public Property Kind As String = ""
    Public Property Layer As String = ""
    Public Property Linetype As String = ""
    ' 1.13.79: joone jämedus (PDF; ühik ainult sama lehe piires võrreldav), 0 = teadmata.
    Public Property Weight As Double
    Public ReadOnly Property Curves As New List(Of LaserCurve)
    ' False: ellips, splain või kaldu tasandil objekt murdjoonena (pikkus ligikaudne).
    Public Property Exact As Boolean = True

    Public Function Length() As Double
        Return Curves.Sum(Function(c) c.Length())
    End Function
End Class

Public Class SceneText
    Public Property Kind As String = ""
    Public Property Layer As String = ""
    Public Property X As Double
    Public Property Y As Double
    Public Property Height As Double
    Public Property Angle As Double
    Public Property Value As String = ""
    ' 1.13.80 (PDF): X, Y on teksti keskkoht; Outlined = kiri on joonisel ka joontena (vaataja ei joonista seda teist korda).
    Public Property Centered As Boolean
    Public Property Outlined As Boolean
End Class

Public Class SceneLayer
    Public Property Name As String = ""
    Public Property Objects As Integer
    Public Property Texts As Integer
    Public Property Length As Double
    Public ReadOnly Property Linetypes As New List(Of String)
End Class

''' <summary>Nähtavate kihtide kokkuvõte: lõikepikkus, sisselõiked (eraldi ahelad), kontuurid ja pindala.</summary>
Public Class SceneSummary
    Public Property Objects As Integer
    Public Property CutLength As Double
    Public Property Chains As Integer
    Public Property OpenChains As Integer
    Public Property Contours As Integer
    Public Property OuterArea As Double
    Public Property NetArea As Double
    Public Property MinX As Double
    Public Property MinY As Double
    Public Property MaxX As Double
    Public Property MaxY As Double
    Public Property Approximate As Boolean

    Public ReadOnly Property Width As Double
        Get
            Return MaxX - MinX
        End Get
    End Property

    Public ReadOnly Property Height As Double
        Get
            Return MaxY - MinY
        End Get
    End Property
End Class

''' <summary>Suletud kontuur klõpsatud punkti ümber.</summary>
Public Class SceneContour
    Public Property Outline As LaserLoop
    Public Property Area As Double
    Public Property NetArea As Double
    Public Property Perimeter As Double
    Public Property Holes As Integer
    Public Property HolePerimeter As Double
End Class

Public Class SceneSnap
    Public Property X As Double
    Public Property Y As Double
    ' ots, keskpunkt, keskkoht, joonel või vaba.
    Public Property Kind As String = "vaba"
End Class

Public Class ScenePick
    Public Property Entity As SceneEntity
    Public Property Curve As LaserCurve
    Public Property Distance As Double
End Class

Public Class DrawingScene
    Private Const Tolerance As Double = 0.05
    Private Const MaxObjects As Integer = 60000
    Public ReadOnly Property Entities As New List(Of SceneEntity)
    Public ReadOnly Property Texts As New List(Of SceneText)
    Public Property Omitted As Integer
    ' mm, in või ühikut (joonise INSUNITS).
    Public Property Units As String = "mm"
    Private ReadOnly loopCache As New Dictionary(Of String, List(Of LaserLoop))(StringComparer.Ordinal)

    Public Shared Function FromDocument(document As DxfDocument) As DrawingScene
        If document Is Nothing Then Throw New ArgumentNullException(NameOf(document))
        Dim scene As New DrawingScene
        Select Case document.DrawingVariables.InsUnits
            Case netDxf.Units.DrawingUnits.Millimeters, netDxf.Units.DrawingUnits.Unitless : scene.Units = "mm"
            Case netDxf.Units.DrawingUnits.Inches : scene.Units = "in"
            Case Else : scene.Units = "ühikut"
        End Select
        document.Entities.ActiveLayout = "Model"
        For Each entity In document.Entities.All
            scene.Add(entity, 0)
        Next
        Return scene
    End Function

    Private Shared Function Flat(normal As Vector3) As Boolean
        Return Math.Abs(normal.X) < 0.000000001 AndAlso Math.Abs(normal.Y) < 0.000000001 AndAlso normal.Z > 0
    End Function

    Private Shared Function LinetypeOf(entity As EntityObject) As String
        Return DrawingCleaner.EffectiveLinetype(entity)
    End Function

    Private Shared Function LineCurve(x1 As Double, y1 As Double, x2 As Double, y2 As Double, layer As String) As LaserCurve
        Return New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2, .Layer = layer}
    End Function

    Private Sub AddPolygon(item As SceneEntity, points As IList(Of Vector3))
        item.Exact = False
        For i = 0 To points.Count - 2
            item.Curves.Add(LineCurve(points(i).X, points(i).Y, points(i + 1).X, points(i + 1).Y, item.Layer))
        Next
    End Sub

    Private Shared Function PolyPoints(poly As Polyline2D) As List(Of Vector3)
        Dim points = MathHelper.Transform(poly.PolygonalVertexes(96), poly.Normal, poly.Elevation).ToList()
        If poly.IsClosed AndAlso points.Count > 0 Then points.Add(points(0))
        Return points
    End Function

    Private Sub Add(entity As EntityObject, depth As Integer)
        If depth > 12 OrElse Entities.Count >= MaxObjects Then
            Omitted += 1
            Return
        End If
        Dim layerName = entity.Layer.Name
        Dim item As New SceneEntity With {.Layer = layerName, .Linetype = LinetypeOf(entity)}
        Try
            Select Case True
                Case TypeOf entity Is Line
                    Dim line = DirectCast(entity, Line)
                    item.Kind = "Sirge"
                    item.Curves.Add(LineCurve(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y, layerName))
                Case TypeOf entity Is Circle
                    Dim circle = DirectCast(entity, Circle)
                    item.Kind = "Ring"
                    If Flat(circle.Normal) Then
                        item.Curves.Add(New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = circle.Center.X, .CY = circle.Center.Y, .Radius = circle.Radius,
                            .X1 = circle.Center.X + circle.Radius, .Y1 = circle.Center.Y, .X2 = circle.Center.X + circle.Radius, .Y2 = circle.Center.Y, .Layer = layerName})
                    Else
                        AddPolygon(item, PolyPoints(circle.ToPolyline2D(128)))
                    End If
                Case TypeOf entity Is Arc
                    Dim arc = DirectCast(entity, Arc)
                    item.Kind = "Kaar"
                    If Flat(arc.Normal) Then
                        Dim a0 = arc.StartAngle * Math.PI / 180, a1 = arc.EndAngle * Math.PI / 180
                        item.Curves.Add(New LaserCurve With {.Kind = LaserCurveKind.Arc, .CX = arc.Center.X, .CY = arc.Center.Y, .Radius = arc.Radius, .Ccw = True,
                            .X1 = arc.Center.X + arc.Radius * Math.Cos(a0), .Y1 = arc.Center.Y + arc.Radius * Math.Sin(a0),
                            .X2 = arc.Center.X + arc.Radius * Math.Cos(a1), .Y2 = arc.Center.Y + arc.Radius * Math.Sin(a1), .Layer = layerName})
                    Else
                        AddPolygon(item, PolyPoints(arc.ToPolyline2D(96)))
                    End If
                Case TypeOf entity Is Polyline2D
                    Dim poly = DirectCast(entity, Polyline2D)
                    item.Kind = "Polüjoon"
                    If Flat(poly.Normal) AndAlso CInt(poly.SmoothType) = 0 Then
                        Dim count = If(poly.IsClosed, poly.Vertexes.Count, poly.Vertexes.Count - 1)
                        For i = 0 To count - 1
                            Dim a = poly.Vertexes(i), b = poly.Vertexes((i + 1) Mod poly.Vertexes.Count)
                            Dim dx = b.Position.X - a.Position.X, dy = b.Position.Y - a.Position.Y
                            If Math.Abs(a.Bulge) < 0.000000001 Then
                                item.Curves.Add(LineCurve(a.Position.X, a.Position.Y, b.Position.X, b.Position.Y, layerName))
                            Else
                                ' Kaare keskkoht: kõõlu keskelt bulge/2 · kõõl paremale (positiivne bulge = vastupäeva).
                                Dim mx = (a.Position.X + b.Position.X) / 2 + a.Bulge / 2 * dy, my = (a.Position.Y + b.Position.Y) / 2 - a.Bulge / 2 * dx
                                Dim curve = LaserCurve.ArcThrough(a.Position.X, a.Position.Y, mx, my, b.Position.X, b.Position.Y)
                                If curve Is Nothing Then curve = LineCurve(a.Position.X, a.Position.Y, b.Position.X, b.Position.Y, layerName)
                                curve.Layer = layerName
                                item.Curves.Add(curve)
                            End If
                        Next
                    Else
                        AddPolygon(item, PolyPoints(poly))
                    End If
                Case TypeOf entity Is Polyline3D
                    Dim poly = DirectCast(entity, Polyline3D)
                    item.Kind = "Polüjoon"
                    Dim points = poly.PolygonalVertexes(96).ToList()
                    If poly.IsClosed AndAlso points.Count > 0 Then points.Add(points(0))
                    AddPolygon(item, points)
                Case TypeOf entity Is Ellipse
                    item.Kind = "Ellips"
                    AddPolygon(item, PolyPoints(DirectCast(entity, Ellipse).ToPolyline2D(128)))
                Case TypeOf entity Is Spline
                    item.Kind = "Splain"
                    AddPolygon(item, DirectCast(entity, Spline).PolygonalVertexes(160).ToList())
                Case TypeOf entity Is Insert
                    Dim insert = DirectCast(entity, Insert)
                    For Each attribute In insert.Attributes
                        AddText("Atribuut", attribute.Layer.Name, attribute.Position.X, attribute.Position.Y, attribute.Height, attribute.Rotation, Convert.ToString(attribute.Value, CultureInfo.InvariantCulture))
                    Next
                    For Each part In insert.Explode()
                        Add(part, depth + 1)
                    Next
                    Return
                Case TypeOf entity Is Text
                    Dim text = DirectCast(entity, Text)
                    AddText("Tekst", layerName, text.Position.X, text.Position.Y, text.Height, text.Rotation, text.Value)
                    Return
                Case TypeOf entity Is MText
                    Dim text = DirectCast(entity, MText)
                    AddText("Tekst", layerName, text.Position.X, text.Position.Y, text.Height, text.Rotation, text.Value)
                    Return
                Case TypeOf entity Is Dimension
                    Dim dimension = DirectCast(entity, Dimension)
                    Dim measured = dimension.Measurement.ToString("0.###", CultureInfo.InvariantCulture)
                    Dim shown = If(String.IsNullOrWhiteSpace(dimension.UserText), measured, dimension.UserText.Replace("<>", measured))
                    AddText("Mõõt", layerName, dimension.TextReferencePoint.X, dimension.TextReferencePoint.Y, dimension.Style.TextHeight * Math.Max(dimension.Style.DimScaleOverall, 0.000001), 0, shown)
                    Return
                Case TypeOf entity Is Leader, TypeOf entity Is Hatch, TypeOf entity Is netDxf.Entities.Point, TypeOf entity Is Viewport
                    Return
                Case Else
                    Omitted += 1
                    Return
            End Select
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArithmeticException OrElse TypeOf ex Is NullReferenceException
            Omitted += 1
            Return
        End Try
        item.Curves.RemoveAll(Function(c) Not (Double.IsFinite(c.X1) AndAlso Double.IsFinite(c.Y1) AndAlso Double.IsFinite(c.X2) AndAlso Double.IsFinite(c.Y2) AndAlso
                                               Double.IsFinite(c.CX) AndAlso Double.IsFinite(c.CY) AndAlso Double.IsFinite(c.Radius)) OrElse c.Length() <= 0.000000001)
        If item.Curves.Count = 0 Then
            Omitted += 1
        Else
            Entities.Add(item)
        End If
    End Sub

    Private Sub AddText(kind As String, layer As String, x As Double, y As Double, height As Double, angle As Double, value As String)
        Dim plain = LaserReader.PlainText(value)
        If plain = "" OrElse Not Double.IsFinite(x) OrElse Not Double.IsFinite(y) Then Return
        Texts.Add(New SceneText With {.Kind = kind, .Layer = layer, .X = x, .Y = y, .Height = If(Double.IsFinite(height), Math.Abs(height), 0), .Angle = angle, .Value = plain})
    End Sub

    Private Shared Function IsHidden(hidden As ICollection(Of String), layer As String) As Boolean
        Return hidden IsNot Nothing AndAlso hidden.Contains(layer, StringComparer.OrdinalIgnoreCase)
    End Function

    Public Function Visible(Optional hidden As ICollection(Of String) = Nothing) As IEnumerable(Of SceneEntity)
        Return Entities.Where(Function(e) Not IsHidden(hidden, e.Layer))
    End Function

    Public Function VisibleTexts(Optional hidden As ICollection(Of String) = Nothing) As IEnumerable(Of SceneText)
        Return Texts.Where(Function(t) Not IsHidden(hidden, t.Layer))
    End Function

    ''' <summary>Kihid nime järgi: objektide ja tekstide arv, joonte pikkus ja kasutatud joonetüübid.</summary>
    Public Function Layers() As List(Of SceneLayer)
        Dim result As New Dictionary(Of String, SceneLayer)(StringComparer.OrdinalIgnoreCase)
        Dim layerOf = Function(name As String) As SceneLayer
                          Dim found As SceneLayer = Nothing
                          If Not result.TryGetValue(name, found) Then
                              found = New SceneLayer With {.Name = name}
                              result(name) = found
                          End If
                          Return found
                      End Function
        For Each entity In Entities
            Dim layer = layerOf(entity.Layer)
            layer.Objects += 1
            layer.Length += entity.Length()
            If Not layer.Linetypes.Contains(entity.Linetype, StringComparer.OrdinalIgnoreCase) Then layer.Linetypes.Add(entity.Linetype)
        Next
        For Each text In Texts
            layerOf(text.Layer).Texts += 1
        Next
        Return result.Values.OrderBy(Function(l) l.Name, StringComparer.OrdinalIgnoreCase).ToList()
    End Function

    Private Function LoopsFor(hidden As ICollection(Of String)) As List(Of LaserLoop)
        Dim key = If(hidden Is Nothing, "", String.Join(ChrW(1), hidden.Select(Function(n) n.ToUpperInvariant()).OrderBy(Function(n) n, StringComparer.Ordinal)))
        Dim loops As List(Of LaserLoop) = Nothing
        If loopCache.TryGetValue(key, loops) Then Return loops
        loops = LaserLoops.Build(Visible(hidden).SelectMany(Function(e) e.Curves).ToList(), Tolerance)
        LaserLoops.Nest(loops)
        If loopCache.Count > 8 Then loopCache.Clear()
        loopCache(key) = loops
        Return loops
    End Function

    Private Shared Function Depth(item As LaserLoop) As Integer
        Dim count = 0
        Dim parent = item.Parent
        While parent IsNot Nothing AndAlso count < 1000
            count += 1
            parent = parent.Parent
        End While
        Return count
    End Function

    '''<summary>contours = False jätab suletud kontuuride ja pindala arvutuse vahele (tabeli veerg mitme joonise korral).</summary>
    Public Function Summary(Optional hidden As ICollection(Of String) = Nothing, Optional contours As Boolean = True) As SceneSummary
        Dim result As New SceneSummary
        Dim shown = Visible(hidden).ToList()
        result.Objects = shown.Count
        result.Approximate = shown.Any(Function(e) Not e.Exact)
        If shown.Count = 0 Then Return result
        result.MinX = Double.MaxValue : result.MinY = Double.MaxValue : result.MaxX = Double.MinValue : result.MaxY = Double.MinValue
        ' Ahelad: otspunktid liidetakse tolerantsiga; ring on omaette ahel. Kinnine = igas sõlmes täpselt kaks otsa.
        Dim parent As New List(Of Integer), degree As New List(Of Integer), xs As New List(Of Double), ys As New List(Of Double)
        Dim grid As New Dictionary(Of (Long, Long), List(Of Integer))
        Dim nodeAt = Function(x As Double, y As Double) As Integer
                         Dim gx = CLng(Math.Floor(x / Tolerance)), gy = CLng(Math.Floor(y / Tolerance))
                         For ix = gx - 1 To gx + 1
                             For iy = gy - 1 To gy + 1
                                 Dim bucket As List(Of Integer) = Nothing
                                 If Not grid.TryGetValue((ix, iy), bucket) Then Continue For
                                 For Each index In bucket
                                     If Math.Abs(xs(index) - x) <= Tolerance AndAlso Math.Abs(ys(index) - y) <= Tolerance Then Return index
                                 Next
                             Next
                         Next
                         xs.Add(x) : ys.Add(y) : parent.Add(parent.Count) : degree.Add(0)
                         Dim list As List(Of Integer) = Nothing
                         If Not grid.TryGetValue((gx, gy), list) Then
                             list = New List(Of Integer)
                             grid((gx, gy)) = list
                         End If
                         list.Add(xs.Count - 1)
                         Return xs.Count - 1
                     End Function
        Dim root As Func(Of Integer, Integer) = Function(n As Integer)
                                                    While parent(n) <> n
                                                        parent(n) = parent(parent(n))
                                                        n = parent(n)
                                                    End While
                                                    Return n
                                                End Function
        Dim circles = 0
        For Each entity In shown
            For Each curve In entity.Curves
                result.CutLength += curve.Length()
                Dim box = curve.Bounds()
                result.MinX = Math.Min(result.MinX, box.MinX) : result.MinY = Math.Min(result.MinY, box.MinY)
                result.MaxX = Math.Max(result.MaxX, box.MaxX) : result.MaxY = Math.Max(result.MaxY, box.MaxY)
                If curve.Kind = LaserCurveKind.Circle Then
                    circles += 1
                    Continue For
                End If
                Dim a = nodeAt(curve.X1, curve.Y1), b = nodeAt(curve.X2, curve.Y2)
                degree(a) += 1 : degree(b) += 1
                Dim ra = root(a), rb = root(b)
                If ra <> rb Then parent(ra) = rb
            Next
        Next
        Dim open As New HashSet(Of Integer), all As New HashSet(Of Integer)
        For node = 0 To parent.Count - 1
            Dim r = root(node)
            all.Add(r)
            If degree(node) <> 2 Then open.Add(r)
        Next
        result.Chains = all.Count + circles
        result.OpenChains = open.Count
        If Not contours Then Return result
        Dim loops = LoopsFor(hidden)
        result.Contours = loops.Count
        For Each item In loops
            Dim level = Depth(item)
            If level = 0 Then result.OuterArea += item.Area
            result.NetArea += If(level Mod 2 = 0, item.Area, -item.Area)
        Next
        Return result
    End Function

    ''' <summary>Väikseim suletud kontuur, mille sees punkt on; netopindala = pindala miinus otse sees olevad avad.</summary>
    Public Function ContourAt(x As Double, y As Double, Optional hidden As ICollection(Of String) = Nothing) As SceneContour
        Dim found = LoopsFor(hidden).Where(Function(l) l.ContainsPoint(x, y)).OrderBy(Function(l) l.Area).FirstOrDefault()
        If found Is Nothing Then Return Nothing
        Return New SceneContour With {.Outline = found, .Area = found.Area, .Perimeter = found.Perimeter, .Holes = found.Children.Count,
            .NetArea = found.Area - found.Children.Sum(Function(c) c.Area), .HolePerimeter = found.Children.Sum(Function(c) c.Perimeter)}
    End Function

    Private Shared Function ClosestPoint(curve As LaserCurve, x As Double, y As Double) As (X As Double, Y As Double)
        If curve.Kind = LaserCurveKind.Line Then
            Dim dx = curve.X2 - curve.X1, dy = curve.Y2 - curve.Y1
            Dim l2 = dx * dx + dy * dy
            Dim t = If(l2 > 0, Math.Max(0, Math.Min(1, ((x - curve.X1) * dx + (y - curve.Y1) * dy) / l2)), 0)
            Return (curve.X1 + dx * t, curve.Y1 + dy * t)
        End If
        Dim angle = Math.Atan2(y - curve.CY, x - curve.CX)
        Dim onCircle = (curve.CX + curve.Radius * Math.Cos(angle), curve.CY + curve.Radius * Math.Sin(angle))
        If curve.Kind = LaserCurveKind.Circle Then Return onCircle
        Dim a1 = Math.Atan2(curve.Y1 - curve.CY, curve.X1 - curve.CX), sweep = curve.Sweep()
        Dim d = angle - a1
        If sweep > 0 Then
            While d < 0 : d += 2 * Math.PI : End While
            While d > 2 * Math.PI : d -= 2 * Math.PI : End While
        Else
            While d > 0 : d -= 2 * Math.PI : End While
            While d < -2 * Math.PI : d += 2 * Math.PI : End While
        End If
        If Math.Abs(d) <= Math.Abs(sweep) Then Return onCircle
        Return If((x - curve.X1) ^ 2 + (y - curve.Y1) ^ 2 <= (x - curve.X2) ^ 2 + (y - curve.Y2) ^ 2, (curve.X1, curve.Y1), (curve.X2, curve.Y2))
    End Function

    ''' <summary>Haarab punkti lähima otsa, keskpunkti või keskkoha külge (raadius joonise ühikutes); muidu lähim punkt joonel, muidu vaba.</summary>
    Public Function Snap(x As Double, y As Double, radius As Double, Optional hidden As ICollection(Of String) = Nothing) As SceneSnap
        Dim best As New SceneSnap With {.X = x, .Y = y}
        Dim bestDistance = radius, onCurve As SceneSnap = Nothing, curveDistance = radius
        Dim consider = Sub(px As Double, py As Double, kind As String)
                           Dim d = Math.Sqrt((px - x) ^ 2 + (py - y) ^ 2)
                           If d <= bestDistance Then
                               bestDistance = d
                               best = New SceneSnap With {.X = px, .Y = py, .Kind = kind}
                           End If
                       End Sub
        For Each entity In Visible(hidden)
            For Each curve In entity.Curves
                Dim box = curve.Bounds()
                If curve.Kind = LaserCurveKind.Line AndAlso (x < box.MinX - radius OrElse x > box.MaxX + radius OrElse y < box.MinY - radius OrElse y > box.MaxY + radius) Then Continue For
                If curve.Kind <> LaserCurveKind.Circle Then
                    consider(curve.X1, curve.Y1, "ots")
                    consider(curve.X2, curve.Y2, "ots")
                    Dim middle = curve.PointAt(0.5)
                    consider(middle.X, middle.Y, "keskkoht")
                Else
                    For q = 0 To 3
                        consider(curve.CX + curve.Radius * Math.Cos(q * Math.PI / 2), curve.CY + curve.Radius * Math.Sin(q * Math.PI / 2), "kvadrant")
                    Next
                End If
                If curve.Kind <> LaserCurveKind.Line Then consider(curve.CX, curve.CY, "keskpunkt")
                Dim near = ClosestPoint(curve, x, y)
                Dim nd = Math.Sqrt((near.X - x) ^ 2 + (near.Y - y) ^ 2)
                If nd <= curveDistance Then
                    curveDistance = nd
                    onCurve = New SceneSnap With {.X = near.X, .Y = near.Y, .Kind = "joonel"}
                End If
            Next
        Next
        If best.Kind = "vaba" AndAlso onCurve IsNot Nothing Then Return onCurve
        Return best
    End Function

    ''' <summary>Lähim objekt punktile (raadiuse piires) või Nothing.</summary>
    Public Function Pick(x As Double, y As Double, radius As Double, Optional hidden As ICollection(Of String) = Nothing) As ScenePick
        Dim best As ScenePick = Nothing
        For Each entity In Visible(hidden)
            For Each curve In entity.Curves
                Dim d = LaserLoop.CurveDistance(curve, x, y)
                If d <= radius AndAlso (best Is Nothing OrElse d < best.Distance) Then best = New ScenePick With {.Entity = entity, .Curve = curve, .Distance = d}
            Next
        Next
        Return best
    End Function

    ''' <summary>Tekstid, mis sisaldavad otsitavat (suurtähti eristamata; tühikud otsingus ja tekstis ei loe).</summary>
    Public Function FindText(query As String, Optional hidden As ICollection(Of String) = Nothing) As List(Of SceneText)
        Dim needle = Squeeze(query)
        If needle = "" Then Return New List(Of SceneText)
        Return VisibleTexts(hidden).Where(Function(t) Squeeze(t.Value).Contains(needle, StringComparison.OrdinalIgnoreCase)).ToList()
    End Function

    Private Shared Function Squeeze(value As String) As String
        Return If(value, "").Replace(" ", "").Replace(ChrW(160), "").Trim()
    End Function

    Public Shared Function Number(value As Double, Optional decimals As Integer = 2) As String
        Return value.ToString("N" & decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.GetCultureInfo("et-EE"))
    End Function

    ''' <summary>Kahe punkti kaugus tekstina: pikkus, ΔX, ΔY ja nurk.</summary>
    Public Function DescribeDistance(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As String
        Dim dx = x2 - x1, dy = y2 - y1
        Dim angle = Math.Atan2(dy, dx) * 180 / Math.PI
        If angle < 0 Then angle += 360
        Return $"Kaugus {Number(Math.Sqrt(dx * dx + dy * dy))} {Units} · ΔX {Number(Math.Abs(dx))} · ΔY {Number(Math.Abs(dy))} · nurk {Number(angle, 1)}°"
    End Function

    Public Function DescribeContour(contour As SceneContour) As String
        If contour Is Nothing Then Return "Selles kohas ei ole suletud kontuuri."
        Dim text = $"Pindala {Number(contour.Area)} {Units}² · ümbermõõt {Number(contour.Perimeter)} {Units} · mõõt {Number(contour.Outline.Width)} × {Number(contour.Outline.Height)}"
        If contour.Holes > 0 Then text &= $" · avasid {contour.Holes} · netopindala {Number(contour.NetArea)} {Units}² · lõikepikkus koos avadega {Number(contour.Perimeter + contour.HolePerimeter)} {Units}"
        Return text
    End Function

    Public Function DescribePick(hit As ScenePick) As String
        If hit Is Nothing Then Return "Selles kohas ei ole joont."
        Dim curve = hit.Curve
        Dim text As String
        Select Case curve.Kind
            Case LaserCurveKind.Line
                Dim angle = Math.Atan2(curve.Y2 - curve.Y1, curve.X2 - curve.X1) * 180 / Math.PI
                If angle < 0 Then angle += 180
                If angle >= 180 Then angle -= 180
                text = $"Sirge {Number(curve.Length())} {Units} · nurk {Number(angle, 1)}°"
            Case LaserCurveKind.Circle
                text = $"Ring Ø{Number(curve.Radius * 2)} · ümbermõõt {Number(curve.Length())} {Units} · pindala {Number(Math.PI * curve.Radius * curve.Radius)} {Units}²"
            Case Else
                text = $"Kaar R{Number(curve.Radius)} · pikkus {Number(curve.Length())} {Units} · nurk {Number(Math.Abs(curve.Sweep()) * 180 / Math.PI, 1)}°"
        End Select
        If hit.Entity.Curves.Count > 1 Then text &= $" · {hit.Entity.Kind.ToLowerInvariant()} kokku {Number(hit.Entity.Length())} {Units}{If(hit.Entity.Exact, "", " (ligikaudne)")}"
        Return text & $" · kiht {hit.Entity.Layer} · joonetüüp {hit.Entity.Linetype}"
    End Function

    Public Function DescribeSummary(value As SceneSummary) As String
        If value Is Nothing OrElse value.Objects = 0 Then Return "Nähtavaid jooni ei ole."
        Dim text = $"Lõikepikkus {Number(value.CutLength)} {Units}{If(value.Approximate, " (splainid ligikaudu)", "")} · sisselõikeid {value.Chains}"
        If value.OpenChains > 0 Then text &= $" (lahtisi {value.OpenChains})"
        text &= $" · suletud kontuure {value.Contours} · mõõt {Number(value.Width)} × {Number(value.Height)} {Units}"
        If value.Contours > 0 Then text &= $" · netopindala {Number(value.NetArea)} {Units}²"
        Return text
    End Function
End Class
