Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Content
Imports UglyToad.PdfPig.Core

Public Class PairedBendAxis
    Public Property Marks As Double()
    Public Property Angles As Double()
    Public Property Radius As Double
    Public Property FinishedWidth As Double
End Class

Public Class PairedBendPdf
    Public Property Thickness As Double
    Public Property Material As String
    Public Property X As PairedBendAxis
    Public Property Y As PairedBendAxis

    Private Structure Stroke
        Public Vertical As Boolean
        Public Across As Double
        Public Start As Double
        Public Finish As Double
    End Structure

    Private Class Label
        Public Vertical As Boolean
        Public Across As Double
        Public Start As Double
        Public Finish As Double
        Public Text As String
    End Class

    Private Class BendNote
        Public Label As Label
        Public Angle As Double
        Public Radius As Double
        Public Position As Double
    End Class

    Public Shared Function Load(path As String, width As Double, height As Double) As PairedBendPdf
        Using document = PdfDocument.Open(path)
            Dim results As New List(Of PairedBendPdf)
            Dim reason As String = ""
            For Each page In document.GetPages()
                Try
                    results.Add(ReadPage(page, width, height))
                Catch ex As InvalidDataException
                    reason = ex.Message
                End Try
            Next
            If results.Count <> 1 Then Throw New InvalidDataException(If(results.Count = 0, reason, "PDF-is leiti mitu DXF-iga sobivat laotust."))
            Return results(0)
        End Using
    End Function

    Private Shared Function ReadPage(page As Page, width As Double, height As Double) As PairedBendPdf
        Dim words = String.Join(" ", page.GetWords().Where(Function(word) word.TextOrientation = TextOrientation.Horizontal).Select(Function(word) word.Text))
        Dim scale = Regex.Match(words, "\bScale\s+1\s*:\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase)
        If Not scale.Success Then Throw New InvalidDataException("PDF-i kirjanurgast puudub mõõtkava (Scale 1:n).")
        Dim factor = Number(scale.Groups(1).Value) * PdfImporter.PointsToMm
        Dim plate = Regex.Match(words, "\b(?:Plate|Sheet|Leht)\s+(\d+(?:[.,]\d+)?)\s*[-–]\s*\d", RegexOptions.IgnoreCase)
        Dim gauge = If(plate.Success, plate, Regex.Match(words, "\b(?:t|thickness|paksus)\s*[:=]\s*(\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase))
        If Not gauge.Success Then Throw New InvalidDataException("PDF-i kirjanurgast ei leitud lehe paksust.")
        Dim thickness = Number(gauge.Groups(1).Value)
        If thickness <= 0 OrElse thickness > 50 Then Throw New InvalidDataException("PDF-i lehe paksus peab olema 0…50 mm.")
        Dim grade = Regex.Match(words, "\b(?:1\.\d{4}|S\d{3}[A-Z]{2}|DD11|DC01)\b", RegexOptions.IgnoreCase)
        Dim material = If(grade.Success, grade.Value.ToUpperInvariant(), If(Regex.IsMatch(words, "\bStainless\s+Steel\b", RegexOptions.IgnoreCase), "Stainless Steel", ""))
        Dim labels = ReadLabels(page.Letters)
        Dim notes As New List(Of BendNote)
        For Each label In labels
            Dim mark = Regex.Match(label.Text, "^(UP|DOWN)\s*(\d+(?:[.,]\d+)?)\s*°\s*R\s*(\d+(?:[.,]\d+)?)$", RegexOptions.IgnoreCase)
            If Not mark.Success Then Continue For
            Dim angle = Number(mark.Groups(2).Value)
            If angle < 1 OrElse angle > 179 Then Throw New InvalidDataException("PDF-i paindenurk peab olema vahemikus 1…179°.")
            notes.Add(New BendNote With {.Label = label, .Angle = If(mark.Groups(1).Value.Equals("UP", StringComparison.OrdinalIgnoreCase), angle, -angle),
                .Radius = Number(mark.Groups(3).Value)})
        Next
        Dim vertical = notes.Where(Function(note) note.Label.Vertical).ToList()
        Dim horizontal = notes.Where(Function(note) Not note.Label.Vertical).ToList()
        If vertical.Count <> 2 OrElse horizontal.Count <> 2 Then
            Throw New InvalidDataException("DXF-i ja PDF-i sidumiseks on vaja nelja karbipainet koos märgetega UP/DOWN, nurk ja R.")
        End If
        Dim strokes = ReadStrokes(page)
        For Each note In notes
            note.Position = FindMark(note.Label, strokes, If(note.Label.Vertical, height, width) / factor)
        Next
        Dim verticalPositions = vertical.Select(Function(note) note.Position).OrderBy(Function(position) position).ToArray()
        Dim horizontalPositions = horizontal.Select(Function(note) note.Position).OrderBy(Function(position) position).ToArray()
        Dim px = FindOutline(strokes, True, verticalPositions, horizontalPositions, width, factor)
        Dim py = FindOutline(strokes, False, horizontalPositions, verticalPositions, height, factor)
        Return New PairedBendPdf With {.Thickness = thickness, .Material = material,
            .X = ReadAxis(vertical, px, py, width, thickness, labels),
            .Y = ReadAxis(horizontal, py, px, height, thickness, labels)}
    End Function

    ' Pööratud tekst võib PDF-is olla üksikute tähtedena. Koonda need tegeliku baasjoone suuna järgi.
    Private Shared Function ReadLabels(letters As IReadOnlyList(Of Letter)) As List(Of Label)
        Dim runs = letters.Where(Function(letter) Not String.IsNullOrWhiteSpace(letter.Value)).
            Select(Function(letter)
                Dim a = letter.StartBaseLine, b = letter.EndBaseLine
                Dim vertical = Math.Abs(b.Y - a.Y) > Math.Abs(b.X - a.X)
                Return (Letter:=letter, Vertical:=vertical, Across:=If(vertical, a.X, a.Y),
                    Along:=If(vertical, a.Y, a.X), Direction:=If(If(vertical, b.Y - a.Y, b.X - a.X) < 0, -1, 1))
            End Function).GroupBy(Function(glyph) (glyph.Vertical, glyph.Direction, Math.Round(glyph.Across)))
        Dim labels As New List(Of Label)
        For Each run In runs
            Dim text As New StringBuilder
            Dim first = 0.0, previous = 0.0
            Dim across = run.Average(Function(glyph) glyph.Across)
            For Each glyph In run.OrderBy(Function(item) item.Along * run.Key.Direction)
                If text.Length > 0 AndAlso Math.Abs(glyph.Along - previous) > 16 Then
                    labels.Add(New Label With {.Vertical = run.Key.Vertical, .Across = across, .Start = Math.Min(first, previous),
                        .Finish = Math.Max(first, previous), .Text = text.ToString()})
                    text.Clear()
                End If
                If text.Length = 0 Then first = glyph.Along
                previous = glyph.Along
                text.Append(glyph.Letter.Value)
            Next
            If text.Length > 0 Then labels.Add(New Label With {.Vertical = run.Key.Vertical, .Across = across,
                .Start = Math.Min(first, previous), .Finish = Math.Max(first, previous), .Text = text.ToString()})
        Next
        Return labels
    End Function

    Private Shared Function ReadStrokes(page As Page) As List(Of Stroke)
        Dim strokes As New List(Of Stroke)
        For Each path In page.Paths
            If path.IsClipping OrElse Not path.IsStroked Then Continue For
            For Each subpath In path
                Dim start As PdfPoint? = Nothing, finish As PdfPoint? = Nothing
                For Each cmd In subpath.Commands
                    If TypeOf cmd Is PdfSubpath.Move Then
                        start = DirectCast(cmd, PdfSubpath.Move).Location
                        finish = start
                    ElseIf TypeOf cmd Is PdfSubpath.Line Then
                        Dim line = DirectCast(cmd, PdfSubpath.Line)
                        AddStroke(strokes, line.From, line.To)
                        finish = line.To
                    ElseIf TypeOf cmd Is PdfSubpath.BezierCurve Then
                        finish = DirectCast(cmd, PdfSubpath.BezierCurve).EndPoint
                    ElseIf TypeOf cmd Is PdfSubpath.Close AndAlso finish.HasValue AndAlso start.HasValue Then
                        AddStroke(strokes, finish.Value, start.Value)
                    End If
                Next
            Next
        Next
        Return strokes
    End Function

    Private Shared Sub AddStroke(strokes As List(Of Stroke), start As PdfPoint, finish As PdfPoint)
        Dim vertical = Math.Abs(finish.X - start.X) < 0.05
        If Not vertical AndAlso Math.Abs(finish.Y - start.Y) >= 0.05 Then Return
        Dim a = If(vertical, start.Y, start.X), b = If(vertical, finish.Y, finish.X)
        If Math.Abs(a - b) < 0.2 Then Return
        strokes.Add(New Stroke With {.Vertical = vertical, .Across = If(vertical, start.X, start.Y), .Start = Math.Min(a, b), .Finish = Math.Max(a, b)})
    End Sub

    Private Shared Function FindMark(note As Label, strokes As List(Of Stroke), paperLength As Double) As Double
        Dim centre = (note.Start + note.Finish) / 2
        Dim groups = strokes.Where(Function(s) s.Vertical = note.Vertical AndAlso Math.Abs(s.Across - note.Across) < 16).
            GroupBy(Function(s) Math.Round(s.Across, 1)).OrderBy(Function(group) Math.Abs(group.Key - note.Across))
        For Each group In groups
            Dim ordered = group.OrderBy(Function(s) s.Start).ToList()
            Dim first = ordered(0).Start, last = ordered(0).Finish
            For Each piece In ordered.Skip(1)
                If piece.Start > last + 12 Then
                    If ContainsNote(first, last, centre, paperLength) Then Return group.Average(Function(s) s.Across)
                    first = piece.Start
                End If
                last = Math.Max(last, piece.Finish)
            Next
            If ContainsNote(first, last, centre, paperLength) Then Return group.Average(Function(s) s.Across)
        Next
        Throw New InvalidDataException("PDF-i paindemärke kõrval ei leitud paindejoont.")
    End Function

    Private Shared Function ContainsNote(first As Double, last As Double, centre As Double, paperLength As Double) As Boolean
        Return centre >= first AndAlso centre <= last AndAlso last - first >= 0.35 * paperLength AndAlso last - first <= 1.04 * paperLength
    End Function

    Private Shared Function FindOutline(strokes As List(Of Stroke), vertical As Boolean, marks As Double(), other As Double(), length As Double, factor As Double) As Double()
        Dim centre = (other(0) + other(1)) / 2
        Dim sides = strokes.Where(Function(s) s.Vertical = vertical AndAlso s.Start < centre AndAlso s.Finish > centre AndAlso
            s.Finish - s.Start >= (other(1) - other(0)) * 0.45).Select(Function(s) s.Across).Distinct().ToList()
        Dim pairs = (From first In sides Where first < marks(0) - 0.5
                     From last In sides Where last > marks(1) + 0.5
                     Let errorMm = Math.Abs((last - first) * factor - length)
                     Where errorMm <= Math.Max(1, length * 0.004)
                     Order By errorMm
                     Select New Double() {first, last}).ToList()
        If pairs.Count = 0 Then Throw New InvalidDataException("PDF-i laotuse gabariit ei sobi DXF-i kontuuriga. Kontrolli, et mõlemad failid oleksid sama detaili kohta.")
        Return pairs(0)
    End Function

    Private Shared Function ReadAxis(notes As List(Of BendNote), bounds As Double(), otherBounds As Double(), length As Double, thickness As Double, labels As List(Of Label)) As PairedBendAxis
        notes.Sort(Function(a, b) a.Position.CompareTo(b.Position))
        Dim angle = notes(0).Angle, radius = notes(0).Radius
        If notes(1).Angle <> angle OrElse Math.Abs(notes(1).Radius - radius) > 0.01 OrElse radius <= 0 Then
            Throw New InvalidDataException("Automaatne sidumine vajab kummaski karbisuunas kahte sama nurga ja raadiusega painet samas suunas.")
        End If
        Dim marks = notes.Select(Function(note) (note.Position - bounds(0)) * length / (bounds(1) - bounds(0))).ToArray()
        Dim dimensions = labels.Where(Function(label) label.Vertical <> notes(0).Label.Vertical AndAlso
            Regex.IsMatch(label.Text, "^\d+(?:[.,]\d+)?$")).ToList()
        ' Kasuta paindejooneni märgitud mõõtu, kui see ühtib mõõtkavas loetud vahega.
        For i = 0 To 1
            Dim left = If(i = 0, bounds(0), notes(1).Position), right = If(i = 0, notes(0).Position, bounds(1))
            Dim offset = If(i = 0, marks(0), length - marks(1))
            Dim named = dimensions.Where(Function(label) (label.Start + label.Finish) / 2 > left AndAlso
                (label.Start + label.Finish) / 2 < right AndAlso label.Across > otherBounds(0) AndAlso label.Across < otherBounds(1)).
                Select(Function(label) Number(label.Text)).Where(Function(value) Math.Abs(value - offset) <= 0.65).Distinct().ToList()
            If named.Count = 1 Then marks(i) = If(i = 0, named(0), length - named(0))
        Next
        Dim outerRadius = radius + thickness
        Dim turn = Math.Abs(angle) * Math.PI / 180
        Dim coreSpan = marks(1) - marks(0)
        Dim slope = Math.Max(0, Math.Cos(turn))
        Dim projection = coreSpan + 2 * outerRadius * Math.Sin(Math.Min(turn, Math.PI / 2)) + (length - coreSpan) * slope
        Dim possible = dimensions.Where(Function(label) label.Across < otherBounds(0) OrElse label.Across > otherBounds(1) OrElse
            label.Finish < bounds(0) OrElse label.Start > bounds(1)).Select(Function(label) Number(label.Text)).
            Where(Function(value) value >= projection - (1 + slope) * turn * outerRadius - 0.08 AndAlso
                  value <= projection - (1 + slope) * turn * radius + 0.08).Distinct().ToList()
        If possible.Count <> 1 Then Throw New InvalidDataException("PDF-ist ei leitud üheselt painutatud karbi välisgabariiti.")
        Return New PairedBendAxis With {.Marks = marks, .Angles = notes.Select(Function(note) note.Angle).ToArray(), .Radius = radius, .FinishedWidth = possible(0)}
    End Function

    Private Shared Function Number(value As String) As Double
        Return Double.Parse(value.Replace(","c, "."c), CultureInfo.InvariantCulture)
    End Function
End Class
