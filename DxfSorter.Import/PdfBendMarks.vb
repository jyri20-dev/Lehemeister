Imports System.Globalization
Imports System.Text.RegularExpressions
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Core

' Pinnalaotuse PDF → painete märgid: halli katkendjoonega paindejooned ja nende juures olev märge ("DOWN 89° R 12").
' Koordinaadid on PDF-i punktides (y üles). Millimeetriteks teisendab kutsuja (mõõtkava tuleb joonise tekstist).
Public Class PdfBendMark
    Public Property X1 As Double
    Public Property Y1 As Double
    Public Property X2 As Double
    Public Property Y2 As Double
    ''' <summary>Märkel olev nurk kraadides; NaN, kui paindejoone juures märget ei leitud.</summary>
    Public Property Angle As Double = Double.NaN
    Public Property Up As Boolean
    Public Property Radius As Double = Double.NaN
    Public ReadOnly Property Length As Double
        Get
            Return Math.Sqrt((X2 - X1) ^ 2 + (Y2 - Y1) ^ 2)
        End Get
    End Property
End Class

Public Class PdfBendMarks
    Public ReadOnly Property Marks As New List(Of PdfBendMark)
    ''' <summary>Lahtilaotuse vaate ümbritsev ristkülik PDF-i punktides (musta pidevjoone kogum, mis sisaldab paindejooni).</summary>
    Public Property HasBox As Boolean
    Public Property BoxMinX As Double
    Public Property BoxMinY As Double
    Public Property BoxMaxX As Double
    Public Property BoxMaxY As Double
    Public ReadOnly Property Notes As New List(Of String)

    Private Shared ReadOnly NotePattern As New Regex("(?<dir>DOWN|UP)\s*(?<a>\d+(?:[.,]\d+)?)\s*[°º˚]\s*R\s?(?<r>\d+(?:[.,]\d+)?)",
                                                     RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

    Private Class Seg
        Public X1 As Double, Y1 As Double, X2 As Double, Y2 As Double
    End Class

    Private Class Cluster
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
        Public Thick As Boolean
    End Class

    Private Shared Function Num(text As String) As Double
        Dim value As Double
        If Double.TryParse(text.Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Return Double.NaN
    End Function

    Public Shared Function Read(path As String, Optional pageNumber As Integer = 1) As PdfBendMarks
        Dim result As New PdfBendMarks
        Using document = PdfDocument.Open(path)
            If pageNumber < 1 OrElse pageNumber > document.NumberOfPages Then Return result
            Dim page = document.GetPage(pageNumber)
            Dim bendLines As New List(Of Seg)
            Dim solid As New List(Of Cluster)
            For Each p In page.Paths
                If p.IsClipping OrElse Not p.IsStroked Then Continue For
                Dim dashed = p.LineDashPattern.HasValue AndAlso p.LineDashPattern.Value.Array IsNot Nothing AndAlso
                    p.LineDashPattern.Value.Array.Count > 0 AndAlso p.LineDashPattern.Value.Array.Any(Function(v) v > 0)
                Dim grey = False, dark = False
                If p.StrokeColor IsNot Nothing AndAlso Not TypeOf p.StrokeColor Is Graphics.Colors.PatternColor Then
                    Dim rgb = p.StrokeColor.ToRGBValues()
                    grey = Math.Abs(rgb.r - rgb.g) < 0.05 AndAlso Math.Abs(rgb.g - rgb.b) < 0.05 AndAlso rgb.r > 0.3 AndAlso rgb.r < 0.7
                    dark = rgb.r < 0.2 AndAlso rgb.g < 0.2 AndAlso rgb.b < 0.2
                End If
                For Each subpath In p
                    Dim pts = PdfImporter.Flatten(subpath, 1.0, 0.05)
                    If pts.Count < 2 Then Continue For
                    If dashed AndAlso grey AndAlso pts.Count = 2 Then
                        Dim s As New Seg With {.X1 = pts(0).X, .Y1 = pts(0).Y, .X2 = pts(1).X, .Y2 = pts(1).Y}
                        Dim isNew = Not bendLines.Any(Function(o) Math.Abs(o.X1 - s.X1) < 0.5 AndAlso Math.Abs(o.Y1 - s.Y1) < 0.5 AndAlso
                                                          Math.Abs(o.X2 - s.X2) < 0.5 AndAlso Math.Abs(o.Y2 - s.Y2) < 0.5)
                        If isNew AndAlso Math.Sqrt((s.X2 - s.X1) ^ 2 + (s.Y2 - s.Y1) ^ 2) > 5 Then bendLines.Add(s)
                    ElseIf Not dashed AndAlso dark Then
                        solid.Add(New Cluster With {.MinX = pts.Min(Function(q) q.X), .MaxX = pts.Max(Function(q) q.X),
                                                    .MinY = pts.Min(Function(q) q.Y), .MaxY = pts.Max(Function(q) q.Y),
                                                    .Thick = CDbl(p.LineWidth) >= 1.0})
                    End If
                Next
            Next
            For Each s In bendLines
                result.Marks.Add(New PdfBendMark With {.X1 = s.X1, .Y1 = s.Y1, .X2 = s.X2, .Y2 = s.Y2})
            Next
            If result.Marks.Count = 0 Then
                result.Notes.Add("PDF-ist ei leitud halle katkendlikke paindejooni.")
                Return result
            End If
            result.AssignNotes(page)
            result.FindBox(solid)
        End Using
        Return result
    End Function

    ' Märge (DOWN/UP nurk R raadius) on tekst, mis on pööratud paindejoonega samale suunale ja asub joone kõrval.
    ' Loetakse üksikute tähtede kaupa (pööratud teksti sõnadeks jagamine on PDF-ides ebakindel): tähed, mille alusjoon
    ' on paindejoonega rööpne, mis on joonest kuni 40 pt kaugusel ja joone ulatuses (±150 pt), järjestatakse lugemissuunas.
    Private Sub AssignNotes(page As Content.Page)
        Dim letters = page.Letters
        Dim found = 0
        For Each mark In Marks
            Dim len = mark.Length
            If len < 0.001 Then Continue For
            Dim ux = (mark.X2 - mark.X1) / len, uy = (mark.Y2 - mark.Y1) / len
            Dim picked As New List(Of (Order As Double, Text As String))
            For Each letter In letters
                If String.IsNullOrWhiteSpace(letter.Value) Then Continue For
                Dim bx = letter.EndBaseLine.X - letter.StartBaseLine.X
                Dim by = letter.EndBaseLine.Y - letter.StartBaseLine.Y
                Dim bl = Math.Sqrt(bx * bx + by * by)
                If bl < 0.000001 Then Continue For
                Dim dx = bx / bl, dy = by / bl
                If Math.Abs(dx * uy - dy * ux) > 0.09 Then Continue For
                Dim px = letter.StartBaseLine.X - mark.X1, py = letter.StartBaseLine.Y - mark.Y1
                Dim along = px * ux + py * uy, across = -px * uy + py * ux
                If along < -150 OrElse along > len + 150 OrElse Math.Abs(across) > 40 Then Continue For
                picked.Add((letter.StartBaseLine.X * dx + letter.StartBaseLine.Y * dy, letter.Value))
            Next
            Dim text = String.Join(" ", picked.OrderBy(Function(p) p.Order).Select(Function(p) p.Text))
            ' Tähed on tühikutega eraldatud: eemalda tühikud numbrite ja sõnade seest, jäta regulaaravaldisele lihtne kuju.
            Dim compact = text.Replace(" ", "")
            Dim m = NotePattern.Match(compact)
            If Not m.Success Then Continue For
            mark.Angle = Num(m.Groups("a").Value)
            mark.Up = m.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase)
            mark.Radius = Num(m.Groups("r").Value)
            found += 1
        Next
        If found <> Marks.Count Then Notes.Add("PDF-is on " & Marks.Count.ToString(CultureInfo.InvariantCulture) & " paindejoont, aga " & found.ToString(CultureInfo.InvariantCulture) & " nurgamärget (DOWN/UP).")
    End Sub

    Private Shared Function DistanceToSegment(px As Double, py As Double, m As PdfBendMark) As Double
        Dim dx = m.X2 - m.X1, dy = m.Y2 - m.Y1
        Dim len2 = dx * dx + dy * dy
        Dim t = If(len2 < 0.000001, 0, Math.Max(0, Math.Min(1, ((px - m.X1) * dx + (py - m.Y1) * dy) / len2)))
        Return Math.Sqrt((px - (m.X1 + t * dx)) ^ 2 + (py - (m.Y1 + t * dy)) ^ 2)
    End Function

    ' Lahtilaotuse vaade: mustade pidevjoonte kogum (ühendatud, kui kastid puutuvad), mille sisse kõik paindejoonte otsad jäävad.
    Private Sub FindBox(solid As List(Of Cluster))
        ' Väliskontuur on paks (1,1 pt), mõõdu- ja raamijooned õhukesed: paksudest tuleb täpne vaade, õhukestega ühenduks terve leht.
        If Not TryBox(solid.Where(Function(c) c.Thick).ToList()) Then
            If Not TryBox(solid) Then Notes.Add("PDF-ist ei leitud lahtilaotuse vaadet, mis sisaldaks kõiki paindejooni.")
        End If
    End Sub

    Private Function TryBox(solid As List(Of Cluster)) As Boolean
        Dim groups As New List(Of Cluster)
        For Each item In solid
            groups.Add(New Cluster With {.MinX = item.MinX, .MinY = item.MinY, .MaxX = item.MaxX, .MaxY = item.MaxY})
        Next
        Const gap As Double = 2
        Dim merged = True
        While merged
            merged = False
            For i = 0 To groups.Count - 2
                For j = groups.Count - 1 To i + 1 Step -1
                    Dim a = groups(i), b = groups(j)
                    If a.MinX - gap <= b.MaxX AndAlso b.MinX - gap <= a.MaxX AndAlso a.MinY - gap <= b.MaxY AndAlso b.MinY - gap <= a.MaxY Then
                        a.MinX = Math.Min(a.MinX, b.MinX) : a.MaxX = Math.Max(a.MaxX, b.MaxX)
                        a.MinY = Math.Min(a.MinY, b.MinY) : a.MaxY = Math.Max(a.MaxY, b.MaxY)
                        groups.RemoveAt(j)
                        merged = True
                    End If
                Next
            Next
        End While
        Dim tol = 3.0
        Dim best = groups.Where(Function(g) Marks.All(Function(m) Inside(g, m.X1, m.Y1, tol) AndAlso Inside(g, m.X2, m.Y2, tol))).
            OrderBy(Function(g) (g.MaxX - g.MinX) * (g.MaxY - g.MinY)).FirstOrDefault()
        If best Is Nothing Then Return False
        HasBox = True
        BoxMinX = best.MinX : BoxMinY = best.MinY : BoxMaxX = best.MaxX : BoxMaxY = best.MaxY
        Return True
    End Function

    Private Shared Function Inside(g As Cluster, x As Double, y As Double, tol As Double) As Boolean
        Return x >= g.MinX - tol AndAlso x <= g.MaxX + tol AndAlso y >= g.MinY - tol AndAlso y <= g.MaxY + tol
    End Function
End Class
