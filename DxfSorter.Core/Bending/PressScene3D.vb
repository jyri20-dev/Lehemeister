Imports System.Globalization

Namespace Bending

    ' Simulatsioonikaadri 3D-stseen (pink, tööriistad, detail, karbi seinad, kokkupuutepunkt) ilma joonistamiseta.
    ' Teljestik: X = paindejoonest tagapiirde poole (+) / operaatori poole (−), Y = üles matriitsi pinnast, Z = paindejoone suund.
    ' Pööramine, valgustus ja värvid on rakenduse PressScene-is; siin on ainult geomeetria ja mis millega põrkab.
    Public Enum SceneKind
        Frame
        Table
        Ram
        DieAdapter
        Die
        Punch
        Part
        CrossWall
        BackGauge
        Contact
    End Enum

    Public Class SceneFace
        Public Property Points As Vec3()
        Public Property Kind As SceneKind
        ' Takistav element (punaseks).
        Public Property Hazard As Boolean
        ' 1.41.0: detaili pool (1 = pealt, -1 = alt, 0 = lõigatud serv), samad värvid mis 3D-detailil (MeshRaster).
        Public Property Side As Integer
    End Class

    ''' <summary>1.41.0: mida simulatsiooni pildil näidatakse. Kokkupõrke kontrolli see ei muuda: takistav element on alati näha.</summary>
    Public Class SceneOptions
        Public Property Press As Boolean = True
        Public Property Tools As Boolean = True
        Public Property Gauge As Boolean = True
        Public Property Guides As Boolean = True
        Public Property SolidPress As Boolean
        ' Tempel ja matriits läbipaistvad: detail on alati näha.
        Public Property ClearTools As Boolean = True

        Public Function Shows(face As SceneFace) As Boolean
            If face.Hazard Then Return True
            Select Case face.Kind
                Case SceneKind.Frame, SceneKind.Table, SceneKind.Ram : Return Press
                Case SceneKind.Punch, SceneKind.Die, SceneKind.DieAdapter : Return Tools
                Case SceneKind.BackGauge : Return Gauge
                Case Else : Return True
            End Select
        End Function

        Public Function Copy() As SceneOptions
            Return DirectCast(MemberwiseClone(), SceneOptions)
        End Function

        Public Function Same(other As SceneOptions) As Boolean
            Return other IsNot Nothing AndAlso other.Press = Press AndAlso other.Tools = Tools AndAlso other.Gauge = Gauge AndAlso other.Guides = Guides AndAlso other.SolidPress = SolidPress AndAlso other.ClearTools = ClearTools
        End Function
    End Class

    Public Class SceneLabel
        Public Property Position As Vec3
        Public Property Text As String = ""
        Public Property Hazard As Boolean
    End Class

    Public Class PressSceneModel
        Public ReadOnly Property Faces As New List(Of SceneFace)
        Public ReadOnly Property Labels As New List(Of SceneLabel)
        ' Kokkupuutepunkt 3D-s (Nothing = kokkupõrget ei ole).
        Public Property Contact As Vec3?
        Public Property ContactText As String = ""

        ' Stseeni keskpunkt ja raadius (pööramise kese, mahutamine).
        Public Function Bounds(ByRef centre As Vec3) As Double
            If Faces.Count = 0 Then
                centre = New Vec3(0, 0, 0)
                Return 1
            End If
            Dim all = Faces.SelectMany(Function(face) face.Points).ToArray()
            Dim minX = all.Min(Function(p) p.X), maxX = all.Max(Function(p) p.X)
            Dim minY = all.Min(Function(p) p.Y), maxY = all.Max(Function(p) p.Y)
            Dim minZ = all.Min(Function(p) p.Z), maxZ = all.Max(Function(p) p.Z)
            centre = New Vec3((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2)
            Return Math.Max(1, Math.Sqrt((maxX - minX) ^ 2 + (maxY - minY) ^ 2 + (maxZ - minZ) ^ 2) / 2)
        End Function
    End Class

    Public Module PressScene3D
        ' Mitme stseeni ühine ümbris (kõigi stseenide erinevad punktid ühe tahuna): PressSceneRaster.Render kasutab seda mõõtkava ja
        ' keskpunkti jaoks, et pilt esitamise ajal ei hüppaks ega muudaks suurust, kui detaili ääred tõusevad (1.13.31).
        ' Punktid, mitte kast: pööratud kasti nurgad jätaksid pildi asjatult väikeseks.
        Public Function SceneEnvelope(models As IEnumerable(Of PressSceneModel)) As PressSceneModel
            Dim envelope As New PressSceneModel
            If models Is Nothing Then Return envelope
            Dim seen As New HashSet(Of (Double, Double, Double))
            Dim points As New List(Of Vec3)
            For Each model In models
                If model Is Nothing Then Continue For
                For Each face In model.Faces
                    For Each p In face.Points
                        If seen.Add((Math.Round(p.X, 2), Math.Round(p.Y, 2), Math.Round(p.Z, 2))) Then points.Add(p)
                    Next
                Next
            Next
            If points.Count > 0 Then envelope.Faces.Add(New SceneFace With {.Kind = SceneKind.Frame, .Points = points.ToArray()})
            Return envelope
        End Function

        ''' <summary>1.41.0: stseen ilma peidetud osadeta (takistav osa jääb alati alles). Kui midagi ei ole peidetud, siis sama stseen.</summary>
        Public Function Visible(model As PressSceneModel, options As SceneOptions) As PressSceneModel
            If model Is Nothing OrElse options Is Nothing OrElse model.Faces.All(Function(face) options.Shows(face)) Then Return model
            Dim shown As New PressSceneModel With {.Contact = model.Contact, .ContactText = model.ContactText}
            shown.Faces.AddRange(model.Faces.Where(Function(face) options.Shows(face)))
            shown.Labels.AddRange(model.Labels)
            Return shown
        End Function

        ' overview = kogu pink (külgraamid, kogu tala pikkus); muidu tööala detaili ümber.
        Public Function Build(frame As SimulationFrame, span As Double, machineLength As Double, punch As ToolSpan, die As ToolSpan,
                              overview As Boolean, Optional punchName As String = "", Optional dieName As String = "",
                              Optional outline As PartOutline = Nothing) As PressSceneModel
            Dim scene As New PressSceneModel
            If frame Is Nothing OrElse frame.Part Is Nothing OrElse frame.Part.Length < 3 OrElse span <= 0 Then Return scene
            ' Tegelik kontuur (kui on): pink peab olema vähemalt detaili laiune.
            Dim real = outline?.Faces(frame)
            Dim partSpan = If(real Is Nothing, span, Math.Max(span, 2 * outline.HalfWidth(frame.BendIndex)))
            Dim bodySpan = If(overview, Math.Max(partSpan, machineLength), partSpan + Math.Clamp(span * 0.3, 70, 260))
            Dim hit = Function(element As SimElement) frame.Collision AndAlso frame.CollisionElement = element
            If overview AndAlso frame.Ram IsNot Nothing AndAlso frame.Table IsNot Nothing Then
                Dim nearX = frame.Ram.Max(Function(p) p.X), rearX = nearX + 260
                Dim top = frame.Ram.Max(Function(p) p.Y), bottom = frame.Table.Min(Function(p) p.Y)
                Dim openingTop = frame.Ram.Min(Function(p) p.Y), openingBottom = frame.Table.Max(Function(p) p.Y)
                Dim upright As SimPoint() = {New SimPoint(nearX, top), New SimPoint(rearX, top), New SimPoint(rearX, bottom),
                    New SimPoint(nearX, bottom), New SimPoint(nearX, openingBottom), New SimPoint(nearX + 90, openingBottom),
                    New SimPoint(nearX + 90, openingTop), New SimPoint(nearX, openingTop)}
                For Each endSign In {-1, 1}
                    Dim z = bodySpan * endSign * 0.47
                    AddSolid(scene, upright, z - 22, z + 22, SceneKind.Frame, False)
                Next
            End If
            ' Matriitsi vaheosa ja laud on kokkupõrkel sama element; kokkupuute koht ütleb, kumb takistab.
            Dim adapterHit = AdapterStruck(frame)
            Dim table = frame.Table, ram = frame.Ram
            If Not overview Then
                Dim high = Math.Max(frame.Part.Max(Function(p) p.Y) + 35, frame.Punch.Max(Function(p) p.Y) + 55)
                For Each wall In frame.CrossWalls
                    high = Math.Max(high, wall.Shape.Max(Function(p) p.Y) + 25)
                Next
                Dim low = Math.Min(frame.Part.Min(Function(p) p.Y) - 35, table.Max(Function(p) p.Y) - 60)
                table = ClipAtY(table, low, keepAbove:=True)
                ram = ClipAtY(ram, high, keepAbove:=False)
            End If
            AddSolid(scene, table, -bodySpan / 2, bodySpan / 2, SceneKind.Table, hit(SimElement.Table) AndAlso Not adapterHit)
            AddSolid(scene, ram, -bodySpan / 2, bodySpan / 2, SceneKind.Ram, hit(SimElement.Ram))
            AddTool(scene, frame.Die, die, span, bodySpan, overview, SceneKind.Die, hit(SimElement.Die) OrElse die?.Problem IsNot Nothing)
            AddTool(scene, frame.DieAdapter, die, span, bodySpan, overview, SceneKind.DieAdapter, adapterHit)
            AddTool(scene, frame.Punch, punch, span, bodySpan, overview, SceneKind.Punch, hit(SimElement.Punch) OrElse punch?.Problem IsNot Nothing)
            ' Detail jääb oma värvi; punaseks läheb takistav element ja kokkupuute koht (allpool).
            If real Is Nothing Then
                AddSolid(scene, frame.Part, -span / 2, span / 2, SceneKind.Part, False)
                MarkPartSides(scene, frame.Part)
            Else
                ' PartOutline.Faces: iga kolmnurga kohta alumine ja pealmine tahk vaheldumisi, siis servad.
                Dim skins = 2 * outline.TriangleCount
                scene.Faces.AddRange(real.Select(Function(points, index) New SceneFace With {.Points = points, .Kind = SceneKind.Part,
                                                     .Side = If(index >= skins, 0, If(index Mod 2 = 0, -1, 1))}))
            End If
            Dim wallThickness = If(frame.Thickness > 0, frame.Thickness, 2)
            For Each wall In frame.CrossWalls
                If wall.Shape Is Nothing Then Continue For
                Dim inner = wall.Side * span / 2, outer = wall.Side * (span / 2 + If(wall.Thickness > 0, wall.Thickness, wallThickness))
                AddSolid(scene, wall.Shape, Math.Min(inner, outer), Math.Max(inner, outer), SceneKind.CrossWall, wall.Colliding)
                Dim top = wall.Shape.OrderByDescending(Function(p) p.Y).First()
                scene.Labels.Add(New SceneLabel With {.Position = New Vec3(top.X, top.Y, outer), .Text = wall.Name & " " & Fmt(wall.Height) & " mm", .Hazard = wall.Colliding})
            Next
            If frame.BackGauge IsNot Nothing AndAlso frame.FailureKind <> SimFailureKind.GaugeOutOfRange Then
                For Each endSign In {-1, 1}
                    Dim pos = span * endSign * 0.31
                    AddSolid(scene, frame.BackGauge, pos - 8, pos + 8, SceneKind.BackGauge, False)
                Next
                Dim finger = frame.BackGauge.OrderByDescending(Function(p) p.Y).First()
                scene.Labels.Add(New SceneLabel With {.Position = New Vec3(finger.X, finger.Y, span * 0.31), .Text = "Tagapiire " & Fmt(frame.GaugeDistance) & " mm"})
            End If
            Dim punchTop = frame.Punch.OrderByDescending(Function(p) p.Y).ThenBy(Function(p) Math.Abs(p.X)).First()
            Dim punchSide = frame.Punch.OrderBy(Function(p) p.X).First()
            scene.Labels.Add(New SceneLabel With {.Position = New Vec3(punchSide.X, (punchTop.Y + punchSide.Y) / 2, -span / 2),
                .Text = "Tempel" & If(If(punchName, "").Length > 0, " " & punchName, ""), .Hazard = hit(SimElement.Punch)})
            Dim dieSide = frame.Die.OrderBy(Function(p) p.X).First()
            scene.Labels.Add(New SceneLabel With {.Position = New Vec3(dieSide.X, dieSide.Y, -span / 2),
                .Text = "Matriits" & If(If(dieName, "").Length > 0, " " & dieName, ""), .Hazard = hit(SimElement.Die)})
            If hit(SimElement.Ram) Then
                scene.Labels.Add(New SceneLabel With {.Position = New Vec3(ram.Min(Function(p) p.X), ram.Min(Function(p) p.Y), -span / 2), .Text = "Ülemine tala / kinnitus", .Hazard = True})
            End If
            If hit(SimElement.Table) AndAlso Not adapterHit Then
                scene.Labels.Add(New SceneLabel With {.Position = New Vec3(table.Min(Function(p) p.X), table.Max(Function(p) p.Y), -span / 2), .Text = "Laud", .Hazard = True})
            End If
            Dim front = frame.Part.Min(Function(p) p.X)
            scene.Labels.Add(New SceneLabel With {.Position = New Vec3(Math.Min(front, dieSide.X) - 40, 0, 0), .Text = "← operaator"})
            If frame.Collision AndAlso frame.ContactPoint.HasValue Then
                Dim c = frame.ContactPoint.Value
                Dim wall = frame.CrossWalls.FirstOrDefault(Function(w) w.Colliding)
                Dim z1 = -span / 2, z2 = span / 2
                If wall IsNot Nothing Then
                    ' Karbi sein: kokkupuude on seina kohal, mitte kogu pikkuses.
                    z1 = wall.Side * span / 2 - 6 : z2 = wall.Side * span / 2 + 6
                End If
                Dim mark = 3.0
                Dim square As SimPoint() = {New SimPoint(c.X - mark, c.Y - mark), New SimPoint(c.X + mark, c.Y - mark),
                    New SimPoint(c.X + mark, c.Y + mark), New SimPoint(c.X - mark, c.Y + mark)}
                AddSolid(scene, square, Math.Min(z1, z2), Math.Max(z1, z2), SceneKind.Contact, True)
                scene.Contact = New Vec3(c.X, c.Y, If(wall Is Nothing, -span / 2, wall.Side * span / 2))
                scene.ContactText = "Kokkupõrge " & Fmt(frame.Angle) & "°"
            End If
            Return scene
        End Function

        ''' <summary>Kas takistab matriitsi vaheosa, mitte laud (BendSimulation annab mõlemad elemendina Table).</summary>
        Public Function AdapterStruck(frame As SimulationFrame) As Boolean
            If frame Is Nothing OrElse Not frame.Collision OrElse frame.CollisionElement <> SimElement.Table OrElse Not frame.ContactPoint.HasValue Then Return False
            If frame.DieAdapter Is Nothing OrElse frame.DieAdapter.Length < 3 Then Return False
            Dim contact = frame.ContactPoint.Value
            Return frame.Table Is Nothing OrElse OutlineDistance(frame.DieAdapter, contact) < OutlineDistance(frame.Table, contact)
        End Function

        Private Function OutlineDistance(shape As SimPoint(), p As SimPoint) As Double
            Dim best = Double.MaxValue
            For i = 0 To shape.Length - 1
                Dim a = shape(i), b = shape((i + 1) Mod shape.Length)
                Dim dx = b.X - a.X, dy = b.Y - a.Y, size = dx * dx + dy * dy
                Dim along = If(size > 0, Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / size, 0, 1), 0)
                Dim ex = a.X + dx * along - p.X, ey = a.Y + dy * along - p.Y
                best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey))
            Next
            Return best
        End Function

        ' Ristlõike punktid on tehtud nii (BendSimulation.MakeFrame): pool A (painded "üles" on sellest eemale) edasi, siis pool B tagasi.
        Private Sub MarkPartSides(scene As PressSceneModel, part As SimPoint())
            Dim count = (part.Length - 1) \ 2
            If count < 2 OrElse part.Length <> 2 * count + 1 Then Return
            Dim place As New Dictionary(Of (Double, Double), Integer)
            For i = 0 To 2 * count - 1
                place((part(i).X, part(i).Y)) = i
            Next
            For Each face In scene.Faces
                If face.Kind <> SceneKind.Part OrElse face.Points.Length <> 4 OrElse face.Points(0).Z = face.Points(2).Z Then Continue For
                Dim first, second As Integer
                If Not place.TryGetValue((face.Points(0).X, face.Points(0).Y), first) OrElse Not place.TryGetValue((face.Points(2).X, face.Points(2).Y), second) Then Continue For
                face.Side = If(first < count AndAlso second < count, -1, If(first >= count AndAlso second >= count, 1, 0))
            Next
        End Sub

        Private Sub AddTool(scene As PressSceneModel, shape As SimPoint(), stock As ToolSpan, span As Double, bodySpan As Double, overview As Boolean,
                            kind As SceneKind, hazard As Boolean)
            Dim pieces = stock?.Pieces
            ' Info puudumisel joonistatakse ligikaudne tööriist, mille pikkus on sama kui paine.
            If pieces Is Nothing OrElse pieces.Length = 0 Then pieces = {If(stock?.Problem IsNot Nothing, stock.StockLength, span)}
            Dim z = -pieces.Sum() / 2
            Dim limit = If(overview, Double.PositiveInfinity, bodySpan / 2)
            For Each length In pieces
                Dim gap = Math.Min(0.35, length * 0.015)
                AddSolid(scene, shape, Math.Max(-limit, z + gap), Math.Min(limit, z + length - gap), kind, hazard)
                z += length
            Next
        End Sub

        Private Function ClipAtY(shape As SimPoint(), limit As Double, keepAbove As Boolean) As SimPoint()
            If shape Is Nothing Then Return Nothing
            Dim clipped As New List(Of SimPoint)
            For i = 0 To shape.Length - 1
                Dim a = shape(i), b = shape((i + 1) Mod shape.Length)
                Dim keepA = If(keepAbove, a.Y >= limit, a.Y <= limit), keepB = If(keepAbove, b.Y >= limit, b.Y <= limit)
                If keepA Then clipped.Add(a)
                If keepA <> keepB Then clipped.Add(New SimPoint(a.X + (b.X - a.X) * (limit - a.Y) / (b.Y - a.Y), limit))
            Next
            Return clipped.ToArray()
        End Function

        ' Ristlõike väljapressimine Z1…Z2: kaks otsatahku (mitte kumerad, joonistatakse täites) ja külgtahud.
        Private Sub AddSolid(scene As PressSceneModel, path As SimPoint(), z1 As Double, z2 As Double, kind As SceneKind, hazard As Boolean)
            If path Is Nothing OrElse path.Length < 3 OrElse z2 <= z1 Then Return
            Dim points = path.ToList()
            If points(0).X = points.Last().X AndAlso points(0).Y = points.Last().Y Then points.RemoveAt(points.Count - 1)
            If points.Count < 3 Then Return
            Dim near = points.Select(Function(p) New Vec3(p.X, p.Y, z1)).ToArray()
            Dim far = points.Select(Function(p) New Vec3(p.X, p.Y, z2)).ToArray()
            scene.Faces.Add(New SceneFace With {.Points = near, .Kind = kind, .Hazard = hazard})
            scene.Faces.Add(New SceneFace With {.Points = far, .Kind = kind, .Hazard = hazard})
            For i = 0 To points.Count - 1
                Dim j = (i + 1) Mod points.Count
                Dim dx = points(j).X - points(i).X, dy = points(j).Y - points(i).Y
                If dx * dx + dy * dy < 0.000001 Then Continue For
                scene.Faces.Add(New SceneFace With {.Points = {near(i), far(i), far(j), near(j)}, .Kind = kind, .Hazard = hazard})
            Next
        End Sub

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.#", CultureInfo.InvariantCulture).Replace("."c, ","c)
        End Function
    End Module
End Namespace
