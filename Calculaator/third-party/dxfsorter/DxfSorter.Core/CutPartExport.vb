Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

' E3a „Lõikedetail“ eksport (kavand §11.2 „Eksport (B)“ ja „Kihid (B)“, docs/cut-part.md): üks detail faili kohta, $INSUNITS = 4 (mm),
' kiht CUT täpsete kaartega (ExactContours), valitud vaate sees painutusjooned kihil BEND ja märgistus kihil ANNOTATION.
' Mõõtkava rakendatakse geomeetriale: punkt = (algpunkt − SourceOrigin) × Scale, kus SourceOrigin on detaili kontuuride vasak alumine nurk
' joonisühikutes (detail algab nullpunktist). Korrastaja ekspordimuster jääb: uus fail (CreateNew), taasavamise kontroll, vea korral
' kustutatakse ainult selle päringu enda failid.
Public NotInheritable Class CutPartRequest
    Public Property SourcePath As String
    ' Valitud kontuurid joonisühikutes (DrawingPrep teegi rõngad).
    Public Property Rings As IReadOnlyList(Of IReadOnlyList(Of Vector2))
    ' Päris suurus ÷ joonistatud suurus (> 0).
    Public Property Scale As Double
    ' Väljundfailid detailide järjekorras (CutPartExport.FileNames); iga faili kõrvale tuleb andmefail "<fail>.json".
    Public Property Targets As IReadOnlyList(Of String)
    ' Andmefaili jaoks (docs/cut-part.md §4): mõõtkava olek (Ok/Check/Assumed/Conflict/Unknown või Nothing), tõendite arv, mõõtkava päritolu
    ' (dimensions, assumed_mm, file_units, operator), operaatori vaate valik, leheraam, kirjanurgad ja välja jäänud vaated.
    Public Property ScaleState As String
    Public Property ScaleEvidence As Integer?
    Public Property ScaleOrigin As String
    Public Property ScaleEntered As Boolean
    Public Property ViewChosen As Boolean
    Public Property SheetFrame As Boolean
    Public Property TitleBlocks As Integer
    Public Property OtherViews As Integer
    ' Operaatori kinnitus (CutPartRow.Reviewed): Export keeldub kinnitamata päringust ja andmefail kirjutab selle väärtuse, mitte konstanti.
    Public Property Confirmed As Boolean
End Class

Public NotInheritable Class CutPartFile
    Public Property Path As String
    Public Property Outer As Integer
    Public Property Holes As Integer
    Public Property WidthMm As Double
    Public Property HeightMm As Double
    Public Property AreaMm2 As Double
    Public Property Lines As Integer
    Public Property Arcs As Integer
    Public Property Circles As Integer
    ' Teegi rõnga lõigud, millele algobjekti ei leitud (kirjutati sirglõikudena) ja põhjused (SPLINE, ELLIPSE, GAP, UNKNOWN, SOURCE).
    Public Property ApproximatedEdges As Integer
    Public Property ApproximationKinds As IReadOnlyList(Of String) = Array.Empty(Of String)()
    Public Property BendLines As Integer
    Public Property AnnotationEntities As Integer
    ' Valitud vaate sees lõikekihil olevad lahtised jooned ja valimata kontuurid: välja jäetud (kiht ei ütle, kas painutus või märgistus).
    Public Property UnclassifiedEntities As Integer
    ' Joonisühikutes: väljundi (0,0) vastab algjoonise sellele punktile.
    Public Property SourceOrigin As Vector2
    Public Property Sha256 As String
End Class

