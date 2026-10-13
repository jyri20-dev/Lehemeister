Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text

' Leid 6: suured joonised ei tohi töötlemisel ruutaega kulutada.
' Ajapiirid on mitu korda suuremad kui parandatud koodi aeg, aga mitu korda väiksemad kui 1.0.4 versiooni aeg
' samadel failidel (3000 detaili ~18 s, 30 000 lõiku ~11 s, 30 000 tipuga polüjoon ~10 s).
Module PerformanceRegression
    ' GitHubi jagatud runner on aeglasem kui arendaja arvuti: piir 8 s (parandatud kood võtab 0,2-1,2 s, 1.0.4 ja 1.3.0 10-90 s).
    Private Const TimeLimitSeconds As Double = 8

    Public Sub Run()
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-perf-tests-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            ManyParts(temp)
            ManyPartsInFrame(temp)
            ClosedContourMeasure(temp)
            OpenContours(temp)
            LongPolyline(temp)
            Console.WriteLine("PASS: suured joonised (3000 detaili, 30 000 lõiku, 30 000 tipuga polüjoon) ilma ruutajata; lahtise otsa tuvastus.")
        Finally
            Directory.Delete(temp, True)
        End Try
    End Sub

    Private Sub ManyParts(temp As String)
        Const count = 3000
        Dim input = Path.Combine(temp, "many-parts.dxf")
        File.WriteAllText(input, ManyPartsFixture(count))
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> count OrElse d.Warnings.Count <> 0 Then Throw New Exception($"{count} detaili joonisel peab olema {count} detaili ja hoiatusi mitte ühtegi, aga on {d.Parts.Count} ja {d.Warnings.Count}")
        For i = 0 To count - 1
            Dim p = d.Parts(i)
            If p.Name <> "P" & i.ToString(CultureInfo.InvariantCulture) OrElse p.Status <> "Valmis" OrElse p.EntityCount <> 5 OrElse p.Quantity <> 1 OrElse p.Thickness <> "5" Then Throw New Exception($"Detail {i} valesti seotud: {p.Name}/{p.Status}/{p.EntityCount}")
        Next
        CheckTime($"{count} detaili laadimine", watch)
    End Sub

    ' Kõigi detailide ümber on üks raam: sildi ümber on kaks kandidaati (detail ja raam), see ei tohi minna ruutajaks.
    Private Sub ManyPartsInFrame(temp As String)
        Const count = 3000
        Dim input = Path.Combine(temp, "many-parts-frame.dxf")
        File.WriteAllText(input, ManyPartsFixture(count).Replace(Footer(), Line(-50, -50, 12000, -50) & Line(12000, -50, 12000, 10000) & Line(12000, 10000, -50, 10000) & Line(-50, 10000, -50, -50) & Footer()))
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> count OrElse d.Parts.Any(Function(p) p.Status <> "Valmis" OrElse p.EntityCount <> 5) Then Throw New Exception("Raamiga joonisel peavad kõik detailid jääma valmis, 5 objektiga")
        CheckTime($"{count} detaili ja raami laadimine", watch)
    End Sub

    Private Sub ClosedContourMeasure(temp As String)
        Const count = 30000
        Dim input = Path.Combine(temp, "closed-contour.dxf")
        File.WriteAllText(input, ContourFixture(count, True))
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> count OrElse d.Warnings.Count <> 0 Then Throw New Exception("Suletud kontuur 30 000 lõiguga peab olema üks valmis detail ilma hoiatuseta")
        CheckTime($"{count} lõiguga suletud kontuuri laadimine", watch)
    End Sub

    ' Lahtise otsa tuvastus peab jääma samaks: suletud kontuur, puuduv lõik, harunemine ja tolerants 0,01.
    Private Sub OpenContours(temp As String)
        Dim input = Path.Combine(temp, "open.dxf")
        File.WriteAllText(input, SquareFixture(0, 0, 0))
        Dim d As New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Warnings.Count <> 0 Then Throw New Exception("Suletud ruut ei tohi anda hoiatust")
        File.WriteAllText(input, SquareFixture(0.0099, 0, 0))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse d.Warnings.Count <> 0 Then Throw New Exception("Tolerantsi (0,01) sees olev vahe ei tohi anda hoiatust")
        File.WriteAllText(input, SquareFixture(0, 1, 0))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse Not d.Warnings.Any(Function(w) w.Contains("lahtine ots")) Then Throw New Exception("Puuduv külg peab andma lahtise otsa hoiatuse")
        File.WriteAllText(input, SquareFixture(0, 0, 1))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).Status <> "Valmis" OrElse Not d.Warnings.Any(Function(w) w.Contains("harunev")) Then Throw New Exception("Nurgast väljuv liigne joon peab andma harunemise hoiatuse")
        File.WriteAllText(input, ContourFixture(2000, False))
        d = New DxfSorter.Drawing(input)
        If d.Parts(0).EntityCount <> 1999 OrElse Not d.Warnings.Any(Function(w) w.Contains("lahtine ots")) Then Throw New Exception("Ühe lõiguta kontuur peab andma lahtise otsa hoiatuse")
    End Sub

    Private Sub LongPolyline(temp As String)
        Const count = 30000
        Dim input = Path.Combine(temp, "long-polyline.dxf")
        File.WriteAllText(input, PolylineFixture(count))
        Dim watch = Stopwatch.StartNew()
        Dim d As New DxfSorter.Drawing(input)
        watch.Stop()
        If d.Parts.Count <> 1 OrElse d.Parts(0).Status <> "Valmis" OrElse d.Parts(0).EntityCount <> 1 OrElse d.Warnings.Count <> 0 Then Throw New Exception("30 000 tipuga suletud polüjoon peab olema üks valmis detail ilma hoiatuseta")
        CheckTime($"{count} tipuga polüjoone laadimine", watch)
    End Sub

    Private Sub CheckTime(what As String, watch As Stopwatch)
        Console.WriteLine($"  {what}: {watch.Elapsed.TotalSeconds:F2} s")
        If watch.Elapsed.TotalSeconds > TimeLimitSeconds Then Throw New Exception($"Ruutaeg: {what} võttis {watch.Elapsed.TotalSeconds:F1} s (lubatud {TimeLimitSeconds} s)")
    End Sub

    Private Function Num(value As Double) As String
        Return value.ToString("R", CultureInfo.InvariantCulture)
    End Function
    Private Function Pairs(ParamArray values As String()) As String
        Return String.Join(vbLf, values) & vbLf
    End Function
    Private Function Header() As String
        Return Pairs("0", "SECTION", "2", "HEADER", "0", "ENDSEC", "0", "SECTION", "2", "ENTITIES")
    End Function
    Private Function Footer() As String
        Return Pairs("0", "ENDSEC", "0", "EOF")
    End Function
    Private Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double) As String
        Return Pairs("0", "LINE", "10", Num(x1), "20", Num(y1), "11", Num(x2), "21", Num(y2))
    End Function
    Private Function Label(text As String, x As Double, y As Double) As String
        Return Pairs("0", "MTEXT", "10", Num(x), "20", Num(y), "1", text)
    End Function

    ' count ruudukujulist detaili (külg 100, auk keskel, silt nurgas) 200 mm sammuga.
    Private Function ManyPartsFixture(count As Integer) As String
        Dim sb As New StringBuilder(Header())
        For i = 0 To count - 1
            Dim x = (i Mod 60) * 200.0, y = (i \ 60) * 200.0
            sb.Append(Line(x, y, x + 100, y)).Append(Line(x + 100, y, x + 100, y + 100)).Append(Line(x + 100, y + 100, x, y + 100)).Append(Line(x, y + 100, x, y))
            sb.Append(Pairs("0", "CIRCLE", "10", Num(x + 75), "20", Num(y + 75), "40", "5"))
            sb.Append(Label("QUANTITY=1\PPART_NAME=P" & i.ToString(CultureInfo.InvariantCulture) & "\PTHICKNESS=5", x + 20, y + 20))
        Next
        Return sb.Append(Footer()).ToString()
    End Function

    ' Ruut küljega 100: gap = vahe teise külje otsas, skip = 1 jätab ühe külje ära, spur = 1 lisab nurgast väljuva joone.
    Private Function SquareFixture(gap As Double, skip As Integer, spur As Integer) As String
        Dim sb As New StringBuilder(Header())
        sb.Append(Line(0, 0, 100, 0)).Append(Line(100, 0, 100, 100)).Append(Line(100, 100, 0, 100))
        If skip = 0 Then sb.Append(Line(gap, 100, gap, 0))
        If spur = 1 Then sb.Append(Line(0, 0, -50, -50))
        sb.Append(Label("QUANTITY=1\PPART_NAME=SQ\PTHICKNESS=5", 50, 50))
        Return sb.Append(Footer()).ToString()
    End Function

    ' Ringi lähendav kontuur count lõiguga (raadius 5000 mm); closed = False jätab viimase lõigu ära.
    Private Function ContourFixture(count As Integer, closed As Boolean) As String
        Dim sb As New StringBuilder(Header())
        For i = 0 To count - If(closed, 1, 2)
            Dim a = 2 * Math.PI * i / count, b = 2 * Math.PI * ((i + 1) Mod count) / count
            sb.Append(Line(5000 * Math.Cos(a), 5000 * Math.Sin(a), 5000 * Math.Cos(b), 5000 * Math.Sin(b)))
        Next
        sb.Append(Label("QUANTITY=1\PPART_NAME=RING\PTHICKNESS=5", 0, 0))
        Return sb.Append(Footer()).ToString()
    End Function

    ' Üks suletud LWPOLYLINE count tipuga.
    Private Function PolylineFixture(count As Integer) As String
        Dim sb As New StringBuilder(Header())
        sb.Append(Pairs("0", "LWPOLYLINE", "8", "0", "90", count.ToString(CultureInfo.InvariantCulture), "70", "1"))
        For i = 0 To count - 1
            Dim a = 2 * Math.PI * i / count
            sb.Append(Pairs("10", Num(5000 * Math.Cos(a)), "20", Num(5000 * Math.Sin(a))))
        Next
        sb.Append(Label("QUANTITY=1\PPART_NAME=POLY\PTHICKNESS=5", 0, 0))
        Return sb.Append(Footer()).ToString()
    End Function
End Module
