Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Xpert 150 pingi enda 90° painutustabel (pingi BOS-i andmebaas database_bey), fail Bending/Press/xpert150_90.csv (manustatud).
    ' Failis on ainult read, mis BySofti tabelist erinevad (25) või mida BySoftis ei ole (52); ülejäänud 600 ühist 90° rida on BySoftiga samad.
    ' Lisaks töökojas mõõdetud read (liik "mõõdetud", 10.12.2026: 1.4401/1.4301 t1,5 V10-30 + P02R-175 = 2,81).
    ' Pingi materjalid, mida DXF_korrastajas ei ole (St verzinkt, ALU35/50, S400–S500MC; S460MC = Domex 460 on ainult üldkõver), jäävad välja.
    ' Kasutatakse ainult pingivalikul "Xpert 150" ja ainult täpse võtmega (materjal, t, V, matriitsi ja templi raadius).
    ' 1.12.9: muud nurgad failist Bending/Press/xpert150_nurgad.csv (BOS-i read, mis BySoftist erinevad või mida BySoft ei anna;
    ' veerg nurk = paindenurk β, BOS-i sisenurk = 180 − β). Teravnurga read on virtuaalse teravnurgani nagu programmis.
    ' BOS-i read, mis ei ole järjekindlad või ei klapi võtme enda 90°/120° mudeliga, on välja jäetud (generaator xpert150_nurgad_pr.py).
    Public NotInheritable Class PressTable
        Private Sub New()
        End Sub

        Public Const Xpert150Resource As String = "PressTable.xpert150_90.csv"
        Public Const Xpert150AnglesResource As String = "PressTable.xpert150_nurgad.csv"
        ' Xpert 320 pingis mõõdetud read (operaatori PL), ainult võtmed, kus BySoft eksib (fail Bending/Press/xpert320.csv).
        Public Const Xpert320Resource As String = "PressTable.xpert320.csv"
        ' Robotpainutuse tabel TecZone Bendi programmidest (fail Bending/Press/robot_painutus.csv).
        Public Const RobotResource As String = "PressTable.robot_painutus.csv"
        ' Pingis mõõdetud rea liik (veerg liik).
        Public Const MeasuredKind As String = "mõõdetud"

        Public Class Row
            Public Property Material As String = ""
            Public Property Thickness As Double
            Public Property DieWidth As Double
            Public Property DieRadius As Double
            Public Property PunchRadius As Double
            Public Property Angle As Double = 90
            Public Property Deduction As Double
            ' "erineb" (BySoftis teine väärtus) või "puudub" (BySoftis seda tabelit ei ole).
            Public Property Kind As String = ""
            Public Property IsCustom As Boolean
            <System.Text.Json.Serialization.JsonIgnore>
            Public Property BySoft As Double = Double.NaN

            Public Overrides Function ToString() As String
                Return String.Format(CultureInfo.InvariantCulture, "t{0} V{1} rd{2} rp{3}", Thickness, DieWidth, DieRadius, PunchRadius)
            End Function
        End Class

        Private Shared xpert150Rows As List(Of Row)

        Public Shared ReadOnly Property Xpert150 As IReadOnlyList(Of Row)
            Get
                If xpert150Rows Is Nothing Then
                    Dim rows = Parse(EmbeddedText(Xpert150Resource))
                    rows.AddRange(Parse(EmbeddedText(Xpert150AnglesResource)))
                    xpert150Rows = rows
                End If
                Return xpert150Rows
            End Get
        End Property

        Private Shared xpert320Rows As List(Of Row)

        Public Shared ReadOnly Property Xpert320 As IReadOnlyList(Of Row)
            Get
                If xpert320Rows Is Nothing Then xpert320Rows = Parse(EmbeddedText(Xpert320Resource))
                Return xpert320Rows
            End Get
        End Property

        Private Shared robotRows As List(Of Row)

        Public Shared ReadOnly Property Robot As IReadOnlyList(Of Row)
            Get
                If robotRows Is Nothing Then robotRows = Parse(EmbeddedText(RobotResource))
                Return robotRows
            End Get
        End Property

        ' Pingi sisse ehitatud read (vaikeprofiil ja vana seadistuse täiendamine).
        Public Shared Function BuiltIn(machine As String) As IReadOnlyList(Of Row)
            If PressBrakeMachine.IsXpert150(machine) Then Return Xpert150
            If PressBrakeMachine.IsRobot(machine) Then Return Robot
            If String.Equals(If(machine, "").Trim(), PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) Then Return Xpert320
            Return Array.Empty(Of Row)()
        End Function

        Friend Shared Function CopyOf(entry As Row) As Row
            Return New Row With {.Material = entry.Material, .Thickness = entry.Thickness, .DieWidth = entry.DieWidth, .DieRadius = entry.DieRadius,
                .PunchRadius = entry.PunchRadius, .Angle = entry.Angle, .Deduction = entry.Deduction, .Kind = entry.Kind}
        End Function

        ' Igale pingile kehtib tema enda tabel. Nurk on kõrvalekalle sirgest nagu paindetabelis.
        Public Shared Function Find(machine As String, materialName As String, thickness As Double, dieWidth As Double,
                                    dieRadius As Double, punchRadius As Double, Optional angle As Double = 90) As Row
            Dim profile = PressSettings.Active.Find(machine)
            Return profile?.Table.FirstOrDefault(Function(entry) SameKey(entry, materialName, thickness, dieWidth, dieRadius, punchRadius, angle))
        End Function

        Friend Shared Function SameKey(entry As Row, materialName As String, thickness As Double, dieWidth As Double,
                                       dieRadius As Double, punchRadius As Double, angle As Double) As Boolean
            Return String.Equals(entry.Material, If(materialName, "").Trim(), StringComparison.OrdinalIgnoreCase) AndAlso
                BystronicData.Same(entry.Thickness, thickness, 0.001) AndAlso BystronicData.Same(entry.DieWidth, dieWidth) AndAlso
                BystronicData.Same(entry.DieRadius, dieRadius) AndAlso BystronicData.Same(entry.PunchRadius, punchRadius) AndAlso
                BystronicData.Same(entry.Angle, angle, 0.001)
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
                ' Veerg 9 (nurk, paindenurk β): puudub = 90°.
                Dim angle As Double
                If f.Length > 8 AndAlso Double.TryParse(f(8).Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, angle) Then row.Angle = angle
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
