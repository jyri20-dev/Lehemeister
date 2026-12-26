Namespace Bending

    ''' <summary>
    ''' 1.41.0 (Jüri 25.12.2026: "vaata ka bysofy kui võtad painutus detaili millisena seal näitab"): lehe kaks poolt on 3D-pildil eri
    ''' värvi, lõigatud servad neutraalsed. Mõõtudest ja joonisest tehtud detailil teab pooli võrgu tegija; STEP-mudelil on teada
    ''' põhipinna tahud (SheetMetalModel.SkinFaces) ja teine pool leitakse siin: tasane tahk lehe paksuse kaugusel, vastupidise
    ''' suunaga, ja painde teine silinder. Tahk, mille kohta kindlust ei ole, jääb neutraalseks.
    ''' </summary>
    Public NotInheritable Class SheetSkins
        Private Sub New()
        End Sub

        ''' <summary>Painde silinder lehe alumisel poolel: telg, raadius, ulatus piki telge ja kas pind vaatab teljest eemale.</summary>
        Public Structure SkinArc
            Public Point As Vec3
            Public Axis As Vec3
            Public Radius As Double
            Public Low As Double
            Public High As Double
            Public Outward As Boolean
        End Structure

        ''' <summary>Märgib nelinurkade pooled (MeshQuad.Side). isSkin: kas nelinurk on põhipinnal (painded "üles" on selle poole).</summary>
        Public Shared Sub Mark(quads As IList(Of MeshQuad), isSkin As Func(Of Integer, Boolean), thickness As Double, Optional arcs As IList(Of SkinArc) = Nothing)
            If quads Is Nothing OrElse quads.Count < 3 OrElse Not (thickness > 0) Then Return
            Dim skin(quads.Count - 1) As Boolean
            Dim planes As New Dictionary(Of (Long, Long, Long, Long), (N As Vec3, D As Double))
            For index = 0 To quads.Count - 1
                Dim q = quads(index)
                q.Side = 0
                skin(index) = isSkin(index)
                If Not skin(index) Then Continue For
                q.Side = 1
                If q.CornerNormals Is Nothing Then
                    Dim offset = Along(q.Normal, q.Corners(0))
                    planes((CLng(Math.Round(q.Normal.X * 1000)), CLng(Math.Round(q.Normal.Y * 1000)), CLng(Math.Round(q.Normal.Z * 1000)), CLng(Math.Round(offset * 100)))) = (q.Normal, offset)
                End If
            Next
            If planes.Count = 0 Then Return
            Dim slack = Math.Max(0.02, 0.1 * thickness)
            For index = 0 To quads.Count - 1
                Dim q = quads(index)
                If skin(index) Then Continue For
                If q.CornerNormals Is Nothing Then
                    For Each plane In planes.Values
                        If Along(plane.N, q.Normal) > -0.999 OrElse Math.Abs(plane.D - Along(plane.N, q.Corners(0)) - thickness) > slack Then Continue For
                        q.Side = -1
                        Exit For
                    Next
                ElseIf arcs IsNot Nothing Then
                    For Each arc In arcs
                        If Not OnArc(q, arc, slack) Then Continue For
                        q.Side = -1
                        Exit For
                    Next
                End If
            Next
        End Sub

        ''' <summary>Vahetab pooled (Unfolder.SheetProfile.IsTurned: tabelis ja simulatsioonis on detail teistpidi kui mudelis).</summary>
        Public Shared Sub Turn(quads As IEnumerable(Of MeshQuad))
            If quads Is Nothing Then Return
            For Each quad In quads
                quad.Side = -quad.Side
            Next
        End Sub

        ''' <summary>Kas joonisest tehtud mudeli põhipind (SkinFaces, painded "üles" selle poole) on joonise alumine pool. STEP-i lugeja võtab
        ''' põhipinnaks selle poole, millel on rohkem tahke, seega võib see olla kumb tahes. False ka siis, kui mudel ei tule joonisest.</summary>
        Public Shared Function SkinIsDrawingBottom(model As StepImport.SheetMetalModel) As Boolean
            Return DrawingSide(model) < 0
        End Function

        ''' <summary>1: põhipind on joonise pealmine pool, −1: alumine, 0: mudel ei tule joonisest (pool ei ole teada).</summary>
        Public Shared Function DrawingSide(model As StepImport.SheetMetalModel) As Integer
            Dim report = model?.Corners
            If report Is Nothing Then Return 0
            Dim up = report.TopNormal, place = report.TopPoint
            If up.X * up.X + up.Y * up.Y + up.Z * up.Z < 0.5 Then Return 0
            Dim onPlane = Function(item As StepImport.SheetFlange, height As Double) Math.Abs((item.Face.Frame.Origin.X - place.X) * up.X + (item.Face.Frame.Origin.Y - place.Y) * up.Y + (item.Face.Frame.Origin.Z - place.Z) * up.Z + height) < 0.01
            If model.Flanges.Any(Function(item) item.Normal.Dot(up) > 0.9999 AndAlso onPlane(item, 0)) Then Return 1
            Return If(model.Flanges.Any(Function(item) item.Normal.Dot(up) < -0.9999 AndAlso onPlane(item, model.Thickness)), -1, 0)
        End Function

        ' Kõik nurgad on teise poole silindril ja pinna suund on õige (Outward: silindri teljest eemale).
        Private Shared Function OnArc(q As MeshQuad, arc As SkinArc, slack As Double) As Boolean
            For c = 0 To q.Corners.Length - 1
                Dim p = q.Corners(c)
                Dim d As New Vec3(p.X - arc.Point.X, p.Y - arc.Point.Y, p.Z - arc.Point.Z)
                Dim along1 = Along(d, arc.Axis)
                If along1 < arc.Low - 1 OrElse along1 > arc.High + 1 Then Return False
                Dim radial As New Vec3(d.X - arc.Axis.X * along1, d.Y - arc.Axis.Y * along1, d.Z - arc.Axis.Z * along1)
                Dim distance = Math.Sqrt(Along(radial, radial))
                If distance < 0.000001 OrElse Math.Abs(distance - arc.Radius) > slack Then Return False
                Dim facing = Along(radial, q.CornerNormals(c)) / distance
                If If(arc.Outward, facing, -facing) < 0.95 Then Return False
            Next
            Return True
        End Function

        Private Shared Function Along(a As Vec3, b As Vec3) As Double
            Return a.X * b.X + a.Y * b.Y + a.Z * b.Z
        End Function
    End Class
End Namespace
