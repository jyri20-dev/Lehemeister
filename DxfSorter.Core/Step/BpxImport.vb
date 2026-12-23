Imports System.Globalization
Imports System.IO
Imports System.Xml.Linq

Namespace StepImport

    ''' <summary>Pingi programmist loetud profiil: välismõõdud, märgiga kõrvalekalded (+ üles, − alla) ja pingi nimed.</summary>
    Public Class BpxProfile
        Public Property Name As String = ""
        Public Property Author As String = ""
        Public Property Machine As String = ""
        Public Property Material As String = ""
        Public Property UpperTool As String = ""
        Public Property LowerTool As String = ""
        Public Property Thickness As Double
        Public Property Length As Double
        Public Property Sides As Double() = Array.Empty(Of Double)()
        Public Property Angles As Double() = Array.Empty(Of Double)()
        Public ReadOnly Property Notes As New List(Of String)
        ''' <summary>Pink Painutuse nimega (Xpert 150 / Xpert 320) või tühi.</summary>
        Public Property PressMachine As String = ""
        ''' <summary>Painete järjekord programmis (paine koht profiilis); tühi, kui see on loomulik 1, 2, … või seda ei saanud lugeda.</summary>
        Public Property Order As Integer() = Array.Empty(Of Integer)()
    End Class

    ''' <summary>
    ''' Pingi programm (.bpx) tagasi Painutusse (1.13.80, kasutaja 22.12.2026: "et saaks selle faili laadida tagasi ka programmi, et vajadusel
    ''' muuta"). Xpert 150 programmis on profiil (makrod SideLength ja DefAngle2); Xpert 320 programmis lahtilaotuse pinnad ja painde jooned,
    ''' millest profiil arvutatakse siis, kui jooned on paralleelsed ja mahaarvamine on failis. Avasid ja väljalõikeid Painutusse ei tule.
    ''' </summary>
    Public Module BpxImport
        Private Function Number(element As XElement, name As String) As Double
            Dim value = element?.Attribute(name)?.Value
            Dim result As Double
            Return If(Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, result), result, Double.NaN)
        End Function

        Public Function ReadProfile(path As String) As BpxProfile
            If New FileInfo(path).Length > 20L * 1024 * 1024 Then Throw New InvalidDataException("Pingi programm on liiga suur.")
            Dim root As XElement
            Try
                Using stream = File.OpenRead(path), reader = Xml.XmlReader.Create(stream, New Xml.XmlReaderSettings With {.DtdProcessing = Xml.DtdProcessing.Prohibit, .XmlResolver = Nothing})
                    root = XDocument.Load(reader).Root
                End Using
            Catch ex As Xml.XmlException
                Throw New InvalidDataException("Fail ei ole loetav pingi programm (.bpx): " & ex.Message, ex)
            End Try
            Dim part = root?.Element("BendPart")
            If root Is Nothing OrElse root.Name.LocalName <> "BBX" OrElse part Is Nothing Then Throw New InvalidDataException("Fail ei ole Bystronicu pingi programm (.bpx).")
            Dim reference = Function(name As String) If(part.Elements("BOSRef").FirstOrDefault(Function(e) e.Attribute("refname")?.Value = name)?.Attribute("objname")?.Value, "")
            Dim result As New BpxProfile With {.Name = If(part.Attribute("Name")?.Value, ""), .Author = If(part.Attribute("CreatedBy")?.Value, ""), .Machine = reference("Machine"),
                .Material = reference("Material"), .UpperTool = reference("UpperTool"), .LowerTool = reference("LowerTool"), .Thickness = Number(part, "SheetThickness")}
            If Not (result.Thickness > 0) Then Throw New InvalidDataException("Pingi programmis ei ole lehe paksust.")
            If result.Machine.StartsWith("Xpert-150", StringComparison.OrdinalIgnoreCase) Then
                result.PressMachine = Bending.PressBrakeMachine.Xpert150Name
            ElseIf result.Machine = BpxExport.Xpert320Machine OrElse result.Machine.StartsWith("Xpert-320", StringComparison.OrdinalIgnoreCase) Then
                result.PressMachine = Bending.PressBrakeMachine.Xpert320Name
            End If
            Dim surfaces = If(part.Element("Surfaces")?.Elements("BendSurface"), Enumerable.Empty(Of XElement)()).ToList()
            If surfaces.Count > 0 Then FromSurfaces(result, part, surfaces) Else FromMacros(result, part)
            If result.Angles.Any(Function(a) Math.Abs(a) >= Bending.ClosedHem.MinAngle) Then Throw New InvalidDataException("Programmis on kinni pressitud tagasipööre: seda pingi failist Painutusse ei loeta.")
            If result.Angles.Any(Function(a) Math.Abs(a) > 90.01) Then result.Notes.Add("Paine üle 90°: pink mõõdab selle külje painde puutujani. Võrdle mõõtu joonisega.")
            Return result
        End Function

        Private Sub FromMacros(result As BpxProfile, part As XElement)
            Dim sections = If(part.Element("Sections")?.Elements("BendSection"), Enumerable.Empty(Of XElement)()).ToList()
            If sections.Count = 0 Then Throw New InvalidDataException("Pingi programmis ei ole profiili.")
            If sections.Count > 1 Then Throw New InvalidDataException("Pingi programmis on " & sections.Count.ToString(CultureInfo.InvariantCulture) & " profiili (painded eri suundades): Painutuse mõõtude tabel hoiab ühte. Ava detail joonisest või STEP-ist.")
            Dim macros = If(sections(0).Element("Macros")?.Elements("BendMacro"), Enumerable.Empty(Of XElement)()).ToList()
            If macros.Count < 2 Then Throw New InvalidDataException("Pingi programmis ei ole ühtegi painet.")
            If macros.Any(Function(m) If(m.Attribute("BendType")?.Value, "0") <> "0") Then Throw New InvalidDataException("Programmis on raadius-, segment- või tagasipöördega paine: seda pingi failist Painutusse ei loeta.")
            If macros.Any(Function(m) Math.Abs(Number(m, "DefAngle1")) > 0.001) Then Throw New InvalidDataException("Programmis on kahe etapi painded (DefAngle1): seda pingi failist Painutusse ei loeta.")
            result.Sides = macros.Select(Function(m) Number(m, "SideLength")).ToArray()
            result.Angles = macros.Take(macros.Count - 1).Select(Function(m) Number(m, "DefAngle2")).ToArray()
            If result.Sides.Any(Function(s) Not (s > 0)) OrElse result.Angles.Any(Function(a) Not Double.IsFinite(a) OrElse Math.Abs(a) < 0.001) Then Throw New InvalidDataException("Pingi programmi mõõdud või nurgad on puudu.")
            result.Length = Number(sections(0), "BendLength")
            result.Order = ProfileOrder(part, macros, result.Angles.Length)
        End Sub

        Private Function ProfileOrder(part As XElement, macros As List(Of XElement), count As Integer) As Integer()
            Dim ids = macros.Select(Function(m) If(m.Attribute("_ID")?.Value, "")).ToList()
            Dim sequence = If(part.Element("Processes")?.Elements("BendProcess"), Enumerable.Empty(Of XElement)()).
                Select(Function(p) (Bend:=ids.IndexOf(If(p.Elements().FirstOrDefault(Function(e) e.Attribute("refname")?.Value = "CreatorMacro")?.Attribute("_ID")?.Value, "-")),
                                    Position:=Number(p, "BendSeqOrder"))).
                Where(Function(x) x.Bend >= 0 AndAlso x.Bend < count AndAlso Double.IsFinite(x.Position)).ToList()
            If sequence.Count <> count OrElse sequence.Select(Function(x) x.Bend).Distinct().Count() <> count Then Return Array.Empty(Of Integer)()
            Dim order = sequence.OrderBy(Function(x) x.Position).Select(Function(x) x.Bend).ToArray()
            Return If(order.SequenceEqual(Enumerable.Range(0, count)), Array.Empty(Of Integer)(), order)
        End Function

        Private Sub FromSurfaces(result As BpxProfile, part As XElement, surfaces As List(Of XElement))
            Dim lines = If(part.Element("Lines")?.Elements("BendLine"), Enumerable.Empty(Of XElement)()).
                Select(Function(l) (X1:=Number(l, "StartX"), Y1:=Number(l, "StartY"), X2:=Number(l, "EndX"), Y2:=Number(l, "EndY"), Deduction:=Number(l, "LengthReduction"),
                                    Macro:=l.Elements().FirstOrDefault(Function(e) e.Attribute("refname")?.Value = "RelatedMacro")?.Attribute("_ID")?.Value)).ToList()
            If lines.Count = 0 Then Throw New InvalidDataException("Pingi programmis ei ole painde jooni.")
            If lines.Any(Function(l) Not Double.IsFinite(l.X1 + l.Y1 + l.X2 + l.Y2)) Then Throw New InvalidDataException("Pingi programmi painde jooned ei ole loetavad.")
            Dim first = lines.OrderByDescending(Function(l) (l.X2 - l.X1) ^ 2 + (l.Y2 - l.Y1) ^ 2).First()
            Dim length = Math.Sqrt((first.X2 - first.X1) ^ 2 + (first.Y2 - first.Y1) ^ 2)
            Dim ux = (first.X2 - first.X1) / length, uy = (first.Y2 - first.Y1) / length
            ' Joone suund (+/−) ei loe: mõõt risti joontega.
            If ux < -0.000001 OrElse (Math.Abs(ux) <= 0.000001 AndAlso uy < 0) Then ux = -ux : uy = -uy
            Dim across = Function(x As Double, y As Double) x * uy - y * ux
            If lines.Any(Function(l) Math.Abs(across(l.X1, l.Y1) - across(l.X2, l.Y2)) > 0.5) Then Throw New InvalidDataException("Painde jooned ei ole paralleelsed (karp): sellest pingi failist ei saa Painutuse profiili. Ava detail joonisest või STEP-ist.")
            If lines.Any(Function(l) Not (l.Deduction > 0)) Then Throw New InvalidDataException("Pingi programmis ei ole mahaarvamisi: välismõõte ei saa arvutada. Ava detail joonisest või STEP-ist.")
            Dim angles As New Dictionary(Of String, Double)
            For Each process In If(part.Element("Processes")?.Elements("BendProcess"), Enumerable.Empty(Of XElement)())
                Dim macro = process.Elements().FirstOrDefault(Function(e) e.Attribute("refname")?.Value = "CreatorMacro")?.Attribute("_ID")?.Value
                Dim inside = Number(process, "BendAngle")
                If macro Is Nothing OrElse Not (inside > 0 AndAlso inside < 180) Then Continue For
                Dim down = Number(process, "SheetHandling") >= 2
                angles(macro) = If(down, -(180 - inside), 180 - inside)
            Next
            ' Samal sirgel olevad joone tükid (ava poolitab) on üks paine.
            Dim bends As New List(Of (At As Double, Deduction As Double, Angle As Double))
            For Each line In lines.OrderBy(Function(l) across(l.X1, l.Y1))
                Dim at = across(line.X1, line.Y1)
                Dim angle As Double
                If line.Macro Is Nothing OrElse Not angles.TryGetValue(line.Macro, angle) Then
                    If bends.Count > 0 AndAlso Math.Abs(bends.Last().At - at) < 0.5 Then Continue For
                    Throw New InvalidDataException("Pingi programmi painde nurka ei saanud joonega siduda.")
                End If
                If bends.Count > 0 AndAlso Math.Abs(bends.Last().At - at) < 0.5 Then Continue For
                bends.Add((at, line.Deduction, angle))
            Next
            Dim points = surfaces.SelectMany(Function(s) If(s.Element("Outlines")?.Descendants(), Enumerable.Empty(Of XElement)())).
                SelectMany(Function(e) {(X:=Number(e, "StartX"), Y:=Number(e, "StartY")), (X:=Number(e, "EndX"), Y:=Number(e, "EndY")), (X:=Number(e, "X"), Y:=Number(e, "Y"))}).
                Where(Function(p) Double.IsFinite(p.X) AndAlso Double.IsFinite(p.Y)).ToList()
            If points.Count < 3 Then Throw New InvalidDataException("Pingi programmi kontuuri ei saanud lugeda.")
            Dim cuts As New List(Of Double) From {points.Min(Function(p) across(p.X, p.Y))}
            cuts.AddRange(bends.Select(Function(b) b.At))
            cuts.Add(points.Max(Function(p) across(p.X, p.Y)))
            Dim sides(bends.Count) As Double
            For i = 0 To bends.Count
                sides(i) = cuts(i + 1) - cuts(i) + If(i > 0, bends(i - 1).Deduction / 2, 0) + If(i < bends.Count, bends(i).Deduction / 2, 0)
            Next
            If sides.Any(Function(s) Not (s > 0)) Then Throw New InvalidDataException("Pingi programmi külgi ei saanud arvutada.")
            result.Sides = sides.Select(Function(s) Math.Round(s, 3)).ToArray()
            result.Angles = bends.Select(Function(b) b.Angle).ToArray()
            result.Length = points.Max(Function(p) p.X * ux + p.Y * uy) - points.Min(Function(p) p.X * ux + p.Y * uy)
        End Sub
    End Module
End Namespace
