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
    ''' <summary>Hall pidevjoon (SolidWorksi UP-paindejoon, 1.13.29): kehtib ainult koos oma DOWN/UP märkega.</summary>
    Friend Property SolidLine As Boolean
    ''' <summary>1.13.44: must kriips-punktjoon üksikutest lõikudest (Autodesk Inventori lahtilaotus): kehtib ainult koos DOWN/UP märkega.</summary>
    Friend Property BlackDashes As Boolean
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
    ''' <summary>1.18.0: lahtilaotuse vaade on PDF-is pilt (SolidWorksi mustandkvaliteediga vaade, kontuuril vektorjooni ei ole):
    ''' kast on loetud pildi tumedate pikslite järgi. Täpsus on umbes üks piksel (<see cref="BoxPixel"/> punkti).</summary>
    Public Property BoxFromImage As Boolean
    ''' <summary>Pildi ühe piksli suurus PDF-i punktides, kui kast on pildilt (<see cref="BoxFromImage"/>); muidu 0.</summary>
    Public Property BoxPixel As Double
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
    ' Lehe arvulised tekstid (mõõdunumbrid), lahtilaotuse vaate mõõtkava kontrolliks (1.13.30).
    Private ReadOnly pageNumbers As New List(Of Double)
    Private Shared ReadOnly NumberWord As New Regex("^\(?(?<n>\d+(?:[.,]\d+)?)\)?$", RegexOptions.CultureInvariant)
    Private boxFromThick As Boolean
    Private boxMembers As List(Of Outline)

    Private Shared Function Num(text As String) As Double
        Dim value As Double
        If Double.TryParse(text.Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Return Double.NaN
    End Function

    ''' <summary>Leht, millelt märked loeti (1-põhine).</summary>
    Public Property PageNumber As Integer = 1
    ''' <summary>Lahtilaotuse üldmõõdud vaate kõrval (viitemõõdud sulgudes, nt (2423.3) ja (876.6)), kui need klapivad vaate
    ''' kastiga: mm piki kasti x- ja y-telge. NaN, kui ei leitud.</summary>
    Public Property OverallX As Double = Double.NaN
    Public Property OverallY As Double = Double.NaN

    ''' <summary>pageNumber = 0: proovitakse esimesi lehti ja võetakse see, kus on lahtilaotuse vaade ja kõige rohkem märkega
    ''' paindejooni (kahe lehega joonis: 1. lehel painutamise vaated, 2. lehel lahtilaotus ehk PL). Märketa korral 1. leht.</summary>
    Public Shared Function Read(path As String, Optional pageNumber As Integer = 0) As PdfBendMarks
        Using document = PdfDocument.Open(path)
            If pageNumber > 0 Then
                If pageNumber > document.NumberOfPages Then Return New PdfBendMarks With {.PageNumber = pageNumber, .PageCount = document.NumberOfPages}
                Dim asked = ReadPage(document, pageNumber)
                asked.PageCount = document.NumberOfPages
                Return asked
            End If
            Dim first As PdfBendMarks = Nothing
            Dim best As PdfBendMarks = Nothing
            Dim bestScore = 0
            For number = 1 To Math.Min(document.NumberOfPages, 4)
                Dim candidate = ReadPage(document, number)
                If first Is Nothing Then first = candidate
                Dim noted = candidate.Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).Count()
                Dim score = If(noted = 0, 0, noted + If(candidate.HasBox, 1000, 0))
                If score > bestScore Then best = candidate : bestScore = score
            Next
            Dim chosen = If(best, If(first, New PdfBendMarks))
            ' 1.13.32: mitme lehega PDF-is öeldakse, milliselt lehelt märked loeti (leht valitakse automaatselt ja ainult esimese nelja seast).
            chosen.PageCount = document.NumberOfPages
            If chosen.PageCount > 1 Then chosen.Notes.Add(PageChoiceNote(chosen.PageCount, chosen.PageNumber, best IsNot Nothing))
            Return chosen
        End Using
    End Function

    ''' <summary>Lehtede arv PDF-is, millest märked loeti (1.13.32); 0, kui tulemus ei tulnud failist.</summary>
    Public Property PageCount As Integer

    ''' <summary>Märkus valitud lehe kohta mitme lehega PDF-is. hasMarks = False: märkega paindejooni ei leitud ühelgi vaadatud lehel.</summary>
    Public Shared Function PageChoiceNote(pageCount As Integer, pageNumber As Integer, hasMarks As Boolean) As String
        Dim examined = Math.Min(pageCount, 4)
        Dim text = "PDF-is on " & pageCount.ToString(CultureInfo.InvariantCulture) & " lehte: " &
            If(hasMarks, "paindemärked loeti lehelt " & pageNumber.ToString(CultureInfo.InvariantCulture),
               "märkega paindejooni ei leitud, näidatakse lehte " & pageNumber.ToString(CultureInfo.InvariantCulture)) & "."
        If pageCount > examined Then text &= " Vaadati ainult esimest " & examined.ToString(CultureInfo.InvariantCulture) & " lehte."
        Return text & " Kontrolli, et see on õige detaili leht."
    End Function

    Private Shared Function ReadPage(document As PdfDocument, pageNumber As Integer) As PdfBendMarks
        Dim result As New PdfBendMarks With {.PageNumber = pageNumber}
        Dim page = document.GetPage(pageNumber)
        result.pageShort = Math.Min(page.Width, page.Height) : result.pageLong = Math.Max(page.Width, page.Height)
        Try
            ' Pööratud mõõdud ("674.3" püsti) jagab vaikimisi sõnalõikaja üksikuteks numbriteks; lähima naabri lõikaja arvestab suunda.
            For Each word In page.GetWords(UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor.NearestNeighbourWordExtractor.Instance)
                Dim m = NumberWord.Match(word.Text)
                If m.Success Then result.pageNumbers.Add(Num(m.Groups("n").Value))
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            ' Sõnadeks jagamine ei õnnestunud: mõõtkava tuleb siis teistest allikatest.
        End Try
        ' CAD-i kihtidega PDF (Onshape/ODA: SHEETMETAL_BEND_LINES_UP/DOWN, tekst kõveratena): paindejooned ja suund kihist,
        ' märge kõveratekstist (PdfOutlineText), lõikekontuur kihilt Visible.
        Dim layered = PdfLayers.Read(document, page)
        If layered IsNot Nothing AndAlso layered.Any(Function(p) IsBendLayer(p.Layer)) Then
            result.ReadLayered(page, layered)
            Return result
        End If
        Dim bendLines As New List(Of Seg)
        ' SolidWorks joonistab UP-paindejoone halli pidevjoonena ja DOWN-joone halli katkendjoonena (kasutaja 19.12.2026, Z-ketta
        ' ühe kliendi PDF-id: 4 paindest leiti 2). Hall pidevjoon võib olla ka mõõtjoon, seega jääb see alles ainult siis,
        ' kui DOWN/UP märge on joone enda kõrval (AssignNotes).
        Dim solidGrey As New List(Of Seg)
        Dim solid As New List(Of Cluster)
        ' 1.13.44 (kasutaja 21.12.2026, Andritzi Inventori PDF-id): paindejoon on must kriips-punktjoon, mille iga kriips on eraldi
        ' lühike pidevjoon (kriipsumustrit ega halli värvi ei ole). Lühikesed mustad sirglõigud pannakse kõrvale; kui halle
        ' paindejooni ei leita, otsitakse neist samal sirgel vahedega järjestikuseid kriipse (DashChains). Ülejäänud on tavalised jooned.
        Dim darkShort As New List(Of (S As Seg, Width As Double, Path As PdfSubpath))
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
                ElseIf Not dashed AndAlso grey AndAlso pts.Count = 2 Then
                    Dim s As New Seg With {.X1 = pts(0).X, .Y1 = pts(0).Y, .X2 = pts(1).X, .Y2 = pts(1).Y}
                    Dim isNew = Not solidGrey.Any(Function(o) Math.Abs(o.X1 - s.X1) < 0.5 AndAlso Math.Abs(o.Y1 - s.Y1) < 0.5 AndAlso
                                                      Math.Abs(o.X2 - s.X2) < 0.5 AndAlso Math.Abs(o.Y2 - s.Y2) < 0.5)
                    If isNew AndAlso Math.Sqrt((s.X2 - s.X1) ^ 2 + (s.Y2 - s.Y1) ^ 2) > 5 Then solidGrey.Add(s)
                ElseIf Not dashed AndAlso dark AndAlso pts.Count = 2 AndAlso Math.Sqrt((pts(1).X - pts(0).X) ^ 2 + (pts(1).Y - pts(0).Y) ^ 2) < BlackDashMax Then
                    darkShort.Add((New Seg With {.X1 = pts(0).X, .Y1 = pts(0).Y, .X2 = pts(1).X, .Y2 = pts(1).Y}, CDbl(p.LineWidth), subpath))
                ElseIf Not dashed AndAlso dark Then
                    result.AddOutline(subpath, CDbl(p.LineWidth), solid)
                End If
            Next
        Next
        Dim chained As New HashSet(Of Integer)
        If bendLines.Count = 0 AndAlso solidGrey.Count = 0 Then
            For Each chain In DashChains(darkShort.Select(Function(d) (d.S, d.Width)).ToList())
                For Each index In chain.Members : chained.Add(index) : Next
                Dim mark As New PdfBendMark With {.X1 = chain.Line.X1, .Y1 = chain.Line.Y1, .X2 = chain.Line.X2, .Y2 = chain.Line.Y2, .BlackDashes = True}
                result.Marks.Add(mark)
                result.chainWidths(mark) = darkShort(chain.Members(0)).Width
            Next
        End If
        For i = 0 To darkShort.Count - 1
            If Not chained.Contains(i) Then result.AddOutline(darkShort(i).Path, darkShort(i).Width, solid)
        Next
        For Each s In MergeCollinear(bendLines)
            result.Marks.Add(New PdfBendMark With {.X1 = s.X1, .Y1 = s.Y1, .X2 = s.X2, .Y2 = s.Y2})
        Next
        Dim dashedMarks = result.Marks.ToList()
        For Each s In solidGrey
            ' Katkendjoonega samal kohal olev pidevjoon on sama paindejoon.
            Dim mark As New PdfBendMark With {.X1 = s.X1, .Y1 = s.Y1, .X2 = s.X2, .Y2 = s.Y2, .SolidLine = True}
            If dashedMarks.Any(Function(o) DistanceToSegment((s.X1 + s.X2) / 2, (s.Y1 + s.Y2) / 2, o) < 0.5) Then Continue For
            result.Marks.Add(mark)
        Next
        If result.Marks.Count = 0 Then
            result.Notes.Add("PDF-ist ei leitud halle paindejooni.")
            Return result
        End If
        result.AssignNotes(page)
        result.AssumeUnmarkedFlatPattern(page)
        result.Marks.RemoveAll(Function(m) (m.SolidLine OrElse m.BlackDashes) AndAlso Double.IsNaN(m.Angle))
        If result.Marks.Count = 0 Then
            result.Notes.Add("PDF-ist ei leitud halle paindejooni.")
            Return result
        End If
        result.FindBox(solid)
        result.TryImageBox(page)
        Return result
    End Function

    Private Function SpansPage(width As Double, height As Double) As Boolean
        Return pageShort > 0 AndAlso Math.Min(width, height) >= 0.8 * pageShort AndAlso Math.Max(width, height) >= 0.8 * pageLong
    End Function

    ' 1.18.0 (kasutaja 23.12.2026, vealogi: SolidWorksi PDF + DXF ei avanenud, "PDF-i lahtilaotuse vaate kuju ei klapi DXF-i
    ' kontuuriga"): mustandkvaliteediga vaated on PDF-is pildid, vektorina on ainult paindejooned, märked ja lehe raam. Vaate kastiks
    ' tuli lehe raam. Kui vektorjoontest kasti ei leitud (või see katab kogu lehe) ja kõik märkega paindejooned on ühe pildi peal,
    ' on vaate kast selle pildi tumedate pikslite ümbris (joone keskjooneni). Kontuuri pildist ei võeta: selleks on DXF.
    Private Sub TryImageBox(page As Content.Page)
        Dim noted = Marks.Where(Function(m) Not Double.IsNaN(m.Angle)).ToList()
        If noted.Count = 0 Then Return
        If HasBox AndAlso Not SpansPage(BoxMaxX - BoxMinX, BoxMaxY - BoxMinY) Then Return
        Const tol As Double = 3
        Dim images As List(Of Content.IPdfImage)
        Try
            images = page.GetImages().ToList()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return
        End Try
        For Each image In images.OrderBy(Function(i) i.BoundingBox.Width * i.BoundingBox.Height)
            Dim b = image.BoundingBox
            If image.WidthInSamples < 20 OrElse image.HeightInSamples < 20 OrElse b.Width < 10 OrElse b.Height < 10 Then Continue For
            ' Pööratud pilt ja kogu lehte kattev pilt (skaneeritud leht) ei ole vaade.
            If Math.Abs(b.Rotation) > 0.5 OrElse SpansPage(b.Width, b.Height) Then Continue For
            Dim holds = Function(x As Double, y As Double, minX As Double, minY As Double, maxX As Double, maxY As Double) x >= minX - tol AndAlso x <= maxX + tol AndAlso y >= minY - tol AndAlso y <= maxY + tol
            If Not noted.All(Function(m) holds(m.X1, m.Y1, b.Left, b.Bottom, b.Right, b.Top) AndAlso holds(m.X2, m.Y2, b.Left, b.Bottom, b.Right, b.Top)) Then Continue For
            Dim gray As GrayImage
            Try
                Dim png As Byte() = Nothing
                If Not image.TryGetPng(png) Then Continue For
                gray = GrayImage.ReadPng(png)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Continue For
            End Try
            Dim ink = InkBox(gray)
            If Not ink.Found Then Continue For
            Dim px = b.Width / gray.Width, py = b.Height / gray.Height
            ' Joone keskjoon: tumedate pikslite ümbris on joone välisserv, pool joone paksust jääb sissepoole.
            Dim left = b.Left + (ink.MinX + ink.LineX / 2) * px, right = b.Left + (ink.MaxX + 1 - ink.LineX / 2) * px
            Dim top = b.Top - (ink.MinY + ink.LineY / 2) * py, bottom = b.Top - (ink.MaxY + 1 - ink.LineY / 2) * py
            If right - left < 10 OrElse top - bottom < 10 Then Continue For
            If Not noted.All(Function(m) holds(m.X1, m.Y1, left, bottom, right, top) AndAlso holds(m.X2, m.Y2, left, bottom, right, top)) Then Continue For
            HasBox = True
            BoxMinX = left : BoxMinY = bottom : BoxMaxX = right : BoxMaxY = top
            BoxFromImage = True
            BoxPixel = Math.Max(px, py)
            boxFromThick = False
            boxMembers = New List(Of Outline)
            Dim outside = Marks.Where(Function(m) Not (holds(m.X1, m.Y1, left, bottom, right, top) AndAlso holds(m.X2, m.Y2, left, bottom, right, top))).ToList()
            For Each m In outside
                Marks.Remove(m)
            Next
            Notes.RemoveAll(Function(n) n.StartsWith("PDF-ist ei leitud lahtilaotuse vaadet", StringComparison.Ordinal))
            If outside.Count > 0 Then Notes.Add(outside.Count.ToString(CultureInfo.InvariantCulture) & " halli katkendjoont teistes vaadetes jäeti kõrvale.")
            Notes.Add("PDF-i lahtilaotuse vaade on pilt (mustandkvaliteediga vaade), mitte jooned: vaate asukoht on loetud pildilt (täpsus umbes " &
                      (BoxPixel * 25.4 / 72).ToString("0.0#", CultureInfo.InvariantCulture).Replace("."c, ","c) & " mm paberil).")
            Return
        Next
    End Sub

    ' Tumedate pikslite ümbris ja joone paksus pikslites (vasakust ja ülemisest servast algav tume jooks; mediaan). Täidetud kujundil
    ' (jooks üle 8 piksli ja üle 5 % pildist) on paksus 0: serv ongi kujundi piir.
    Private Shared Function InkBox(gray As GrayImage) As (Found As Boolean, MinX As Integer, MinY As Integer, MaxX As Integer, MaxY As Integer, LineX As Double, LineY As Double)
        Const dark As Integer = 128
        Dim minX = Integer.MaxValue, maxX = -1, minY = Integer.MaxValue, maxY = -1
        For y = 0 To gray.Height - 1
            For x = 0 To gray.Width - 1
                If gray.Pixel(x, y) < dark Then
                    If x < minX Then minX = x
                    If x > maxX Then maxX = x
                    If y < minY Then minY = y
                    If y > maxY Then maxY = y
                End If
            Next
        Next
        If maxX < 0 OrElse maxX - minX < 10 OrElse maxY - minY < 10 Then Return (False, 0, 0, 0, 0, 0.0, 0.0)
        Dim runsX As New List(Of Integer), runsY As New List(Of Integer)
        For y = minY To maxY
            If gray.Pixel(minX, y) >= dark AndAlso gray.Pixel(Math.Min(minX + 1, maxX), y) >= dark Then Continue For
            Dim x = If(gray.Pixel(minX, y) < dark, minX, minX + 1), run = 0
            While x <= maxX AndAlso gray.Pixel(x, y) < dark
                run += 1 : x += 1
            End While
            If run > 0 Then runsX.Add(run)
        Next
        For x = minX To maxX
            If gray.Pixel(x, minY) >= dark AndAlso gray.Pixel(x, Math.Min(minY + 1, maxY)) >= dark Then Continue For
            Dim y = If(gray.Pixel(x, minY) < dark, minY, minY + 1), run = 0
            While y <= maxY AndAlso gray.Pixel(x, y) < dark
                run += 1 : y += 1
            End While
            If run > 0 Then runsY.Add(run)
        Next
        Dim median = Function(values As List(Of Integer), size As Integer) As Double
                         If values.Count = 0 Then Return 1.0
                         values.Sort()
                         Dim m = values(values.Count \ 2)
                         Return If(m > 8 AndAlso m > 0.05 * size, 0.0, CDbl(m))
                     End Function
        Return (True, minX, minY, maxX, maxY, median(runsX, maxX - minX + 1), median(runsY, maxY - minY + 1))
    End Function

    ''' <summary>Lahtilaotuse vaate jooned PDF-i punktides murdjoontena (kinnisel joonel on esimene punkt lõpus korratud): vaate kuju
    ''' võrdlemiseks DXF-i kontuuriga (<see cref="PdfFlatPairing"/>). Tühi, kui vaade on pilt või kasti ei leitud.</summary>
    Public Function ViewPolylines() As List(Of IList(Of (X As Double, Y As Double)))
        Dim result As New List(Of IList(Of (X As Double, Y As Double)))
        If Not HasBox OrElse BoxFromImage Then Return result
        Dim members = If(boxMembers, outlines.Where(Function(o) o.MinX >= BoxMinX - 1.5 AndAlso o.MaxX <= BoxMaxX + 1.5 AndAlso
                                                        o.MinY >= BoxMinY - 1.5 AndAlso o.MaxY <= BoxMaxY + 1.5).ToList())
        For Each o In members
            If o.Points.Count < 2 Then Continue For
            Dim line = o.Points.ToList()
            If o.Closed Then line.Add(line(0))
            result.Add(line)
        Next
        Return result
    End Function

    ' 1.13.44: Inventori lahtilaotus ilma DOWN/UP märketa (kasutaja 21.12.2026, 1 painde L-detail: nurk ja raadius on ainult külgvaates).
    ' Ainult siis, kui lehel ei ole ühtki märget, leht on "Flat pattern" ja raadiuse tekst (R3) on lehel üks: õhemad mustad
    ' kriips-punktjooned (paksemad samasugused on varjatud servad teistes vaadetes) on 90° painded selle raadiusega. Suund on
    ' teadmata (alla). Seda öeldakse märkuses: kasutaja kontrollib joonisega.
    Private Sub AssumeUnmarkedFlatPattern(page As Content.Page)
        Dim chains = Marks.Where(Function(m) m.BlackDashes).ToList()
        If chains.Count = 0 OrElse Marks.Any(Function(m) Not Double.IsNaN(m.Angle)) Then Return
        Dim text = String.Concat(page.Letters.Select(Function(l) l.Value))
        If text.IndexOf("Flat pattern", StringComparison.OrdinalIgnoreCase) < 0 AndAlso text.IndexOf("Flatpattern", StringComparison.OrdinalIgnoreCase) < 0 Then Return
        Dim radii As New HashSet(Of Double)
        Try
            For Each word In page.GetWords(UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor.NearestNeighbourWordExtractor.Instance)
                Dim m = RadiusWord.Match(word.Text)
                If m.Success Then radii.Add(Num(m.Groups("r").Value))
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return
        End Try
        If radii.Count <> 1 Then
            Notes.Add("Paindejoone juures ei ole DOWN/UP märget ja joonisel ei ole üht kindlat raadiust (" & If(radii.Count = 0, "R puudub", String.Join(", ", radii.Select(Function(r) "R" & r.ToString(CultureInfo.InvariantCulture)))) & ").")
            Return
        End If
        Dim thinnest = chainWidths.Where(Function(entry) chains.Contains(entry.Key)).Select(Function(entry) entry.Value).DefaultIfEmpty(0).Min()
        Dim radius = radii.First()
        Dim count = 0
        For Each mark In chains
            Dim width As Double
            If chainWidths.TryGetValue(mark, width) AndAlso width > thinnest + 0.01 Then Continue For
            mark.Angle = 90 : mark.Up = False : mark.Radius = radius
            count += 1
        Next
        Notes.Add("Paindejoone juures ei ole DOWN/UP märget: " & count.ToString(CultureInfo.InvariantCulture) & " paindejoont loeti 90° painutuseks alla, raadius R" &
                  radius.ToString(CultureInfo.InvariantCulture) & " joonise tekstist. Kontrolli nurka ja suunda joonisega.")
    End Sub

    Private Shared ReadOnly RadiusWord As New Regex("^R\s?(?<r>\d+(?:[.,]\d+)?)$", RegexOptions.CultureInvariant)
    Private ReadOnly chainWidths As New Dictionary(Of PdfBendMark, Double)

    ' Must kriips-punktjoon: kriips kuni 15 pt, kriipsude vahe 0,5…4 pt (Inventor: kriips 12 ja 3 pt, punkt 0,4 pt, vahe ~1,6 pt),
    ' vähemalt 6 kriipsu ja 40 pt. Vahedeta järjestikused lõigud (0 pt) on pidevjoone tükid (raam), mitte kriipsud.
    Private Const BlackDashMax As Double = 15
    Private Const BlackDashGapMin As Double = 0.5
    Private Const BlackDashGapMax As Double = 4

    Private Shared Function DashChains(items As List(Of (S As Seg, Width As Double))) As List(Of (Line As Seg, Members As List(Of Integer)))
        Dim result As New List(Of (Line As Seg, Members As List(Of Integer)))
        Dim info As New List(Of (Index As Integer, Angle As Double, Offset As Double, T1 As Double, T2 As Double, Width As Double, Ux As Double, Uy As Double))
        For i = 0 To items.Count - 1
            Dim s = items(i).S
            Dim len = Math.Sqrt((s.X2 - s.X1) ^ 2 + (s.Y2 - s.Y1) ^ 2)
            If len < 0.2 Then Continue For
            Dim ux = (s.X2 - s.X1) / len, uy = (s.Y2 - s.Y1) / len
            If ux < -0.000001 OrElse (Math.Abs(ux) <= 0.000001 AndAlso uy < 0) Then ux = -ux : uy = -uy
            Dim t1 = s.X1 * ux + s.Y1 * uy, t2 = s.X2 * ux + s.Y2 * uy
            info.Add((i, Math.Atan2(uy, ux), -uy * s.X1 + ux * s.Y1, Math.Min(t1, t2), Math.Max(t1, t2), items(i).Width, ux, uy))
        Next
        Dim used As New HashSet(Of Integer)
        For Each seed In info
            If used.Contains(seed.Index) Then Continue For
            Dim line = info.Where(Function(o) Not used.Contains(o.Index) AndAlso Math.Abs(o.Angle - seed.Angle) < 0.01 AndAlso
                                      Math.Abs(o.Offset - seed.Offset) < 0.3 AndAlso Math.Abs(o.Width - seed.Width) < 0.01).OrderBy(Function(o) o.T1).ToList()
            Dim run As New List(Of (Index As Integer, Angle As Double, Offset As Double, T1 As Double, T2 As Double, Width As Double, Ux As Double, Uy As Double))
            Dim flush = Sub()
                            If run.Count >= 6 AndAlso run.Last().T2 - run(0).T1 >= 40 Then
                                Dim ux = run(0).Ux, uy = run(0).Uy, c = run.Average(Function(o) o.Offset)
                                Dim a = run(0).T1, b = run.Max(Function(o) o.T2)
                                result.Add((New Seg With {.X1 = a * ux - c * uy, .Y1 = a * uy + c * ux, .X2 = b * ux - c * uy, .Y2 = b * uy + c * ux},
                                            run.Select(Function(o) o.Index).ToList()))
                                For Each o In run : used.Add(o.Index) : Next
                            End If
                            run.Clear()
                        End Sub
            For Each item In line
                If run.Count > 0 Then
                    Dim gap = item.T1 - run.Max(Function(o) o.T2)
                    If gap < BlackDashGapMin OrElse gap > BlackDashGapMax Then flush()
                End If
                run.Add(item)
            Next
            flush()
            used.Add(seed.Index)
        Next
        Return result
    End Function

    Private Shared Function IsBendLayer(layer As String) As Boolean
        Return layer IsNot Nothing AndAlso layer.IndexOf("BEND_LINES", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    Private Shared Function IsUpLayer(layer As String) As Boolean
        Return layer.EndsWith("_UP", StringComparison.OrdinalIgnoreCase)
    End Function

    ' Kihtidega PDF: paindejoon on paindekihi kriipsudest (iga kriips eraldi tee) liidetud sirge, suund kihi nimest (…_UP / …_DOWN),
    ' nurk ja raadius samal kihil oleva kõveratekstist märke järgi ("DOWN 90.0° R2"). Vaate kontuur on kihil Visible.
    Private fromLayers As Boolean

    ''' <summary>True: iga paindejoon on terve paine omaette (kihtidega PDF): kontuuriga lõigatakse ainult joone enda lõik
    ''' (DrawingBendCheck.ClipToContour ownStretch), sest samal sirgel võivad olla teiste äärte painded.</summary>
    Public ReadOnly Property CompleteLines As Boolean
        Get
            Return fromLayers
        End Get
    End Property
    ' Kriipsjoone vahe kihtidega PDF-is (Onshape: kriips 5,4 mm, vahe 1,25 mm paberil = 3,54 pt); eraldi painded samal sirgel on kaugemal.
    Private Const LayerDashGap As Double = 4.2

    Private Sub ReadLayered(page As Content.Page, layered As List(Of PdfLayeredPath))
        fromLayers = True
        Dim hasVisible = layered.Any(Function(p) String.Equals(p.Layer, "Visible", StringComparison.OrdinalIgnoreCase))
        Dim texts = PdfOutlineText.Read(layered)
        Dim solid As New List(Of Cluster)
        For Each group In layered.Where(Function(p) IsBendLayer(p.Layer)).GroupBy(Function(p) IsUpLayer(p.Layer))
            Dim segments As New List(Of Seg)
            For Each item In group
                If item.Path.IsClipping OrElse Not item.Path.IsStroked OrElse item.Path.IsFilled Then Continue For
                For Each subpath In item.Path
                    Dim pts = PdfImporter.Flatten(subpath, 1.0, 0.05)
                    For i = 0 To pts.Count - 2
                        If Math.Abs(pts(i + 1).X - pts(i).X) + Math.Abs(pts(i + 1).Y - pts(i).Y) > 0.05 Then
                            segments.Add(New Seg With {.X1 = pts(i).X, .Y1 = pts(i).Y, .X2 = pts(i + 1).X, .Y2 = pts(i + 1).Y})
                        End If
                    Next
                Next
            Next
            For Each s In MergeCollinear(ChainDashes(segments), 0.05).Where(Function(q) Math.Sqrt((q.X2 - q.X1) ^ 2 + (q.Y2 - q.Y1) ^ 2) > 5)
                Marks.Add(New PdfBendMark With {.X1 = s.X1, .Y1 = s.Y1, .X2 = s.X2, .Y2 = s.Y2, .Up = group.Key})
            Next
        Next
        If Marks.Count = 0 Then
            Notes.Add("PDF-i paindekihtidel ei leitud paindejooni.")
            Return
        End If
        Dim layerOf As New Dictionary(Of PdfBendMark, Boolean)
        For Each mark In Marks
            ' Märge: sama kihi (suuna) tekstirida, mis on joonega rööpne ja selle kõrval (kuni 40 pt) joone ulatuses.
            Dim len = mark.Length
            Dim ux = (mark.X2 - mark.X1) / len, uy = (mark.Y2 - mark.Y1) / len
            Dim bestDistance = Double.MaxValue
            Dim found As Match = Nothing
            For Each line In texts.Where(Function(t) IsBendLayer(t.Layer) AndAlso IsUpLayer(t.Layer) = mark.Up)
                If Math.Abs(line.DirX * uy - line.DirY * ux) > 0.09 Then Continue For
                Dim px = line.CenterX - mark.X1, py = line.CenterY - mark.Y1
                Dim along = px * ux + py * uy, across = Math.Abs(-px * uy + py * ux)
                If along < -150 OrElse along > len + 150 OrElse across > 40 OrElse across >= bestDistance Then Continue For
                Dim m = NotePattern.Match(line.Text.Replace(" ", ""))
                If Not m.Success Then Continue For
                bestDistance = across
                found = m
            Next
            If found Is Nothing Then Continue For
            mark.Angle = Num(found.Groups("a").Value)
            mark.Radius = Num(found.Groups("r").Value)
            If found.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase) <> mark.Up Then
                Notes.Add("Paindejoone kiht (" & If(mark.Up, "UP", "DOWN") & ") ja märge (" & found.Groups("dir").Value & ") on eri suunaga: kasutan märget.")
                mark.Up = Not mark.Up
            End If
        Next
        ' Vaate kontuur: kihi Visible mustad pidevjooned (teiste kihtide jooned – mõõdud, raam, keskjooned – ei ole lõikejooned).
        For Each item In layered
            If hasVisible AndAlso Not String.Equals(item.Layer, "Visible", StringComparison.OrdinalIgnoreCase) Then Continue For
            If IsBendLayer(item.Layer) Then Continue For
            Dim p = item.Path
            If p.IsClipping OrElse Not p.IsStroked OrElse p.IsFilled Then Continue For
            ' Kihi joonepaksus ei ole oluline: kihil on ainult nähtavad jooned (vaate kast leitakse paksude joonte teed).
            Dim width = Math.Max(1.0, CDbl(p.LineWidth))
            For Each subpath In p
                AddOutline(subpath, width, solid)
            Next
        Next
        ' Painde puutejooned (kiht TANGENT_LINES): painde tsooni servad lahtilaotuses ja ääriku sirge osa algus teistes vaadetes.
        For Each item In layered
            If item.Layer Is Nothing OrElse item.Layer.IndexOf("TANGENT", StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            If item.Path.IsClipping OrElse Not item.Path.IsStroked OrElse item.Path.IsFilled Then Continue For
            For Each subpath In item.Path
                Dim pts = PdfImporter.Flatten(subpath, 1.0, 0.05)
                For i = 0 To pts.Count - 2
                    tangentSegs.Add(New Seg With {.X1 = pts(i).X, .Y1 = pts(i).Y, .X2 = pts(i + 1).X, .Y2 = pts(i + 1).Y})
                Next
            Next
        Next
        FindBox(solid)
        If HasBox Then FindOverall(texts)
    End Sub

    ' Kriipsud joonistatakse joone kaupa järjest: järjestikused samal sirgel olevad kriipsud, mille vahe on kuni LayerDashGap, on üks
    ' paindejoon. Kahe painde jooned võivad nurgas olla lähemal kui kriipsude vahe (1,5 pt), aga need on eri jadas.
    Private Shared Function ChainDashes(segments As List(Of Seg)) As List(Of Seg)
        Dim chains As New List(Of Seg)
        Dim current As Seg = Nothing
        ' Ühe joone kriipsude vahe on kogu joonel sama; teistsugune vahe (nurgas 1,5 pt) tähendab uut joont.
        Dim chainGap = Double.NaN
        For Each s In segments
            If current IsNot Nothing Then
                Dim len = Math.Sqrt((current.X2 - current.X1) ^ 2 + (current.Y2 - current.Y1) ^ 2)
                Dim ls = Math.Sqrt((s.X2 - s.X1) ^ 2 + (s.Y2 - s.Y1) ^ 2)
                If len > 0.001 AndAlso ls > 0.001 Then
                    Dim ux = (current.X2 - current.X1) / len, uy = (current.Y2 - current.Y1) / len
                    Dim parallel = Math.Abs(((s.X2 - s.X1) / ls) * uy - ((s.Y2 - s.Y1) / ls) * ux) <= 0.02
                    Dim off1 = Math.Abs(-(s.X1 - current.X1) * uy + (s.Y1 - current.Y1) * ux), off2 = Math.Abs(-(s.X2 - current.X1) * uy + (s.Y2 - current.Y1) * ux)
                    Dim a = (s.X1 - current.X1) * ux + (s.Y1 - current.Y1) * uy, b = (s.X2 - current.X1) * ux + (s.Y2 - current.Y1) * uy
                    Dim gap = Math.Max(Math.Min(a, b) - len, -Math.Max(a, b))
                    Dim sameRhythm = Double.IsNaN(chainGap) OrElse gap < 0.05 OrElse Math.Abs(gap - chainGap) <= 0.25 * chainGap + 0.15
                    If parallel AndAlso off1 <= 0.3 AndAlso off2 <= 0.3 AndAlso gap <= LayerDashGap AndAlso sameRhythm Then
                        If Double.IsNaN(chainGap) AndAlso gap >= 0.05 Then chainGap = gap
                        Dim lo = Math.Min(0, Math.Min(a, b)), hi = Math.Max(len, Math.Max(a, b))
                        Dim x0 = current.X1, y0 = current.Y1
                        current.X1 = x0 + ux * lo : current.Y1 = y0 + uy * lo : current.X2 = x0 + ux * hi : current.Y2 = y0 + uy * hi
                        Continue For
                    End If
                End If
                chains.Add(current)
            End If
            current = New Seg With {.X1 = s.X1, .Y1 = s.Y1, .X2 = s.X2, .Y2 = s.Y2}
            chainGap = Double.NaN
        Next
        If current IsNot Nothing Then chains.Add(current)
        Return chains
    End Function

    Private Sub AddOutline(subpath As PdfSubpath, width As Double, solid As List(Of Cluster))
        Dim pts = PdfImporter.Flatten(subpath, 1.0, 0.05)
        If pts.Count < 2 Then Return
        solid.Add(New Cluster With {.MinX = pts.Min(Function(q) q.X), .MaxX = pts.Max(Function(q) q.X),
                                    .MinY = pts.Min(Function(q) q.Y), .MaxY = pts.Max(Function(q) q.Y), .Width = width})
        Dim vertices As New List(Of (X As Double, Y As Double, Bulge As Double))
        Dim exact = PdfImporter.Flatten(subpath, 1.0, 0.02, vertices)
        If exact.Count < 2 Then Return
        Dim ends = Function(a As (X As Double, Y As Double), b As (X As Double, Y As Double)) Math.Abs(a.X - b.X) < 0.02 AndAlso Math.Abs(a.Y - b.Y) < 0.02
        Dim closed = subpath.IsClosed() OrElse (exact.Count >= 3 AndAlso ends(exact(0), exact.Last()))
        If closed AndAlso exact.Count > 1 AndAlso ends(exact(0), exact.Last()) Then exact.RemoveAt(exact.Count - 1)
        If closed AndAlso vertices.Count > 1 AndAlso ends((vertices(0).X, vertices(0).Y), (vertices.Last().X, vertices.Last().Y)) Then vertices.RemoveAt(vertices.Count - 1)
        outlines.Add(New Outline With {.Vertices = vertices, .Points = exact, .Closed = closed, .Width = width,
            .MinX = exact.Min(Function(q) q.X), .MaxX = exact.Max(Function(q) q.X), .MinY = exact.Min(Function(q) q.Y), .MaxY = exact.Max(Function(q) q.Y)})
    End Sub

    ' Lahtilaotuse üldmõõdud: sulgudes arvud (viitemõõdud) vaate kõrval, üks piki x-i ja teine piki y-it; sobivad, kui mõlemast tuleb
    ' sama mõõtkava (1 % piires).
    Private Sub FindOverall(texts As List(Of OutlineTextLine))
        Dim w = BoxMaxX - BoxMinX, h = BoxMaxY - BoxMinY
        If w < 1 OrElse h < 1 Then Return
        Dim numbers As New List(Of (Value As Double, AlongX As Boolean, Distance As Double))
        For Each line In texts
            Dim m = Regex.Match(line.Text.Trim(), "^\((?<v>\d+(?:[.,]\d+)?)\)$")
            If Not m.Success Then Continue For
            Dim value = Num(m.Groups("v").Value)
            If Not (value > 0) Then Continue For
            Dim dx = Math.Max(0, Math.Max(BoxMinX - line.CenterX, line.CenterX - BoxMaxX))
            Dim dy = Math.Max(0, Math.Max(BoxMinY - line.CenterY, line.CenterY - BoxMaxY))
            numbers.Add((value, Math.Abs(line.DirX) >= Math.Abs(line.DirY), Math.Sqrt(dx * dx + dy * dy)))
        Next
        Dim best = Double.MaxValue
        For Each a In numbers.Where(Function(n) n.AlongX)
            For Each b In numbers.Where(Function(n) Not n.AlongX)
                Dim sx = a.Value / w, sy = b.Value / h
                If Math.Abs(sx - sy) / ((sx + sy) / 2) >= 0.01 Then Continue For
                If a.Distance + b.Distance < best Then
                    best = a.Distance + b.Distance
                    OverallX = a.Value : OverallY = b.Value
                End If
            Next
        Next
    End Sub

    ' Märge (DOWN/UP nurk R raadius) on tekst, mis on pööratud paindejoonega samale suunale ja asub joone kõrval.
    ' Loetakse üksikute tähtede kaupa (pööratud teksti sõnadeks jagamine on PDF-ides ebakindel): tähed, mille alusjoon
    ' on paindejoonega rööpne, mis on joonest kuni 40 pt kaugusel ja joone ulatuses (±150 pt), järjestatakse lugemissuunas.
    Private Sub AssignNotes(page As Content.Page)
        Dim letters = page.Letters
        Dim found = 0
        ' 1.13.59 (kasutaja 21.12.2026, ORFERi leht: kolm märget "DOWN 90° R8", aga neli kriipsjoont): üks märge kuulub ühele
        ' paindejoonele. Kui sama märge sobib mitmele joonele (nt avade rea telgjoon märke kõrval), jääb see lähimale joonele.
        Dim owners As New Dictionary(Of String, (Mark As PdfBendMark, Across As Double))
        For Each mark In Marks
            Dim len = mark.Length
            If len < 0.001 Then Continue For
            Dim ux = (mark.X2 - mark.X1) / len, uy = (mark.Y2 - mark.Y1) / len
            Dim picked As New List(Of (Order As Double, Text As String, Across As Double, Along As Double, Key As String))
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
                picked.Add((letter.StartBaseLine.X * dx + letter.StartBaseLine.Y * dy, letter.Value, across, along,
                            Math.Round(letter.StartBaseLine.X, 1).ToString(CultureInfo.InvariantCulture) & "," & Math.Round(letter.StartBaseLine.Y, 1).ToString(CultureInfo.InvariantCulture)))
            Next
            ' Märge on üks tekstirida: tähed rühmitatakse alusjoone kauguse järgi paindejoonest (lähedal olev mõõdunumber, nt 80,
            ' ei tohi märkele "R 8" külge jääda → "R880"). Proovitakse ridu paindejoonele lähimast alates.
            Dim rows As New List(Of List(Of (Order As Double, Text As String, Across As Double, Along As Double, Key As String)))
            For Each item In picked.OrderBy(Function(q) q.Across)
                If rows.Count > 0 AndAlso Math.Abs(item.Across - rows.Last().Last().Across) <= 2.5 Then
                    rows.Last().Add(item)
                Else
                    rows.Add(New List(Of (Order As Double, Text As String, Across As Double, Along As Double, Key As String)) From {item})
                End If
            Next
            Dim m As Match = Nothing
            Dim labelKey = "", labelAcross = 0.0
            For Each row In rows.OrderBy(Function(r) Math.Abs(r.Average(Function(q) q.Across)))
                ' Tähed järjestatakse lugemissuunas ja liidetakse ilma tühikuteta: regulaaravaldisele lihtne kuju.
                Dim compact = String.Concat(row.OrderBy(Function(q) q.Order).Select(Function(q) q.Text))
                Dim candidate = NotePattern.Match(compact)
                ' Pidevjoon: märke keskkoht peab olema joone ulatuses (mõõdu abijoon samal sirgel jääb välja).
                If candidate.Success AndAlso mark.SolidLine Then
                    Dim middle = (row.Min(Function(q) q.Along) + row.Max(Function(q) q.Along)) / 2
                    If middle < -5 OrElse middle > len + 5 Then Continue For
                End If
                If candidate.Success Then
                    m = candidate
                    labelKey = row.OrderBy(Function(q) q.Order).First().Key
                    labelAcross = Math.Abs(row.Average(Function(q) q.Across))
                    Exit For
                End If
            Next
            If m Is Nothing Then Continue For
            Dim owner As (Mark As PdfBendMark, Across As Double) = Nothing
            If owners.TryGetValue(labelKey, owner) Then
                If owner.Across <= labelAcross Then Continue For
                owner.Mark.Angle = Double.NaN : owner.Mark.Radius = Double.NaN
                found -= 1
            End If
            owners(labelKey) = (mark, labelAcross)
            mark.Angle = Num(m.Groups("a").Value)
            mark.Up = m.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase)
            mark.Radius = Num(m.Groups("r").Value)
            found += 1
        Next
        Dim lineCount = Marks.Where(Function(m) Not m.SolidLine OrElse Not Double.IsNaN(m.Angle)).Count()
        If found <> lineCount Then Notes.Add("PDF-is on " & lineCount.ToString(CultureInfo.InvariantCulture) & " paindejoont, aga " & found.ToString(CultureInfo.InvariantCulture) & " nurgamärget (DOWN/UP).")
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
        ' 1.13.44: lehe raam (üks kinnine tee, mis katab lehte mõlemas suunas) ei ole vaade: muidu liitub kogu leht üheks kastiks
        ' (Inventori A3 leht: raam 1,44 pt, vaate kontuur 1,08 pt).
        solid = solid.Where(Function(c) Not (pageShort > 0 AndAlso Math.Min(c.MaxX - c.MinX, c.MaxY - c.MinY) >= 0.8 * pageShort AndAlso
                                             Math.Max(c.MaxX - c.MinX, c.MaxY - c.MinY) >= 0.8 * pageLong)).ToList()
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
        ' Kihtidega PDF-is on paindejoon terve (kriipsud on juba liidetud); samal sirgel eraldi jooned on eri painded (nt kolm äärt üle sälkude).
        If HasBox AndAlso Not fromLayers Then MergeSplitLines()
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
    Private Shared Function MergeCollinear(lines As List(Of Seg), Optional gap As Double = 3) As List(Of Seg)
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
                    If Math.Min(b1, b2) > la + gap OrElse Math.Max(b1, b2) < -gap Then Continue For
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

    ' Üldmõõtude keskmisest võetud mõõtkava: külgede tegurite lubatud suhteline vahe, enne kui mõõtkava loetakse ebakindlaks.
    Public Const ScaleMismatchLimit As Double = 0.01
    Private scaleNote As String = ""

    ''' <summary>True (1.13.32): viimane <see cref="ViewScale"/> võttis mõõtkava kahe üldmõõdu keskmisest, kuigi need erinesid üle 1 %.
    ''' Tulemus on puudulik: mõõdud tuleb joonisega üle kontrollida. Sama ütleb märkus loendis <see cref="ViewNotes"/>.</summary>
    Public Property ScaleUncertain As Boolean

    ''' <summary>Lahtilaotuse vaate mõõtkava (mm PDF-i punkti kohta). Tükiloendi laotuse mõõt (PL8 767x464.7) on täpsem kui
    ''' nurgatempli mõõtkava: seda kasutatakse, kui mõlemad küljed annavad sama teguri ja see on mõõtkavaga 5% piires (või
    ''' mõõtkava pole). NaN, kui kumbagi ei ole.</summary>
    Public Function ViewScale(drawingScale As Double, flatLength As Double, flatWidth As Double) As Double
        ScaleUncertain = False
        If scaleNote <> "" Then ViewNotes.Remove(scaleNote)
        scaleNote = ""
        Dim fromText = If(Double.IsFinite(drawingScale) AndAlso drawingScale > 0, drawingScale * 25.4 / 72, Double.NaN)
        If Not HasBox Then Return fromText
        Dim w = BoxMaxX - BoxMinX, h = BoxMaxY - BoxMinY
        If flatLength > 0 AndAlso flatWidth > 0 AndAlso w > 1 AndAlso h > 1 Then
            Dim a = flatLength / Math.Max(w, h), b = flatWidth / Math.Min(w, h)
            Dim plate = (a + b) / 2
            If Math.Abs(a - b) / plate < 0.01 AndAlso (Double.IsNaN(fromText) OrElse Math.Abs(plate - fromText) / fromText < 0.05) Then Return plate
        End If
        ' Vaate kõrval olevad üldmõõdud (sulgudes): täpsem kui nurgatempli mõõtkava, mis võib kuuluda teisele vaatele.
        ' CAD trükib vaate täpselt tavalises mõõtkavas: kui üks üldmõõt annab tavalise mõõtkava (0,3 % piires), võetakse see täpselt
        ' (teine mõõt võib olla mõõdetud teise servani, nt (409.1) ilma painde väljaulatuva osata).
        If Double.IsFinite(OverallX) AndAlso Double.IsFinite(OverallY) AndAlso w > 1 AndAlso h > 1 Then
            Dim sx = OverallX / w, sy = OverallY / h
            Dim standard = {0.1, 0.2, 0.25, 0.5, 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10, 12, 15, 16, 20, 25, 30, 40, 50}.ToList()
            If Double.IsFinite(drawingScale) AndAlso drawingScale > 0 Then standard.Add(drawingScale)
            Dim bestScale = Double.NaN, bestError = 0.003
            For Each n In standard
                Dim k = n * 25.4 / 72
                Dim e = Math.Min(Math.Abs(sx - k), Math.Abs(sy - k)) / k
                If e < bestError Then bestError = e : bestScale = k
            Next
            If Double.IsFinite(bestScale) Then Return bestScale
            ' 1.13.32: kumbki üldmõõt ei anna tavalist mõõtkava ja jääb keskmine. Kui küljed annavad üle 1 % erineva teguri, ei klapi
            ' vähemalt üks üldmõõt vaate kastiga: mõõtkava on ebakindel, tulemus märgitakse puudulikuks (ScaleUncertain + märkus).
            Dim mean = (sx + sy) / 2
            If mean > 0 AndAlso Math.Abs(sx - sy) / mean > ScaleMismatchLimit Then
                ScaleUncertain = True
                scaleNote = "Lahtilaotuse vaate mõõtkava on ebakindel: üldmõõt " & OverallX.ToString("0.##", CultureInfo.InvariantCulture).Replace("."c, ","c) & " annab " &
                    sx.ToString("0.0000", CultureInfo.InvariantCulture).Replace("."c, ","c) & " ja üldmõõt " & OverallY.ToString("0.##", CultureInfo.InvariantCulture).Replace("."c, ","c) & " annab " &
                    sy.ToString("0.0000", CultureInfo.InvariantCulture).Replace("."c, ","c) & " mm punkti kohta (vahe " &
                    (Math.Abs(sx - sy) / mean * 100).ToString("0.#", CultureInfo.InvariantCulture).Replace("."c, ","c) & " %). Kasutatud on keskmist: kontuuri mõõdud võivad olla valed, kontrolli need joonisega."
                If Not ViewNotes.Contains(scaleNote) Then ViewNotes.Add(scaleNote)
            End If
            Return mean
        End If
        ' Mõõdunumbrid lehel (kasutaja 19.12.2026, SolidWorksi lehed: nurgatemplis 1:20, aga detailvaate silt "SCALE 1:10" tuli
        ' esimesena → laotus poole väiksem): tavaline mõõtkava, mille korral vaate mõlemad küljed on lehel mõõduna olemas (0,2 %).
        If w > 1 AndAlso h > 1 AndAlso pageNumbers.Count > 0 Then
            Dim standard = {0.1, 0.2, 0.25, 0.5, 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10, 12, 15, 16, 20, 25, 30, 40, 50}.ToList()
            If Double.IsFinite(drawingScale) AndAlso drawingScale > 0 AndAlso Not standard.Contains(drawingScale) Then standard.Add(drawingScale)
            Dim found As New List(Of Double)
            For Each n In standard
                Dim k = n * 25.4 / 72
                Dim width = w * k, height = h * k
                Dim hasW = pageNumbers.Any(Function(v) v > 1 AndAlso Math.Abs(v - width) / width < 0.002)
                Dim hasH = pageNumbers.Any(Function(v) v > 1 AndAlso Math.Abs(v - height) / height < 0.002)
                If hasW AndAlso hasH Then found.Add(k)
            Next
            ' Ainult üheselt: kui mitu mõõtkava sobib, jääb nurgatempli mõõtkava.
            If found.Count = 1 Then Return found(0)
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
        ' 1.13.44: Inventori PDF-is (must kriips-punkt paindejoon) ei lange kergenduslõike kaare ja sirge otsad kokku (kuni ~0,2 pt).
        Dim snap = If(fromLayers OrElse Marks.Any(Function(m) m.BlackDashes), EndpointSnap(inside), Nothing)
        For Each o In inside
            ' Sama joon kaks korda (nt täide + kontuur) → üks kord.
            Dim key = String.Join(";", o.Points.Select(Function(q) Math.Round(q.X, 1).ToString(CultureInfo.InvariantCulture) & "," & Math.Round(q.Y, 1).ToString(CultureInfo.InvariantCulture)).OrderBy(Function(t) t, StringComparer.Ordinal))
            If Not seen.Add(key) Then Continue For
            If o.Closed AndAlso o.Points.Count >= 8 Then
                ' Kihtidega PDF-i koordinaadid on ümardatud (0,12 pt): väike ava ei ole täpne ring.
                Dim circle = RasterVectorizer.FitCircle(o.Points, 0.01, If(fromLayers, 0.15, 0))
                If circle.HasValue Then
                    document.Entities.Add(New Circle(New Vector2((circle.Value.X - BoxMinX) * scaleMm, (circle.Value.Y - BoxMinY) * scaleMm), circle.Value.R * scaleMm))
                    Continue For
                End If
            End If
            Dim vertices = If(o.Vertices.Count >= 2, o.Vertices, o.Points.Select(Function(q) (X:=q.X, Y:=q.Y, Bulge:=0.0)).ToList())
            If snap IsNot Nothing AndAlso Not o.Closed Then
                vertices = vertices.ToList()
                For Each index In {0, vertices.Count - 1}
                    Dim target As (X As Double, Y As Double) = Nothing
                    If snap.TryGetValue((vertices(index).X, vertices(index).Y), target) Then vertices(index) = (target.X, target.Y, vertices(index).Bulge)
                Next
            End If
            document.Entities.Add(New Polyline2D(vertices.Select(Function(v) New Polyline2DVertex((v.X - BoxMinX) * scaleMm, (v.Y - BoxMinY) * scaleMm, v.Bulge)), o.Closed))
        Next
        ViewNotes.Clear()
        ' 1.13.32: mõõtkava ebakindluse märkus (ViewScale) jääb alles ka pärast vaate kontuuri tegemist.
        If scaleNote <> "" Then ViewNotes.Add(scaleNote)
        If fromLayers Then AddHolesFromViews(document, scaleMm)
        Return document
    End Function

    ' ---- Ääriku avad painutatud detaili vaadetest -------------------------------------------------------------------------
    ' CAD-i lahtilaotuse vaade on vahel ainult viiteks ja mõni ääriku ava on seal joonistamata, kuigi painutatud detaili vaates on
    ' see näha. Äärik (ühe 90° painde taga olev sirge osa kuni vaba servani) otsitakse vaatest, kus see on otse peale vaadatuna:
    ' vaba serv ja painde puutejoon (kiht TANGENT_LINES) on vaates sama kaugel kui lahtilaotuses. Ava kaugus vabast servast on
    ' mõlemas sama. Piki äärikut: vaate serv on ristuva 90° painde taga oleva ääriku välispind (r + t puutejoonest; r + t tuleb vaate
    ' pikkusest), ristuva painde puudumisel laotuse serv. Lisatakse ainult siis, kui kõik laotuses juba olevad selle ääriku avad
    ' langevad sama teisendusega kokku ja peegelpilt annab sama tulemuse (või ei sobi).
    Private ReadOnly tangentSegs As New List(Of Seg)

    ''' <summary>ViewDocument-i märkused (nt teistest vaadetest lisatud avad): näita kasutajale koos Notes-iga.</summary>
    Public ReadOnly Property ViewNotes As New List(Of String)

    Private Class AxLine
        Public Horizontal As Boolean
        Public Pos As Double
        Public Lo As Double
        Public Hi As Double
    End Class

    Private Class SheetView
        Public MinX As Double, MinY As Double, MaxX As Double, MaxY As Double
        Public Lines As List(Of AxLine)
        Public Tangents As List(Of AxLine)
        Public Circles As List(Of (X As Double, Y As Double, R As Double))
    End Class

    Private Shared Function OutlineSegs(o As Outline) As List(Of Seg)
        Dim result As New List(Of Seg)
        Dim v = If(o.Vertices.Count >= 2, o.Vertices, o.Points.Select(Function(q) (X:=q.X, Y:=q.Y, Bulge:=0.0)).ToList())
        Dim n = v.Count
        For i = 0 To If(o.Closed, n - 1, n - 2)
            Dim p = v(i), q = v((i + 1) Mod n)
            If Math.Abs(p.Bulge) > 0.000001 Then Continue For
            result.Add(New Seg With {.X1 = p.X, .Y1 = p.Y, .X2 = q.X, .Y2 = q.Y})
        Next
        Return result
    End Function

    ' Rõht- ja püstlõigud sirgeteks: samal sirgel (0,15 pt) olevad kattuvad või kuni 0,3 pt vahega lõigud on üks joon.
    Private Shared Function AxisLines(segments As IEnumerable(Of Seg)) As List(Of AxLine)
        Dim raw As New List(Of AxLine)
        For Each s In segments
            Dim dx = Math.Abs(s.X2 - s.X1), dy = Math.Abs(s.Y2 - s.Y1)
            If dy <= 0.1 AndAlso dx > 0.3 Then
                raw.Add(New AxLine With {.Horizontal = True, .Pos = (s.Y1 + s.Y2) / 2, .Lo = Math.Min(s.X1, s.X2), .Hi = Math.Max(s.X1, s.X2)})
            ElseIf dx <= 0.1 AndAlso dy > 0.3 Then
                raw.Add(New AxLine With {.Horizontal = False, .Pos = (s.X1 + s.X2) / 2, .Lo = Math.Min(s.Y1, s.Y2), .Hi = Math.Max(s.Y1, s.Y2)})
            End If
        Next
        Dim result As New List(Of AxLine)
        For Each direction In {True, False}
            Dim sorted = raw.Where(Function(l) l.Horizontal = direction).OrderBy(Function(l) l.Pos).ToList()
            Dim start = 0
            While start < sorted.Count
                Dim finish = start
                While finish + 1 < sorted.Count AndAlso sorted(finish + 1).Pos - sorted(start).Pos <= 0.15
                    finish += 1
                End While
                Dim band = sorted.GetRange(start, finish - start + 1).OrderBy(Function(l) l.Lo).ToList()
                Dim pos = band.Average(Function(l) l.Pos)
                Dim current As AxLine = Nothing
                For Each piece In band
                    If current IsNot Nothing AndAlso piece.Lo <= current.Hi + 0.3 Then
                        current.Hi = Math.Max(current.Hi, piece.Hi)
                    Else
                        current = New AxLine With {.Horizontal = direction, .Pos = pos, .Lo = piece.Lo, .Hi = piece.Hi}
                        result.Add(current)
                    End If
                Next
                start = finish + 1
            End While
        Next
        Return result
    End Function

    Private Shared Function Overlap(l As AxLine, lo As Double, hi As Double) As Double
        Return Math.Max(0, Math.Min(l.Hi, hi) - Math.Max(l.Lo, lo))
    End Function

    Private Shared Function CirclesOf(items As IEnumerable(Of Outline)) As List(Of (X As Double, Y As Double, R As Double))
        Dim result As New List(Of (X As Double, Y As Double, R As Double))
        For Each o In items
            If Not o.Closed OrElse o.Points.Count < 8 Then Continue For
            Dim fitted = RasterVectorizer.FitCircle(o.Points, 0.01, 0.15)
            If Not fitted.HasValue Then Continue For
            Dim c = fitted.Value
            If result.Any(Function(e) Math.Abs(e.X - c.X) < 0.2 AndAlso Math.Abs(e.Y - c.Y) < 0.2 AndAlso Math.Abs(e.R - c.R) < 0.2) Then Continue For
            result.Add((c.X, c.Y, c.R))
        Next
        Return result
    End Function

    ' Painde tsooni poollaius: joonega rööpsed lähimad sirged kummalgi pool (puutejooned), mis on joonest sama kaugel. NaN, kui ei leitud.
    Private Shared Function TangentHalf(lines As List(Of AxLine), horizontal As Boolean, pos As Double, lo As Double, hi As Double) As Double
        Dim up = Double.NaN, down = Double.NaN
        For Each l In lines
            If l.Horizontal <> horizontal OrElse Overlap(l, lo, hi) < 0.5 * (hi - lo) Then Continue For
            Dim d = l.Pos - pos
            If Math.Abs(d) <= 0.3 OrElse Math.Abs(d) > 20 Then Continue For
            If d > 0 Then
                If Double.IsNaN(up) OrElse d < up Then up = d
            Else
                If Double.IsNaN(down) OrElse -d < down Then down = -d
            End If
        Next
        If Double.IsNaN(up) OrElse Double.IsNaN(down) OrElse Math.Abs(up - down) > 0.3 Then Return Double.NaN
        Return (up + down) / 2
    End Function

    Private Shared Function MarkIsHorizontal(m As PdfBendMark) As Boolean
        Return Math.Abs(m.Y2 - m.Y1) <= 0.3
    End Function

    Private Shared Function MarkIsAxis(m As PdfBendMark) As Boolean
        Return Math.Abs(m.Y2 - m.Y1) <= 0.3 OrElse Math.Abs(m.X2 - m.X1) <= 0.3
    End Function

    Private Function OtherViews() As List(Of SheetView)
        Dim result As New List(Of SheetView)
        Dim inBox As New HashSet(Of Outline)(boxMembers)
        Dim items = outlines.Where(Function(o)
                                       If inBox.Contains(o) Then Return False
                                       If o.MinX >= BoxMinX - 1.5 AndAlso o.MaxX <= BoxMaxX + 1.5 AndAlso o.MinY >= BoxMinY - 1.5 AndAlso o.MaxY <= BoxMaxY + 1.5 Then Return False
                                       Dim a = Math.Min(o.MaxX - o.MinX, o.MaxY - o.MinY), b = Math.Max(o.MaxX - o.MinX, o.MaxY - o.MinY)
                                       Return Not (pageShort > 0 AndAlso a >= 0.8 * pageShort AndAlso b >= 0.8 * pageLong)
                                   End Function).ToList()
        If items.Count = 0 OrElse items.Count > 5000 Then Return result
        Dim parent = Enumerable.Range(0, items.Count).ToArray()
        Dim find As Func(Of Integer, Integer) = Function(i)
                                                     While parent(i) <> i
                                                         parent(i) = parent(parent(i))
                                                         i = parent(i)
                                                     End While
                                                     Return i
                                                 End Function
        ' Vaate jooned puutuvad või kattuvad kastidega (ava on vaate sees); vaadete vahel on tühi ruum.
        Dim changed = True
        Dim boxes = items.Select(Function(o) New Cluster With {.MinX = o.MinX, .MinY = o.MinY, .MaxX = o.MaxX, .MaxY = o.MaxY}).ToList()
        While changed
            changed = False
            For i = 0 To items.Count - 2
                For j = i + 1 To items.Count - 1
                    Dim ri = find(i), rj = find(j)
                    If ri = rj Then Continue For
                    Dim a = boxes(ri), b = boxes(rj)
                    If a.MinX - 1 > b.MaxX OrElse b.MinX - 1 > a.MaxX OrElse a.MinY - 1 > b.MaxY OrElse b.MinY - 1 > a.MaxY Then Continue For
                    parent(ri) = rj
                    b.MinX = Math.Min(a.MinX, b.MinX) : b.MinY = Math.Min(a.MinY, b.MinY) : b.MaxX = Math.Max(a.MaxX, b.MaxX) : b.MaxY = Math.Max(a.MaxY, b.MaxY)
                    changed = True
                Next
            Next
        End While
        Dim tangents = AxisLines(tangentSegs)
        For Each group In Enumerable.Range(0, items.Count).GroupBy(Function(i) find(i))
            Dim members = group.Select(Function(i) items(i)).ToList()
            Dim view As New SheetView With {.MinX = members.Min(Function(o) o.MinX), .MinY = members.Min(Function(o) o.MinY),
                                            .MaxX = members.Max(Function(o) o.MaxX), .MaxY = members.Max(Function(o) o.MaxY)}
            view.Circles = CirclesOf(members)
            If view.Circles.Count = 0 Then Continue For
            view.Lines = AxisLines(members.SelectMany(Function(o) OutlineSegs(o)))
            view.Tangents = tangents.Where(Function(l)
                                               Dim x1 = If(l.Horizontal, l.Lo, l.Pos), x2 = If(l.Horizontal, l.Hi, l.Pos)
                                               Dim y1 = If(l.Horizontal, l.Pos, l.Lo), y2 = If(l.Horizontal, l.Pos, l.Hi)
                                               Return x1 >= view.MinX - 1 AndAlso x2 <= view.MaxX + 1 AndAlso y1 >= view.MinY - 1 AndAlso y2 <= view.MaxY + 1
                                           End Function).ToList()
            result.Add(view)
        Next
        Return result
    End Function

    Private Sub AddHolesFromViews(document As DxfDocument, scaleMm As Double)
        If boxMembers Is Nothing OrElse tangentSegs.Count = 0 OrElse Marks.Count = 0 Then Return
        Dim views = OtherViews()
        If views.Count = 0 Then Return
        Dim flatLines = AxisLines(boxMembers.SelectMany(Function(o) OutlineSegs(o)))
        Dim flatAll = flatLines.Concat(AxisLines(tangentSegs).Where(Function(l)
                                                                        Dim x = If(l.Horizontal, (l.Lo + l.Hi) / 2, l.Pos), y = If(l.Horizontal, l.Pos, (l.Lo + l.Hi) / 2)
                                                                        Return x >= BoxMinX - 1 AndAlso x <= BoxMaxX + 1 AndAlso y >= BoxMinY - 1 AndAlso y <= BoxMaxY + 1
                                                                    End Function)).ToList()
        Dim flatCircles = CirclesOf(boxMembers)
        Dim added As New List(Of (X As Double, Y As Double, R As Double))
        Dim unclear = 0
        For Each m In Marks
            If Double.IsNaN(m.Angle) OrElse Math.Abs(m.Angle - 90) > 0.5 OrElse Not MarkIsAxis(m) Then Continue For
            Dim h = MarkIsHorizontal(m)
            Dim mPos = If(h, (m.Y1 + m.Y2) / 2, (m.X1 + m.X2) / 2)
            Dim a = If(h, Math.Min(m.X1, m.X2), Math.Min(m.Y1, m.Y2)), b = If(h, Math.Max(m.X1, m.X2), Math.Max(m.Y1, m.Y2))
            Dim half = TangentHalf(flatAll, h, mPos, a, b)
            If Double.IsNaN(half) Then Continue For
            For Each side In {1.0, -1.0}
                Dim direction = side
                Dim tFlat = mPos + direction * half
                Dim free = flatLines.Where(Function(l) l.Horizontal = h AndAlso direction * (l.Pos - tFlat) > 1 AndAlso Overlap(l, a, b) >= 0.6 * (b - a)).
                    OrderByDescending(Function(l) direction * (l.Pos - tFlat)).FirstOrDefault()
                If free Is Nothing Then Continue For
                Dim depth = Math.Abs(free.Pos - tFlat)
                Dim fLo = Math.Min(a, free.Lo), fHi = Math.Max(b, free.Hi)
                Dim cLo = Math.Min(tFlat, free.Pos), cHi = Math.Max(tFlat, free.Pos)
                Dim inFace = Function(x As Double, y As Double, margin As Double) As Boolean
                                 Dim along = If(h, x, y), across = If(h, y, x)
                                 Return along > fLo + margin AndAlso along < fHi - margin AndAlso across > cLo + margin AndAlso across < cHi - margin
                             End Function
                ' Äärikus ei tohi olla teist painet (siis ei ole see üks tasane osa).
                If Marks.Any(Function(o) o IsNot m AndAlso (inFace(o.X1, o.Y1, 0.5) OrElse inFace(o.X2, o.Y2, 0.5) OrElse inFace((o.X1 + o.X2) / 2, (o.Y1 + o.Y2) / 2, 0.5))) Then Continue For
                ' Ristuvad painded ääriku otste taga.
                Dim crossing = Marks.Where(Function(o) o IsNot m AndAlso MarkIsAxis(o) AndAlso MarkIsHorizontal(o) <> h).ToList()
                Dim posOf = Function(o As PdfBendMark) If(h, (o.X1 + o.X2) / 2, (o.Y1 + o.Y2) / 2)
                Dim before = crossing.Where(Function(o) posOf(o) <= fLo + 1).OrderByDescending(posOf).FirstOrDefault()
                Dim after = crossing.Where(Function(o) posOf(o) >= fHi - 1).OrderBy(posOf).FirstOrDefault()
                Dim anchorLo = If(h, BoxMinX, BoxMinY), anchorHi = If(h, BoxMaxX, BoxMaxY)
                Dim radius = Double.NaN
                Dim usable = True
                For Each cross In {before, after}
                    If cross Is Nothing Then Continue For
                    If Double.IsNaN(cross.Angle) OrElse Math.Abs(cross.Angle - 90) > 0.5 OrElse Double.IsNaN(cross.Radius) Then usable = False : Exit For
                    If Not Double.IsNaN(radius) AndAlso Math.Abs(radius - cross.Radius) > 0.01 Then usable = False : Exit For
                    radius = cross.Radius
                    Dim lo = If(h, Math.Min(cross.Y1, cross.Y2), Math.Min(cross.X1, cross.X2)), hi = If(h, Math.Max(cross.Y1, cross.Y2), Math.Max(cross.X1, cross.X2))
                    Dim crossHalf = TangentHalf(flatAll, Not h, posOf(cross), lo, hi)
                    If Double.IsNaN(crossHalf) Then usable = False : Exit For
                    If cross Is before Then anchorLo = posOf(cross) + crossHalf Else anchorHi = posOf(cross) - crossHalf
                Next
                If Not usable Then Continue For
                Dim folded = If(before Is Nothing, 0, 1) + If(after Is Nothing, 0, 1)
                Dim span = anchorHi - anchorLo
                Dim faceCircles = flatCircles.Where(Function(c) inFace(c.X, c.Y, 0)).ToList()

                For Each view In views
                    For Each swapped In {False, True}
                        Dim vh = h Xor swapped
                        Dim vMin = If(vh, view.MinX, view.MinY), vLen = If(vh, view.MaxX - view.MinX, view.MaxY - view.MinY)
                        Dim offset = 0.0
                        If folded = 0 Then
                            If Math.Abs(vLen - span) > 0.6 Then Continue For
                        Else
                            offset = (vLen - span) / folded
                            Dim offsetMm = offset * scaleMm
                            ' r + t: paksus 0,3…30 mm.
                            If offsetMm < radius + 0.3 OrElse offsetMm > radius + 30 Then Continue For
                        End If
                        Dim offsetLo = If(before Is Nothing, 0, offset)
                        Dim longEnough = 0.6 * (fHi - fLo)
                        For Each edge In view.Lines.Where(Function(l) l.Horizontal = vh AndAlso l.Hi - l.Lo >= longEnough)
                            For Each tangent In view.Tangents.Where(Function(l) l.Horizontal = vh AndAlso l.Hi - l.Lo >= longEnough)
                                If Math.Abs(Math.Abs(edge.Pos - tangent.Pos) - depth) > 0.3 Then Continue For
                                Dim bandLo = Math.Min(edge.Pos, tangent.Pos), bandHi = Math.Max(edge.Pos, tangent.Pos)
                                Dim seen = view.Circles.Where(Function(c)
                                                                  Dim across = If(vh, c.Y, c.X)
                                                                  Return across > bandLo + c.R AndAlso across < bandHi - c.R AndAlso c.R * scaleMm >= 0.5 AndAlso c.R * scaleMm <= 50
                                                              End Function).ToList()
                                If seen.Count = 0 Then Continue For
                                Dim options As New List(Of List(Of (X As Double, Y As Double, R As Double)))
                                For Each mirrored In {False, True}
                                    Dim mapped As New List(Of (X As Double, Y As Double, R As Double))
                                    Dim fits = True
                                    For Each c In seen
                                        Dim u = If(vh, c.X, c.Y) - vMin
                                        If mirrored Then u = vLen - u
                                        Dim along = anchorLo - offsetLo + u
                                        Dim across = free.Pos - direction * Math.Abs(If(vh, c.Y, c.X) - edge.Pos)
                                        Dim x = If(h, along, across), y = If(h, across, along)
                                        If Not inFace(x, y, c.R) Then fits = False : Exit For
                                        mapped.Add((x, y, c.R))
                                    Next
                                    If Not fits Then Continue For
                                    ' Laotuses juba olevad selle ääriku avad peavad sama teisendusega kokku langema.
                                    If Not faceCircles.All(Function(f) mapped.Any(Function(p) Math.Sqrt((p.X - f.X) ^ 2 + (p.Y - f.Y) ^ 2) <= 0.6)) Then Continue For
                                    options.Add(mapped.Where(Function(p) Not faceCircles.Any(Function(f) Math.Sqrt((p.X - f.X) ^ 2 + (p.Y - f.Y) ^ 2) <= 0.6)).ToList())
                                Next
                                If options.Count = 0 Then Continue For
                                Dim chosen = options(0)
                                If options.Count = 2 Then
                                    Dim other = options(1)
                                    Dim same = chosen.Count = other.Count AndAlso chosen.All(Function(p) other.Any(Function(q) Math.Sqrt((p.X - q.X) ^ 2 + (p.Y - q.Y) ^ 2) <= 0.3))
                                    If Not same Then
                                        unclear += Math.Max(chosen.Count, other.Count)
                                        Continue For
                                    End If
                                End If
                                For Each p In chosen
                                    If added.Any(Function(e) Math.Sqrt((p.X - e.X) ^ 2 + (p.Y - e.Y) ^ 2) <= 0.6) Then Continue For
                                    added.Add(p)
                                Next
                            Next
                        Next
                    Next
                Next
            Next
        Next
        For Each p In added
            document.Entities.Add(New Circle(New Vector2((p.X - BoxMinX) * scaleMm, (p.Y - BoxMinY) * scaleMm), p.R * scaleMm))
        Next
        If added.Count > 0 Then
            Dim sizes = String.Join(", ", added.Select(Function(p) "⌀" & (Math.Round(4 * p.R * scaleMm) / 2).ToString("0.#", CultureInfo.InvariantCulture)).Distinct())
            ViewNotes.Add("Lahtilaotuse vaates puudus " & added.Count.ToString(CultureInfo.InvariantCulture) & " ääriku ava (" & sizes &
                          "), mis on painutatud detaili vaates näha: lisasin need vaate järgi. Kontrolli avade asukohta joonisega.")
        ElseIf unclear > 0 Then
            ViewNotes.Add("Painutatud detaili vaates on ääriku avasid, mida lahtilaotuse vaates ei ole, aga nende asukoht ei ole üheselt määratud (vaade võib olla peegelpildis): avad jäid lisamata, kontrolli joonisega.")
        End If
    End Sub

    ' Kihtidega PDF-i (ODA) koordinaadid on ümardatud 0,12 pt võrku ja kaare otsad ei lange naaberjoone otsaga täpselt kokku
    ' (kuni ~0,15 pt): lahtised otsad, mis on kuni 0,25 pt kaugusel, viiakse ühisesse punkti, et kontuur sulguks.
    Private Shared Function EndpointSnap(items As List(Of Outline)) As Dictionary(Of (X As Double, Y As Double), (X As Double, Y As Double))
        Const tol As Double = 0.25
        Dim ends As New List(Of (X As Double, Y As Double))
        For Each o In items.Where(Function(q) Not q.Closed)
            Dim v = If(o.Vertices.Count >= 2, o.Vertices.Select(Function(q) (q.X, q.Y)).ToList(), o.Points)
            ends.Add(v(0)) : ends.Add(v(v.Count - 1))
        Next
        Dim parent = Enumerable.Range(0, ends.Count).ToArray()
        Dim find As Func(Of Integer, Integer) = Function(i)
                                                     While parent(i) <> i
                                                         parent(i) = parent(parent(i))
                                                         i = parent(i)
                                                     End While
                                                     Return i
                                                 End Function
        Dim order = Enumerable.Range(0, ends.Count).OrderBy(Function(i) ends(i).X).ToList()
        For a = 0 To order.Count - 1
            For b = a + 1 To order.Count - 1
                Dim p = ends(order(a)), q = ends(order(b))
                If q.X - p.X > tol Then Exit For
                If Math.Abs(q.Y - p.Y) <= tol AndAlso (q.X - p.X) ^ 2 + (q.Y - p.Y) ^ 2 <= tol * tol Then parent(find(order(a))) = find(order(b))
            Next
        Next
        Dim result As New Dictionary(Of (X As Double, Y As Double), (X As Double, Y As Double))
        For Each group In Enumerable.Range(0, ends.Count).GroupBy(Function(i) find(i))
            Dim cx = group.Average(Function(i) ends(i).X), cy = group.Average(Function(i) ends(i).Y)
            For Each i In group
                result(ends(i)) = (cx, cy)
            Next
        Next
        Return result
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
