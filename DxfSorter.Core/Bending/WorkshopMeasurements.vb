Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Bending

    ' Kus on teravnurga painde (nurk sirgest üle 90°, sisenurk alla 90°) välismõõt mõõdetud.
    Public Enum AcuteMeasure
        ' Kaari puutuja / pinnani (DIN 6935): operaator saab nii mõõta. Vaikimisi.
        Tangent
        ' Virtuaalse teravnurgani (nagu programm ja joonise profiil); operaator saab selle ainult arvutada.
        Sharp
    End Enum

    Public NotInheritable Class WorkshopMeasurements
        Public Const Header As String = "materjal;paksus;matriits;tempel;pink;valismoodud;nurgad_sirgest;pinnalaotus;markus"
        ' Valikulised veerud päise lõpus (suvalises järjekorras): teravnurga_moot = puutuja | teravnurk (tühi = vaikimisi puutuja);
        ' kuupaev = mõõtmise kuupäev (2026-12-06 või 06.12.2026; tühi = impordi kuupäev).
        Public Const AcuteColumn As String = "teravnurga_moot"
        Public Const DateColumn As String = "kuupaev"

        Public ReadOnly Property Records As New List(Of VerifiedRecord)
        Public ReadOnly Property Problems As New List(Of String)
        Public ReadOnly Property OtherSetups As Integer

        Public Sub New(path As String, setup As BendSetup, recordedOn As DateTime, Optional defaultAcute As AcuteMeasure = AcuteMeasure.Tangent)
            Me.New(File.ReadAllLines(path, Encoding.UTF8), setup, recordedOn, defaultAcute)
        End Sub

        Public Shared Function FromText(text As String, setup As BendSetup, recordedOn As DateTime, Optional defaultAcute As AcuteMeasure = AcuteMeasure.Tangent) As WorkshopMeasurements
            Return New WorkshopMeasurements(text.Split(ChrW(10)), setup, recordedOn, defaultAcute)
        End Function

        Private Sub New(lines As String(), setup As BendSetup, recordedOn As DateTime, defaultAcute As AcuteMeasure)
            Dim headerFields = If(lines.Length = 0, Array.Empty(Of String)(), lines(0).Trim().TrimStart(ChrW(&HFEFF)).Split(";"c).Select(Function(f) f.Trim()).ToArray())
            Dim baseFields = Header.Split(";"c)
            Dim extras = headerFields.Skip(baseFields.Length).ToList()
            If headerFields.Length < baseFields.Length OrElse Not headerFields.Take(baseFields.Length).SequenceEqual(baseFields, StringComparer.OrdinalIgnoreCase) OrElse
                extras.Any(Function(f) Not String.Equals(f, AcuteColumn, StringComparison.OrdinalIgnoreCase) AndAlso Not String.Equals(f, DateColumn, StringComparison.OrdinalIgnoreCase)) OrElse
                extras.Distinct(StringComparer.OrdinalIgnoreCase).Count() <> extras.Count Then
                Throw New InvalidDataException("Operaatori CSV-i päis peab olema " & Header & " (lõpus võivad olla veerud " & AcuteColumn & " ja " & DateColumn & ")")
            End If
            Dim acuteIndex = Array.FindIndex(headerFields, Function(f) String.Equals(f, AcuteColumn, StringComparison.OrdinalIgnoreCase))
            Dim dateIndex = Array.FindIndex(headerFields, Function(f) String.Equals(f, DateColumn, StringComparison.OrdinalIgnoreCase))
            For i = 1 To lines.Length - 1
                If String.IsNullOrWhiteSpace(lines(i)) Then Continue For
                Try
                    Dim fields = VerifiedBends.SplitCsv(lines(i)).Select(Function(field) field.Trim()).ToArray()
                    If fields.Length < baseFields.Length OrElse fields.Length > headerFields.Length Then
                        Throw New FormatException("Vaja on " & headerFields.Length.ToString(CultureInfo.InvariantCulture) & " veergu nagu päises.")
                    End If
                    Dim acute = ParseAcute(If(acuteIndex >= 0 AndAlso acuteIndex < fields.Length, fields(acuteIndex), ""), defaultAcute)
                    Dim measuredOn = ParseDate(If(dateIndex >= 0 AndAlso dateIndex < fields.Length, fields(dateIndex), ""), recordedOn)
                    Dim sheet = Number(fields(1))
                    If fields(0) = "" OrElse sheet <= 0 OrElse fields(2) = "" OrElse fields(3) = "" Then
                        Throw New FormatException("Materjal, paksus ja mõlema tööriista tähis on vajalikud.")
                    End If
                    Dim segments = fields(5).Split("|"c).Select(AddressOf Number).ToArray()
                    Dim angles = fields(6).Split("|"c).Select(AddressOf Number).ToArray()
                    Dim flat = Number(fields(7))
                    If segments.Length < 2 OrElse segments.Any(Function(value) value <= 0) OrElse
                        angles.Length <> segments.Length - 1 OrElse angles.Any(Function(value) Math.Abs(value) < 1 OrElse Math.Abs(value) > 179) OrElse
                        flat <= 0 OrElse flat >= segments.Sum() Then
                        Throw New FormatException("Sisesta positiivsed välismõõdud, üks nurk iga painde kohta (±1…179°) ning välismõõtude summast väiksem PL.")
                    End If
                    If Not String.Equals(fields(0), setup.Material.Name, StringComparison.OrdinalIgnoreCase) OrElse
                        Not BystronicData.Same(sheet, setup.Thickness, 0.001) OrElse
                        Not DieMatches(fields(2), setup.Die) OrElse Not PunchMatches(fields(3), setup.Punch.Name) OrElse
                        (fields(4) <> "" AndAlso Not String.Equals(fields(4), setup.Machine, StringComparison.OrdinalIgnoreCase)) Then
                        OtherSetups += 1
                        Continue For
                    End If
                    Dim note = fields(8)
                    If acute = AcuteMeasure.Tangent AndAlso angles.Any(Function(a) Math.Abs(a) > 90.000001) Then
                        Dim added As Double()
                        Try
                            added = TangentToSharp(segments, angles, setup)
                        Catch ex As ArgumentException
                            Throw New FormatException("Teravnurga teisendus: " & ex.Message)
                        End Try
                        note = (note & " · teravnurk puutujast teravnurgani: " & String.Join(", ", added.Where(Function(a) a > 0).Select(Function(a) "+" & (2 * a).ToString("0.00", CultureInfo.InvariantCulture))) & " mm painde kohta").Trim(" "c, "·"c)
                    End If
                    Records.Add(New VerifiedRecord With {
                        .Date = measuredOn, .Material = setup.Material.Name, .Thickness = setup.Thickness, .Machine = setup.Machine,
                        .DieWidth = setup.Die.OpeningWidth, .DieRadius = setup.Die.OpeningRadius, .DieName = setup.Die.Name,
                        .PunchName = setup.Punch.Name, .PunchRadius = setup.Punch.Radius, .Mode = DimensionMode.Outer,
                        .Segments = segments, .Angles = angles, .FlatLength = flat, .Note = note})
                Catch ex As FormatException
                    Problems.Add("Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & " · " & ex.Message)
                End Try
            Next
        End Sub

        Private Shared Function ParseAcute(value As String, fallback As AcuteMeasure) As AcuteMeasure
            Select Case value.Trim().ToLowerInvariant()
                Case "" : Return fallback
                Case "puutuja", "puutujani", "pind", "pinnani" : Return AcuteMeasure.Tangent
                Case "teravnurk", "teravnurgani", "virtuaalne" : Return AcuteMeasure.Sharp
                Case Else : Throw New FormatException(AcuteColumn & " peab olema puutuja või teravnurk, mitte '" & value & "'.")
            End Select
        End Function

        Private Shared Function ParseDate(value As String, fallback As DateTime) As DateTime
            If value.Trim() = "" Then Return fallback
            Dim parsed As DateTime
            If DateTime.TryParseExact(value.Trim(), {"yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy"}, CultureInfo.InvariantCulture, DateTimeStyles.None, parsed) Then Return parsed
            Throw New FormatException("Vigane kuupäev '" & value & "' (2026-12-06 või 06.12.2026).")
        End Function

        ' Teravnurga paine (|β| > 90°), välismõõt puutujani → virtuaalse teravnurgani: mõlemale naaberäärele + (ri + t)(tan(β/2) − 1),
        ' kokku + 2(ri + t)(tan(β/2) − 1) painde kohta (sama valem mis BySofti regressioonis, PR #33). ri = programmi siseraadius selle
        ' seadistuse ja painde jaoks (FlatResult.BendRadii). Tagastab lisatud pikkuse ääre kohta iga painde jaoks (0 = ei ole teravnurk).
        Public Shared Function TangentToSharp(segments As Double(), angles As Double(), setup As BendSetup) As Double()
            Dim flanges = segments.Select(Function(length, i) New BendFlange With {.Length = length, .BendAngle = If(i < angles.Length, Math.Abs(angles(i)), 0),
                .Up = i >= angles.Length OrElse angles(i) > 0}).ToList()
            Dim result = BendCalculator.Calculate(flanges, DimensionMode.Outer, setup, Nothing, allowPartMatch:=False)
            Dim added(angles.Length - 1) As Double
            For i = 0 To angles.Length - 1
                Dim beta = Math.Abs(angles(i))
                If beta <= 90.000001 Then Continue For
                Dim ri = If(result.BendRadii IsNot Nothing AndAlso i < result.BendRadii.Length AndAlso Double.IsFinite(result.BendRadii(i)), result.BendRadii(i), result.InnerRadius)
                added(i) = (ri + setup.Thickness) * (Math.Tan(beta * Math.PI / 360) - 1)
                segments(i) += added(i)
                segments(i + 1) += added(i)
            Next
            Return added
        End Function

        Private Shared Function Number(value As String) As Double
            Dim parsed As Double
            If Not BendInput.TryNumber(value, parsed) Then Throw New FormatException("Vigane arv '" & value & "'.")
            Return parsed
        End Function

        Private Shared Function DieMatches(code As String, die As DieTool) As Boolean
            Dim key = ShopToolStats.ToolKey(code)
            Dim name = ShopToolStats.ToolKey(die.Name)
            If key = name Then Return True
            Dim shorthand = Regex.Match(key, "^V(\d+(?:[.,]\d+)?)(?:-(\d+))?$", RegexOptions.CultureInvariant)
            If Not shorthand.Success OrElse Not BystronicData.Same(Number(shorthand.Groups(1).Value), die.OpeningWidth) Then Return False
            Return Not shorthand.Groups(2).Success OrElse
                Regex.IsMatch(name, "^V\d+[A-Z]*-" & shorthand.Groups(2).Value & "(?:\s|$)", RegexOptions.CultureInvariant)
        End Function

        Private Shared Function PunchMatches(code As String, name As String) As Boolean
            Dim key = ShopToolStats.ToolKey(code)
            Dim selected = ShopToolStats.ToolKey(name)
            If key = selected Then Return True
            Return Regex.IsMatch(key, "^P\d+$", RegexOptions.CultureInvariant) AndAlso
                Regex.IsMatch(selected, "^" & key & "(?!\d)", RegexOptions.CultureInvariant)
        End Function
    End Class
End Namespace
