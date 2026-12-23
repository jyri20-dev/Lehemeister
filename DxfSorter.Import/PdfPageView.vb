Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Content

''' <summary>
''' 1.20.0 (kasutaja 23.12.2026: vestluses avatud PDF-ist ei saanud midagi lugeda, pildina tehtud vaated puudusid ja jooned olid
''' heledad): PDF-i lehekülg vaatamiseks nii, nagu PDF-is on. Lehe pildid (CAD-i mustandkvaliteediga vaated, skaneeritud leht),
''' jooned ja täited oma värvi ja jämedusega ning tekst oma kohal ja suuruses. Koordinaadid punktides, nullpunkt lehe vasak
''' alumine nurk nii, nagu lehte vaadatakse. Ainult andmed; pildiks joonistab programm (PdfPagePicture).
''' </summary>
Public NotInheritable Class PdfPageView
    Public NotInheritable Class Shape
        ''' <summary>Alamteed (iga oma punktidega) ja kas alamtee on suletud.</summary>
        Public ReadOnly Property Figures As New List(Of List(Of (X As Double, Y As Double)))
        Public ReadOnly Property Closed As New List(Of Boolean)
        Public Property Stroked As Boolean
        Public Property Filled As Boolean
        Public Property EvenOdd As Boolean
        Public Property Width As Double
        ''' <summary>Katkendjoone muster punktides; Nothing = pidevjoon.</summary>
        Public Property Dashes As Double()
        Public Property StrokeRed As Integer
        Public Property StrokeGreen As Integer
        Public Property StrokeBlue As Integer
        Public Property FillRed As Integer
        Public Property FillGreen As Integer
        Public Property FillBlue As Integer
    End Class

    Public NotInheritable Class Picture
        ''' <summary>PNG- või JPEG-fail baitidena.</summary>
        Public Property Data As Byte()
        Public Property Left As Double
        Public Property Bottom As Double
        Public Property Width As Double
        Public Property Height As Double
    End Class

    Public NotInheritable Class TextRun
        Public Property Text As String
        ''' <summary>Alusjoone algus ja lõpp.</summary>
        Public Property X As Double
        Public Property Y As Double
        Public Property EndX As Double
        Public Property EndY As Double
        Public Property Size As Double
        Public Property Red As Integer
        Public Property Green As Integer
        Public Property Blue As Integer
    End Class

    Public Property Width As Double
    Public Property Height As Double
    Public ReadOnly Property Pictures As New List(Of Picture)
    Public ReadOnly Property Shapes As New List(Of Shape)
    Public ReadOnly Property Texts As New List(Of TextRun)

    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return Pictures.Count = 0 AndAlso Shapes.Count = 0 AndAlso Texts.Count = 0
        End Get
    End Property

    Private Sub New()
    End Sub

    Private Const MaxShapes As Integer = 150000

    Public Shared Function Read(path As String, pageNumber As Integer) As PdfPageView
        Using document = PdfDocument.Open(path)
            If pageNumber < 1 OrElse pageNumber > document.NumberOfPages Then Throw New ArgumentException($"PDF-is on {document.NumberOfPages} lehte, küsiti lehte {pageNumber}.")
            Dim page = document.GetPage(pageNumber)
            Dim view As New PdfPageView With {.Width = page.Width, .Height = page.Height}
            If Not (view.Width > 0 AndAlso view.Height > 0) Then Throw New IO.InvalidDataException("PDF-i lehel ei ole mõõtu.")
            view.ReadPictures(page)
            view.ReadShapes(page)
            view.ReadTexts(page)
            Return view
        End Using
    End Function

    Private Sub ReadPictures(page As Page)
        Dim images As List(Of IPdfImage)
        Try
            images = page.GetImages().ToList()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return
        End Try
        For Each image In images
            Try
                Dim box = image.BoundingBox
                If box.Width < 1 OrElse box.Height < 1 Then Continue For
                Dim data As Byte() = Nothing
                If Not image.TryGetPng(data) OrElse data Is Nothing OrElse data.Length = 0 Then
                    ' JPEG on PDF-is failina sees (DCTDecode): toorbaidid ongi JPEG.
                    Dim raw = image.RawBytes.ToArray()
                    If raw.Length < 4 OrElse raw(0) <> &HFF OrElse raw(1) <> &HD8 Then Continue For
                    data = raw
                End If
                Pictures.Add(New Picture With {.Data = data, .Left = Math.Min(box.Left, box.Right), .Bottom = Math.Min(box.Bottom, box.Top),
                                               .Width = Math.Abs(box.Right - box.Left), .Height = Math.Abs(box.Top - box.Bottom)})
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                ' Pilt, mida ei saa lahti võtta, jääb vahele; ülejäänud leht on ikka näha.
            End Try
        Next
    End Sub

    Private Shared Function Rgb(colour As Graphics.Colors.IColor, fallback As Integer) As (R As Integer, G As Integer, B As Integer)
        If colour Is Nothing Then Return (fallback, fallback, fallback)
        If TypeOf colour Is Graphics.Colors.PatternColor Then Return (150, 150, 150)
        Try
            Dim value = colour.ToRGBValues()
            Dim part = Function(v As Double) Math.Max(0, Math.Min(255, CInt(Math.Round(v * 255))))
            Return (part(CDbl(value.r)), part(CDbl(value.g)), part(CDbl(value.b)))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return (fallback, fallback, fallback)
        End Try
    End Function

    Private Sub ReadShapes(page As Page)
        For Each path In page.Paths
            If Shapes.Count >= MaxShapes Then Exit For
            If path.IsClipping OrElse Not (path.IsStroked OrElse path.IsFilled) Then Continue For
            Dim shape As New Shape With {.Stroked = path.IsStroked, .Filled = path.IsFilled, .Width = Math.Max(0, CDbl(path.LineWidth)),
                                         .EvenOdd = path.FillingRule = UglyToad.PdfPig.Core.FillingRule.EvenOdd}
            Dim stroke = Rgb(path.StrokeColor, 0), fill = Rgb(path.FillColor, 0)
            shape.StrokeRed = stroke.R : shape.StrokeGreen = stroke.G : shape.StrokeBlue = stroke.B
            shape.FillRed = fill.R : shape.FillGreen = fill.G : shape.FillBlue = fill.B
            ' Valge täide valgel lehel ei näita midagi, aga kataks pildina tehtud vaated (pildid joonistatakse enne).
            If shape.Filled AndAlso fill.R >= 250 AndAlso fill.G >= 250 AndAlso fill.B >= 250 Then shape.Filled = False
            If Not (shape.Stroked OrElse shape.Filled) Then Continue For
            If path.LineDashPattern.HasValue AndAlso path.LineDashPattern.Value.Array IsNot Nothing Then
                Dim dashes = path.LineDashPattern.Value.Array.Select(Function(v) CDbl(v)).Where(Function(v) v > 0).ToArray()
                If dashes.Length > 0 Then shape.Dashes = If(dashes.Length Mod 2 = 1, dashes.Concat(dashes).ToArray(), dashes)
            End If
            For Each subpath In path
                Dim points = PdfImporter.Flatten(subpath, 1.0, 0.08)
                If points.Count < 2 Then Continue For
                shape.Figures.Add(points)
                shape.Closed.Add(subpath.IsClosed())
            Next
            If shape.Figures.Count > 0 Then Shapes.Add(shape)
        Next
    End Sub

    Private Sub ReadTexts(page As Page)
        Dim words As IEnumerable(Of Word)
        Try
            words = page.GetWords().ToList()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return
        End Try
        For Each word In words
            If String.IsNullOrWhiteSpace(word.Text) OrElse word.Letters.Count = 0 Then Continue For
            Dim first = word.Letters(0), last = word.Letters(word.Letters.Count - 1)
            Dim size = word.Letters.Select(Function(l) l.PointSize).DefaultIfEmpty(0).Max()
            If Not (size > 0) Then size = Math.Max(1, word.BoundingBox.Height)
            Dim ink = Rgb(first.Color, 0)
            Texts.Add(New TextRun With {.Text = word.Text, .X = first.StartBaseLine.X, .Y = first.StartBaseLine.Y,
                                        .EndX = last.EndBaseLine.X, .EndY = last.EndBaseLine.Y, .Size = size,
                                        .Red = ink.R, .Green = ink.G, .Blue = ink.B})
        Next
    End Sub
End Class