Public NotInheritable Class CutPartExport
    Private Sub New()
    End Sub

    ''' <summary>Väljundfailide nimed: üks detail → "&lt;tüvi&gt;_detail.dxf", mitu → "&lt;tüvi&gt;_detail_1.dxf" … (detailide järjekord: suurem pindala ees).</summary>
    Public Shared Function FileNames(stem As String, partCount As Integer) As List(Of String)
        If partCount <= 1 Then Return New List(Of String) From {stem & "_detail.dxf"}
        Return Enumerable.Range(1, partCount).Select(Function(k) stem & "_detail_" & k.ToString(Globalization.CultureInfo.InvariantCulture) & ".dxf").ToList()
    End Function

    ''' <summary>Rõngad detailideks nagu Calculaatori DrawingContours.MakeParts: pindala järgi kahanevalt, vanem = viimane suurem rõngas,
    ''' mille sees on rõnga esimene tipp; paarisarvulisel sügavusel välisäär, paaritul auk.</summary>
    Public Shared Function GroupParts(rings As IReadOnlyList(Of IReadOnlyList(Of Vector2))) As List(Of (Outer As Integer, Holes As List(Of Integer)))
        Dim order = Enumerable.Range(0, rings.Count).Where(Function(i) rings(i).Count >= 3).OrderByDescending(Function(i) Math.Abs(PolygonArea(rings(i)))).ToList()
        Dim parent = order.ToDictionary(Function(i) i, Function(i) -1)
        Dim depth As New Dictionary(Of Integer, Integer)
        For k = 0 To order.Count - 1
            For j = 0 To k - 1
                If Inside(rings(order(j)), rings(order(k))(0)) Then parent(order(k)) = order(j)
            Next
            depth(order(k)) = If(parent(order(k)) < 0, 0, depth(parent(order(k))) + 1)
        Next
        Return order.Where(Function(i) depth(i) Mod 2 = 0).Select(Function(i) (i, order.Where(Function(h) parent(h) = i).ToList())).ToList()
    End Function

    ''' <summary>Kirjutab detailid. Vea korral kustutatakse selle päringu juba kirjutatud failid ja erind antakse edasi.
    ''' Kinnitamata päringut ei ekspordita (kavand §11.2): InvalidOperationException enne mis tahes faili või kausta loomist.</summary>
    Public Shared Function Export(request As CutPartRequest) As List(Of CutPartFile)
        If request Is Nothing Then Throw New ArgumentNullException(NameOf(request))
        If Not request.Confirmed Then Throw New InvalidOperationException("Kinnitamata lõikedetaili ei ekspordita: kinnita rida enne salvestamist.")
        If Not (request.Scale > 0) OrElse Not Double.IsFinite(request.Scale) Then Throw New ArgumentException("Mõõtkava peab olema positiivne arv.")
        Dim parts = GroupParts(request.Rings)
        If parts.Count = 0 Then Throw New InvalidDataException("Valitud kontuure ei ole.")
        If request.Targets Is Nothing OrElse request.Targets.Count <> parts.Count Then Throw New ArgumentException("Väljundfailide arv peab olema detailide arv (" & parts.Count.ToString(Globalization.CultureInfo.InvariantCulture) & ").")
        For Each target In request.Targets
            If File.Exists(target) OrElse File.Exists(PartSidecar.PathFor(target)) Then Throw New IOException("Fail on juba olemas: " & target & ". Vali uus kaust.")
        Next
        Dim source = CutPartSource.Load(request.SourcePath)
        Dim map = ExactContours.Map(source.Document, request.Rings)
        Dim items = map.Items
        Dim written As New List(Of String), result As New List(Of CutPartFile)
        Try
            For k = 0 To parts.Count - 1
                Dim part = parts(k)
                Dim indices = {part.Outer}.Concat(part.Holes).ToList()
                Dim name = Path.GetFileNameWithoutExtension(request.SourcePath) & If(parts.Count > 1, "_" & (k + 1).ToString(Globalization.CultureInfo.InvariantCulture), "")
                Dim partFile = WritePart(request, source, map, items, part.Outer, indices, request.Targets(k), written)
                ' Andmefail: CreateNew (poolik kustutab Write ise); alles pärast õnnestumist meie failide hulka.
                PartSidecar.Write(partFile.Path, SidecarData(request, source, partFile, name))
                written.Add(PartSidecar.PathFor(partFile.Path))
                result.Add(partFile)
            Next
        Catch
            For Each writtenPath In written
                Try
                    File.Delete(writtenPath)
                Catch ex As IOException
                Catch ex As UnauthorizedAccessException
                End Try
            Next
            Throw
        End Try
        Return result
    End Function

    Private Shared Function WritePart(request As CutPartRequest, source As CutPartSource, map As ExactContourMap, items As IReadOnlyList(Of SourceItem), outer As Integer, indices As List(Of Integer), target As String, written As List(Of String)) As CutPartFile
        Dim s = request.Scale
        Dim points = indices.SelectMany(Function(i) request.Rings(i)).ToList()
        Dim origin As New Vector2(points.Min(Function(p) p.X), points.Min(Function(p) p.Y))
        Dim at = Function(p As Vector2) New Vector2((p.X - origin.X) * s, (p.Y - origin.Y) * s)
        Dim document As New DxfDocument(Header.DxfVersion.AutoCad2000)
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim cut As New Layer(CutPartLayers.CutLayer)
        Dim info As New CutPartFile With {.Path = target, .Outer = 1, .Holes = indices.Count - 1, .SourceOrigin = origin}
        Dim area = 0.0
        For Each index In indices
            Dim contour = map.Contours(index)
            If contour.IsCircle Then
                Dim piece = contour.Pieces(0)
                document.Entities.Add(New Circle(New Vector3((piece.Center.X - origin.X) * s, (piece.Center.Y - origin.Y) * s, 0), piece.Radius * s) With {.Layer = cut})
                info.Circles += 1
            Else
                Dim vertices = contour.Pieces.Select(Function(piece) New Polyline2DVertex(at(piece.Start), piece.Bulge)).ToList()
                document.Entities.Add(New Polyline2D(vertices, True) With {.Layer = cut})
                info.Lines += contour.Pieces.Where(Function(piece) piece.Kind = ContourPieceKind.Line).Count()
                info.Arcs += contour.Pieces.Where(Function(piece) piece.Kind = ContourPieceKind.Arc).Count()
            End If
            info.ApproximatedEdges += contour.ApproximatedEdges
            area += If(index = outer, 1, -1) * Math.Abs(contour.SignedArea) * s * s
        Next
        info.ApproximationKinds = indices.SelectMany(Function(i) map.Contours(i).ApproximationKinds).Distinct(StringComparer.Ordinal).OrderBy(Function(k) k, StringComparer.Ordinal).ToList()
        info.AreaMm2 = area
        info.WidthMm = (points.Max(Function(p) p.X) - origin.X) * s
        info.HeightMm = (points.Max(Function(p) p.Y) - origin.Y) * s
        AddMarkings(document, request.Rings(outer), request.Rings, items, map, origin, s, info)
        Dim bytes As Byte()
        Using buffer As New MemoryStream()
            If Not document.Save(buffer, False) Then Throw New IOException("DXF-i koostamine ebaõnnestus: " & target)
            bytes = Drawing.NormalizeRasterOwner(buffer.ToArray())
        End Using
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target)))
        Using stream As New FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
            written.Add(target)
            stream.Write(bytes, 0, bytes.Length)
            stream.Position = 0
            Dim reopened = DxfDocument.Load(stream)
            If reopened Is Nothing Then Throw New InvalidDataException("Loodud DXF-i ei saanud uuesti avada: " & target)
            reopened.Entities.ActiveLayout = "Model"
            Dim entities = reopened.Entities.All.ToList()
            Dim cutCount = entities.Where(Function(e) e.Layer.Name = CutPartLayers.CutLayer).Count()
            If reopened.DrawingVariables.InsUnits <> Units.DrawingUnits.Millimeters OrElse cutCount <> indices.Count OrElse
               entities.Where(Function(e) e.Layer.Name = CutPartLayers.BendLayer).Count() <> info.BendLines OrElse
               entities.Where(Function(e) e.Layer.Name = CutPartLayers.AnnotationLayer).Count() <> info.AnnotationEntities Then
                Throw New InvalidDataException("Loodud DXF-i taasavamise kontroll ebaõnnestus: " & target)
            End If
        End Using
        info.Sha256 = Convert.ToHexString(Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()
        Return info
    End Function

    ' Andmefail (docs/cut-part.md §4): režiim "part", kogus ja paksus teadmata (null), mõõtkava päritoluga, operaatori kinnitus (päringust).
    Private Shared Function SidecarData(request As CutPartRequest, source As CutPartSource, file As CutPartFile, name As String) As Dictionary(Of String, Object)
        Dim approximation As Object = Nothing
        If file.ApproximatedEdges > 0 Then
            approximation = New Dictionary(Of String, Object) From {{"edges", file.ApproximatedEdges}, {"kinds", file.ApproximationKinds}, {"chord_tolerance_mm", PartSidecar.Round(ExactContours.LibraryChordTolerance * request.Scale)}}
        End If
        Return New Dictionary(Of String, Object) From {
            {"schema_version", PartSidecar.SchemaVersion},
            {"tool", PartSidecar.Tool("part")},
            {"source", PartSidecar.Source(source.Path, source.Sha256, source.Format)},
            {"output", PartSidecar.Output(file.Path, file.Sha256, 4)},
            {"part", New Dictionary(Of String, Object) From {{"name", name}, {"quantity", PartSidecar.Valued(Nothing, Nothing)}, {"thickness_mm", PartSidecar.Valued(Nothing, Nothing)}, {"material", Nothing}}},
            {"scale", New Dictionary(Of String, Object) From {{"state", request.ScaleState}, {"factor", PartSidecar.Round(request.Scale)}, {"factor_origin", request.ScaleOrigin}, {"evidence_count", request.ScaleEvidence}, {"operator_override", request.ScaleEntered}}},
            {"geometry", New Dictionary(Of String, Object) From {
                {"outer", file.Outer}, {"holes", file.Holes},
                {"bbox_mm", {PartSidecar.Round(file.WidthMm), PartSidecar.Round(file.HeightMm)}},
                {"area_mm2", PartSidecar.Round(file.AreaMm2)}, {"entities", file.Outer + file.Holes + file.BendLines + file.AnnotationEntities},
                {"segments", New Dictionary(Of String, Object) From {{"lines", file.Lines}, {"arcs", file.Arcs}, {"circles", file.Circles}, {"approximated", file.ApproximatedEdges}}},
                {"bend_lines", file.BendLines}, {"annotation_entities", file.AnnotationEntities},
                {"approximation", approximation},
                {"source_origin", {PartSidecar.Round(file.SourceOrigin.X), PartSidecar.Round(file.SourceOrigin.Y)}}}},
            {"removed", New Dictionary(Of String, Object) From {{"sheet_frame", request.SheetFrame}, {"title_blocks", request.TitleBlocks}, {"other_views", request.OtherViews}, {"unclassified_entities", file.UnclassifiedEntities}, {"label_text", Nothing}}},
            {"operator", New Dictionary(Of String, Object) From {{"confirmed", request.Confirmed},{"view_chosen", request.ViewChosen}, {"scale_entered", request.ScaleEntered}, {"contour_chosen_manually", Nothing}}}}
    End Function

    ' Valitud vaate (välisäär) sees olevad lõikesse mitte kuuluvad objektid kihi rolli järgi: BEND, ANNOTATION või välja (loendatakse).
    ' Lõikes on ka objekt, mille kõik punktid on mõne valitud rõnga peal (ka teise detaili oma): lähendatud kontuuri algobjekt (SPLINE,
    ' mitteringikujuline ELLIPSE, silutud polüjoon, vasteta lõik), mida ExactContours UsedItems-iga ei seo. See ei ole välja jäetud ega
    ' painutus- või märgistusjoon (muidu läheks see lõikejoone peale kihile BEND või ANNOTATION).
    Private Shared Sub AddMarkings(document As DxfDocument, outer As IReadOnlyList(Of Vector2), rings As IReadOnlyList(Of IReadOnlyList(Of Vector2)), items As IReadOnlyList(Of SourceItem), map As ExactContourMap, origin As Vector2, s As Double, info As CutPartFile)
        Dim bend As Layer = Nothing, annotation As Layer = Nothing
        Dim matrix As New Matrix3(s, 0, 0, 0, s, 0, 0, 0, s)
        Dim shift As New Vector3(-origin.X * s, -origin.Y * s, 0)
        For Each item In items
            If map.UsedItems.Contains(item) Then Continue For
            Dim samples = SamplePoints(item.Entity)
            If samples Is Nothing OrElse samples.Count = 0 OrElse Not samples.All(Function(p) InsideOrOn(outer, p)) Then Continue For
            Dim role = CutPartLayers.Role(item.Layer)
            If role = CutPartRole.Excluded Then Continue For
            If rings.Any(Function(candidate) samples.All(Function(p) OnRing(candidate, p))) Then Continue For
            If role = CutPartRole.Cut Then
                info.UnclassifiedEntities += 1
                Continue For
            End If
            Dim copy = DirectCast(item.Entity.Clone(), EntityObject)
            copy.XData.Clear()
            copy.Color = AciColor.ByLayer
            copy.Linetype = Linetype.ByLayer
            copy.Lineweight = Lineweight.ByLayer
            copy.TransformBy(matrix, shift)
            If role = CutPartRole.Bend Then
                If bend Is Nothing Then bend = New Layer(CutPartLayers.BendLayer) With {.Color = AciColor.Yellow}
                copy.Layer = bend
                info.BendLines += 1
            Else
                If annotation Is Nothing Then annotation = New Layer(CutPartLayers.AnnotationLayer) With {.Color = AciColor.Green}
                copy.Layer = annotation
                info.AnnotationEntities += 1
            End If
            document.Entities.Add(copy)
        Next
    End Sub

    ' Objekti punktid valitud vaate kontrolliks (ainult geomeetria; tekst, mõõdud, viirutus jms tagastavad Nothing).
    Private Shared Function SamplePoints(entity As EntityObject) As List(Of Vector2)
        Select Case True
            Case TypeOf entity Is Line
                Dim line = DirectCast(entity, Line)
                Dim a As New Vector2(line.StartPoint.X, line.StartPoint.Y), b As New Vector2(line.EndPoint.X, line.EndPoint.Y)
                Return New List(Of Vector2) From {a, b, (a + b) * 0.5}
            Case TypeOf entity Is Arc
                Dim arc = DirectCast(entity, Arc)
                Dim sign = SourceGeometry.OcsSign(arc.Normal)
                If sign = 0 Then Return Nothing
                Dim sweep = ((arc.EndAngle - arc.StartAngle) Mod 360 + 360) Mod 360
                Return Enumerable.Range(0, 5).Select(Function(i) CirclePoint(arc.Center, arc.Radius, (arc.StartAngle + sweep * i / 4) * Math.PI / 180, sign)).ToList()
            Case TypeOf entity Is Circle
                Dim circle = DirectCast(entity, Circle)
                If SourceGeometry.OcsSign(circle.Normal) = 0 Then Return Nothing
                Return Enumerable.Range(0, 4).Select(Function(i) CirclePoint(circle.Center, circle.Radius, i * Math.PI / 2, 1)).ToList()
            Case TypeOf entity Is Polyline2D
                Dim poly = DirectCast(entity, Polyline2D)
                Dim sign = SourceGeometry.OcsSign(poly.Normal)
                If sign = 0 Then Return Nothing
                Return poly.PolygonalVertexes(8).Select(Function(v) New Vector2(sign * v.X, v.Y)).ToList()
            Case TypeOf entity Is Polyline3D
                Return DirectCast(entity, Polyline3D).Vertexes.Select(Function(v) New Vector2(v.X, v.Y)).ToList()
            Case TypeOf entity Is Spline
                Return DirectCast(entity, Spline).PolygonalVertexes(32).Select(Function(v) New Vector2(v.X, v.Y)).ToList()
            Case TypeOf entity Is Ellipse
                Dim poly = DirectCast(entity, Ellipse).ToPolyline2D(32)
                Dim sign = SourceGeometry.OcsSign(poly.Normal)
                If sign = 0 Then Return Nothing
                Return poly.Vertexes.Select(Function(v) New Vector2(sign * v.Position.X, v.Position.Y)).ToList()
            Case Else
                Return Nothing
        End Select
    End Function

    Private Shared Function CirclePoint(center As Vector3, radius As Double, angle As Double, sign As Integer) As Vector2
        Return New Vector2(center.X + sign * radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle))
    End Function

    Private Shared Function PolygonArea(ring As IReadOnlyList(Of Vector2)) As Double
        Dim area = 0.0
        For i = 0 To ring.Count - 1
            Dim a = ring(i), b = ring((i + 1) Mod ring.Count)
            area += a.X * b.Y - b.X * a.Y
        Next
        Return area / 2
    End Function

    Private Shared Function Inside(ring As IReadOnlyList(Of Vector2), p As Vector2) As Boolean
        Dim result = False
        Dim j = ring.Count - 1
        For i = 0 To ring.Count - 1
            If (ring(i).Y > p.Y) <> (ring(j).Y > p.Y) AndAlso p.X < (ring(j).X - ring(i).X) * (p.Y - ring(i).Y) / (ring(j).Y - ring(i).Y) + ring(i).X Then result = Not result
            j = i
        Next
        Return result
    End Function

    ' Sees või kontuuril (kuni ExactContours.Tolerance): painutusjoone otsad on välisäärel.
    Private Shared Function InsideOrOn(ring As IReadOnlyList(Of Vector2), p As Vector2) As Boolean
        Return Inside(ring, p) OrElse OnRing(ring, p)
    End Function

    ' Rõnga peal: lähima lõiguni kuni ExactContours.Tolerance + teegi kõõluviga (kõvera punkt on teegi kõõlust nii kaugel).
    Private Shared Function OnRing(ring As IReadOnlyList(Of Vector2), p As Vector2) As Boolean
        For i = 0 To ring.Count - 1
            Dim a = ring(i), b = ring((i + 1) Mod ring.Count)
            Dim dx = b.X - a.X, dy = b.Y - a.Y, length2 = dx * dx + dy * dy
            Dim t = If(length2 < 1.0E-24, 0, Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2)))
            If Vector2.Distance(p, New Vector2(a.X + t * dx, a.Y + t * dy)) <= ExactContours.Tolerance + ExactContours.LibraryChordTolerance Then Return True
        Next
        Return False
    End Function
End Class
