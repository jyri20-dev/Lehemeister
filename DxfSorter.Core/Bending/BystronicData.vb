Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Xml.Linq

Namespace Bending

    ' Bystronicu painutustabelid ja tööriistad (BySoft 7 eksport): *.bendingmaterialx, *.lowertoolx ja *.uppertoolx on ZIP-id, mille sees
    ' on üks .box-fail = GZIP-iga pakitud XML. DeltaX = ühe painde mahaarvamine välismõõtudest (virtuaalse teravnurgani):
    ' pinnalaotus = välismõõtude summa − ΣDeltaX. Kontrollitud: DeltaX + MValue = 2(ri + t)·tan(φ/2) kõigis tabelites.
    Public Class BendTableEntry
        Public Property Angle As Double
        Public Property DeltaX As Double
        Public Property MValue As Double
        Public Property SpringBack As Double = Double.NaN
    End Class

    Public Class BendTableSet
        Public Property Thickness As Double
        Public Property DieWidth As Double
        Public Property DieRadius As Double
        Public Property PunchRadius As Double
        Public Property Entries As New List(Of BendTableEntry)

        ' DeltaX täpselt selle nurga real; Nothing, kui rida puudub.
        Public Function DeltaXAt(angle As Double) As Double?
            Dim entry = Entries.FirstOrDefault(Function(e) Math.Abs(e.Angle - angle) < 0.01)
            Return If(entry Is Nothing, CType(Nothing, Double?), entry.DeltaX)
        End Function

        ' MValue (painde tsooni pikkus) selle nurga real; Nothing, kui rida puudub või väärtus on 0 (töökojas muudetud tabelites sageli 0).
        Public Function MValueAt(angle As Double) As Double?
            Dim entry = Entries.FirstOrDefault(Function(e) Math.Abs(e.Angle - angle) < 0.01)
            Return If(entry Is Nothing OrElse Not (entry.MValue > 0), CType(Nothing, Double?), entry.MValue)
        End Function

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.InvariantCulture, "t{0} V{1} rd{2} rp{3}", Thickness, DieWidth, DieRadius, PunchRadius)
        End Function
    End Class

    Public Class BendMaterial
        Public Property Name As String
        Public Property TensileStrength As Double
        Public Property HasNativeSpringBack As Boolean
        Public Property Tables As New List(Of BendTableSet)

        Public Function Thicknesses() As List(Of Double)
            Return Tables.Select(Function(t) t.Thickness).Distinct().OrderBy(Function(t) t).ToList()
        End Function

        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Public Class DieTool
        Public Property Name As String
        Public Property OpeningWidth As Double
        Public Property OpeningRadius As Double
        Public Property OpeningAngle As Double
        ' 1.13.99: muidu võrdsete valikute seas viimane (robotipingi teravnurga matriits).
        Public Property LastChoice As Boolean
        ' Bystronicu MaxLoad (eeldatavalt t/m); NaN, kui puudub.
        Public Property MaxLoad As Double = Double.NaN
        ' Väikseim lubatud sisenurk (°) Bystronicu andmetes; NaN, kui puudub.
        Public Property MinBendAngle As Double = Double.NaN
        ' 1.13.52: lubatud lehe paksus (mm) Bystronicu andmetes (MinSheetThickness / MaxSheetThickness); NaN, kui puudub.
        Public Property MinSheetThickness As Double = Double.NaN
        Public Property MaxSheetThickness As Double = Double.NaN
        ' 1.13.52: pink, millel matriits on (Lehemeistri atribuut LehemeisterPress, nt Xpert 150 pöördmatriits); tühi = kõigil pinkidel.
        Public Property PressOnly As String = ""

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.CurrentCulture, "{0}  (V{1}, r{2})", Name, OpeningWidth, OpeningRadius)
        End Function
    End Class

    Public Class PunchTool
        Public Property Name As String
        Public Property Radius As Double
        Public Property MaxLoad As Double = Double.NaN
        ' Väikseim lubatud sisenurk (°) Bystronicu andmetes; NaN, kui puudub.
        Public Property MinBendAngle As Double = Double.NaN

        Public Overrides Function ToString() As String
            Return String.Format(CultureInfo.CurrentCulture, "{0}  (r{1})", Name, Radius)
        End Function
    End Class

    Public Class BystronicData
        Public ReadOnly Property Materials As New List(Of BendMaterial)
        Public ReadOnly Property Dies As New List(Of DieTool)
        Public ReadOnly Property Punches As New List(Of PunchTool)
        ' Kust andmed tulid (programmi sisse ehitatud või kasutaja kaust) ja mis faile ei saanud lugeda.
        Public Property Origin As String = ""
        Public ReadOnly Property Problems As New List(Of String)

        Public Const FolderName As String = "Bystronic"

        ' Kasutaja kaust: %LOCALAPPDATA%\DxfSorter\Painutus. Alamkausta Bystronic eksport asendab materjali- ja tööriistaandmed nime järgi.
        ''' <summary>Paksuse valik materjalile: kõigi sama pere (<see cref="ShopToolStats.Family"/>) materjalide tabelite paksused koos,
        ''' nt 1.4301 ja 1.4401 sama valikuga. Paksusel, millele selle materjali tabelit pole, interpoleerib kalkulaator (hoiatusega).</summary>
        Public Function ThicknessChoices(material As BendMaterial) As List(Of Double)
            If material Is Nothing Then Return New List(Of Double)
            Dim family = ShopToolStats.Family(material.Name)
            Return Materials.Where(Function(m) m Is material OrElse ShopToolStats.Family(m.Name) = family).
                SelectMany(Function(m) m.Thicknesses()).Select(Function(t) Math.Round(t, 3)).Distinct().OrderBy(Function(t) t).ToList()
        End Function

        Public Shared Function DefaultFolder() As String
            Return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "Painutus")
        End Function

        Public Shared Function LoadDefault(userFolder As String, Optional machineData As BystronicData = Nothing) As BystronicData
            Dim custom = System.IO.Path.Combine(userFolder, FolderName)
            Dim builtIn = LoadEmbedded()
            Try
                If Not Directory.Exists(custom) Then Return WithMachineData(builtIn, machineData)
                Dim localData = LoadFolder(custom)
                builtIn.Problems.AddRange(localData.Problems)
                If localData.Materials.Count + localData.Dies.Count + localData.Punches.Count > 0 Then
                    OverlayByName(builtIn.Materials, localData.Materials, Function(item) item.Name)
                    OverlayByName(builtIn.Dies, localData.Dies, Function(item) item.Name)
                    OverlayByName(builtIn.Punches, localData.Punches, Function(item) item.Name)
                    builtIn.Origin = custom & " ja sisse ehitatud Bystronicu eksport"
                    builtIn.Finish()
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                builtIn.Problems.Add(custom & ": " & ex.Message)
            End Try
            Return WithMachineData(builtIn, machineData)
        End Function

        Private Shared Function WithMachineData(builtIn As BystronicData, machineData As BystronicData) As BystronicData
            If machineData Is Nothing Then Return builtIn
            OverlayByName(builtIn.Materials, machineData.Materials, Function(item) item.Name)
            builtIn.Dies.Clear()
            builtIn.Dies.AddRange(machineData.Dies)
            builtIn.Punches.Clear()
            builtIn.Punches.AddRange(machineData.Punches)
            builtIn.Origin = machineData.Origin
            builtIn.Finish()
            Return builtIn
        End Function

        Private Shared Sub OverlayByName(Of T)(target As List(Of T), source As List(Of T), name As Func(Of T, String))
            Dim localByName = source.GroupBy(Function(item) If(name(item), "").Trim(), StringComparer.OrdinalIgnoreCase).
                Where(Function(matches) matches.Key.Length > 0).ToDictionary(Function(matches) matches.Key, Function(matches) matches.First(), StringComparer.OrdinalIgnoreCase)
            target.RemoveAll(Function(item) localByName.ContainsKey(If(name(item), "").Trim()))
            target.AddRange(localByName.Values)
        End Sub

        Public Shared Function LoadEmbedded() As BystronicData
            Dim data As New BystronicData With {.Origin = "programmi sisse ehitatud Bystronicu eksport"}
            Dim assembly = GetType(BystronicData).Assembly
            For Each resource In assembly.GetManifestResourceNames().OrderBy(Function(n) n, StringComparer.Ordinal)
                If Not resource.StartsWith("Bystronic.", StringComparison.Ordinal) Then Continue For
                Using stream = assembly.GetManifestResourceStream(resource)
                    data.Add(resource, stream)
                End Using
            Next
            ' "By Steel" on BySofti üldkõver, millega on tehtud enamik ettevõtte painutusprogramme; tabelit sellel ei ole, arvutus käib valemiga
            ' (ri = max(0,14·V; templi raadius), k = 0,40), mis on sobitatud 3044 BySofti programmi paindega (90° juures tüüpiline vahe 0,15 mm).
            If data.Material(GenericSteel) Is Nothing Then data.Materials.Add(New BendMaterial With {.Name = GenericSteel, .TensileStrength = 420})
            data.Finish()
            Return data
        End Function

        Public Const GenericSteel As String = "By Steel"

        Public Shared Function LoadFolder(folder As String) As BystronicData
            Dim data As New BystronicData With {.Origin = folder}
            For Each fileName In Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).OrderBy(Function(n) n, StringComparer.Ordinal)
                Dim extension = System.IO.Path.GetExtension(fileName).ToLowerInvariant()
                If extension <> ".bendingmaterialx" AndAlso extension <> ".lowertoolx" AndAlso extension <> ".uppertoolx" Then Continue For
                Try
                    Using stream = File.OpenRead(fileName)
                        data.Add(fileName, stream)
                    End Using
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    data.Problems.Add(System.IO.Path.GetFileName(fileName) & ": " & ex.Message)
                End Try
            Next
            data.Finish()
            Return data
        End Function

        ' ZIP (üks .box) → GZIP → XML. Lubatud ka otse GZIP või XML.
        Public Shared Function ReadBox(stream As Stream) As XElement
            Dim bytes As Byte()
            Using copy As New MemoryStream
                stream.CopyTo(copy)
                bytes = copy.ToArray()
            End Using
            If bytes.Length >= 2 AndAlso bytes(0) = &H50 AndAlso bytes(1) = &H4B Then
                Using zip As New ZipArchive(New MemoryStream(bytes), ZipArchiveMode.Read)
                    Dim entry = zip.Entries.FirstOrDefault(Function(e) e.Length > 0)
                    If entry Is Nothing Then Throw New InvalidDataException("ZIP on tühi.")
                    Using inner = entry.Open(), copy As New MemoryStream
                        inner.CopyTo(copy)
                        bytes = copy.ToArray()
                    End Using
                End Using
            End If
            If bytes.Length >= 2 AndAlso bytes(0) = &H1F AndAlso bytes(1) = &H8B Then
                Using gzip As New GZipStream(New MemoryStream(bytes), CompressionMode.Decompress), copy As New MemoryStream
                    gzip.CopyTo(copy)
                    bytes = copy.ToArray()
                End Using
            End If
            Using reader As New MemoryStream(bytes)
                Return XDocument.Load(reader).Root
            End Using
        End Function

        Friend Shared Function Number(element As XElement, name As String) As Double
            Dim attribute = element.Attribute(name)
            Dim value As Double
            If attribute Is Nothing OrElse Not Double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, value) OrElse Not Double.IsFinite(value) Then Return Double.NaN
            Return value
        End Function

        Friend Sub Add(source As String, stream As Stream, Optional includeCurveMaterial As Boolean = False)
            Try
                Dim root = ReadBox(stream)
                Select Case root.Name.LocalName
                    Case "BendingMaterial"
                        Dim material As New BendMaterial With {.Name = If(root.Attribute("Name")?.Value, System.IO.Path.GetFileNameWithoutExtension(source)),
                            .TensileStrength = Number(root, "TensileStrength"), .HasNativeSpringBack = includeCurveMaterial}
                        For Each table In root.Descendants().Where(Function(e) e.Name.LocalName = "BendingMaterialTable")
                            Dim item As New BendTableSet With {
                                .Thickness = Number(table, "SheetThickness"), .DieWidth = Number(table, "DieOpeningWidth"),
                                .DieRadius = Number(table, "DieOpeningRadius"), .PunchRadius = Number(table, "PunchRadius")}
                            For Each row In table.Descendants().Where(Function(e) e.Name.LocalName = "BendingMaterialTableEntry")
                                Dim entry As New BendTableEntry With {.Angle = Number(row, "BendAngle"), .DeltaX = Number(row, "DeltaX"),
                                    .MValue = Number(row, "MValue"), .SpringBack = Number(row, "SpringBack")}
                                If Double.IsFinite(entry.Angle) AndAlso Double.IsFinite(entry.DeltaX) Then item.Entries.Add(entry)
                            Next
                            If Not (item.Thickness > 0) OrElse Not (item.DieWidth > 0) OrElse item.Entries.Count = 0 Then Continue For
                            If Not Double.IsFinite(item.DieRadius) Then item.DieRadius = 0
                            If Not Double.IsFinite(item.PunchRadius) Then item.PunchRadius = 0
                            ' Korduv tabeli võti (sama t, V, rd, rp): jääb esimene.
                            If material.Tables.Any(Function(t) Same(t.Thickness, item.Thickness) AndAlso Same(t.DieWidth, item.DieWidth) AndAlso Same(t.DieRadius, item.DieRadius) AndAlso Same(t.PunchRadius, item.PunchRadius)) Then Continue For
                            material.Tables.Add(item)
                        Next
                        If material.Tables.Count > 0 OrElse (includeCurveMaterial AndAlso material.TensileStrength > 0) Then Materials.Add(material)
                    Case "LowerTool"
                        Dim width = Number(root, "OpeningWidth")
                        If width > 0 Then Dies.Add(New DieTool With {.Name = root.Attribute("Name")?.Value, .OpeningWidth = width, .OpeningRadius = If(Double.IsFinite(Number(root, "OpeningRadius")), Number(root, "OpeningRadius"), 0), .OpeningAngle = Number(root, "OpeningAngle"), .MaxLoad = Number(root, "MaxLoad"), .MinBendAngle = Number(root, "MinBendAngle"),
                            .MinSheetThickness = Number(root, "MinSheetThickness"), .MaxSheetThickness = Number(root, "MaxSheetThickness"), .PressOnly = If(root.Attribute("LehemeisterPress")?.Value, "").Trim()})
                    Case "UpperTool"
                        Dim radius = Number(root, "Radius")
                        If radius > 0 Then Punches.Add(New PunchTool With {.Name = root.Attribute("Name")?.Value, .Radius = radius, .MaxLoad = Number(root, "MaxLoad"), .MinBendAngle = Number(root, "MinBendAngle")})
                    Case Else
                        Problems.Add(System.IO.Path.GetFileName(source) & ": tundmatu objekt " & root.Name.LocalName)
                End Select
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is System.Xml.XmlException OrElse TypeOf ex Is IOException
                Problems.Add(System.IO.Path.GetFileName(source) & ": " & ex.Message)
            End Try
        End Sub

        Friend Sub Finish()
            Materials.Sort(Function(a, b) String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))
            Dies.Sort(Function(a, b) If(a.OpeningWidth = b.OpeningWidth, String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase), a.OpeningWidth.CompareTo(b.OpeningWidth)))
            Punches.Sort(Function(a, b) If(a.Radius = b.Radius, String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase), a.Radius.CompareTo(b.Radius)))
        End Sub

        Public Shared Function Same(a As Double, b As Double, Optional tolerance As Double = 0.05) As Boolean
            Return Math.Abs(a - b) <= tolerance
        End Function

        Public Function Material(name As String) As BendMaterial
            Return Materials.FirstOrDefault(Function(m) String.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
        End Function
    End Class
End Namespace
