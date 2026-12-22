Imports System.Globalization
Imports System.IO
Imports System.Xml.Linq

Namespace Bending

    ' Punkt painutuse 2D-simulatsiooni tasandis (mm). Masina teljestik: nullpunkt on paindejoonel matriitsi ülapinnal (V keskel, lehe alapinnal),
    ' +Y üles, +X tagapiirde poole (Bystronicu tööriistafailides on −X operaatori pool: FrontProjection on −X suunas).
    Public Structure SimPoint
        Public X As Double
        Public Y As Double
        Public Sub New(x As Double, y As Double)
            Me.X = x : Me.Y = y
        End Sub
    End Structure

    ' Masina piirid ühes kohas: Bystronic Xpert 320. Tala ja laua laius/kõrgus ning kinnituse sügavus on LIHTSUSTUSED (ristkülikud),
    ' mitte tehase joonise mõõdud — vajadusel mõõta masinalt ja parandada siin.
    Public NotInheritable Class PressBrakeMachine
        Private Sub New()
        End Sub
        Public Const MachineName As String = "Bystronic Xpert 320"
        ' Töökoja painutuspingid. Sama tööriista ja tabeli juures võib tegelik pinnalaotus pingiti erineda, seepärast hoitakse
        ' operaatorite kinnitused pingi kaupa (VerifiedRecord.Machine). Piirid allpool on Xpert 320 omad.
        Public Const Xpert320Name As String = "Xpert 320"
        Public Const Xpert150Name As String = "Xpert 150"
        ' 1.13.43: robotpainutus TRUMPF TruBend 5130 + BendMaster BM60 (RobotPress). Nimi nagu TecZone Bendis.
        Public Const RobotName As String = "Robot Painutus"
        Public Const RobotTonnage As Double = 130
        Public Const RobotWorkingLength As Double = 3230
        Public Shared ReadOnly MachineNames As String() = {Xpert320Name, Xpert150Name, RobotName}
        Public Const TonnageTons As Double = 320
        Public Const WorkingLength As Double = 4100
        ' Xpert 150 × 3100: pingi arvuti Misc/Tables/MachineDataSet.xml (Tonnage 150, MachineWidth 3100).
        ' Tagapiire seal X 3…600, R −85…195, Z1 440…2410, Z2 570…2540; Y-käik ja kurgu sügavus puuduvad, simulatsioonimudelit pole.
        Public Const Xpert150Tonnage As Double = 150
        Public Const Xpert150WorkingLength As Double = 3100

        Public Shared Function IsXpert150(machine As String) As Boolean
            Return String.Equals(If(machine, "").Trim(), Xpert150Name, StringComparison.OrdinalIgnoreCase)
        End Function

        Public Shared Function IsRobot(machine As String) As Boolean
            Return String.Equals(If(machine, "").Trim(), RobotName, StringComparison.OrdinalIgnoreCase)
        End Function

        Public Shared Function ForceLimit(machine As String) As Double
            Dim profile = PressSettings.Active.Find(machine)
            If profile Is Nothing Then Return Double.NaN
            If IsXpert150(profile.Name) Then Return Math.Min(profile.ForceTons, Xpert150Tonnage)
            If IsRobot(profile.Name) Then Return Math.Min(profile.ForceTons, RobotTonnage)
            If String.Equals(profile.Name, Xpert320Name, StringComparison.OrdinalIgnoreCase) Then Return Math.Min(profile.ForceTons, TonnageTons)
            Return profile.ForceTons
        End Function

        Public Shared Function LengthLimit(machine As String) As Double?
            Dim profile = PressSettings.Active.Find(machine)
            If profile Is Nothing Then Return Nothing
            Dim rated As Double
            If IsXpert150(profile.Name) Then
                rated = Xpert150WorkingLength
            ElseIf IsRobot(profile.Name) Then
                rated = RobotWorkingLength
            ElseIf String.Equals(profile.Name, Xpert320Name, StringComparison.OrdinalIgnoreCase) Then
                rated = WorkingLength
            Else
                Return profile.WorkingLengthMm
            End If
            Return Math.Min(rated, profile.WorkingLengthMm.GetValueOrDefault(rated))
        End Function

        ' Xpert 150 (14.12.2026): samad Bystronicu tööriistakontuurid ja sama ristlõike mudel (tala ja laud ligikaudsed, tagapiire 5…600 mm,
        ' Xpert 150 pingil 3…600). Karbi ristuvate seinte kontroll sõltub templi kõrgusest, mitte pingist.
        Public Shared Function SupportsSimulation(machine As String) As Boolean
            Return UsesBySoft(machine) AndAlso (String.IsNullOrWhiteSpace(machine) OrElse String.Equals(machine.Trim(), Xpert320Name, StringComparison.OrdinalIgnoreCase) OrElse
                IsXpert150(machine))
        End Function

        Public Shared Function UsesBySoft(machine As String) As Boolean
            Return If(PressSettings.Active.Find(machine)?.UsesBySoft, False)
        End Function

        ' Y-telje käik (mm).
        Public Const YTravelMin As Double = 180
        Public Const YTravelMax As Double = 545
        ' Tagapiirde X-ulatus paindejoonest (mm). 600 mm: Bystronic Xpert 60–320 juhend 2011, ptk 3 (X-käik).
        Public Const GaugeMin As Double = 5
        Public Const GaugeMax As Double = 600
        ' Ülemine tala (templi kinnitus) ja laud (alumine tala) ristkülikuna: eeldatav laius ja kujutatav kõrgus.
        Public Const RamWidth As Double = 100
        Public Const RamHeight As Double = 300
        Public Const TableWidth As Double = 100
        Public Const TableHeight As Double = 300
        ' Templi saba, mis on kinnituse sees: kõigil Bystronicu eksporti templitel on õlg 28 mm kontuuri ülaservast.
        Public Const ClampDepth As Double = 28
        ' Kaare tükeldamise suurim kõõlu viga (mm).
        Public Const ChordError As Double = 0.05
    End Class

    ' Ühe tööriista ristlõige suletud murdjoonena (esimene punkt = viimane), kaared on tükeldatud.
    ' Matriits: ülapind y = 0, V kese x = 0. Tempel: tipp y = 0, x = 0 (simulatsioon nihutab templit Y-suunas).
    Public Class ToolContour
        Public Property Name As String
        Public Property IsDie As Boolean
        Public Property Points As SimPoint() = Array.Empty(Of SimPoint)()
        ' Bystronicu atribuudid; NaN, kui puudub.
        Public Property Width As Double = Double.NaN
        Public Property Height As Double = Double.NaN
        Public Property OpeningWidth As Double = Double.NaN
        Public Property OpeningRadius As Double = Double.NaN
        Public Property OpeningAngle As Double = Double.NaN
        Public Property Radius As Double = Double.NaN
        Public Property MinBendAngle As Double = Double.NaN
        Public Property MaxLoad As Double = Double.NaN
        ' Kontuuri piirid paigutatud teljestikus.
        Public Property MinX As Double
        Public Property MaxX As Double
        Public Property MinY As Double
        Public Property MaxY As Double
        ' Matriits: kõrgus ülapinnast toetuspinnani (LowerContactPoint); tempel: kontuuri kõrgus tipust ülaservani.
        Public Property BodyHeight As Double
        ' Kontuuri laius ülaservas (templi saba) — pikendusosa joonistamiseks, kui Height on kontuurist suurem.
        Public Property TopWidth As Double
        Friend Property UpperContact As SimPoint?
        Friend Property LowerContact As SimPoint?

        Friend Function ReversedOnBrake() As ToolContour
            ' Sisu pöördub ümber paindejoone; Y-asend ja kontuuri käigusuund säilivad.
            Dim copy = DirectCast(MemberwiseClone(), ToolContour)
            copy.Points = Points.Reverse().Select(Function(point) New SimPoint(-point.X, point.Y)).ToArray()
            copy.MinX = -MaxX
            copy.MaxX = -MinX
            If UpperContact.HasValue Then copy.UpperContact = New SimPoint(-UpperContact.Value.X, UpperContact.Value.Y)
            If LowerContact.HasValue Then copy.LowerContact = New SimPoint(-LowerContact.Value.X, LowerContact.Value.Y)
            Return copy
        End Function

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    ' Lõikude kogum kokkupõrke kontrolliks (suletud murdjoone küljed koos piirdekastiga).
    Friend Class SegmentSet
        Public X1 As Double()
        Public Y1 As Double()
        Public X2 As Double()
        Public Y2 As Double()
        Public MinX As Double = Double.MaxValue
        Public MinY As Double = Double.MaxValue
        Public MaxX As Double = Double.MinValue
        Public MaxY As Double = Double.MinValue

        Public Sub New(points As SimPoint())
            Dim count = Math.Max(points.Length - 1, 0)
            X1 = New Double(count - 1) {} : Y1 = New Double(count - 1) {} : X2 = New Double(count - 1) {} : Y2 = New Double(count - 1) {}
            For i = 0 To count - 1
                X1(i) = points(i).X : Y1(i) = points(i).Y : X2(i) = points(i + 1).X : Y2(i) = points(i + 1).Y
                MinX = Math.Min(MinX, Math.Min(X1(i), X2(i))) : MaxX = Math.Max(MaxX, Math.Max(X1(i), X2(i)))
                MinY = Math.Min(MinY, Math.Min(Y1(i), Y2(i))) : MaxY = Math.Max(MaxY, Math.Max(Y1(i), Y2(i)))
            Next
        End Sub
    End Class

    ' Matriits + tempel + tala + laud ühises teljestikus. Tempel ja tala on templi teljestikus (tipp y = 0): simulatsioon liidab tipu kõrguse.
    Public Class BendToolSet
        Public Property Die As ToolContour
        Public Property Punch As ToolContour
        ' Ülemine tala (ja vajadusel templi pikendus) templi teljestikus; suletud murdjoon.
        Public Property Ram As SimPoint()
        ' Laud (ja vajadusel matriitsi kõrgendus) masina teljestikus; suletud murdjoon.
        Public Property Table As SimPoint()
        ' Matriitsi V mõõdud arvutuseks (puuduv nurk = 30°, puuduv raadius = 0).
        Public Property OpeningWidth As Double
        Public Property OpeningRadius As Double
        Public Property OpeningAngle As Double
        Public Property PunchRadius As Double
        ' Templi kontuuri tipu raadius (kolme madalaima tipupunkti ring); NaN, kui kontuurist ei saa määrata.
        ' Bystronicu andmetes on mõnel templil teise templi kontuur (P10SR-130-R15 ja -R53 = R20 kuul, P07SR-146 AQR6 = r3).
        Public Property PunchContourRadius As Double = Double.NaN
        Public Property Machine As BySoftMachineModel

        ' False: kontuuri tipp ei vasta templi raadiusele (üle 0,5 mm) — templi kuju simulatsioonis ei ole usaldusväärne.
        Public ReadOnly Property PunchContourMatches As Boolean
            Get
                Return Double.IsNaN(PunchContourRadius) OrElse Not (PunchRadius > 0) OrElse Math.Abs(PunchContourRadius - PunchRadius) <= 0.5
            End Get
        End Property
        Friend Property DieAdapter As SimPoint()
        Friend Property AdapterSegments As SegmentSet

        Friend DieSegments As SegmentSet
        Friend PunchSegments As SegmentSet
        Friend RamSegments As SegmentSet
        Friend TableSegments As SegmentSet
    End Class

    ' Tööriistade kontuurid Bystronicu ekspordist (*.lowertoolx / *.uppertoolx: ZIP → GZIP → XML, <Contour><Vertices><Vertex Location="x y" Bulge="b"/>,
    ' kaar nagu DXF-is: bulge = tan(kaare nurk / 4), positiivne = vastupäeva). Failides on nullpunkt eri kohtades (ReferencePoint ei ole ühtlane),
    ' seepärast paigutatakse kontuuri enda järgi: matriitsi kõrgeim punkt → y = 0, templi madalaim punkt → y = 0; x = 0 on mõlemal V/tipu telg.
    Public Class BendTools
        Public ReadOnly Property Dies As New List(Of ToolContour)
        Public ReadOnly Property Punches As New List(Of ToolContour)
        Public ReadOnly Property Problems As New List(Of String)
        Public Property MachineModel As BySoftMachineModel

        Public Shared Function LoadEmbedded() As BendTools
            Dim tools As New BendTools
            Dim assembly = GetType(BendTools).Assembly
            For Each resource In assembly.GetManifestResourceNames().OrderBy(Function(n) n, StringComparer.Ordinal)
                If Not resource.StartsWith("Bystronic.", StringComparison.Ordinal) Then Continue For
                If Not resource.EndsWith(".lowertoolx", StringComparison.OrdinalIgnoreCase) AndAlso Not resource.EndsWith(".uppertoolx", StringComparison.OrdinalIgnoreCase) Then Continue For
                Using stream = assembly.GetManifestResourceStream(resource)
                    tools.Add(resource, stream)
                End Using
            Next
            Return tools
        End Function

        ' Kasutaja Bystronicu kaustast pärit kontuur asendab samanimelise manustatud kontuuri.
        Public Shared Function LoadDefault(userFolder As String) As BendTools
            Dim embedded = LoadEmbedded()
            Dim customFolder = Path.Combine(userFolder, BystronicData.FolderName)
            If Not Directory.Exists(customFolder) Then Return embedded
            Try
                Dim custom = LoadFolder(customFolder)
                Dim customDies As New HashSet(Of String)(custom.Dies.Select(Function(d) d.Name.Trim()), StringComparer.OrdinalIgnoreCase)
                Dim customPunches As New HashSet(Of String)(custom.Punches.Select(Function(p) p.Name.Trim()), StringComparer.OrdinalIgnoreCase)
                custom.Dies.AddRange(embedded.Dies.Where(Function(d) Not customDies.Contains(d.Name.Trim())))
                custom.Punches.AddRange(embedded.Punches.Where(Function(p) Not customPunches.Contains(p.Name.Trim())))
                custom.Problems.AddRange(embedded.Problems)
                Return custom
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                embedded.Problems.Add(customFolder & ": " & ex.Message)
                Return embedded
            End Try
        End Function

        Public Shared Function LoadFolder(folder As String) As BendTools
            Dim tools As New BendTools
            Dim options As New EnumerationOptions With {.RecurseSubdirectories = True, .IgnoreInaccessible = True}
            For Each fileName In Directory.EnumerateFiles(folder, "*.*", options).OrderBy(Function(n) n, StringComparer.Ordinal)
                Dim extension = System.IO.Path.GetExtension(fileName).ToLowerInvariant()
                If extension <> ".lowertoolx" AndAlso extension <> ".uppertoolx" Then Continue For
                Try
                    Using stream = File.OpenRead(fileName)
                        tools.Add(fileName, stream)
                    End Using
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    tools.Problems.Add(Path.GetFileName(fileName) & ": " & ex.Message)
                End Try
            Next
            Return tools
        End Function

        Friend Sub Add(source As String, stream As Stream)
            Try
                Dim contour = ReadContour(BystronicData.ReadBox(stream))
                If contour Is Nothing Then
                    Problems.Add(System.IO.Path.GetFileName(source) & ": kontuur puudub")
                ElseIf String.IsNullOrWhiteSpace(contour.Name) Then
                    Problems.Add(Path.GetFileName(source) & ": tööriista nimi puudub")
                ElseIf contour.IsDie Then
                    Dies.Add(contour)
                Else
                    Punches.Add(contour)
                End If
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is System.Xml.XmlException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is OverflowException
                Problems.Add(System.IO.Path.GetFileName(source) & ": " & ex.Message)
            End Try
        End Sub

        ' Nime järgi: täpne nimi (suurtähti eristamata), siis tühikuid arvestamata (mõnel Bystronicu nimel on tühikud lõpus).
        Public Function FindDie(toolName As String) As ToolContour
            Return Find(Dies, toolName)
        End Function

        Public Function FindPunch(toolName As String) As ToolContour
            Return Find(Punches, toolName)
        End Function

        Private Shared Function Find(items As List(Of ToolContour), toolName As String) As ToolContour
            If toolName Is Nothing Then Return Nothing
            Dim exact = items.FirstOrDefault(Function(t) String.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase))
            If exact IsNot Nothing Then Return exact
            Return items.FirstOrDefault(Function(t) String.Equals(If(t.Name, "").Trim(), toolName.Trim(), StringComparison.OrdinalIgnoreCase))
        End Function

        ' Matriits ja tempel nime järgi ühisesse teljestikku; ArgumentException, kui kontuuri ei ole.
        Public Function ToolSet(dieName As String, punchName As String, Optional reverseDie As Boolean = False, Optional reversePunch As Boolean = False) As BendToolSet
            Dim lower = FindDie(dieName)
            If lower Is Nothing Then Throw New ArgumentException("Matriitsi '" & dieName & "' kontuuri ei leitud.")
            Dim upper = FindPunch(punchName)
            If upper Is Nothing Then Throw New ArgumentException("Templi '" & punchName & "' kontuuri ei leitud.")
            Dim tools = Combine(If(reverseDie, lower.ReversedOnBrake(), lower), If(reversePunch, upper.ReversedOnBrake(), upper), MachineModel)
            If reversePunch Then tools.PunchContourRadius = TipRadius(upper)
            Return tools
        End Function

        ' Kui samanimeline kontuur tuli teisest allikast, peab see vastama arvutuses kasutatud tööriistade mõõtudele.
        Public Function ToolSet(die As DieTool, punch As PunchTool, Optional reverseDie As Boolean = False, Optional reversePunch As Boolean = False) As BendToolSet
            If die Is Nothing OrElse punch Is Nothing Then Throw New ArgumentNullException(If(die Is Nothing, NameOf(die), NameOf(punch)))
            Dim tools = ToolSet(die.Name, punch.Name, reverseDie, reversePunch)
            If Not BystronicData.Same(tools.Die.OpeningWidth, die.OpeningWidth, 0.001) OrElse
                Not BystronicData.Same(tools.OpeningRadius, die.OpeningRadius, 0.001) OrElse
                (die.OpeningAngle > 0 AndAlso die.OpeningAngle < 180 AndAlso Not BystronicData.Same(tools.OpeningAngle, die.OpeningAngle, 0.001)) Then
                Throw New ArgumentException("Matriitsi '" & die.Name & "' kontuuri mõõdud ei vasta valitud tööriistale.")
            End If
            If Not BystronicData.Same(tools.Punch.Radius, punch.Radius, 0.001) Then
                Throw New ArgumentException("Templi '" & punch.Name & "' kontuuri raadius ei vasta valitud tööriistale.")
            End If
            Return tools
        End Function

        ' Templi tipu raadius kontuurist: ring läbi kolme järjestikuse tipupunkti telje paremal pool (x ≥ 0, alates madalaimast).
        ' NaN, kui punkte on vähe või need on ühel sirgel (terav või lame tipp).
        Friend Shared Function TipRadius(upper As ToolContour) As Double
            If upper Is Nothing OrElse upper.Points Is Nothing OrElse upper.Points.Length < 3 Then Return Double.NaN
            Dim zone = Math.Max(upper.Radius, 1) * 1.5 + 1
            Dim right = upper.Points.Where(Function(q) q.X >= 0 AndAlso q.Y < zone).OrderBy(Function(q) q.X).
                GroupBy(Function(q) Math.Round(q.X, 3)).Select(Function(g) g.First()).ToList()
            If right.Count < 3 Then Return Double.NaN
            Dim a = right(0), b = right(1), c = right(2)
            Dim d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y))
            If Math.Abs(d) < 0.000001 Then Return Double.NaN
            Dim ux = ((a.X * a.X + a.Y * a.Y) * (b.Y - c.Y) + (b.X * b.X + b.Y * b.Y) * (c.Y - a.Y) + (c.X * c.X + c.Y * c.Y) * (a.Y - b.Y)) / d
            Dim uy = ((a.X * a.X + a.Y * a.Y) * (c.X - b.X) + (b.X * b.X + b.Y * b.Y) * (a.X - c.X) + (c.X * c.X + c.Y * c.Y) * (b.X - a.X)) / d
            ' Tipu ring peab olema tipu kohal ja telje lähedal; muidu (nt terav tipp nurgaga) raadiust ei ole.
            If uy <= a.Y OrElse Math.Abs(ux) > 0.25 * (uy - a.Y) + 0.5 Then Return Double.NaN
            Return Math.Sqrt((a.X - ux) ^ 2 + (a.Y - uy) ^ 2)
        End Function

        Public Shared Function Combine(lower As ToolContour, upper As ToolContour, Optional machine As BySoftMachineModel = Nothing) As BendToolSet
            If lower Is Nothing OrElse upper Is Nothing Then Throw New ArgumentNullException(If(lower Is Nothing, NameOf(lower), NameOf(upper)))
            Dim tools As New BendToolSet With {.Die = lower, .Punch = upper,
                .OpeningWidth = If(lower.OpeningWidth > 0, lower.OpeningWidth, Math.Max(lower.MaxX - lower.MinX, 1) / 2),
                .OpeningRadius = If(lower.OpeningRadius > 0, lower.OpeningRadius, 0),
                .OpeningAngle = If(lower.OpeningAngle > 0 AndAlso lower.OpeningAngle < 180, lower.OpeningAngle, 30),
                .PunchRadius = If(upper.Radius > 0, upper.Radius, 0), .PunchContourRadius = TipRadius(upper)}

            ' Laud: ülaserv matriitsi kõrguse (Height) võrra allpool; kui Height on kontuuri kehast suurem (H105/H155 = kõrgendus), siis
            ' kõrgendus matriitsi laiusega ja selle all laud.
            Dim body = lower.BodyHeight
            Dim tableTop = -Math.Max(If(lower.Height > 0, lower.Height, body), body)
            Dim half = PressBrakeMachine.TableWidth / 2, bottom = tableTop - PressBrakeMachine.TableHeight
            If -body - tableTop > 0.5 Then
                tools.Table = New SimPoint() {
                    New SimPoint(lower.MinX, -body), New SimPoint(lower.MaxX, -body), New SimPoint(lower.MaxX, tableTop), New SimPoint(Math.Max(half, lower.MaxX), tableTop),
                    New SimPoint(Math.Max(half, lower.MaxX), bottom), New SimPoint(Math.Min(-half, lower.MinX), bottom), New SimPoint(Math.Min(-half, lower.MinX), tableTop),
                    New SimPoint(lower.MinX, tableTop), New SimPoint(lower.MinX, -body)}
            Else
                tools.Table = New SimPoint() {New SimPoint(-half, tableTop), New SimPoint(half, tableTop), New SimPoint(half, bottom), New SimPoint(-half, bottom), New SimPoint(-half, tableTop)}
            End If

            ' Tala: alumine serv = tööriista ülaserv − kinnituse sügavus. Kui Height on kontuurist suurem (vaheosa), siis saba laiune pikendus.
            Dim contourTop = upper.MaxY
            Dim toolTop = Math.Max(If(upper.Height > 0, upper.Height, contourTop), contourTop)
            Dim ramBottom = toolTop - Math.Min(PressBrakeMachine.ClampDepth, toolTop / 2)
            Dim ramHalf = PressBrakeMachine.RamWidth / 2, ramTop = ramBottom + PressBrakeMachine.RamHeight
            If ramBottom - contourTop > 0.5 Then
                Dim stem = Math.Max(upper.TopWidth, 10) / 2
                tools.Ram = New SimPoint() {
                    New SimPoint(-stem, contourTop), New SimPoint(stem, contourTop), New SimPoint(stem, ramBottom), New SimPoint(ramHalf, ramBottom),
                    New SimPoint(ramHalf, ramTop), New SimPoint(-ramHalf, ramTop), New SimPoint(-ramHalf, ramBottom), New SimPoint(-stem, ramBottom), New SimPoint(-stem, contourTop)}
            Else
                tools.Ram = New SimPoint() {New SimPoint(-ramHalf, ramBottom), New SimPoint(ramHalf, ramBottom), New SimPoint(ramHalf, ramTop), New SimPoint(-ramHalf, ramTop), New SimPoint(-ramHalf, ramBottom)}
            End If
            If machine IsNot Nothing AndAlso upper.UpperContact.HasValue AndAlso lower.LowerContact.HasValue Then
                Dim dieContact = lower.LowerContact.Value, punchContact = upper.UpperContact.Value
                ' Kõrgenduse puhul on Height kooste kõrgus, kontakti Y on tööriista oma.
                Dim mountedY = -Math.Max(If(lower.Height > 0, lower.Height, -dieContact.Y), -dieContact.Y)
                tools.Table = machine.Table.Select(Function(point) New SimPoint(point.X + dieContact.X, point.Y + mountedY)).ToArray()
                tools.Ram = machine.Ram.Select(Function(point) New SimPoint(point.X + punchContact.X, point.Y + punchContact.Y)).ToArray()
                tools.Machine = machine
                If dieContact.Y - mountedY > 0.5 Then
                    tools.DieAdapter = {New SimPoint(lower.MinX, mountedY), New SimPoint(lower.MaxX, mountedY),
                        New SimPoint(lower.MaxX, dieContact.Y), New SimPoint(lower.MinX, dieContact.Y), New SimPoint(lower.MinX, mountedY)}
                    tools.AdapterSegments = New SegmentSet(tools.DieAdapter)
                End If
            End If
            tools.DieSegments = New SegmentSet(lower.Points)
            tools.PunchSegments = New SegmentSet(upper.Points)
            tools.RamSegments = New SegmentSet(tools.Ram)
            tools.TableSegments = New SegmentSet(tools.Table)
            Return tools
        End Function

        Private Shared Function Number(element As XElement, attributeName As String) As Double
            Dim attribute = element.Attribute(attributeName)
            Dim value As Double
            If attribute Is Nothing OrElse Not Double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return Double.NaN
            Return value
        End Function

        ' "x y" → punkt; False, kui ei ole kaks arvu.
        Friend Shared Function TryPair(text As String, ByRef x As Double, ByRef y As Double) As Boolean
            Dim pieces = If(text, "").Split(New Char() {" "c, ";"c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)
            Return pieces.Length >= 2 AndAlso Double.TryParse(pieces(0), NumberStyles.Float, CultureInfo.InvariantCulture, x) AndAlso Double.TryParse(pieces(1), NumberStyles.Float, CultureInfo.InvariantCulture, y) AndAlso
                Double.IsFinite(x) AndAlso Double.IsFinite(y)
        End Function

        ' LowerTool / UpperTool XML → paigutatud kontuur; Nothing, kui objekt ei ole tööriist või kontuuris on alla 3 punkti.
        Public Shared Function ReadContour(root As XElement) As ToolContour
            Dim isLower = root.Name.LocalName = "LowerTool"
            If Not isLower AndAlso root.Name.LocalName <> "UpperTool" Then Return Nothing
            Dim raw = ContourPoints(root)
            Dim minX = raw.Min(Function(p) p.X), maxX = raw.Max(Function(p) p.X), minY = raw.Min(Function(p) p.Y), maxY = raw.Max(Function(p) p.Y)
            ' Matriits: ülapind nulli; tempel: tipp nulli.
            Dim shift = If(isLower, -maxY, -minY)
            Dim contour As New ToolContour With {
                .Name = If(root.Attribute("Name")?.Value, ""), .IsDie = isLower,
                .Points = raw.Select(Function(p) New SimPoint(p.X, p.Y + shift)).ToArray(),
                .Width = Number(root, "Width"), .Height = Number(root, "Height"), .OpeningWidth = Number(root, "OpeningWidth"), .OpeningRadius = Number(root, "OpeningRadius"),
                .OpeningAngle = Number(root, "OpeningAngle"), .Radius = Number(root, "Radius"), .MinBendAngle = Number(root, "MinBendAngle"), .MaxLoad = Number(root, "MaxLoad"),
                .MinX = minX, .MaxX = maxX, .MinY = minY + shift, .MaxY = maxY + shift}
            ' Sulgemine täpselt.
            contour.Points(contour.Points.Length - 1) = contour.Points(0)
            Dim cx As Double, cy As Double
            If TryPair(root.Attribute("UpperContactPoint")?.Value, cx, cy) Then contour.UpperContact = New SimPoint(cx, cy + shift)
            If TryPair(root.Attribute("LowerContactPoint")?.Value, cx, cy) Then contour.LowerContact = New SimPoint(cx, cy + shift)
            Dim body = If(isLower AndAlso contour.LowerContact.HasValue, -contour.LowerContact.GetValueOrDefault().Y, Double.NaN)
            contour.BodyHeight = If(body > 1 AndAlso body <= maxY - minY + 0.5, body, maxY - minY)
            Dim top = contour.Points.Where(Function(p) p.Y >= contour.MaxY - 1).ToList()
            contour.TopWidth = top.Max(Function(p) p.X) - top.Min(Function(p) p.X)
            Return contour
        End Function

        Friend Shared Function ContourPoints(root As XElement) As SimPoint()
            Dim contour = root.Elements().FirstOrDefault(Function(e) e.Name.LocalName = "Contour")
            Dim xs As New List(Of Double), ys As New List(Of Double), bulges As New List(Of Double)
            If contour IsNot Nothing Then
                For Each vertex In contour.Descendants().Where(Function(e) e.Name.LocalName = "Vertex")
                    Dim x As Double, y As Double
                    If Not TryPair(vertex.Attribute("Location")?.Value, x, y) Then Throw New FormatException("Vigane kontuuri tipp.")
                    Dim bulge = Number(vertex, "Bulge")
                    xs.Add(x) : ys.Add(y) : bulges.Add(If(Double.IsFinite(bulge), bulge, 0))
                Next
            End If
            If xs.Count < 3 Then Throw New InvalidDataException("BySofti kontuuris peab olema vähemalt kolm tippu.")
            Return Tessellate(xs, ys, bulges, PressBrakeMachine.ChordError)
        End Function

        ' Tipud + bulge'id → suletud murdjoon (esimene punkt korratakse lõpus). Kaare sammu nurk valitakse nii, et kõõlu viga ≤ maxError.
        Public Shared Function Tessellate(xs As IList(Of Double), ys As IList(Of Double), bulges As IList(Of Double), maxError As Double) As SimPoint()
            Dim count = xs.Count
            ' Bystronic kordab esimest tippu lõpus; kui ei korda, suletakse ise.
            Dim closed = count > 1 AndAlso Math.Abs(xs(0) - xs(count - 1)) < 0.000001 AndAlso Math.Abs(ys(0) - ys(count - 1)) < 0.000001
            Dim last = If(closed, count - 2, count - 1)
            Dim points As New List(Of SimPoint)
            For i = 0 To last
                Dim j = If(i = count - 1, 0, i + 1)
                Dim x0 = xs(i), y0 = ys(i), x1 = xs(j), y1 = ys(j)
                points.Add(New SimPoint(x0, y0))
                Dim bulge = bulges(i)
                Dim chord = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0))
                If Math.Abs(bulge) < 0.000000001 OrElse chord < 0.000000001 Then Continue For
                Dim sweep = 4 * Math.Atan(bulge)
                Dim radius = chord / (2 * Math.Sin(Math.Abs(sweep) / 2))
                ' Keskpunkt: kõõlu keskelt vasakule (positiivne bulge) kaugusel (kõõl/2)/tan(nurk/2).
                Dim offset = chord / 2 / Math.Tan(sweep / 2)
                Dim cx = (x0 + x1) / 2 - (y1 - y0) / chord * offset, cy = (y0 + y1) / 2 + (x1 - x0) / chord * offset
                Dim stepAngle = If(radius > maxError, 2 * Math.Acos(1 - maxError / radius), Math.PI / 2)
                Dim steps = Math.Max(1, CInt(Math.Ceiling(Math.Abs(sweep) / stepAngle)))
                Dim start = Math.Atan2(y0 - cy, x0 - cx)
                For k = 1 To steps - 1
                    Dim a = start + sweep * k / steps
                    points.Add(New SimPoint(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a)))
                Next
            Next
            points.Add(points(0))
            Return points.ToArray()
        End Function
    End Class
End Namespace
