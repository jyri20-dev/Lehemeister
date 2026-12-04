Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Xml
Imports System.Xml.Linq

Namespace Bending

    Public NotInheritable Class BySoftPackage
        Private Sub New()
        End Sub

        Public Const FileName As String = "xpert320-bysoft.zip"
        Private Const MaxBytes As Long = 64L * 1024 * 1024

        Public Shared Function Load(path As String) As BystronicData
            Dim data As New BystronicData With {.Origin = path}
            Using archive = ZipFile.OpenRead(path)
                Validate(archive)
                For Each entry In archive.Entries
                    Select Case IO.Path.GetExtension(entry.Name).ToLowerInvariant()
                        Case ".bendingmaterialx", ".lowertoolx", ".uppertoolx"
                            Using stream = entry.Open()
                                data.Add(entry.Name, stream, includeCurveMaterial:=True)
                            End Using
                    End Select
                Next
            End Using
            If Not data.Materials.Any(Function(material) material.Tables.Count > 0) OrElse data.Dies.Count = 0 OrElse data.Punches.Count = 0 OrElse data.Problems.Count > 0 Then
                Throw New InvalidDataException("BySofti ZIP peab sisaldama loetavaid paindetabeleid, matriitse ja templeid." &
                    If(data.Problems.Count > 0, Environment.NewLine & data.Problems(0), ""))
            End If
            data.Finish()
            Return data
        End Function

        Public Shared Function InstallFolder(source As String, folder As String) As BystronicData
            Dim pending = Path.Combine(Path.GetTempPath(), "bysoft-" & Guid.NewGuid().ToString("N") & ".zip")
            Try
                ZipFile.CreateFromDirectory(source, pending, CompressionLevel.Optimal, includeBaseDirectory:=False)
                Return Install(pending, folder)
            Finally
                File.Delete(pending)
            End Try
        End Function

        Public Shared Function Install(source As String, folder As String) As BystronicData
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, FileName)
            Dim pending = target & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Try
                File.Copy(source, pending)
                Dim data = Load(pending)
                Using guard As New FileStream(target & ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                    If File.Exists(target) Then
                        Dim backups = Path.Combine(folder, PressSettings.BackupFolderName)
                        Directory.CreateDirectory(backups)
                        Dim backup = Path.Combine(backups, "xpert320-bysoft-" &
                            DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) & "-" & Guid.NewGuid().ToString("N") & ".zip")
                        File.Replace(pending, target, backup)
                    Else
                        File.Move(pending, target)
                    End If
                End Using
                data.Origin = target
                Return data
            Finally
                If File.Exists(pending) Then File.Delete(pending)
            End Try
        End Function

        Public Shared Function LoadToolContours(path As String) As BendTools
            Dim tools As New BendTools
            Using archive = ZipFile.OpenRead(path)
                Validate(archive)
                For Each entry In archive.Entries
                    Select Case IO.Path.GetExtension(entry.Name).ToLowerInvariant()
                        Case ".bendingmachinex"
                            If tools.MachineModel IsNot Nothing Then Throw New InvalidDataException("Vali ühe masina BySofti ZIP.")
                            Try
                                tools.MachineModel = BySoftMachineModel.Read(ReadNative(entry).Document.Root)
                            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is System.Xml.XmlException
                                tools.Problems.Add(entry.Name & ": " & ex.Message)
                            End Try
                        Case ".lowertoolx", ".uppertoolx"
                            Using stream = entry.Open()
                                tools.Add(entry.Name, stream)
                            End Using
                    End Select
                Next
            End Using
            Return tools
        End Function

        Public Shared Function ExportFolder(source As String, destination As String, edited As IEnumerable(Of PressTable.Row)) As Integer
            destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination))
            If Directory.Exists(destination) OrElse File.Exists(destination) Then Throw New IOException("Vali ekspordile uus sihtkaust.")
            Dim staging = Path.Combine(Path.GetDirectoryName(destination), ".bysoft-" & Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory(staging)
            Try
                Dim zip = Path.Combine(staging, FileName)
                Dim updated = Export(source, zip, edited)
                Dim contents = Path.Combine(staging, "contents")
                ZipFile.ExtractToDirectory(zip, contents)
                Directory.Move(contents, destination)
                Return updated
            Finally
                Directory.Delete(staging, recursive:=True)
            End Try
        End Function

        Public Shared Function Export(source As String, destination As String, edited As IEnumerable(Of PressTable.Row)) As Integer
            If String.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase) Then
                Throw New IOException("Vali ekspordile uus sihtfail.")
            End If
            Dim rows = edited.Where(Function(r) r.IsCustom).ToList()
            Dim matched As New HashSet(Of PressTable.Row)
            Dim changed As New HashSet(Of PressTable.Row)
            Dim pending = destination & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Try
                Using archive = ZipFile.OpenRead(source)
                    Validate(archive)
                    Dim replacements As New Dictionary(Of String, Byte())(StringComparer.Ordinal)
                    Dim tableLinks As New Dictionary(Of String, List(Of PressTable.Row))(StringComparer.OrdinalIgnoreCase)
                    If rows.Count > 0 Then
                        For Each entry In archive.Entries.Where(Function(e) e.Name.EndsWith(".bendingmaterialx", StringComparison.OrdinalIgnoreCase))
                            Dim native = ReadNative(entry)
                            Dim material = native.Document.Root
                            Dim linked = ApplyEdits(material, rows)
                            matched.UnionWith(linked.Matched)
                            changed.UnionWith(linked.Changed)
                            If linked.Changed.Count = 0 Then Continue For
                            replacements.Add(entry.FullName, WriteNative(native.BoxName, native.Document))
                            Dim id = material.Attribute("Guid")?.Value
                            If Not String.IsNullOrWhiteSpace(id) Then tableLinks.Add(id, linked.Changed)
                        Next
                        If matched.Count <> rows.Count Then
                            Dim missing = rows.First(Function(r) Not matched.Contains(r))
                            Throw New InvalidDataException("BySofti originaalis puudub " & (rows.Count - matched.Count).ToString() &
                                " muudetud rida. Esimene puuduv rida: " & missing.Material & " " & missing.ToString() & " " &
                                missing.Angle.ToString(CultureInfo.CurrentCulture) & "°.")
                        End If
                    End If
                    For Each entry In archive.Entries.Where(Function(e) tableLinks.Count > 0 AndAlso e.Name.EndsWith(".materialx", StringComparison.OrdinalIgnoreCase))
                        Dim native = ReadNative(entry)
                        Dim touched = False
                        For Each material In native.Document.Descendants().Where(Function(e) e.Name.LocalName = "BendingMaterial")
                            Dim id = material.Attribute("Guid")?.Value
                            Dim linked As List(Of PressTable.Row) = Nothing
                            If id IsNot Nothing AndAlso tableLinks.TryGetValue(id, linked) AndAlso ApplyEdits(material, linked).Changed.Count > 0 Then touched = True
                        Next
                        If touched Then replacements.Add(entry.FullName, WriteNative(native.BoxName, native.Document))
                    Next
                    If replacements.Count = 0 Then
                        File.Copy(source, pending)
                    Else
                        Using output = ZipFile.Open(pending, ZipArchiveMode.Create)
                            For Each entry In archive.Entries
                                Dim written = output.CreateEntry(entry.FullName, CompressionLevel.Optimal)
                                written.LastWriteTime = entry.LastWriteTime
                                Using stream = written.Open()
                                    Dim updated As Byte() = Nothing
                                    If replacements.TryGetValue(entry.FullName, updated) Then
                                        stream.Write(updated)
                                    Else
                                        Using original = entry.Open()
                                            original.CopyTo(stream)
                                        End Using
                                    End If
                                End Using
                            Next
                        End Using
                    End If
                End Using
                File.Move(pending, destination, overwrite:=True)
                Return changed.Count
            Finally
                If File.Exists(pending) Then File.Delete(pending)
            End Try
        End Function

        Private Shared Sub Validate(archive As ZipArchive)
            If archive.Entries.Count > 1000 OrElse archive.Entries.Sum(Function(e) e.Length) > MaxBytes OrElse
                archive.Entries.GroupBy(Function(e) e.FullName, StringComparer.OrdinalIgnoreCase).Any(Function(entries) entries.Count() > 1) Then
                Throw New InvalidDataException("BySofti ZIP on liiga suur või sisaldab korduvaid failinimesid.")
            End If
        End Sub

        Private Shared Function ReadNative(entry As ZipArchiveEntry) As (BoxName As String, Document As XDocument)
            Using stream = entry.Open(), zip As New ZipArchive(stream, ZipArchiveMode.Read)
                If zip.Entries.Count <> 1 OrElse Not zip.Entries(0).Name.EndsWith(".box", StringComparison.OrdinalIgnoreCase) Then
                    Throw New InvalidDataException("BySofti fail peab sisaldama üht BOX-kirjet: " & entry.Name)
                End If
                Dim box = zip.Entries(0)
                Using packed = box.Open(), gzip As New GZipStream(packed, CompressionMode.Decompress),
                    reader = XmlReader.Create(gzip, New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Prohibit, .MaxCharactersInDocument = MaxBytes})
                    Return (box.FullName, XDocument.Load(reader, LoadOptions.PreserveWhitespace))
                End Using
            End Using
        End Function

        Private Shared Function WriteNative(boxName As String, document As XDocument) As Byte()
            Using output As New MemoryStream
                Using zip As New ZipArchive(output, ZipArchiveMode.Create, leaveOpen:=True)
                    Using stream = zip.CreateEntry(boxName).Open(), gzip As New GZipStream(stream, CompressionLevel.Optimal)
                        document.Save(gzip, SaveOptions.DisableFormatting)
                    End Using
                End Using
                Return output.ToArray()
            End Using
        End Function

        Private Shared Function ApplyEdits(material As XElement, edits As List(Of PressTable.Row)) As (Matched As List(Of PressTable.Row), Changed As List(Of PressTable.Row))
            Dim matched As New List(Of PressTable.Row)
            Dim changed As New List(Of PressTable.Row)
            Dim name = material.Attribute("Name")?.Value
            Dim candidates = edits.Where(Function(r) String.Equals(r.Material, name, StringComparison.OrdinalIgnoreCase)).ToList()
            If candidates.Count = 0 Then Return (matched, changed)
            For Each group In material.Descendants().Where(Function(e) e.Name.LocalName = "BendingMaterialTable")
                Dim thickness = BystronicData.Number(group, "SheetThickness")
                Dim width = BystronicData.Number(group, "DieOpeningWidth")
                Dim die = BystronicData.Number(group, "DieOpeningRadius")
                Dim punch = BystronicData.Number(group, "PunchRadius")
                For Each entry In group.Descendants().Where(Function(e) e.Name.LocalName = "BendingMaterialTableEntry")
                    Dim angle = 180 - BystronicData.Number(entry, "BendAngle")
                    Dim row = candidates.FirstOrDefault(Function(r) PressTable.SameKey(r, name, thickness, width, die, punch, angle))
                    If row Is Nothing Then Continue For
                    If matched.Contains(row) Then Throw New InvalidDataException("BySofti tabelis on muudetud võtmega mitu rida: " & name & " " & row.ToString())
                    matched.Add(row)
                    Dim original = BystronicData.Number(entry, "DeltaX")
                    If original = row.Deduction Then Continue For
                    Dim allowance = BystronicData.Number(entry, "MValue") + original - row.Deduction
                    If Not Double.IsFinite(allowance) OrElse allowance < 0 Then Throw New InvalidDataException("Sobimatu mahaarvamine: " & name & " " & row.ToString())
                    entry.SetAttributeValue("DeltaX", row.Deduction.ToString("R", CultureInfo.InvariantCulture))
                    entry.SetAttributeValue("MValue", Math.Round(allowance, 10).ToString("R", CultureInfo.InvariantCulture))
                    changed.Add(row)
                Next
            Next
            Return (matched, changed)
        End Function
    End Class
End Namespace
