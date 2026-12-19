Imports System.IO
Imports netDxf
Imports netDxf.Blocks
Imports netDxf.Entities

''' <summary>Laserivalmis väljund, 1.13.30 (kasutaja 19.12.2026): splain ja ellips asendatakse kaarte ja sirgetega (laser loeb ainult
''' LINE/ARC/CIRCLE), kontuur jääb suletuks; joonise raami ja kirjanurga plokk ("Borders ISO Border") ei lähe lõikekontuuri.
''' Sünteetiline joonis, kliendi andmeid pole.</summary>
Friend Module LaserCurveRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Laserivalmis kõverad: " & message)
    End Sub

    Public Sub Run()
        Dim document As New DxfDocument()
        ' Detail 100 x 50: alumine ja küljeservad sirged, ülemine serv splainina (100,50) → (0,50) kaarjalt üles.
        document.Entities.Add(New Line(New Vector2(0, 50), New Vector2(0, 0)))
        document.Entities.Add(New Line(New Vector2(0, 0), New Vector2(100, 0)))
        document.Entities.Add(New Line(New Vector2(100, 0), New Vector2(100, 50)))
        Dim spline As New Spline(New List(Of Vector3) From {New Vector3(100, 50, 0), New Vector3(70, 75, 0), New Vector3(30, 60, 0), New Vector3(0, 50, 0)}, Nothing, 3)
        document.Entities.Add(spline)
        ' Ellipsikujuline ava.
        document.Entities.Add(New Ellipse(New Vector2(50, 20), 20, 10))
        ' Lehe raam plokina (A3), mis ei tohi lõikekontuuri minna.
        Dim frame As New Block("Borders ISO Border")
        frame.Entities.Add(New Line(New Vector2(-100, -100), New Vector2(320, -100)))
        frame.Entities.Add(New Line(New Vector2(320, -100), New Vector2(320, 197)))
        frame.Entities.Add(New Line(New Vector2(320, 197), New Vector2(-100, 197)))
        frame.Entities.Add(New Line(New Vector2(-100, 197), New Vector2(-100, -100)))
        document.Entities.Add(New Insert(frame))

        Dim info As DxfSorter.LaserReady.Summary = Nothing
        Dim result = DxfSorter.LaserReady.Convert(document, info)
        Dim all = result.Entities.All.ToList()
        Expect(Not all.Any(Function(e) TypeOf e Is Spline OrElse TypeOf e Is Ellipse), "splaini/ellipsit ei tohi väljundis olla")
        Expect(info.CurvesConverted = 2 AndAlso info.Unconverted = 0, "2 kõverat teisendatud (oli " & info.CurvesConverted.ToString() & ", teisendamata " & info.Unconverted.ToString() & ")")
        Expect(info.FramesRemoved = 1, "raamiplokk eemaldatud")
        Expect(info.OpenEnds = 0, "kontuur peab jääma suletuks (lahtisi otsi " & info.OpenEnds.ToString() & ")")
        Expect(Math.Abs(info.Width - 100) < 0.05, "laius 100 mm ilma raamita (oli " & info.Width.ToString("0.###") & ")")

        ' Hälve: splaini punktid (nihutatud nullpunkti) on lähima väljundjoone/kaare juures kuni 0,03 mm.
        Dim minY = 0.0
        Dim pieces = all.Where(Function(e) TypeOf e Is Line OrElse TypeOf e Is Arc).ToList()
        Dim worst = 0.0
        For Each point In spline.PolygonalVertexes(400)
            Dim p As New Vector2(point.X, point.Y - minY)
            Dim nearest = pieces.Min(Function(e) Distance(e, p))
            worst = Math.Max(worst, nearest)
        Next
        Expect(worst <= 0.03, "splaini hälve " & worst.ToString("0.####") & " mm > 0,03 mm")
        Console.WriteLine("PASS: laserivalmis kõverad — splain ja ellips kaarteks/sirgeteks (hälve " & worst.ToString("0.###", Globalization.CultureInfo.InvariantCulture) &
                          " mm), kontuur suletud, raamiplokk väljas, laius 100 mm")
    End Sub

    Private Function Distance(entity As EntityObject, p As Vector2) As Double
        If TypeOf entity Is Line Then
            Dim line = DirectCast(entity, Line)
            Dim a As New Vector2(line.StartPoint.X, line.StartPoint.Y), b As New Vector2(line.EndPoint.X, line.EndPoint.Y)
            Dim d = b - a
            Dim t = If((d.X * d.X + d.Y * d.Y) < 0.000000001, 0, Math.Max(0, Math.Min(1, Vector2.DotProduct(p - a, d) / (d.X * d.X + d.Y * d.Y))))
            Return (a + d * t - p).Modulus()
        End If
        Dim arc = DirectCast(entity, Arc)
        Dim c As New Vector2(arc.Center.X, arc.Center.Y)
        Dim angle = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI
        Dim sweep = ((arc.EndAngle - arc.StartAngle) Mod 360 + 360) Mod 360
        Dim offset = ((angle - arc.StartAngle) Mod 360 + 360) Mod 360
        If offset <= sweep Then Return Math.Abs((p - c).Modulus() - arc.Radius)
        Dim s = c + New Vector2(Math.Cos(arc.StartAngle * Math.PI / 180), Math.Sin(arc.StartAngle * Math.PI / 180)) * arc.Radius
        Dim e = c + New Vector2(Math.Cos(arc.EndAngle * Math.PI / 180), Math.Sin(arc.EndAngle * Math.PI / 180)) * arc.Radius
        Return Math.Min((p - s).Modulus(), (p - e).Modulus())
    End Function
End Module
