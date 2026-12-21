Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text.Json

Namespace Bending

    Public Class PressProfile
        Public Property Manufacturer As String = ""
        Public Property Name As String = ""
        Public Property ForceTons As Double
        Public Property WorkingLengthMm As Double?
        Public Property Table As New List(Of PressTable.Row)

        <System.Text.Json.Serialization.JsonIgnore>
        Public ReadOnly Property UsesBySoft As Boolean
            Get
                Return String.Equals(Manufacturer, "Bystronic", StringComparison.OrdinalIgnoreCase) OrElse
                    String.Equals(Manufacturer, "BySoft", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property
        ' Read, mida sisse ehitatud tabelis ei ole: käsitsi lisatud, käsitsi muudetud ja BySofti lähteread.
        ' Need käivad arvutuses kõigest muust (ka kinnitatud mõõtudest) üle, seega peab nende arvu saama näidata.
        Public Function CustomRowCount() As Integer
            If Table Is Nothing Then Return 0
            Dim builtIn = PressTable.BuiltIn(Name)
            Return Table.Where(Function(r) r.IsCustom OrElse Not builtIn.Any(Function(b) PressTable.SameKey(r, b.Material, b.Thickness, b.DieWidth, b.DieRadius, b.PunchRadius, b.Angle))).Count()
        End Function

        ' Taastab pingi paindetabeli sisse ehitatud seisu (Xpert 320 ja Xpert 150 read failidest Bending/Press): käsitsi lisatud,
        ' käsitsi muudetud ja BySofti lähteread kaovad. Tagastab eemaldatud ridade arvu. Pingil, millel sisse ehitatud ridu ei ole,
        ' jääb tabel tühjaks ja arvutus läheb tagasi BySofti tabeli peale.
        Public Function RestoreBuiltInRows() As Integer
            Dim removed = CustomRowCount()
            Table = PressTable.BuiltIn(Name).Select(AddressOf PressTable.CopyOf).ToList()
            Return removed
        End Function

        Public Function CopyBySoftRows(material As BendMaterial, thickness As Double) As Integer
            If Not UsesBySoft OrElse material Is Nothing Then Return 0
            Dim added = 0
            For Each source In material.Tables.Where(Function(entry) BystronicData.Same(entry.Thickness, thickness, 0.001))
                For Each value In source.Entries
                    Dim angle = 180 - value.Angle
                    If Not Double.IsFinite(angle) OrElse angle < 1 OrElse angle > 179 OrElse Not Double.IsFinite(value.DeltaX) Then Continue For
                    If Table.Any(Function(entry) PressTable.SameKey(entry, material.Name, source.Thickness, source.DieWidth, source.DieRadius, source.PunchRadius, angle)) Then Continue For
                    Table.Add(New PressTable.Row With {.Material = material.Name, .Thickness = source.Thickness, .DieWidth = source.DieWidth,
                        .DieRadius = source.DieRadius, .PunchRadius = source.PunchRadius, .Angle = angle, .Deduction = value.DeltaX, .Kind = "BySofti lähterida"})
                    added += 1
                Next
            Next
            Return added
        End Function
    End Class

    Public NotInheritable Class PressSettings
        Public Const FileName As String = "painutus_pingid.json"
        Public Const BackupFolderName As String = "varukoopiad"
        Private savedVersion As String
        Private Shared ReadOnly JsonOptions As New JsonSerializerOptions With {.WriteIndented = True}
        Public Shared Property Active As PressSettings = CreateDefault()

        Public Property Machines As New List(Of PressProfile)

        Public Shared Function CreateDefault() As PressSettings
            Return New PressSettings With {.Machines = New List(Of PressProfile) From {
                New PressProfile With {.Manufacturer = "Bystronic", .Name = PressBrakeMachine.Xpert320Name,
                    .ForceTons = PressBrakeMachine.TonnageTons, .WorkingLengthMm = PressBrakeMachine.WorkingLength,
                    .Table = PressTable.Xpert320.Select(AddressOf PressTable.CopyOf).ToList()},
                New PressProfile With {.Manufacturer = "Bystronic", .Name = PressBrakeMachine.Xpert150Name,
                    .ForceTons = PressBrakeMachine.Xpert150Tonnage, .WorkingLengthMm = PressBrakeMachine.Xpert150WorkingLength,
                    .Table = PressTable.Xpert150.Select(AddressOf PressTable.CopyOf).ToList()},
                RobotProfile()}}
        End Function

        ' 1.13.43: robotpainutus (TRUMPF). Tootja ei ole Bystronic: BySofti tabelit ei kasutata, puuduva rea korral valem.
        Private Shared Function RobotProfile() As PressProfile
            Return New PressProfile With {.Manufacturer = "TRUMPF", .Name = PressBrakeMachine.RobotName,
                .ForceTons = PressBrakeMachine.RobotTonnage, .WorkingLengthMm = PressBrakeMachine.RobotWorkingLength,
                .Table = PressTable.Robot.Select(AddressOf PressTable.CopyOf).ToList()}
        End Function

        ' Salvestatud seadistuse (painutus_pingid.json) sisseehitatud read sünkroniseeritakse lugemisel programmi omadega (1.13.32).
        ' Enne lisati Xpert 150-le ainult puuduvad mitte-90° read, nii et hiljem programmis lisatud või parandatud 90° rida ei jõudnud
        ' kasutajani, kellel oli seadete fail juba olemas. Nüüd mõlemal pingil (Xpert 150 ja Xpert 320) ja kõigil nurkadel:
        '   - sisseehitatud rida, mille võtit salvestatud tabelis ei ole, lisatakse;
        '   - programmi rida (liik erineb / puudub / mõõdetud, IsCustom = False), mille väärtus erineb sisseehitatust, saab sisseehitatud väärtuse;
        '   - programmi rida, mida sisseehitatud tabelis enam ei ole (nt 1.12.9 V80+R10 ja 38° read), kustutatakse.
        ' Kasutaja read jäävad puutumata: käsitsi lisatud või muudetud (IsCustom), BySofti lähteread ja liigita read.
        ' Muudatus on mälus; fail muutub alles seadete salvestamisel. Erinevuste arv ja kirjeldus: BuiltInSyncCount / BuiltInSyncNote.
        Private ReadOnly syncLines As New List(Of String)
        Private syncTotal As Integer

        ''' <summary>Mitu sisseehitatud rida lugemisel lisati, uuendati või eemaldati (0 = salvestatud tabel oli programmi omaga sama).</summary>
        <System.Text.Json.Serialization.JsonIgnore>
        Public ReadOnly Property BuiltInSyncCount As Integer
            Get
                Return syncTotal
            End Get
        End Property

        ''' <summary>Sünkroniseerimise kirjeldus logi jaoks; tühi, kui erinevusi ei olnud.</summary>
        <System.Text.Json.Serialization.JsonIgnore>
        Public ReadOnly Property BuiltInSyncNote As String
            Get
                If syncTotal = 0 Then Return ""
                Return "Pingitabeli sisseehitatud read sünkroniseeriti programmi omadega (" & syncTotal.ToString(CultureInfo.InvariantCulture) & " erinevust). " &
                    String.Join(" ", syncLines) & " Käsitsi lisatud ja muudetud read jäid puutumata. Fail muutub alles seadete salvestamisel."
            End Get
        End Property

        Friend Sub AddMissingBuiltInRows()
            syncLines.Clear()
            syncTotal = 0
            SyncBuiltInRows(PressBrakeMachine.Xpert150Name, PressTable.Xpert150)
            SyncBuiltInRows(PressBrakeMachine.Xpert320Name, PressTable.Xpert320)
            SyncBuiltInRows(PressBrakeMachine.RobotName, PressTable.Robot)
        End Sub

        ' Programmi enda rida: ei ole käsitsi lisatud ega muudetud ja liik on üks sisseehitatud tabelite liikidest.
        Private Shared Function IsProgramRow(entry As PressTable.Row) As Boolean
            If entry Is Nothing OrElse entry.IsCustom Then Return False
            Dim kind = If(entry.Kind, "").Trim()
            Return String.Equals(kind, "erineb", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(kind, "puudub", StringComparison.OrdinalIgnoreCase) OrElse
                String.Equals(kind, PressTable.MeasuredKind, StringComparison.OrdinalIgnoreCase)
        End Function

        Private Shared Function SyncRowText(entry As PressTable.Row) As String
            Dim num = Function(value As Double) value.ToString("0.###", CultureInfo.InvariantCulture).Replace("."c, ","c)
            Return entry.Material & " t" & num(entry.Thickness) & " V" & num(entry.DieWidth) & " rd" & num(entry.DieRadius) & " rp" & num(entry.PunchRadius) & " " & num(entry.Angle) & "°"
        End Function

        Private Sub SyncBuiltInRows(machine As String, builtIn As IReadOnlyList(Of PressTable.Row))
            Dim profile = Find(machine)
            If profile Is Nothing OrElse profile.Table Is Nothing OrElse builtIn Is Nothing OrElse builtIn.Count = 0 Then Return
            Dim num = Function(value As Double) value.ToString("0.###", CultureInfo.InvariantCulture).Replace("."c, ","c)
            Dim sample = ""
            Dim removed = profile.Table.RemoveAll(Function(r) IsProgramRow(r) AndAlso
                Not builtIn.Any(Function(b) PressTable.SameKey(r, b.Material, b.Thickness, b.DieWidth, b.DieRadius, b.PunchRadius, b.Angle)))
            Dim added = 0, updated = 0
            For Each entry In builtIn
                Dim saved = profile.Table.FirstOrDefault(Function(r) r IsNot Nothing AndAlso PressTable.SameKey(r, entry.Material, entry.Thickness, entry.DieWidth, entry.DieRadius, entry.PunchRadius, entry.Angle))
                If saved Is Nothing Then
                    profile.Table.Add(PressTable.CopyOf(entry))
                    added += 1
                    If sample = "" Then sample = "nt lisatud " & SyncRowText(entry) & " = " & num(entry.Deduction)
                ElseIf IsProgramRow(saved) AndAlso Math.Abs(saved.Deduction - entry.Deduction) > 0.0005 Then
                    If updated = 0 Then sample = "nt " & SyncRowText(entry) & ": " & num(saved.Deduction) & " → " & num(entry.Deduction)
                    saved.Deduction = entry.Deduction
                    saved.Kind = entry.Kind
                    updated += 1
                End If
            Next
            If added + updated + removed = 0 Then Return
            syncTotal += added + updated + removed
            syncLines.Add(machine & ": lisatud " & added.ToString(CultureInfo.InvariantCulture) & ", uuendatud " & updated.ToString(CultureInfo.InvariantCulture) &
                ", eemaldatud " & removed.ToString(CultureInfo.InvariantCulture) & If(sample = "", "", " (" & sample & ")") & ".")
        End Sub

        Public Function Find(machine As String) As PressProfile
            Dim name = If(String.IsNullOrWhiteSpace(machine), PressBrakeMachine.Xpert320Name, machine.Trim())
            Return Machines.FirstOrDefault(Function(profile) String.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))
        End Function

        Public Shared Function Load(folder As String) As PressSettings
            Dim path = System.IO.Path.Combine(folder, FileName)
            If Not File.Exists(path) Then Return CreateDefault()
            Dim bytes = File.ReadAllBytes(path)
            Dim settings = Read(bytes)
            settings.savedVersion = VersionOf(bytes)
            Return settings
        End Function

        Public Shared Function PrepareRecovery(folder As String) As PressSettings
            Dim settings = CreateDefault()
            settings.savedVersion = VersionOf(File.ReadAllBytes(System.IO.Path.Combine(folder, FileName)))
            Return settings
        End Function

        Public Sub LoadBackup(path As String)
            Machines = Read(File.ReadAllBytes(path)).Machines
        End Sub

        Private Shared Function Read(bytes As Byte()) As PressSettings
            Dim settings = JsonSerializer.Deserialize(Of PressSettings)(bytes, JsonOptions)
            If settings Is Nothing Then Throw New InvalidDataException("Painutuspinkide seadistus on tühi.")
            ' 1.13.43: varem salvestatud seadetes robotipinki ei ole: lisatakse enne kontrolli (fail muutub alles seadete salvestamisel).
            If settings.Machines IsNot Nothing AndAlso Not settings.Machines.Any(Function(profile) profile IsNot Nothing AndAlso PressBrakeMachine.IsRobot(profile.Name)) Then
                settings.Machines.Add(RobotProfile())
            End If
            settings.Validate()
            For Each profile In settings.Machines
                If profile.WorkingLengthMm.HasValue Then Continue For
                If PressBrakeMachine.IsXpert150(profile.Name) Then
                    profile.WorkingLengthMm = PressBrakeMachine.Xpert150WorkingLength
                ElseIf PressBrakeMachine.IsRobot(profile.Name) Then
                    profile.WorkingLengthMm = PressBrakeMachine.RobotWorkingLength
                ElseIf String.Equals(profile.Name, PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) Then
                    profile.WorkingLengthMm = PressBrakeMachine.WorkingLength
                End If
            Next
            settings.AddMissingBuiltInRows()
            Return settings
        End Function

        Private Shared Function VersionOf(bytes As Byte()) As String
            Return Convert.ToHexString(SHA256.HashData(bytes))
        End Function

        Public Function Save(folder As String) As String
            Validate()
            Directory.CreateDirectory(folder)
            Dim path = System.IO.Path.Combine(folder, FileName)
            Using guard As New FileStream(path & ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                Dim exists = File.Exists(path)
                Dim previous = If(exists, File.ReadAllBytes(path), Nothing)
                If Not String.Equals(savedVersion, If(previous Is Nothing, Nothing, VersionOf(previous)), StringComparison.Ordinal) Then
                    Throw New IOException("Painutusandmeid on teises aknas muudetud. Ava seaded uuesti.")
                End If
                Dim backupFolder = System.IO.Path.Combine(folder, BackupFolderName)
                Directory.CreateDirectory(backupFolder)
                Dim backup = System.IO.Path.Combine(backupFolder, "painutus_pingid-" &
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) & "-" & Guid.NewGuid().ToString("N").Substring(0, 8) & ".json")
                Dim pending = path & "." & Guid.NewGuid().ToString("N") & ".tmp"
                Dim bytes = JsonSerializer.SerializeToUtf8Bytes(Me, JsonOptions)
                Try
                    File.WriteAllBytes(pending, bytes)
                    If exists Then
                        File.Replace(pending, path, backup)
                    Else
                        File.WriteAllBytes(backup, JsonSerializer.SerializeToUtf8Bytes(CreateDefault(), JsonOptions))
                        File.Move(pending, path)
                    End If
                    savedVersion = VersionOf(bytes)
                    Return backup
                Finally
                    If File.Exists(pending) Then File.Delete(pending)
                End Try
            End Using
        End Function

        Private Sub Validate()
            If Machines Is Nothing OrElse Machines.Count = 0 Then Throw New InvalidDataException("Lisa vähemalt üks painutuspink.")
            Dim names As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each profile In Machines
                If profile Is Nothing Then Throw New InvalidDataException("Pingi andmed on tühjad.")
                profile.Name = If(profile.Name, "").Trim()
                profile.Manufacturer = If(profile.Manufacturer, "").Trim()
                If profile.Name = "" OrElse profile.Manufacturer = "" Then Throw New InvalidDataException("Sisesta igale pingile nimi ja tootja.")
                If Not names.Add(profile.Name) Then Throw New InvalidDataException("Pingi nimi peab olema kordumatu: " & profile.Name)
                If Not Positive(profile.ForceTons) Then Throw New InvalidDataException(profile.Name & ": jõupiir peab olema positiivne arv.")
                If profile.WorkingLengthMm.HasValue AndAlso Not Positive(profile.WorkingLengthMm.Value) Then
                    Throw New InvalidDataException(profile.Name & ": tööpikkus peab olema positiivne arv või tühi.")
                End If
                If profile.Table Is Nothing Then Throw New InvalidDataException(profile.Name & ": paindetabel puudub.")
                For i = 0 To profile.Table.Count - 1
                    Dim entry = profile.Table(i)
                    Dim label = profile.Name & " · rida " & (i + 1).ToString(CultureInfo.CurrentCulture)
                    If entry Is Nothing Then Throw New InvalidDataException(label & ": paindetabeli rida on tühi.")
                    entry.Material = If(entry.Material, "").Trim()
                    If entry.Material = "" OrElse Not Positive(entry.Thickness) OrElse Not Positive(entry.DieWidth) OrElse
                        Not Double.IsFinite(entry.DieRadius) OrElse entry.DieRadius < 0 OrElse Not Double.IsFinite(entry.PunchRadius) OrElse entry.PunchRadius < 0 OrElse
                        Not Double.IsFinite(entry.Angle) OrElse entry.Angle < 1 OrElse entry.Angle > 179 OrElse Not Double.IsFinite(entry.Deduction) Then
                        Throw New InvalidDataException(label & ": kontrolli materjali, mõõte ja paindenurka 1…179°.")
                    End If
                    If profile.Table.Take(i).Any(Function(previous) PressTable.SameKey(previous, entry.Material, entry.Thickness,
                                                                                      entry.DieWidth, entry.DieRadius, entry.PunchRadius, entry.Angle)) Then
                        Throw New InvalidDataException(label & ": selle materjali, tööriistade ja nurgaga rida on juba olemas.")
                    End If
                Next
            Next
            If PressBrakeMachine.MachineNames.Any(Function(name) Not names.Contains(name)) Then
                Throw New InvalidDataException("Seadistus peab sisaldama olemasolevaid Xpert 320, Xpert 150 ja Robot Painutus profiile.")
            End If
        End Sub

        Private Shared Function Positive(value As Double) As Boolean
            Return Double.IsFinite(value) AndAlso value > 0
        End Function
    End Class
End Namespace
