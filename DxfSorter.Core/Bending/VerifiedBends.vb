Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Operaatori kinnitatud tulemus: see pinnalaotus sobis pingis. Fail kinnitatud.csv (semikoolon, UTF-8 BOM) avaneb Excelis.
    Public Class VerifiedRecord
        Public Property [Date] As DateTime
        Public Property Material As String = ""
        Public Property Thickness As Double
        Public Property DieWidth As Double
        Public Property DieRadius As Double
        Public Property PunchRadius As Double
        Public Property DieName As String = ""
        Public Property PunchName As String = ""
        Public Property Mode As DimensionMode
        Public Property Segments As Double()
        Public Property FlatLength As Double
        Public Property Who As String = ""
        Public Property Note As String = ""
        ' Paindenurgad (° sirgest; miinus = alla). Nothing = kõik 90° üles (vanad read).
        Public Property Angles As Double()
        ' Painutuspink, millel tulemus saadi; "" = vana rida, kehtib kõigile pinkidele.
        Public Property Machine As String = ""

        Public Function BendAngles() As Double()
            If Angles IsNot Nothing AndAlso Angles.Length = Segments.Length - 1 Then Return Angles.Select(Function(a) Math.Abs(a)).ToArray()
            Return Enumerable.Repeat(90.0, Segments.Length - 1).ToArray()
        End Function

        Public Function AllRightAngles() As Boolean
            Return BendAngles().All(Function(a) Math.Abs(a - 90) < 0.001)
        End Function

        Public Function OuterSegments() As Double()
            Return BendCalculator.ToOuter(Segments, Mode, Thickness, BendAngles())
        End Function

        Public Function Deduction() As Double
            Dim outer = OuterSegments()
            Return (outer.Sum() - FlatLength) / (outer.Length - 1)
        End Function

        Friend Function Matches(setup As BendSetup) As Boolean
            Return String.Equals(Material, setup.Material.Name, StringComparison.OrdinalIgnoreCase) AndAlso BystronicData.Same(Thickness, setup.Thickness, 0.001) AndAlso
                BystronicData.Same(DieWidth, setup.Die.OpeningWidth) AndAlso BystronicData.Same(PunchRadius, setup.Punch.Radius) AndAlso
                (DieRadius <= 0 OrElse BystronicData.Same(DieRadius, setup.Die.OpeningRadius)) AndAlso
                MatchesName(DieName, setup.Die.Name) AndAlso MatchesName(PunchName, setup.Punch.Name) AndAlso
                If(String.IsNullOrWhiteSpace(Machine), PressBrakeMachine.UsesBySoft(setup.Machine), MatchesName(Machine, setup.Machine))
        End Function

        Private Shared Function MatchesName(recordName As String, selectedName As String) As Boolean
            Return String.IsNullOrWhiteSpace(recordName) OrElse String.Equals(recordName.Trim(), If(selectedName, "").Trim(), StringComparison.OrdinalIgnoreCase)
        End Function

        Friend ReadOnly Property Specificity As Integer
            Get
                Return If(String.IsNullOrWhiteSpace(Machine), 0, 4) + If(String.IsNullOrWhiteSpace(DieName), 0, 1) +
                    If(String.IsNullOrWhiteSpace(PunchName), 0, 1) + If(DieRadius > 0, 1, 0)
            End Get
        End Property
    End Class

    Public Class VerifiedBends
        Public Const FileName As String = "kinnitatud.csv"
        Public Const Header As String = "kuupaev;materjal;paksus;v_ava;matriitsi_raadius;templi_raadius;matriits;tempel;mootmine;servad;pinnalaotus;kes;markus;nurgad;pink"

        Public ReadOnly Property Records As New List(Of VerifiedRecord)
        Public ReadOnly Property Problems As New List(Of String)

        Public Shared Function Load(fileName As String) As VerifiedBends
            Dim result As New VerifiedBends
            If Not File.Exists(fileName) Then Return result
            Dim lines = File.ReadAllLines(fileName, Encoding.UTF8)
            For i = 0 To lines.Length - 1
                Dim line = lines(i)
                If String.IsNullOrWhiteSpace(line) OrElse line.TrimStart().StartsWith("kuupaev", StringComparison.OrdinalIgnoreCase) Then Continue For
                Try
                    result.Records.Add(ParseLine(line))
                Catch ex As FormatException
                    result.Problems.Add("rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": " & ex.Message)
                End Try
            Next
            Return result
        End Function

        Private Shared Function Num(text As String, what As String) As Double
            Dim value As Double
            If Not Double.TryParse(text.Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) OrElse Not Double.IsFinite(value) Then
                Throw New FormatException(what & " '" & text & "' ei ole lõplik arv")
            End If
            Return value
        End Function

        Friend Shared Function SplitCsv(line As String) As List(Of String)
            Dim fields As New List(Of String)
            Dim current As New StringBuilder
            Dim quoted = False
            For i = 0 To line.Length - 1
                Dim c = line(i)
                If quoted Then
                    If c = """"c Then
                        If i + 1 < line.Length AndAlso line(i + 1) = """"c Then
                            current.Append(""""c) : i += 1
                        Else
                            quoted = False
                        End If
                    Else
                        current.Append(c)
                    End If
                ElseIf c = """"c Then
                    quoted = True
                ElseIf c = ";"c Then
                    fields.Add(current.ToString()) : current.Clear()
                Else
                    current.Append(c)
                End If
            Next
            fields.Add(current.ToString())
            Return fields
        End Function

        Private Shared Function Quote(value As String) As String
            value = If(value, "").Replace(vbCr, " ").Replace(vbLf, " ")
            Return If(value.Contains(";"c) OrElse value.Contains(""""c), """" & value.Replace("""", """""") & """", value)
        End Function

        Friend Shared Function ParseLine(line As String) As VerifiedRecord
            Dim f = SplitCsv(line)
            If f.Count < 11 Then Throw New FormatException("liiga vähe välju (" & f.Count.ToString(CultureInfo.InvariantCulture) & ")")
            Dim record As New VerifiedRecord
            Dim parsedDate As DateTime
            record.Date = If(DateTime.TryParse(f(0).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, parsedDate), parsedDate, DateTime.MinValue)
            record.Material = f(1).Trim()
            If record.Material = "" Then Throw New FormatException("materjal puudub")
            record.Thickness = Num(f(2), "paksus")
            record.DieWidth = Num(f(3), "V-ava")
            record.DieRadius = If(f(4).Trim() = "", 0, Num(f(4), "matriitsi raadius"))
            record.PunchRadius = Num(f(5), "templi raadius")
            record.DieName = f(6).Trim()
            record.PunchName = f(7).Trim()
            record.Mode = If(f(8).Trim().StartsWith("s", StringComparison.OrdinalIgnoreCase), DimensionMode.Inner, DimensionMode.Outer)
            record.Segments = f(9).Split(New Char() {"|"c, " "c, "+"c}, StringSplitOptions.RemoveEmptyEntries).Select(Function(s) Num(s, "äär")).ToArray()
            If record.Segments.Length < 2 OrElse record.Segments.Any(Function(s) Not (s > 0)) Then Throw New FormatException("ääred peavad olema vähemalt kaks positiivset mõõtu")
            record.FlatLength = Num(f(10), "pinnalaotus")
            If Not (record.Thickness > 0) OrElse Not (record.FlatLength > 0) Then Throw New FormatException("paksus ja pinnalaotus peavad olema positiivsed")
            If f.Count > 11 Then record.Who = f(11).Trim()
            If f.Count > 12 Then record.Note = f(12).Trim()
            If f.Count > 13 AndAlso f(13).Trim() <> "" Then
                record.Angles = f(13).Split(New Char() {"|"c, " "c}, StringSplitOptions.RemoveEmptyEntries).Select(Function(a) Num(a, "nurk")).ToArray()
                If record.Angles.Length <> record.Segments.Length - 1 OrElse record.Angles.Any(Function(a) Math.Abs(a) < 1 OrElse Math.Abs(a) > 179) Then Throw New FormatException("nurki peab olema üks vähem kui ääri, igaüks 1…179°")
            End If
            If f.Count > 14 Then record.Machine = f(14).Trim()
            Return record
        End Function

        Public Shared Function FormatLine(record As VerifiedRecord) As String
            Dim inv = CultureInfo.InvariantCulture
            Return String.Join(";", New String() {
                record.Date.ToString("yyyy-MM-dd", inv), Quote(record.Material), record.Thickness.ToString("0.###", inv), record.DieWidth.ToString("0.###", inv),
                record.DieRadius.ToString("0.###", inv), record.PunchRadius.ToString("0.###", inv), Quote(record.DieName), Quote(record.PunchName),
                If(record.Mode = DimensionMode.Inner, "sise", "valis"), String.Join("|", record.Segments.Select(Function(s) s.ToString("0.###", inv))),
                record.FlatLength.ToString("0.###", inv), Quote(record.Who), Quote(record.Note),
                If(record.Angles Is Nothing, "", String.Join("|", record.Angles.Select(Function(a) a.ToString("0.###", inv)))), Quote(record.Machine)})
        End Function

        ' Lisab rea faili lõppu (loob kausta ja päise, kui puuduvad).
        Public Shared Sub Append(fileName As String, record As VerifiedRecord)
            Dim folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(fileName))
            Directory.CreateDirectory(folder)
            Dim isNew = Not File.Exists(fileName) OrElse New FileInfo(fileName).Length = 0
            Using stream As New FileStream(fileName, FileMode.Append, FileAccess.Write, FileShare.Read)
                Using writer As New StreamWriter(stream, New UTF8Encoding(isNew))
                    If isNew Then writer.WriteLine(Header)
                    writer.WriteLine(FormatLine(record))
                End Using
            End Using
        End Sub

        ' Sama detail: tööriistade, pingi ja geomeetria sobivus. Vana nurgata kirje sisaldab ainult 90° painete infot.
        Public Function FindPart(setup As BendSetup, outerSegments As Double(), Optional angles As Double() = Nothing, Optional tolerance As Double = 0.5) As VerifiedRecord
            Dim expectedAngles = If(angles, Enumerable.Repeat(90.0, outerSegments.Length - 1).ToArray())
            Return Records.Select(Function(r, i) New With {.Record = r, .Index = i}).
                Where(Function(item) item.Record.Matches(setup) AndAlso item.Record.Segments.Length = outerSegments.Length).
                Where(Function(item)
                          Dim r = item.Record
                          Return If(r.Angles Is Nothing, expectedAngles.All(Function(a) Math.Abs(Math.Abs(a) - 90) <= 0.5),
                              r.Angles.Length = expectedAngles.Length AndAlso r.Angles.Zip(expectedAngles, Function(a, b) Math.Abs(a - b) <= 0.5).All(Function(matches) matches))
                      End Function).
                Select(Function(item) New With {item.Record, item.Index, .Differences = item.Record.OuterSegments().Zip(outerSegments, Function(a, b) Math.Abs(a - b)).ToArray()}).
                Where(Function(m) m.Differences.All(Function(d) d <= tolerance)).
                OrderBy(Function(m) m.Differences.Sum()).
                ThenByDescending(Function(m) m.Record.Specificity).
                ThenByDescending(Function(m) m.Record.Angles IsNot Nothing).
                ThenByDescending(Function(m) m.Record.Date).
                ThenByDescending(Function(m) m.Index).Select(Function(m) m.Record).FirstOrDefault()
        End Function

        ' Kinnitatud tulemuste mediaan-mahaarvamine (sama materjal, paksus, V, tempel).
        Public Function DerivedDeduction(setup As BendSetup) As BendValue
            Dim values = MatchingRightAngleDeductions(setup)
            If values.Count = 0 Then Return Nothing
            Dim median = If(values.Count Mod 2 = 1, values(values.Count \ 2), (values(values.Count \ 2 - 1) + values(values.Count \ 2)) / 2)
            Dim detail = values.Count.ToString(CultureInfo.InvariantCulture) & " kinnitust" & If(values.Count > 1, ", vahemik " & values.First().ToString("0.##", CultureInfo.CurrentCulture) & "…" & values.Last().ToString("0.##", CultureInfo.CurrentCulture), "")
            Return New BendValue With {.Deduction = median, .Source = BendSource.VerifiedRecords, .Detail = detail}
        End Function

        Public Function Spread(setup As BendSetup) As Double
            Dim values = MatchingRightAngleDeductions(setup)
            Return If(values.Count < 2, 0, values.Last() - values.First())
        End Function

        Private Function MatchingRightAngleDeductions(setup As BendSetup) As List(Of Double)
            Dim matches = Records.Where(Function(r) r.Matches(setup) AndAlso r.AllRightAngles()).ToList()
            If matches.Count = 0 Then Return New List(Of Double)
            ' Täpselt teada pingi ja tööriista mõõtmisi ei segata vähem täpsustatud kirjetega.
            Dim specificity = matches.Max(Function(r) r.Specificity)
            Return matches.Where(Function(r) r.Specificity = specificity).Select(Function(r) r.Deduction()).OrderBy(Function(v) v).ToList()
        End Function
    End Class
End Namespace
