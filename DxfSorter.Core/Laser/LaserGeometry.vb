Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports ACadSharp
Imports ACadSharp.Entities
Imports ACadSharp.IO
Imports CSMath

Namespace Laser

    ' Laserile ettevalmistus (14.12.2026): kliendi joonis (DWG/DXF, raamiga, mõõtude, tekstide ja vaadetega) → iga lõigatava detaili
    ' puhas kontuur 1:1 millimeetrites. Siin on joonise lugemine lihtsaks geomeetriaks: sirged ja kaared maailmakoordinaatides
    ' (plokid lahti võetud, OCS ja peegeldus arvestatud), tekstid ning mõõdud (geomeetriline pikkus ja joonisel näidatud arv).
    ' Lõikesse ei lähe: mõõdud, viited, tekstid, viirutused, tabelid, pildid, telje-/peidetud/kriipsjooned.

    Public Enum LaserCurveKind
        Line
        Arc
        Circle
    End Enum

    ''' <summary>Sirge või kaar maailmakoordinaatides. Kaar: algus → lõpp vastupäeva (Ccw) või päripäeva ümber keskpunkti.</summary>
    Public Class LaserCurve
        Public Property Kind As LaserCurveKind
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property CX As Double
        Public Property CY As Double
        Public Property Radius As Double
        Public Property Ccw As Boolean = True
        Public Property Layer As String = ""
        ' Pööratud koopia puhul algne kõver (kontuuri osaks olevate joonte tuvastamiseks).
        Public Property Source As LaserCurve

        ' Kaare pöördenurk (radiaanides, märgiga: + vastupäeva).
        Public Function Sweep() As Double
            If Kind = LaserCurveKind.Circle Then Return 2 * Math.PI
            If Kind = LaserCurveKind.Line Then Return 0
            Dim a1 = Math.Atan2(Y1 - CY, X1 - CX), a2 = Math.Atan2(Y2 - CY, X2 - CX)
            Dim d = a2 - a1
            If Ccw Then
                While d <= 0.0000000001 : d += 2 * Math.PI : End While
            Else
                While d >= -0.0000000001 : d -= 2 * Math.PI : End While
            End If
            Return d
        End Function

        Public Function Length() As Double
            Select Case Kind
                Case LaserCurveKind.Line : Return Math.Sqrt((X2 - X1) ^ 2 + (Y2 - Y1) ^ 2)
                Case LaserCurveKind.Circle : Return 2 * Math.PI * Radius
                Case Else : Return Math.Abs(Sweep()) * Radius
            End Select
        End Function

        ' Punkt osa t (0…1) peal.
        Public Function PointAt(t As Double) As (X As Double, Y As Double)
            Select Case Kind
                Case LaserCurveKind.Line
                    Return (X1 + (X2 - X1) * t, Y1 + (Y2 - Y1) * t)
                Case LaserCurveKind.Circle
                    Return (CX + Radius * Math.Cos(2 * Math.PI * t), CY + Radius * Math.Sin(2 * Math.PI * t))
                Case Else
                    Dim a = Math.Atan2(Y1 - CY, X1 - CX) + Sweep() * t
                    Return (CX + Radius * Math.Cos(a), CY + Radius * Math.Sin(a))
            End Select
        End Function

        ' Suund punktis (ühikvektor) liikudes algusest lõppu.
        Public Function Direction(atStart As Boolean) As (X As Double, Y As Double)
            If Kind = LaserCurveKind.Line Then
                Dim l = Math.Max(Length(), 0.000000001)
                Return ((X2 - X1) / l, (Y2 - Y1) / l)
            End If
            Dim px = If(atStart, X1, X2), py = If(atStart, Y1, Y2)
            Dim rx = px - CX, ry = py - CY
            Dim r = Math.Max(Math.Sqrt(rx * rx + ry * ry), 0.000000001)
            Return If(Ccw, (-ry / r, rx / r), (ry / r, -rx / r))
        End Function

        ' Täpne ümbris (kaare äärmised punktid teljesuundades).
        Public Function Bounds() As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
            If Kind = LaserCurveKind.Circle Then Return (CX - Radius, CY - Radius, CX + Radius, CY + Radius)
            Dim minX = Math.Min(X1, X2), maxX = Math.Max(X1, X2), minY = Math.Min(Y1, Y2), maxY = Math.Max(Y1, Y2)
            If Kind = LaserCurveKind.Arc Then
                Dim a1 = Math.Atan2(Y1 - CY, X1 - CX), sweep = Me.Sweep()
                For q = 0 To 3
                    Dim angle = q * Math.PI / 2
                    Dim d = angle - a1
                    If sweep > 0 Then
                        While d < 0 : d += 2 * Math.PI : End While
                        While d >= 2 * Math.PI : d -= 2 * Math.PI : End While
                    Else
                        While d > 0 : d -= 2 * Math.PI : End While
                        While d <= -2 * Math.PI : d += 2 * Math.PI : End While
                    End If
                    If Math.Abs(d) <= Math.Abs(sweep) Then
                        Dim px = CX + Radius * Math.Cos(angle), py = CY + Radius * Math.Sin(angle)
                        minX = Math.Min(minX, px) : maxX = Math.Max(maxX, px) : minY = Math.Min(minY, py) : maxY = Math.Max(maxY, py)
                    End If
                Next
            End If
            Return (minX, minY, maxX, maxY)
        End Function

        Public Function Reversed() As LaserCurve
            Return New LaserCurve With {.Kind = Kind, .X1 = X2, .Y1 = Y2, .X2 = X1, .Y2 = Y1, .CX = CX, .CY = CY, .Radius = Radius, .Ccw = Not Ccw, .Layer = Layer, .Source = If(Source, Me)}
        End Function

        Public Function Scaled(factor As Double, ox As Double, oy As Double) As LaserCurve
            Return New LaserCurve With {.Kind = Kind, .X1 = (X1 - ox) * factor, .Y1 = (Y1 - oy) * factor, .X2 = (X2 - ox) * factor, .Y2 = (Y2 - oy) * factor,
                .CX = (CX - ox) * factor, .CY = (CY - oy) * factor, .Radius = Radius * factor, .Ccw = Ccw, .Layer = Layer}
        End Function

        ' Kaar kolmest punktist (algus, keskkoht, lõpp); Nothing, kui punktid on ühel sirgel.
        Public Shared Function ArcThrough(ax As Double, ay As Double, mx As Double, my As Double, bx As Double, by As Double) As LaserCurve
            Dim d = 2 * (ax * (my - by) + mx * (by - ay) + bx * (ay - my))
            If Math.Abs(d) < 0.000000000001 Then Return Nothing
            Dim a2 = ax * ax + ay * ay, m2 = mx * mx + my * my, b2 = bx * bx + by * by
            Dim cx = (a2 * (my - by) + m2 * (by - ay) + b2 * (ay - my)) / d
            Dim cy = (a2 * (bx - mx) + m2 * (ax - bx) + b2 * (mx - ax)) / d
            Dim r = Math.Sqrt((ax - cx) ^ 2 + (ay - cy) ^ 2)
            ' Vastupäeva, kui algus → keskkoht → lõpp pöörab vasakule (risttoode > 0).
            Dim cross = (mx - ax) * (by - ay) - (my - ay) * (bx - ax)
            Return New LaserCurve With {.Kind = LaserCurveKind.Arc, .X1 = ax, .Y1 = ay, .X2 = bx, .Y2 = by, .CX = cx, .CY = cy, .Radius = r, .Ccw = cross > 0}
        End Function
    End Class

    Public Class LaserText
        ' Sisestuspunkt.
        Public Property X As Double
        Public Property Y As Double
        ' Hinnanguline keskpunkt (joondus ja märkide arv), suund radiaanides ja kõrgus maailmakoordinaatides.
        Public Property CenterX As Double
        Public Property CenterY As Double
        Public Property Angle As Double
        Public Property Text As String = ""
        Public Property Height As Double
    End Class

    ''' <summary>Mõõt: geomeetriline pikkus (joonise ühikutes) ja joonisel näidatud arv. Ratio = näidatud / geomeetriline = mõõtkava tegur.</summary>
    Public Class LaserDimension
        Public Property Kind As String = ""
        Public Property Measured As Double
        Public Property Shown As Double?
        Public Property Points As New List(Of (X As Double, Y As Double))
        Public Property Text As String = ""

        Public ReadOnly Property Ratio As Double?
            Get
                If Not Shown.HasValue OrElse Not (Measured > 0.000001) OrElse Not (Shown.Value > 0) Then Return Nothing
                Return Shown.Value / Measured
            End Get
        End Property
    End Class

    ''' <summary>Üks joonise ruum (mudeliruum või paberiruumi paigutus) lihtsa geomeetriana.</summary>
    Public Class LaserSheet
        Public Property Name As String = ""
        Public ReadOnly Property Curves As New List(Of LaserCurve)
        Public ReadOnly Property Texts As New List(Of LaserText)
        Public ReadOnly Property Dimensions As New List(Of LaserDimension)
        ' Kõrvale jäetud objektid liigi kaupa (mõõdud, viited, viirutused, abijooned …).
        Public ReadOnly Property Skipped As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        ' Telje-/kriipsjoontega sirged (lõikesse ei lähe): lahtilaotuse paindejoonte otsimiseks.
        Public ReadOnly Property AuxLines As New List(Of LaserCurve)
        ' Viitejooned (LEADER): märke (DOWN 90° R6) ja selle noole ots, kui märge on detailist eemal.
        Public ReadOnly Property Leaders As New List(Of List(Of (X As Double, Y As Double)))
        ' Kõrgusega (Z) erinevad objektid: 3D-vaade või mudel, mitte tasapinnaline joonis.
        Public Property NonPlanar As Integer
        Public Property Units As String = ""
    End Class

    Public Module LaserReader
        ' Telje-, peidetud ja kriipsjooned ei ole lõikejooned (sümmeetriateljed, varjatud servad, painde jooned).
        Private ReadOnly SkippedLineTypes As String() = {"CENTER", "HIDDEN", "PHANTOM", "DASH", "DOT", "DIVIDE", "BORDER", "ACAD_ISO02", "ACAD_ISO03", "ACAD_ISO04",
            "ACAD_ISO05", "ACAD_ISO06", "ACAD_ISO07", "ACAD_ISO08", "ACAD_ISO09", "ACAD_ISO10", "ACAD_ISO11", "ACAD_ISO12", "ACAD_ISO13", "ACAD_ISO14", "ACAD_ISO15", "SW_", "MITTE", "KESK", "CHAIN"}
        Private Const MaxDepth As Integer = 12

        Private Function Identity() As Transform
            Return New Transform(Matrix4.Identity)
        End Function

        ''' <summary>Loeb DWG või DXF faili. DXF läbib enne DxfStructureCheck-i (sama sisendkontroll nagu mujal).
        ''' Mudeliruum ja iga paberiruumi paigutus eraldi lehena (paigutused ainult siis, kui seal on geomeetriat).</summary>
        Public Function Read(path As String, Optional notes As List(Of String) = Nothing) As List(Of LaserSheet)
            If notes Is Nothing Then notes = New List(Of String)
            ' Olemasolevad lugejad: DWG puhastaja lugejaga (teated kogutakse, ei lükka tagasi), DXF sama teega mis viidetega joonis
            ' (binaarne DXF, struktuurikontroll, OLE-objekt eemaldatud).
            Dim document = LeaderPlateDrawing.LoadDocument(path, notes)
            Dim sheets As New List(Of LaserSheet)
            Dim units = document.Header.InsUnits.ToString()
            Dim model As New LaserSheet With {.Name = "Model", .Units = units}
            For Each entity In document.Entities
                Collect(model, entity, Identity(), 0)
            Next
            sheets.Add(model)
            For Each layout In document.Layouts
                If layout.Name.Equals("Model", StringComparison.OrdinalIgnoreCase) OrElse layout.AssociatedBlock Is Nothing Then Continue For
                Dim sheet As New LaserSheet With {.Name = layout.Name, .Units = units}
                For Each entity In layout.AssociatedBlock.Entities
                    If TypeOf entity Is Viewport Then Continue For
                    Collect(sheet, entity, Identity(), 0)
                Next
                If sheet.Curves.Count > 0 Then sheets.Add(sheet)
            Next
            Return sheets
        End Function

        ''' <summary>Skipped-võti: väljalülitatud / külmutatud kihi ja nähtamatud objektid (1.13.32; varem jäid lugemata ilma arvuta).</summary>
        Friend Const HiddenKind As String = "peidetud kiht/objekt"
        Friend Const SymbolKind As String = "sümbol (SolidWorksi plokk)"

        ' Defpoints-kiht (mõõtude abipunktid) ei ole peidetud geomeetria ja seda ei loeta.
        Private Sub SkipHidden(sheet As LaserSheet, entity As ACadSharp.Entities.Entity)
            If entity.Layer IsNot Nothing AndAlso entity.Layer.Name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase) AndAlso Not entity.IsInvisible Then Return
            Skip(sheet, HiddenKind)
        End Sub

        Private Sub Skip(sheet As LaserSheet, kind As String)
            sheet.Skipped(kind) = If(sheet.Skipped.ContainsKey(kind), sheet.Skipped(kind), 0) + 1
        End Sub

        Private Function LineTypeName(entity As ACadSharp.Entities.Entity) As String
            Try
                Dim active = entity.GetActiveLineType()
                Return If(active?.Name, "")
            Catch ex As Exception When TypeOf ex Is NullReferenceException OrElse TypeOf ex Is InvalidOperationException
                Return If(entity.LineType?.Name, "")
            End Try
        End Function

        ' Kihid, mis ei ole lõikejooned (Inventori/SolidWorksi ISO kihid, oma BEND-kiht): painde-/keskjooned, peidetud servad, sümbolid, mõõdud,
        ' detailvaate ring (Detail Boundary) ja murdejoon (Break Line).
        Private ReadOnly NonCutLayer As New System.Text.RegularExpressions.Regex("(?i)(bend|center|centre|hidden|symbol|dimension|annotation|hatch|painde|kesk|mõõt|detail\s*boundary|break\s*line|katkestus)", System.Text.RegularExpressions.RegexOptions.CultureInvariant)

        Private Function IsCutLineType(entity As ACadSharp.Entities.Entity) As Boolean
            If entity.Layer IsNot Nothing AndAlso NonCutLayer.IsMatch(entity.Layer.Name) Then Return False
            Dim name = LineTypeName(entity).ToUpperInvariant()
            If name = "" OrElse name = "CONTINUOUS" OrElse name = "BYLAYER" OrElse name = "BYBLOCK" Then Return True
            Return Not SkippedLineTypes.Any(Function(prefix) name.StartsWith(prefix, StringComparison.Ordinal) OrElse name.Contains(prefix))
        End Function

        Private Function Hidden(entity As ACadSharp.Entities.Entity) As Boolean
            If entity.IsInvisible Then Return True
            Dim layer = entity.Layer
            If layer Is Nothing Then Return False
            If Not layer.IsOn OrElse layer.Flags.HasFlag(Tables.LayerFlags.Frozen) Then Return True
            Return layer.Name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase)
        End Function

        ' OCS → WCS (suvalise telje algoritm, DXF-i spetsifikatsioon).
        Private Function OcsToWcs(p As XYZ, normal As XYZ) As XYZ
            Dim length = Math.Sqrt(normal.X * normal.X + normal.Y * normal.Y + normal.Z * normal.Z)
            If length < 0.000000001 Then Return p
            Dim nz As New XYZ(normal.X / length, normal.Y / length, normal.Z / length)
            If Math.Abs(nz.X - 0) < 0.000000001 AndAlso Math.Abs(nz.Y) < 0.000000001 AndAlso nz.Z > 0 Then Return p
            Dim ax As XYZ
            If Math.Abs(nz.X) < 1.0 / 64 AndAlso Math.Abs(nz.Y) < 1.0 / 64 Then
                ax = Cross(New XYZ(0, 1, 0), nz)
            Else
                ax = Cross(New XYZ(0, 0, 1), nz)
            End If
            ax = Normalize(ax)
            Dim ay = Normalize(Cross(nz, ax))
            Return New XYZ(p.X * ax.X + p.Y * ay.X + p.Z * nz.X, p.X * ax.Y + p.Y * ay.Y + p.Z * nz.Y, p.X * ax.Z + p.Y * ay.Z + p.Z * nz.Z)
        End Function

        Private Function Cross(a As XYZ, b As XYZ) As XYZ
            Return New XYZ(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X)
        End Function

        Private Function Normalize(a As XYZ) As XYZ
            Dim l = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z)
            Return If(l < 0.000000001, a, New XYZ(a.X / l, a.Y / l, a.Z / l))
        End Function

        Private Sub AddLine(sheet As LaserSheet, a As XYZ, b As XYZ, t As Transform, layer As String)
            Dim p = t.ApplyTransform(a), q = t.ApplyTransform(b)
            If Math.Abs(p.Z - q.Z) > 0.01 Then sheet.NonPlanar += 1
            If Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) < 0.000001 Then Return
            sheet.Curves.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = p.X, .Y1 = p.Y, .X2 = q.X, .Y2 = q.Y, .Layer = layer})
        End Sub

        ' Kaar OCS-is (keskpunkt, raadius, nurgad vastupäeva) → kolm punkti → maailmakoordinaatides kaar (peegeldus ja pööre õigesti).
        Private Sub AddArc(sheet As LaserSheet, center As XYZ, radius As Double, startAngle As Double, endAngle As Double, normal As XYZ, t As Transform, layer As String)
            Dim sweep = endAngle - startAngle
            While sweep <= 0 : sweep += 2 * Math.PI : End While
            If sweep > 2 * Math.PI - 0.0000001 Then
                AddCircle(sheet, center, radius, normal, t, layer)
                Return
            End If
            Dim pointAt = Function(angle As Double) t.ApplyTransform(OcsToWcs(New XYZ(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle), center.Z), normal))
            Dim a = pointAt(startAngle), m = pointAt(startAngle + sweep / 2), b = pointAt(startAngle + sweep)
            Dim arc = LaserCurve.ArcThrough(a.X, a.Y, m.X, m.Y, b.X, b.Y)
            If arc Is Nothing Then
                AddLine(sheet, a, b, Identity(), layer)
                Return
            End If
            ' Mitteühtlane mastaap (ellips): kaar sirglõikudeks.
            Dim q = pointAt(startAngle + sweep / 4)
            Dim check = Math.Sqrt((q.X - arc.CX) ^ 2 + (q.Y - arc.CY) ^ 2)
            If Math.Abs(check - arc.Radius) > Math.Max(0.001, arc.Radius * 0.0005) Then
                Dim steps = Math.Max(8, CInt(Math.Ceiling(sweep / 0.05)))
                Dim previous = a
                For i = 1 To steps
                    Dim nextPoint = pointAt(startAngle + sweep * i / steps)
                    AddLine(sheet, previous, nextPoint, Identity(), layer)
                    previous = nextPoint
                Next
                Return
            End If
            arc.Layer = layer
            sheet.Curves.Add(arc)
        End Sub

        Private Sub AddCircle(sheet As LaserSheet, center As XYZ, radius As Double, normal As XYZ, t As Transform, layer As String)
            Dim pointAt = Function(angle As Double) t.ApplyTransform(OcsToWcs(New XYZ(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle), center.Z), normal))
            Dim a = pointAt(0), b = pointAt(2 * Math.PI / 3), c = pointAt(4 * Math.PI / 3)
            Dim arc = LaserCurve.ArcThrough(a.X, a.Y, b.X, b.Y, c.X, c.Y)
            If arc Is Nothing OrElse Not (arc.Radius > 0.000001) Then Return
            Dim d = pointAt(Math.PI / 3)
            If Math.Abs(Math.Sqrt((d.X - arc.CX) ^ 2 + (d.Y - arc.CY) ^ 2) - arc.Radius) > Math.Max(0.001, arc.Radius * 0.0005) Then
                ' Ellipsiks venitatud ring: sirglõikudeks.
                Dim previous = a
                For i = 1 To 96
                    Dim nextPoint = pointAt(2 * Math.PI * i / 96)
                    AddLine(sheet, previous, nextPoint, Identity(), layer)
                    previous = nextPoint
                Next
                Return
            End If
            sheet.Curves.Add(New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = arc.CX, .CY = arc.CY, .Radius = arc.Radius, .X1 = arc.CX + arc.Radius, .Y1 = arc.CY,
                .X2 = arc.CX + arc.Radius, .Y2 = arc.CY, .Layer = layer})
        End Sub

        Private Sub AddPolyline(sheet As LaserSheet, points As List(Of (P As XYZ, Bulge As Double)), closed As Boolean, normal As XYZ, t As Transform, layer As String)
            Dim count = If(closed, points.Count, points.Count - 1)
            For i = 0 To count - 1
                Dim a = points(i), b = points((i + 1) Mod points.Count)
                If Math.Abs(a.Bulge) < 0.000000001 Then
                    AddLine(sheet, OcsToWcs(a.P, normal), OcsToWcs(b.P, normal), t, layer)
                    Continue For
                End If
                Dim chord = Math.Sqrt((b.P.X - a.P.X) ^ 2 + (b.P.Y - a.P.Y) ^ 2)
                If chord < 0.000000001 Then Continue For
                Dim sweep = 4 * Math.Atan(a.Bulge)
                Dim radius = chord / (2 * Math.Abs(Math.Sin(sweep / 2)))
                Dim mx = (a.P.X + b.P.X) / 2, my = (a.P.Y + b.P.Y) / 2
                ' Keskkoha kõrgus kõõlust: sagitta = bulge · kõõl / 2, kõõlust vasakul, kui bulge > 0.
                Dim nx = -(b.P.Y - a.P.Y) / chord, ny = (b.P.X - a.P.X) / chord
                Dim sagitta = a.Bulge * chord / 2
                Dim mid As New XYZ(mx - nx * sagitta, my - ny * sagitta, a.P.Z)
                Dim p1 = t.ApplyTransform(OcsToWcs(a.P, normal)), pm = t.ApplyTransform(OcsToWcs(mid, normal)), p2 = t.ApplyTransform(OcsToWcs(b.P, normal))
                Dim arc = LaserCurve.ArcThrough(p1.X, p1.Y, pm.X, pm.Y, p2.X, p2.Y)
                If arc Is Nothing Then
                    AddLine(sheet, p1, p2, Identity(), layer)
                Else
                    arc.Layer = layer
                    sheet.Curves.Add(arc)
                End If
            Next
        End Sub

        ' Splaini punktid ühel ringjoonel (kõrvalekalle alla 0,01 ühiku): üks kaar. True, kui lisati.
        Private Function AddSplineArc(sheet As LaserSheet, vertices As List(Of XYZ), t As Transform, layer As String) As Boolean
            If vertices.Count < 5 Then Return False
            Dim points = vertices.Select(Function(v) t.ApplyTransform(v)).ToList()
            If points.Any(Function(p) Math.Abs(p.Z - points(0).Z) > 0.01) Then Return False
            Dim a = points(0), m = points(points.Count \ 2), b = points(points.Count - 1)
            If Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 0.000001 Then Return False
            Dim arc = LaserCurve.ArcThrough(a.X, a.Y, m.X, m.Y, b.X, b.Y)
            If arc Is Nothing OrElse arc.Radius > 100000 Then Return False
            Dim limit = Math.Max(0.002, Math.Min(0.01, arc.Radius * 0.0005))
            If points.Any(Function(p) Math.Abs(Math.Sqrt((p.X - arc.CX) ^ 2 + (p.Y - arc.CY) ^ 2) - arc.Radius) > limit) Then Return False
            ' Punktid peavad olema kaare enda peal (mitte täiendkaarel).
            Dim sweep = arc.Sweep()
            Dim a1 = Math.Atan2(a.Y - arc.CY, a.X - arc.CX)
            For Each p In points
                Dim d = Math.Atan2(p.Y - arc.CY, p.X - arc.CX) - a1
                If sweep > 0 Then
                    While d < -0.000001 : d += 2 * Math.PI : End While
                    If d > sweep + 0.001 Then Return False
                Else
                    While d > 0.000001 : d -= 2 * Math.PI : End While
                    If d < sweep - 0.001 Then Return False
                End If
            Next
            arc.Layer = layer
            sheet.Curves.Add(arc)
            Return True
        End Function

        Private Sub AddPoints(sheet As LaserSheet, points As IEnumerable(Of XYZ), closed As Boolean, t As Transform, layer As String)
            Dim list = points.ToList()
            If list.Count < 2 Then Return
            For i = 0 To list.Count - 2
                AddLine(sheet, list(i), list(i + 1), t, layer)
            Next
            If closed Then AddLine(sheet, list(list.Count - 1), list(0), t, layer)
        End Sub

        Private Sub Collect(sheet As LaserSheet, entity As ACadSharp.Entities.Entity, t As Transform, depth As Integer)
            If entity Is Nothing Then Return
            Dim layerName = If(entity.Layer?.Name, "")
            Select Case True
                Case TypeOf entity Is Insert
                    Dim insert = DirectCast(entity, Insert)
                    If Hidden(entity) Then SkipHidden(sheet, entity) : Return
                    ' 1.13.32: liiga sügav plokk loetakse kokku (varem jäi vaikselt välja).
                    If depth >= MaxDepth Then Skip(sheet, "liiga sügav plokk") : Return
                    If insert.Block Is Nothing Then Return
                    Dim inner = New Transform(t.Matrix * insert.GetTransform().Matrix)
                    ' 1.13.35 (kasutaja 21.12.2026): SolidWorksi märkuste plokk (SW_CENTERMARKSYMBOL, SW_SFSYMBOL, SW_NOTE …) ei ole
                    ' lõikegeomeetria. Teljeristi kriipsud ulatusid detaili servani ja lõhkusid väliskontuuri, nii et detailiks jäid ainult avad.
                    ' Tekstid loetakse (paksus, materjal), jooned ja kaared jäävad kõrvale ja on kokku loetud.
                    If insert.Block.Name IsNot Nothing AndAlso insert.Block.Name.StartsWith("SW_", StringComparison.OrdinalIgnoreCase) Then
                        Skip(sheet, SymbolKind)
                        For Each child In insert.Block.Entities
                            If TypeOf child Is TextEntity OrElse TypeOf child Is MText OrElse TypeOf child Is Insert Then Collect(sheet, child, inner, depth + 1)
                        Next
                        Return
                    End If
                    For Each child In insert.Block.Entities
                        Collect(sheet, child, inner, depth + 1)
                    Next
                    Return
                Case TypeOf entity Is Dimension
                    AddDimension(sheet, DirectCast(entity, Dimension), t)
                    Return
                Case TypeOf entity Is TextEntity OrElse TypeOf entity Is MText
                    AddText(sheet, entity, t)
                    Return
            End Select
            If Hidden(entity) Then SkipHidden(sheet, entity) : Return
            If TypeOf entity Is Leader Then
                Dim arrow = DirectCast(entity, Leader)
                Dim tips = arrow.Vertices.Select(Function(v) t.ApplyTransform(v)).Select(Function(q) (X:=q.X, Y:=q.Y)).ToList()
                If tips.Count >= 2 Then sheet.Leaders.Add(tips)
                Skip(sheet, entity.ObjectName)
                Return
            End If
            If Not IsCutLineType(entity) Then
                Skip(sheet, "abijoon (" & LineTypeName(entity) & ")")
                ' Paindejoon on tavaliselt kriips-/punktiirjoon: sirged jäetakse alles (ainult otsimiseks).
                If TypeOf entity Is Line Then
                    Dim line = DirectCast(entity, Line)
                    Dim p = t.ApplyTransform(line.StartPoint), q = t.ApplyTransform(line.EndPoint)
                    If Math.Abs(p.X - q.X) + Math.Abs(p.Y - q.Y) > 0.000001 Then sheet.AuxLines.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = p.X, .Y1 = p.Y, .X2 = q.X, .Y2 = q.Y, .Layer = layerName})
                ElseIf TypeOf entity Is LwPolyline Then
                    Dim poly = DirectCast(entity, LwPolyline)
                    Dim vertices = poly.Vertices.ToList()
                    For i = 0 To vertices.Count - 2
                        If Math.Abs(vertices(i).Bulge) > 0.000000001 Then Continue For
                        Dim p = t.ApplyTransform(OcsToWcs(New XYZ(vertices(i).Location.X, vertices(i).Location.Y, poly.Elevation), poly.Normal))
                        Dim q = t.ApplyTransform(OcsToWcs(New XYZ(vertices(i + 1).Location.X, vertices(i + 1).Location.Y, poly.Elevation), poly.Normal))
                        sheet.AuxLines.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = p.X, .Y1 = p.Y, .X2 = q.X, .Y2 = q.Y, .Layer = layerName})
                    Next
                End If
                Return
            End If
            Select Case True
                Case TypeOf entity Is Line
                    Dim line = DirectCast(entity, Line)
                    AddLine(sheet, line.StartPoint, line.EndPoint, t, layerName)
                Case TypeOf entity Is Arc
                    Dim arc = DirectCast(entity, Arc)
                    AddArc(sheet, arc.Center, arc.Radius, arc.StartAngle, arc.EndAngle, arc.Normal, t, layerName)
                Case TypeOf entity Is Circle
                    Dim circle = DirectCast(entity, Circle)
                    AddCircle(sheet, circle.Center, circle.Radius, circle.Normal, t, layerName)
                Case TypeOf entity Is LwPolyline
                    Dim poly = DirectCast(entity, LwPolyline)
                    Dim points = poly.Vertices.Select(Function(v) (New XYZ(v.Location.X, v.Location.Y, poly.Elevation), v.Bulge)).ToList()
                    If points.Count >= 2 Then AddPolyline(sheet, points, poly.IsClosed, poly.Normal, t, layerName)
                Case TypeOf entity Is Polyline2D
                    Dim poly = DirectCast(entity, Polyline2D)
                    Dim points = poly.Vertices.Select(Function(v) (v.Location, v.Bulge)).ToList()
                    If points.Count >= 2 Then AddPolyline(sheet, points, poly.IsClosed, poly.Normal, t, layerName)
                Case TypeOf entity Is Polyline3D
                    Dim poly = DirectCast(entity, Polyline3D)
                    AddPoints(sheet, poly.Vertices.Select(Function(v) v.Location), poly.IsClosed, t, layerName)
                Case TypeOf entity Is Spline
                    Dim spline = DirectCast(entity, Spline)
                    Dim vertices As List(Of XYZ) = Nothing
                    If spline.TryPolygonalVertexes(256, vertices) AndAlso vertices IsNot Nothing Then
                        ' Kaarekujuline splain (CAD-i eksport) kaareks: puhtam lõikefail ja sama kontuur mis Painutuse lugejal.
                        If Not AddSplineArc(sheet, vertices, t, layerName) Then AddPoints(sheet, vertices, False, t, layerName)
                    Else
                        Skip(sheet, "SPLINE (ei saanud lugeda)")
                    End If
                Case TypeOf entity Is Ellipse
                    Dim ellipse = DirectCast(entity, Ellipse)
                    Dim vertices = ellipse.PolygonalVertexes(256)
                    AddPoints(sheet, vertices, False, t, layerName)
                Case TypeOf entity Is Hatch OrElse TypeOf entity Is Solid OrElse TypeOf entity Is Leader OrElse TypeOf entity Is MultiLeader OrElse
                     TypeOf entity Is Tolerance OrElse TypeOf entity Is ACadSharp.Entities.Point
                    Skip(sheet, entity.ObjectName)
                Case Else
                    Skip(sheet, entity.ObjectName)
            End Select
        End Sub

        Private Sub AddText(sheet As LaserSheet, entity As ACadSharp.Entities.Entity, t As Transform)
            Dim value As String, anchor As XYZ, height As Double, rotation As Double, normal As XYZ
            ' Keskpunkti nihe ankrust (teksti enda teljestikus, kõrguse ja laiuse murdosades).
            Dim fx As Double, fy As Double
            If TypeOf entity Is MText Then
                Dim m = DirectCast(entity, MText)
                value = m.Value : anchor = m.InsertPoint : height = m.Height : rotation = m.Rotation : normal = m.Normal
                Dim attach = m.AttachmentPoint.ToString()
                fx = If(attach.EndsWith("Left", StringComparison.Ordinal), 0.5, If(attach.EndsWith("Right", StringComparison.Ordinal), -0.5, 0))
                fy = If(attach.StartsWith("Top", StringComparison.Ordinal), -0.5, If(attach.StartsWith("Bottom", StringComparison.Ordinal), 0.5, 0))
            Else
                Dim tx = DirectCast(entity, TextEntity)
                value = tx.Value : height = tx.Height : rotation = tx.Rotation : normal = tx.Normal
                Dim aligned = tx.HorizontalAlignment <> TextHorizontalAlignment.Left OrElse tx.VerticalAlignment <> TextVerticalAlignmentType.Baseline
                anchor = If(aligned, tx.AlignmentPoint, tx.InsertPoint)
                Select Case tx.HorizontalAlignment
                    Case TextHorizontalAlignment.Center, TextHorizontalAlignment.Middle : fx = 0
                    Case TextHorizontalAlignment.Right : fx = -0.5
                    Case Else : fx = 0.5
                End Select
                Select Case tx.VerticalAlignment
                    Case TextVerticalAlignmentType.Middle : fy = 0
                    Case TextVerticalAlignmentType.Top : fy = -0.5
                    Case Else : fy = 0.5
                End Select
                If tx.HorizontalAlignment = TextHorizontalAlignment.Middle Then fy = 0
                If tx.HorizontalAlignment = TextHorizontalAlignment.Aligned OrElse tx.HorizontalAlignment = TextHorizontalAlignment.Fit Then
                    ' Joondatud: tekst sisestus- ja joonduspunkti vahel.
                    anchor = New XYZ((tx.InsertPoint.X + tx.AlignmentPoint.X) / 2, (tx.InsertPoint.Y + tx.AlignmentPoint.Y) / 2, tx.InsertPoint.Z)
                    fx = 0 : fy = 0.5
                End If
            End If
            Dim plain = PlainText(value)
            Dim width = Math.Max(1, plain.Length) * height * 0.7
            Dim cos = Math.Cos(rotation), sin = Math.Sin(rotation)
            Dim local As New XYZ(anchor.X + fx * width * cos - fy * height * sin, anchor.Y + fx * width * sin + fy * height * cos, anchor.Z)
            Dim direction As New XYZ(anchor.X + cos, anchor.Y + sin, anchor.Z)
            Dim up As New XYZ(anchor.X - sin * height, anchor.Y + cos * height, anchor.Z)
            Dim p = t.ApplyTransform(OcsToWcs(anchor, normal)), c = t.ApplyTransform(OcsToWcs(local, normal))
            Dim d = t.ApplyTransform(OcsToWcs(direction, normal)), u = t.ApplyTransform(OcsToWcs(up, normal))
            sheet.Texts.Add(New LaserText With {.X = p.X, .Y = p.Y, .CenterX = c.X, .CenterY = c.Y, .Angle = Math.Atan2(d.Y - p.Y, d.X - p.X),
                .Height = Math.Sqrt((u.X - p.X) ^ 2 + (u.Y - p.Y) ^ 2), .Text = plain})
        End Sub

        ''' <summary>MTEXT-i vormingukoodid välja (\f…;, \H…;, \C…;, {}, \P → tühik, %%c → Ø, %%d → °, %%p → ±).</summary>
        Public Function PlainText(value As String) As String
            If String.IsNullOrEmpty(value) Then Return ""
            Dim s = value.Replace("\P", " ").Replace("\~", " ")
            s = Regex.Replace(s, "\\[ACcFfHhLlOoQqTtWwKkpS][^;\\]*;", "")
            s = Regex.Replace(s, "\\[LlOoKk]", "")
            s = s.Replace("{", "").Replace("}", "")
            s = Regex.Replace(s, "%%[cC]", "Ø").Replace("%%d", "°").Replace("%%D", "°").Replace("%%p", "±").Replace("%%P", "±")
            s = Regex.Replace(s, "\\U\+([0-9A-Fa-f]{4})", Function(m) ChrW(Convert.ToInt32(m.Groups(1).Value, 16)).ToString())
            Return Regex.Replace(s, "\s+", " ").Trim()
        End Function

        Private Sub AddDimension(sheet As LaserSheet, dimension As Dimension, t As Transform)
            Skip(sheet, "mõõt")
            Dim item As New LaserDimension With {.Kind = dimension.ObjectName, .Text = If(dimension.Text, "")}
            Dim measured As Double
            Dim points As New List(Of XYZ)
            Select Case True
                Case TypeOf dimension Is DimensionAligned
                    Dim aligned = DirectCast(dimension, DimensionAligned)
                    points.Add(aligned.FirstPoint) : points.Add(aligned.SecondPoint)
                    measured = aligned.Measurement
                Case TypeOf dimension Is DimensionRadius
                    Dim radius = DirectCast(dimension, DimensionRadius)
                    points.Add(radius.DefinitionPoint) : points.Add(radius.AngleVertex)
                    measured = radius.Measurement
                Case TypeOf dimension Is DimensionDiameter
                    Dim diameter = DirectCast(dimension, DimensionDiameter)
                    points.Add(diameter.DefinitionPoint) : points.Add(diameter.AngleVertex)
                    measured = diameter.Measurement
                Case Else
                    ' Nurgamõõt ja ordinaat ei näita mõõtkava.
                    Return
            End Select
            ' Ploki mastaap (vaade on plokis): geomeetriline pikkus maailmakoordinaatides.
            Dim mapped = points.Select(Function(p) t.ApplyTransform(p)).ToList()
            If mapped.Count = 2 AndAlso TypeOf dimension Is DimensionAligned Then
                Dim raw = Math.Sqrt((points(1).X - points(0).X) ^ 2 + (points(1).Y - points(0).Y) ^ 2)
                Dim world = Math.Sqrt((mapped(1).X - mapped(0).X) ^ 2 + (mapped(1).Y - mapped(0).Y) ^ 2)
                If raw > 0.000001 Then measured *= world / raw
            ElseIf mapped.Count = 2 Then
                Dim raw = Math.Sqrt((points(1).X - points(0).X) ^ 2 + (points(1).Y - points(0).Y) ^ 2)
                Dim world = Math.Sqrt((mapped(1).X - mapped(0).X) ^ 2 + (mapped(1).Y - mapped(0).Y) ^ 2)
                If raw > 0.000001 Then measured *= world / raw
            End If
            item.Measured = measured
            item.Points.AddRange(mapped.Select(Function(p) (p.X, p.Y)))
            Dim factor = LinearFactor(dimension)
            ' Raw = joonise ühikutes (ilma ploki mastaabita); näidatud arv = raw · DIMLFAC.
            Dim rawMeasured = dimension.Measurement
            item.Shown = ShownValue(item.Text, rawMeasured, factor)
            sheet.Dimensions.Add(item)
        End Sub

        ' DIMLFAC: mõõdu stiil koos mõõdu enda ülekirjutusega (XData ACAD/DSTYLE, kood 144). GetActiveDimensionStyle kukub mõne DWG-ga
        ' (ülekirjutuses viide joonetüübile), siis loetakse kood 144 otse.
        Friend Function LinearFactor(dimension As Dimension) As Double
            Dim factor = If(dimension.Style IsNot Nothing AndAlso dimension.Style.LinearScaleFactor > 0, dimension.Style.LinearScaleFactor, 1.0)
            Dim data As XData.ExtendedData = Nothing
            If dimension.ExtendedData IsNot Nothing AndAlso dimension.ExtendedData.TryGet("ACAD", data) AndAlso data IsNot Nothing Then
                Dim records = data.Records
                Dim inStyle = False
                For i = 0 To records.Count - 1
                    Dim value = records(i).RawValue
                    If TypeOf value Is String AndAlso String.Equals(CStr(value), "DSTYLE", StringComparison.OrdinalIgnoreCase) Then inStyle = True : Continue For
                    If Not inStyle OrElse i + 1 >= records.Count Then Continue For
                    If (TypeOf value Is Short OrElse TypeOf value Is Integer) AndAlso Convert.ToInt32(value, CultureInfo.InvariantCulture) = 144 AndAlso TypeOf records(i + 1).RawValue Is Double Then
                        Dim lfac = CDbl(records(i + 1).RawValue)
                        If lfac > 0 Then factor = lfac
                    End If
                Next
            End If
            Return factor
        End Function

        ''' <summary>Joonisel näidatud arv: tühi tekst või „&lt;&gt;“ = mõõdetud · DIMLFAC; muidu teksti esimene arv (koma või punkt).
        ''' Nothing, kui tekstis arvu ei ole (nt „max.“ ilma arvuta või ainult märkus).</summary>
        Public Function ShownValue(text As String, measured As Double, factor As Double) As Double?
            Dim plain = PlainText(text)
            If plain = "" OrElse plain.Contains("<>") Then Return measured * factor
            ' Kordaja („2x“, „4 x“) ja eesliited (R, Ø, M) ei ole mõõt.
            Dim cleaned = Regex.Replace(plain, "\b\d+\s*[xX×]\s*", " ")
            cleaned = Regex.Replace(cleaned, "\(\s*\d+\s*[xX×]?\s*\)", " ")
            Dim match = Regex.Match(cleaned, "(?<![\d.,])(\d+(?:[.,]\d+)?)")
            If Not match.Success Then Return Nothing
            Dim number As Double
            If Not Double.TryParse(match.Groups(1).Value.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, number) Then Return Nothing
            Return number
        End Function
    End Module
End Namespace
