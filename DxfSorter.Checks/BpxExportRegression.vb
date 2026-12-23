Imports System.IO
Imports System.Xml.Linq
Imports DxfSorter.Bending
Imports DxfSorter.StepImport
Imports netDxf
Imports netDxf.Entities

''' <summary>Xpert 320 pingi programm (.bpx, BBX 1.0) sünteetilisest Z-detailist: lahtilaotus jagatakse painde joontel pindadeks,
''' ava läbiv paine on põhijoon ja CommonLines-i tükid (pikkus kogu ulatus), suund on lehe asendis (SheetHandling 0 = üles, 3 = alla),
''' nurk on sisenurk, telgi ei kirjutata, tööriistajaam on tükkidega; ka mõõtudest profiil annab programmi.</summary>
Friend Module BpxExportRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Bpx-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Dim savedRules = BendRules.Active
        Try
            Const thickness As Double = 1.5
            ' 160 × 50, ava 80…110 × 15…35 keskmises ääres, auk Ø6 servas.
            Dim flat = Path.Combine(folder, "laotus.dxf")
            Dim doc As New DxfDocument(Header.DxfVersion.AutoCad2010)
            Dim corners = {New Vector2(0, 0), New Vector2(160, 0), New Vector2(160, 50), New Vector2(0, 50)}
            Dim window = {New Vector2(80, 15), New Vector2(110, 15), New Vector2(110, 35), New Vector2(80, 35)}
            For i = 0 To 3
                doc.Entities.Add(New Line(corners(i), corners((i + 1) Mod 4)))
                doc.Entities.Add(New Line(window(i), window((i + 1) Mod 4)))
            Next
            doc.Entities.Add(New Circle(New Vector2(145, 25), 3))
            doc.Save(flat)
            Dim blank = FlatBlank.Load(flat)
            Dim marks As New List(Of DrawingBendMark) From {
                New DrawingBendMark With {.X1 = 20, .Y1 = 0, .X2 = 20, .Y2 = 50, .Angle = 90, .Radius = 2, .Up = True},
                New DrawingBendMark With {.X1 = 70, .Y1 = 0, .X2 = 70, .Y2 = 50, .Angle = 30, .Radius = 2, .Up = False},
                New DrawingBendMark With {.X1 = 125, .Y1 = 0, .X2 = 125, .Y2 = 50, .Angle = 90, .Radius = 2, .Up = False}}
            Dim stepFile = Path.Combine(folder, "z.step")
            If BentSolidStep.Write(stepFile, "z", blank.Contour, blank.Holes, marks, thickness, Nothing, blank.Cutouts) <= 0 Then Throw New Exception("Z-detaili tahkis peab tekkima.")
            Dim model = SheetMetalModel.Load(stepFile)
            Dim data = BystronicData.LoadEmbedded()
            BendRules.Active = BendRules.LoadEmbedded()
            Dim setup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "DC01"), .Thickness = thickness, .Machine = PressBrakeMachine.Xpert320Name,
                .Die = data.Dies.First(Function(d) d.Name = "V16-85"), .Punch = data.Punches.First(Function(p) p.Name = "P05SR-175")}
            Dim shop = StepBending.ShopPattern(model, setup)
            If shop.Bends.Count <> 3 Then Throw New Exception("STEP-is peab olema 3 painet, leiti " & shop.Bends.Count.ToString())
            Dim bends = shop.Bends.Select(Function(b) New BpxBend With {.BendIndex = b.Index, .Angle = b.Angle, .Up = b.Up, .Deduction = b.Deduction, .Tons = b.RequiredTons}).ToList()

            Dim dxf = StepFlatExport.Export(shop.Pattern, folder, "z", True)
            Dim program = Path.ChangeExtension(dxf, ".bpx")
            Dim part = BpxExport.Write(program, shop.Pattern, bends, New BpxSettings With {.Name = "z", .Thickness = thickness,
                .Material = BpxExport.MachineMaterial("DC01"), .UpperTool = setup.Punch.Name, .LowerTool = setup.Die.Name})
            If part.Surfaces.Count <> 4 OrElse part.Lines.Count <> 3 Then Throw New Exception("Z-detail: oodati 4 pinda ja 3 joont, saadi " & part.Surfaces.Count.ToString() & " / " & part.Lines.Count.ToString())
            If part.Surfaces.Sum(Function(s) s.Holes.Count) <> 2 Then Throw New Exception("Ava ja auk peavad olema pindade avad.")
            If File.Exists(program) = False OrElse Not File.Exists(dxf) Then Throw New Exception("DXF ja .bpx peavad olema samas kaustas.")

            Dim root = XDocument.Load(program).Root
            Dim bendPart = root.Element("BendPart")
            If root.Name.LocalName <> "BBX" OrElse bendPart.Attribute("ReducedGeometry").Value <> "1" Then Throw New Exception(".bpx päis on vale.")
            Dim refs = bendPart.Elements("BOSRef").ToDictionary(Function(e) e.Attribute("refname").Value, Function(e) e.Attribute("objname").Value)
            If refs("Material") <> "By Steel" OrElse refs("Machine") <> BpxExport.Xpert320Machine OrElse refs("LowerTool") <> "V16-85" Then Throw New Exception(".bpx materjal, pink või matriits on vale.")
            ' 1.13.84: tööriistajaam tükkidega, et pink näitaks tööriistu; painded viitavad jaamale ja on templi keskel.
            Dim station = bendPart.Element("ToolSetups").Elements("BendToolSetup").Elements("ToolStations").Elements("BendToolStation").Single()
            Dim figure = Function(e As XElement, name As String) Double.Parse(e.Attribute(name).Value, Globalization.CultureInfo.InvariantCulture)
            For Each side In {"Upper", "Lower"}
                If Math.Abs(station.Element(side & "Segments").Elements("BendToolSegment").Sum(Function(x) figure(x, "Length")) - figure(station, side & "Length")) > 0.001 OrElse figure(station, side & "Length") < 49.5 Then Throw New Exception("Tööriista tükid peavad katma painde ja andma jaama pikkuse.")
            Next
            If Math.Abs(figure(station, "UpperLeftPos") + figure(station, "UpperLength") / 2 - figure(station, "LowerLeftPos") - figure(station, "LowerLength") / 2) > 0.001 Then Throw New Exception("Tempel ja matriits peavad olema samal keskel.")
            For Each p In bendPart.Element("Processes").Elements("BendProcess")
                If Not p.Elements("BOSRef").Any(Function(x) x.Attribute("refname").Value = "ToolStation" AndAlso x.Attribute("_ID").Value = station.Attribute("_ID").Value) OrElse
                   Math.Abs(figure(p, "ToolStationOffset") - (figure(station, "UpperLength") - figure(p, "BendLength")) / 2) > 0.001 Then Throw New Exception("Paine peab viitama tööriistajaamale ja olema selle keskel.")
            Next
            Dim wideStation = BpxToolStation.ForTools("P12R-110-R05", "V80-80", 250, True)
            If wideStation.UpperLength <> 375 OrElse wideStation.LowerLength <> 1030 OrElse wideStation.UpperLeft <> 1850 Then Throw New Exception("Jaama paigutus: tempel 375 kohal 1850, matriits 1030.")
            If BpxToolStation.ForTools("P", "V", 50, True) IsNot Nothing Then Throw New Exception("Tundmatule tööriistale jaama ei kirjutata.")
            Dim processes = bendPart.Element("Processes").Elements("BendProcess").ToList()
            Dim handling = processes.Select(Function(p) p.Attribute("SheetHandling").Value & "@" & p.Attribute("BendAngle").Value).ToList()
            ' Lahtilaotus on STEP-i põhitahu poolt vaadatuna ja suunad selle vaate järgi: 30° paine ja ühe 90° suund on samad, teise 90° oma vastupidine.
            Dim shallow = handling.Where(Function(h) h.EndsWith("@150")).ToList()
            Dim right = handling.Where(Function(h) h.EndsWith("@90")).ToList()
            If shallow.Count <> 1 OrElse right.Count <> 2 OrElse right(0) = right(1) OrElse Not right.Contains(shallow(0).Replace("@150", "@90")) OrElse
               handling.Any(Function(h) Not h.StartsWith("0@") AndAlso Not h.StartsWith("3@")) Then
                Throw New Exception("Suund ja sisenurk: oodati sisenurgad 90/150/90 ja asendid 0 (üles) / 3 (alla) Z-detaili järgi, saadi " & String.Join(", ", handling))
            End If
            For Each b In shop.Bends
                Dim process = processes(part.Lines.FindIndex(Function(l) l.Bend.BendIndex = b.Index))
                If process.Attribute("SheetHandling").Value <> If(b.Up, "0", "3") Then Throw New Exception("SheetHandling peab tulema painde suunast (Up = 0, alla = 3).")
            Next
            If processes.Any(Function(p) p.Attribute("AxisPosition").Value.Split(","c).Length <> 82 OrElse p.Attribute("AxisPosition").Value.Split(","c).Any(Function(v) v <> "0")) Then
                Throw New Exception("Telgede väärtusi ei kirjutata (82 nulli): need arvutab pink.")
            End If
            Dim lines = bendPart.Element("Lines").Elements("BendLine").ToList()
            Dim ded = lines.Select(Function(l) Double.Parse(l.Attribute("LengthReduction").Value, Globalization.CultureInfo.InvariantCulture)).ToList()
            For Each b In bends
                If Not ded.Any(Function(d) Math.Abs(d - b.Deduction) < 0.000001) Then Throw New Exception("LengthReduction peab olema lahtilaotuse mahaarvamine.")
            Next
            Dim again = False
            Try
                BpxExport.Write(program, shop.Pattern, bends, New BpxSettings With {.Thickness = thickness, .UpperTool = "P", .LowerTool = "V"})
            Catch ex As IOException
                again = True
            End Try
            If Not again Then Throw New Exception("Olemasolevat .bpx-i ei tohi üle kirjutada.")

            ' Ava läbiv paine (lahtilaotus käsitsi): joon kahes tükis, .bpx-is põhijoon ja CommonLines-i tükk, pikkus kogu ulatus (nagu pingi enda programmides).
            Dim crossing As New FlatPattern With {.Thickness = 2, .IsMerged = True, .MinX = 0, .MinY = 0, .MaxX = 160, .MaxY = 50}
            Dim outer As New FlatLoop
            For Each c In {(0.0, 0.0), (160.0, 0.0), (160.0, 50.0), (0.0, 50.0)}
                outer.Vertices.Add(New FlatVertex(c.Item1, c.Item2))
            Next
            Dim slot As New FlatLoop
            For Each c In {(40.0, 15.0), (40.0, 35.0), (100.0, 35.0), (100.0, 15.0)}
                slot.Vertices.Add(New FlatVertex(c.Item1, c.Item2))
            Next
            crossing.Contours.Add(outer) : crossing.Holes.Add(slot)
            crossing.BendLines.Add(New FlatBendLine With {.X1 = 70, .Y1 = 0, .X2 = 70, .Y2 = 15, .Angle = 30, .Up = True, .BendIndex = 0})
            crossing.BendLines.Add(New FlatBendLine With {.X1 = 70, .Y1 = 35, .X2 = 70, .Y2 = 50, .Angle = 30, .Up = True, .BendIndex = 0})
            Dim crossed = BpxExport.Split(crossing, {New BpxBend With {.BendIndex = 0, .Angle = 30, .Up = True, .Deduction = 0.5}})
            If crossed.Surfaces.Count <> 2 OrElse crossed.Lines.Count <> 1 Then Throw New Exception("Ava läbiv paine: 2 pinda ja 1 joon.")
            Dim cut = crossed.Lines(0)
            If Math.Abs(cut.Length - 50) > 0.001 OrElse cut.Pieces.Count <> 2 OrElse cut.Pieces.Any(Function(p) Math.Abs(Math.Abs(p.Y2 - p.Y1) - 15) > 0.001) Then Throw New Exception("Ava läbiv paine: ulatus 50 mm, kaks 15 mm tükki.")
            If crossed.Surfaces.Any(Function(s) s.Holes.Count > 0 OrElse s.Outer.Vertices.Count <> 8) Then Throw New Exception("Ava läbi painde peab jääma pindade kontuuri (sälk), mitte avaks.")
            If Math.Abs(crossed.Surfaces.Sum(Function(s) s.Area) - (160 * 50 - 60 * 20)) > 0.01 Then Throw New Exception("Pinnad peavad katma materjali.")

            ' Ava üle kahe painde (22.12.2026): pind painete vahel on kahes osas, painde tükkidel on eri pinnad.
            Dim twoBends As New FlatPattern With {.Thickness = 2, .IsMerged = True, .MinX = 0, .MinY = 0, .MaxX = 160, .MaxY = 50}
            twoBends.Contours.Add(outer) : twoBends.Holes.Add(slot)
            For i = 0 To 1
                Dim x = If(i = 0, 55.0, 85.0)
                twoBends.BendLines.Add(New FlatBendLine With {.X1 = x, .Y1 = 0, .X2 = x, .Y2 = 15, .Angle = 30, .Up = True, .BendIndex = i})
                twoBends.BendLines.Add(New FlatBendLine With {.X1 = x, .Y1 = 35, .X2 = x, .Y2 = 50, .Angle = 30, .Up = True, .BendIndex = i})
            Next
            Dim wideFile = Path.Combine(Path.GetDirectoryName(program), "ava-ule-kahe-painde.bpx")
            Dim widePart = BpxExport.Write(wideFile, twoBends, {New BpxBend With {.BendIndex = 0, .Angle = 30, .Up = True, .Deduction = 0.5}, New BpxBend With {.BendIndex = 1, .Angle = 30, .Up = True, .Deduction = 0.5}},
                                           New BpxSettings With {.Thickness = 2, .UpperTool = "P", .LowerTool = "V"})
            If widePart.Surfaces.Count <> 4 OrElse widePart.Lines.Any(Function(l) l.Pieces.Count <> 2 OrElse (l.Pieces(0).Left = l.Pieces(1).Left AndAlso l.Pieces(0).Right = l.Pieces(1).Right)) Then Throw New Exception("Ava üle kahe painde: 4 pinda, painde tükkidel eri pinnad.")
            Dim wideXml = XDocument.Load(wideFile).Root.Element("BendPart")
            For Each mainLine In wideXml.Element("Lines").Elements("BendLine")
                Dim common = mainLine.Element("CommonLines").Elements("BendLine").ToList()
                Dim macroOf = Function(e As XElement) e.Elements().First(Function(x) x.Attribute("refname")?.Value = "RelatedMacro").Attribute("_ID").Value
                If common.Count <> 1 OrElse macroOf(common(0)) <> macroOf(mainLine) OrElse common(0).Attribute("_ID").Value = mainLine.Attribute("_ID").Value Then Throw New Exception("CommonLines: teine tükk sama makroga, oma ID-ga.")
            Next
            If wideXml.Element("Processes").Elements("BendProcess").Count() <> 2 Then Throw New Exception("Ava üle kahe painde: üks protsess painde kohta.")
            Dim wideBack = BpxImport.ReadProfile(wideFile)
            If wideBack.Sides.Length <> 3 OrElse Math.Abs(wideBack.Length - 50) > 0.001 Then Throw New Exception("Ava üle kahe painde: tagasi lugedes 3 külge, pikkus 50.")

            ' Mõõtudest profiil (U 50/100/50): ristkülik ja kaks joont.
            Dim profile As New FlatResult With {.FlatLength = 194, .BendLines = {48.5, 145.5}, .Angles = {90.0, 90.0}, .Ups = {True, True}, .Thickness = 2,
                .Bends = {New BendValue With {.Deduction = 3}, New BendValue With {.Deduction = 3}}}
            Dim fromProfile = BpxExport.ProfilePattern(profile, 100)
            Dim profilePart = BpxExport.Split(fromProfile.Pattern, fromProfile.Bends)
            If profilePart.Surfaces.Count <> 3 OrElse profilePart.Lines.Any(Function(l) Math.Abs(l.Length - 100) > 0.001) Then Throw New Exception("Profiili programm: 3 pinda ja 100 mm jooned.")
            If BpxExport.MachineMaterial("1.4301") <> "By Stainless" OrElse BpxExport.MachineMaterial("AW5754") <> "By Aluminium" OrElse BpxExport.MachineMaterial("S355MC") <> "S355MC" Then
                Throw New Exception("Materjali nimi pingi andmebaasis on vale.")
            End If
            ' Pingi nimed: kõrgusadapter nimest ära, Xpert 150 matriitsile kraadimärk, Xpert 150 materjal margi nimega.
            Dim big = BpxExport.SettingsFor(PressBrakeMachine.Xpert320Name, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 1.5,
                .Die = data.Dies.First(Function(d) d.Name = "V10S-30 H105"), .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}, "x")
            If big.LowerTool <> "V10S-30" OrElse big.Machine <> BpxExport.Xpert320Machine OrElse big.Notes.Count <> 0 Then Throw New Exception("Xpert 320 matriits peab olema V10S-30 (ilma H105), saadi [" & big.LowerTool & "]")
            Dim stainless = data.Materials.First(Function(m) m.Name = "1.4401")
            Dim smallSetup As New BendSetup With {.Material = stainless, .Thickness = 1.5, .Machine = PressBrakeMachine.Xpert150Name,
                .Die = data.Dies.First(Function(d) d.Name = "V10-30"), .Punch = data.Punches.First(Function(p) p.Name = "P02R-175")}
            Dim small = BpxExport.SettingsFor(PressBrakeMachine.Xpert150Name, smallSetup, "u")
            If small.LowerTool <> "V10-30°" OrElse small.Material <> "1.4401" OrElse small.Machine <> BpxExport.Xpert150Machine Then Throw New Exception("Xpert 150 nimed: V10-30°, 1.4401, pink.")
            ' 1.13.51: pöördmatriits unibend_2 (Xpert 150 tööriistaandmed) on Painutuses valitav ja läheb programmi pingi nimega, ilma kraadimärgita.
            Dim rotary = data.Dies.FirstOrDefault(Function(d) d.Name = "unibend_2")
            If rotary Is Nothing OrElse Math.Abs(rotary.OpeningWidth - 13.5) > 0.001 OrElse Math.Abs(rotary.MaxLoad - 130) > 0.001 OrElse Math.Abs(rotary.MinBendAngle - 60) > 0.001 Then Throw New Exception("unibend_2: V13,5, 130 t/m, nurk ≥ 60°.")
            If BendTools.LoadEmbedded().FindDie("unibend_2") Is Nothing Then Throw New Exception("unibend_2 kontuur peab olema simulatsiooni jaoks olemas.")
            Dim rotaryProgram = BpxExport.SettingsFor(PressBrakeMachine.Xpert150Name, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "DC01"), .Thickness = 3,
                .Machine = PressBrakeMachine.Xpert150Name, .Die = rotary, .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}, "u")
            If rotaryProgram.LowerTool <> "unibend_2" OrElse rotaryProgram.Notes.Any(Function(n) n.Contains("Matriits")) Then Throw New Exception("Xpert 150 programm: matriits unibend_2 ilma kraadimärgi ja asenduseta, sai " & rotaryProgram.LowerTool)
            ' 1.13.52: kui ei saa painutada, on keeld koos põhjusega (paksus, pink, tööriista pikkus 940 mm, jõud, nurk).
            Dim rotaryCheck = Function(machine As String, thick As Double, length As Double, angle As Double)
                                  Dim s As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "DC01"), .Thickness = thick, .Machine = machine,
                                      .Die = rotary, .Punch = data.Punches.First(Function(p) p.Name = "P07R-175"), .Inventory = ToolInventory.BuiltIn}
                                  Dim rotaryPart = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 60, .BendAngle = angle}, New BendFlange With {.Length = 80}}, DimensionMode.Outer, s)
                                  Return BendCalculator.CheckMachine(rotaryPart, s, length)
                              End Function
            Dim fits = rotaryCheck(PressBrakeMachine.Xpert150Name, 3, 500, 90)
            If Not fits.CanBend Then Throw New Exception("unibend_2 t3 500 mm Xpert 150-l peab saama: " & String.Join(" / ", fits.Problems))
            Dim reasons As New Dictionary(Of String, BendCalculator.MachineVerdict) From {
                {"paksus", rotaryCheck(PressBrakeMachine.Xpert150Name, 4, 500, 90)}, {"pink", rotaryCheck(PressBrakeMachine.Xpert320Name, 3, 500, 90)},
                {"puudu", rotaryCheck(PressBrakeMachine.Xpert150Name, 3, 1200, 90)}, {"kuni", rotaryCheck(PressBrakeMachine.Xpert150Name, 3, 500, 135)}}
            For Each pair In reasons
                If pair.Value.CanBend OrElse Not pair.Value.Problems.Any(Function(p) p.Contains(pair.Key)) Then Throw New Exception("unibend_2 keeld '" & pair.Key & "' puudub: " & String.Join(" / ", pair.Value.Problems))
            Next
            ' Pingi nimekirjas puuduv Painutuse nimi: sama V-avaga matriits (nurgaga nimi ainult sama nurgaga), tempel ilma S-ita.
            Dim mapped = BpxExport.SettingsFor(PressBrakeMachine.Xpert150Name, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 1.5,
                .Die = data.Dies.First(Function(d) d.Name = "V10 Suur"), .Punch = data.Punches.First(Function(p) p.Name = "P05SR-175")}, "x")
            If mapped.LowerTool <> "V10-30°" OrElse mapped.UpperTool <> "P05R-175" Then Throw New Exception("Xpert 150: V10 Suur → V10-30°, P05SR-175 → P05R-175, saadi " & mapped.LowerTool & " / " & mapped.UpperTool)
            Dim acute = BpxExport.SettingsFor(PressBrakeMachine.Xpert150Name, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 3,
                .Die = data.Dies.First(Function(d) d.Name = "V24-30"), .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}, "x")
            If acute.LowerTool <> "V24-30°" OrElse Not acute.Notes.Any(Function(n) n.Contains("V24-30°")) Then Throw New Exception("V24-30 ei tohi saada V24-85°-ks.")
            Dim wide = BpxExport.SettingsFor(PressBrakeMachine.Xpert320Name, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 6,
                .Die = data.Dies.First(Function(d) d.Name = "V50-60  "), .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}, "x")
            If wide.LowerTool <> "V50-60  " Then Throw New Exception("Xpert 320 V50-60 nimi koos lõputühikutega.")
            ' 1.13.32: kõrgtugev või muu eriline materjal Xpert 320 programmis üldnimega → hoiatus; tavaline teras, roostevaba ja oma nimega S355MC mitte.
            Dim pairFor = Function(materialName As String, punchName As String, machineName As String, contours As BendTools) BpxExport.SettingsFor(machineName,
                New BendSetup With {.Material = If(data.Material(materialName), New BendMaterial With {.Name = materialName}), .Thickness = 3,
                    .Die = data.Dies.First(Function(d) d.Name = "V24-85"), .Punch = data.Punches.First(Function(p) p.Name = punchName)}, "x", contours)
            ' Domex 460, Alform 700ME ja Strenx 700: tabeliteta materjalid (nimi piisab). Alform on teras, mitte alumiinium (algab tähtedega AL).
            If BpxExport.MachineMaterial("Alform 700ME") <> "By Steel" OrElse BpxExport.MachineMaterial("AlMg3") <> "By Aluminium" OrElse BpxExport.MachineMaterial("ALU35") <> "By Aluminium" Then
                Throw New Exception("Alform peab minema pingi programmi terasena, alumiinium alumiiniumina.")
            End If
            For Each special In {"Hardox 500", "Hardox 400-450", "Weldox 900", "Domex 460", "Alform 700ME", "Strenx 700", "DX51D"}
                Dim hard = pairFor(special, "P07R-175", PressBrakeMachine.Xpert320Name, Nothing)
                If hard.Material <> "By Steel" OrElse hard.Notes.Where(Function(n) n.Contains("üldnimega By Steel") AndAlso n.Contains(special) AndAlso n.Contains("tagasivetrumise")).Count() <> 1 Then
                    Throw New Exception("Xpert 320: " & special & " üldnimega peab andma ühe hoiatuse, saadi " & hard.Material & ": " & String.Join(" | ", hard.Notes))
                End If
            Next
            For Each plain In {"DC01", "S235JR", "1.4301", "AW5754", "S355MC", "Weldox 700"}
                Dim usual = pairFor(plain, "P07R-175", PressBrakeMachine.Xpert320Name, Nothing)
                If usual.Notes.Any(Function(n) n.Contains("üldnimega")) Then Throw New Exception("Xpert 320: " & plain & " ei tohi anda üldnime hoiatust: " & String.Join(" | ", usual.Notes))
            Next
            If pairFor("Hardox 500", "P07R-175", PressBrakeMachine.Xpert150Name, Nothing).Notes.Any(Function(n) n.Contains("üldnimega")) OrElse
               BpxExport.GenericMaterialNote("Strenx 700", "By Steel", "Xpert 320") = "" OrElse BpxExport.GenericMaterialNote("Strenx 700", "Weldox 700", "Xpert 320") <> "" Then
                Throw New Exception("Üldnime hoiatus: ainult üldnimega (By …) programmis.")
            End If
            ' 1.13.32: templi asendus nime pere järgi – märkus võrdleb tööriistaandmete raadiust ja kõrgust ega väida enam alati "sama raadius".
            Dim contourData = BendTools.LoadEmbedded()
            Dim swapNote = Function(punchName As String, machineName As String, contours As BendTools) pairFor("DC01", punchName, machineName, contours).Notes.FirstOrDefault(Function(n) n.StartsWith("Tempel "))
            Dim sameTool = swapNote("P05SR-155", PressBrakeMachine.Xpert320Name, contourData)
            If sameTool Is Nothing OrElse Not sameTool.Contains("P05R-155") OrElse Not sameTool.Contains("sama raadius r1") OrElse Not sameTool.Contains("sama kõrgus 155 mm") OrElse sameTool.Contains("ERINEB") Then
                Throw New Exception("Templi asendus sama raadiuse ja kõrgusega: " & sameTool)
            End If
            ' 1.13.84: P07SR-155 on Xpert 320 programmides olemas, seda ei asendata enam P07R-175-ga (kõrgus oleks 20 mm erinev).
            Dim kept = pairFor("DC01", "P07SR-155", PressBrakeMachine.Xpert320Name, contourData)
            If kept.UpperTool <> "P07SR-155" OrElse kept.Notes.Any(Function(x) x.StartsWith("Tempel ")) Then Throw New Exception("P07SR-155 peab jääma sama nimega: " & kept.UpperTool)
            Dim otherRadius = swapNote("P07SR-146 AQR6", PressBrakeMachine.Xpert320Name, contourData)
            If otherRadius Is Nothing OrElse Not otherRadius.Contains("ERINEB: raadius r6 → r3, kõrgus 146 → 175 mm") OrElse otherRadius.Contains("sama raadius") Then
                Throw New Exception("Templi asendus eri raadiusega ei tohi väita sama raadiust: " & otherRadius)
            End If
            Dim unknownSwap = swapNote("P07SR-146 AQR6", PressBrakeMachine.Xpert320Name, Nothing)
            If unknownSwap Is Nothing OrElse Not unknownSwap.Contains("ei saanud võrrelda") OrElse unknownSwap.Contains("sama raadius") OrElse unknownSwap.Contains("ERINEB") Then
                Throw New Exception("Templi asendus ilma tööriistaandmeteta: " & unknownSwap)
            End If
            If swapNote("P07R-175", PressBrakeMachine.Xpert320Name, contourData) IsNot Nothing Then Throw New Exception("Pingi nimekirjas olev tempel ei tohi anda asenduse märkust.")
            ' 1.13.32: Xpert 150 programmis on ainult välismõõdud. Kui lõike mahaarvamine erineb tabeliväärtusest üle 0,05 mm, tuleb märkus millimeetritega.
            Dim gapResult As New FlatResult With {.Thickness = 2,
                .Bends = {New BendValue With {.Deduction = 3.1, .Source = BendSource.VerifiedRecords}, New BendValue With {.Deduction = 3.33, .Source = BendSource.PressTable}, New BendValue With {.Deduction = 3.0, .Source = BendSource.VerifiedRecords}},
                .TableValues = {New BendValue With {.Deduction = 3.35, .Source = BendSource.PressTable}, New BendValue With {.Deduction = 3.35, .Source = BendSource.PressTable}, New BendValue With {.Deduction = 3.35, .Source = BendSource.PressTable}}}
            Dim gapNotes = BpxExport.ProfileDeductionNotes(gapResult)
            If gapNotes.Count <> 1 OrElse Not gapNotes(0).Contains("P1: pink arvutab 3,35 mm") OrElse Not gapNotes(0).Contains("lõige on tehtud 3,1 mm-ga") OrElse gapNotes(0).Contains("P2:") OrElse
               Not gapNotes(0).Contains("P3: pink arvutab 3,35 mm") OrElse Not gapNotes(0).Contains("Vahe kokku 0,62 mm jääb viimasesse äärde") Then
                Throw New Exception("Xpert 150 mahaarvamise vahe märkus: " & String.Join(" | ", gapNotes))
            End If
            gapResult.Bends = {New BendValue With {.Deduction = 3.31}, New BendValue With {.Deduction = 3.39}, New BendValue With {.Deduction = 3.35}}
            If BpxExport.ProfileDeductionNotes(gapResult).Count <> 0 OrElse BpxExport.ProfileDeductionNotes(Nothing).Count <> 0 OrElse BpxExport.ProfileDeductionNotes(New FlatResult()).Count <> 0 Then
                Throw New Exception("Kuni 0,05 mm vahe ja puuduvad väärtused ei anna märkust.")
            End If

            ' Mõõdetud Xpert 150 rida: 1.4401 t1,5 V10-30 + P02R-175 90° = 2,81 (U 20/50/20 → 84,38).
            Dim u = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 20, .BendAngle = 90, .Up = True},
                New BendFlange With {.Length = 50, .BendAngle = 90, .Up = True}, New BendFlange With {.Length = 20}}, DimensionMode.Outer, smallSetup)
            If Math.Abs(u.FlatLength - 84.38) > 0.001 Then Throw New Exception("1.4401 t1,5 V10 Xpert 150 laotus peab olema 84,38 (mõõdetud 2,81 painde kohta), saadi " & u.FlatLength.ToString("0.###"))
            ' Xpert 150 ilma pingi reata: pink arvutab DIN 6935 järgi, r = max(templi r, 0,2725·V) (pingi programmide tagapiiraja X-ist).
            ' S355MC 1,5 V10 + P07R-175 (r3): 90° 3,345, 21,8° 0,363; DC01 1 V10S + r3 tempel 2,59 nagu pingis.
            Dim dinSetup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "S355MC"), .Thickness = 1.5, .Machine = PressBrakeMachine.Xpert150Name,
                .Die = data.Dies.First(Function(d) d.Name = "V10 Suur"), .Punch = data.Punches.First(Function(p) p.Name = "P07R-175")}
            Dim dinL = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 60, .BendAngle = 90}, New BendFlange With {.Length = 40, .BendAngle = 21.8}, New BendFlange With {.Length = 30}}, DimensionMode.Outer, dinSetup)
            If Math.Abs(dinL.Bends(0).Deduction - 3.345) > 0.002 OrElse Math.Abs(dinL.Bends(1).Deduction - 0.363) > 0.002 OrElse dinL.Bends(0).Source <> BendSource.PressTable Then
                Throw New Exception("Xpert 150 DIN: oodati 3,345 / 0,363, saadi " & dinL.Bends(0).Deduction.ToString("0.###") & " / " & dinL.Bends(1).Deduction.ToString("0.###") & " " & dinL.Bends(0).Source.ToString())
            End If
            Dim dinThin = BendCalculator.Calculate({50.0, 50.0}, DimensionMode.Outer, New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "DC01"), .Thickness = 1,
                .Machine = PressBrakeMachine.Xpert150Name, .Die = data.Dies.First(Function(d) d.Name = "V10S-30"), .Punch = data.Punches.First(Function(p) p.Name = "P07R-250 - BY10258")})
            If Math.Abs(100 - dinThin.FlatLength - 2.59) > 0.002 Then Throw New Exception("Xpert 150 DIN DC01 1 V10S r3: oodati 2,59, saadi " & (100 - dinThin.FlatLength).ToString("0.###"))
            ' Xpert 320 ei muutu (pink kasutab BySofti tabelit).
            Dim big320 = BendCalculator.Calculate({50.0, 50.0}, DimensionMode.Outer, New BendSetup With {.Material = dinSetup.Material, .Thickness = 1.5, .Machine = PressBrakeMachine.Xpert320Name, .Die = dinSetup.Die, .Punch = dinSetup.Punch})
            If big320.Bends(0).Detail.Contains("DIN") Then Throw New Exception("DIN-arvutus on ainult Xpert 150 jaoks.")
            If Not data.ThicknessChoices(data.Materials.First(Function(m) m.Name = "1.4301")).Contains(1.5) Then Throw New Exception("1.4301 paksuste valikus peab olema 1,5 (sama pere kui 1.4401).")

            ' Xpert 150 programm: profiili lõik, märgiga nurgad, alla = lehe asend 2.
            Dim z = BpxExport.ProfileFrom(New FlatResult With {.OuterSegments = {20.0, 50.0, 20.0}, .Angles = {90.0, 90.0}, .Ups = {True, False}})
            Dim smallFile = Path.Combine(folder, "z150.bpx")
            BpxExport.WriteProfile(smallFile, z.Sides, z.Angles, 1780, small)
            Dim smallPart = XDocument.Load(smallFile).Root.Element("BendPart")
            Dim macros = smallPart.Descendants("BendMacro").Select(Function(m) m.Attribute("SideLength").Value & "@" & m.Attribute("DefAngle2").Value).ToList()
            Dim steps = smallPart.Descendants("BendProcess").Select(Function(p) p.Attribute("BendAngle").Value & "@" & p.Attribute("SheetHandling").Value).ToList()
            If String.Join(" ", macros) <> "20@90 50@-90 20@0" OrElse String.Join(" ", steps) <> "90@0 90@3" OrElse smallPart.Attribute("Version").Value <> "7.7.0" OrElse
               smallPart.Element("Sections").Element("BendSection").Attribute("BendLength").Value <> "1780" Then
                Throw New Exception("Xpert 150 profiil: oodati 20@90 50@-90 20@0 ja 90@0 90@3, saadi " & String.Join(" ", macros) & " / " & String.Join(" ", steps))
            End If
            ' Pink arvutab tagapiiraja selle järgi: BendEdge = painde number, DeltaXPos = makro külg (kõigil 1/50 andis X out of limits, error 1046).
            Dim edges = smallPart.Descendants("BendProcess").Select(Function(p) p.Attribute("BendEdge").Value & "/" & p.Attribute("DeltaXPos").Value).ToList()
            If String.Join(" ", edges) <> "1/20 2/50" Then Throw New Exception("Xpert 150 BendEdge/DeltaXPos: oodati 1/20 2/50, saadi " & String.Join(" ", edges))
            ' 1.17.0: kasutaja määratud painete järjekord. Protsessid jäävad paindejoonte järjekorda (BendEdge), järjekord on BendSeqOrder;
            ' tagasi lugedes tuleb sama järjekord, ilma kasutaja järjekorrata on see tühi.
            If String.Join(" ", smallPart.Descendants("BendProcess").Select(Function(p) p.Attribute("BendSeqOrder").Value)) <> "0 1" OrElse
               BpxImport.ReadProfile(smallFile).Order.Length <> 0 Then Throw New Exception("Ilma kasutaja järjekorrata peab BendSeqOrder olema 0 1 ja loetud järjekord tühi.")
            Dim hat = BpxExport.ProfileFrom(New FlatResult With {.OuterSegments = {20.0, 40.0, 60.0, 40.0}, .Angles = {90.0, 90.0, 90.0}, .Ups = {True, True, True}})
            Dim orderFile = Path.Combine(folder, "jarjekord150.bpx")
            small.BendOrder = New List(Of Integer) From {2, 0, 1}
            Try
                BpxExport.WriteProfile(orderFile, hat.Sides, hat.Angles, 500, small)
            Finally
                small.BendOrder = Nothing
            End Try
            Dim ordered = XDocument.Load(orderFile).Root.Element("BendPart").Descendants("BendProcess").
                Select(Function(p) p.Attribute("BendEdge").Value & ":" & p.Attribute("BendSeqOrder").Value).ToList()
            If String.Join(" ", ordered) <> "1:1 2:2 3:0" Then Throw New Exception("Kasutaja järjekord 3-1-2: oodati 1:1 2:2 3:0, saadi " & String.Join(" ", ordered))
            If String.Join(",", BpxImport.ReadProfile(orderFile).Order) <> "2,0,1" Then
                Throw New Exception("Kasutaja järjekord peab pingi programmist tagasi tulema: oodati 2,0,1, saadi " & String.Join(",", BpxImport.ReadProfile(orderFile).Order))
            End If
            If String.Join(",", BendOrdering.ArrangeBends({0, 1, 2, 3}, {2, 9, 0})) <> "2,0,1,3" OrElse String.Join(",", BendOrdering.MovedBend({0, 1, 2}, 2, 0)) <> "2,0,1" OrElse
               String.Join(",", BendOrdering.SequenceNumbers({5, 7, 9}, {9, 5})) <> "1,2,0" OrElse String.Join(",", BendOrdering.SequenceNumbers({5, 7, 9}, Nothing)) <> "0,1,2" Then
                Throw New Exception("Painete järjekorra abifunktsioonid (ArrangeBends, MovedBend, SequenceNumbers).")
            End If
            ' 1.18.0: järjekorra akna pilt – detail painutatuna sammuni. Järjekord 3-1-2-4, samm 2 pooleni: P3 valmis, P1 pool nurka,
            ' P2 ja P4 veel sirged; ilma sammuta (−1) on kõik painded lõppnurgaga.
            Dim stageAngles = BendOrdering.StageAngles({90.0, 45.0, 120.0, 60.0}, {2, 0, 1, 3}, 1, 0.5)
            If String.Join(" ", stageAngles.Select(Function(a) a.ToString("0.#", Globalization.CultureInfo.InvariantCulture))) <> "45 0 120 0" OrElse
               String.Join(" ", BendOrdering.StageAngles({90.0, 45.0}, {1, 0}, -1, 0.3)) <> "90 45" OrElse
               String.Join(" ", BendOrdering.StageAngles({90.0, 45.0}, {1, 0}, 0, 1)) <> "0 45" Then
                Throw New Exception("StageAngles: oodati 45 0 120 0, saadi " & String.Join(" ", stageAngles))
            End If
            ' Pildil lebab detail pikimal äärel: kübarprofiilil (30-60-140-60-30, P2 ja P3 üles, P1 ja P4 alla), kui tehtud on ainult P3,
            ' on keskmine äär (2) rõhtne nullist +X suunas, vasak pool veel sirge samal joonel ja parem pool tõuseb üles.
            Dim stagePart As New FlatResult With {.OuterSegments = {30.0, 60.0, 140.0, 60.0, 30.0}, .Angles = {90.0, 90.0, 90.0, 90.0}, .Ups = {False, True, True, False},
                .InnerRadius = 2, .KFactor = 0.42, .Thickness = 2}
            Dim stageProfile = BendGeometry.LevelProfileOn(BendGeometry.BuildProfile(stagePart, BendOrdering.StageAngles(stagePart.Angles, {2, 0, 1, 3}, 0, 1)), 2)
            Dim baseAt = stageProfile.SegmentFlange.IndexOf(2)
            Dim leftSide = Enumerable.Range(0, baseAt + 2).Select(Function(k) stageProfile.FaceA(k)).ToList()
            Dim lastPoint = stageProfile.FaceA(stageProfile.FaceA.Count - 1)
            If Math.Abs(stageProfile.FaceA(baseAt).X) > 0.000001 OrElse leftSide.Any(Function(p) Math.Abs(p.Y) > 0.000001) OrElse stageProfile.FaceA(baseAt + 1).X < 100 OrElse
               leftSide(0).X > -80 OrElse lastPoint.Y < 70 OrElse stageProfile.SegmentBend.Count <> stageProfile.FaceA.Count - 1 Then
                Throw New Exception("LevelProfileOn: alusäär peab olema rõhtne, tegemata painded sirged ja tehtud paine üles (lõpp-punkt y = " &
                                    lastPoint.Y.ToString("0.##", Globalization.CultureInfo.InvariantCulture) & ").")
            End If
            If BendGeometry.LevelProfileOn(stageProfile, 99) IsNot stageProfile Then Throw New Exception("LevelProfileOn: tundmatu äär peab jätma ristlõike muutmata.")
            If Not processes.Select(Function(p, k) p.Attribute("BendEdge").Value = (k + 1).ToString(Globalization.CultureInfo.InvariantCulture)).All(Function(ok) ok) Then
                Throw New Exception("Xpert 320 BendEdge peab olema protsessi järjekorranumber.")
            End If
            ' Xpert 150 profiil lahtilaotusest: Z-detail STEP-ist (3 paralleelset painet) ja ava läbiv paine (joon kahes tükis).
            Dim zProfile = BpxExport.ProfileFromPattern(shop.Pattern, bends)
            If Not zProfile.HasValue OrElse zProfile.Value.Sides.Length <> 4 OrElse Math.Abs(zProfile.Value.Length - 50) > 0.01 OrElse
               Math.Abs(zProfile.Value.Sides.Sum() - bends.Sum(Function(b) b.Deduction) - Math.Max(shop.Pattern.Width, shop.Pattern.Height)) > 0.01 Then
                Throw New Exception("Profiil lahtilaotusest: 4 külge, pikkus 50, välismõõdud − mahaarvamised = laotus.")
            End If
            Dim crossedProfile = BpxExport.ProfileFromPattern(crossing, {New BpxBend With {.BendIndex = 0, .Angle = 30, .Up = True, .Deduction = 0.5}})
            If Not crossedProfile.HasValue OrElse crossedProfile.Value.Sides.Length <> 2 OrElse Math.Abs(crossedProfile.Value.Sides.Min() - 70.25) > 0.001 OrElse Math.Abs(crossedProfile.Value.Sides.Max() - 90.25) > 0.001 Then
                Throw New Exception("Ava läbiv paine: profiil 70,25 / 90,25.")
            End If
            ' Teravnurk (paine üle 90°): pink mõõdab külje puutujani (Xpert 150 tagatugi: 1.4301 t1 V10 130° 2(DeltaXPos − X) = 0,48,
            ' teravnurgani oleks ~7,7). Programmi küljed ja LengthReduction on puutujani; lahtilaotus (küljed − mahaarvamised) ei muutu.
            Dim acuteSetup As New BendSetup With {.Material = data.Materials.First(Function(m) m.Name = "1.4301"), .Thickness = 1, .Machine = PressBrakeMachine.Xpert150Name,
                .Die = data.Dies.First(Function(d) d.Name = "V10-30"), .Punch = data.Punches.First(Function(p) p.Name = "P05R-155")}
            Dim acuteRes = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 21, .BendAngle = 130}, New BendFlange With {.Length = 137, .BendAngle = 90}, New BendFlange With {.Length = 45}}, DimensionMode.Outer, acuteSetup)
            Dim acuteProfile = BpxExport.ProfileFrom(acuteRes)
            Dim shift = (acuteRes.RadiusAt(0) + 1) * (Math.Tan(65 * Math.PI / 180) - 1)
            Dim pressV = acuteRes.Bends.Select(Function(b, i) BpxExport.PressDeduction(New BpxBend With {.Angle = acuteRes.Angles(i), .Deduction = b.Deduction, .InnerRadius = acuteRes.RadiusAt(i)}, 1)).ToList()
            If Math.Abs(acuteProfile.Sides(0) - (21 - shift)) > 0.001 OrElse Math.Abs(acuteProfile.Sides(1) - (137 - shift)) > 0.001 OrElse Math.Abs(acuteProfile.Sides(2) - 45) > 0.001 OrElse
               Math.Abs(pressV(0) - (acuteRes.Bends(0).Deduction - 2 * shift)) > 0.001 OrElse Math.Abs(pressV(1) - acuteRes.Bends(1).Deduction) > 0.0001 OrElse
               Math.Abs(acuteProfile.Sides.Sum() - pressV.Sum() - acuteRes.FlatLength) > 0.001 OrElse Not (pressV(0) < 2) Then
                Throw New Exception("Teravnurk pingi mõõdus: küljed " & String.Join(" | ", acuteProfile.Sides.Select(Function(x) x.ToString("0.###"))) & ", mahaarvamine " & pressV(0).ToString("0.###"))
            End If
            Dim acutePattern = BpxExport.ProfilePattern(acuteRes, 100)
            Dim acuteFile = Path.Combine(folder, "acute320.bpx")
            BpxExport.Write(acuteFile, acutePattern.Pattern, acutePattern.Bends, BpxExport.SettingsFor(PressBrakeMachine.Xpert320Name, acuteSetup, ""))
            Dim reductions = XDocument.Load(acuteFile).Descendants("BendLine").Select(Function(l) Double.Parse(l.Attribute("LengthReduction").Value, Globalization.CultureInfo.InvariantCulture)).OrderBy(Function(x) x).ToList()
            If reductions.Count <> 2 OrElse Math.Abs(reductions(0) - pressV(0)) > 0.001 OrElse Math.Abs(reductions(1) - pressV(1)) > 0.001 Then
                Throw New Exception("Xpert 320 LengthReduction teravnurgal puutujani: " & String.Join(" | ", reductions))
            End If
            Dim fromAcute = BpxExport.ProfileFromPattern(acutePattern.Pattern, acutePattern.Bends)
            If Not fromAcute.HasValue OrElse Math.Min(fromAcute.Value.Sides.Zip(acuteProfile.Sides, Function(a, b) Math.Abs(a - b)).Max(), fromAcute.Value.Sides.Reverse().Zip(acuteProfile.Sides, Function(a, b) Math.Abs(a - b)).Max()) > 0.01 Then
                Throw New Exception("Teravnurk: profiil lahtilaotusest peab andma samad pingi küljed: " & If(fromAcute.HasValue, String.Join(" | ", fromAcute.Value.Sides.Select(Function(x) x.ToString("0.###"))), "puudub") & " vs " & String.Join(" | ", acuteProfile.Sides.Select(Function(x) x.ToString("0.###"))))
            End If
            ' 1.17.0: väljalõigatud keel (U-pilu), painded keele juurel ja keskel, lisaks üks paine üle detaili. Keele juure joone teine
            ' pool on põhipind, mille sisse jääb ka U-ava.
            Dim tongue As New FlatPattern With {.IsMerged = True, .Thickness = 1, .MaxX = 200, .MaxY = 60}
            Dim loopOf = Function(coords As Double()) As FlatLoop
                             Dim result As New FlatLoop
                             For i = 0 To coords.Length - 1 Step 2
                                 result.Vertices.Add(New FlatVertex(coords(i), coords(i + 1)))
                             Next
                             Return result
                         End Function
            tongue.Contours.Add(loopOf({0.0, 0, 200, 0, 200, 60, 0, 60}))
            tongue.Holes.Add(loopOf({39.0, 50, 120, 50, 120, 10, 39, 10, 39, 15, 100, 15, 100, 45, 39, 45}))
            tongue.Holes.Add(loopOf({83.0, 27, 87, 27, 87, 33, 83, 33}))
            tongue.BendLines.Add(New FlatBendLine With {.X1 = 40, .Y1 = 15, .X2 = 40, .Y2 = 45, .Angle = 90, .Up = True, .BendIndex = 0})
            tongue.BendLines.Add(New FlatBendLine With {.X1 = 70, .Y1 = 45, .X2 = 70, .Y2 = 15, .Angle = 90, .Up = False, .BendIndex = 1})
            tongue.BendLines.Add(New FlatBendLine With {.X1 = 160, .Y1 = 0, .X2 = 160, .Y2 = 60, .Angle = 90, .Up = True, .BendIndex = 2})
            Dim tonguePart = BpxExport.Split(tongue, {New BpxBend With {.BendIndex = 0, .Angle = 90, .Up = True},
                New BpxBend With {.BendIndex = 1, .Angle = 90, .Up = False}, New BpxBend With {.BendIndex = 2, .Angle = 90, .Up = True}})
            If tonguePart.Surfaces.Count <> 4 OrElse tonguePart.Lines.Count <> 3 OrElse tonguePart.Surfaces.Sum(Function(s) s.Holes.Count) <> 2 Then
                Throw New Exception("Keelega detail: oodati 4 pinda, 3 joont ja 2 ava, saadi " & tonguePart.Surfaces.Count.ToString() & " / " &
                                    tonguePart.Lines.Count.ToString() & " / " & tonguePart.Surfaces.Sum(Function(s) s.Holes.Count).ToString())
            End If
            Dim root0 = tonguePart.Lines(0)
            Dim sheet = If(tonguePart.Surfaces(root0.Left).Area > tonguePart.Surfaces(root0.Right).Area, root0.Left, root0.Right)
            If tonguePart.Surfaces(sheet).Holes.Count <> 1 OrElse Math.Abs(tonguePart.Surfaces.Sum(Function(s) s.Area) - (200 * 60 - (81 * 40 - 61 * 30) - 24)) > 0.01 Then
                Throw New Exception("Keelega detail: U-ava peab kuuluma põhipinnale.")
            End If

            Console.WriteLine("PASS: pingi programm (.bpx): Xpert 320 pinnad, ava läbiv paine, suund lehe asendis, telgi ei kirjutata, profiil; pingi tööriistanimed; Xpert 150 profiil; 1.4401 t1,5 mõõdetud rida; paksuste valik pere järgi; teravnurk puutujani; üldnimega erimaterjali hoiatus, templi asenduse raadius ja kõrgus, Xpert 150 mahaarvamise vahe.")
        Finally
            BendRules.Active = savedRules
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
