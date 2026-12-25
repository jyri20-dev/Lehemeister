Imports System.IO
Imports System.IO.Compression
Imports DxfSorter.Bending

' Painutuse 2D-simulatsioon: tööriistade kontuurid Bystronicu ekspordist, detaili asend, kokkupõrke kontroll ja järjekorra otsing.
' Kõik profiilid on sünteetilised (DC01 2 mm, V16); tööriistad on programmi sisse ehitatud.
Friend Module BendSimulationRegression
    Private data As BystronicData
    Private library As BendTools

    Private Const Straight As String = "P07R-175"                  ' sirge tempel, 20 mm lai, kõrgus 175
    Private Const StraightTall As String = "P07R-250 - BY10258"    ' sama, kõrgus 250
    Private Const Gooseneck As String = "P04SR-155"                ' kaelaga tempel (kael 50 mm operaatori poole, tasku tagapiirde pool)

    Public Sub Run()
        data = BystronicData.LoadEmbedded()
        library = BendTools.LoadEmbedded()
        Contours()
        CustomContours()
        NativeMachineGeometry()
        Placement()
        ReversedTools()
        SimpleProfiles()
        DeepChannel()
        TrayWalls()
        FlipAndHat()
        SequenceStrip()
        Rules()
        PunchContourData()
        DeterminismAndSpeed()
        Console.WriteLine("PASS: painutuse simulatsioon — kõigi matriitside ja templite kontuurid (suletud, kaared ≤ 0,05 mm, ühine teljestik, tala ja laud), sümmeetriline õhkpainutuse asend, L ja U 50/100/50 teostatavad, kitsas U sirge templiga võimatu ja 50/30/50 ainult kaelaga templiga, Z vajab ümberpööramist, kübarprofiili järjekord, tagapiirde ja vähima ääre reeglid, kaadrid joonistamiseks, sama sisend → sama järjekord, 8 painet alla 2 s.")
    End Sub

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Painutuse simulatsioon: " & message)
    End Sub

    Private Function Near(a As Double, b As Double, Optional tolerance As Double = 0.001) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function

    ' Sünteetiline profiil: välismõõdud, kõik painded sama nurgaga, suund painde kaupa.
    Private Function Make(segments As Double(), ups As Boolean(), punchName As String, Optional angle As Double = 90, Optional dieName As String = "V16-30") As FlatResult
        Dim flanges = segments.Select(Function(s, i) New BendFlange With {.Length = s, .BendAngle = angle, .Up = i >= ups.Length OrElse ups(i)}).ToList()
        Dim setup As New BendSetup With {.Material = data.Material("DC01"), .Thickness = 2,
            .Die = data.Dies.First(Function(d) d.Name.Trim() = dieName), .Punch = data.Punches.First(Function(p) p.Name = punchName)}
        Return BendCalculator.Calculate(flanges, DimensionMode.Outer, setup)
    End Function

    Private Function Tools(punchName As String, Optional dieName As String = "V16-30") As BendToolSet
        Return library.ToolSet(dieName, punchName)
    End Function

    Private Sub ReversedTools()
        Dim normal = Tools(Gooseneck)
        Dim reversed = library.ToolSet("V16-30", Gooseneck, reversePunch:=True)
        Expect(Near(reversed.Punch.MinX, -normal.Punch.MaxX) AndAlso Near(reversed.Punch.MaxX, -normal.Punch.MinX),
               "kaelaga templi ulatus peab pöörduma")
        Expect(normal.Die Is reversed.Die AndAlso Near(normal.OpeningWidth, reversed.OpeningWidth),
               "ainult templi pööramine ei tohi matriitsi muuta")
        Dim lower = library.ToolSet("V16-30", Gooseneck, reverseDie:=True)
        Expect(Near(lower.Die.MinX, -normal.Die.MaxX) AndAlso lower.Punch Is normal.Punch, "matriits pöördub templist sõltumatult")
        Dim detail = Make({50, 100}, {True}, Gooseneck)
        Dim plan = BendSimulation.FindOrder(detail, reversed)
        Expect(plan.Feasible, "pööratud tempel peab jõudma painutusjärjekorra kontrolli")
        Dim frame = BendSimulation.Frame(detail, reversed, plan, 0, 0.5)
        Expect(Near(frame.Punch.Min(Function(point) point.X), reversed.Punch.MinX) AndAlso
               Near(frame.Punch.Max(Function(point) point.X), reversed.Punch.MaxX), "kaader peab kasutama kontrollitud pööratud kontuuri")
    End Sub

    Private Sub TrayWalls()
        Dim die = "V32-30", punch = "P12SR-110-R10"
        Dim toolSet = Tools(punch, die)
        Dim sections = Function(height As Double) New FlatResult() {
            Make({height, 190, height}, {True, True}, punch, dieName:=die),
            Make({height, 170, height}, {True, True}, punch, dieName:=die)}
        Dim shallow = BendSimulation.FindTrayOrder(sections(36), toolSet, nominalWalls:=True)
        Expect(shallow.Feasible AndAlso shallow.Order.Distinct().Count() = 4, "madalal karbil peab olema nelja paindega järjekord")
        Dim deep = sections(147)
        Dim blocked = BendSimulation.FindTrayOrder(deep, toolSet, nominalWalls:=True)
        Expect(Not blocked.Feasible AndAlso Not BendSimulation.RestsOnAssumptions(blocked) AndAlso blocked.Failures(0).CrossWall >= 0,
               "kõrge karbi ristuv külg peab kasutatud tööriistadega ülemise tala vastu minema")
        Dim obstacle = blocked.Failures(0)
        Dim frame = BendSimulation.TrayFrame(deep, toolSet, blocked.Order, obstacle.BendIndex, obstacle.Angle, obstacle.Turned, obstacle)
        Expect(frame.Collision AndAlso frame.CrossWall IsNot Nothing AndAlso frame.CollisionElement = SimElement.Ram, "karbi kaader peab näitama ristuvat seina ja tala")
        ' Täpsustus: mis sein, millega, kus, kuidas karp on pingis ja kui kõrget templit oleks vaja.
        Dim report = obstacle.Report
        Expect(report.Contains("Mis põrkab:") AndAlso report.Contains(" sein") AndAlso report.Contains("Millega:") AndAlso report.Contains("Sisestus:") AndAlso
               report.Contains("Lahendus:") AndAlso report.Contains("vaja üle") AndAlso Double.IsFinite(obstacle.ContactY), "karbi takistuse täpsustus: " & report)
        Expect(frame.CrossWalls.Count = 2 AndAlso frame.CrossWalls.Where(Function(w) w.Colliding).Count() = 1 AndAlso frame.ContactPoint.HasValue AndAlso
               frame.CrossWalls.Select(Function(w) w.Side).Distinct().Count() = 2, "karbi kaadris peavad olema mõlemad ristuvad seinad ja kokkupuutepunkt")
        Dim approach = BendSimulation.TrayFrame(deep, toolSet, blocked.Order, obstacle.BendIndex, obstacle.Angle / 2, obstacle.Turned, obstacle)
        Expect(Not approach.Collision AndAlso Not approach.ContactPoint.HasValue AndAlso approach.CrossWalls.All(Function(w) Not w.Colliding),
               "enne takistuse nurka ei tohi kaader näidata kokkupõrget")
        Dim scene = PressScene3D.Build(frame, 170, 3100, Nothing, Nothing, False, punch, die)
        Expect(scene.Contact.HasValue AndAlso scene.Faces.Any(Function(f) f.Kind = SceneKind.CrossWall AndAlso f.Hazard) AndAlso
               scene.Faces.Any(Function(f) f.Kind = SceneKind.Ram AndAlso f.Hazard) AndAlso scene.Labels.Any(Function(l) l.Hazard AndAlso l.Text.Contains("sein")),
               "3D-stseen peab näitama takistavat seina, tala ja kokkupuutepunkti")
        ' Pilt sügavuspuhvriga (14.12.2026): õige suurus, kokkupuutepunkt pildil, takistus punane, detail sinine.
        Dim image = PressSceneRaster.Render(scene, 320, 200, 54, 17, 1, 0, 0, False, 54, 17, 1, 12)
        Dim reddish = image.Pixels.Count(Function(p) ((p >> 16) And 255) > 150 AndAlso ((p >> 8) And 255) < 110 AndAlso (p And 255) < 110)
        Dim bluish = image.Pixels.Count(Function(p) (p And 255) > 120 AndAlso ((p >> 16) And 255) < 90)
        Expect(image.Width = 320 AndAlso image.Pixels.Length = 320 * 200 AndAlso image.ContactX.HasValue AndAlso image.ContactX.Value > 0 AndAlso
               image.ContactX.Value < 320 AndAlso image.ContactY.Value > 0 AndAlso image.ContactY.Value < 200 AndAlso reddish > 200 AndAlso bluish > 200,
               $"3D-pilt: kokkupuude {image.ContactX} {image.ContactY}, punaseid {reddish}, siniseid {bluish}")
        ' Nõgus tahk (L-kuju, 6 tippu) → 4 kolmnurka, pindala sama.
        Dim ell = {New Vec3(0, 0, 0), New Vec3(4, 0, 0), New Vec3(4, 1, 0), New Vec3(1, 1, 0), New Vec3(1, 3, 0), New Vec3(0, 3, 0)}
        Dim tris = PressSceneRaster.Triangulate(ell)
        Dim triArea = Enumerable.Range(0, tris.Length \ 3).Sum(Function(t) Math.Abs((ell(tris(3 * t + 1)).X - ell(tris(3 * t)).X) * (ell(tris(3 * t + 2)).Y - ell(tris(3 * t)).Y) -
            (ell(tris(3 * t + 1)).Y - ell(tris(3 * t)).Y) * (ell(tris(3 * t + 2)).X - ell(tris(3 * t)).X)) / 2)
        Expect(tris.Length = 12 AndAlso Near(triArea, 6, 0.000001), "nõgusa tahu kolmnurgad: " & tris.Length.ToString() & " / " & triArea.ToString())
        Dim overview = PressScene3D.Build(frame, 170, 3100, Nothing, Nothing, True, punch, die)
        Expect(overview.Faces.Any(Function(f) f.Kind = SceneKind.Frame) AndAlso overview.Faces.Count > scene.Faces.Count, "pingi ülevaates on külgraamid")
        Dim stepLines = BendSimulation.TrayStepLines(sections(36), BendSimulation.FindTrayOrder(sections(36), toolSet, nominalWalls:=True).Steps(0))
        Expect(stepLines.Any(Function(line) line.StartsWith("Sisestus:")) AndAlso stepLines.Any(Function(line) line.Contains("tagapiire")), "karbi sammu kirjeldus")
        Dim imported = BendSimulation.FindTrayOrder(deep, toolSet, nominalWalls:=False)
        Expect(Not imported.Feasible AndAlso BendSimulation.RestsOnAssumptions(imported), "imporditud külje ava või sälgu korral peab ristuva külje kontroll jääma osaliseks")
        ' Xpert 150 (14.12.2026): karp 150 mm seintega, V06-30 + P02R-175 (ulatub tipust 175 mm) — simulatsioon peab olema ja sein põrkab.
        Expect(PressBrakeMachine.SupportsSimulation(PressBrakeMachine.Xpert150Name) AndAlso PressBrakeMachine.SupportsSimulation(PressBrakeMachine.Xpert320Name),
               "Xpert 150 ja Xpert 320 simulatsioon")
        Dim smallTools = Tools("P02R-175", "V06-30")
        Dim smallBox = BendSimulation.FindTrayOrder(New FlatResult() {
            Make({150, 200, 150}, {True, True}, "P02R-175", dieName:="V06-30"), Make({150, 150, 150}, {True, True}, "P02R-175", dieName:="V06-30")}, smallTools, nominalWalls:=True)
        Expect(Not smallBox.Feasible AndAlso Not BendSimulation.RestsOnAssumptions(smallBox) AndAlso smallBox.Failures(0).CrossWall >= 0 AndAlso
               smallBox.Failures(0).Report.Contains("P02R-175"), "karp 150 mm seintega ja P02R-175: sein põrkab templi kinnitusega")
    End Sub

    Private Function IsClosed(points As SimPoint()) As Boolean
        Return points.Length >= 4 AndAlso points(0).X = points(points.Length - 1).X AndAlso points(0).Y = points(points.Length - 1).Y
    End Function

    Private Sub Contours()
        Expect(library.Problems.Count = 0, "kontuuride vead: " & String.Join("; ", library.Problems))
        Expect(library.Dies.Count = data.Dies.Count AndAlso library.Punches.Count >= data.Punches.Count AndAlso library.Dies.Count >= 25 AndAlso library.Punches.Count >= 15, $"kontuure {library.Dies.Count} matriitsi / {library.Punches.Count} templit")
        For Each die In library.Dies
            Dim label = "matriits '" & die.Name & "'"
            Expect(die.IsDie AndAlso IsClosed(die.Points), label & " ei ole suletud")
            ' Ülapind y = 0, V telg x = 0: laius 20…170, kõrgus 50…130, telje kohal ülapinnal materjali ei ole (V on lahti).
            Expect(Near(die.MaxY, 0, 0.000001) AndAlso die.MinX < -8 AndAlso die.MaxX > 8 AndAlso die.MaxX - die.MinX < 170 AndAlso -die.MinY > 50 AndAlso -die.MinY < 130, $"{label} piirid {die.MinX} {die.MinY} {die.MaxX} {die.MaxY}")
            Expect(Math.Abs(die.MinX + die.MaxX) < 0.5, label & " ei ole V telje suhtes sümmeetriline")
            Expect(Not die.Points.Any(Function(p) Math.Abs(p.X) < die.OpeningWidth / 4 AndAlso p.Y > -1), label & ": V keskel on materjal")
            Expect(die.OpeningWidth > 0 AndAlso die.BodyHeight > 30 AndAlso die.BodyHeight <= -die.MinY + 0.001, label & " keha kõrgus " & die.BodyHeight)
        Next
        For Each punch In library.Punches
            Dim label = "tempel '" & punch.Name & "'"
            Expect(Not punch.IsDie AndAlso IsClosed(punch.Points), label & " ei ole suletud")
            ' Tipp y = 0 teljel x = 0; kõrgus 100…260, laius 15…70.
            Expect(Near(punch.MinY, 0, 0.000001) AndAlso punch.MaxY > 100 AndAlso punch.MaxY < 260 AndAlso punch.MaxX - punch.MinX > 15 AndAlso punch.MaxX - punch.MinX < 70 AndAlso punch.MinX < 0 AndAlso punch.MaxX > 0, $"{label} piirid {punch.MinX} {punch.MinY} {punch.MaxX} {punch.MaxY}")
            Dim lowest = punch.Points.Where(Function(p) p.Y < 0.05).ToList()
            Expect(lowest.Min(Function(p) p.X) <= 0.01 AndAlso lowest.Max(Function(p) p.X) >= -0.01, $"{label}: tipp ei ole teljel ({lowest.Min(Function(p) p.X)}…{lowest.Max(Function(p) p.X)})")
            ' Saba (kinnituse osa) on 20 mm lai.
            Expect(Near(punch.TopWidth, 18, 2.5), $"{label} saba laius {punch.TopWidth}")
        Next
        ' Nimed: tühikud lõpus ei sega.
        Expect(library.FindDie("V50-60") IsNot Nothing AndAlso library.FindDie("v16-30") IsNot Nothing AndAlso library.FindPunch(StraightTall) IsNot Nothing AndAlso library.FindDie("puudub") Is Nothing, "tööriista otsing nime järgi")
        Dim missing = False
        Try
            library.ToolSet("puudub", Straight)
        Catch ex As ArgumentException
            missing = True
        End Try
        Expect(missing, "puuduv matriits peab andma ArgumentException-i")

        ' Kaar: kaks poolringi (bulge 1) raadiusega 10 → kõik punktid ringil, kõõlu viga ≤ 0,05, pindala ≈ π·r².
        Dim circle = BendTools.Tessellate(New Double() {-10, 10, -10}, New Double() {0, 0, 0}, New Double() {1, 1, 0}, 0.05)
        Dim area = 0.0, worst = 0.0
        For i = 0 To circle.Length - 2
            Dim a = circle(i), b = circle(i + 1)
            area += (a.X * b.Y - b.X * a.Y) / 2
            Expect(Near(Math.Sqrt(a.X * a.X + a.Y * a.Y), 10, 0.000001), "kaare punkt ei ole ringil")
            worst = Math.Max(worst, 10 - Math.Sqrt(((a.X + b.X) / 2) ^ 2 + ((a.Y + b.Y) / 2) ^ 2))
        Next
        Expect(IsClosed(circle) AndAlso worst <= 0.05 AndAlso worst > 0.01 AndAlso area > 0 AndAlso Near(area, Math.PI * 100, 2.5), $"kaare tükeldus: viga {worst}, pindala {area}")
        ' V16-30 õla ümardus r2 algab x = 9,535 juures ja V külg lõpeb 7,603 / −1,482 juures: tükeldatud punktid jäävad nende vahele.
        Dim v16 = library.FindDie("V16-30")
        Expect(v16.Points.Any(Function(p) p.X > 7.7 AndAlso p.X < 9.4 AndAlso p.Y < -0.02 AndAlso p.Y > -1.4), "V16-30 õla ümardus on tükeldamata")

        ' Laud ja tala: V16-30 kõrgus 55 → laua ülaserv −55; H105 → kõrgendus matriitsi laiusega −55…−105; tala alumine serv = 175 − 28.
        Dim plain = Tools(Straight), raised = Tools(Straight, "V16-30 H105")
        Expect(IsClosed(plain.Table) AndAlso Near(plain.Table.Max(Function(p) p.Y), -55) AndAlso Near(plain.Table.Max(Function(p) p.X), PressBrakeMachine.TableWidth / 2), "laud V16-30")
        Expect(IsClosed(raised.Table) AndAlso Near(raised.Table.Max(Function(p) p.Y), -55) AndAlso raised.Table.Any(Function(p) Near(p.Y, -105) AndAlso Near(p.X, PressBrakeMachine.TableWidth / 2)) AndAlso raised.Table.Where(Function(p) p.Y > -104).All(Function(p) Math.Abs(p.X) < 15.2), "laud V16-30 H105")
        Expect(IsClosed(plain.Ram) AndAlso Near(plain.Ram.Min(Function(p) p.Y), 175 - PressBrakeMachine.ClampDepth) AndAlso Near(plain.Ram.Max(Function(p) p.X), PressBrakeMachine.RamWidth / 2), "tala P07R-175")
        Expect(PressBrakeMachine.GaugeMin = 5 AndAlso PressBrakeMachine.GaugeMax = 600 AndAlso PressBrakeMachine.TonnageTons = 320 AndAlso PressBrakeMachine.WorkingLength = 4100 AndAlso PressBrakeMachine.YTravelMin = 180 AndAlso PressBrakeMachine.YTravelMax = 545, "masina piirid")
    End Sub

    ' Asend: L 50 + 50. Algul lebab leht matriitsil (alapind y = 0) ja templi tipp on lehe peal (y = t); lõpus on mõlemad ääred 45° all,
    ' peegelpildis ümber vertikaaltelje, paine on V-sse vajunud ja tipp on painde sisepinnal.
    Private Sub CustomContours()
        Dim userFolder = Path.Combine(Path.GetTempPath(), "BendTools-" & Guid.NewGuid().ToString("N"))
        Try
            Dim bystronic = Directory.CreateDirectory(Path.Combine(userFolder, BystronicData.FolderName)).FullName
            File.WriteAllText(Path.Combine(bystronic, "broken.lowertoolx"), "<broken>")
            File.WriteAllText(Path.Combine(bystronic, "custom.uppertoolx"),
                "<UpperTool Name=""p07r-175 "" Radius=""2""><Contour><Vertices>" &
                "<Vertex Location=""0 0""/><Vertex Location=""10 175""/><Vertex Location=""-10 175""/>" &
                "</Vertices></Contour></UpperTool>")
            Dim loaded = BendTools.LoadDefault(userFolder)
            Dim custom = loaded.FindPunch(Straight)
            Dim die = data.Dies.First(Function(d) d.Name.Trim() = "V16-30")
            Expect(custom IsNot Nothing AndAlso Near(custom.Radius, 2) AndAlso loaded.FindDie(die.Name) IsNot Nothing AndAlso
                loaded.FindPunch(Gooseneck) IsNot Nothing AndAlso loaded.Problems.Any(Function(p) p.Contains("broken.lowertoolx")),
                "kohalik kontuur asendab nimeliselt ning vigane fail ei eemalda manustatud kontuure")
            Dim mismatched = False
            Try
                loaded.ToolSet(die, data.Punches.First(Function(p) p.Name = Straight))
            Catch ex As ArgumentException When ex.Message.Contains("raadius")
                mismatched = True
            End Try
            Expect(mismatched, "erineva raadiusega samanimelist kontuuri ei kasutata")
        Finally
            If Directory.Exists(userFolder) Then Directory.Delete(userFolder, True)
        End Try
    End Sub

    Private Sub NativeMachineGeometry()
        Dim archivePath = Path.Combine(Path.GetTempPath(), "BendMachine-" & Guid.NewGuid().ToString("N") & ".zip")
        Try
            Dim demo =
                <BendingMachine>
                    <Beam>
                        <Model LowerContactPoint="7 3">
                            <Contour><Vertices><Vertex Location="-13 3"/><Vertex Location="27 3"/><Vertex Location="27 63"/><Vertex Location="-13 63"/></Vertices></Contour>
                        </Model>
                        <Axis AxisName="Y1" PositionRange="100 220"/>
                    </Beam>
                    <Table>
                        <Model UpperContactPoint="3 9">
                            <Contour><Vertices><Vertex Location="-31 -51"/><Vertex Location="37 -51"/><Vertex Location="37 9"/><Vertex Location="-31 9"/></Vertices></Contour>
                        </Model>
                    </Table>
                    <BackStops>
                        <BackStop>
                            <Axis AxisName="XB1" PositionRange="5 80"/>
                            <Axis AxisName="RB1" PositionRange="-15 30"/>
                            <Axis AxisName="ZB1" PositionRange="20 150"/>
                            <Model>
                                <Contour><Vertices><Vertex Location="0 0"/><Vertex Location="30 0"/><Vertex Location="30 16"/><Vertex Location="0 16"/></Vertices></Contour>
                                <BackStopReferencePoint Type="Stop" OffsetX="12" OffsetY="4" OffsetZ="32"/>
                            </Model>
                        </BackStop>
                    </BackStops>
                </BendingMachine>
            Using archive = ZipFile.Open(archivePath, ZipArchiveMode.Create)
                Dim machineEntry = archive.CreateEntry("Machine/test.bendingmachinex")
                Using native = machineEntry.Open(), box As New ZipArchive(native, ZipArchiveMode.Create)
                    Using raw = box.CreateEntry("test.box").Open(), stream As New GZipStream(raw, CompressionLevel.Optimal)
                        demo.Save(stream)
                    End Using
                End Using
            End Using
            Dim imported = BySoftPackage.LoadToolContours(archivePath)
            Dim model = imported.MachineModel
            Expect(model IsNot Nothing AndAlso imported.Problems.Count = 0, "masina pakett: " & String.Join(", ", imported.Problems))
            Expect(model.Axes("XB1").Maximum = 80 AndAlso model.Axes("RB1").Minimum = -15 AndAlso
                model.Axes("ZB1").Minimum = 20 AndAlso model.Axes("Y1").Maximum = 220 AndAlso
                model.BackStops.Single().Contacts.Single().Z = 32, "masina teljevahemikud ja kontaktpunktid")
            Dim lower = BendTools.ReadContour(<LowerTool Name="test" Height="50" OpeningWidth="16" OpeningRadius="2" OpeningAngle="30" LowerContactPoint="0 10">
                            <Contour><Vertices><Vertex Location="-15 10"/><Vertex Location="15 10"/><Vertex Location="15 40"/><Vertex Location="8 40"/><Vertex Location="0 27"/><Vertex Location="-8 40"/><Vertex Location="-15 40"/></Vertices></Contour>
                        </LowerTool>)
            Dim upper = BendTools.ReadContour(<UpperTool Name="test" Radius="1" Height="20" UpperContactPoint="0 18">
                            <Contour><Vertices><Vertex Location="0 -2"/><Vertex Location="4 18"/><Vertex Location="-4 18"/></Vertices></Contour>
                        </UpperTool>)
            Dim configured = BendTools.Combine(lower, upper, model)
            Dim blank = Make(New Double() {50, 50}, {True}, Straight)
            Dim frame = BendSimulation.Frame(blank, configured, {0}, 0, 0)
            Expect(Near(frame.Table.Max(Function(point) point.Y), -50) AndAlso Near(frame.Table.Max(Function(point) point.X), 34) AndAlso
                Near(frame.Ram.Min(Function(point) point.Y), 22) AndAlso Near(frame.DieAdapter.Max(Function(point) point.Y), -30),
                "tala ja laud paigaldatakse ühenduspunktide järgi, kõrgendus täidab vahe")
            ' 1.41.0: kui takistab kõrgendus (vaheosa), siis on punane ja alati näha see, mitte laud.
            Dim struck = BendSimulation.Frame(blank, configured, {0}, 0, 0)
            struck.Collision = True : struck.CollisionElement = SimElement.Table
            For Each onAdapter In {True, False}
                Dim shape = If(onAdapter, struck.DieAdapter, struck.Table)
                struck.ContactPoint = If(onAdapter, New SimPoint(shape.Max(Function(point) point.X), (shape.Max(Function(point) point.Y) + shape.Min(Function(point) point.Y)) / 2),
                                         New SimPoint(shape.Max(Function(point) point.X), shape.Max(Function(point) point.Y) - 5))
                Dim shown = PressScene3D.Visible(PressScene3D.Build(struck, 100, 100, Nothing, Nothing, False), New SceneOptions With {.Press = False, .Tools = False})
                Expect(PressScene3D.AdapterStruck(struck) = onAdapter AndAlso
                       shown.Faces.Any(Function(face) face.Hazard AndAlso face.Kind = If(onAdapter, SceneKind.DieAdapter, SceneKind.Table)) AndAlso
                       Not shown.Faces.Any(Function(face) face.Kind = If(onAdapter, SceneKind.Table, SceneKind.DieAdapter)), "takistav " & If(onAdapter, "vaheosa", "laud") & " peab näha olema")
            Next
            Expect(frame.GaugeAxis.HasValue AndAlso Near(frame.GaugeAxis.Value, frame.GaugeDistance - 12) AndAlso
                Near(frame.BackGauge.Min(Function(point) point.Y), -4), "tagapiirde kontakt nihutab telje X- ja Y-asendit")
            Dim beyond = BendSimulation.CheckStep(Make(New Double() {150, 150}, {True}, Straight), configured, Nothing, 0, False)
            Expect(beyond.Kind = SimFailureKind.GaugeOutOfRange AndAlso beyond.GaugeDistance > 92, "Masinafaili X-ulatus koos kontaktnihkega piirab asendit.")
        Finally
            If File.Exists(archivePath) Then File.Delete(archivePath)
        End Try
    End Sub

    Private Sub Placement()
        Dim l = Make(New Double() {50, 50}, New Boolean() {True}, Straight)
        Dim set1 = Tools(Straight)
        Dim order = New Integer() {0}
        Dim start = BendSimulation.Frame(l, set1, order, 0, 0)
        Expect(IsClosed(start.Part) AndAlso Near(start.Part.Min(Function(p) p.Y), 0) AndAlso Near(start.Part.Max(Function(p) p.Y), 2) AndAlso Near(start.Punch.Min(Function(p) p.Y), 2, 0.000001), "algasend: leht matriitsil, tipp lehel")
        Expect(Near(start.Part.Min(Function(p) p.X), -start.Part.Max(Function(p) p.X), 0.01) AndAlso Near(start.GaugeDistance, l.FlatLength / 2, 0.01) AndAlso Not start.Collision, $"algasend: paindejoon keskel ({start.Part.Min(Function(p) p.X)} / {start.Part.Max(Function(p) p.X)})")
        Expect(Near(start.Die.Max(Function(p) p.Y), 0) AndAlso start.Table.Max(Function(p) p.Y) < -50 AndAlso start.Ram.Min(Function(p) p.Y) > 140, "algasend: matriits all, tala üleval")
        Dim finish = BendSimulation.Frame(l, set1, order, 0, 1)
        Dim leftEnd = finish.Part.OrderBy(Function(p) p.X).First(), rightEnd = finish.Part.OrderByDescending(Function(p) p.X).First()
        Expect(Near(leftEnd.X, -rightEnd.X, 0.01) AndAlso Near(leftEnd.Y, rightEnd.Y, 0.01) AndAlso rightEnd.Y > 25 AndAlso rightEnd.Y < 36, $"lõppasend ei ole sümmeetriline: {leftEnd.X};{leftEnd.Y} / {rightEnd.X};{rightEnd.Y}")
        Dim lowestY = finish.Part.Min(Function(p) p.Y), tipY = finish.Punch.Min(Function(p) p.Y)
        ' V16 ja 90°: vajumine umbes V/2·tan(45°) miinus raadiuste mõju → 3…8 mm; tipu ja välispinna vahe on täpselt paksus.
        Expect(lowestY < -3 AndAlso lowestY > -8 AndAlso Near(tipY - lowestY, 2, 0.01) AndAlso Near(finish.Angle, 90) AndAlso Not finish.Collision, $"lõppasend: vajumine {lowestY}, tipp {tipY}")
        ' Poolel teel on nurk 45° ja vajumine väiksem.
        Dim middle = BendSimulation.Frame(l, set1, order, 0, 0.5)
        Expect(Near(middle.Angle, 45) AndAlso middle.Part.Min(Function(p) p.Y) < 0 AndAlso middle.Part.Min(Function(p) p.Y) > lowestY, "vaheasend")
        ' Otste vahetus = peegeldus ümber vertikaaltelje; alla-paine = sama asend ümberpööratud detailiga.
        Dim uneven = Make(New Double() {30, 80}, New Boolean() {True}, Straight), unevenDown = Make(New Double() {30, 80}, New Boolean() {False}, Straight)
        Dim normal = BendSimulation.Frame(uneven, set1, order, 0, 1, False), swapped = BendSimulation.Frame(uneven, set1, order, 0, 1, True), down = BendSimulation.Frame(unevenDown, set1, order, 0, 1, False)
        Expect(normal.Part.Max(Function(p) p.X) > 50 AndAlso Near(normal.Part.Max(Function(p) p.X), -swapped.Part.Min(Function(p) p.X), 0.001) AndAlso normal.GaugeDistance > 75 AndAlso swapped.GaugeDistance < 30, "otste vahetus")
        Expect(Near(down.Part.Max(Function(p) p.X), normal.Part.Max(Function(p) p.X), 0.001) AndAlso Near(down.Part.Max(Function(p) p.Y), normal.Part.Max(Function(p) p.Y), 0.001) AndAlso Near(down.Part.Min(Function(p) p.Y), normal.Part.Min(Function(p) p.Y), 0.001), "alla-paine peab olema ümberpööratult sama asend")
    End Sub

    Private Sub SimpleProfiles()
        ' 85° tempel (P02R-175) ja väike V6: 90° paine ei tohi olla "kokkupõrge" ainult 3° ülepainutuse pärast (leht toetub templi küljele).
        Dim sharpPunch = Make(New Double() {50, 100, 50}, New Boolean() {True, True}, "P02R-175", 90, "V06-30")
        Dim sharpPlan = BendSimulation.FindOrder(sharpPunch, Tools("P02R-175", "V06-30"))
        Expect(sharpPlan.Feasible AndAlso sharpPlan.Order.Length = 2, "U 85° templiga V6-s: " & sharpPlan.Message)
        ' L: üks samm, pööramisi ei ole; tagapiire = pinnalaotuse kaugus paindejoonest servani.
        Dim l = Make(New Double() {50, 50}, New Boolean() {True}, Straight)
        Dim plan = BendSimulation.FindOrder(l, Tools(Straight))
        Expect(plan.Feasible AndAlso plan.Order.SequenceEqual(New Integer() {0}) AndAlso plan.Steps.Count = 1 AndAlso plan.Flips = 0 AndAlso plan.Turns = 0 AndAlso plan.Failures.Count = 0, "L: " & plan.Message)
        Expect(Not plan.Steps(0).FlipNeeded AndAlso Not plan.Steps(0).TurnNeeded AndAlso Near(plan.Steps(0).GaugeDistance, l.FlatLength - l.BendLines(0), 0.01) AndAlso plan.Message.Contains("Painutusjärjekord: 1"), "L samm: " & plan.Steps(0).GaugeDistance)
        ' U 50/100/50 sirge templiga: teise painde ajal on esimene äär 45° all templi poole kaldu, kuid 100 mm põhja tõttu jääb selle
        ' ots templist ~35 mm kaugusele ja 106 mm kõrgusele (tala on 147 mm kõrgusel) → teostatav ilma pööramata.
        Dim u = Make(New Double() {50, 100, 50}, New Boolean() {True, True}, Straight)
        Dim uPlan = BendSimulation.FindOrder(u, Tools(Straight))
        Expect(uPlan.Feasible AndAlso uPlan.Order.Length = 2 AndAlso uPlan.Flips = 0 AndAlso uPlan.Turns = 0, "U 50/100/50: " & uPlan.Message)
        ' Teisel sammul on tagapiirde vastas juba painutatud äär või sirge äär: kaugus = ääre välismõõt või pinnalaotuse osa (≤ 100).
        Expect(uPlan.Steps(1).GaugeDistance > 40 AndAlso uPlan.Steps(1).GaugeDistance <= 100.01, "U teine samm, tagapiire " & uPlan.Steps(1).GaugeDistance)
        For k = 0 To 1
            For Each fraction In New Double() {0, 0.25, 0.5, 0.75, 1}
                Dim frame = BendSimulation.Frame(u, Tools(Straight), uPlan, k, fraction)
                Expect(Not frame.Collision AndAlso frame.BendIndex = uPlan.Order(k) AndAlso IsClosed(frame.Part) AndAlso IsClosed(frame.Punch), $"U kaader {k}/{fraction}: {frame.CollisionText}")
            Next
        Next
        ' Paindeta leht.
        Expect(BendSimulation.FindOrder(New FlatResult With {.OuterSegments = New Double() {100}, .Thickness = 2}, Tools(Straight)).Feasible, "paindeta leht")
    End Sub

    ' Sügav kitsas U. Õhkpainutusel tõuseb kumbki pool 45°: teise painde lõpus on põhi 45° all ja juba painutatud äär 45° all TEMPLI POOLE
    ' kaldu; ta jõuab templi teljeni, kui ääre pikkus ≈ põhja laius. Seega:
    '  • 100/30/100 sirge kõrge templiga: äär (100) on põhjast (30) palju pikem → lõikab templit; võimatu (füüsikaliselt õige: nii sügavat
    '    kitsast U-d sirge templiga ei painutata).
    '  • 50/30/50 sirge templiga: samuti võimatu (50 > 30); kaelaga templiga P04SR-155 mahub äär kaela taha taskusse (tasku sügavus
    '    ~22 mm telje taga, kõrgus ~45…77 mm) → teostatav, kui äär on tagapiirde pool. See on "vajab kaelaga templit" juhtum.
    '  • 100/30/100 kaelaga templiga: äär on taskust pikem (ulatub ~60 mm järel kaela seinani) → ikka võimatu.
    Private Sub DeepChannel()
        Dim deep = Make(New Double() {100, 30, 100}, New Boolean() {True, True}, StraightTall)
        Dim deepPlan = BendSimulation.FindOrder(deep, Tools(StraightTall))
        Expect(Not deepPlan.Feasible AndAlso deepPlan.Order.Length = 1 AndAlso deepPlan.Failures.Count = 1, "100/30/100 sirge templiga peab olema võimatu: " & deepPlan.Message)
        Dim failure = deepPlan.Failures(0)
        Expect(failure.Kind = SimFailureKind.Collision AndAlso failure.Element = SimElement.Punch AndAlso failure.Angle > 0 AndAlso failure.Angle < 60 AndAlso failure.BendIndex <> deepPlan.Order(0), $"100/30/100 põhjus: {failure.Kind} {failure.Element} {failure.Angle}")
        Expect(Double.IsFinite(failure.ContactX) AndAlso failure.Details.Any(Function(line) line.StartsWith("Mis põrkab: äär")) AndAlso
               failure.Details.Any(Function(line) line.StartsWith("Sisestus:")) AndAlso failure.Details.Any(Function(line) line.StartsWith("Lahendus:")),
               "profiili takistuse täpsustus: " & failure.Report)
        Dim blockedView = BendSimulation.FrameAtFailure(deep, Tools(StraightTall), deepPlan, failure)
        Expect(blockedView.Collision AndAlso blockedView.ContactPoint.HasValue AndAlso blockedView.Details.Count > 0 AndAlso
               Not BendSimulation.FrameAtFailure(deep, Tools(StraightTall), deepPlan, failure, 0).Collision, "takistuse kaader ja selle animatsiooni algus")
        Expect(failure.Text.Contains("põrkab templiga") AndAlso deepPlan.Message.Contains("Kokkupõrgeteta järjekorda ei leitud") AndAlso deepPlan.Message.Contains(failure.Text), "100/30/100 tekst: " & deepPlan.Message)
        ' Etteantud järjekord: esimene põrkav samm (paine, nurk, element).
        Dim fixedPlan = BendSimulation.CheckOrder(deep, Tools(StraightTall), New Integer() {0, 1})
        Expect(Not fixedPlan.Feasible AndAlso fixedPlan.Order.SequenceEqual(New Integer() {0}) AndAlso fixedPlan.Failures.Count = 1 AndAlso fixedPlan.Failures(0).BendIndex = 1 AndAlso fixedPlan.Failures(0).Element = SimElement.Punch AndAlso fixedPlan.Failures(0).Angle > 0, "100/30/100 etteantud järjekord")
        Dim fixedFailure = fixedPlan.Failures(0)
        Dim failureFrame = BendSimulation.FrameAtFailure(deep, Tools(StraightTall), fixedPlan, fixedFailure)
        Expect(failureFrame.Collision AndAlso failureFrame.CollisionElement = fixedFailure.Element AndAlso
            Near(failureFrame.Angle, fixedFailure.Angle) AndAlso failureFrame.BendIndex = fixedFailure.BendIndex,
            "takistuse kaader näitab sama asendit, kus kokkupõrge tuvastati")
        Dim lastDone = BendSimulation.Frame(deep, Tools(StraightTall), fixedPlan, 5, 0)
        Expect(Not lastDone.Collision AndAlso lastDone.BendIndex = fixedPlan.Order(0) AndAlso Near(lastDone.Angle, 90),
            "osalise plaani viimane kaader kuvab viimasena tehtud painet")
        Dim step1 = BendSimulation.CheckStep(deep, Tools(StraightTall), New Integer() {0}, 1, False)
        Expect(Not step1.Ok AndAlso step1.Kind = SimFailureKind.Collision AndAlso step1.Element = SimElement.Punch, "100/30/100 samm")
        ' Kokkupõrge on näha ka kaadris.
        Dim hit = BendSimulation.Frame(deep, Tools(StraightTall), New Integer() {0, 1}, 1, 1)
        Expect(hit.Collision AndAlso hit.CollisionElement = SimElement.Punch AndAlso hit.CollisionText.Contains("templiga"), "100/30/100 kaader")

        Dim deepGoose = Make(New Double() {100, 30, 100}, New Boolean() {True, True}, Gooseneck)
        Dim deepGoosePlan = BendSimulation.FindOrder(deepGoose, Tools(Gooseneck))
        Expect(Not deepGoosePlan.Feasible AndAlso deepGoosePlan.Failures(0).Kind = SimFailureKind.Collision AndAlso deepGoosePlan.Failures(0).Element = SimElement.Punch, "100/30/100 kaelaga templiga: " & deepGoosePlan.Message)

        Dim narrow = Make(New Double() {50, 30, 50}, New Boolean() {True, True}, Straight)
        Dim narrowPlan = BendSimulation.FindOrder(narrow, Tools(Straight))
        Expect(Not narrowPlan.Feasible AndAlso narrowPlan.Failures(0).Element = SimElement.Punch, "50/30/50 sirge templiga peab olema võimatu: " & narrowPlan.Message)
        Dim narrowGoose = Make(New Double() {50, 30, 50}, New Boolean() {True, True}, Gooseneck)
        Dim goosePlan = BendSimulation.FindOrder(narrowGoose, Tools(Gooseneck))
        Expect(goosePlan.Feasible AndAlso goosePlan.Order.Length = 2 AndAlso goosePlan.Flips = 0 AndAlso goosePlan.Turns = 0, "50/30/50 kaelaga templiga: " & goosePlan.Message)
        ' Teisel sammul peab painutatud äär olema tagapiirde pool (kaela tasku on seal); teistpidi põrkab kaelaga.
        Dim second = goosePlan.Steps(1)
        Dim gaugeSideBent = If(second.BendIndex = 1, second.Turned, Not second.Turned)
        Expect(gaugeSideBent, "50/30/50: painutatud äär peab olema kaela tasku pool")
        Expect(Not BendSimulation.CheckStep(narrowGoose, Tools(Gooseneck), New Integer() {goosePlan.Order(0)}, second.BendIndex, Not second.Turned).Ok, "50/30/50: teistpidi peab kaelaga põrkama")
    End Sub

    ' Painde järjekorra riba ja esitamise ajatelg (BendSequence, 1.13.31).
    Private Sub SequenceStrip()
        Dim hat = Make(New Double() {25, 40, 80, 40, 25}, New Boolean() {True, False, False, True}, Straight)
        Dim toolSet = Tools(Straight)
        Dim plan = BendSimulation.FindOrder(hat, toolSet)
        Dim items = BendSequence.ItemsForPlan(hat, plan)
        Expect(items.Count = 4 AndAlso items.Select(Function(item) item.BendIndex).SequenceEqual(plan.Order) AndAlso
               items.Select(Function(item) item.StepNumber).SequenceEqual(New Integer() {1, 2, 3, 4}), "riba: neli sammu plaani järjekorras")
        For i = 0 To 3
            Expect(items(i).Up = hat.Ups(items(i).BendIndex) AndAlso items(i).FlipBefore = plan.Steps(i).FlipNeeded AndAlso items(i).TurnBefore = plan.Steps(i).TurnNeeded AndAlso
                   Not items(i).Blocked AndAlso items(i).Caption = "P" & (items(i).BendIndex + 1).ToString() & " " & If(items(i).Up, "↑", "↓") & "90°", "riba: samm " & (i + 1).ToString() & " = " & items(i).Caption)
        Next
        Expect(items.Where(Function(item) item.FlipBefore).Count() = plan.Flips AndAlso items.Where(Function(item) item.FlipBefore).All(Function(item) item.Handling.Contains("pööra ümber")) AndAlso
               items(0).Handling = "" AndAlso items(0).Summary.StartsWith("Samm 1: paine P") AndAlso items(0).Summary.Contains("tagapiire"), "riba: ümberpööramine ja kohtspikker")
        Dim line = BendSequence.SequenceLine(items)
        Expect(line.StartsWith("1. P") AndAlso line.Split({" → "}, StringSplitOptions.None).Length = 4 AndAlso line.Contains("↻"), "riba: tekstirida " & line)
        ' Teostamatu plaan: takistatud paine on riba lõpus punasena.
        Dim narrow = Make(New Double() {50, 30, 50}, New Boolean() {True, True}, Straight)
        Dim blockedPlan = BendSimulation.FindOrder(narrow, toolSet)
        Dim blockedItems = BendSequence.ItemsForPlan(narrow, blockedPlan)
        Expect(Not blockedPlan.Feasible AndAlso blockedItems.Count = blockedPlan.Steps.Count + 1 AndAlso blockedItems.Last().Blocked AndAlso
               blockedItems.Last().BendIndex = blockedPlan.Failures(0).BendIndex AndAlso blockedItems.Last().Summary.Contains("EI SAA TEHA") AndAlso
               BendSequence.SequenceLine(blockedItems).EndsWith("✖"), "riba: takistatud paine")
        ' 1.13.32: kui pilt näitab takistust (samm = tehtavate sammude arv), on esil takistatud paine; sammu näitamisel see samm.
        ' Kui takistusel ribal kirjet ei ole, ei tõsteta midagi esile.
        Expect(BendSequence.SequenceHighlight(blockedItems, blockedPlan, blockedPlan.Steps.Count) = blockedItems.Count - 1 AndAlso
               BendSequence.SequenceHighlight(blockedItems, blockedPlan, blockedPlan.Steps.Count + 3) = blockedItems.Count - 1 AndAlso
               (blockedPlan.Steps.Count = 0 OrElse BendSequence.SequenceHighlight(blockedItems, blockedPlan, 0) = 0) AndAlso
               BendSequence.SequenceHighlight(blockedItems.Take(blockedPlan.Steps.Count).ToList(), blockedPlan, blockedPlan.Steps.Count) = -1 AndAlso
               BendSequence.SequenceHighlight(items, plan, 2) = 2 AndAlso BendSequence.SequenceHighlight(items, plan, 99) = 3 AndAlso BendSequence.SequenceHighlight(items, plan, -1) = 0 AndAlso
               BendSequence.SequenceHighlight(New List(Of BendSequenceItem), plan, 0) = -1 AndAlso BendSequence.SequenceHighlight(Nothing, plan, 0) = -1, "riba: esiletõst sammul ja takistusel")
        ' 1.13.32: riba sisu allkiri sisaldab kohtspikri tekste: tagapiirde või põhjuse muutus on muutus ka siis, kui järjekorra rida on sama.
        Dim regauged = BendSequence.ItemsForPlan(hat, plan)
        regauged(0).GaugeDistance += 5
        Dim reworded = BendSequence.ItemsForPlan(narrow, blockedPlan)
        reworded.Last().Reason = "teine põhjus"
        Expect(BendSequence.SequenceLine(regauged) = line AndAlso BendSequence.SequenceSignature(regauged) <> BendSequence.SequenceSignature(items) AndAlso
               BendSequence.SequenceLine(reworded) = BendSequence.SequenceLine(blockedItems) AndAlso BendSequence.SequenceSignature(reworded) <> BendSequence.SequenceSignature(blockedItems) AndAlso
               BendSequence.SequenceSignature(BendSequence.ItemsForPlan(hat, plan)) = BendSequence.SequenceSignature(items) AndAlso BendSequence.SequenceSignature(Nothing) = "",
               "riba: allkiri muutub tagapiirde ja põhjusega")
        ' 1.13.32: karbi riba tuumast. Teostatav: neli sammu karbi nimedega; teostamatu: lõpus takistatud paine, tagapiire kaasas, kui see on teada.
        Dim trayTools = Tools("P12SR-110-R10", "V32-30")
        Dim traySections = Function(height As Double) New FlatResult() {
            Make({height, 190, height}, {True, True}, "P12SR-110-R10", dieName:="V32-30"),
            Make({height, 170, height}, {True, True}, "P12SR-110-R10", dieName:="V32-30")}
        Dim trayPlan = BendSimulation.FindTrayOrder(traySections(36), trayTools, nominalWalls:=True)
        Dim trayItems = BendSequence.ItemsForTrayPlan(trayPlan)
        Expect(trayItems.Count = 4 AndAlso trayItems.All(Function(item) Not item.Blocked AndAlso item.Caption.StartsWith("PL") AndAlso item.Summary.Contains("tagapiire")) AndAlso
               trayItems.Select(Function(item) item.BendIndex).SequenceEqual(trayPlan.Order) AndAlso BendSequence.SequenceHighlight(trayItems, trayPlan, 3) = 3, "riba: karbi sammud")
        Dim trayBlocked = BendSimulation.FindTrayOrder(traySections(147), trayTools, nominalWalls:=True)
        Dim trayBlockedItems = BendSequence.ItemsForTrayPlan(trayBlocked)
        Dim trayObstacle = trayBlocked.Failures(0)
        Expect(trayBlockedItems.Count = trayBlocked.Steps.Count + 1 AndAlso trayBlockedItems.Last().Blocked AndAlso trayBlockedItems.Last().BendIndex = trayObstacle.BendIndex AndAlso
               trayBlockedItems.Last().Summary.Contains("EI SAA TEHA") AndAlso trayBlockedItems.Last().Summary.Contains("tagapiire") = (trayObstacle.GaugeDistance > 0) AndAlso
               BendSequence.SequenceHighlight(trayBlockedItems, trayBlocked, trayBlocked.Steps.Count) = trayBlockedItems.Count - 1 AndAlso
               BendSequence.ItemsForTrayPlan(Nothing).Count = 0, "riba: karbi takistatud paine on esil, tagapiire " & trayObstacle.GaugeDistance.ToString("0.#"))
        Dim fixedOrder = BendSequence.ItemsForOrder(New Integer() {2, 0, 1}, New Boolean() {True, False, True}, New Double() {90, 45, 30})
        Expect(fixedOrder.Count = 3 AndAlso fixedOrder(0).Caption = "P3 ↑30°" AndAlso fixedOrder(1).Caption = "P1 ↑90°" AndAlso fixedOrder(2).Caption = "P2 ↓45°" AndAlso
               BendSequence.ItemsForOrder(Nothing, Nothing, Nothing).Count = 0, "riba: etteantud järjekord")
        ' Ajatelg: tempel laskub enne painet, paine on sujuv ja monotoonne, pärast pausi tempel tõuseb.
        Expect(Near(BendSequence.SequencePunchLift(-BendSequence.SequenceLeadIn, 60), 60) AndAlso Near(BendSequence.SequencePunchLift(0, 60), 0) AndAlso
               Near(BendSequence.SequencePunchLift(0.5, 60), 0) AndAlso Near(BendSequence.SequencePunchLift(1 + BendSequence.SequenceHold, 60), 0) AndAlso
               Near(BendSequence.SequencePunchLift(1 + BendSequence.SequenceHold + BendSequence.SequenceLeadOut, 60), 60) AndAlso
               BendSequence.SequencePunchLift(-0.1, 60) > 0 AndAlso BendSequence.SequencePunchLift(-0.1, 60) < 60, "ajatelg: templi tõste")
        Dim last = -1.0
        For k = 0 To 20
            Dim value = BendSequence.SequenceBendProgress(k / 20)
            Expect(value >= last AndAlso value >= 0 AndAlso value <= 1, "ajatelg: painde osa monotoonne")
            last = value
        Next
        Expect(Near(BendSequence.SequenceBendProgress(-1), 0) AndAlso Near(BendSequence.SequenceBendProgress(0.5), 0.5) AndAlso Near(BendSequence.SequenceBendProgress(2), 1), "ajatelg: painde osa otsad")
        ' Tõstetud kaader: tempel ja tala kõrgemal, detail ja matriits samad, kokkupõrke märki ei ole.
        Dim frame = BendSimulation.Frame(hat, toolSet, plan, 0, 0)
        Dim open = BendSequence.PunchOpenHeight(frame)
        Dim raised = BendSequence.RaisedFrame(frame, open)
        Expect(open >= 25 AndAlso open <= 90 AndAlso Near(raised.Punch.Min(Function(p) p.Y), frame.Punch.Min(Function(p) p.Y) + open) AndAlso
               Near(raised.Ram.Min(Function(p) p.Y), frame.Ram.Min(Function(p) p.Y) + open) AndAlso raised.Part Is frame.Part AndAlso raised.Die Is frame.Die AndAlso
               Not raised.Collision AndAlso BendSequence.RaisedFrame(frame, 0) Is frame, "tõstetud kaader")
        ' 1.41.0: esitusriba lohistamine – ajatelje punkt antud painde osa jaoks on SequenceBendProgress pöördfunktsioon.
        For k = 0 To 20
            Expect(Math.Abs(BendSequence.SequenceBendProgress(BendSequence.SequencePhaseOf(k / 20.0)) - k / 20.0) < 0.000001, "esitusriba koht " & k.ToString())
        Next
        ' Detaili pooled ja vaate valikud: peidetud osad kaovad, detail jääb; takistav osa on alati näha.
        Dim whole = PressScene3D.Build(BendSimulation.Frame(hat, toolSet, plan, 0, 1), 300, 300, Nothing, Nothing, False)
        Dim ofSide = Function(side As Integer) whole.Faces.Where(Function(face) face.Kind = SceneKind.Part AndAlso face.Side = side).Count()
        Expect(ofSide(1) >= 5 AndAlso ofSide(1) = ofSide(-1) AndAlso ofSide(0) = 4 AndAlso whole.Faces.All(Function(face) face.Kind = SceneKind.Part OrElse face.Side = 0),
               "detaili pooled stseenis: pealt " & ofSide(1).ToString() & ", alt " & ofSide(-1).ToString() & ", servad " & ofSide(0).ToString())
        Dim partOnly = PressScene3D.Visible(whole, New SceneOptions With {.Press = False, .Tools = False, .Gauge = False, .Guides = False})
        Expect(partOnly.Faces.Count > 0 AndAlso partOnly.Faces.All(Function(face) face.Kind = SceneKind.Part) AndAlso PressScene3D.Visible(whole, New SceneOptions) Is whole, "ainult detail")
        Dim hazard As New PressSceneModel
        hazard.Faces.AddRange(whole.Faces.Select(Function(face) New SceneFace With {.Points = face.Points, .Kind = face.Kind, .Hazard = face.Kind = SceneKind.Ram}))
        Expect(PressScene3D.Visible(hazard, New SceneOptions With {.Press = False}).Faces.Any(Function(face) face.Kind = SceneKind.Ram), "takistav osa peab näha jääma")
        ' Ühine ümbris: pildi mõõtkava ja kese ei muutu esitamise ajal (sama punkt jääb samale kohale, kui detail paindub).
        Dim models As New List(Of PressSceneModel)
        For stepIndex = 0 To plan.Steps.Count - 1
            models.Add(PressScene3D.Build(BendSequence.RaisedFrame(BendSimulation.Frame(hat, toolSet, plan, stepIndex, 0), open), 300, 300, Nothing, Nothing, False))
            models.Add(PressScene3D.Build(BendSimulation.Frame(hat, toolSet, plan, stepIndex, 1), 300, 300, Nothing, Nothing, False))
        Next
        Dim envelope = PressScene3D.SceneEnvelope(models)
        Dim centre As Vec3
        Dim radius = envelope.Bounds(centre)
        Expect(envelope.Faces.Count = 1 AndAlso envelope.Faces(0).Points.Length >= 8 AndAlso models.All(Function(m)
                                                                                                          Dim c As Vec3
                                                                                                          Return m.Bounds(c) <= radius + 0.001
                                                                                                      End Function), "ümbris katab kõik sammud")
        Expect(PressScene3D.SceneEnvelope(Nothing).Faces.Count = 0 AndAlso PressScene3D.SceneEnvelope(New PressSceneModel() {}).Faces.Count = 0, "tühi ümbris")
        ' Matriitsi värvi pikslite kese (matriits ei liigu): ilma ümbriseta nihkub kaadrite vahel, ümbrisega püsib paigal.
        Dim dieColor = PressSceneRaster.KindColor(SceneKind.Die) And &HFFFFFF
        Dim drift = Function(useEnvelope As Boolean) As Double
                        Dim centres As New List(Of (X As Double, Y As Double))
                        For Each model In {models(0), models(1), models(models.Count - 1)}
                            Dim image = PressSceneRaster.Render(model, 320, 240, 54, 17, 1, 0, 0, False, 54, 17, 1, 24, If(useEnvelope, envelope, Nothing))
                            Dim sumX = 0.0, sumY = 0.0, count = 0
                            For y = 0 To image.Height - 1
                                For x = 0 To image.Width - 1
                                    Dim pixel = image.Pixels(y * image.Width + x) And &HFFFFFF
                                    ' Matriitsi tahud on varjutatud: sama toon, heledus 50…100 %.
                                    Dim r = (pixel >> 16) And 255, g = (pixel >> 8) And 255, b = pixel And 255
                                    If b > g AndAlso g > r AndAlso Math.Abs(r * 144 - b * 104) < 144 * 6 AndAlso Math.Abs(g * 144 - b * 122) < 144 * 6 AndAlso b >= 60 AndAlso b <= 150 Then
                                        sumX += x : sumY += y : count += 1
                                    End If
                                Next
                            Next
                            Expect(count > 20, "pildil peab olema matriits (" & count.ToString() & " pikslit)")
                            centres.Add((sumX / count, sumY / count))
                        Next
                        Return centres.Max(Function(c) Math.Abs(c.X - centres(0).X) + Math.Abs(c.Y - centres(0).Y))
                    End Function
        Dim steady = drift(True), loose = drift(False)
        Expect(steady < 3 AndAlso loose > steady + 3, "ümbrisega pilt püsib paigal (nihe " & steady.ToString("0.0") & " px, ilma " & loose.ToString("0.0") & " px)")
    End Sub

    Private Sub FlipAndHat()
        ' Z: üks paine üles, teine alla → tempel peab olema painde sees, seega üks ümberpööramine.
        Dim z = Make(New Double() {50, 60, 50}, New Boolean() {True, False}, Straight)
        Dim zPlan = BendSimulation.FindOrder(z, Tools(Straight))
        Expect(zPlan.Feasible AndAlso zPlan.Flips = 1 AndAlso zPlan.Steps(1).FlipNeeded AndAlso Not zPlan.Steps(0).FlipNeeded AndAlso zPlan.Steps(0).Flipped <> zPlan.Steps(1).Flipped AndAlso zPlan.Message.Contains("ümberpööramisi 1"), "Z: " & zPlan.Message)
        ' Kübarprofiil 25/40/80/40/25 (üles, alla, alla, üles): kehtiv järjekord, täpselt üks ümberpööramine (kaks üles ja kaks alla koos).
        Dim hat = Make(New Double() {25, 40, 80, 40, 25}, New Boolean() {True, False, False, True}, Straight)
        Dim hatPlan = BendSimulation.FindOrder(hat, Tools(Straight))
        Expect(hatPlan.Feasible AndAlso hatPlan.Order.OrderBy(Function(b) b).SequenceEqual(New Integer() {0, 1, 2, 3}) AndAlso hatPlan.Flips = 1 AndAlso hatPlan.Steps.Count = 4, "kübar: " & hatPlan.Message)
        ' Iga samm eraldi kontrollituna on vaba ja loendurid klapivad sammudega.
        Dim made As New List(Of Integer)
        For Each s In hatPlan.Steps
            Dim check = BendSimulation.CheckStep(hat, Tools(Straight), made, s.BendIndex, s.Turned)
            Expect(check.Ok AndAlso check.Flipped = s.Flipped AndAlso s.Flipped = Not hat.Ups(s.BendIndex) AndAlso Near(check.GaugeDistance, s.GaugeDistance) AndAlso s.GaugeDistance >= PressBrakeMachine.GaugeMin AndAlso s.GaugeDistance <= PressBrakeMachine.GaugeMax, $"kübar samm {s.BendIndex}: {check.Text}")
            made.Add(s.BendIndex)
        Next
        Expect(hatPlan.Steps.Where(Function(s) s.FlipNeeded).Count() = hatPlan.Flips AndAlso hatPlan.Steps.Where(Function(s) s.TurnNeeded).Count() = hatPlan.Turns, "kübar: loendurid")
        ' Sama järjekord etteantuna on samuti teostatav; vigane järjekord annab ArgumentException-i.
        Dim again = BendSimulation.CheckOrder(hat, Tools(Straight), hatPlan.Order)
        Expect(again.Feasible AndAlso again.Order.SequenceEqual(hatPlan.Order) AndAlso again.Flips = hatPlan.Flips, "kübar etteantud järjekorras")
        Dim rejected = False
        Try
            BendSimulation.CheckOrder(hat, Tools(Straight), New Integer() {0, 0, 1, 2})
        Catch ex As ArgumentException
            rejected = True
        End Try
        Expect(rejected, "vigane järjekord")
    End Sub

    ' Bystronicu andmetes on P10SR-130-R15 kontuur sama mis R20-l (kuul r20): leht r15 ümber r20 kuuli "põrkas" igal nurgal.
    ' Kontuuri tipu raadius ≠ templi raadius → templiga kokkupõrge on oletuslik (kontroll osaline), mitte keeld. Õige kontuuriga tempel jääb keeluks.
    Private Sub PunchContourData()
        For Each name In {"P10SR-130-R20", "P12SR-110-R10", "P12R-110-R05", Straight}
            Dim good = Tools(name, "V50-60")
            Expect(good.PunchContourMatches AndAlso Near(good.PunchContourRadius, good.PunchRadius, 0.5), "kontuuri tipp = templi raadius: " & name & " " & good.PunchContourRadius)
        Next
        Dim r15 = Tools("P10SR-130-R15", "V50-60")
        Expect(Not r15.PunchContourMatches AndAlso Near(r15.PunchContourRadius, 20, 0.1) AndAlso Near(r15.PunchRadius, 15), "R15 kontuur on r20: " & r15.PunchContourRadius)
        Dim setup As New BendSetup With {.Material = data.Material("S355MC"), .Thickness = 8, .Machine = PressBrakeMachine.Xpert320Name,
            .Die = data.Dies.First(Function(d) d.Name.Trim() = "V50-60"), .Punch = data.Punches.First(Function(p) p.Name.StartsWith("P10SR-130-R15"))}
        Dim part = BendCalculator.Calculate(New List(Of BendFlange) From {New BendFlange With {.Length = 120, .BendAngle = 38, .Up = True}, New BendFlange With {.Length = 60}}, DimensionMode.Outer, setup)
        Dim plan = BendSimulation.FindOrder(part, r15)
        Expect(plan.Feasible OrElse (BendSimulation.RestsOnAssumptions(plan) AndAlso plan.Failures.All(Function(f) f.Text.Contains("kontuur on vale"))),
            "R15 vale kontuuriga ei ole keeld: " & plan.Message)
    End Sub

    Private Sub Rules()
        Dim set1 = Tools(Straight)
        ' Tagapiire 5…600: L 700 + 50 — pikk äär tagapiirde poole ei mahu (≈ 698 mm), lühike äär mahub → plaan valib lühikese ääre.
        Dim longL = Make(New Double() {700, 50}, New Boolean() {True}, Straight)
        Dim away = BendSimulation.CheckStep(longL, set1, Nothing, 0, True)
        Expect(Not away.Ok AndAlso away.Kind = SimFailureKind.GaugeOutOfRange AndAlso away.GaugeDistance > 690 AndAlso away.Text.Contains("tagapiire ei ulatu"), "tagapiire 700: " & away.Text)
        Dim longPlan = BendSimulation.FindOrder(longL, set1)
        Expect(longPlan.Feasible AndAlso Not longPlan.Steps(0).Turned AndAlso longPlan.Steps(0).GaugeDistance < 50, "L 700/50: " & longPlan.Message)
        ' Mõlemad ääred 700: kumbagi pidi ei mahu → võimatu, põhjus tagapiire.
        Dim wide = BendSimulation.FindOrder(Make(New Double() {700, 700}, New Boolean() {True}, Straight), set1)
        Expect(Not wide.Feasible AndAlso wide.Order.Length = 0 AndAlso wide.Failures.Count = 1 AndAlso wide.Failures(0).Kind = SimFailureKind.GaugeOutOfRange AndAlso wide.Message.Contains("ei saa ühtegi painet teha"), "L 700/700: " & wide.Message)
        ' Tagapiirde 600 mm on oletus: selline takistus märgitakse oletuslikuks; päris kokkupõrge templiga mitte.
        Expect(BendSimulation.RestsOnAssumptions(wide) AndAlso wide.Failures(0).Assumed AndAlso Not BendSimulation.RestsOnAssumptions(longPlan) AndAlso Not BendSimulation.RestsOnAssumptions(Nothing), "Oletuslik takistus: tagapiire")
        Dim realBlock = BendSimulation.FindOrder(Make(New Double() {100, 30, 100}, New Boolean() {True, True}, Straight), set1)
        Expect(Not realBlock.Feasible AndAlso Not BendSimulation.RestsOnAssumptions(realBlock), "U 100/30/100 on päris takistus: " & realBlock.Message)
        ' Õlaraadius nihutab puutepunkti. V16 ja 90° puhul on 8 mm äär liiga lühike ja 12 mm piisab.
        Dim shortL = BendSimulation.FindOrder(Make(New Double() {50, 8}, New Boolean() {True}, Straight), set1)
        Expect(Not shortL.Feasible AndAlso shortL.Failures(0).Kind = SimFailureKind.FlangeTooShort AndAlso shortL.Failures(0).Text.Contains("11,5"), "L 50/8: " & shortL.Message)
        Expect(BendSimulation.MinimumSupportedFlange(16, 2, 30, 30) > BendSimulation.MinimumSupportedFlange(16, 0, 30, 30), "Matriitsi ümardatud õlg mõjutab väikenurga toetust")
        Dim corrected = Make(New Double() {50, 50}, New Boolean() {True}, Straight)
        corrected.SpringBackAngles = {1.6}
        Dim compensation = BendSimulation.CheckStep(corrected, set1, Nothing, 0, False)
        Expect(compensation.UsesTableSpringBack AndAlso Near(compensation.SweepAngle, 91.6), "Simulatsioon kasutab painde tabelipõhist ülepainutust")
        Expect(BendSimulation.CheckStep(Make(New Double() {50, 12}, New Boolean() {True}, Straight), set1, Nothing, 0, False).Ok, "L 50/12 peab olema lubatud")
        ' 120° paine: nõue 16/(2·cos 60°) = 16 mm → 14 mm äär ei sobi, 90° juures sobiks.
        Dim obtuse = BendSimulation.CheckStep(Make(New Double() {50, 14}, New Boolean() {True}, Straight, 120), set1, Nothing, 0, False)
        Expect(obtuse.Kind = SimFailureKind.FlangeTooShort AndAlso BendSimulation.CheckStep(Make(New Double() {50, 14}, New Boolean() {True}, Straight), set1, Nothing, 0, False).Ok, "vähim äär 120°: " & obtuse.Text)
        Dim narrow = Tools(Straight, "V10-30")
        Dim shallowWide = BendSimulation.CheckStep(Make({50.0, 8.0}, {True}, Straight, 30), set1, Nothing, 0, False)
        Dim shallowNarrow = BendSimulation.CheckStep(Make({50.0, 8.0}, {True}, Straight, 30, "V10-30"), narrow, Nothing, 0, False)
        Expect(shallowWide.Kind = SimFailureKind.FlangeTooShort AndAlso shallowNarrow.Kind <> SimFailureKind.FlangeTooShort,
            "Sama 8 mm äär saab 30° juures kitsama V-avaga toetuda.")
        ' Järjekord loeb: 50/8/50 — esimese painde ajal toetub matriitsile 8 + 50 (naaberpaine tegemata), teise ajal ainult 8.
        Dim stepped = Make(New Double() {50, 8, 50}, New Boolean() {True, False}, Straight)
        Expect(BendSimulation.CheckStep(stepped, set1, Nothing, 0, False).Ok, "50/8/50 esimene paine")
        Expect(BendSimulation.CheckStep(stepped, set1, New Integer() {0}, 1, False).Kind = SimFailureKind.FlangeTooShort, "50/8/50 teine paine")
        Dim steppedPlan = BendSimulation.FindOrder(stepped, set1)
        Expect(Not steppedPlan.Feasible AndAlso steppedPlan.Order.Length = 1 AndAlso steppedPlan.Failures.Single().Kind = SimFailureKind.FlangeTooShort, "50/8/50: " & steppedPlan.Message)
        ' Alla rippuv äär matriitsi kõrval: Z 50/40/150, teine paine ümberpööratult — esimene äär ripub 40 mm kaugusel 50 mm alla; matriits
        ' on 15 mm poollaiusega ja laud 55 mm all → vaba. Kui aste on 12 mm, jääb rippuv äär matriitsi sisse → kokkupõrge matriitsiga.
        Dim tight = Make(New Double() {50, 12, 150}, New Boolean() {True, False}, Straight)
        Dim tightStep = BendSimulation.CheckStep(tight, set1, New Integer() {0}, 1, False)
        Expect(Not tightStep.Ok AndAlso tightStep.Kind = SimFailureKind.Collision AndAlso tightStep.Element = SimElement.Die, $"Z 50/12/150: {tightStep.Kind} {tightStep.Element} {tightStep.Text}")
    End Sub

    Private Sub DeterminismAndSpeed()
        ' 8 painet (lainjas profiil pika keskosaga): kaks korda sama tulemus ja alla 2 s.
        Dim wave = Make(New Double() {30, 30, 30, 30, 200, 30, 30, 30, 30}, New Boolean() {True, False, True, False, False, True, False, True}, Straight)
        Dim watch = Diagnostics.Stopwatch.StartNew()
        Dim first = BendSimulation.FindOrder(wave, Tools(Straight))
        watch.Stop()
        Expect(first.Feasible AndAlso first.Order.OrderBy(Function(b) b).SequenceEqual(Enumerable.Range(0, 8)), "8 painet: " & first.Message)
        Expect(watch.Elapsed.TotalSeconds < 2, $"8 painet võttis {watch.Elapsed.TotalSeconds:0.00} s")
        Dim second = BendSimulation.FindOrder(wave, Tools(Straight))
        Expect(second.Order.SequenceEqual(first.Order) AndAlso second.Steps.Select(Function(s) s.Turned).SequenceEqual(first.Steps.Select(Function(s) s.Turned)) AndAlso second.Message = first.Message AndAlso second.Flips = first.Flips AndAlso second.Turns = first.Turns, "sama sisend peab andma sama järjekorra")
        ' Iga leitud samm on eraldi kontrollides vaba.
        Dim made As New List(Of Integer)
        For Each s In first.Steps
            Expect(BendSimulation.CheckStep(wave, Tools(Straight), made, s.BendIndex, s.Turned).Ok, "8 painet, samm " & s.BendIndex)
            made.Add(s.BendIndex)
        Next
        ' Võimatu 8 paindega profiil (kitsad sügavad U-d) peab samuti lõppema mõistliku ajaga ja andma põhjused.
        Dim hard = Make(New Double() {80, 20, 80, 20, 80, 20, 80, 20, 80}, New Boolean() {True, True, False, False, True, True, False, False}, Straight)
        watch.Restart()
        Dim hardPlan = BendSimulation.FindOrder(hard, Tools(Straight))
        watch.Stop()
        Expect(Not hardPlan.Feasible AndAlso hardPlan.Failures.Count = 8 - hardPlan.Order.Length AndAlso hardPlan.Failures.All(Function(f) f.Text.Length > 0), "võimatu 8 painet: " & hardPlan.Message)
        Expect(watch.Elapsed.TotalSeconds < 5, $"võimatu 8 painet võttis {watch.Elapsed.TotalSeconds:0.00} s")
        ' Üle 10 painde otsingut ei tehta.
        Dim many = BendSimulation.FindOrder(Make(Enumerable.Repeat(40.0, 12).ToArray(), Enumerable.Repeat(True, 11).ToArray(), Straight), Tools(Straight))
        Expect(Not many.Feasible AndAlso many.Message.Contains("kuni 10"), "11 painet")
    End Sub
End Module
