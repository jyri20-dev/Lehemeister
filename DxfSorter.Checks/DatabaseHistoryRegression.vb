Imports System.Globalization
Imports DxfSorter.Bending

''' <summary>Painutuse andmebaasi muudatuste ajalugu (andmebaasi_muudatused.csv, Abi aknas ja veebis): fail loetakse, uuemad on eespool
''' ja ajalugu vastab pingi tabelitele – iga pingis mõõdetud rea (xpert320.csv, xpert150_90.csv liik "mõõdetud") viimane kirje on
''' "lisatud" sama väärtusega ning võti, mille viimane kirje on "lisatud", on tabelis olemas. Nii ei saa tabelit muuta ilma ajalugu täitmata.</summary>
Friend Module DatabaseHistoryRegression
    Public Sub Run()
        Dim all = DatabaseHistory.Load()
        If all.Count < 19 Then Throw New Exception("Andmebaasi muudatuste ajalugu: oodati vähemalt 19 kirjet, saadi " & all.Count)
        For i = 1 To all.Count - 1
            If all(i).Date > all(i - 1).Date Then Throw New Exception("Andmebaasi muudatused peavad olema uuemad eespool: " & all(i).DateText)
        Next
        For Each item In all
            If item.Kind <> DatabaseHistory.Added AndAlso item.Kind <> DatabaseHistory.Removed Then Throw New Exception("Tundmatu muudatuse liik: " & item.Kind & " (" & item.KeyText & ")")
            If item.Machine <> PressBrakeMachine.Xpert320Name AndAlso item.Machine <> PressBrakeMachine.Xpert150Name AndAlso item.Machine <> PressBrakeMachine.RobotName Then Throw New Exception("Tundmatu pink ajaloos: " & item.Machine)
            If item.Kind = DatabaseHistory.Added AndAlso Double.IsNaN(item.After) Then Throw New Exception("Lisatud real peab olema uus väärtus: " & item.KeyText)
            If item.Basis = "" Then Throw New Exception("Muudatusel peab olema alus: " & item.KeyText)
        Next

        Dim tables = {(Machine:=PressBrakeMachine.Xpert320Name, Rows:=PressTable.Xpert320.ToList()),
                      (Machine:=PressBrakeMachine.Xpert150Name, Rows:=PressTable.Xpert150.Where(Function(r) r.Kind = PressTable.MeasuredKind).ToList()),
                      (Machine:=PressBrakeMachine.RobotName, Rows:=PressTable.Robot.ToList())}
        Dim same = Function(c As DatabaseHistory.Change, r As PressTable.Row) As Boolean
                       Return String.Equals(c.Material, r.Material, StringComparison.OrdinalIgnoreCase) AndAlso Math.Abs(c.Thickness - r.Thickness) < 0.0005 AndAlso
                           Math.Abs(c.DieWidth - r.DieWidth) < 0.0005 AndAlso Math.Abs(c.DieRadius - r.DieRadius) < 0.0005 AndAlso
                           Math.Abs(c.PunchRadius - r.PunchRadius) < 0.0005 AndAlso Math.Abs(c.Angle - r.Angle) < 0.0005
                   End Function
        Dim rowCount = 0
        For Each table In tables
            For Each row In table.Rows
                rowCount += 1
                Dim latest = all.FirstOrDefault(Function(c) c.Machine = table.Machine AndAlso same(c, row))
                If latest Is Nothing Then Throw New Exception(table.Machine & " rida " & row.Material & " t" & row.Thickness.ToString(CultureInfo.InvariantCulture) & " V" & row.DieWidth.ToString(CultureInfo.InvariantCulture) & " on tabelis, aga andmebaasi_muudatused.csv-s kirjet ei ole.")
                If latest.Kind <> DatabaseHistory.Added OrElse Math.Abs(latest.After - row.Deduction) > 0.0005 Then
                    Throw New Exception(table.Machine & " " & latest.KeyText & ": ajaloo viimane kirje (" & latest.Kind & " " & latest.AfterText & ") ei vasta tabelile (" & row.Deduction.ToString(CultureInfo.InvariantCulture) & ").")
                End If
            Next
            ' Võtme viimane kirje "lisatud" → rida peab tabelis olema.
            Dim seen As New List(Of DatabaseHistory.Change)
            For Each item In all.Where(Function(c) c.Machine = table.Machine)
                Dim key = item
                If seen.Any(Function(s) s.Material = key.Material AndAlso s.Thickness = key.Thickness AndAlso s.DieWidth = key.DieWidth AndAlso s.DieRadius = key.DieRadius AndAlso s.PunchRadius = key.PunchRadius AndAlso s.Angle = key.Angle) Then Continue For
                seen.Add(item)
                If item.Kind = DatabaseHistory.Added AndAlso Not table.Rows.Any(Function(r) same(key, r)) Then Throw New Exception(table.Machine & " " & item.KeyText & ": ajaloo järgi lisatud, aga tabelis rida ei ole.")
            Next
        Next
        If Not DatabaseHistory.Summary().StartsWith("Viimati muudetud " & all(0).DateText) Then Throw New Exception("Kokkuvõte: " & DatabaseHistory.Summary())
        Console.WriteLine("PASS: andmebaasi muudatuste ajalugu — " & all.Count & " kirjet, uuemad eespool, vastab pingi tabelitele (" & rowCount & " mõõdetud rida); " & DatabaseHistory.Summary())
    End Sub
End Module
