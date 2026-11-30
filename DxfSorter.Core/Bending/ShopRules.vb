Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Töökoja tööriistavalik paksuse järgi (BySofti Parts-arhiivi tööriistaga painded, koondarvud): (materjalipere, paksus) → paarid osakaaluga.
    ' BendAdvisor järjestab soovitused kõigepealt selle järgi; tabelist puuduval paksusel jääb reegel V ≈ 8 × t (t < 3) või V ≈ 6 × t (t ≥ 3).
    ' Allikas: programmi sisse ehitatud Rules/tookoja_tooriistad.csv; kasutaja kaustas sama nimega fail asendab selle.
    Public Class ShopToolStats
        Public Const FileName As String = "tookoja_tooriistad.csv"

        Public Class Entry
            Public Property Family As String = ""
            Public Property Thickness As Double
            Public Property Bends As Integer
            Public Property DieName As String = ""
            Public Property PunchName As String = ""
            ' Paari osakaal (%) selle pere ja paksuse painetest.
            Public Property Share As Double
        End Class

        Public ReadOnly Property Entries As New List(Of Entry)
        Public ReadOnly Property Problems As New List(Of String)
        Public Property Origin As String = ""

        Private Shared _active As ShopToolStats
        ' Kasutatav statistika (vaikimisi programmi sisse ehitatud).
        Public Shared Property Active As ShopToolStats
            Get
                If _active Is Nothing Then _active = LoadEmbedded()
                Return _active
            End Get
            Set(value As ShopToolStats)
                _active = value
            End Set
        End Property

        Public Shared Function LoadEmbedded() As ShopToolStats
            Dim stats = Parse(BendRules.EmbeddedText(FileName))
            stats.Origin = "programmi sisse ehitatud"
            Return stats
        End Function

        ' Kasutaja kaustas olev fail, kui see on olemas ja sisaldab ridu; muidu programmi sisse ehitatud.
        Public Shared Function LoadDefault(userFolder As String) As ShopToolStats
            Dim custom = If(String.IsNullOrEmpty(userFolder), "", System.IO.Path.Combine(userFolder, FileName))
            If custom <> "" AndAlso File.Exists(custom) Then
                Dim stats = Parse(File.ReadAllText(custom, Encoding.UTF8))
                stats.Origin = custom
                If stats.Entries.Count > 0 Then Return stats
                Dim fallback = LoadEmbedded()
                fallback.Problems.Add(custom & ": ühtegi rida ei saanud lugeda, kasutan programmi sisse ehitatud statistikat")
                fallback.Problems.AddRange(stats.Problems)
                Return fallback
            End If
            Return LoadEmbedded()
        End Function

        Public Shared Function Parse(text As String) As ShopToolStats
            Dim stats As New ShopToolStats
            Dim lines = If(text, "").Split({vbCrLf, vbLf}, StringSplitOptions.None)
            For i = 0 To lines.Length - 1
                Dim line = lines(i).Trim()
                If line = "" OrElse line.StartsWith("#") OrElse line.StartsWith("materjalipere", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim f = VerifiedBends.SplitCsv(line)
                Dim t, share As Double
                Dim bends As Integer
                If f.Count < 6 OrElse Not BendRules.TryNum(f(1), t) OrElse Not BendRules.TryNum(f(5), share) OrElse f(3).Trim() = "" OrElse f(4).Trim() = "" Then
                    stats.Problems.Add("rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": vaja materjalipere;paksus;painded;matriits;tempel;osakaal")
                    Continue For
                End If
                Integer.TryParse(f(2).Trim(), bends)
                stats.Entries.Add(New Entry With {.Family = f(0).Trim(), .Thickness = t, .Bends = bends, .DieName = f(3).Trim(), .PunchName = f(4).Trim(), .Share = share})
            Next
            Return stats
        End Function

        ' Materjalipere materjali nime järgi (sama reegel nagu statistika koostamisel, bends_sum.py).
        Public Shared Function Family(materialName As String) As String
            Dim u = If(materialName, "").ToUpperInvariant()
            If u.StartsWith("1.4") OrElse u.Contains("AISI") OrElse u.Contains("RST") Then Return "roostevaba"
            If u.StartsWith("AW") OrElse u.Contains("ALU") OrElse u.Contains("5754") Then Return "alumiinium"
            If u.Contains("HARDOX") OrElse u.Contains("WELDOX") OrElse u.Contains("STRENX") OrElse u.Contains("DOMEX") OrElse u.Contains("ALFORM") OrElse u.Contains("S355") OrElse u.Contains("S420") OrElse u.Contains("MC") Then Return "kõrgtugev"
            If u.Contains("DX5") OrElse u.Contains("ZN") OrElse u.Contains("TSINK") Then Return "tsingitud"
            Return "teras"
        End Function

        ' Tööriista nimi võrdluseks: BySofti lisatunnus (" - BY20132") ära, tühikud ühtlustatud, suurtähed.
        Public Shared Function ToolKey(name As String) As String
            Dim s = If(name, "")
            Dim cut = s.IndexOf(" - ", StringComparison.Ordinal)
            If cut > 0 Then s = s.Substring(0, cut)
            Return String.Join(" ", s.Split(New Char() {" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant()
        End Function

        Private Function Rows(material As BendMaterial, thickness As Double) As IEnumerable(Of Entry)
            If material Is Nothing OrElse Not (thickness > 0) Then Return Enumerable.Empty(Of Entry)()
            Dim fam = Family(material.Name)
            Return Entries.Where(Function(e) String.Equals(e.Family, fam, StringComparison.OrdinalIgnoreCase) AndAlso Math.Abs(e.Thickness - thickness) < 0.001)
        End Function

        ' Matriitsi osakaal (%) = selle matriitsiga paaride osakaalude summa; 0, kui statistikat pole.
        Public Function DieShare(material As BendMaterial, thickness As Double, die As DieTool) As Double
            If die Is Nothing Then Return 0
            Dim key = ToolKey(die.Name)
            Return Rows(material, thickness).Where(Function(e) ToolKey(e.DieName) = key).Sum(Function(e) e.Share)
        End Function

        ' Paari osakaal (%); 0, kui statistikat pole.
        Public Function PairShare(material As BendMaterial, thickness As Double, die As DieTool, punch As PunchTool) As Double
            If die Is Nothing OrElse punch Is Nothing Then Return 0
            Dim dieKey = ToolKey(die.Name)
            Dim punchKey = ToolKey(punch.Name)
            Return Rows(material, thickness).Where(Function(e) ToolKey(e.DieName) = dieKey AndAlso ToolKey(e.PunchName) = punchKey).Sum(Function(e) e.Share)
        End Function

        ' Kas sellel perel ja paksusel on statistika.
        Public Function Covers(material As BendMaterial, thickness As Double) As Boolean
            Return Rows(material, thickness).Any()
        End Function

        ' Siht-V statistikata paksusel: õhuke leht 8 × t, alates 3 mm 6 × t (töökoja tava V ≈ 5–6,5 × t, ANALYYS 30.11.2026 §2).
        Public Shared Function PreferredOpening(thickness As Double) As Double
            Return If(thickness >= 3 - 0.001, 6, 8) * thickness
        End Function
    End Class

    Public Enum BendRuleKind
        OpeningRange
        MinFlange
        Forbidden
        Doubtful
        FlatCorrection
        MachineSplit
        MachineMax
    End Enum

    ' Üks painutajate reegel (painutus_reeglid.csv rida).
    Public Class BendRule
        Public Property Kind As BendRuleKind
        Public Property Material As String = ""
        Public Property Thickness As Double = Double.NaN
        Public Property Die As String = ""
        Public Property Punch As String = ""
        Public Property Machine As String = ""
        Public Property Value1 As Double = Double.NaN
        Public Property Value2 As Double = Double.NaN
        Public Property Value3 As Double = Double.NaN
        Public Property Note As String = ""
    End Class

    ' Painutajate reeglid (Painutus INFO): min/optimaalne/max V paksuse järgi, lühim äär, keelatud ja kahtlased tööriistapaarid,
    ' PL-parandused ja pingi piirid. Reeglid on failis, mida painutajad ise täiendavad, mitte koodis:
    ' %LOCALAPPDATA%\DxfSorter\Painutus\painutus_reeglid.csv või ühine fail, mille tee (fail või kaust) on samas kaustas failis
    ' reeglite_asukoht.txt. Faili tüüp asendab sisse ehitatud sama tüübi read; puuduvad tüübid tulevad programmist (Rules/painutus_reeglid.csv).
    ' Keelatud paar on keeld (BendCalculator.CheckMachine: punane märk), ülejäänud on märkused; arvutust reeglid ei muuda.
    Public Class BendRules
        Public Const FileName As String = "painutus_reeglid.csv"
        Public Const LocationFileName As String = "reeglite_asukoht.txt"
        Public Const Header As String = "reegel;materjal;paksus;matriits;tempel;pink;vaartus1;vaartus2;vaartus3;markus"

        Public ReadOnly Property Rules As New List(Of BendRule)
        Public ReadOnly Property Problems As New List(Of String)
        Public Property Origin As String = ""

        Private Shared _active As BendRules
        ' Kasutatavad reeglid (vaikimisi programmi sisse ehitatud); Painde kontrolli aken seab need LoadDefault-iga.
        Public Shared Property Active As BendRules
            Get
                If _active Is Nothing Then _active = LoadEmbedded()
                Return _active
            End Get
            Set(value As BendRules)
                _active = value
            End Set
        End Property

        Friend Shared Function EmbeddedText(name As String) As String
            Dim assembly = GetType(BendRules).Assembly
            Using stream = assembly.GetManifestResourceStream("BendRules." & name)
                If stream Is Nothing Then Return ""
                Using reader As New StreamReader(stream, Encoding.UTF8)
                    Return reader.ReadToEnd()
                End Using
            End Using
        End Function

        Friend Shared Function TryNum(text As String, ByRef value As Double) As Boolean
            Return Double.TryParse(If(text, "").Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value)
        End Function

        Public Shared Function LoadEmbedded() As BendRules
            Dim rules = Parse(EmbeddedText(FileName))
            rules.Origin = "programmi sisse ehitatud"
            Return rules
        End Function

        ' Reeglifaili asukoht: kasutaja kaustas painutus_reeglid.csv; kui seda pole, siis reeglite_asukoht.txt esimene rida (fail või kaust).
        ' "" = faili pole, kasutatakse programmi sisse ehitatud reegleid.
        Public Shared Function FindFile(userFolder As String) As String
            If String.IsNullOrEmpty(userFolder) Then Return ""
            Dim local = System.IO.Path.Combine(userFolder, FileName)
            If File.Exists(local) Then Return local
            Dim pointer = System.IO.Path.Combine(userFolder, LocationFileName)
            If Not File.Exists(pointer) Then Return ""
            Dim target = File.ReadAllLines(pointer, Encoding.UTF8).Select(Function(l) l.Trim().Trim(""""c)).FirstOrDefault(Function(l) l <> "" AndAlso Not l.StartsWith("#"))
            If String.IsNullOrEmpty(target) Then Return ""
            If Directory.Exists(target) Then target = System.IO.Path.Combine(target, FileName)
            Return target
        End Function

        Public Shared Function LoadDefault(userFolder As String) As BendRules
            Dim builtIn = LoadEmbedded()
            Dim path = FindFile(userFolder)
            If path = "" Then Return builtIn
            Dim text As String
            Try
                If Not File.Exists(path) Then
                    builtIn.Problems.Add(path & ": faili ei leitud (vt " & LocationFileName & "), kasutan programmi sisse ehitatud reegleid")
                    Return builtIn
                End If
                text = File.ReadAllText(path, Encoding.UTF8)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                builtIn.Problems.Add(path & ": " & ex.Message & " — kasutan programmi sisse ehitatud reegleid")
                Return builtIn
            End Try
            Dim fromFile = Parse(text)
            Return Merge(builtIn, fromFile, path)
        End Function

        ' Faili reeglid asendavad sisse ehitatud sama tüübi read; tüübid, mida failis pole, jäävad sisse ehitatud reeglitest.
        Public Shared Function Merge(builtIn As BendRules, fromFile As BendRules, origin As String) As BendRules
            Dim result As New BendRules With {.Origin = origin}
            Dim kinds = fromFile.Rules.Select(Function(r) r.Kind).Distinct().ToList()
            result.Rules.AddRange(fromFile.Rules)
            result.Rules.AddRange(builtIn.Rules.Where(Function(r) Not kinds.Contains(r.Kind)))
            result.Problems.AddRange(fromFile.Problems.Select(Function(p) System.IO.Path.GetFileName(origin) & " " & p))
            Return result
        End Function

        Private Shared Function KindOf(text As String, ByRef kind As BendRuleKind) As Boolean
            Select Case text.Trim().ToLowerInvariant()
                Case "v", "v_ava" : kind = BendRuleKind.OpeningRange
                Case "aar", "äär", "min_aar" : kind = BendRuleKind.MinFlange
                Case "keelatud" : kind = BendRuleKind.Forbidden
                Case "kahtlane" : kind = BendRuleKind.Doubtful
                Case "pl_parandus", "parandus" : kind = BendRuleKind.FlatCorrection
                Case "pink_poolita" : kind = BendRuleKind.MachineSplit
                Case "pink_max" : kind = BendRuleKind.MachineMax
                Case Else : Return False
            End Select
            Return True
        End Function

        ' V-ava väärtus: "V16", "16" või "16 mm".
        Private Shared Function TryOpening(text As String, ByRef value As Double) As Boolean
            Dim s = If(text, "").Trim().TrimStart("V"c, "v"c).Replace("mm", "").Trim()
            Return TryNum(s, value)
        End Function

        Public Shared Function Parse(text As String) As BendRules
            Dim rules As New BendRules
            Dim lines = If(text, "").Split({vbCrLf, vbLf}, StringSplitOptions.None)
            For i = 0 To lines.Length - 1
                Dim line = lines(i).Trim()
                If line = "" OrElse line.StartsWith("#") OrElse line.StartsWith("reegel;", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim where = "rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": "
                Dim f = VerifiedBends.SplitCsv(line)
                While f.Count < 10 : f.Add("") : End While
                Dim kind As BendRuleKind
                If Not KindOf(f(0), kind) Then
                    rules.Problems.Add(where & "tundmatu reegel '" & f(0).Trim() & "'")
                    Continue For
                End If
                Dim rule As New BendRule With {.Kind = kind, .Material = f(1).Trim(), .Die = f(3).Trim(), .Punch = f(4).Trim(), .Machine = f(5).Trim(), .Note = String.Join(";", f.Skip(9)).Trim()}
                Dim v As Double
                If f(2).Trim() <> "" Then
                    If Not TryNum(f(2), v) OrElse Not (v > 0) Then rules.Problems.Add(where & "paksus '" & f(2).Trim() & "' ei ole arv") : Continue For
                    rule.Thickness = v
                End If
                Dim isOpening = (kind = BendRuleKind.OpeningRange)
                For k = 0 To 2
                    Dim cell = f(6 + k).Trim()
                    If cell = "" Then Continue For
                    If Not If(isOpening, TryOpening(cell, v), TryNum(cell, v)) Then rules.Problems.Add(where & "vaartus" & (k + 1).ToString(CultureInfo.InvariantCulture) & " '" & cell & "' ei ole arv") : rule = Nothing : Exit For
                    Select Case k
                        Case 0 : rule.Value1 = v
                        Case 1 : rule.Value2 = v
                        Case Else : rule.Value3 = v
                    End Select
                Next
                If rule Is Nothing Then Continue For
                Dim missing = MissingField(rule)
                If missing <> "" Then rules.Problems.Add(where & missing) : Continue For
                rules.Rules.Add(rule)
            Next
            Return rules
        End Function

        Private Shared Function MissingField(rule As BendRule) As String
            Select Case rule.Kind
                Case BendRuleKind.OpeningRange
                    If Double.IsNaN(rule.Thickness) Then Return "V-reeglil puudub paksus"
                    If Double.IsNaN(rule.Value1) AndAlso Double.IsNaN(rule.Value3) Then Return "V-reeglil puudub min ja max V"
                Case BendRuleKind.MinFlange
                    If Double.IsNaN(rule.Thickness) Then Return "ääre reeglil puudub paksus"
                    If Double.IsNaN(rule.Value2) Then Return "ääre reeglil puudub min välismõõt (vaartus2)"
                Case BendRuleKind.Forbidden, BendRuleKind.Doubtful
                    If rule.Die = "" OrElse rule.Punch = "" Then Return "tööriistapaari reeglil puudub matriits või tempel"
                Case BendRuleKind.FlatCorrection
                    If Double.IsNaN(rule.Value1) Then Return "PL-parandusel puudub väärtus (vaartus1)"
                    If rule.Die = "" AndAlso rule.Punch = "" Then Return "PL-parandusel puudub tööriist"
                Case BendRuleKind.MachineSplit
                    If Double.IsNaN(rule.Value1) OrElse Double.IsNaN(rule.Value2) Then Return "pink_poolita vajab painde pikkust ja sisemõõtu"
                Case BendRuleKind.MachineMax
                    If Double.IsNaN(rule.Value1) AndAlso Double.IsNaN(rule.Value2) Then Return "pink_max vajab pikkust või sisesügavust"
            End Select
            Return ""
        End Function

        ' Tööriista nimi vastab reeglile: sama nimi või nimi algab reegli tekstiga, millele järgneb - või tühik (V32 = V32-85).
        Public Shared Function ToolMatches(ruleTool As String, toolName As String) As Boolean
            If String.IsNullOrWhiteSpace(ruleTool) Then Return True
            Dim key = ShopToolStats.ToolKey(ruleTool)
            Dim name = ShopToolStats.ToolKey(toolName)
            If name = key Then Return True
            Return name.Length > key.Length AndAlso name.StartsWith(key, StringComparison.Ordinal) AndAlso (name(key.Length) = "-"c OrElse name(key.Length) = " "c)
        End Function

        Private Shared Function MaterialMatches(rule As BendRule, material As BendMaterial) As Boolean
            If rule.Material = "" Then Return True
            If material Is Nothing Then Return False
            Return String.Equals(ShopToolStats.Family(material.Name), rule.Material, StringComparison.OrdinalIgnoreCase) OrElse
                If(material.Name, "").IndexOf(rule.Material, StringComparison.OrdinalIgnoreCase) >= 0
        End Function

        ' Pingita reegel kehtib kõigil pinkidel; pingiga reegel kehtib sellel pingil ja siis, kui pinki pole valitud.
        Private Shared Function MachineMatches(rule As BendRule, machine As String) As Boolean
            Return rule.Machine = "" OrElse String.IsNullOrEmpty(machine) OrElse String.Equals(rule.Machine.Trim(), machine.Trim(), StringComparison.OrdinalIgnoreCase)
        End Function

        Private Shared Function SameThickness(rule As BendRule, thickness As Double) As Boolean
            Return Double.IsNaN(rule.Thickness) OrElse Math.Abs(rule.Thickness - thickness) < 0.05
        End Function

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ' V-vahemik paksusel: täpne rida või ümbritsevad read (min alumiselt, optimaalne lähimalt, max ülemiselt). Nothing, kui paksus on tabelist väljas.
        Public Function OpeningRange(material As BendMaterial, thickness As Double) As (Min As Double, Optimal As Double, Max As Double)?
            Dim rows = Rules.Where(Function(r) r.Kind = BendRuleKind.OpeningRange AndAlso MaterialMatches(r, material)).ToList()
            If rows.Count = 0 OrElse Not (thickness > 0) Then Return Nothing
            ' Materjalile täpsem rida (materjal antud) eelistatakse üldisele.
            If rows.Any(Function(r) r.Material <> "") Then rows = rows.Where(Function(r) r.Material <> "").ToList()
            Dim exact = rows.FirstOrDefault(Function(r) SameThickness(r, thickness))
            If exact IsNot Nothing Then Return (exact.Value1, exact.Value2, exact.Value3)
            Dim lower = rows.Where(Function(r) r.Thickness < thickness).OrderByDescending(Function(r) r.Thickness).FirstOrDefault()
            Dim upper = rows.Where(Function(r) r.Thickness > thickness).OrderBy(Function(r) r.Thickness).FirstOrDefault()
            If lower Is Nothing OrElse upper Is Nothing Then Return Nothing
            Dim nearest = If(thickness - lower.Thickness <= upper.Thickness - thickness, lower, upper)
            Return (lower.Value1, nearest.Value2, upper.Value3)
        End Function

        ' Lühima ääre piir (min välismõõt) paksusel: täpne rida või alumine rida (lubavam). NaN, kui reeglit pole.
        Public Function MinOuterFlange(material As BendMaterial, thickness As Double) As Double
            Dim rows = Rules.Where(Function(r) r.Kind = BendRuleKind.MinFlange AndAlso MaterialMatches(r, material)).ToList()
            If rows.Count = 0 OrElse Not (thickness > 0) Then Return Double.NaN
            Dim exact = rows.FirstOrDefault(Function(r) SameThickness(r, thickness))
            If exact IsNot Nothing Then Return exact.Value2
            Dim lower = rows.Where(Function(r) r.Thickness < thickness).OrderByDescending(Function(r) r.Thickness).FirstOrDefault()
            Dim upper = rows.Where(Function(r) r.Thickness > thickness).OrderBy(Function(r) r.Thickness).FirstOrDefault()
            If lower Is Nothing OrElse upper Is Nothing Then Return Double.NaN
            Return lower.Value2
        End Function

        Public Class Finding
            ' True: keeld (punane märk, painutus blokeeritud); False: märkus.
            Public Property Blocking As Boolean
            Public Property Text As String = ""
            Public Property Rule As BendRule
        End Class

        ' Reeglite kontroll ühele arvutusele. result võib olla Nothing (siis ääre ja pingi mõõtude kontrolli ei tehta).
        Public Function Check(setup As BendSetup, result As FlatResult, bendLengthMm As Double) As List(Of Finding)
            Dim found As New List(Of Finding)
            If setup Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing OrElse Not (setup.Thickness > 0) Then Return found
            Dim t = setup.Thickness
            Dim tText = Fmt(t) & " mm"
            Dim range = OpeningRange(setup.Material, t)
            If range.HasValue Then
                Dim v = setup.Die.OpeningWidth
                Dim r = range.Value
                If Not Double.IsNaN(r.Min) AndAlso v < r.Min - 0.001 Then
                    found.Add(New Finding With {.Text = "Painutajate reegel: " & tText & " jaoks on min V" & Fmt(r.Min) & ", valitud V" & Fmt(v) & If(Double.IsNaN(r.Optimal), "", " (optimaalne V" & Fmt(r.Optimal) & ")") & "."})
                ElseIf Not Double.IsNaN(r.Max) AndAlso v > r.Max + 0.001 Then
                    found.Add(New Finding With {.Text = "Painutajate reegel: " & tText & " jaoks on max V" & Fmt(r.Max) & ", valitud V" & Fmt(v) & If(Double.IsNaN(r.Optimal), "", " (optimaalne V" & Fmt(r.Optimal) & ")") & "."})
                End If
            End If
            For Each rule In Rules
                If Not MachineMatches(rule, setup.Machine) Then Continue For
                Select Case rule.Kind
                    Case BendRuleKind.Forbidden, BendRuleKind.Doubtful, BendRuleKind.FlatCorrection
                        If Not SameThickness(rule, t) OrElse Not MaterialMatches(rule, setup.Material) Then Continue For
                        If Not ToolMatches(rule.Die, setup.Die.Name) OrElse Not ToolMatches(rule.Punch, setup.Punch.Name) Then Continue For
                        Dim pair = setup.Die.Name.Trim() & " + " & setup.Punch.Name.Trim()
                        Dim note = If(rule.Note = "", "", ": " & rule.Note)
                        Select Case rule.Kind
                            Case BendRuleKind.Forbidden
                                found.Add(New Finding With {.Blocking = True, .Rule = rule, .Text = "Painutajate reegel: " & pair & " ei sobi kokku (" & tText & ")" & note & "."})
                            Case BendRuleKind.Doubtful
                                found.Add(New Finding With {.Rule = rule, .Text = "Painutajate reegel: " & pair & " tundub kahtlane, aga saab teha (" & tText & ")" & note & "."})
                            Case Else
                                found.Add(New Finding With {.Rule = rule, .Text = "Painutajate PL-parandus " & pair & " (" & tText & "): PL " & If(rule.Value1 >= 0, "+ ", "− ") & Fmt(Math.Abs(rule.Value1)) & " mm" & note & ". Arvutust ei muudetud."})
                        End Select
                    Case BendRuleKind.MachineSplit
                        Dim inner = InnerWidth(result)
                        If bendLengthMm > rule.Value1 AndAlso inner > rule.Value2 Then
                            found.Add(New Finding With {.Rule = rule, .Text = "Pingi reegel (" & MachineText(rule) & "): painde pikkus " & Fmt(bendLengthMm) & " > " & Fmt(rule.Value1) & " mm ja sisemõõt " & Fmt(inner) & " > " & Fmt(rule.Value2) & " mm — painet ei saa teha, detail tuleb poolitada."})
                        End If
                    Case BendRuleKind.MachineMax
                        If Not Double.IsNaN(rule.Value1) AndAlso bendLengthMm > rule.Value1 AndAlso bendLengthMm <= BendCalculator.MachineLengthMm Then
                            found.Add(New Finding With {.Blocking = True, .Rule = rule, .Text = "Pingi reegel (" & MachineText(rule) & "): painde pikkus " & Fmt(bendLengthMm) & " mm on suurem kui " & Fmt(rule.Value1) & " mm."})
                        End If
                        Dim depth = GaugeDepth(result)
                        If Not Double.IsNaN(rule.Value2) AndAlso depth > rule.Value2 Then
                            found.Add(New Finding With {.Rule = rule, .Text = "Pingi reegel (" & MachineText(rule) & "): paindejoonest lähima servani on " & Fmt(depth) & " mm, piirajad ulatuvad " & Fmt(rule.Value2) & " mm-ni."})
                        End If
                End Select
            Next
            Dim minFlange = MinOuterFlange(setup.Material, t)
            If result IsNot Nothing AndAlso result.OuterSegments IsNot Nothing AndAlso result.OuterSegments.Length >= 2 AndAlso Not Double.IsNaN(minFlange) Then
                Dim shortest = result.OuterSegments.Min()
                If shortest < minFlange - 0.001 Then
                    found.Add(New Finding With {.Text = "Painutajate reegel: lühim äär " & Fmt(shortest) & " mm (välismõõt) on lühem kui " & tText & " min välismõõt " & Fmt(minFlange) & " mm."})
                End If
            End If
            Return found
        End Function

        Private Shared Function MachineText(rule As BendRule) As String
            Return If(rule.Machine = "", "kõik pingid", rule.Machine)
        End Function

        ' Sisemõõt pingi reegli jaoks: suurim kahe painde vaheline sisemõõt (välismõõt − 2t); ühe paindega profiilil 0.
        Public Shared Function InnerWidth(result As FlatResult) As Double
            If result Is Nothing OrElse result.OuterSegments Is Nothing OrElse result.OuterSegments.Length < 3 Then Return 0
            Dim widest = 0.0
            For i = 1 To result.OuterSegments.Length - 2
                widest = Math.Max(widest, result.OuterSegments(i) - 2 * result.Thickness)
            Next
            Return widest
        End Function

        ' Sisesügavus piirajate jaoks: iga painde puhul lühem kaugus (välismõõtude summa) detaili servani; suurim neist. NaN, kui pole paindeid.
        Public Shared Function GaugeDepth(result As FlatResult) As Double
            If result Is Nothing OrElse result.OuterSegments Is Nothing OrElse result.OuterSegments.Length < 2 Then Return Double.NaN
            Dim segments = result.OuterSegments
            Dim total = segments.Sum()
            Dim worst = 0.0
            Dim left = 0.0
            For i = 0 To segments.Length - 2
                left += segments(i)
                worst = Math.Max(worst, Math.Min(left, total - left))
            Next
            Return worst
        End Function
    End Class

End Namespace
