Imports System.Globalization
Imports System.Text.RegularExpressions

Namespace Laser

    ''' <summary>Lahti võetud mõõdud (SolidWorks/Inventor DWG: mõõdujoon ja arv on tavalised LINE ja TEXT/MTEXT, mitte DIMENSION).
    ''' Arvuline tekst seotakse paralleelse joonega, mille keskel see on (mõõdujoon); mõõdetud = joone pikkus, näidatud = teksti arv.
    ''' Detailiga seotakse mõõt siis, kui mõõdujoone mõlemad otsad on detaili tunnuspunktide kohal (servad, ava keskpunktid ja ääred).</summary>
    Public Module LaserTextDimensions
        Public Const Kind As String = "tekstimõõt"
        Private ReadOnly NumberOnly As New Regex("^\s*(?:\d+\s*[xX×]\s*)?(?:[Ø⌀]\s*)?(\d+(?:[.,]\d+)?)\s*(?:\(\s*\d+(?:[.,]\d+)?\s*\))?\s*$", RegexOptions.CultureInvariant)

        ''' <param name="contourCurves">Kontuuride jooned: mõõdujoon ei ole kunagi kontuuri ega tabeli osa.</param>
        Public Function Find(sheet As LaserSheet, Optional contourCurves As HashSet(Of LaserCurve) = Nothing) As List(Of LaserDimension)
            Dim result As New List(Of LaserDimension)
            Dim lines = sheet.Curves.Where(Function(c) c.Kind = LaserCurveKind.Line AndAlso (contourCurves Is Nothing OrElse Not contourCurves.Contains(c))).ToList()
            For Each label In sheet.Texts
                Dim m = NumberOnly.Match(label.Text)
                If Not m.Success OrElse label.Height <= 0 Then Continue For
                Dim value = Double.Parse(m.Groups(1).Value.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture)
                If value <= 0 Then Continue For
                Dim ux = Math.Cos(label.Angle), uy = Math.Sin(label.Angle)
                Dim h = label.Height
                Dim best As LaserCurve = Nothing, bestDistance = Double.MaxValue
                For Each line In lines
                    Dim dx = line.X2 - line.X1, dy = line.Y2 - line.Y1
                    Dim length = Math.Sqrt(dx * dx + dy * dy)
                    If length < h Then Continue For
                    ' Paralleelne teksti suunaga.
                    If Math.Abs((dx * uy - dy * ux) / length) > 0.02 Then Continue For
                    Dim perpendicular = Math.Abs((label.CenterX - line.X1) * -uy + (label.CenterY - line.Y1) * ux)
                    If perpendicular > 2.2 * h Then Continue For
                    Dim t1 = (line.X1 - label.CenterX) * ux + (line.Y1 - label.CenterY) * uy
                    Dim t2 = (line.X2 - label.CenterX) * ux + (line.Y2 - label.CenterY) * uy
                    Dim lo = Math.Min(t1, t2), hi = Math.Max(t1, t2)
                    If lo > 0 OrElse hi < 0 Then Continue For
                    ' Tekst on mõõdujoone keskel.
                    If Math.Abs((lo + hi) / 2) > 0.3 * (hi - lo) + h Then Continue For
                    If perpendicular < bestDistance Then
                        bestDistance = perpendicular
                        best = line
                    End If
                Next
                If best Is Nothing Then Continue For
                Dim item As New LaserDimension With {.Kind = Kind, .Measured = best.Length(), .Shown = value, .Text = label.Text}
                item.Points.Add((best.X1, best.Y1))
                item.Points.Add((best.X2, best.Y2))
                result.Add(item)
            Next
            Return result
        End Function

        ''' <summary>Kas mõõdujoone otsad on kontuuri (ja selle avade) tunnuspunktide kohal piki mõõdu suunda ning mõõt on kontuuri lähedal.</summary>
        Public Function Measures(dimension As LaserDimension, outline As LaserLoop, holes As IEnumerable(Of LaserLoop), tolerance As Double) As Boolean
            If dimension.Points.Count < 2 Then Return False
            Dim a = dimension.Points(0), b = dimension.Points(1)
            Dim length = Math.Sqrt((b.X - a.X) ^ 2 + (b.Y - a.Y) ^ 2)
            If length <= 0 Then Return False
            Dim ux = (b.X - a.X) / length, uy = (b.Y - a.Y) / length
            Dim size = Math.Max(outline.Width, outline.Height)
            ' Mõõt kontuuri lähedal (ümbris laiendatud 0,75 suuruse võrra).
            Dim reach = size * 0.75
            Dim midX = (a.X + b.X) / 2, midY = (a.Y + b.Y) / 2
            If midX < outline.MinX - reach OrElse midX > outline.MaxX + reach OrElse midY < outline.MinY - reach OrElse midY > outline.MaxY + reach Then Return False
            Dim features As New List(Of Double)
            For Each loopItem In {outline}.Concat(holes)
                For Each curve In loopItem.Curves
                    If curve.Kind = LaserCurveKind.Line Then
                        features.Add(curve.X1 * ux + curve.Y1 * uy)
                        features.Add(curve.X2 * ux + curve.Y2 * uy)
                    Else
                        Dim center = curve.CX * ux + curve.CY * uy
                        features.Add(center)
                        features.Add(center - curve.Radius)
                        features.Add(center + curve.Radius)
                        If curve.Kind = LaserCurveKind.Arc Then
                            features.Add(curve.X1 * ux + curve.Y1 * uy)
                            features.Add(curve.X2 * ux + curve.Y2 * uy)
                        End If
                    End If
                Next
            Next
            Dim pa = a.X * ux + a.Y * uy, pb = b.X * ux + b.Y * uy
            Dim tol = Math.Max(tolerance, size * 0.0005)
            Return features.Any(Function(f) Math.Abs(f - pa) <= tol) AndAlso features.Any(Function(f) Math.Abs(f - pb) <= tol)
        End Function
    End Module
End Namespace
