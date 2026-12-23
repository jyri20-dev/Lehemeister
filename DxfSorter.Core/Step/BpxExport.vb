Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Xml
Imports System.Xml.Linq

Namespace StepImport

    ''' <summary>Ühe painde andmed Bystronicu pingi programmi (.bpx) jaoks.</summary>
    Public Class BpxBend
        ''' <summary><see cref="FlatBendLine.BendIndex"/>: sama paine võib lahtilaotuses olla mitmes tükis (ava lõikab joone pooleks).</summary>
        Public Property BendIndex As Integer
        ''' <summary>Kõrvalekalle sirgest kraadides (90 = täisnurk); .bpx-i kirjutatakse sisenurk 180 − Angle.</summary>
        Public Property Angle As Double
        ''' <summary>True: äär tõuseb lahtilaotuse pealispinna poole (leht pingis pealispind üleval).</summary>
        Public Property Up As Boolean
        ''' <summary>Painde mahaarvamine (mm), sama, millega lahtilaotus arvutati.</summary>
        Public Property Deduction As Double
        ''' <summary>Hinnanguline jõud tonnides; NaN = pink arvutab.</summary>
        Public Property Tons As Double = Double.NaN
        ''' <summary>Siseraadius (mm), teravnurga pingi mõõdu jaoks; NaN = hinnatakse mahaarvamisest.</summary>
        Public Property InnerRadius As Double = Double.NaN
    End Class

    Public Class BpxSettings
        Public Property Name As String = ""
        Public Property Thickness As Double
        ''' <summary>Materjali nimi pingi andmebaasis (<see cref="BpxExport.MachineMaterial"/>).</summary>
        Public Property Material As String = "By Steel"
        Public Property UpperTool As String = ""
        Public Property LowerTool As String = ""
        Public Property Machine As String = BpxExport.Xpert320Machine
        Public Property Author As String = "Lehemeister"
        ''' <summary>Kasutaja painete järjekord (1.17.0): lahtilaotusest programmil paindenumbrid (BendIndex), profiilil paine koht
        ''' profiilis (0 = esimene). Nothing = faili järjekord.</summary>
        Public Property BendOrder As IList(Of Integer)
        ''' <summary>Hoiatused: nimi, mida selle pingi programmides pole nähtud (pink küsib siis tööriista või materjali käsitsi).</summary>
        Public ReadOnly Property Notes As New List(Of String)
    End Class

    ''' <summary>Lahtilaotuse tükk kahe painde joone vahel (.bpx BendSurface): väliskontuur päripäeva, avad vastupäeva.</summary>
    Public Class BpxSurface
        Public Property Outer As FlatLoop
        Public ReadOnly Property Holes As New List(Of FlatLoop)
        Public Property Area As Double
    End Class

    Public Class BpxLine
        Public Property Bend As BpxBend
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        ''' <summary>Pinnad <see cref="BpxPart.Surfaces"/> indeksina: vasak ja parem joone suunas vaadates.</summary>
        Public Property Left As Integer
        Public Property Right As Integer
        ''' <summary>Painde ulatus esimese tüki algusest viimase lõpuni (avad vahel kaasa arvatud), nagu pingi enda programmides.</summary>
        Public Property Length As Double
        ''' <summary>Joone tükid ulatuse järjekorras: ava või sälk painde kohal katkestab joone; igal tükil on oma pinnad.</summary>
        Public ReadOnly Property Pieces As New List(Of BpxLinePiece)
    End Class

    Public Class BpxLinePiece
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property Left As Integer
        Public Property Right As Integer
    End Class

    Public Class BpxPart
        Public ReadOnly Property Surfaces As New List(Of BpxSurface)
        ''' <summary>Painde järjekorras (BendSeqOrder).</summary>
        Public ReadOnly Property Lines As New List(Of BpxLine)
        ''' <summary>Tööriistajaam; Nothing, kui selle tööriista tükke ei ole pingi programmides nähtud või neist ei jätku.</summary>
        Public Property Station As BpxToolStation
    End Class

    ''' <summary>Bystronicu painutuspingi programm „Bystronic Bending eXchange“ (BBX 1.0, .bpx) lahtilaotusest.
    ''' Kuju on sama, mida ByVision ise salvestab („ReducedGeometry“): lahtilaotus on painde joontel (painderiba keskel)
    ''' pindadeks jagatud, joonel on mahaarvamine (LengthReduction) ja protsessil sisenurk ning lehe asend (SheetHandling 0 = pealispind üleval,
    ''' 3 = ümber pööratud: paine alla). Tööriistade paigutust, tagatoe servi ega telgede väärtusi ei kirjutata: need arvutab pink
    ''' (Bending Advisor), nagu pingi enda poolikutes programmides. Koordinaadid on samad, mis lõike-DXF-is (nullpunkt vasakul all).</summary>
    Public Module BpxExport
        ''' <summary>Xpert 320 nimi pingi enda salvestatud programmides.</summary>
        Public Const Xpert320Machine As String = "Suur Painutus"
        Private Const AxisCount As Integer = 82
        Private Const WarningCount As Integer = 32
        Private Const PointTolerance As Double = 0.000001
        ' Painde joone tüki otsad peavad olema kontuuril (mm).
        Private Const LineEndTolerance As Double = 0.5

        ''' <summary>Xpert 150 nimi pingi enda programmides (ByVision 7.7).</summary>
        Public Const Xpert150Machine As String = "Xpert-150x3100-R-T5-HA6-LAMS-AK+"

        ' Pingi programmides nähtud nimed (Pingid\Xpert320(Suur Pink)\BPX_Paine, Pingid\Xpert150(Väike Pink), 10.12.2026).
        ' Xpert 150 matriitsi nime lõpus on kraadimärk (V16-85°), Xpert 320-l mitte; kõrgusadapter (" H105") ei ole tööriista nimes.
        Private ReadOnly Xpert320Dies As String() = {"V06-30", "V10-30", "V10S-30", "V16-30", "V16-85", "V24-30", "V24-85", "V32-30", "V32-85", "V50-60  ", "V50-60_s12", "V80-80", "V100-80", "V120-80"}
        Private ReadOnly Xpert320Punches As String() = {"P02SR-155", "P02R-175", "P04SR-155", "P05R-155", "P05SR-175", "P07R-175", "P07SR-155", "P07SR-155-200", "P09SR-250", "P10SR-130-R15", "P10SR-130-R20", "P04R-H250 - BY10040", "P12R-110-R05", "P12SR-110-R10", "P05R-250 - BY10032", "P07R-250 - BY10258"}
        ' Xpert 150: 66 pingi programmi (Pingid\Xpert150(Väike Pink), 10.12.2026). Templi nimes pole „S“-i (P05R-175 = Painutuse P05SR-175).
        ' 1.13.51 (kasutaja 21.12.2026): pöördmatriits unibend_2 pingi tööriistaandmetest (LowerTool, 29.10.2024); nimes ei ole kraadimärki.
        Private ReadOnly Xpert150Dies As String() = {"V06-30°", "V06S-30°", "V10-30°", "V10S-30°", "V16-30°", "V16-85°", "V24-85°", "V32-85°", "V50-60°", "V100-80°", "unibend_2"}
        Private ReadOnly Xpert150Punches As String() = {"P02R-155", "P02R-175", "P04R-250", "P05R-175", "P05R-250", "P07R-155", "P07R-175", "P07RFA-250", "P10R-130-R15", "P10R-130-R20", "P12R-110-R05", "P12R-110-R10"}
        Private ReadOnly Xpert150Materials As String() = {"DC01", "DX51", "S235JR", "S355MC", "1.4301", "1.4401", "ALU35", "ALU50", "Hardox400-450", "Hardox500"}
        Private ReadOnly Xpert320Materials As String() = {"By Steel", "By Stainless", "By Aluminium", "S355MC", "Weldox 700"}

        ''' <summary>Pingi programmides nähtud nimed (kind = PressNames.MaterialKind / UpperKind / LowerKind).</summary>
        Public Function KnownNames(pressMachine As String, kind As String) As IReadOnlyList(Of String)
            Dim small = ProgramMachine(pressMachine) = Xpert150Machine
            Select Case kind
                Case PressNames.MaterialKind : Return If(small, Xpert150Materials, Xpert320Materials)
                Case PressNames.UpperKind : Return If(small, Xpert150Punches, Xpert320Punches)
                Case Else : Return If(small, Xpert150Dies, Xpert320Dies)
            End Select
        End Function

        ''' <summary>Painutuse pingi nimi (Xpert 320 / Xpert 150) → nimi .bpx-is; Nothing, kui pingi programmi ei tehta.</summary>
        Public Function ProgramMachine(pressMachine As String) As String
            If String.Equals(pressMachine, Bending.PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) Then Return Xpert320Machine
            If String.Equals(pressMachine, Bending.PressBrakeMachine.Xpert150Name, StringComparison.OrdinalIgnoreCase) Then Return Xpert150Machine
            Return Nothing
        End Function

        ''' <summary>Tööriista nimi pingi andmebaasis: kõrgusadapter (" H105", " H155") ja BySofti lisatunnus (" - BY10032") ära;
        ''' Xpert 150 matriitsile kraadimärk lõppu ja templi nimest „S“ ära (P05SR-175 → P05R-175), nagu pingi programmides.</summary>
        Public Function MachineTool(name As String, pressMachine As String, lower As Boolean) As String
            Dim n = Text.RegularExpressions.Regex.Replace(If(name, ""), "\s+H\d{3}\s*$", "")
            If ProgramMachine(pressMachine) <> Xpert150Machine Then Return n
            n = n.Trim()
            If lower Then
                ' Kraadimärk ainult V-matriitsidele (V16-85°); muu nimega matriits (unibend_2) jääb pingi nimega.
                If Text.RegularExpressions.Regex.IsMatch(n, "^V\d") AndAlso Not n.EndsWith("°", StringComparison.Ordinal) Then n &= "°"
            Else
                n = Text.RegularExpressions.Regex.Replace(n, "\s+-\s+BY\d+$", "")
                n = Text.RegularExpressions.Regex.Replace(n, "^(P\d+)S(R)", "$1$2")
                n = Text.RegularExpressions.Regex.Replace(n, "-H(\d+)", "-$1")
            End If
            Return n
        End Function

        ' Pingi programmides nähtud nimi: täpne nimi, muidu sama V-avaga matriits (sama nurk, tavaline enne S-i) või sama raadiusega tempel.
        Private Function KnownTool(name As String, known As String(), lower As Boolean, die As Bending.DieTool, punch As Bending.PunchTool) As String
            If Seen(known, name) Then Return name
            If lower Then
                If die Is Nothing Then Return Nothing
                Dim angle = Text.RegularExpressions.Regex.Match(name, "-(\d+)").Groups(1).Value
                ' Nurk nimes (-30, -85) on teine matriits: asendus ainult sama nurgaga; nurgata nimi (V10 Suur) sama V-avaga.
                Dim candidates = known.Where(Function(k) Math.Abs(DieWidth(k) - die.OpeningWidth) < 0.01 AndAlso (angle = "" OrElse k.Contains("-" & angle))).ToList()
                Return candidates.OrderBy(Function(k) If(Text.RegularExpressions.Regex.IsMatch(k, "^V\d+S"), 1, 0)).FirstOrDefault()
            End If
            If punch Is Nothing Then Return Nothing
            Dim radius = Text.RegularExpressions.Regex.Match(name, "-R\d+$").Value
            Dim family = Text.RegularExpressions.Regex.Match(name, "^P\d+").Value
            Return known.Where(Function(k) k.StartsWith(family, StringComparison.OrdinalIgnoreCase) AndAlso (radius = "" OrElse k.EndsWith(radius, StringComparison.OrdinalIgnoreCase))).
                OrderBy(Function(k) If(Text.RegularExpressions.Regex.Match(k, "-(\d+)").Value = Text.RegularExpressions.Regex.Match(name, "-(\d+)").Value, 0, 1)).FirstOrDefault()
        End Function

        Private Function DieWidth(name As String) As Double
            Dim m = Text.RegularExpressions.Regex.Match(name, "^V(\d+)")
            Return If(m.Success, Double.Parse(m.Groups(1).Value, CultureInfo.InvariantCulture), Double.NaN)
        End Function

        ''' <summary>Pingi seadistus .bpx-i jaoks: materjal, tööriistad ja pink pingi nimedega; tundmatud nimed lähevad hoiatustesse.
        ''' tools (1.13.32): tööriistade kontuurid; kui tempel asendatakse nime pere järgi, võrreldakse nende järgi raadiust ja kõrgust.</summary>
        Public Function SettingsFor(pressMachine As String, setup As Bending.BendSetup, name As String, Optional tools As Bending.BendTools = Nothing) As BpxSettings
            Dim machine = ProgramMachine(pressMachine)
            If machine Is Nothing Then Throw New NotSupportedException("Pingi programmi tehakse Xpert 320 ja Xpert 150 jaoks.")
            If setup Is Nothing OrElse setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing Then Throw New ArgumentException("Vali materjal, matriits ja tempel.")
            Dim small = machine = Xpert150Machine
            Dim result As New BpxSettings With {
                .Name = name, .Thickness = setup.Thickness, .Machine = machine,
                .Material = If(small, Xpert150Material(setup.Material.Name), MachineMaterial(setup.Material.Name)),
                .UpperTool = MachineTool(setup.Punch.Name, pressMachine, False), .LowerTool = MachineTool(setup.Die.Name, pressMachine, True)}
            Dim label = If(small, "Xpert 150", "Xpert 320")
            Dim dieName = KnownTool(result.LowerTool, If(small, Xpert150Dies, Xpert320Dies), True, setup.Die, setup.Punch)
            If dieName Is Nothing Then
                result.Notes.Add("Matriitsi " & result.LowerTool.Trim() & " ei ole " & label & " programmides nähtud: kui pink seda ei tunne, küsib ta alumist tööriista.")
            ElseIf Not String.Equals(dieName.Trim(), result.LowerTool.Trim(), StringComparison.OrdinalIgnoreCase) Then
                result.Notes.Add("Matriits " & setup.Die.Name.Trim() & " → " & dieName.Trim() & " (" & label & " nimi, sama V-ava).")
                result.LowerTool = dieName
            Else
                result.LowerTool = dieName
            End If
            Dim punchName = KnownTool(result.UpperTool, If(small, Xpert150Punches, Xpert320Punches), False, setup.Die, setup.Punch)
            If punchName Is Nothing Then
                result.Notes.Add("Templit " & result.UpperTool.Trim() & " ei ole " & label & " programmides nähtud: kui pink seda ei tunne, küsib ta ülemist tööriista.")
            ElseIf Not String.Equals(punchName.Trim(), result.UpperTool.Trim(), StringComparison.OrdinalIgnoreCase) Then
                ' 1.13.32: asendus on leitud nime pere järgi; märkus ütleb tööriistaandmete järgi, mis erineb (enne väideti alati "sama raadius").
                result.Notes.Add("Tempel " & setup.Punch.Name.Trim() & " → " & punchName.Trim() & " (" & label & " nimi" & PunchSwapDetail(setup.Punch, punchName, pressMachine, tools))
                result.UpperTool = punchName
            Else
                result.UpperTool = punchName
            End If
            If Not Seen(If(small, Xpert150Materials, Xpert320Materials), result.Material) Then result.Notes.Add("Materjali " & result.Material & " ei ole " & label & " programmides nähtud: pink võib küsida materjali.")
            Dim generic = GenericMaterialNote(setup.Material.Name, result.Material, label)
            If generic <> "" Then result.Notes.Add(generic)
            Return result
        End Function

        ''' <summary>Hoiatus (1.13.32), kui kõrgtugev või muu eriline materjal (Hardox, Weldox, Domex, Alform, Strenx, DX51 jt) läheb
        ''' pingi programmi üldnimega ("By Steel"): pink arvutab siis jõu ja tagasivetrumise üldmaterjali järgi. Tühi, kui hoiatust ei ole.</summary>
        Public Function GenericMaterialNote(materialName As String, programMaterial As String, pressLabel As String) As String
            Dim program = If(programMaterial, "").Trim()
            If Not program.StartsWith("By ", StringComparison.OrdinalIgnoreCase) Then Return ""
            Dim n = If(materialName, "").Trim()
            Dim family = Bending.ShopToolStats.Family(n)
            If family <> "kõrgtugev" AndAlso family <> "tsingitud" Then Return ""
            Return "Materjal " & n & " läheb " & pressLabel & " programmi üldnimega " & program & ": pink arvutab jõu ja tagasivetrumise üldmaterjali järgi. " &
                "Vali pingis õige materjal või kontrolli nurka ja jõudu proovipainutusega."
        End Function

        ' Templi asenduse märkuse lõpp: mis tööriistaandmete järgi klapib või erineb (raadius BySofti tööriistaandmetest ja kontuurist,
        ' kõrgus kontuurist). Kui asendustemplit andmetes ei ole, öeldakse, et võrrelda ei saanud.
        Private Function PunchSwapDetail(punch As Bending.PunchTool, machineName As String, pressMachine As String, tools As Bending.BendTools) As String
            Dim original = tools?.FindPunch(punch.Name)
            Dim swapped = tools?.Punches.FirstOrDefault(Function(c) String.Equals(MachineTool(c.Name, pressMachine, False).Trim(), machineName.Trim(), StringComparison.OrdinalIgnoreCase))
            Dim mm = Function(value As Double) value.ToString("0.##", CultureInfo.InvariantCulture).Replace("."c, ","c)
            Dim oldRadius = If(punch.Radius > 0, punch.Radius, If(original Is Nothing, Double.NaN, original.Radius))
            Dim newRadius = If(swapped Is Nothing, Double.NaN, swapped.Radius)
            Dim oldHeight = If(original Is Nothing, Double.NaN, original.Height)
            Dim newHeight = If(swapped Is Nothing, Double.NaN, swapped.Height)
            Dim same As New List(Of String), differs As New List(Of String), unknown As New List(Of String)
            If Not Double.IsFinite(oldRadius) OrElse Not Double.IsFinite(newRadius) Then
                unknown.Add("raadiust")
            ElseIf Math.Abs(oldRadius - newRadius) > 0.01 Then
                differs.Add("raadius r" & mm(oldRadius) & " → r" & mm(newRadius))
            Else
                same.Add("sama raadius r" & mm(newRadius))
            End If
            If Not Double.IsFinite(oldHeight) OrElse Not Double.IsFinite(newHeight) Then
                unknown.Add("kõrgust")
            ElseIf Math.Abs(oldHeight - newHeight) > 0.5 Then
                differs.Add("kõrgus " & mm(oldHeight) & " → " & mm(newHeight) & " mm")
            Else
                same.Add("sama kõrgus " & mm(newHeight) & " mm")
            End If
            Dim detail = If(same.Count > 0, ", " & String.Join(", ", same), "") & ")."
            If differs.Count > 0 Then detail &= " ERINEB: " & String.Join(", ", differs) & ". Kontrolli pingis tööriista ja mahaarvamist."
            If unknown.Count > 0 Then detail &= " Tööriistaandmetest ei saanud võrrelda " & String.Join(" ega ", unknown) & ": kontrolli pingis."
            Return detail
        End Function

        ' Painde kohta lubatud vahe pingi tabeli ja lõike mahaarvamise vahel (mm), enne kui Xpert 150 programmi juurde tuleb märkus.
        Public Const ProfileDeductionTolerance As Double = 0.05

        ''' <summary>Xpert 150 programmis on ainult välismõõdud: pink arvutab laotuse oma tabelist, lõike-DXF on aga tehtud Lehemeistri
        ''' mahaarvamisega (nt operaatori kinnitus). Kui painde kasutatud mahaarvamine (FlatResult.Bends) erineb sama seadistuse
        ''' tabeliväärtusest (FlatResult.TableValues: pingi tabel, BySofti tabel või valem ilma kinnitusteta) üle 0,05 mm, tuleb märkus
        ''' millimeetritega (1.13.32). Midagi ei parandata: programm ja DXF jäävad samaks, operaator saab teada, kuhu vahe jääb.</summary>
        Public Function ProfileDeductionNotes(result As Bending.FlatResult) As List(Of String)
            Dim notes As New List(Of String)
            If result Is Nothing OrElse result.Bends Is Nothing OrElse result.TableValues Is Nothing Then Return notes
            Dim mm = Function(value As Double) value.ToString("0.##", CultureInfo.InvariantCulture).Replace("."c, ","c)
            Dim parts As New List(Of String)
            Dim total = 0.0
            For i = 0 To Math.Min(result.Bends.Length, result.TableValues.Length) - 1
                Dim used = result.Bends(i), table = result.TableValues(i)
                If used Is Nothing OrElse table Is Nothing OrElse Not Double.IsFinite(used.Deduction) OrElse Not Double.IsFinite(table.Deduction) Then Continue For
                Dim gap = table.Deduction - used.Deduction
                total += gap
                If Math.Abs(gap) <= ProfileDeductionTolerance Then Continue For
                parts.Add("P" & (i + 1).ToString(CultureInfo.InvariantCulture) & ": pink arvutab " & mm(table.Deduction) & " mm (" & Bending.BendCalculator.SourceText(table.Source) &
                    "), lõige on tehtud " & mm(used.Deduction) & " mm-ga (" & Bending.BendCalculator.SourceText(used.Source) & ")")
            Next
            If parts.Count = 0 Then Return notes
            notes.Add("Xpert 150 programmis on ainult välismõõdud ja pink arvutab laotuse oma tabelist, DXF on lõigatud Lehemeistri mahaarvamisega. " &
                String.Join("; ", parts) & ". Vahe kokku " & mm(Math.Abs(total)) & " mm jääb viimasesse äärde: mõõda esimene detail üle.")
            Return notes
        End Function

        Private Function Seen(names As String(), value As String) As Boolean
            Return names.Any(Function(n) String.Equals(n.Trim(), If(value, "").Trim(), StringComparison.OrdinalIgnoreCase))
        End Function

        ''' <summary>Xpert 150 andmebaasi materjal: margi nimi (DC01, S235JR, S355MC, 1.4301, 1.4401, DX51, ALU35).</summary>
        Public Function Xpert150Material(name As String) As String
            Dim n = If(name, "").Trim()
            Dim u = n.ToUpperInvariant()
            If u.StartsWith("DX51", StringComparison.Ordinal) Then Return "DX51"
            If u = "S235" Then Return "S235JR"
            If u.StartsWith("AW", StringComparison.Ordinal) OrElse u.Contains("ALUMI") OrElse u.Contains("5754") Then Return "ALU35"
            ' 1.13.79 (pingi veateade 22.12.2026: material 'Hardox 400-450' is missing): pingi loendis on Hardox ilma tühikuta. Pink võrdleb nime täht-tähelt.
            If u.StartsWith("HARDOX", StringComparison.Ordinal) Then Return "Hardox" & n.Substring(6).Trim()
            Return n
        End Function
        Public Function FileNameFor(baseName As String, pattern As FlatPattern) As String
            Return Path.ChangeExtension(StepFlatExport.FileNameFor(baseName, pattern), ".bpx")
        End Function

        ''' <summary>Pingi andmebaasi materjal: pingi programmides on kasutusel By Steel, By Stainless, By Aluminium, S355MC ja Weldox 700.</summary>
        Public Function MachineMaterial(name As String) As String
            Dim n = If(name, "").Trim().ToUpperInvariant()
            If n.Contains("S355MC") Then Return "S355MC"
            If n.Contains("WELDOX") AndAlso n.Contains("700") Then Return "Weldox 700"
            If n.StartsWith("1.43", StringComparison.Ordinal) OrElse n.StartsWith("1.44", StringComparison.Ordinal) OrElse n.StartsWith("1.45", StringComparison.Ordinal) OrElse
               n.Contains("AISI") OrElse n.Contains("INOX") OrElse n.Contains("ROOSTEVABA") OrElse n.Contains("STAINLESS") Then Return "By Stainless"
            ' 1.13.32: Alform (kõrgtugev teras) algab samuti tähtedega AL ja läks enne pingi programmi alumiiniumina.
            If n.StartsWith("AW", StringComparison.Ordinal) OrElse (n.StartsWith("AL", StringComparison.Ordinal) AndAlso Not n.StartsWith("ALFORM", StringComparison.Ordinal)) OrElse
               n.Contains("ALUMI") OrElse n.Contains("EN AW") Then Return "By Aluminium"
            Return "By Steel"
        End Function

        ''' <summary>Käsitsi mõõtudest arvutatud profiili lahtilaotus: ristkülik 0…FlatLength × 0…width, painde jooned risti
        ''' (sama, mis <see cref="Bending.FlatPatternExport"/> lõike-DXF-is).</summary>
        Public Function ProfilePattern(result As Bending.FlatResult, width As Double) As (Pattern As FlatPattern, Bends As List(Of BpxBend))
            If result Is Nothing OrElse Not (result.FlatLength > 0) Then Throw New ArgumentException("Pinnalaotus puudub.")
            If Not (width > 0) Then Throw New ArgumentException("Detaili laius peab olema positiivne.")
            Dim lines = If(result.BendLines, Array.Empty(Of Double)())
            If result.Bends.Length <> lines.Length Then Throw New InvalidDataException("Painete andmed ei klapi painde joontega.")
            Dim l = result.FlatLength
            Dim pattern As New FlatPattern With {.Thickness = result.Thickness, .IsMerged = True, .MinX = 0, .MinY = 0, .MaxX = l, .MaxY = width}
            Dim outer As New FlatLoop
            For Each corner In {(0.0, 0.0), (l, 0.0), (l, width), (0.0, width)}
                outer.Vertices.Add(New FlatVertex(corner.Item1, corner.Item2))
            Next
            pattern.Contours.Add(outer)
            Dim bends As New List(Of BpxBend)
            For i = 0 To lines.Length - 1
                Dim angle = If(i < result.Angles.Length, result.Angles(i), result.Bends(i).BendAngle)
                Dim up = i >= result.Ups.Length OrElse result.Ups(i)
                pattern.BendLines.Add(New FlatBendLine With {.X1 = lines(i), .Y1 = 0, .X2 = lines(i), .Y2 = width, .Angle = angle, .Up = up, .BendIndex = i})
                bends.Add(New BpxBend With {.BendIndex = i, .Angle = angle, .Up = up, .Deduction = result.Bends(i).Deduction, .InnerRadius = result.RadiusAt(i),
                    .Tons = If(Double.IsFinite(result.TonsPerMetre), result.TonsPerMetre * width / 1000, Double.NaN)})
            Next
            Return (pattern, bends)
        End Function

        ''' <summary>Xpert 150 programm (ByVision 7.7): profiili lõik — külgede välismõõdud ja märgiga nurgad (+ üles, − alla),
        ''' painde pikkus. Pinnalaotust pink ei vaja, selle arvutab ta oma tabelist (sama Xpert 150 tabel, millega Painutus lõike-DXF-i tegi;
        ''' kui lõige tehti muu mahaarvamisega, nt kinnitusega, annab vahe <see cref="ProfileDeductionNotes"/>).
        ''' Tööriistajaama, tagatugesid ja telgi ei kirjutata (nagu pingi enda tühi programm): pink arvutab.</summary>
        Public Function WriteProfile(fileName As String, sides As IList(Of Double), angles As IList(Of Double), length As Double, settings As BpxSettings) As Integer
            If settings Is Nothing Then Throw New ArgumentNullException(NameOf(settings))
            If sides Is Nothing OrElse angles Is Nothing OrElse sides.Count <> angles.Count + 1 OrElse angles.Count = 0 Then Throw New ArgumentException("Profiilis peab olema vähemalt üks paine ja külgi ühe võrra rohkem.")
            If sides.Any(Function(x) Not (x > 0)) Then Throw New ArgumentException("Külje pikkus peab olema positiivne.")
            If Not (length > 0) Then Throw New ArgumentException("Painde pikkus peab olema positiivne.")
            If Not (settings.Thickness > 0) Then Throw New ArgumentException("Paksus puudub.")
            For Each a In angles
                If Math.Abs(a) >= Bending.ClosedHem.MinAngle Then Throw New NotSupportedException("Tagasipööre (180°) ei ole veel pingi programmis toetatud: tee see pingil käsitsi.")
                If Not (Math.Abs(a) > 0 AndAlso Math.Abs(a) < 180) Then Throw New ArgumentException("Painde nurk peab olema 0…180°.")
            Next
            If File.Exists(fileName) Then Throw New IOException("Fail on juba olemas: " & fileName)
            Dim folder = Path.GetDirectoryName(fileName)
            If Not String.IsNullOrEmpty(folder) Then Directory.CreateDirectory(folder)
            Dim xmlSettings As New XmlWriterSettings With {
                .Encoding = Encoding.Latin1, .Indent = True, .IndentChars = vbTab, .NewLineChars = vbCrLf,
                .NewLineOnAttributes = True, .NewLineHandling = NewLineHandling.Replace}
            Using stream As New FileStream(fileName, FileMode.CreateNew, FileAccess.Write, FileShare.None),
                  w = XmlWriter.Create(stream, xmlSettings)
                Dim id = 0
                Dim nextId As Func(Of String) = Function()
                                                    id += 1
                                                    Return id.ToString(CultureInfo.InvariantCulture)
                                                End Function
                Dim now = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)
                w.WriteStartDocument()
                w.WriteStartElement("BBX")
                w.WriteAttributeString("VERSION", "1.0")
                w.WriteComment(" Bystronic Bending eXchange XML File ")
                w.WriteStartElement("BendPart")
                Attrs(w, "Name", settings.Name, "Description", "", "DateCreated", now, "LastUpdated", now, "CreatedBy", settings.Author, "UpdatedBy", settings.Author,
                      "SheetThickness", Num(settings.Thickness), "SheetThicknessC", "0", "BendMethod", "1", "CalcType", "0", "Info", "", "TurnUT", "0", "TurnLT", "0",
                      "Version", "7.7.0", "ActualCounter", "0", "NominalCounter", "0", "ReducedGeometry", "0", "FoilThickness", "0", "FoilApplication", "0")
                Ref(w, "Material", "Material", settings.Material)
                Ref(w, "UpperTool", "UpperTool", settings.UpperTool)
                Ref(w, "LowerTool", "LowerTool", settings.LowerTool)
                Ref(w, "Machine", "Machine", settings.Machine)
                w.WriteStartElement("Sections")
                w.WriteStartElement("BendSection")
                Attrs(w, "_ID", nextId(), "BendLength", Num(length), "BendEdgeCount", angles.Count.ToString(CultureInfo.InvariantCulture), "ABSLongSideOrientation", "0",
                      "ABSCutFaultEnabled", "0", "ABSCutFaultEdge", "1", "ABSNoBSAtAcuteAngles", "0", "ABSNoBSOnDownBend", "0", "ABSMaxBendToBS", "2",
                      "ABSCompleteCalc", "0", "ABSAutoSelectUT", "0", "ABSElasticTolerance", "0", "ABSPrecisionEnabled", "0", "ABSPrecisionFirstEdge", "0", "ABSPrecisionLastEdge", "1")
                w.WriteStartElement("Macros")
                Dim macroIds As New List(Of String)
                For i = 0 To sides.Count - 1
                    Dim macro = nextId()
                    macroIds.Add(macro)
                    w.WriteStartElement("BendMacro")
                    Attrs(w, "_ID", macro, "BendType", "0", "SideLength", Num(Math.Round(sides(i), 4)), "DefAngle1", "0",
                          "DefAngle2", If(i < angles.Count, Num(Math.Round(angles(i), 4)), "0"), "BendRadius", "0", "TempSideLength", "0", "TempDefAngle", "0",
                          "NumSegments", "0", "TurnUT", "0", "TurnLT", "0", "TurnUT2", "0", "TurnLT2", "0", "BendMethod", "1")
                    w.WriteEndElement()
                Next
                w.WriteEndElement() : w.WriteEndElement() : w.WriteEndElement()
                w.WriteStartElement("Surfaces") : w.WriteEndElement()
                w.WriteStartElement("Lines") : w.WriteEndElement()
                w.WriteStartElement("ToolSetups") : w.WriteEndElement()
                Dim zeros = String.Join(",", Enumerable.Repeat("0", AxisCount))
                ' BendEdge = painde number profiilis (1, 2, …) ja DeltaXPos = selle makro külg, nagu kõigis 66 väikese pingi programmis.
                ' Kõigil BendEdge=1 ja DeltaXPos=50 andis pingil "CNC value axis X out of limits" (error 1046) ja MmcBend.exe kokkujooksu.
                w.WriteStartElement("Processes")
                Dim sequence = Bending.BendOrdering.SequenceNumbers(Enumerable.Range(0, angles.Count).ToList(), settings.BendOrder)
                For i = 0 To angles.Count - 1
                    w.WriteStartElement("BendProcess")
                    Attrs(w, "_ID", nextId(), "BendSeqOrder", sequence(i).ToString(CultureInfo.InvariantCulture), "BendMethod", "1", "BendType", "0", "BendOperation", "0",
                          "BendLength", Num(length), "BendAngle", Num(Math.Round(180 - Math.Abs(angles(i)), 4)), "BendAngleC", "0", "BendAngleRC", "0", "BendAngleMC", "0",
                          "NumCycles", "1", "AxisPosition", zeros, "AxisPositionC", zeros, "AxisParked", zeros, "HCPressure", "0", "HCPressureC", "0",
                          "PressForce", "0", "PressForceC", "0", "PressTime", "0", "AxisDelay", "0", "ReturnTraverse", "0,0,0,0",
                          "BendingSpeedDown", "0", "BendingSpeedDownC", "0", "BendingSpeedUp", "0", "BendingSpeedUpC", "0", "SwitchOverPtOffset", "0",
                          "ClampingPoint", "0", "ClampingPointC", "0", "DecompFactor", "0", "UpperDeadCentre", "0", "NumDieInserts", "0", "ToolStationOffset", "0",
                          "SheetHandling", ProfileHandling(sides, angles, i), "BackStopEdge", "-1,-1,-1,-1", "BackStopPosition", "0,0,0,0", "BackStopSnapping", "0,0,0,0",
                          "BSRefPointIndex", "0,0,0,0", "ElectricContactXB", "0,0,0,0", "BendSeqDependency", "0", "BendEdge", (i + 1).ToString(CultureInfo.InvariantCulture), "DeltaXPos", Num(Math.Round(sides(i), 4)),
                          "TurnUT", "0", "TurnLT", "0", "AcceptableCollision", "0", "SheetThicknessC", "0", "ReturnTraverseType", "0", "PeripheryStartType", "1",
                          "BAStopSynchronisation", "45", "LDCHalt", "0", "BoxBending", "0", "WarningState", "0",
                          "WarningValue", String.Join(",", Enumerable.Repeat("0", WarningCount)), "FlangeLength", "0", "Info", "", "UniqueID", "",
                          "NoClampingPointStop", "0", "NoBeamMove", "0", "DigitalOutput", "0,0,0,0", "DigitalOutputOn", "0,0,0,0", "DigitalOutputOff", "6,6,6,6",
                          "IPC_Temperature", "1", "IPC_SheetThickness", "0", "IPC_FrameDeflection", "1", "IPC_SpringBack", "0", "IPC_ToolOverLoad", "1",
                          "IPC_DynamicCrowning", "1", "IPC_DynCroFactor", "1", "IPC_SpringBackUnloading", "0.25", "IPC_SpringBackOvertake", "-1",
                          "IPC_SheetThicknessOvertake", "-1", "IPC_SpringBackEveryN", "1", "IPC_SheetThicknessEveryN", "1", "IPC_AMS", "0", "IPC_AMS_SpringBack", "0",
                          "IPC_AMS_SpringBackUnloading", "0", "IPC_AMSOvertake", "-1", "IPC_AMS_EveryN", "1", "IPC_AMS_SpringBackDBPresetY1", "0",
                          "IPC_AMS_SpringBackDBPresetY2", "0", "IPC_AMS_SpringBackManualPresetY1", "0", "IPC_AMS_SpringBackManualPresetY2", "0")
                    IdRef(w, "CreatorMacro", "BendMacro", macroIds(i))
                    w.WriteEndElement()
                Next
                w.WriteEndElement()
                w.WriteEndElement()
                w.WriteEndElement()
                w.WriteEndDocument()
            End Using
            Try
                Dim bendPart = XDocument.Load(fileName).Root.Element("BendPart")
                If bendPart.Element("Sections").Element("BendSection").Element("Macros").Elements("BendMacro").Count() <> sides.Count OrElse
                   bendPart.Element("Processes").Elements("BendProcess").Count() <> angles.Count Then Throw New IOException("Kirjutatud .bpx-i kontroll ebaõnnestus: " & fileName)
            Catch
                File.Delete(fileName)
                Throw
            End Try
            Return angles.Count
        End Function

        ''' <summary>Profiil Painutuse arvutusest: välismõõdud (OuterSegments) ja märgiga nurgad (Ups: üles +, alla −).</summary>
        Public Function ProfileFrom(result As Bending.FlatResult) As (Sides As Double(), Angles As Double())
            If result Is Nothing OrElse result.OuterSegments Is Nothing OrElse result.OuterSegments.Length <> result.Angles.Length + 1 Then
                Throw New InvalidDataException("Profiili mõõdud puuduvad.")
            End If
            Dim angles = Enumerable.Range(0, result.Angles.Length).Select(Function(i) If(i >= result.Ups.Length OrElse result.Ups(i), result.Angles(i), -result.Angles(i))).ToArray()
            Dim radii = Enumerable.Range(0, result.Angles.Length).Select(Function(i) result.RadiusAt(i)).ToArray()
            Dim deductions = Enumerable.Range(0, result.Angles.Length).Select(Function(i) If(i < result.Bends.Length, result.Bends(i).Deduction, Double.NaN)).ToArray()
            Return (PressSides(result.OuterSegments, result.Angles, radii, deductions, result.Thickness), angles)
        End Function
        ''' <summary>Profiil lahtilaotusest (Xpert 150 jaoks, kui sisend ei ole mõõtudest): kõik painde jooned paralleelsed ja üle detaili.
        ''' Välismõõt = tasane osa joonte vahel + pool mõlema külgneva painde mahaarvamisest (sama, millega lahtilaotus arvutati).
        ''' Nothing, kui detail ei ole lihtne profiil (ristuvad või lühikesed painded). Note: hoiatus, kui kontuur ei ole ristkülik.</summary>
        Public Function ProfileFromPattern(pattern As FlatPattern, bends As IEnumerable(Of BpxBend)) As (Sides As Double(), Angles As Double(), Length As Double, Note As String, Indices As Integer())?
            If pattern Is Nothing OrElse pattern.BendLines.Count = 0 OrElse pattern.Contours.Count <> 1 Then Return Nothing
            Dim byIndex = bends.ToDictionary(Function(b) b.BendIndex)
            Dim first = pattern.BendLines(0)
            Dim len0 = Math.Sqrt((first.X2 - first.X1) ^ 2 + (first.Y2 - first.Y1) ^ 2)
            If len0 < 0.01 Then Return Nothing
            Dim dx = (first.X2 - first.X1) / len0, dy = (first.Y2 - first.Y1) / len0
            Dim nx = -dy, ny = dx
            Dim outline = pattern.Contours(0).ToPoints(0.05)
            Dim minD = outline.Min(Function(p) p.X * dx + p.Y * dy), maxD = outline.Max(Function(p) p.X * dx + p.Y * dy)
            Dim minN = outline.Min(Function(p) p.X * nx + p.Y * ny), maxN = outline.Max(Function(p) p.X * nx + p.Y * ny)
            Dim width = maxD - minD
            Dim positions As New List(Of (Position As Double, Bend As BpxBend))
            Dim shortest = width
            For Each group In pattern.BendLines.GroupBy(Function(l) l.BendIndex)
                If Not byIndex.ContainsKey(group.Key) OrElse group.Any(Function(l) l.IsRolled) Then Return Nothing
                Dim lo = Double.MaxValue, hi = Double.MinValue, pos = Double.NaN
                For Each l In group
                    Dim ll = Math.Sqrt((l.X2 - l.X1) ^ 2 + (l.Y2 - l.Y1) ^ 2)
                    If ll < 0.01 OrElse Math.Abs((l.X2 - l.X1) / ll * dy - (l.Y2 - l.Y1) / ll * dx) > 0.001 Then Return Nothing
                    Dim p = l.X1 * nx + l.Y1 * ny
                    If Double.IsNaN(pos) Then pos = p
                    If Math.Abs(p - pos) > 0.01 Then Return Nothing
                    For Each t In {l.X1 * dx + l.Y1 * dy, l.X2 * dx + l.Y2 * dy}
                        lo = Math.Min(lo, t) : hi = Math.Max(hi, t)
                    Next
                Next
                ' Paine ulatub üle detaili (ava võib joone vahelt katkestada). Otsalõigetega profiilil (nt 45° nurgaliide, PDF-i
                ' profiilijoonis 11.12.2026) on mõni paine lühem: kuni pool detaili pikkusest on see veel profiil.
                If hi - lo < 0.5 * width Then Return Nothing
                shortest = Math.Min(shortest, hi - lo)
                positions.Add((pos, byIndex(group.Key)))
            Next
            positions.Sort(Function(a, b) a.Position.CompareTo(b.Position))
            Dim n = positions.Count
            Dim sides(n) As Double
            Dim angles(n - 1) As Double
            For i = 0 To n
                Dim start = If(i = 0, minN, positions(i - 1).Position)
                Dim finish = If(i = n, maxN, positions(i).Position)
                Dim side = finish - start
                If i > 0 Then side += positions(i - 1).Bend.Deduction / 2
                If i < n Then side += positions(i).Bend.Deduction / 2
                If Not (side > 0) Then Return Nothing
                sides(i) = side
            Next
            For i = 0 To n - 1
                Dim b = positions(i).Bend
                angles(i) = If(b.Up, b.Angle, -b.Angle)
            Next
            Dim box = width * (maxN - minN)
            Dim note = If(Math.Abs(Math.Abs(pattern.Contours(0).SignedArea()) - box) > Math.Max(1.0, box * 0.002),
                "Kontuur ei ole ristkülik: pingi profiil on detaili ümbrise järgi, kontrolli pingis tagatoe serva.", "")
            If shortest < width - 1.0 Then
                note = (note & " Painded on eri pikkusega (lühim " & shortest.ToString("0.#", CultureInfo.CurrentCulture) & " mm, otsalõiked): pingi programmis on painde pikkus " &
                    width.ToString("0.#", CultureInfo.CurrentCulture) & " mm, tööriistade pikkus ja jõud kontrolli pingis.").Trim()
            End If
            Dim pressSides = BpxExport.PressSides(sides, angles, positions.Select(Function(p) p.Bend.InnerRadius).ToList(),
                positions.Select(Function(p) p.Bend.Deduction).ToList(), pattern.Thickness)
            Return (pressSides, angles, width, note, positions.Select(Function(p) p.Bend.BendIndex).ToArray())
        End Function

        ''' <summary>Jagab lahtilaotuse painde joontel pindadeks. Nullpunkt nihutatakse lahtilaotuse vasakusse alumisse nurka (nagu DXF-is).</summary>
        Public Function Split(pattern As FlatPattern, bends As IEnumerable(Of BpxBend)) As BpxPart
            If pattern Is Nothing OrElse Not pattern.IsMerged OrElse pattern.Contours.Count <> 1 Then
                Throw New InvalidDataException("Pingi programmiks on vaja üht väliskontuuriga lahtilaotust.")
            End If
            Dim byIndex = bends.ToDictionary(Function(b) b.BendIndex)
            If pattern.BendLines.Count = 0 Then Throw New InvalidDataException("Lahtilaotusel ei ole painde jooni.")
            For Each line In pattern.BendLines
                If line.IsRolled Then Throw New NotSupportedException("Valtsitud (suure raadiusega) paine: pingi programmi ei tehta, see painutatakse sammudega käsitsi.")
                If Not byIndex.ContainsKey(line.BendIndex) Then Throw New InvalidDataException("Paindel " & (line.BendIndex + 1).ToString(CultureInfo.InvariantCulture) & " puuduvad pingi andmed.")
            Next
            For Each bend In byIndex.Values
                If bend.Angle >= Bending.ClosedHem.MinAngle Then Throw New NotSupportedException("Tagasipööre (180°) ei ole veel pingi programmis toetatud: tee see pingil käsitsi.")
                If Not (bend.Angle > 0 AndAlso bend.Angle < 180) Then Throw New InvalidDataException("Painde nurk peab olema 0…180°.")
            Next

            Dim ox = pattern.MinX, oy = pattern.MinY
            Dim graph As New Graph
            Dim outer = Shifted(pattern.Contours(0), ox, oy)
            If outer.SignedArea() < 0 Then outer = Reversed(outer)
            graph.AddLoop(outer)
            For Each hole In pattern.Holes
                Dim h = Shifted(hole, ox, oy)
                If h.SignedArea() > 0 Then h = Reversed(h)
                graph.AddLoop(h)
            Next

            ' Painde joone tükid: keskpunktist mõlemale poole lähima servani.
            Dim pieces As New List(Of (Bend As BpxBend, A As (X As Double, Y As Double), B As (X As Double, Y As Double), Dx As Double, Dy As Double))
            For Each line In pattern.BendLines
                Dim ax = line.X1 - ox, ay = line.Y1 - oy, bx = line.X2 - ox, by = line.Y2 - oy
                Dim length = Math.Sqrt((bx - ax) ^ 2 + (by - ay) ^ 2)
                If length < 0.01 Then Continue For
                Dim dx = (bx - ax) / length, dy = (by - ay) / length
                Dim chord = graph.Chord((ax + bx) / 2, (ay + by) / 2, dx, dy)
                Dim number = (line.BendIndex + 1).ToString(CultureInfo.InvariantCulture)
                If Not chord.HasValue Then Throw New InvalidDataException("Painde " & number & " joon ei ulatu kontuurini.")
                Dim c = chord.Value
                Dim near = Math.Min(Distance(c.A, (ax, ay)) + Distance(c.B, (bx, by)), Distance(c.A, (bx, by)) + Distance(c.B, (ax, ay)))
                If near > 2 * LineEndTolerance Then Throw New InvalidDataException("Painde " & number & " joon ei lõpe kontuuril (vahe " & near.ToString("0.##", CultureInfo.InvariantCulture) & " mm).")
                pieces.Add((byIndex(line.BendIndex), c.A, c.B, dx, dy))
            Next
            For i = 0 To pieces.Count - 1
                graph.AddChord(pieces(i).A, pieces(i).B, i)
            Next

            Dim faces = graph.Faces()
            Dim part As New BpxPart
            Dim positive = faces.Where(Function(f) f.Area > 0).ToList()
            Dim index As New Dictionary(Of Graph.Face, Integer)
            For Each face In positive
                index(face) = part.Surfaces.Count
                part.Surfaces.Add(New BpxSurface With {.Outer = Reversed(face.Ring), .Area = face.Area})
            Next
            For Each ring In faces.Where(Function(f) f.Area < 0)
                Dim p = ring.Ring.Vertices(0)
                ' 1.17.0: väljalõigatud keel (painde joon U-ava sees) puudutab ava serva; keele enda pinnad on rõngast väiksemad
                ' ja ei saa selle omanikuks olla.
                Dim hole = -ring.Area
                Dim owner = positive.Where(Function(f) f.Area > hole AndAlso Inside(f.Ring, p.X, p.Y)).OrderBy(Function(f) f.Area).FirstOrDefault()
                If owner Is Nothing Then Throw New InvalidDataException("Ava ei jäänud ühegi pinna sisse.")
                part.Surfaces(index(owner)).Holes.Add(Reversed(ring.Ring))
                part.Surfaces(index(owner)).Area += ring.Area
                ' Painde joon, mille üks pool on see rõngas, kuulub ümbritsevale pinnale.
                index(ring) = index(owner)
            Next

            ' Kontroll: pinnad katavad täpselt lahtilaotuse materjali.
            Dim material = outer.SignedArea() + pattern.Holes.Sum(Function(h) -Math.Abs(h.SignedArea()))
            Dim covered = part.Surfaces.Sum(Function(s) s.Area)
            If Math.Abs(covered - material) > Math.Max(0.5, material * 0.001) Then
                Throw New InvalidDataException("Lahtilaotuse jagamine pindadeks ei klapi (" & covered.ToString("0.#", CultureInfo.InvariantCulture) & " / " & material.ToString("0.#", CultureInfo.InvariantCulture) & " mm²).")
            End If

            For Each group In pieces.Select(Function(p, i) (Piece:=p, Index:=i)).GroupBy(Function(x) x.Piece.Bend.BendIndex).OrderBy(Function(g) g.Key)
                Dim first = group.First().Piece
                Dim number = (group.Key + 1).ToString(CultureInfo.InvariantCulture)
                ' 1.13.83 (kasutaja 22.12.2026: "Painde 1 joone tükid on eri pindade vahel"): ava, mis ulatub üle kahe paindejoone,
                ' poolitab nende vahelise pinna. Pingi enda programmides on iga tükk oma BendLine oma pindadega: esimene on põhijoon,
                ' ülejäänud selle CommonLines-is, sama makro ja üks protsess, BendLength = kogu ulatus. Üle ava jooksvat joont seal ei ole.
                Dim line As New BpxLine With {.Bend = first.Bend}
                Dim along = Function(p As (X As Double, Y As Double)) (p.X - first.A.X) * first.Dx + (p.Y - first.A.Y) * first.Dy
                For Each item In group.OrderBy(Function(x) along(x.Piece.A) + along(x.Piece.B))
                    Dim sides = graph.ChordFaces(item.Index)
                    Dim l = 0, r = 0
                    If Not index.TryGetValue(sides.Left, l) OrElse Not index.TryGetValue(sides.Right, r) Then
                        Throw New InvalidDataException("Painde " & number & " joone kõrval olevat pinda ei leitud: pingi programmi selle lahtilaotuse jaoks ei tehta.")
                    End If
                    Dim a = item.Piece.A, b = item.Piece.B
                    ' Tüki suund võib olla vastupidine: pinnad ja otsad vastavalt vahetuses.
                    If item.Piece.Dx * first.Dx + item.Piece.Dy * first.Dy < 0 Then
                        Dim t = l : l = r : r = t
                    End If
                    If along(a) > along(b) Then
                        Dim t = a : a = b : b = t
                    End If
                    If l = r Then Throw New InvalidDataException("Painde " & number & " joon ei jaga lahtilaotust kaheks (joon lõpeb materjali sees).")
                    line.Pieces.Add(New BpxLinePiece With {.X1 = a.X, .Y1 = a.Y, .X2 = b.X, .Y2 = b.Y, .Left = l, .Right = r})
                Next
                Dim start = line.Pieces.First(), finish = line.Pieces.Last()
                line.X1 = start.X1 : line.Y1 = start.Y1 : line.X2 = finish.X2 : line.Y2 = finish.Y2
                line.Left = start.Left : line.Right = start.Right
                line.Length = Distance((line.X1, line.Y1), (line.X2, line.Y2))
                part.Lines.Add(line)
            Next
            Return part
        End Function

        ''' <summary>Kirjutab .bpx faili (olemasolevat üle ei kirjutata) ja loeb selle kontrolliks tagasi.</summary>
        Public Function Write(fileName As String, pattern As FlatPattern, bends As IEnumerable(Of BpxBend), settings As BpxSettings) As BpxPart
            If settings Is Nothing Then Throw New ArgumentNullException(NameOf(settings))
            If Not (settings.Thickness > 0) Then Throw New ArgumentException("Paksus puudub.")
            If String.IsNullOrWhiteSpace(settings.UpperTool) OrElse String.IsNullOrWhiteSpace(settings.LowerTool) Then Throw New ArgumentException("Tempel ja matriits peavad olema valitud.")
            Dim part = Split(pattern, bends)
            Dim parallel = part.Lines.All(Function(l) Math.Abs((l.X2 - l.X1) * (part.Lines(0).Y2 - part.Lines(0).Y1) - (l.Y2 - l.Y1) * (part.Lines(0).X2 - part.Lines(0).X1)) <= 0.001 * l.Length * part.Lines(0).Length)
            part.Station = BpxToolStation.ForTools(settings.UpperTool, settings.LowerTool, part.Lines.Select(Function(l) l.Length).DefaultIfEmpty(0).Max(), parallel)
            If part.Station Is Nothing Then
                settings.Notes.Add("Tööriistade tükke faili ei pandud (" & settings.UpperTool.Trim() & " / " & settings.LowerTool.Trim() & "): sobivaid pikkusi ei ole pingi programmides nähtud. Lisa tööriistad pingis.")
            ElseIf Not parallel Then
                settings.Notes.Add("Painded on eri suundades: failis on üks tööriistajaam pikima painde järgi. Kontrolli pingis, et tempel ei lähe lühematel painetel vastu külgi.")
            End If
            If File.Exists(fileName) Then Throw New IOException("Fail on juba olemas: " & fileName)
            Dim folder = Path.GetDirectoryName(fileName)
            If Not String.IsNullOrEmpty(folder) Then Directory.CreateDirectory(folder)
            Dim xmlSettings As New XmlWriterSettings With {
                .Encoding = Encoding.Latin1, .Indent = True, .IndentChars = vbTab, .NewLineChars = vbCrLf,
                .NewLineOnAttributes = True, .NewLineHandling = NewLineHandling.Replace}
            Using stream As New FileStream(fileName, FileMode.CreateNew, FileAccess.Write, FileShare.None),
                  writer = XmlWriter.Create(stream, xmlSettings)
                WriteDocument(writer, part, settings)
            End Using
            Try
                Verify(fileName, part)
            Catch
                File.Delete(fileName)
                Throw
            End Try
            Return part
        End Function

        Private Sub WriteDocument(w As XmlWriter, part As BpxPart, s As BpxSettings)
            Dim id = 0
            Dim nextId As Func(Of String) = Function() As String
                             id += 1
                             Return id.ToString(CultureInfo.InvariantCulture)
                         End Function
            Dim now = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture)
            w.WriteStartDocument()
            w.WriteStartElement("BBX")
            w.WriteAttributeString("VERSION", "1.0")
            w.WriteComment(" Bystronic Bending eXchange XML File ")
            w.WriteStartElement("BendPart")
            Attrs(w, "Name", s.Name, "Description", "", "DateCreated", now, "LastUpdated", now, "CreatedBy", s.Author, "UpdatedBy", s.Author,
                  "SheetThickness", Num(s.Thickness), "SheetThicknessC", "0", "BendMethod", "1", "Info", "", "Version", "8.0.0", "ReducedGeometry", "1")
            Ref(w, "Material", "Material", s.Material)
            Ref(w, "UpperTool", "UpperTool", s.UpperTool)
            Ref(w, "LowerTool", "LowerTool", s.LowerTool)
            Ref(w, "Machine", "Machine", s.Machine)

            w.WriteStartElement("Sections")
            w.WriteStartElement("BendSection")
            w.WriteAttributeString("_ID", nextId())
            w.WriteStartElement("Macros")
            Dim macroIds As New List(Of String)
            For Each line In part.Lines
                w.WriteStartElement("BendMacro")
                Dim macro = nextId()
                macroIds.Add(macro)
                Attrs(w, "_ID", macro, "BendType", "0")
                w.WriteEndElement()
            Next
            w.WriteEndElement() : w.WriteEndElement() : w.WriteEndElement()

            w.WriteStartElement("Surfaces")
            Dim surfaceIds As New List(Of String)
            For Each surface In part.Surfaces
                w.WriteStartElement("BendSurface")
                Dim sid = nextId()
                surfaceIds.Add(sid)
                w.WriteAttributeString("_ID", sid)
                w.WriteStartElement("Outlines")
                Curve(w, surface.Outer, nextId)
                w.WriteEndElement()
                w.WriteStartElement("Holes")
                For Each hole In surface.Holes
                    Curve(w, hole, nextId)
                Next
                w.WriteEndElement()
                w.WriteStartElement("Extrusions")
                w.WriteEndElement()
                w.WriteEndElement()
            Next
            w.WriteEndElement()

            w.WriteStartElement("Lines")
            For i = 0 To part.Lines.Count - 1
                Dim line = part.Lines(i)
                WriteBendLine(w, line, 0, Num(PressDeduction(line.Bend, s.Thickness)), surfaceIds, macroIds(i), nextId)
            Next
            w.WriteEndElement()

            w.WriteStartElement("ToolSetups")
            Dim stationId = If(part.Station Is Nothing, "", WriteStation(w, part.Station, s, nextId))
            w.WriteEndElement()

            Dim zeros = String.Join(",", Enumerable.Repeat("0", AxisCount))
            w.WriteStartElement("Processes")
            ' Protsessid on joonte järjekorras (BendEdge), painutamise järjekord on BendSeqOrder, nagu pingi enda programmides.
            Dim sequence = Bending.BendOrdering.SequenceNumbers(part.Lines.Select(Function(l) l.Bend.BendIndex).ToList(), s.BendOrder)
            For i = 0 To part.Lines.Count - 1
                Dim line = part.Lines(i)
                w.WriteStartElement("BendProcess")
                Attrs(w, "_ID", nextId(), "BendSeqOrder", sequence(i).ToString(CultureInfo.InvariantCulture), "BendMethod", "1", "BendType", "0", "BendOperation", "0",
                      "BendLength", Num(line.Length), "BendAngle", Num(Math.Round(180 - line.Bend.Angle, 4)), "BendAngleC", "0", "BendAngleRC", "0", "BendAngleMC", "0", "NumCycles", "1",
                      "AxisPosition", zeros, "AxisPositionC", zeros, "AxisParked", zeros, "HCPressure", "0", "HCPressureC", "0",
                      "PressForce", Num(If(Double.IsFinite(line.Bend.Tons) AndAlso line.Bend.Tons > 0, line.Bend.Tons, 0)), "PressForceC", "0", "PressTime", "0.5",
                      "AxisDelay", "0", "ReturnTraverse", "0,0,0,0", "BendingSpeedDown", "10", "BendingSpeedDownC", "0", "BendingSpeedUp", "10", "BendingSpeedUpC", "0",
                      "SwitchOverPtOffset", "0", "ClampingPoint", Num(0.9 * s.Thickness), "ClampingPointC", "0", "DecompFactor", "0", "UpperDeadCentre", "50",
                      "NumDieInserts", "0", "ToolStationOffset", Num(If(part.Station Is Nothing, 0, part.Station.OffsetFor(line.Length))), "SheetHandling", If(line.Bend.Up, "0", "3"),
                      "BackStopEdge", "-1,-1,-1,-1", "BackStopPosition", "0,0,0,0", "BackStopSnapping", "0,0,0,0", "BSRefPointIndex", "0,0,0,0", "ElectricContactXB", "0,0,0,0",
                      "BendSeqDependency", "0", "BendEdge", (i + 1).ToString(CultureInfo.InvariantCulture), "DeltaXPos", "1", "TurnUT", "0", "TurnLT", "0", "AcceptableCollision", "0", "ReturnTraverseType", "0",
                      "PeripheryStartType", "1", "BAStopSynchronisation", "0", "LDCHalt", "0", "BoxBending", "0", "WarningState", "0",
                      "WarningValue", String.Join(",", Enumerable.Repeat("0", WarningCount)), "NoClampingPointStop", "0", "NoBeamMove", "0",
                      "IPC_Temperature", "1", "IPC_SheetThickness", "0", "IPC_FrameDeflection", "1", "IPC_SpringBack", "0", "IPC_ToolOverLoad", "1",
                      "IPC_DynamicCrowning", "1", "IPC_DynCroFactor", "1", "IPC_SpringBackUnloading", "0.25", "IPC_SpringBackOvertake", "-1",
                      "IPC_SheetThicknessOvertake", "-1", "IPC_SpringBackEveryN", "1", "IPC_SheetThicknessEveryN", "1", "IPC_AMS", "0", "IPC_AMS_SpringBack", "0",
                      "IPC_AMS_SpringBackUnloading", "0", "IPC_AMSOvertake", "-1", "IPC_AMS_EveryN", "1", "IPC_AMS_SpringBackDBPresetY1", "0",
                      "IPC_AMS_SpringBackDBPresetY2", "0", "IPC_AMS_SpringBackManualPresetY1", "0", "IPC_AMS_SpringBackManualPresetY2", "0")
                Ref(w, "UpperTool", "UpperTool", s.UpperTool)
                Ref(w, "LowerTool", "LowerTool", s.LowerTool)
                IdRef(w, "CreatorMacro", "BendMacro", macroIds(i))
                If stationId <> "" Then IdRef(w, "ToolStation", "BendToolStation", stationId)
                w.WriteEndElement()
            Next
            w.WriteEndElement()
            w.WriteEndElement()
            w.WriteEndElement()
            w.WriteEndDocument()
        End Sub

        ' Üks seadistus ühe jaamaga, nagu 175 pingi programmis 195-st.
        Private Function WriteStation(w As XmlWriter, station As BpxToolStation, s As BpxSettings, nextId As Func(Of String)) As String
            w.WriteStartElement("BendToolSetup")
            Attrs(w, "_ID", nextId())
            w.WriteStartElement("ToolStations")
            w.WriteStartElement("BendToolStation")
            Dim id = nextId()
            Attrs(w, "_ID", id, "UpperLeftPos", Num(station.UpperLeft), "UpperLength", Num(station.UpperLength), "LowerLeftPos", Num(station.LowerLeft), "LowerLength", Num(station.LowerLength),
                  "CommandDevice", "0", "TurnUT", "0", "TurnLT", "0", "AcceptableSegmentation", "0")
            Ref(w, "UpperTool", "UpperTool", s.UpperTool)
            Ref(w, "LowerTool", "LowerTool", s.LowerTool)
            w.WriteStartElement("UpperSegments")
            For Each length In station.Upper
                w.WriteStartElement("BendToolSegment")
                Attrs(w, "_ID", nextId(), "ToolSegmentType", "0", "Length", Num(length), "HornLength", "0", "HornHeight", "0")
                w.WriteEndElement()
            Next
            w.WriteEndElement()
            w.WriteStartElement("LowerSegments")
            For Each length In station.Lower
                w.WriteStartElement("BendToolSegment")
                Attrs(w, "_ID", nextId(), "ToolSegmentType", "0", "Length", Num(length))
                w.WriteEndElement()
            Next
            w.WriteEndElement()
            w.WriteEndElement()
            w.WriteEndElement()
            w.WriteEndElement()
            Return id
        End Function

        ' Põhijoon (tükk 0) ja selle CommonLines-is ülejäänud tükid, kõigil sama makro.
        Private Sub WriteBendLine(w As XmlWriter, line As BpxLine, number As Integer, deduction As String, surfaceIds As List(Of String), macro As String, nextId As Func(Of String))
            Dim piece = line.Pieces(number)
            w.WriteStartElement("BendLine")
            Attrs(w, "_ID", nextId(), "StartX", Num(piece.X1), "StartY", Num(piece.Y1), "EndX", Num(piece.X2), "EndY", Num(piece.Y2), "LengthReduction", deduction)
            IdRef(w, "LeftSurface", "BendSurface", surfaceIds(piece.Left))
            IdRef(w, "RightSurface", "BendSurface", surfaceIds(piece.Right))
            IdRef(w, "RelatedMacro", "BendMacro", macro)
            w.WriteStartElement("CommonLines")
            If number = 0 Then
                For k = 1 To line.Pieces.Count - 1
                    WriteBendLine(w, line, k, deduction, surfaceIds, macro, nextId)
                Next
            End If
            w.WriteEndElement()
            w.WriteEndElement()
        End Sub

        Private Sub Curve(w As XmlWriter, loopValue As FlatLoop, nextId As Func(Of String))
            w.WriteStartElement("Curve")
            Attrs(w, "_ID", nextId(), "ZHeight", "0")
            w.WriteStartElement("Vertices")
            For Each v In loopValue.Vertices
                w.WriteStartElement("Vertex")
                Attrs(w, "_ID", nextId(), "X", Num(v.X), "Y", Num(v.Y), "B", Num(v.Bulge))
                w.WriteEndElement()
            Next
            w.WriteEndElement()
            w.WriteEndElement()
        End Sub

        Private Sub Attrs(w As XmlWriter, ParamArray pairs As String())
            For i = 0 To pairs.Length - 1 Step 2
                w.WriteAttributeString(pairs(i), pairs(i + 1))
            Next
        End Sub

        Private Sub Ref(w As XmlWriter, refName As String, type As String, objName As String)
            w.WriteStartElement("BOSRef")
            Attrs(w, "refname", refName, "type", type, "objname", objName)
            w.WriteEndElement()
        End Sub

        Private Sub IdRef(w As XmlWriter, refName As String, type As String, id As String)
            w.WriteStartElement("BOSRef")
            Attrs(w, "refname", refName, "type", type, "_ID", id)
            w.WriteEndElement()
        End Sub

        ''' <summary>Xpert 150 lehe asend: 0 = üles, 2 = alla; 1/3 = sama, aga leht pööratud (teine ots tagapiiraja vastu).
        ''' Pööratakse, kui painde ees olev osa on pikem kui taga olev — nii on 249 painet 268-st väikese pingi programmides.</summary>
        ' Pink (BySoft, DIN 6935) mõõdab teravnurga (paine üle 90°, sisenurk alla 90°) külje painde välispinna puutujani, mitte
        ' virtuaalse teravnurgani nagu Lehemeister. Pingi programmid: Xpert 150 tagatugi (1.4301 t1 V10 130°: 2(DeltaXPos − X) = 0,48,
        ' teravnurgani oleks 7,7) ja Xpert 320 LengthReduction (110° 3,63, 94,5° 4,71 — puutujani 3,89/4,98, teravnurgani 9,1/5,9).
        ' Külje nihe mõlemal pool painet = (ri + t)·(tan(β/2) − 1); mahaarvamine väheneb kaks korda nii palju. Lahtilaotus ei muutu.
        ''' <summary>Teravnurga külje nihe pingi mõõdu jaoks (0, kui paine ei ole üle 90° või on tagasipööre). innerRadius NaN:
        ''' hinnang mahaarvamisest (k 0,4).</summary>
        Public Function AcuteSideShift(angle As Double, innerRadius As Double, deduction As Double, thickness As Double) As Double
            Dim beta = Math.Abs(angle)
            If Not (beta > 90.01) OrElse beta >= 179.5 OrElse Not (thickness > 0) Then Return 0
            Dim phi = beta * Math.PI / 180
            Dim tn = Math.Tan(phi / 2)
            Dim r = innerRadius
            If Not (r >= 0) Then r = If(Double.IsFinite(deduction), Math.Max(0, (deduction + phi * 0.4 * thickness - 2 * thickness * tn) / (2 * tn - phi)), 0)
            Return (r + thickness) * (tn - 1)
        End Function

        ''' <summary>Mahaarvamine pingi mõõdusüsteemis (teravnurgal puutujani), .bpx LengthReduction.</summary>
        Public Function PressDeduction(bend As BpxBend, thickness As Double) As Double
            Return bend.Deduction - 2 * AcuteSideShift(bend.Angle, bend.InnerRadius, bend.Deduction, thickness)
        End Function

        ''' <summary>Profiili välismõõdud pingi mõõdusüsteemis: teravnurga kõrval puutujani (vt <see cref="AcuteSideShift"/>).</summary>
        Public Function PressSides(sides As IList(Of Double), angles As IList(Of Double), radii As IList(Of Double), deductions As IList(Of Double), thickness As Double) As Double()
            Dim result = sides.ToArray()
            For i = 0 To Math.Min(angles.Count, sides.Count - 1) - 1
                Dim r = If(radii IsNot Nothing AndAlso i < radii.Count, radii(i), Double.NaN)
                Dim v = If(deductions IsNot Nothing AndAlso i < deductions.Count, deductions(i), Double.NaN)
                Dim shift = AcuteSideShift(angles(i), r, v, thickness)
                result(i) -= shift
                result(i + 1) -= shift
            Next
            If result.Any(Function(x) Not (x > 0)) Then
                Throw New ArgumentException("Teravnurga külg on pingi mõõdus (puutujani) liiga lühike: " & String.Join(" | ", result.Select(Function(x) x.ToString("0.##", CultureInfo.CurrentCulture))))
            End If
            Return result
        End Function

        Friend Function ProfileHandling(sides As IList(Of Double), angles As IList(Of Double), index As Integer) As String
            Dim before = 0.0, after = 0.0
            For k = 0 To sides.Count - 1
                If k <= index Then before += sides(k) Else after += sides(k)
            Next
            Dim turned = before > after
            If angles(index) > 0 Then Return If(turned, "1", "0")
            Return If(turned, "3", "2")
        End Function

        Private Function Num(value As Double) As String
            If Math.Abs(value) < 0.000000000001 Then Return "0"
            Return value.ToString("G15", CultureInfo.InvariantCulture)
        End Function

        ' Tagasilugemine: XML, pinnad, jooned ja protsessid.
        Private Sub Verify(fileName As String, part As BpxPart)
            Dim doc = XDocument.Load(fileName)
            Dim root = doc.Root
            If root Is Nothing OrElse root.Name.LocalName <> "BBX" Then Throw New IOException("Kirjutatud .bpx ei ole BBX-fail.")
            Dim bendPart = root.Element("BendPart")
            If bendPart Is Nothing OrElse bendPart.Element("Surfaces").Elements("BendSurface").Count() <> part.Surfaces.Count OrElse
               bendPart.Element("Lines").Elements("BendLine").Count() <> part.Lines.Count OrElse
               bendPart.Element("Lines").Descendants("BendLine").Count() <> part.Lines.Sum(Function(l) l.Pieces.Count) OrElse
               bendPart.Element("Processes").Elements("BendProcess").Count() <> part.Lines.Count Then
                Throw New IOException("Kirjutatud .bpx-i kontroll ebaõnnestus: " & fileName)
            End If
        End Sub

        Private Function Distance(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) As Double
            Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2)
        End Function

        Private Function Shifted(source As FlatLoop, ox As Double, oy As Double) As FlatLoop
            Dim result As New FlatLoop
            For Each v In source.Vertices
                result.Vertices.Add(New FlatVertex(v.X - ox, v.Y - oy, v.Bulge))
            Next
            Return result
        End Function

        ' Vastupidine suund: lõigu i→i+1 kaar on nüüd lõigul i+1→i, märk vastupidi.
        Friend Function Reversed(source As FlatLoop) As FlatLoop
            Dim n = source.Vertices.Count
            Dim result As New FlatLoop
            For k = 0 To n - 1
                Dim v = source.Vertices(n - 1 - k)
                Dim bulge = source.Vertices(((n - 2 - k) Mod n + n) Mod n).Bulge
                result.Vertices.Add(New FlatVertex(v.X, v.Y, -bulge))
            Next
            Return result
        End Function

        Private Function Inside(loopValue As FlatLoop, x As Double, y As Double) As Boolean
            Dim pts = loopValue.ToPoints(0.01)
            Dim result = False
            For i = 0 To pts.Count - 1
                Dim a = pts(i), b = pts((i + 1) Mod pts.Count)
                If (a.Y > y) <> (b.Y > y) AndAlso x < a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y) Then result = Not result
            Next
            Return result
        End Function

        ' Tasandiline graaf: kontuuride lõigud (sirged ja kaared) ning painde kõõlud; tahud leitakse poolservade kaudu (materjal vasakul).
        Private NotInheritable Class Graph
            Public Class Face
                Public Property Ring As FlatLoop
                Public Property Area As Double
            End Class

            Private Class Segment
                Public A As (X As Double, Y As Double)
                Public B As (X As Double, Y As Double)
                Public Bulge As Double
                Public ReadOnly Cuts As New List(Of (U As Double, P As (X As Double, Y As Double)))
            End Class

            Private Class HalfEdge
                Public Tail As Integer
                Public Head As Integer
                Public Bulge As Double
                Public Material As Boolean
                Public Chord As Integer = -1
                Public Forward As Boolean
                Public Twin As Integer
                Public Angle As Double
                Public Face As Face
            End Class

            Private ReadOnly segments As New List(Of Segment)
            Private ReadOnly chords As New List(Of (A As (X As Double, Y As Double), B As (X As Double, Y As Double), Index As Integer))
            Private ReadOnly points As New List(Of (X As Double, Y As Double))
            Private ReadOnly edges As New List(Of HalfEdge)
            Private built As Boolean

            Public Sub AddLoop(source As FlatLoop)
                Dim n = source.Vertices.Count
                For i = 0 To n - 1
                    Dim a = source.Vertices(i), b = source.Vertices((i + 1) Mod n)
                    If Math.Abs(a.X - b.X) < PointTolerance AndAlso Math.Abs(a.Y - b.Y) < PointTolerance Then Continue For
                    segments.Add(New Segment With {.A = (a.X, a.Y), .B = (b.X, b.Y), .Bulge = a.Bulge})
                Next
            End Sub

            ' Sirge m + s·d lõikumine kontuuriga: lähimad punktid mõlemal pool m-i. Lõikekohad jäetakse lõikude jagamiseks meelde.
            Public Function Chord(mx As Double, my As Double, dx As Double, dy As Double) As (A As (X As Double, Y As Double), B As (X As Double, Y As Double))?
                Dim bestMinus = Double.NegativeInfinity, bestPlus = Double.PositiveInfinity
                Dim hitMinus As (Seg As Segment, U As Double, P As (X As Double, Y As Double)) = Nothing
                Dim hitPlus As (Seg As Segment, U As Double, P As (X As Double, Y As Double)) = Nothing
                For Each seg In segments
                    For Each hit In Hits(seg, mx, my, dx, dy)
                        If hit.S < -0.000001 AndAlso hit.S > bestMinus Then bestMinus = hit.S : hitMinus = (seg, hit.U, hit.P)
                        If hit.S > 0.000001 AndAlso hit.S < bestPlus Then bestPlus = hit.S : hitPlus = (seg, hit.U, hit.P)
                    Next
                Next
                If hitMinus.Seg Is Nothing OrElse hitPlus.Seg Is Nothing Then Return Nothing
                hitMinus.Seg.Cuts.Add((hitMinus.U, hitMinus.P))
                hitPlus.Seg.Cuts.Add((hitPlus.U, hitPlus.P))
                Return (hitMinus.P, hitPlus.P)
            End Function

            Public Sub AddChord(a As (X As Double, Y As Double), b As (X As Double, Y As Double), index As Integer)
                chords.Add((a, b, index))
            End Sub

            Public Function ChordFaces(index As Integer) As (Left As Face, Right As Face)
                Build()
                Dim forward = edges.First(Function(e) e.Chord = index AndAlso e.Forward)
                Return (forward.Face, edges(forward.Twin).Face)
            End Function

            Public Function Faces() As List(Of Face)
                Build()
                Dim result As New List(Of Face)
                Dim outgoing = Enumerable.Range(0, points.Count).Select(Function(i) New List(Of Integer)).ToList()
                For i = 0 To edges.Count - 1
                    outgoing(edges(i).Tail).Add(i)
                Next
                For Each list In outgoing
                    list.Sort(Function(a, b) edges(a).Angle.CompareTo(edges(b).Angle))
                Next
                For start = 0 To edges.Count - 1
                    If Not edges(start).Material OrElse edges(start).Face IsNot Nothing Then Continue For
                    Dim face As New Face With {.Ring = New FlatLoop}
                    Dim current = start, guard = 0
                    Do
                        Dim e = edges(current)
                        If Not e.Material Then Throw New InvalidDataException("Lahtilaotuse pindadeks jagamine ebaõnnestus (servad ristuvad).")
                        e.Face = face
                        Dim p = points(e.Tail)
                        face.Ring.Vertices.Add(New FlatVertex(p.X, p.Y, e.Bulge))
                        Dim around = outgoing(e.Head)
                        Dim k = around.IndexOf(e.Twin)
                        current = around((k - 1 + around.Count) Mod around.Count)
                        guard += 1
                        If guard > edges.Count Then Throw New InvalidDataException("Lahtilaotuse pindadeks jagamine ei sulgunud.")
                    Loop While current <> start
                    face.Area = face.Ring.SignedArea()
                    result.Add(face)
                Next
                Return result
            End Function

            Private Sub Build()
                If built Then Return
                built = True
                For Each seg In segments
                    Dim cuts = seg.Cuts.Where(Function(c) c.U > 0.0000001 AndAlso c.U < 1 - 0.0000001).OrderBy(Function(c) c.U).ToList()
                    Dim previousU = 0.0, previous = seg.A
                    Dim sweep = 4 * Math.Atan(seg.Bulge)
                    For Each cut In cuts.Concat({(1.0, seg.B)})
                        Dim bulge = If(seg.Bulge = 0, 0, Math.Tan(sweep * (cut.Item1 - previousU) / 4))
                        AddEdge(previous, cut.Item2, bulge, True, -1)
                        previousU = cut.Item1 : previous = cut.Item2
                    Next
                Next
                For Each c In chords
                    AddEdge(c.A, c.B, 0, True, c.Index)
                Next
            End Sub

            Private Sub AddEdge(a As (X As Double, Y As Double), b As (X As Double, Y As Double), bulge As Double, material As Boolean, chordIndex As Integer)
                Dim ia = PointIndex(a), ib = PointIndex(b)
                If ia = ib Then Return
                Dim first As New HalfEdge With {.Tail = ia, .Head = ib, .Bulge = bulge, .Material = material, .Chord = chordIndex, .Forward = True, .Twin = edges.Count + 1}
                Dim second As New HalfEdge With {.Tail = ib, .Head = ia, .Bulge = -bulge, .Material = chordIndex >= 0, .Chord = chordIndex, .Forward = False, .Twin = edges.Count}
                first.Angle = StartAngle(points(ia), points(ib), bulge)
                second.Angle = StartAngle(points(ib), points(ia), -bulge)
                edges.Add(first) : edges.Add(second)
            End Sub

            Private Function PointIndex(p As (X As Double, Y As Double)) As Integer
                For i = 0 To points.Count - 1
                    If Math.Abs(points(i).X - p.X) < PointTolerance AndAlso Math.Abs(points(i).Y - p.Y) < PointTolerance Then Return i
                Next
                points.Add(p)
                Return points.Count - 1
            End Function

            ' Väljumissuund: kõõl pööratud poole kaare nurga võrra (positiivne kaar = vastupäeva).
            Private Shared Function StartAngle(a As (X As Double, Y As Double), b As (X As Double, Y As Double), bulge As Double) As Double
                Dim turn = -2 * Math.Atan(bulge)
                Dim dx = b.X - a.X, dy = b.Y - a.Y
                Return Math.Atan2(dx * Math.Sin(turn) + dy * Math.Cos(turn), dx * Math.Cos(turn) - dy * Math.Sin(turn))
            End Function

            Private Shared Iterator Function Hits(seg As Segment, mx As Double, my As Double, dx As Double, dy As Double) As IEnumerable(Of (S As Double, U As Double, P As (X As Double, Y As Double)))
                Dim ex = seg.B.X - seg.A.X, ey = seg.B.Y - seg.A.Y
                If Math.Abs(seg.Bulge) < 0.000000001 Then
                    Dim denom = dx * ey - dy * ex
                    If Math.Abs(denom) < 0.000000000001 Then Return
                    Dim qx = seg.A.X - mx, qy = seg.A.Y - my
                    Dim s = (qx * ey - qy * ex) / denom
                    Dim u = (qx * dy - qy * dx) / denom
                    If u < -0.0000001 OrElse u > 1 + 0.0000001 Then Return
                    u = Math.Min(1, Math.Max(0, u))
                    Dim p = If(u < 0.0000001, seg.A, If(u > 1 - 0.0000001, seg.B, (seg.A.X + ex * u, seg.A.Y + ey * u)))
                    Yield (s, u, p)
                    Return
                End If
                Dim c = Math.Sqrt(ex * ex + ey * ey)
                Dim sweep = 4 * Math.Atan(seg.Bulge)
                Dim sag = seg.Bulge * c / 2
                Dim r = (c * c / 4 + sag * sag) / (2 * Math.Abs(sag))
                Dim h = (r - Math.Abs(sag)) * Math.Sign(seg.Bulge)
                Dim cx = (seg.A.X + seg.B.X) / 2 - ey / c * h, cy = (seg.A.Y + seg.B.Y) / 2 + ex / c * h
                Dim startAngle = Math.Atan2(seg.A.Y - cy, seg.A.X - cx)
                Dim fx = mx - cx, fy = my - cy
                Dim bq = fx * dx + fy * dy
                Dim disc = bq * bq - (fx * fx + fy * fy - r * r)
                If disc < 0 Then Return
                For Each s In {-bq - Math.Sqrt(disc), -bq + Math.Sqrt(disc)}
                    Dim px = mx + s * dx, py = my + s * dy
                    Dim a = Math.Atan2(py - cy, px - cx) - startAngle
                    If sweep > 0 Then
                        While a < -0.0000001 : a += 2 * Math.PI : End While
                        While a >= 2 * Math.PI - 0.0000001 : a -= 2 * Math.PI : End While
                    Else
                        While a > 0.0000001 : a -= 2 * Math.PI : End While
                        While a <= -2 * Math.PI + 0.0000001 : a += 2 * Math.PI : End While
                    End If
                    Dim u = a / sweep
                    If u < -0.0000001 OrElse u > 1 + 0.0000001 Then Continue For
                    Dim p = If(u < 0.0000001, seg.A, If(u > 1 - 0.0000001, seg.B, (px, py)))
                    Yield (s, Math.Min(1, Math.Max(0, u)), p)
                Next
            End Function
        End Class
    End Module
End Namespace
