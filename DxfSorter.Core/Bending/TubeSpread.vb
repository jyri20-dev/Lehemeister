Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

Namespace Bending

    ''' <summary>
    ''' Toru välispinna laotus 1 : 1 (1.43.0): ümber toru keeratav šabloon, millelt märgitakse otsa lõikejoon ja avad. X on piki toru, Y on
    ''' ümbermõõt; vaade on väljast. Õmblus valitakse nii, et see ei läheks läbi ava. Nelikanttoru nurkade algus ja lõpp on eraldi kihil.
    ''' </summary>
    Public NotInheritable Class TubeSpread
        Public Const CornerLayer As String = "TORU_NURGAD"

        Public ReadOnly Property Around As Double
        ''' <summary>Šablooni kontuur ja avade kontuurid (kinnised, esimest punkti ei korrata).</summary>
        Public ReadOnly Property Outline As New List(Of (X As Double, Y As Double))
        Public ReadOnly Property Cutouts As New List(Of List(Of (X As Double, Y As Double)))
        ''' <summary>Ringid tasasel küljel.</summary>
        Public ReadOnly Property Circles As New List(Of (X As Double, Y As Double, Radius As Double))
        Public ReadOnly Property Corners As New List(Of (X0 As Double, X1 As Double, Y As Double))

        Private ReadOnly section As TubeSection
        Private ReadOnly begins As New List(Of Double)
        Private ReadOnly seam As Double

        Public Sub New(part As TubePart)
            Dim trouble = part.Problem()
            If trouble <> "" Then Throw New InvalidDataException(trouble)
            section = New TubeSection(part)
            Dim total = 0.0
            For Each piece In section.Outer
                begins.Add(total)
                total += piece.Extent
            Next
            Around = total
            Dim drills = section.Part.Holes.SelectMany(Function(hole) If(hole.Through, {False, True}, {False}).Select(Function(back) (Hole:=hole, Frame:=TubeSection.DrillFrame(hole, back)))).ToList()
            Dim traces = drills.Select(Function(drill) Trace(drill.Hole, drill.Frame)).ToList()
            seam = ChooseSeam(traces)

            Dim stops = Stations(part)
            Outline.AddRange(stops.Select(Function(s) Spot(s, AddressOf section.Start)))
            Outline.AddRange(Enumerable.Reverse(stops).Select(Function(s) Spot(s, AddressOf section.Finish)))
            For d = 0 To drills.Count - 1
                Dim hole = drills(d).Hole, points = traces(d)
                Dim middle = Turned(points.Average(Function(p) p.S))
                Dim shift = middle - points.Average(Function(p) p.S)
                Dim at = 0, f = 0.0, frame = drills(d).Frame
                TubeSection.Locate(section.Outer, frame, frame.Offset, at, f)
                Dim normal = section.Outer(at).NormalAt(f)
                Dim onFlat = Not section.Outer(at).IsArc AndAlso normal.Y * frame.NY + normal.Z * frame.NZ > 1 - 0.000000000001 AndAlso points.All(Function(p) p.Index = at)
                If hole.Kind = TubeHoleKind.Round AndAlso onFlat Then
                    Circles.Add((hole.X, Around - middle, hole.Length / 2))
                Else
                    Cutouts.Add(points.Select(Function(p) (p.X, Around - (p.S + shift))).ToList())
                End If
            Next
            If part.Shape = TubeShape.Box Then
                For k = 0 To section.Outer.Count - 1
                    Dim s = Turned(begins(k)), p = section.Outer(k).At(0)
                    If s > 0.001 AndAlso s < Around - 0.001 Then Corners.Add((section.Start(p.Y, p.Z), section.Finish(p.Y, p.Z), Around - s))
                Next
            End If
        End Sub

        ' Kaugus õmblusest piki ümbermõõtu.
        Private Function Turned(s As Double) As Double
            Dim result = (s - seam) Mod Around
            Return If(result < 0, result + Around, result)
        End Function

        Private Function PlaceOf(s As Double) As (Y As Double, Z As Double)
            s = s Mod Around
            If s < 0 Then s += Around
            Dim k = section.Outer.Count - 1
            While k > 0 AndAlso begins(k) > s
                k -= 1
            End While
            Return section.Outer(k).At(Math.Min(1, (s - begins(k)) / section.Outer(k).Extent))
        End Function

        Private Function Spot(s As Double, level As Func(Of Double, Double, Double)) As (X As Double, Y As Double)
            Dim p = PlaceOf(s + seam)
            Return (level(p.Y, p.Z), Around - s)
        End Function

        ' Kohad ümbermõõdul (õmblusest), kus kontuuri tipud on: sirgel otsal ainult õmblus, tasasel küljel kaldlõike korral ainult otsad.
        Private Function Stations(part As TubePart) As List(Of Double)
            Dim result As New List(Of Double) From {0, Around}
            Dim bent = Function(side As TubeEnd) side.Kind = TubeEndKind.Saddle OrElse side.Kind = TubeEndKind.Miter AndAlso side.Angle <> 0
            If Not bent(part.StartCut) AndAlso Not bent(part.EndCut) Then Return result
            Dim saddled = part.StartCut.Kind = TubeEndKind.Saddle OrElse part.EndCut.Kind = TubeEndKind.Saddle
            For k = 0 To section.Outer.Count - 1
                Dim piece = section.Outer(k)
                Dim steps = If(piece.IsArc, CInt(Math.Ceiling((piece.Last - piece.First) * 180 / Math.PI)), If(saddled, Math.Max(12, CInt(Math.Ceiling(piece.Extent))), 1))
                For n = 0 To steps - 1
                    Dim s = Turned(begins(k) + piece.Extent * n / steps)
                    If s > 0.0001 AndAlso s < Around - 0.0001 Then result.Add(s)
                Next
            Next
            result.Sort()
            Return result
        End Function

        ' Ava kontuur välispinnal; S on pidev (võib minna üle ümbermõõdu alguse).
        Private Function Trace(hole As TubeHole, frame As (NY As Double, NZ As Double, WY As Double, WZ As Double, Offset As Double)) As List(Of (X As Double, S As Double, Index As Integer))
            Dim half = TubeSection.HalfWidth(hole)
            Dim sides = TubeMesh.SideSamples(hole)
            ' Ümar osa poole tihedamalt kui ekraanil.
            Dim fine As New List(Of Double)
            For k = 0 To sides.Count - 2
                fine.AddRange({sides(k), sides(k) + (sides(k + 1) - sides(k)) / 4, (sides(k) + sides(k + 1)) / 2, sides(k) + (sides(k + 1) - sides(k)) * 3 / 4})
            Next
            fine.Add(half)
            Dim result As New List(Of (X As Double, S As Double, Index As Integer))
            Dim add = Sub(w As Double, sign As Integer)
                          Dim at = 0, f = 0.0
                          TubeSection.Locate(section.Outer, frame, frame.Offset + w, at, f)
                          Dim s = begins(at) + section.Outer(at).Extent * f
                          If result.Count > 0 Then
                              Dim last = result(result.Count - 1).S
                              While s - last > Around / 2
                                  s -= Around
                              End While
                              While last - s > Around / 2
                                  s += Around
                              End While
                          End If
                          Dim x = hole.X + sign * TubeSection.HalfLength(hole, w)
                          If result.Count > 0 AndAlso Math.Abs(result(result.Count - 1).X - x) + Math.Abs(result(result.Count - 1).S - s) < 0.000001 Then Return
                          result.Add((x, s, at))
                      End Sub
            For Each w In fine
                add(w, -1)
            Next
            For Each w In Enumerable.Reverse(fine)
                add(w, 1)
            Next
            If Math.Abs(result(result.Count - 1).X - result(0).X) + Math.Abs(result(result.Count - 1).S - result(0).S) < 0.000001 Then result.RemoveAt(result.Count - 1)
            Return result
        End Function

        ' Õmblus: all keskel, kui seal ava ei ole; muidu esimene koht, mis jääb avadest eemale.
        Private Function ChooseSeam(traces As List(Of List(Of (X As Double, S As Double, Index As Integer)))) As Double
            Dim places As New List(Of Double)
            If section.Part.Shape = TubeShape.Round Then
                Dim bottom = (1.5 * Math.PI - section.Outer(0).First) * section.Outer(0).Radius
                places.AddRange(Enumerable.Range(0, 180).Select(Function(k) bottom + If(k Mod 2 = 0, 1, -1) * ((k + 1) \ 2) * Around / 180))
            Else
                ' Osad 1, 3, 5, 7 on küljed (üleval, vasakul, all, paremal).
                For Each k In {5, 7, 3, 1}
                    places.Add(begins(k) + section.Outer(k).Extent / 2)
                Next
                places.AddRange(Enumerable.Range(0, 120).Select(Function(k) k * Around / 120))
            End If
            Dim best = places(0), bestGap = -1.0
            For Each place In places
                Dim spot = ((place Mod Around) + Around) Mod Around
                Dim gap = If(traces.Count = 0, Around, traces.Min(Function(points)
                                                                       Dim low = points.Min(Function(p) p.S), high = points.Max(Function(p) p.S)
                                                                       Return {-Around, 0.0, Around}.Min(Function(turn) If(spot + turn >= low AndAlso spot + turn <= high, 0.0, Math.Min(Math.Abs(spot + turn - low), Math.Abs(spot + turn - high))))
                                                                   End Function))
                If gap > bestGap + 0.001 Then
                    best = spot
                    bestGap = gap
                End If
                If gap >= 2 Then Exit For
            Next
            Return best
        End Function

        Public Function ToDxf() As DxfDocument
            Dim document As New DxfDocument()
            document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
            Dim closed = Function(points As List(Of (X As Double, Y As Double))) New Polyline2D(points.Select(Function(p) New Polyline2DVertex(p.X, p.Y)), True)
            document.Entities.Add(closed(Outline))
            For Each cut In Cutouts
                document.Entities.Add(closed(cut))
            Next
            For Each ring In Circles
                document.Entities.Add(New Circle(New Vector2(ring.X, ring.Y), ring.Radius))
            Next
            If Corners.Count > 0 Then
                Dim layer As New Layer(CornerLayer) With {.Color = AciColor.DarkGray, .Linetype = Linetype.Dashed}
                For Each row In Corners
                    document.Entities.Add(New Line(New Vector2(row.X0, row.Y), New Vector2(row.X1, row.Y)) With {.Layer = layer})
                Next
            End If
            Return document
        End Function
    End Class
End Namespace
