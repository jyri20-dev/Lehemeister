Imports System.Globalization
Imports System.Text.RegularExpressions
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Core
Imports netDxf
Imports netDxf.Entities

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
        Public Width As Double
    End Class

    ' Pidevjoonega musta kontuuri tükk (PDF-i punktides, kaared punktide vahel kõverusena) lahtilaotuse lõikekontuuri jaoks.
    Private Class Outline
        Public Vertices As List(Of (X As Double, Y As Double, Bulge As Double))
        Public Points As List(Of (X As Double, Y As Double))
        Public Closed As Boolean
        Public Width As Double
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
    End Class

    Private ReadOnly outlines As New List(Of Outline)
    ' Lehe mõõdud (pt), lühem ja pikem külg: lehe raami äratundmiseks.
    Private pageShort, pageLong As Double
    Private boxFromThick As Boolean
    Private boxMembers As List(Of Outline)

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
            result.pageShort = Math.Min(page.Width, page.Height) : result.pageLong = Math.Max(page.Width, page.Height)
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
                                                    .Width = CDbl(p.LineWidth)})
                        Dim vertices As New List(Of (X As Double, Y As Double, Bulge As Double))
                        Dim exact = PdfImporter.Flatten(subpath, 1.0, 0.02, vertices)
                        If exact.Count >= 2 Then
                            Dim ends = Function(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) Math.Abs(a.X - b.X) < 0.02 AndAlso Math.Abs(a.Y - b.Y) < 0.02
                            Dim closed = subpath.IsClosed() OrElse (exact.Count >= 3 AndAlso ends(exact(0), exact.Last()))
                            If closed AndAlso exact.Count > 1 AndAlso ends(exact(0), exact.Last()) Then exact.RemoveAt(exact.Count - 1)
                            If closed AndAlso vertices.Count > 1 AndAlso ends((vertices(0).X, vertices(0).Y), (vertices.Last().X, vertices.Last().Y)) Then vertices.RemoveAt(vertices.Count - 1)
                            result.outlines.Add(New Outline With {.Vertices = vertices, .Points = exact, .Closed = closed, .Width = CDbl(p.LineWidth),
                                .MinX = exact.Min(Function(q) q.X), .MaxX = exact.Max(Function(q) q.X), .MinY = exact.Min(Function(q) q.Y), .MaxY = exact.Max(Function(q) q.Y)})
                        End If
                    End If
                Next
            Next
            For Each s In MergeCollinear(bendLines)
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
            Dim picked As New List(Of (Order As Double, Text As String, Across As Double))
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
                picked.Add((letter.StartBaseLine.X * dx + letter.StartBaseLine.Y * dy, letter.Value, across))
            Next
            ' Märge on üks tekstirida: tähed rühmitatakse alusjoone kauguse järgi paindejoonest (lähedal olev mõõdunumber, nt 80,
            ' ei tohi märkele "R 8" külge jääda → "R880"). Proovitakse ridu paindejoonele lähimast alates.
            Dim rows As New List(Of List(Of (Order As Double, Text As String, Across As Double)))
            For Each item In picked.OrderBy(Function(q) q.Across)
                If rows.Count > 0 AndAlso Math.Abs(item.Across - rows.Last().Last().Across) <= 2.5 Then
                    rows.Last().Add(item)
                Else
                    rows.Add(New List(Of (Order As Double, Text As String, Across As Double)) From {item})
                End If
            Next
            Dim m As Match = Nothing
            For Each row In rows.OrderBy(Function(r) Math.Abs(r.Average(Function(q) q.Across)))
                ' Tähed järjestatakse lugemissuunas ja liidetakse ilma tühikuteta: regulaaravaldisele lihtne kuju.
                Dim compact = String.Concat(row.OrderBy(Function(q) q.Order).Select(Function(q) q.Text))
                Dim candidate = NotePattern.Match(compact)
                If candidate.Success Then
                    m = candidate
                    Exit For
                End If
            Next
            If m Is Nothing Then Continue For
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
        If TryBox(solid.Where(Function(c) c.Width >= 1.0).ToList()) Then
            boxMembers = outlines.Where(Function(o) o.Width >= 1.0 AndAlso o.MinX >= BoxMinX - 1.5 AndAlso o.MaxX <= BoxMaxX + 1.5 AndAlso
                                                   o.MinY >= BoxMinY - 1.5 AndAlso o.MaxY <= BoxMaxY + 1.5).ToList()
            boxFromThick = True
        Else
            ' Õhemad nähtavad jooned (nt 0,71 pt, ORFER): vaade on omavahel puutuvate sama paksusega joonte kogum koos selle sees
            ' olevate avadega. Paksusi proovitakse paksemast alates; lehe raam (üle 90% lehe laiusest/kõrgusest) ei ole vaade.
            Dim widths = outlines.Select(Function(o) Math.Round(o.Width, 2)).Distinct().OrderByDescending(Function(w) w).ToList()
            ' Õhemaid kui üks paksus: kõige õhem on mõõdu- või abijoon. Ainult üks paksus: see ongi nähtav joon.
            For Each w In If(widths.Count > 1, widths.Take(widths.Count - 1), widths)
                If TryOutlineBox(w) Then
                    boxFromThick = True
                    Exit For
                End If
            Next
            If Not boxFromThick AndAlso Not TryBox(solid) Then Notes.Add("PDF-ist ei leitud lahtilaotuse vaadet, mis sisaldaks kõiki paindejooni.")
        End If
        If HasBox Then MergeSplitLines()
        ' Märkmete arv ainult lahtilaotuse vaate joontest (teiste vaadete jooned on eemaldatud).
        Notes.RemoveAll(Function(n) n.Contains(" paindejoont, aga "))
        Dim noted = Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).Count()
        If noted <> Marks.Count Then Notes.Add("PDF-is on " & Marks.Count.ToString(CultureInfo.InvariantCulture) & " paindejoont, aga " & noted.ToString(CultureInfo.InvariantCulture) & " nurgamärget (DOWN/UP).")
    End Sub

    Private Function TryOutlineBox(minWidth As Double) As Boolean
        If outlines.Count = 0 Then Return False
        ' Lehe raam katab lehte mõlemas suunas; vaade võib olla teiste joonte ulatusega sama kõrge (külgvaade kõrval), see ei ole raam.
        Dim isFrame = Function(o As Outline) As Boolean
                          Dim a = Math.Min(o.MaxX - o.MinX, o.MaxY - o.MinY), b = Math.Max(o.MaxX - o.MinX, o.MaxY - o.MinY)
                          Return pageShort > 0 AndAlso a >= 0.8 * pageShort AndAlso b >= 0.8 * pageLong
                      End Function
        Dim items = outlines.Where(Function(o) o.Width >= minWidth - 0.01 AndAlso Not isFrame(o)).ToList()
        If items.Count = 0 Then Return False
        Dim parent = Enumerable.Range(0, items.Count).ToArray()
        Dim find As Func(Of Integer, Integer) = Function(i)
                                                     While parent(i) <> i
                                                         parent(i) = parent(parent(i))
                                                         i = parent(i)
                                                     End While
                                                     Return i
                                                 End Function
        Const touch As Double = 1.5
        For i = 0 To items.Count - 2
            For j = i + 1 To items.Count - 1
                Dim a = items(i), b = items(j)
                If a.MinX - touch > b.MaxX OrElse b.MinX - touch > a.MaxX OrElse a.MinY - touch > b.MaxY OrElse b.MinY - touch > a.MaxY Then Continue For
                If Touches(a, b, touch) Then parent(find(i)) = find(j)
            Next
        Next
        Dim groups = Enumerable.Range(0, items.Count).GroupBy(Function(i) find(i)).Select(Function(g) g.Select(Function(i) items(i)).ToList()).ToList()
        Dim boxOf = Function(g As List(Of Outline)) (MinX:=g.Min(Function(o) o.MinX), MinY:=g.Min(Function(o) o.MinY), MaxX:=g.Max(Function(o) o.MaxX), MaxY:=g.Max(Function(o) o.MaxY))
        Dim noted = Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).ToList()
        If noted.Count = 0 Then Return False
        Const tol As Double = 3
        Dim best As List(Of Outline) = Nothing
        Dim bestArea = Double.MaxValue
        For Each g In groups
            Dim b = boxOf(g)
            If Not noted.All(Function(m) m.X1 >= b.MinX - tol AndAlso m.X1 <= b.MaxX + tol AndAlso m.X2 >= b.MinX - tol AndAlso m.X2 <= b.MaxX + tol AndAlso
                                         m.Y1 >= b.MinY - tol AndAlso m.Y1 <= b.MaxY + tol AndAlso m.Y2 >= b.MinY - tol AndAlso m.Y2 <= b.MaxY + tol) Then Continue For
            Dim area = (b.MaxX - b.MinX) * (b.MaxY - b.MinY)
            If area < bestArea Then
                best = g
                bestArea = area
            End If
        Next
        If best Is Nothing Then Return False
        Dim box = boxOf(best)
        ' Avad ja väljalõiked on vaate sees eraldi kogumid.
        Dim members = groups.Where(Function(g)
                                        Dim b = boxOf(g)
                                        Return b.MinX >= box.MinX - 0.5 AndAlso b.MaxX <= box.MaxX + 0.5 AndAlso b.MinY >= box.MinY - 0.5 AndAlso b.MaxY <= box.MaxY + 0.5
                                    End Function).SelectMany(Function(g) g).ToList()
        HasBox = True
        BoxMinX = box.MinX : BoxMinY = box.MinY : BoxMaxX = box.MaxX : BoxMaxY = box.MaxY
        boxMembers = members
        Dim outside = Marks.Where(Function(m) Not (m.X1 >= box.MinX - tol AndAlso m.X1 <= box.MaxX + tol AndAlso m.X2 >= box.MinX - tol AndAlso m.X2 <= box.MaxX + tol AndAlso
                                                   m.Y1 >= box.MinY - tol AndAlso m.Y1 <= box.MaxY + tol AndAlso m.Y2 >= box.MinY - tol AndAlso m.Y2 <= box.MaxY + tol)).ToList()
        For Each m In outside
            Marks.Remove(m)
        Next
        If outside.Count > 0 Then Notes.Add(outside.Count.ToString(CultureInfo.InvariantCulture) & " halli katkendjoont teistes vaadetes jäeti kõrvale.")
        Return True
    End Function

    Private Shared Function Touches(a As Outline, b As Outline, tol As Double) As Boolean
        For Each p In a.Points
            If NearPolyline(p, b, tol) Then Return True
        Next
        For Each p In b.Points
            If NearPolyline(p, a, tol) Then Return True
        Next
        Return False
    End Function

    Private Shared Function NearPolyline(p As (X As Double, Y As Double), o As Outline, tol As Double) As Boolean
        Dim n = o.Points.Count
        Dim last = If(o.Closed, n, n - 1)
        For i = 0 To last - 1
            Dim a = o.Points(i), b = o.Points((i + 1) Mod n)
            Dim dx = b.X - a.X, dy = b.Y - a.Y
            Dim len2 = dx * dx + dy * dy
            Dim t = If(len2 < 0.000001, 0, Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2)))
            If (p.X - (a.X + t * dx)) ^ 2 + (p.Y - (a.Y + t * dy)) ^ 2 <= tol * tol Then Return True
        Next
        Return n = 1 AndAlso (p.X - o.Points(0).X) ^ 2 + (p.Y - o.Points(0).Y) ^ 2 <= tol * tol
    End Function

    ' Lahtilaotuse vaates on paindejoon sageli kahes osas (märke tekst on vahel): samal sirgel olevad jooned on üks paine,
    ' kui neil ei ole erinevat märget. Märge jääb liidetud joonele.
    Private Sub MergeSplitLines()
        Dim merged = True
        While merged
            merged = False
            For i = 0 To Marks.Count - 2
                For j = Marks.Count - 1 To i + 1 Step -1
                    Dim a = Marks(i), b = Marks(j)
                    If Not Double.IsNaN(a.Angle) AndAlso Not Double.IsNaN(b.Angle) AndAlso
                        (Math.Abs(a.Angle - b.Angle) > 0.01 OrElse a.Up <> b.Up OrElse Math.Abs(a.Radius - b.Radius) > 0.01) Then Continue For
                    Dim la = a.Length, lb = b.Length
                    If la < 0.001 OrElse lb < 0.001 Then Continue For
                    Dim ux = (a.X2 - a.X1) / la, uy = (a.Y2 - a.Y1) / la
                    If Math.Abs(((b.X2 - b.X1) / lb) * uy - ((b.Y2 - b.Y1) / lb) * ux) > 0.02 Then Continue For
                    If Math.Abs(-(b.X1 - a.X1) * uy + (b.Y1 - a.Y1) * ux) > 0.8 OrElse Math.Abs(-(b.X2 - a.X1) * uy + (b.Y2 - a.Y1) * ux) > 0.8 Then Continue For
                    Dim b1 = (b.X1 - a.X1) * ux + (b.Y1 - a.Y1) * uy, b2 = (b.X2 - a.X1) * ux + (b.Y2 - a.Y1) * uy
                    Dim lo = Math.Min(0, Math.Min(b1, b2)), hi = Math.Max(la, Math.Max(b1, b2))
                    Dim x0 = a.X1, y0 = a.Y1
                    a.X1 = x0 + ux * lo : a.Y1 = y0 + uy * lo : a.X2 = x0 + ux * hi : a.Y2 = y0 + uy * hi
                    If Double.IsNaN(a.Angle) Then
                        a.Angle = b.Angle : a.Up = b.Up : a.Radius = b.Radius
                    End If
                    Marks.RemoveAt(j)
                    merged = True
                Next
            Next
        End While
    End Sub

    ' Sama paindejoon on PDF-is sageli mitu korda (katkendjoone osad, kaks kihti või vastassuunas): rööpsed, samal sirgel
    ' ja kattuvad (või kuni 3 pt vahega) lõigud liidetakse üheks.
    Private Shared Function MergeCollinear(lines As List(Of Seg)) As List(Of Seg)
        Dim result = lines.Select(Function(l) New Seg With {.X1 = l.X1, .Y1 = l.Y1, .X2 = l.X2, .Y2 = l.Y2}).ToList()
        Dim merged = True
        While merged
            merged = False
            For i = 0 To result.Count - 2
                For j = result.Count - 1 To i + 1 Step -1
                    Dim a = result(i), b = result(j)
                    Dim la = Math.Sqrt((a.X2 - a.X1) ^ 2 + (a.Y2 - a.Y1) ^ 2)
                    Dim lb = Math.Sqrt((b.X2 - b.X1) ^ 2 + (b.Y2 - b.Y1) ^ 2)
                    If la < 0.001 OrElse lb < 0.001 Then Continue For
                    Dim ux = (a.X2 - a.X1) / la, uy = (a.Y2 - a.Y1) / la
                    If Math.Abs(((b.X2 - b.X1) / lb) * uy - ((b.Y2 - b.Y1) / lb) * ux) > 0.02 Then Continue For
                    Dim off1 = Math.Abs(-(b.X1 - a.X1) * uy + (b.Y1 - a.Y1) * ux), off2 = Math.Abs(-(b.X2 - a.X1) * uy + (b.Y2 - a.Y1) * ux)
                    If off1 > 0.8 OrElse off2 > 0.8 Then Continue For
                    Dim b1 = (b.X1 - a.X1) * ux + (b.Y1 - a.Y1) * uy, b2 = (b.X2 - a.X1) * ux + (b.Y2 - a.Y1) * uy
                    If Math.Min(b1, b2) > la + 3 OrElse Math.Max(b1, b2) < -3 Then Continue For
                    Dim lo = Math.Min(0, Math.Min(b1, b2)), hi = Math.Max(la, Math.Max(b1, b2))
                    Dim x0 = a.X1, y0 = a.Y1
                    a.X1 = x0 + ux * lo : a.Y1 = y0 + uy * lo : a.X2 = x0 + ux * hi : a.Y2 = y0 + uy * hi
                    result.RemoveAt(j)
                    merged = True
                Next
            Next
        End While
        Return result
    End Function

    ''' <summary>Lahtilaotuse vaate mõõtkava (mm PDF-i punkti kohta). Tükiloendi laotuse mõõt (PL8 767x464.7) on täpsem kui
    ''' nurgatempli mõõtkava: seda kasutatakse, kui mõlemad küljed annavad sama teguri ja see on mõõtkavaga 5% piires (või
    ''' mõõtkava pole). NaN, kui kumbagi ei ole.</summary>
    Public Function ViewScale(drawingScale As Double, flatLength As Double, flatWidth As Double) As Double
        Dim fromText = If(Double.IsFinite(drawingScale) AndAlso drawingScale > 0, drawingScale * 25.4 / 72, Double.NaN)
        If Not HasBox Then Return fromText
        Dim w = BoxMaxX - BoxMinX, h = BoxMaxY - BoxMinY
        If flatLength > 0 AndAlso flatWidth > 0 AndAlso w > 1 AndAlso h > 1 Then
            Dim a = flatLength / Math.Max(w, h), b = flatWidth / Math.Min(w, h)
            Dim plate = (a + b) / 2
            If Math.Abs(a - b) / plate < 0.01 AndAlso (Double.IsNaN(fromText) OrElse Math.Abs(plate - fromText) / fromText < 0.05) Then Return plate
        End If
        Return fromText
    End Function

    ''' <summary>Lahtilaotuse vaate lõikekontuur ja avad millimeetrites (vaate kasti vasak alumine nurk = 0,0): kasti sees olevad
    ''' vaate joonepaksusega mustad pidevjooned. Nothing, kui vaade ei tulnud paksudest joontest (siis ei saa lõikejooni mõõtjoontest eristada).
    ''' Ringid jäävad ringideks, kaared kõverusena. scaleMm = mm PDF-i punkti kohta (paberi mõõt × joonise mõõtkava).</summary>
    Public Function ViewDocument(scaleMm As Double) As DxfDocument
        If Not HasBox OrElse Not boxFromThick OrElse Not (scaleMm > 0) Then Return Nothing
        Dim inside = boxMembers
        If inside Is Nothing OrElse inside.Count = 0 Then Return Nothing
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        Dim seen As New HashSet(Of String)
        For Each o In inside
            ' Sama joon kaks korda (nt täide + kontuur) → üks kord.
            Dim key = String.Join(";", o.Points.Select(Function(q) Math.Round(q.X, 1).ToString(CultureInfo.InvariantCulture) & "," & Math.Round(q.Y, 1).ToString(CultureInfo.InvariantCulture)).OrderBy(Function(t) t, StringComparer.Ordinal))
            If Not seen.Add(key) Then Continue For
            If o.Closed AndAlso o.Points.Count >= 8 Then
                Dim circle = RasterVectorizer.FitCircle(o.Points, 0.01)
                If circle.HasValue Then
                    document.Entities.Add(New Circle(New Vector2((circle.Value.X - BoxMinX) * scaleMm, (circle.Value.Y - BoxMinY) * scaleMm), circle.Value.R * scaleMm))
                    Continue For
                End If
            End If
            Dim vertices = If(o.Vertices.Count >= 2, o.Vertices, o.Points.Select(Function(q) (X:=q.X, Y:=q.Y, Bulge:=0.0)).ToList())
            document.Entities.Add(New Polyline2D(vertices.Select(Function(v) New Polyline2DVertex((v.X - BoxMinX) * scaleMm, (v.Y - BoxMinY) * scaleMm, v.Bulge)), o.Closed))
        Next
        Return document
    End Function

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
        If best Is Nothing Then
            ' Halle katkendjooni on ka teistes vaadetes (külgvaade, 3D-pilt): lahtilaotus on vaade, kus on kõik DOWN/UP märkega
            ' paindejooned; teiste vaadete jooned jäetakse kõrvale (kasutaja 15.12.2026, PDF-laotused).
            Dim noted = Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).ToList()
            If noted.Count = 0 Then Return False
            best = groups.Where(Function(g) noted.All(Function(m) Inside(g, m.X1, m.Y1, tol) AndAlso Inside(g, m.X2, m.Y2, tol))).
                OrderBy(Function(g) (g.MaxX - g.MinX) * (g.MaxY - g.MinY)).FirstOrDefault()
            If best Is Nothing Then Return False
            Dim box = best
            Dim outside = Marks.Where(Function(m) Not (Inside(box, m.X1, m.Y1, tol) AndAlso Inside(box, m.X2, m.Y2, tol))).ToList()
            For Each m In outside
                Marks.Remove(m)
            Next
            Notes.Add(outside.Count.ToString(CultureInfo.InvariantCulture) & " halli katkendjoont teistes vaadetes jäeti kõrvale.")
        End If
        HasBox = True
        BoxMinX = best.MinX : BoxMinY = best.MinY : BoxMaxX = best.MaxX : BoxMaxY = best.MaxY
        Return True
    End Function

    Private Shared Function Inside(g As Cluster, x As Double, y As Double, tol As Double) As Boolean
        Return x >= g.MinX - tol AndAlso x <= g.MaxX + tol AndAlso y >= g.MinY - tol AndAlso y <= g.MaxY + tol
    End Function
End Class
