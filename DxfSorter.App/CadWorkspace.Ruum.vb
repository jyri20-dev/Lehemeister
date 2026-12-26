Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Runtime.InteropServices
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0 (Jüri 25.12.2026: "3D osa pead korralikult üle vaatama, liigutused, funktsioonid jne; tee täpselt 1/1 nagu disainer"): 3D vaate
' pilt. CADability joonistas kehad musta värviga ja läikiva valgusega (heledad pinnad valgeks) ning 40 m pikkade abijoonte tõttu kadus
' sügavuse täpsus: ruudustik paistis detailist läbi. Siin joonistatakse 3D vaade ise: hele taust, ruudustik põrandal, matt valgus, kehad
' oma värvide ja tumedate servajoontega, hiire all olev pind kollane ja valitud pind oranž. Sama pinnatükkide loendiga leitakse ka, mis on
' hiire all. CADability enda joonistatud kiht kustutatakse enne; selle käskude eelvaated tulevad endiselt peale.
Partial Friend NotInheritable Class CadWorkspace

    Private NotInheritable Class Gl
        Private Sub New()
        End Sub
        Public Const Triangles As Integer = 4, Lines As Integer = 1, LineStrip As Integer = 3, Quads As Integer = 7
        Public Const DepthTest As Integer = &HB71, Lighting As Integer = &HB50, Light0 As Integer = &H4000, Blend As Integer = &HBE2, OffsetFill As Integer = &H8037, LineSmooth As Integer = &HB20
        Public Const ColorMaterial As Integer = &HB57, Normalize As Integer = &HBA1, CullFace As Integer = &HB44
        Public Const FrontAndBack As Integer = &H408, AmbientAndDiffuse As Integer = &H1602, Specular As Integer = &H1202, Ambient As Integer = &H1200, Diffuse As Integer = &H1201, Position As Integer = &H1203
        Public Const LightModelAmbient As Integer = &HB53, LightModelTwoSide As Integer = &HB52
        Public Const ModelView As Integer = &H1700, Projection As Integer = &H1701, DepthBuffer As Integer = &H100, Compile As Integer = &H1300
        Public Const Less As Integer = &H201, LessOrEqual As Integer = &H203
        <DllImport("opengl32.dll")> Public Shared Sub glBegin(mode As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glEnd()
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glVertex3d(x As Double, y As Double, z As Double)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glNormal3d(x As Double, y As Double, z As Double)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glColor4ub(r As Byte, g As Byte, b As Byte, a As Byte)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glEnable(what As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glDisable(what As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glLineWidth(width As Single)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glPolygonOffset(factor As Single, units As Single)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glBlendFunc(source As Integer, target As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glDepthMask(write As Byte)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glDepthFunc(rule As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glLightfv(light As Integer, what As Integer, values As Single())
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glLightModelfv(what As Integer, values As Single())
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glLightModeli(what As Integer, value As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glMaterialfv(face As Integer, what As Integer, values As Single())
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glColorMaterial(face As Integer, mode As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glMatrixMode(mode As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glPushMatrix()
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glPopMatrix()
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glLoadIdentity()
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glOrtho(left As Double, right As Double, bottom As Double, top As Double, near As Double, far As Double)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glClear(mask As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Function glGenLists(count As Integer) As Integer
        End Function
        <DllImport("opengl32.dll")> Public Shared Sub glNewList(id As Integer, mode As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glEndList()
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glCallList(id As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Sub glDeleteLists(id As Integer, count As Integer)
        End Sub
        <DllImport("opengl32.dll")> Public Shared Function glIsList(id As Integer) As Byte
        End Function

        Public Shared Sub Ink(colour As Color, Optional alpha As Integer = 255)
            glColor4ub(colour.R, colour.G, colour.B, CByte(alpha))
        End Sub
    End Class

    ''' <summary>Pinnatükk ekraanil ja tabamisel: lehtdetaili tükk (Patch) või üldise keha pind (Face).</summary>
    Friend NotInheritable Class ScenePiece
        Public Property Points As GeoPoint()
        Public Property Normals As GeoVector()
        Public Property Triangles As Integer()
        Public Property Colour As Color
        Public Property Patch As FoldedSheet.Patch
        ''' <summary>1.43.0: toru pinnatükk.</summary>
        Public Property Tube As TubePatch
        Public Property Face As Face
    End Class

    ''' <summary>Ühe mudeli objekti pilt: pinnatükid, servajooned ja valmis joonistusnimekirjad.</summary>
    Friend NotInheritable Class SceneBody
        Public ReadOnly Property Pieces As New List(Of ScenePiece)
        Public ReadOnly Property Lines As New List(Of (Points As GeoPoint(), Soft As Boolean, Edge As Edge))
        Public Property Box As BoundingBox
        Public Property FaceList As Integer
        Public Property LineList As Integer
    End Class

    Private ReadOnly sceneBodies As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, SceneBody)
    Private ReadOnly sceneTrash As New List(Of Integer)
    ' Hiire all ja valitud pinnatükid.
    Private sceneHover As ScenePiece
    Private ReadOnly scenePicked As New List(Of ScenePiece)
    ' Käsu eelvaade: tulemus läbipaistvalt; muutuv osa kollane.
    Private sceneGhost As SceneBody
    Private sceneGhostOf As IGeoObject

    ' ---------- pildi koostamine ----------

    Private Shared Function PatchColour(patch As FoldedSheet.Patch) As Color
        If patch.BendIndex >= 0 Then Return BendColour
        Return If(patch.Rim, RimColour, SkinColour)
    End Function

    Friend Shared Function SceneOfFold(folded As FoldedSheet) As SceneBody
        Dim result As New SceneBody
        Dim box = BoundingBox.Empty
        For Each patch In folded.Patches
            Dim piece As New ScenePiece With {.Patch = patch, .Colour = PatchColour(patch), .Points = patch.Points.Select(AddressOf Gp3).ToArray(), .Normals = patch.Normals.Select(AddressOf Gv3).ToArray(), .Triangles = patch.Triangles.ToArray()}
            For Each p In piece.Points
                box.MinMax(p)
            Next
            result.Pieces.Add(piece)
        Next
        For Each line In folded.Lines
            result.Lines.Add((line.Points.Select(AddressOf Gp3).ToArray(), line.Soft, Nothing))
        Next
        result.Box = box
        Return result
    End Function

    Private Function SceneOfFaces(item As IGeoObject, faces As IEnumerable(Of Face), edges As IEnumerable(Of Edge)) As SceneBody
        Dim result As New SceneBody
        Dim box = item.GetBoundingBox()
        Dim fine = Math.Max(0.02, box.Size / 3000)
        Dim plain = Color.Black
        For Each face In faces
            Dim points As GeoPoint() = Nothing, uv As GeoPoint2D() = Nothing, triples As Integer() = Nothing, extent As BoundingBox
            face.GetTriangulation(fine, points, uv, triples, extent)
            If points Is Nothing OrElse triples Is Nothing Then Continue For
            Dim surface = face.Surface
            Dim own = If(face.ColorDef, TryCast(item, CADability.Attribute.IColorDef)?.ColorDef)
            ' Värvita STEP-failis annab CADability kehale oma vaikimisi punase ("Standard"): see ei ole detaili värv.
            Dim shade = If(own Is Nothing OrElse own.Color.ToArgb() = plain.ToArgb() OrElse (own.Name = "Standard" AndAlso own.Color.ToArgb() = Color.Red.ToArgb()), PlainColour, own.Color)
            result.Pieces.Add(New ScenePiece With {.Face = face, .Colour = shade, .Points = points, .Normals = uv.Select(Function(p) surface.GetNormal(p)).ToArray(), .Triangles = triples})
        Next
        For Each edge In edges
            Dim curve = edge.Curve3D
            If curve Is Nothing Then Continue For
            Dim count = If(TypeOf curve Is Line, 1, 40)
            Dim soft = edge.SecondaryFace IsNot Nothing AndAlso edge.IsTangentialEdge()
            result.Lines.Add((Enumerable.Range(0, count + 1).Select(Function(k) curve.PointAt(k / count)).ToArray(), soft, edge))
        Next
        result.Box = box
        Return result
    End Function

    ''' <summary>Keha pilt; Nothing, kui objekt ei ole keha ega pind (joon, tekst: need joonistab CADability).</summary>
    Friend Function SceneOf(item As IGeoObject) As SceneBody
        Dim known As SceneBody = Nothing
        If sceneBodies.TryGetValue(item, known) Then Return known
        Try
            Dim sheet = SheetOf(item)
            If sheet IsNot Nothing Then
                known = SceneOfFold(sheet.Shown)
            ElseIf TubeOf(item) IsNot Nothing Then
                known = SceneOfTube(TubeOf(item).Tube, TubeOf(item).Mesh)
            ElseIf TypeOf item Is Solid Then
                Dim shells = DirectCast(item, Solid).Shells
                known = SceneOfFaces(item, shells.SelectMany(Function(shell) shell.Faces), shells.SelectMany(Function(shell) shell.Edges))
            ElseIf TypeOf item Is Shell Then
                known = SceneOfFaces(item, DirectCast(item, Shell).Faces, DirectCast(item, Shell).Edges)
            ElseIf TypeOf item Is Face Then
                known = SceneOfFaces(item, {DirectCast(item, Face)}, DirectCast(item, Face).AllEdges)
            Else
                Return Nothing
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 3D: keha pilt", ex.Message)
            Return Nothing
        End Try
        sceneBodies.Add(item, known)
        ' Nihutatud või muudetud keha pilt tehakse uuesti.
        AddHandler item.DidChangeEvent, AddressOf SceneItemChanged
        Return known
    End Function

    Private Sub SceneItemChanged(sender As IGeoObject, change As GeoObjectChange)
        If change IsNot Nothing AndAlso change.OnlyAttributeChanged Then Return
        DropScene(sender)
    End Sub

    Private Sub DropScene(item As IGeoObject)
        Dim known As SceneBody = Nothing
        If Not sceneBodies.TryGetValue(item, known) Then Return
        RemoveHandler item.DidChangeEvent, AddressOf SceneItemChanged
        If known.FaceList <> 0 Then sceneTrash.Add(known.FaceList)
        If known.LineList <> 0 Then sceneTrash.Add(known.LineList)
        sceneBodies.Remove(item)
    End Sub

    ' ---------- joonistamine ----------

    ' Kolmnurga suund pannakse normaali järgi: valgus loeb pinna poolt sellest.
    Private Shared Sub PaintPiece(piece As ScenePiece)
        Gl.glBegin(Gl.Triangles)
        For k = 0 To piece.Triangles.Length - 3 Step 3
            Dim a = piece.Triangles(k), b = piece.Triangles(k + 1), c = piece.Triangles(k + 2)
            If ((piece.Points(b) - piece.Points(a)) Xor (piece.Points(c) - piece.Points(a))) * piece.Normals(a) < 0 Then
                Dim keep = b
                b = c
                c = keep
            End If
            For Each corner In {a, b, c}
                Dim n = piece.Normals(corner), p = piece.Points(corner)
                Gl.glNormal3d(n.x, n.y, n.z)
                Gl.glVertex3d(p.x, p.y, p.z)
            Next
        Next
        Gl.glEnd()
    End Sub

    Private Shared Sub PaintPath(points As GeoPoint())
        Gl.glBegin(Gl.LineStrip)
        For Each p In points
            Gl.glVertex3d(p.x, p.y, p.z)
        Next
        Gl.glEnd()
    End Sub

    Private Shared Sub PaintFaces(body As SceneBody)
        If body.FaceList = 0 OrElse Gl.glIsList(body.FaceList) = 0 Then
            body.FaceList = Gl.glGenLists(1)
            Gl.glNewList(body.FaceList, Gl.Compile)
            For Each piece In body.Pieces
                Gl.Ink(piece.Colour)
                PaintPiece(piece)
            Next
            Gl.glEndList()
        End If
        Gl.glCallList(body.FaceList)
    End Sub

    Private Shared Sub PaintEdges(body As SceneBody)
        If body.LineList = 0 OrElse Gl.glIsList(body.LineList) = 0 Then
            body.LineList = Gl.glGenLists(1)
            Gl.glNewList(body.LineList, Gl.Compile)
            Gl.Ink(EdgeInk)
            For Each line In body.Lines.Where(Function(one) Not one.Soft)
                PaintPath(line.Points)
            Next
            Gl.glEndList()
        End If
        Gl.glCallList(body.LineList)
    End Sub

    ''' <summary>Matt valgus vaataja poolt: kõige heledam pind on oma värviga, kõrvale vaatav pind kuni 40 % tumedam.</summary>
    Private Shared Sub SoftLight(projection As Projection)
        Dim toward = projection.InverseProjection * New GeoVector(-0.25, 0.55, 1.0)
        If toward * projection.Direction > 0 Then toward = -toward
        Gl.glLightModeli(Gl.LightModelTwoSide, 1)
        Gl.glLightModelfv(Gl.LightModelAmbient, {0.0F, 0.0F, 0.0F, 1.0F})
        Gl.glLightfv(Gl.Light0, Gl.Position, {CSng(toward.x), CSng(toward.y), CSng(toward.z), 0.0F})
        Gl.glLightfv(Gl.Light0, Gl.Ambient, {0.7F, 0.7F, 0.7F, 1.0F})
        Gl.glLightfv(Gl.Light0, Gl.Diffuse, {0.33F, 0.33F, 0.33F, 1.0F})
        Gl.glLightfv(Gl.Light0, Gl.Specular, {0.0F, 0.0F, 0.0F, 1.0F})
        Gl.glMaterialfv(Gl.FrontAndBack, Gl.Specular, {0.0F, 0.0F, 0.0F, 1.0F})
        Gl.glColorMaterial(Gl.FrontAndBack, Gl.AmbientAndDiffuse)
        Gl.glEnable(Gl.ColorMaterial)
        Gl.glEnable(Gl.Normalize)
        Gl.glEnable(Gl.Light0)
    End Sub

    ''' <summary>Mudeli kehad ja jooned ilma abijoonteta.</summary>
    Private Function SceneItems() As List(Of IGeoObject)
        Dim result As New List(Of IGeoObject)
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return result
        Dim model = DrawingModel
        For index = 0 To model.Count - 1
            If Not IsAuxObject(model(index)) Then result.Add(model(index))
        Next
        Return result
    End Function

    ''' <summary>Detaili ulatus ruumis (tühjal mudelil ruudustiku keskosa).</summary>
    Private Function SceneBox() As BoundingBox
        Dim box = BoundingBox.Empty
        For Each item In SceneItems()
            Dim body = SceneOf(item)
            box.MinMax(If(body Is Nothing, item.GetBoundingBox(), body.Box))
        Next
        If sceneGhost IsNot Nothing Then box.MinMax(sceneGhost.Box)
        If box.IsEmpty Then
            box.MinMax(New GeoPoint(-100, -100, 0))
            box.MinMax(New GeoPoint(100, 100, 50))
        End If
        Return box
    End Function

    ' Taust: valge, all õrnalt hallikas – detaili servad jäävad igas nurgas selgelt näha.
    Private Shared Sub PaintSky()
        Gl.glMatrixMode(Gl.Projection) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glMatrixMode(Gl.ModelView) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glDisable(Gl.Lighting)
        Gl.glDisable(Gl.DepthTest)
        Gl.glBegin(Gl.Quads)
        Gl.Ink(Color.FromArgb(222, 230, 240)) : Gl.glVertex3d(-1, -1, 0) : Gl.glVertex3d(1, -1, 0)
        Gl.Ink(Color.FromArgb(252, 253, 255)) : Gl.glVertex3d(1, 1, 0) : Gl.glVertex3d(-1, 1, 0)
        Gl.glEnd()
        Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.Projection) : Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.ModelView)
    End Sub

    ' Ruudustik põrandal (Z = 0) detaili all, äärtes hajuv; X-telg punane, Y-telg roheline.
    Private Sub PaintFloor(box As BoundingBox)
        Dim span = Math.Max(box.Xmax - box.Xmin, box.Ymax - box.Ymin)
        Dim pace = 1.0, turn = 0
        While span / pace > 24
            pace *= If(turn Mod 2 = 0, 5.0, 2.0)
            turn += 1
        End While
        Dim cx = Math.Round((box.Xmin + box.Xmax) / 2 / pace) * pace, cy = Math.Round((box.Ymin + box.Ymax) / 2 / pace) * pace
        Dim reach = Math.Ceiling((span * 0.5 + 5 * pace) / pace) * pace
        Dim fade = Function(d As Double) Math.Max(0, Math.Min(1.0, (reach - Math.Abs(d)) / (4 * pace)))
        Gl.glEnable(Gl.Blend)
        Gl.glBlendFunc(&H302, &H303)
        Dim shade = Color.FromArgb(150, 166, 188)
        Dim stroke = Sub(x0 As Double, y0 As Double, x1 As Double, y1 As Double, ink As Color, strength As Double)
                         ' Joon kolmes osas: keskel täis, otstes hajub.
                         Dim soft = Math.Min(0.5, 4 * pace / (2 * reach))
                         Dim at = Function(f As Double) (X:=x0 + (x1 - x0) * f, Y:=y0 + (y1 - y0) * f)
                         Gl.glBegin(Gl.LineStrip)
                         For Each stop_ In {(F:=0.0, A:=0.0), (F:=soft, A:=1.0), (F:=1 - soft, A:=1.0), (F:=1.0, A:=0.0)}
                             Gl.Ink(ink, CInt(255 * strength * stop_.A))
                             Dim p = at(stop_.F)
                             Gl.glVertex3d(p.X, p.Y, 0)
                         Next
                         Gl.glEnd()
                     End Sub
        Gl.glLineWidth(1.0F)
        For k = CInt(-reach / pace) To CInt(reach / pace)
            Dim x = cx + k * pace, y = cy + k * pace
            Dim strong = Function(value As Double) If(Math.Abs(value / (5 * pace) - Math.Round(value / (5 * pace))) < 0.001, 0.55, 0.26)
            stroke(x, cy - reach, x, cy + reach, shade, strong(x) * fade(k * pace))
            stroke(cx - reach, y, cx + reach, y, shade, strong(y) * fade(k * pace))
        Next
        Gl.glLineWidth(CSng(1.4 * Math.Max(1.0, DeviceDpi / 96.0)))
        If Math.Abs(cy) < reach Then stroke(cx - reach, 0, cx + reach, 0, Color.FromArgb(214, 62, 62), 0.9)
        If Math.Abs(cx) < reach Then stroke(0, cy - reach, 0, cy + reach, Color.FromArgb(46, 150, 72), 0.9)
        Gl.glDisable(Gl.Blend)
    End Sub

    ''' <summary>Kogu 3D pilt. Kutsutakse CADability tausta joonistamise kohas (kehad on siis juba joonistatud ja kustutatakse).</summary>
    Private Sub PaintScene(paint As IPaintTo3D, view As ModelView)
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        paint.Clear(Color.White)
        PaintSky()
        Dim box = SceneBox()
        Dim room = box
        Dim margin = Math.Max(60, 1.2 * box.Size)
        room.MinMax(New GeoPoint(box.Xmin - margin, box.Ymin - margin, Math.Min(0, box.Zmin) - 0.2 * margin))
        room.MinMax(New GeoPoint(box.Xmax + margin, box.Ymax + margin, Math.Max(0, box.Zmax) + 0.2 * margin))
        paint.SetProjection(view.Projection, room)
        For Each old In sceneTrash
            If Gl.glIsList(old) <> 0 Then Gl.glDeleteLists(old, 1)
        Next
        sceneTrash.Clear()
        Gl.glDisable(Gl.Lighting)
        Gl.glEnable(Gl.LineSmooth)
        Gl.glDepthFunc(Gl.LessOrEqual)
        Gl.glEnable(Gl.DepthTest)
        Gl.glDepthMask(0)
        PaintFloor(box)
        Gl.glDepthMask(1)
        SoftLight(view.Projection)
        Dim items = SceneItems()
        Dim bodies = items.Where(Function(item) item IsNot sceneGhostOf OrElse sceneGhost Is Nothing).Select(Function(item) SceneOf(item)).Where(Function(body) body IsNot Nothing).ToList()
        If sceneGhost IsNot Nothing Then bodies.Add(sceneGhost)
        Gl.glEnable(Gl.Lighting)
        Gl.glEnable(Gl.OffsetFill)
        Gl.glPolygonOffset(1.0F, 1.0F)
        For Each body In bodies
            PaintFaces(body)
        Next
        ' Hiire all kollane, valitud oranž: sama pind natuke eespool.
        Gl.glPolygonOffset(0.5F, 0.5F)
        Dim present = Function(piece As ScenePiece) bodies.Any(Function(body) body.Pieces.Contains(piece))
        For Each piece In scenePicked.Where(present)
            Gl.Ink(PickedInk)
            PaintPiece(piece)
        Next
        If sceneHover IsNot Nothing AndAlso Not scenePicked.Contains(sceneHover) AndAlso present(sceneHover) Then
            Gl.Ink(HoverInk)
            For Each piece In Siblings(sceneHover)
                PaintPiece(piece)
            Next
        End If
        Gl.glDisable(Gl.OffsetFill)
        Gl.glDisable(Gl.Lighting)
        Gl.glLineWidth(CSng(1.3 * ratio))
        For Each body In bodies
            PaintEdges(body)
        Next
        Gl.glLineWidth(CSng(1.0 * ratio))
        Gl.Ink(Color.FromArgb(150, 120, 176))
        For Each body In bodies
            For Each line In body.Lines.Where(Function(one) one.Soft)
                PaintPath(line.Points)
            Next
        Next
        ' Lahti laotatud detailil on paindejooned: roheline üles, sinine alla (nagu 2D joonisel), mõlemal pool lehte.
        Gl.glLineWidth(CSng(2.0 * ratio))
        For Each item In items.Where(Function(one) one IsNot sceneGhostOf OrElse sceneGhost Is Nothing)
            Dim sheet = SheetOf(item)
            If sheet?.Spread Is Nothing OrElse sheet.Folds Is Nothing Then Continue For
            Dim flat = SceneOf(item).Box
            For Each fold In sheet.Folds
                Gl.Ink(If(fold.Up, Color.FromArgb(0, 130, 50), Color.FromArgb(20, 90, 200)))
                For Each z In {flat.Zmin - 0.02, flat.Zmax + 0.02}
                    PaintPath({New GeoPoint(fold.X1, fold.Y1, z), New GeoPoint(fold.X2, fold.Y2, z)})
                Next
            Next
        Next
        Gl.glLineWidth(1.0F)
        Gl.glDepthFunc(Gl.Less)
        ' Ülejäänud objektid (eskiisi jooned, tekstid) joonistab CADability samas ruumis.
        paint.UseZBuffer(True)
        For Each item In items
            If SceneOf(item) Is Nothing Then item.PaintTo3D(paint)
        Next
        PaintTriad(view.Projection, ratio)
        PaintSpaceReading(paint, view.Projection, ratio)
    End Sub

    ''' <summary>Väärtus hiire kõrval ja mõõtjoon liugurile (ekraani koordinaatides, et tekst ei oleks vaate järgi viltu).</summary>
    Private Sub PaintSpaceReading(paint As IPaintTo3D, projection As Projection, ratio As Double)
        Dim running = RunningSteps()
        If running?.Current Is Nothing OrElse Not running.Current.InSpace Then Return
        Dim canvas = TryCast(cad.CadCanvas, System.Windows.Forms.Control)
        If canvas Is Nothing Then Return
        Dim lines = running.ReadingNow(Array.Empty(Of DraftCurve)())
        Dim ruler = running.Current.Ruler?.Invoke(running)
        If (lines Is Nothing OrElse lines.Count = 0) AndAlso ruler Is Nothing Then Return
        Gl.glMatrixMode(Gl.Projection) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glOrtho(0, canvas.Width, 0, canvas.Height, -1, 1)
        Gl.glMatrixMode(Gl.ModelView) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glDisable(Gl.DepthTest)
        Gl.glDisable(Gl.Lighting)
        Gl.glEnable(Gl.LineSmooth)
        If ruler IsNot Nothing Then
            Dim a = projection.ProjectF(ruler(0)), b = projection.ProjectF(ruler(1))
            Dim p As New DPoint(a.X, canvas.Height - a.Y), q As New DPoint(b.X, canvas.Height - b.Y)
            If p.DistanceTo(q) > 4 Then
                Dim u = (q - p).Unit(), n = u.Left(), s = 9 * ratio
                Gl.Ink(Color.FromArgb(20, 92, 190))
                Gl.glLineWidth(CSng(2 * ratio))
                Gl.glBegin(Gl.Lines) : Gl.glVertex3d(p.X, p.Y, 0) : Gl.glVertex3d(q.X, q.Y, 0) : Gl.glEnd()
                Gl.glBegin(Gl.Triangles)
                For Each tip In {(At:=q, Dir_:=-1.0), (At:=p, Dir_:=1.0)}
                    Dim c = tip.At + (tip.Dir_ * s) * u
                    Gl.glVertex3d(tip.At.X, tip.At.Y, 0) : Gl.glVertex3d((c + 0.35 * s * n).X, (c + 0.35 * s * n).Y, 0) : Gl.glVertex3d((c - 0.35 * s * n).X, (c - 0.35 * s * n).Y, 0)
                Next
                Gl.glEnd()
            End If
        End If
        If lines IsNot Nothing AndAlso lines.Count > 0 Then
            Dim unit = 1.35 * ratio, row = 19 * ratio
            Dim wide = lines.Max(Function(line) TextWide(line)) * unit
            Dim left = running.ScreenPlace.X + 20 * ratio, top = canvas.Height - running.ScreenPlace.Y + 16 * ratio + (lines.Count - 1) * row
            If left + wide + 10 * ratio > canvas.Width Then left = running.ScreenPlace.X - 20 * ratio - wide
            If top + 16 * ratio > canvas.Height Then top = canvas.Height - running.ScreenPlace.Y - 34 * ratio
            ' Hele alus: tekst on loetav ka detaili peal.
            Dim pad = 6 * ratio
            Gl.glEnable(Gl.Blend)
            Gl.glBlendFunc(&H302, &H303)
            Gl.Ink(Color.White, 225)
            Gl.glBegin(Gl.Quads)
            Gl.glVertex3d(left - pad, top - (lines.Count - 1) * row - pad, 0) : Gl.glVertex3d(left + wide + pad, top - (lines.Count - 1) * row - pad, 0)
            Gl.glVertex3d(left + wide + pad, top + 10 * unit + pad, 0) : Gl.glVertex3d(left - pad, top + 10 * unit + pad, 0)
            Gl.glEnd()
            Gl.glDisable(Gl.Blend)
            Gl.Ink(Color.FromArgb(24, 40, 66))
            Gl.glLineWidth(CSng(1.7 * ratio))
            paint.SetLineWidth(Nothing)
            Gl.glLineWidth(CSng(1.7 * ratio))
            For index = 0 To lines.Count - 1
                PaintStrokes(paint, lines(index), New DPoint(left, top - index * row), unit)
            Next
        End If
        Gl.glLineWidth(1.0F)
        Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.Projection) : Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.ModelView)
        Gl.glEnable(Gl.DepthTest)
    End Sub

    Friend Shared ReadOnly HoverInk As Color = Color.FromArgb(255, 226, 92)
    Friend Shared ReadOnly PickedInk As Color = Color.FromArgb(255, 158, 44)

    ' Telgede märk all vasakul: kuhupoole on X, Y ja Z.
    Private Sub PaintTriad(projection As Projection, ratio As Double)
        Dim canvas = TryCast(cad.CadCanvas, System.Windows.Forms.Control)
        If canvas Is Nothing OrElse canvas.Width < 50 OrElse canvas.Height < 50 Then Return
        Gl.glMatrixMode(Gl.Projection) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glMatrixMode(Gl.ModelView) : Gl.glPushMatrix() : Gl.glLoadIdentity()
        Gl.glDisable(Gl.DepthTest)
        Dim wide = 2.0 / canvas.Width, tall = 2.0 / canvas.Height
        Dim x0 = -1 + 52 * ratio * wide, y0 = -1 + 46 * ratio * tall
        Dim axes = {(V:=GeoVector.XAxis, Ink:=Color.FromArgb(214, 62, 62), Name:="X"), (V:=GeoVector.YAxis, Ink:=Color.FromArgb(46, 150, 72), Name:="Y"), (V:=GeoVector.ZAxis, Ink:=Color.FromArgb(52, 104, 220), Name:="Z")}
        ' Vaatajast eemale näitav telg enne.
        For Each axis In axes.OrderByDescending(Function(one) one.V * projection.Direction)
            Dim p = projection.ProjectUnscaled(axis.V)
            Dim length = 32 * ratio
            Dim ex = x0 + p.x * length * wide, ey = y0 + p.y * length * tall
            Gl.Ink(axis.Ink)
            Gl.glLineWidth(CSng(2.2 * ratio))
            Gl.glBegin(Gl.Lines) : Gl.glVertex3d(x0, y0, 0) : Gl.glVertex3d(ex, ey, 0) : Gl.glEnd()
            Dim nx = x0 + p.x * (length + 9 * ratio) * wide, ny = y0 + p.y * (length + 9 * ratio) * tall, s = 3.6 * ratio
            Gl.glLineWidth(CSng(1.5 * ratio))
            Dim strokes = If(axis.Name = "X", {-1.0, -1.0, 1.0, 1.0, -1.0, 1.0, 1.0, -1.0}, If(axis.Name = "Y", {-1.0, 1.0, 0.0, 0.0, 1.0, 1.0, 0.0, 0.0, 0.0, 0.0, 0.0, -1.0}, {-1.0, 1.0, 1.0, 1.0, 1.0, 1.0, -1.0, -1.0, -1.0, -1.0, 1.0, -1.0}))
            Gl.glBegin(Gl.Lines)
            For k = 0 To strokes.Length - 2 Step 2
                Gl.glVertex3d(nx + strokes(k) * s * wide, ny + strokes(k + 1) * s * 1.2 * tall, 0)
            Next
            Gl.glEnd()
        Next
        Gl.glLineWidth(1.0F)
        Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.Projection) : Gl.glPopMatrix()
        Gl.glMatrixMode(Gl.ModelView)
        Gl.glEnable(Gl.DepthTest)
    End Sub

    ' ---------- mis on hiire all ----------

    Friend Structure SceneHit
        Public Found As Boolean
        Public Item As IGeoObject
        Public Piece As ScenePiece
        Public Place As GeoPoint
        ''' <summary>Kaugus piki vaatekiirt.</summary>
        Public Depth As Double
        Public Sheet As SheetBody
        ''' <summary>1.43.0: toru, millele see pinnatükk kuulub.</summary>
        Public Tube As TubeBody

        ''' <summary>Koht lehe lahtilaotuses (seina pinnal või küljel).</summary>
        Public ReadOnly Property Flat As DPoint
            Get
                If Sheet Is Nothing OrElse Piece?.Patch Is Nothing OrElse Piece.Patch.WallIndex < 0 Then Return Nothing
                Dim p = Sheet.Shown.Walls(Piece.Patch.WallIndex).Flat({Place.x, Place.y, Place.z})
                Return New DPoint(p(0), p(1))
            End Get
        End Property
    End Structure

    Private Shared Function RayHit(piece As ScenePiece, from As GeoPoint, along As GeoVector, ByRef depth As Double) As Boolean
        Dim best = Double.MaxValue
        For k = 0 To piece.Triangles.Length - 3 Step 3
            Dim a = piece.Points(piece.Triangles(k)), e1 = piece.Points(piece.Triangles(k + 1)) - a, e2 = piece.Points(piece.Triangles(k + 2)) - a
            Dim h = along Xor e2
            Dim d = e1 * h
            If Math.Abs(d) < 0.000000000001 Then Continue For
            Dim s = from - a
            Dim u = (s * h) / d
            If u < -0.000001 OrElse u > 1.000001 Then Continue For
            Dim q = s Xor e1
            Dim v = (along * q) / d
            If v < -0.000001 OrElse u + v > 1.000001 Then Continue For
            Dim t = (e2 * q) / d
            If t < best Then best = t
        Next
        depth = best
        Return best < Double.MaxValue
    End Function

    ''' <summary>Hiire all olev pinnatükk. accept piirab, mida otsitakse; varjatud pinda ei tabata. Sirge serva lähedal (rims) võidab
    ''' paksuse külg: õhukesel lehel oleks see muidu paari piksli laiune.</summary>
    Friend Function HitScene(at As System.Drawing.Point, Optional accept As Func(Of SceneHit, Boolean) = Nothing, Optional rims As Boolean = False) As SceneHit
        Dim best As SceneHit = Nothing
        If cad Is Nothing Then Return best
        Dim projection = cad.CadFrame.ActiveView.Projection
        Dim ray = projection.PointBeam(at)
        Dim along = ray.Direction.Normalized
        If along * projection.Direction < 0 Then along = -along
        Dim from = ray.Location - 100000.0 * along
        Dim reach = 9 * Math.Max(1.0, DeviceDpi / 96.0)
        Dim nearRim As SceneHit = Nothing, rimGap = reach
        For Each item In SceneItems()
            Dim body = SceneOf(item)
            If body Is Nothing Then Continue For
            Dim sheet = SheetOf(item)
            For Each piece In body.Pieces
                Dim depth As Double
                If RayHit(piece, from, along, depth) AndAlso (Not best.Found OrElse depth < best.Depth) Then
                    best = New SceneHit With {.Found = True, .Item = item, .Piece = piece, .Depth = depth, .Place = from + depth * along, .Sheet = sheet, .Tube = TubeOf(item)}
                End If
                If Not rims OrElse piece.Patch Is Nothing OrElse piece.Patch.Side Is Nothing Then Continue For
                Dim side = piece.Patch.Side, wall = sheet.Shown.Walls(side.WallIndex), t = sheet.Shown.Thickness
                For Each level In {0.0, 0.5, 1.0}
                    Dim a = Gp3(wall.Place(side.AX, side.AY, level * t)), b = Gp3(wall.Place(side.BX, side.BY, level * t))
                    Dim pa = projection.ProjectF(a), pb = projection.ProjectF(b)
                    Dim dx = pb.X - pa.X, dy = pb.Y - pa.Y
                    Dim f = Math.Max(0.0, Math.Min(1.0, ((at.X - pa.X) * dx + (at.Y - pa.Y) * dy) / Math.Max(0.000001, dx * dx + dy * dy)))
                    Dim gap = Math.Sqrt((pa.X + f * dx - at.X) ^ 2 + (pa.Y + f * dy - at.Y) ^ 2)
                    If gap >= rimGap Then Continue For
                    Dim spot = a + f * (b - a)
                    rimGap = gap
                    nearRim = New SceneHit With {.Found = True, .Item = item, .Piece = piece, .Depth = (spot - from) * along, .Place = spot, .Sheet = sheet}
                Next
            Next
        Next
        If nearRim.Found AndAlso (Not best.Found OrElse nearRim.Depth < best.Depth + 3 * nearRim.Sheet.Shown.Thickness + PixelsToMm(reach)) AndAlso (accept Is Nothing OrElse accept(nearRim)) Then Return nearRim
        If best.Found AndAlso accept IsNot Nothing AndAlso Not accept(best) Then Return Nothing
        Return best
    End Function
End Class
