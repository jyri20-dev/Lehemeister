Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Bending

    Public NotInheritable Class WorkshopMeasurements
        Public Const Header As String = "materjal;paksus;matriits;tempel;pink;valismoodud;nurgad_sirgest;pinnalaotus;markus"

        Public ReadOnly Property Records As New List(Of VerifiedRecord)
        Public ReadOnly Property Problems As New List(Of String)
        Public ReadOnly Property OtherSetups As Integer

        Public Sub New(path As String, setup As BendSetup, recordedOn As DateTime)
            Me.New(File.ReadAllLines(path, Encoding.UTF8), setup, recordedOn)
        End Sub

        Public Shared Function FromText(text As String, setup As BendSetup, recordedOn As DateTime) As WorkshopMeasurements
            Return New WorkshopMeasurements(text.Split(ChrW(10)), setup, recordedOn)
        End Function

        Private Sub New(lines As String(), setup As BendSetup, recordedOn As DateTime)
            If lines.Length = 0 OrElse Not String.Equals(lines(0).Trim().TrimStart(ChrW(&HFEFF)), Header, StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException("Operaatori CSV-i päis peab olema " & Header)
            End If
            For i = 1 To lines.Length - 1
                If String.IsNullOrWhiteSpace(lines(i)) Then Continue For
                Try
                    Dim fields = VerifiedBends.SplitCsv(lines(i)).Select(Function(field) field.Trim()).ToArray()
                    If fields.Length <> 9 Then Throw New FormatException("Vaja on üheksat veergu.")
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
                    Records.Add(New VerifiedRecord With {
                        .Date = recordedOn, .Material = setup.Material.Name, .Thickness = setup.Thickness, .Machine = setup.Machine,
                        .DieWidth = setup.Die.OpeningWidth, .DieRadius = setup.Die.OpeningRadius, .DieName = setup.Die.Name,
                        .PunchName = setup.Punch.Name, .PunchRadius = setup.Punch.Radius, .Mode = DimensionMode.Outer,
                        .Segments = segments, .Angles = angles, .FlatLength = flat, .Note = fields(8)})
                Catch ex As FormatException
                    Problems.Add("Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & " · " & ex.Message)
                End Try
            Next
        End Sub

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
