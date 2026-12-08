Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports DxfSorter.Bending
Imports netDxf
Imports netDxf.Entities

' Lahtilaotus ilma paindejoonteta (FlatBlank) ja joonise tekstist loetud andmed (DrawingFacts).
' Failid on sünteetilised: kliendijooniseid repo'sse ei panda.
Friend Module FlatBlankRegression

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "dxf-blank-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Directory.CreateDirectory(folder)
        Try
            Blank(folder)
            SheetFrame(folder)
            Facts()
            ProfilePlausibility()
            Console.WriteLine("PASS: lahtilaotus ilma paindejoonteta — kontuur splainidega (kaarteks), avad, mõõt väikseima ristkülikuna, " &
                              "lõike-DXF ja joonislehe äratundmine; joonise tekstist paksus, laotuse mõõt, raadiused, nurgad ja avad; joonislehe profiili paksuse kontroll.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub

    ''' <summary>Joonislehelt leitud juhuslik "leht" ei tohi profiiliks minna, kui joonisel on paksus kirjas.</summary>
    Private Sub ProfilePlausibility()
        Dim thin As New DetectedProfile With {.Thickness = 0.81}
        Dim right As New DetectedProfile With {.Thickness = 5}
        Dim scaled As New DetectedProfile With {.Thickness = 2.5}
        Dim all As New List(Of DetectedProfile) From {thin, right, scaled}
        Dim facts = DrawingFacts.FromText("t=5 SCALE: 1:2")
        Dim kept = BendProfileDetector.MatchingThickness(all, facts)
        ' 5 mm klapib 1:1, 2,5 mm klapib mõõtkavaga 1:2, 0,81 mm ei klapi kummalgi moel.
        Expect(kept.Count = 2 AndAlso kept.Contains(right) AndAlso kept.Contains(scaled), "Joonise paksusega klappivaid: " & kept.Count)
        Expect(BendProfileDetector.MatchingThickness(all, DrawingFacts.FromText("")).Count = 3, "Ilma joonise paksuseta ei tohi midagi välja jääda.")
        Expect(BendProfileDetector.MatchingThickness(New List(Of DetectedProfile) From {thin}, facts).Count = 0, "0,81 mm leht jäi alles.")
    End Sub

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.05) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    ''' <summary>Laotus 300 × 100 mm: kaks R10 nurka kaarena, üks R10 nurk splainina (nagu SolidWorksi laotuses) ja kaks ava.</summary>
    Private Sub Blank(folder As String)
        Dim blankPath = Path.Combine(folder, "laotus.dxf")
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        ' Alumine serv, parem serv ja ülemine serv; vasak ülemine nurk on R10 kaar, vasak alumine R10 splain.
        document.Entities.Add(New Line(New Vector2(10, 0), New Vector2(300, 0)))
        document.Entities.Add(New Line(New Vector2(300, 0), New Vector2(300, 100)))
        document.Entities.Add(New Line(New Vector2(300, 100), New Vector2(10, 100)))
        document.Entities.Add(New Arc(New Vector2(10, 90), 10, 90, 180))
        document.Entities.Add(New Line(New Vector2(0, 90), New Vector2(0, 10)))
        ' Splain R10 kaare asemel: kontrollpunktid kaarel (0,10) → (10,0), nii nagu CAD laotuse nurga ekspordib.
        Dim points As New List(Of Vector2)
        For step10 = 0 To 10
            Dim angle = Math.PI + step10 / 10.0 * Math.PI / 2
            points.Add(New Vector2(10 + 10 * Math.Cos(angle), 10 + 10 * Math.Sin(angle)))
        Next
        document.Entities.Add(New Spline(points.Select(Function(p) New Vector3(p.X, p.Y, 0)).ToList()))
        document.Entities.Add(New Circle(New Vector2(50, 50), 4))
        document.Entities.Add(New Circle(New Vector2(250, 50), 4))
        Using stream As New FileStream(blankPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            Expect(document.Save(stream), "Sünteetilist laotust ei saanud kirjutada.")
        End Using

        Dim blank = FlatBlank.Load(blankPath)
        Expect(Near(blank.Length, 300) AndAlso Near(blank.Width, 100), "Laotuse mõõt: " & blank.Length.ToString("0.##", CultureInfo.InvariantCulture) &
               " × " & blank.Width.ToString("0.##", CultureInfo.InvariantCulture))
        Expect(Near(blank.BoxLength, 300) AndAlso Near(blank.BoxWidth, 100), "Telgedega mõõt: " & blank.BoxLength.ToString("0.##", CultureInfo.InvariantCulture))
        Expect(blank.Holes.Count = 2 AndAlso blank.Holes.All(Function(h) Near(h.Diameter, 8)), "Avasid ei loetud: " & blank.Holes.Count)
        Expect(blank.SplinesAsArcs = 1 AndAlso blank.SplinesAsLines = 0, "Splain ei asendunud kaarega: " & blank.SplinesAsArcs & "/" & blank.SplinesAsLines)
        ' Pindala: 300 × 100 miinus neli nurka ei ole täpne, aga avad peavad maha minema.
        Expect(blank.Area > 29000 AndAlso blank.Area < 30000, "Laotuse pindala: " & blank.Area.ToString("0", CultureInfo.InvariantCulture))

        Dim target = blank.WriteCutDxf(folder, "laotus")
        Expect(File.Exists(target), "Lõike-DXF jäi kirjutamata.")
        Dim written = DxfDocument.Load(target)
        Expect(written.Entities.Circles.Count() = 2, "Lõike-DXF-is ei ole avasid.")
        Expect(written.Entities.Splines.Count() = 0, "Lõike-DXF-i jäi splain.")
        Dim again = FlatBlank.Load(target)
        Expect(Near(again.Length, blank.Length) AndAlso Near(again.Width, blank.Width) AndAlso again.Holes.Count = 2,
               "Lõike-DXF loeti teisiti: " & again.Describe())
        Try
            blank.WriteCutDxf(folder, "laotus")
            Expect(False, "Olemasolev lõike-DXF kirjutati üle.")
        Catch ex As IOException
        End Try
    End Sub

    ''' <summary>A3 raam ei ole laotus: väliskontuur on paber, mitte detail.</summary>
    Private Sub SheetFrame(folder As String)
        Dim sheetPath = Path.Combine(folder, "joonisleht.dxf")
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Entities.Add(New Line(New Vector2(0, 0), New Vector2(420, 0)))
        document.Entities.Add(New Line(New Vector2(420, 0), New Vector2(420, 297)))
        document.Entities.Add(New Line(New Vector2(420, 297), New Vector2(0, 297)))
        document.Entities.Add(New Line(New Vector2(0, 297), New Vector2(0, 0)))
        Using stream As New FileStream(sheetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            Expect(document.Save(stream), "Sünteetilist joonislehte ei saanud kirjutada.")
        End Using
        Try
            FlatBlank.Load(sheetPath)
            Expect(False, "A3 raami loeti laotuseks.")
        Catch ex As InvalidDataException
            Expect(ex.Message.Contains("joonisleht"), "Joonislehe teade: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Joonise tekst (sünteetiline nurgatempel ja märkused) → paksus, laotuse mõõt, materjal, raadiused, nurgad, avad.</summary>
    Private Sub Facts()
        Dim text = "ITEM NO. QTY. DESCRIPTION MATERIAL MASS 1 1 PL, 5 x 500 x 120 S235JR 1.2 " &
                   "t=5 R8 92° 170° 2 x 11 THRU ALL DOWN 92° SCALE: 1:2 FLAT PATTERN A3"
        Dim facts = DrawingFacts.FromText(text)
        Expect(Near(facts.Thickness, 5, 0.001), "Paksus: " & facts.Thickness)
        Expect(Near(facts.FlatLength, 500, 0.001) AndAlso Near(facts.FlatWidth, 120, 0.001), "Laotuse mõõt: " & facts.FlatLength & " × " & facts.FlatWidth)
        Expect(facts.MaterialToken.StartsWith("S235", StringComparison.OrdinalIgnoreCase), "Materjali tähis: " & facts.MaterialToken)
        Expect(facts.Radii.Count = 1 AndAlso Near(facts.Radii(0), 8, 0.001), "Raadiused: " & String.Join(", ", facts.Radii))
        Expect(facts.Angles.Count = 2 AndAlso Near(facts.Angles(0), 92, 0.001) AndAlso Near(facts.Angles(1), 170, 0.001),
               "Nurgad: " & String.Join(", ", facts.Angles))
        Expect(facts.HoleDiameters.Count = 1 AndAlso Near(facts.HoleDiameters(0), 11, 0.001), "Avad: " & String.Join(", ", facts.HoleDiameters))
        Expect(Near(facts.DrawingScale, 2, 0.001), "Mõõtkava: " & facts.DrawingScale)
        Expect(facts.HasDirectionWords AndAlso facts.MentionsFlatPattern, "Suuna- ja laotusemärge jäid leidmata.")
        Expect(facts.Describe().Contains("paksus"), "Kokkuvõte: " & facts.Describe())
        Dim empty = DrawingFacts.FromText("")
        Expect(Not empty.Any AndAlso empty.Describe().Contains("ei leitud"), "Tühi tekst: " & empty.Describe())
    End Sub
End Module
