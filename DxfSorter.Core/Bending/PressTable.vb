Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Xpert 150 pingi enda 90° painutustabel (pingi BOS-i andmebaas database_bey), fail Bending/Press/xpert150_90.csv (manustatud).
    ' Failis on ainult read, mis BySofti tabelist erinevad (25) või mida BySoftis ei ole (52); ülejäänud 600 ühist 90° rida on BySoftiga samad.
    ' Pingi materjalid, mida DXF_korrastajas ei ole (St verzinkt, ALU35/50, S400–S500MC; S460MC = Domex 460 on ainult üldkõver), jäävad välja.
    ' Kasutatakse ainult pingivalikul "Xpert 150" ja ainult täpse võtmega (materjal, t, V, matriitsi ja templi raadius).
    Public NotInheritable Class PressTable
        Private Sub New()
        End Sub

        Public Const Xpert150Resource As String = "PressTable.xpert150_90.csv"

        Public Class Row
            Public Property Material As String = ""
            Public Property Thickness As Double
            Public Property DieWidth As Double
            Public Property DieRadius As Double
            Public Property PunchRadius As Double
            Public Property Deduction As Double
            ' "erineb" (BySoftis teine väärtus) või "puudub" (BySoftis seda tabelit ei ole).
            Public Property Kind As String = ""
            Public Property BySoft As Double = Double.NaN

            Public Overrides Function ToString() As String
                Return String.Format(CultureInfo.InvariantCulture, "t{0} V{1} rd{2} rp{3}", Thickness, DieWidth, DieRadius, PunchRadius)
            End Function
        End Class

        Private Shared xpert150Rows As List(Of Row)

        Public Shared ReadOnly Property Xpert150 As IReadOnlyList(Of Row)
            Get
                If xpert150Rows Is Nothing Then xpert150Rows = Parse(EmbeddedText(Xpert150Resource))
                Return xpert150Rows
            End Get
        End Property

        ' Pingi tabeli rida; Nothing, kui pink ei ole Xpert 150 või täpset võtit ei ole.
        Public Shared Function Find(machine As String, materialName As String, thickness As Double, dieWidth As Double, dieRadius As Double, punchRadius As Double) As Row
            If Not PressBrakeMachine.IsXpert150(machine) Then Return Nothing
            Dim name = If(materialName, "").Trim()
            Return Xpert150.FirstOrDefault(Function(r) String.Equals(r.Material, name, StringComparison.OrdinalIgnoreCase) AndAlso
                BystronicData.Same(r.Thickness, thickness, 0.001) AndAlso BystronicData.Same(r.DieWidth, dieWidth) AndAlso
                BystronicData.Same(r.DieRadius, dieRadius) AndAlso BystronicData.Same(r.PunchRadius, punchRadius))
        End Function

        Public Shared Function Parse(text As String) As List(Of Row)
            Dim rows As New List(Of Row)
            For Each raw In If(text, "").Split({ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim line = raw.Trim().TrimStart(ChrW(&HFEFF))
                If line = "" OrElse line.StartsWith("#") OrElse line.StartsWith("materjal;", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim f = line.Split(";"c)
                If f.Length < 6 Then Continue For
                Dim values(4) As Double
                Dim ok = True
                For i = 1 To 5
                    If Not Double.TryParse(f(i).Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, values(i - 1)) Then ok = False
                Next
                If Not ok Then Continue For
                Dim row As New Row With {.Material = f(0).Trim(), .Thickness = values(0), .DieWidth = values(1), .DieRadius = values(2), .PunchRadius = values(3), .Deduction = values(4),
                    .Kind = If(f.Length > 6, f(6).Trim(), "")}
                Dim bysoft As Double
                If f.Length > 7 AndAlso Double.TryParse(f(7).Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, bysoft) Then row.BySoft = bysoft
                rows.Add(row)
            Next
            Return rows
        End Function

        Private Shared Function EmbeddedText(name As String) As String
            Using stream = GetType(PressTable).Assembly.GetManifestResourceStream(name)
                If stream Is Nothing Then Return ""
                Using reader As New StreamReader(stream, Encoding.UTF8)
                    Return reader.ReadToEnd()
                End Using
            End Using
        End Function
    End Class

End Namespace
