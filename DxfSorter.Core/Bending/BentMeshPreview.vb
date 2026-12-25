Namespace Bending

    ' Painutatud detaili kolmnurkvõrk (BentModelBuilder) 3D-vaatele (1.13.67, kasutaja 21.12.2026: "avade juures jne on imelikud triibud").
    ' Enne läks iga kolmnurk vaatesse eraldi tahuna: kõik kolmnurga küljed joonistati servajoonena (tasapinna triangulatsiooni pikad
    ' diagonaalid üle detaili) ja kaarel oli iga kolmnurk eri tooni (triibud). Nüüd: joon ainult murdeservale (naaberkolmnurkade
    ' normaalid erinevad üle 30°), kumeral pinnal tipunormaalid naabrite keskmisest (sujuv varjutus, servad jäävad teravaks).
    Public NotInheritable Class BentMeshPreview
        Private Sub New()
        End Sub

        Private Const SharpDegrees As Double = 30

        ''' <summary>Kolmnurgad nelinurkadena (neljas nurk = kolmas) vaate teljestikus: x, z, −y (Y üles), nagu Painutuse 3D-vaade.</summary>
        Public Shared Function Quads(mesh As BentMesh) As List(Of MeshQuad)
            Dim result As New List(Of MeshQuad)
            If mesh Is Nothing OrElse mesh.Triangles.Count = 0 Then Return result
            Dim cosSharp = Math.Cos(SharpDegrees * Math.PI / 180)
            Dim count = mesh.Triangles.Count
            Dim points(count * 3 - 1) As Vec3
            Dim normals(count - 1) As Vec3
            Dim areas(count - 1) As Double
            Dim valid(count - 1) As Boolean
            For t = 0 To count - 1
                Dim tri = mesh.Triangles(t)
                For c = 0 To 2
                    Dim v = mesh.Vertices(tri(c))
                    points(t * 3 + c) = New Vec3(v(0), v(2), -v(1))
                Next
                Dim a = points(t * 3), b = points(t * 3 + 1), d = points(t * 3 + 2)
                Dim ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = d.X - a.X, vy = d.Y - a.Y, vz = d.Z - a.Z
                Dim nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx
                Dim length = Math.Sqrt(nx * nx + ny * ny + nz * nz)
                If length < 0.000000000001 Then Continue For
                valid(t) = True
                normals(t) = New Vec3(nx / length, ny / length, nz / length)
                areas(t) = length / 2
            Next
            ' Tipu ja serva naabrid tipuindeksi järgi (BentModelBuilder jagab samas punktis olevad tipud).
            Dim atPoint(mesh.Vertices.Count - 1) As List(Of Integer)
            Dim atEdge As New Dictionary(Of Long, List(Of Integer))
            For t = 0 To count - 1
                If Not valid(t) Then Continue For
                Dim tri = mesh.Triangles(t)
                For c = 0 To 2
                    If atPoint(tri(c)) Is Nothing Then atPoint(tri(c)) = New List(Of Integer)
                    atPoint(tri(c)).Add(t)
                    Dim key = EdgeKey(tri(c), tri((c + 1) Mod 3))
                    Dim users As List(Of Integer) = Nothing
                    If Not atEdge.TryGetValue(key, users) Then
                        users = New List(Of Integer)(2)
                        atEdge(key) = users
                    End If
                    users.Add(t)
                Next
            Next
            ' Tipu normaalid rühmiti: sama tipu kolmnurgad rühmadesse (normaal alla 30° rühma esimesest), rühma pindalaga kaalutud keskmine.
            ' Tipul on tavaliselt 1–3 rühma; nurk võtab oma normaalile lähima rühma (servad jäävad teravaks). Ühe läbikäiguga, sest
            ' tasapinna triangulatsioonis võib ühel tipul olla tuhandeid kolmnurki.
            Dim groups(mesh.Vertices.Count - 1) As List(Of (First As Vec3, X As Double, Y As Double, Z As Double))
            For v = 0 To mesh.Vertices.Count - 1
                If atPoint(v) Is Nothing Then Continue For
                Dim list As New List(Of (First As Vec3, X As Double, Y As Double, Z As Double))
                For Each other In atPoint(v)
                    Dim n = normals(other), w = areas(other)
                    Dim placed = False
                    For g = 0 To list.Count - 1
                        Dim head = list(g).First
                        If n.X * head.X + n.Y * head.Y + n.Z * head.Z < cosSharp Then Continue For
                        list(g) = (head, list(g).X + n.X * w, list(g).Y + n.Y * w, list(g).Z + n.Z * w)
                        placed = True
                        Exit For
                    Next
                    If Not placed Then list.Add((n, n.X * w, n.Y * w, n.Z * w))
                Next
                groups(v) = list
            Next
            For t = 0 To count - 1
                If Not valid(t) Then Continue For
                Dim tri = mesh.Triangles(t)
                Dim own = normals(t)
                Dim corner(3) As Vec3
                For c = 0 To 2
                    corner(c) = own
                    Dim best = cosSharp
                    For Each group In groups(tri(c))
                        Dim length = Math.Sqrt(group.X * group.X + group.Y * group.Y + group.Z * group.Z)
                        If length < 0.000000001 Then Continue For
                        Dim n As New Vec3(group.X / length, group.Y / length, group.Z / length)
                        Dim dot = n.X * own.X + n.Y * own.Y + n.Z * own.Z
                        If dot >= best Then best = dot : corner(c) = n
                    Next
                Next
                corner(3) = corner(2)
                ' Servajoon: kolmnurga külg, mille teisel pool on üle 30° pööratud kolmnurk (detaili serv, ava serv). Ühe kasutajaga
                ' külg (T-ühendus) jääb joonistamata.
                Dim mask = 0
                For c = 0 To 2
                    Dim sharp = False
                    For Each other In atEdge(EdgeKey(tri(c), tri((c + 1) Mod 3)))
                        If other = t Then Continue For
                        Dim n = normals(other)
                        If n.X * own.X + n.Y * own.Y + n.Z * own.Z < cosSharp Then sharp = True : Exit For
                    Next
                    ' Nelinurga küljed: 0 = a→b, 1 = b→c, 2 = c→c (tühi), 3 = c→a.
                    If sharp Then mask = mask Or If(c = 0, 1, If(c = 1, 2, 8))
                Next
                result.Add(New MeshQuad With {.Corners = {points(t * 3), points(t * 3 + 1), points(t * 3 + 2), points(t * 3 + 2)},
                                             .Normal = own, .EdgeMask = mask, .CornerNormals = corner,
                                             .Side = If(mesh.Sides.Count = count, mesh.Sides(t), CSByte(0))})
            Next
            Return result
        End Function

        Private Shared Function EdgeKey(a As Integer, b As Integer) As Long
            ' Segatud võti: lihtne min·2³² + max annaks Long-i räsiks min Xor max (naabertippudel väga sarnane, sõnastik aeglane).
            Return CLng(Math.Min(a, b)) * 2654435761L + Math.Max(a, b)
        End Function
    End Class
End Namespace
