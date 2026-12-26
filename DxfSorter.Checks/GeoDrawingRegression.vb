Imports System.IO
Imports System.Text
Imports DxfSorter
Imports DxfSorter.Bending
Imports netDxf

''' <summary>1.42.0: TruTopsi GEO ja IGES-plaat DXF-iks (GeoDrawing, IgesDrawing.AddPlate, ForeignDrawing). Failid tehakse siin; vorming on
''' võetud töökoja päris failidest, kliendi andmeid siin ei ole.</summary>
Friend Module GeoDrawingRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("GEO: " & message)
    End Sub

    Private NotInheritable Class Writer
        Public ReadOnly Lines As New List(Of String)
        Private points As New List(Of (X As Double, Y As Double))
        Private outlines As New List(Of String)
        Private texts As New List(Of String)
        Private outlineNumber As Integer
        Private use As String = "LASER"
        Private shiftX As Double

        Public Sub New(material As String, thickness As String)
            Lines.AddRange({"#~1", "1.03", "1", "01.01.2026", "0.0 0.0 0.0", "100.0 100.0 0.0", "1.0", "1", "0.001000000", "0", "1", "##~~",
                            "#~11", "", "", "", "", "", material, thickness, "", "", "", "1", "##~~", "#~END"})
        End Sub

        Public Sub StartPart(purpose As String, Optional moveX As Double = 0)
            use = purpose : shiftX = moveX
            points = New List(Of (X As Double, Y As Double)) : outlines = New List(Of String) : texts = New List(Of String)
        End Sub

        Private Shared Function N(value As Double) As String
            Return value.ToString("0.000000000", Globalization.CultureInfo.InvariantCulture)
        End Function

        Public Function P(x As Double, y As Double) As Integer
            Dim found = points.FindIndex(Function(item) item.X = x AndAlso item.Y = y)
            If found >= 0 Then Return found + 1
            points.Add((x, y))
            Return points.Count
        End Function

        Public Sub Outline(closed As Boolean, x1 As Double, y1 As Double, x2 As Double, y2 As Double, ParamArray elements As String()())
            outlineNumber += 1
            outlines.AddRange({"#~33", "", outlineNumber & If(closed, " 24 0", " 25 1"), "0", "0.0 0.0 1.0", N(x1) & " " & N(y1) & " 0.0", N(x2) & " " & N(y2) & " 0.0", "0.0 0.0 0.0", "0.0", "1", "##~~", "#~331"})
            For Each element In elements
                outlines.AddRange(element) : outlines.Add("|~")
            Next
            outlines.AddRange({"##~~", "#~KONT_END"})
        End Sub

        Public Function Line(x1 As Double, y1 As Double, x2 As Double, y2 As Double, Optional look As String = "1 0") As String()
            Return {"LIN", look, P(x1, y1) & " " & P(x2, y2)}
        End Function

        Public Function Arc(cx As Double, cy As Double, x1 As Double, y1 As Double, x2 As Double, y2 As Double, turn As Integer, Optional kind As String = "ARC") As String()
            Return {kind, "1 0", P(cx, cy) & " " & P(x1, y1) & " " & P(x2, y2), turn.ToString()}
        End Function

        Public Sub Note(x As Double, y As Double, ParamArray rows As String())
            texts.AddRange({"TXT", "1 1", P(x, y).ToString(), "5.0 1.0 0.0", "0.0 90.0", "12 1 " & rows.Length}) : texts.AddRange(rows) : texts.Add("|~")
        End Sub

        Public Sub EndPart()
            Lines.AddRange({"#~3", "", use, "", "0.0 0.0 1.0", "1.0 0.0 0.0 " & N(shiftX), "0.0 1.0 0.0 0.0", "0.0 0.0 1.0 0.0", "0.0 0.0 0.0 1.0", "0.0 0.0 0.0", "100.0 100.0 0.0", "0.0 0.0 0.0", "0.0", "1", "0", "0", "##~~",
                            "#~30", "ANSI_CODEPAGE@1257", "#~TTINFO_END", "#~31"})
            For k = 0 To points.Count - 1
                Lines.AddRange({"P", (k + 1).ToString(), N(points(k).X) & " " & N(points(k).Y) & " 0.000000000", "|~"})
            Next
            Lines.Add("##~~")
            If texts.Count > 0 Then
                Lines.Add("#~32") : Lines.AddRange(texts) : Lines.Add("##~~")
            End If
            Lines.AddRange(outlines)
        End Sub

        Public Function Bytes() As Byte()
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            Return Encoding.GetEncoding(1257).GetBytes(String.Join(vbCrLf, Lines.Concat({"#~EOF"})) & vbCrLf)
        End Function
    End Class

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Geo-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Plain(folder)
            Troubles()
            SolidPlate(folder)
            Vector()
            Plot()
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ' Plaat 200 × 100: ümardatud nurk (FIL), kaarega väljalõige (ARC päripäeva), ring, paindejoon kriipsjoonega, kollane märgistus, tekst; teine plokk on abijoonis ja nihutatud.
    Private Function Sample() As Writer
        Dim w As New Writer("St37-80", "8.000000000")
        w.StartPart("LASER")
        w.Outline(True, 0, 0, 200, 100, w.Line(0, 0, 90, 0), w.Arc(100, 0, 90, 0, 110, 0, -1), w.Line(110, 0, 200, 0), w.Line(200, 0, 200, 80), w.Arc(180, 80, 200, 80, 180, 100, 1, "FIL"), w.Line(180, 100, 0, 100), w.Line(0, 100, 0, 0))
        w.Outline(True, 40, 40, 60, 60, {"CIR", "1 0", w.P(50, 50).ToString(), "10.000000000"})
        w.Outline(False, 150, 0, 150, 100, w.Line(150, 0, 150, 100, "1 1"))
        w.Outline(False, 10, 20, 30, 20, w.Line(10, 20, 30, 20, "3 0"))
        w.Outline(False, 0, 50, 45, 50, w.Line(0, 50, 45, 50, "1 1"))
        w.Note(20, 70, "Näidis õ", "teine rida")
        w.EndPart()
        w.StartPart("NO_LASER", 300)
        w.Outline(True, 0, 0, 10, 10, w.Line(0, 0, 10, 0), w.Line(10, 0, 10, 10), w.Line(10, 10, 0, 0))
        w.EndPart()
        Return w
    End Function

    Private Sub Plain(folder As String)
        Dim file1 = Path.Combine(folder, "näidis.GEO")
        File.WriteAllBytes(file1, Sample().Bytes())
        Dim summary As String = Nothing
        Dim document = GeoDrawing.ToDocument(File.ReadAllBytes(file1), summary)
        Dim cut = document.Entities.Lines.Where(Function(item) item.Layer.Name = "0").ToList()
        Expect(cut.Count = 6 AndAlso document.Entities.Circles.Single().Radius = 10, "lõikejooni " & cut.Count)
        Dim arcs = document.Entities.Arcs.OrderBy(Function(item) item.Radius).ToList()
        Expect(arcs.Count = 2 AndAlso Math.Abs(arcs(0).Radius - 10) < 0.000001 AndAlso Math.Abs(arcs(0).StartAngle) < 0.0001 AndAlso Math.Abs(arcs(0).EndAngle - 180) < 0.0001, "päripäeva kaar: " & arcs(0).StartAngle & "…" & arcs(0).EndAngle)
        Expect(Math.Abs(arcs(1).Radius - 20) < 0.000001 AndAlso Math.Abs(arcs(1).StartAngle) < 0.0001 AndAlso Math.Abs(arcs(1).EndAngle - 90) < 0.0001, "ümardus")
        Dim bends = document.Entities.Lines.Where(Function(item) item.Layer.Name = GeoDrawing.BendLayer).ToList()
        Expect(bends.Count = 1 AndAlso bends(0).StartPoint.X = 150, "paindejoon on servast servani kriipsjoon (" & bends.Count & "); lühem kriipsjoon ei ole")
        Expect(document.Entities.Lines.Any(Function(item) item.Layer.Name = "GEO_KOLLANE"), "kollane märgistus oma kihil")
        Dim helper = document.Entities.Lines.Where(Function(item) item.Layer.Name = GeoDrawing.HelperLayer).ToList()
        Expect(helper.Count = 3 AndAlso helper.Min(Function(item) item.StartPoint.X) = 300, "abijoonise plokk oma kihil ja kohal")
        Dim texts = document.Entities.Texts.ToList()
        Expect(texts.Count = 2 AndAlso texts(0).Value = "Näidis õ" AndAlso texts(0).Rotation = 90 AndAlso Math.Abs(texts(1).Position.X - 27.5) < 0.0001, "tekst")
        Expect(summary.Contains("paksus 8 mm, materjal St37-80") AndAlso summary.Contains("1 kriips- või värvilist joont") AndAlso summary.Contains("3 abijoont") AndAlso Not summary.Contains("KONTROLLI") AndAlso Not summary.Contains("lugemata"), summary)

        ' Sama tee, mida kasutavad tööriistad: ajutine DXF, algfaili nimi ja kõrval olev PDF, paksus ja materjal, laotus.
        Dim note As String = Nothing
        Dim converted = ForeignDrawing.AsDxf(file1, note)
        Expect(Path.GetFileName(converted) = "näidis.dxf" AndAlso ForeignDrawing.OriginalOf(converted) = Path.GetFullPath(file1) AndAlso note = summary AndAlso ForeignDrawing.AsDxf(converted) = converted, "teisendatud fail " & converted)
        File.WriteAllText(Path.Combine(folder, "näidis.pdf"), "")
        Expect(DrawingMaterial.CompanionPdf(converted) = Path.Combine(folder, "näidis.pdf"), "PDF algfaili kõrval")
        Dim sheet = DrawingSheetBends.Read(converted)
        Expect(sheet.Blank IsNot Nothing AndAlso sheet.Marks.Count = 1 AndAlso sheet.Blank.Holes.Count = 1 AndAlso sheet.Facts IsNot Nothing AndAlso sheet.Facts.Thickness = 8, "laotus painetega: " & String.Join(" ", sheet.Notes))
        Expect(DrawingMaterial.TableName("ST37") = "S235JR" AndAlso DrawingMaterial.Tokens("St37-80").Single() = "St37" AndAlso DrawingMaterial.Tokens("St3").Count = 0, "TruTopsi materjalinimi")
        Dim plan = DrawingCleaner.Analyze(file1, New CleaningOptions())
        Expect(plan.Warnings(0).StartsWith("TruTopsi GEO teisendati", StringComparison.Ordinal) AndAlso plan.KeptCount > 0, "puhastaja loeb GEO-t otse")
    End Sub

    Private Sub Troubles()
        ' Tundmatu element, olematu punkt ja vale gabariit: öeldakse välja, muu loetakse.
        Dim w As New Writer("", "0.000000000")
        w.StartPart("LASER")
        w.Outline(True, 0, 0, 100, 100, w.Line(0, 0, 100, 0), w.Line(100, 0, 100, 50), {"SPL", "1 0", "1 2 3"}, {"LIN", "1 0", "1 99"}, w.Line(100, 50, 0, 0))
        w.EndPart()
        Dim summary As String = Nothing
        Dim document = GeoDrawing.ToDocument(w.Bytes(), summary)
        Expect(document.Entities.Lines.Count() = 3 AndAlso summary.Contains("lugemata elemendid: SPL × 1") AndAlso summary.Contains("vigaseid kirjeid jäi vahele 1") AndAlso summary.Contains("KONTROLLI: 1 kontuuri"), summary)
        For Each content In {"", "See ei ole GEO", "#~1" & vbCrLf & "1.03" & vbCrLf & "##~~"}
            Dim refused = False
            Try
                GeoDrawing.ToDocument(Encoding.ASCII.GetBytes(content), summary)
            Catch ex As InvalidDataException
                refused = True
            End Try
            Expect(refused, "vigane fail peab andma selgituse: " & content)
        Next
        ' Peegeldatud plokk: kaar jääb samale poolele (suund pöördub koos peegeldusega).
        Dim mirrored As New Writer("", "0.0")
        mirrored.StartPart("LASER")
        mirrored.Outline(False, 0, 0, 10, 10, mirrored.Arc(0, 0, 10, 0, 0, 10, 1))
        mirrored.EndPart()
        Dim row = mirrored.Lines.IndexOf("1.0 0.0 0.0 0.000000000")
        mirrored.Lines(row) = "-1.0 0.0 0.0 0.0"
        Dim arc = GeoDrawing.ToDocument(mirrored.Bytes(), summary).Entities.Arcs.Single()
        Expect(Math.Abs(arc.StartAngle - 90) < 0.0001 AndAlso Math.Abs(arc.EndAngle - 180) < 0.0001, "peegeldatud kaar " & arc.StartAngle & "…" & arc.EndAngle)
    End Sub

    ' SVG: lehe suurus mm-tes, Y üles, kiht, ümarnurgaga ristkülik, ring pööratud rühmas, kaare lipud kokku kirjutatud, kõver, suhtelised käsud.
    Private Sub Vector()
        Dim body = "<g inkscape:groupmode='layer' inkscape:label='Augud' transform='rotate(90 50 50)'><circle cx='50' cy='30' r='10'/></g>" &
            "<rect x='10' y='10' width='100' height='60' rx='8'/><path d='M20,150a10 10 0 0110 10z m40 0h10v10h-10z M120 150c0 20 40 20 40 0'/><text>x</text>"
        Dim head = "xmlns='http://www.w3.org/2000/svg' xmlns:inkscape='http://www.inkscape.org/namespaces/inkscape'"
        Dim summary As String = Nothing
        Dim document = SvgDrawing.ToDocument(Encoding.UTF8.GetBytes("<?xml version='1.0'?><svg " & head & " width='100mm' height='100mm' viewBox='0 0 200 200'>" & body & "</svg>"), summary)
        Dim circle = document.Entities.Circles.Single()
        ' (50; 30) pööratud 90° ümber (50; 50) → (70; 50) → mm (35; −25), Y on üles.
        Expect(circle.Layer.Name = "Augud" AndAlso Math.Abs(circle.Radius - 5) < 0.0001 AndAlso Math.Abs(circle.Center.X - 35) < 0.0001 AndAlso Math.Abs(circle.Center.Y + 25) < 0.0001, "SVG ring " & circle.Center.ToString())
        Dim arcs = document.Entities.Arcs.ToList()
        Expect(arcs.Count = 5 AndAlso arcs.Where(Function(item) Math.Abs(item.Radius - 4) < 0.0001).Count() = 4 AndAlso arcs.All(Function(item) Math.Abs((item.EndAngle - item.StartAngle + 360) Mod 360 - 90) < 0.001), "SVG kaared: " & arcs.Count)
        ' Ristküliku küljed ja nurgakaared (ning kaarega kontuuri sulgev sirge) peavad kokku saama.
        Dim ends = document.Entities.Lines.SelectMany(Function(item) {item.StartPoint, item.EndPoint}).ToList()
        For Each item In arcs
            For Each angle In {item.StartAngle, item.EndAngle}
                Dim x = item.Center.X + item.Radius * Math.Cos(angle * Math.PI / 180), y = item.Center.Y + item.Radius * Math.Sin(angle * Math.PI / 180)
                Expect(ends.Any(Function(p) Math.Abs(p.X - x) < 0.0001 AndAlso Math.Abs(p.Y - y) < 0.0001), "SVG kaare ots peab sirgega kokku saama (R" & item.Radius & ")")
            Next
        Next
        Dim curve = document.Entities.Polylines2D.Single()
        Expect(curve.Vertexes.Count > 10 AndAlso Math.Abs(curve.Vertexes.Min(Function(v) v.Position.Y) + 82.5) < 0.02, "SVG kõver: " & curve.Vertexes.Min(Function(v) v.Position.Y))
        Expect(summary.Contains("lugemata elemendid: text × 1") AndAlso Not summary.Contains("KONTROLLI"), summary)
        SvgDrawing.ToDocument(Encoding.UTF8.GetBytes("<svg " & head & " width='200' height='200'>" & body & "</svg>"), summary)
        Expect(summary.Contains("KONTROLLI mõõtu"), "SVG ilma mm-ta peab paluma mõõtu kontrollida: " & summary)
        ' Leht lehe sees oma mõõtkavaga, venitatud leht, stiiliga peidetud kujund ja DTD olemitega fail.
        Dim inner = SvgDrawing.ToDocument(Encoding.UTF8.GetBytes("<!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd' [<!ENTITY ns 'http://www.w3.org/2000/svg'>]><svg xmlns='&ns;' width='100mm' height='100mm' viewBox='0 0 100 100'>" &
            "<style>.peidus, #x { display: none } .muu { stroke: red } .k{display:none} .k{display:inline} @media print { .muu { display:none } } g .s{visibility:hidden}</style><g><circle class='s' r='3'/></g><circle class='s k' cx='50' cy='50' r='2'/><svg x='20' y='30' width='10' height='20' viewBox='0 0 50 50'><rect width='50' height='50'/></svg><circle class='a peidus' r='3'/><circle id='x' r='3'/><circle class='muu' cx='5' cy='5' r='2'/></svg>"), summary)
        Dim corners = inner.Entities.Lines.SelectMany(Function(item) {item.StartPoint, item.EndPoint}).ToList()
        Expect(Math.Abs(corners.Min(Function(p) p.X) - 20) < 0.0001 AndAlso Math.Abs(corners.Max(Function(p) p.X) - 30) < 0.0001 AndAlso Math.Abs(corners.Max(Function(p) p.Y) + 35) < 0.0001 AndAlso Math.Abs(corners.Min(Function(p) p.Y) + 45) < 0.0001, "SVG sisemine leht: " & corners.Min(Function(p) p.X) & "…" & corners.Max(Function(p) p.X) & " / " & corners.Min(Function(p) p.Y) & "…" & corners.Max(Function(p) p.Y))
        Expect(inner.Entities.Circles.Count() = 2 AndAlso inner.Entities.Circles.All(Function(item) Math.Abs(item.Radius - 2) < 0.000001) AndAlso summary.Contains("peidetud element × 3"), "SVG stiililehega peidetud: " & summary & " " & String.Join(" ", inner.Entities.Circles.Select(Function(item) item.Radius)))
        Dim wide = SvgDrawing.ToDocument(Encoding.UTF8.GetBytes("<svg " & head & " width='200mm' height='100mm' viewBox='0 0 100 100' preserveAspectRatio='none'><rect width='100' height='100'/></svg>"), summary)
        Expect(Math.Abs(wide.Entities.Lines.Max(Function(item) item.EndPoint.X) - 200) < 0.0001 AndAlso Math.Abs(wide.Entities.Lines.Min(Function(item) item.EndPoint.Y) + 100) < 0.0001, "SVG venitatud leht")
    End Sub

    ' HPGL: 0,025 mm ühik, suhteline ja absoluutne liikumine, ring, kaar, teine pliiats oma kihil, tekst loendatakse.
    Private Sub Plot()
        Dim summary As String = Nothing
        Dim document = PlotDrawing.ToDocument(Encoding.ASCII.GetBytes("IN;SP1;PU0,0;PD4000,0,4000,2000,0,2000,0,0;PU1000,1000;CI400;SP2;PU2000,500;PD;AA2500,500,90;PU;PR;PD200,0;PU;LBTere" & ChrW(3) & "PA0,0;"), summary)
        Dim lines = document.Entities.Lines.ToList(), arc = document.Entities.Arcs.Single()
        Expect(lines.Count = 5 AndAlso lines.Max(Function(item) item.EndPoint.X) = 100 AndAlso lines(4).Layer.Name = "PLIIATS_2" AndAlso Math.Abs(lines(4).StartPoint.X - 62.5) < 0.0001 AndAlso Math.Abs(lines(4).StartPoint.Y) < 0.0001, "HPGL jooned")
        Expect(document.Entities.Circles.Single().Radius = 10 AndAlso Math.Abs(arc.StartAngle - 180) < 0.0001 AndAlso Math.Abs(arc.EndAngle - 270) < 0.0001 AndAlso arc.Radius = 12.5, "HPGL ring ja kaar")
        Expect(summary.Contains("tekst × 1"), summary)
        ' Oma lõpumärgiga tekst ei tohi järgnevat joonist ära süüa; mõttetu pliiatsi number ei ole viga.
        document = PlotDrawing.ToDocument(Encoding.ASCII.GetBytes("IN;DT~;SP99999999999;PU0,0;LBtekst~;PD400,0;DT;LBx" & ChrW(3) & "PD400,400;"), summary)
        Expect(document.Entities.Lines.Count() = 2 AndAlso summary.Contains("tekst × 2"), "HPGL teksti lõpumärk: " & document.Entities.Lines.Count() & ", " & summary)
    End Sub

    ' Plaat 80 × 40 × 3 (XZ tasapinnas) avaga R5, ainult pindadena nagu CATIA eksport; teine kord ühe kaldu tahuga (ei ole tasane plaat).
    Private Sub SolidPlate(folder As String)
        For Each bent In {False, True}
            Dim records As New List(Of (Kind As Integer, Transform As Integer, Data As String))
            Dim pointer = Function() 2 * records.Count + 1
            Dim add = Function(kind As Integer, data As String, transform As Integer) As Integer
                          Dim at = pointer()
                          records.Add((kind, transform, data))
                          Return at
                      End Function
            ' Kaare tasapind: X = X, Y = Z, normaal −Y; y-nihe on kaare "z" (miinusmärgiga).
            Dim turn = add(124, "124,1.0,0.0,0.0,0.0,0.0,0.0,-1.0,0.0,0.0,1.0,0.0,0.0;", 0)
            For Each y In {0.0, 3.0}
                Dim s = Function(v As Double) v.ToString("0.0###", Globalization.CultureInfo.InvariantCulture)
                Dim corners = {(0.0, 0.0), (80.0, 0.0), (80.0, 40.0), (0.0, 40.0)}
                Dim sides = Enumerable.Range(0, 4).Select(Function(k) add(110, "110," & s(corners(k).Item1) & "," & s(y) & "," & s(corners(k).Item2) & "," & s(corners((k + 1) Mod 4).Item1) & "," & s(y) & "," & s(corners((k + 1) Mod 4).Item2) & ";", 0)).ToList()
                Dim outer = add(102, "102,4," & String.Join(",", sides) & ";", 0)
                Dim h1 = add(100, "100," & s(-y) & ",20.0,20.0,25.0,20.0,15.0,20.0;", turn), h2 = add(100, "100," & s(-y) & ",20.0,20.0,15.0,20.0,25.0,20.0;", turn)
                Dim inner = add(102, "102,2," & h1 & "," & h2 & ";", 0)
                Dim plane = add(108, "108,0.0,1.0,0.0," & s(y) & ",0,0.0,0.0,0.0,0.0;", 0)
                Dim edge1 = add(142, "142,1," & plane & ",0," & outer & ",2;", 0), edge2 = add(142, "142,1," & plane & ",0," & inner & ",2;", 0)
                add(144, "144," & plane & ",1,1," & edge1 & "," & edge2 & ";", 0)
                If y = 0 AndAlso bent Then
                    Dim slanted = add(108, "108,0.7,0.7,0.0,0.0,0,0.0,0.0,0.0,0.0;", 0)
                    Dim border = add(142, "142,1," & slanted & ",0," & outer & ",2;", 0)
                    add(144, "144," & slanted & ",1,0," & border & ";", 0)
                End If
            Next
            Dim lines As New List(Of String) From {"Näidis".PadRight(72) & "S      1", "1H,,1H;,4HTEST,4HTEST,4HTEST,4HTEST,32,38,6,308,15,4HTEST,1.0,2,2HMM,1,0.01,".PadRight(72) & "G      1", "15H20260101.120000,0.001,100.0,4HTEST,4HTEST,11,0,15H20260101.120000;".PadRight(72) & "G      2"}
            Dim directory1 As New List(Of String), parameters As New List(Of String)
            For i = 0 To records.Count - 1
                Dim de = 2 * i + 1, data = records(i).Data, first = parameters.Count + 1
                For at = 0 To data.Length - 1 Step 64
                    parameters.Add(data.Substring(at, Math.Min(64, data.Length - at)).PadRight(64) & de.ToString().PadLeft(8) & "P" & (parameters.Count + 1).ToString().PadLeft(7))
                Next
                Dim status = If(records(i).Kind = 144, "00000000", "01010001")
                directory1.Add(String.Format("{0,8}{1,8}{2,8}{3,8}{4,8}{5,8}{6,8}{7,8}{8,8}D{9,7}", records(i).Kind, first, 0, 0, 0, 0, records(i).Transform, 0, status, de))
                directory1.Add(String.Format("{0,8}{1,8}{2,8}{3,8}{4,8}{5,8}{6,8}{7,8}{8,8}D{9,7}", records(i).Kind, 0, 0, parameters.Count - first + 1, 0, "", "", "", 0, de + 1))
            Next
            Dim summary As String = Nothing
            Dim bytes = Encoding.Latin1.GetBytes(String.Join(vbCrLf, lines.Concat(directory1).Concat(parameters)) & vbCrLf)
            Dim refused = False
            Try
                Dim document = IgesDrawing.ToDocument(bytes, summary)
                Dim cut = document.Entities.Lines.ToList(), hole = document.Entities.Arcs.ToList()
                Expect(cut.Count = 4 AndAlso hole.Count = 2 AndAlso cut.Max(Function(item) item.StartPoint.X) = 80 AndAlso cut.Max(Function(item) item.StartPoint.Y) = 40, "IGES-plaat: " & summary)
                Expect(hole.All(Function(item) Math.Abs(item.Radius - 5) < 0.0001 AndAlso Math.Abs(item.Center.X - 20) < 0.0001 AndAlso Math.Abs(item.Center.Y - 20) < 0.0001) AndAlso
                       Math.Abs(hole.Sum(Function(item) (item.EndAngle - item.StartAngle + 360) Mod 360) - 360) < 0.001, "IGES-plaadi ava")
                Expect(summary.Contains("mudeli paksus 3 mm"), summary)
            Catch ex As InvalidDataException
                refused = True
            End Try
            Expect(refused = bent, "IGES-kehana " & If(bent, "kaldu tahuga mudel ei ole tasane plaat", "plaat peab avanema"))
        Next
    End Sub
End Module
