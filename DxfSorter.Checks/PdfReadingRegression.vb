Imports System.Globalization
Imports System.IO
Imports System.Text
Imports DxfSorter.Bending
Imports DxfSorter.Import

''' <summary>1.13.95 (kasutaja 22.12.2026: "vahepeal loeb, siis mingi uuendusega unustab"): PDF-joonise lugemine läbi sama funktsiooni,
''' mida kasutavad Windows ja veeb (PdfPartReader). Näidisjoonised tehakse siin (sünteetilised, kliendi andmeid pole): iga kord, kui
''' mõni joonisetüüp ei avane ja parandatakse, lisatakse siia tema näidis, et järgmine muudatus seda enam ei lõhuks.</summary>
Friend Module PdfReadingRegression
    Private Const HandNote As String = "Knife, left issue shown. Right issue bended opposite way."

    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("PDF-joonise lugemine: " & message)
    End Sub

    Public Sub Run()
        Dim root = Directory.CreateTempSubdirectory("lehemeister-pdf-lugemine-").FullName
        Try
            BentFlat(root, rotated:=False)
            BentFlat(root, rotated:=True)
            AnnotationDrawingAndHistory(root)
            Hands()
        Finally
            Directory.Delete(root, True)
        End Try
        Console.WriteLine("PASS: PDF-joonise lugemine (külgvaade + lahtilaotus, vasak/parem, pööratud leht).")
    End Sub

    ' Külgvaade (180 + 70 mm, 30°, paksus 8, siseraadius 8) ja sama detaili lahtilaotus paindejoonega, mõõtkava 1:2, ilma DOWN/UP märketa.
    Private Sub BentFlat(root As String, rotated As Boolean)
        Dim suffix = If(rotated, "-pooratud", "")
        For Each item In {("naidis_vasak", HandNote, True), ("naidis_parem", HandNote, False), ("naidis", "", True)}
            Dim file = Path.Combine(root, item.Item1 & suffix & ".pdf")
            IO.File.WriteAllBytes(file, Sheet(item.Item2, rotated))
            Dim text = PdfImporter.PlainText(file)
            Dim facts = DrawingFacts.FromText(text)
            Dim reading = PdfPartReader.ReadPdfPart(file, facts, text)
            Dim name = Path.GetFileName(file)
            Dim result = reading.Result
            Expect(result IsNot Nothing, name & " ei avanenud. " & reading.Problem & " " & String.Join(" ", reading.Errors) & " " & facts.Describe())
            Expect(result.Marks.Count = 1, name & ": paindeid " & result.Marks.Count)
            Dim mark = result.Marks(0)
            Expect(Math.Abs(mark.Angle - 30) <= 0.5, name & ": nurk " & mark.Angle)
            Expect(Math.Abs(mark.Length - 80) <= 0.6, name & ": painde pikkus " & mark.Length)
            Expect(Math.Abs(result.Thickness - 8) <= 0.01, name & ": paksus " & result.Thickness)
            Expect(mark.Up = item.Item3, name & ": painde suund " & If(mark.Up, "üles", "alla"))
            Expect(result.Blank.Holes.Count = 2, name & ": avasid " & result.Blank.Holes.Count)
            Expect(result.Notes.Any(Function(n) n.Contains("pööratud")) = Not item.Item3, name & ": käe märkus " & String.Join(" / ", result.Notes))
        Next
    End Sub

    Private Sub AnnotationDrawingAndHistory(root As String)
        Dim original = Sheet(HandNote, rotated:=True, annotationOnly:=True)
        Dim leftPath = Path.Combine(root, "kirjadeta_vasak.pdf")
        Dim rightPath = Path.Combine(root, "kirjadeta_parem.pdf")
        File.WriteAllBytes(leftPath, original)
        File.WriteAllBytes(rightPath, original)
        Dim historyFolder = Path.Combine(root, "ajalugu")
        For Each file In {leftPath, rightPath}
            Dim text = PdfImporter.PlainText(file)
            Dim facts = DrawingFacts.FromText(text)
            Dim reading = PdfPartReader.ReadPdfPart(file, facts, text)
            Dim result = reading.Result
            Expect(result IsNot Nothing AndAlso result.Marks.Count = 1, "märkustega CAD-PDF ei avanenud")
            Expect(result.Thickness = 8 AndAlso facts.DrawingScale = 2, "paksus ja mõõtkava tuleb lugeda PDF-i märkustest")
            Expect(result.Marks(0).Up = (file = leftPath), "ühesuguse sisuga vasak ja parem vajavad eri paindesuunda")
            Expect(result.Blank.Holes.Count = 2, "CAD-PDF-i mõlemad avad peavad säilima")
            Dim blank = result.Blank
            Dim stepPath = Path.ChangeExtension(file, ".step")
            Expect(BentSolidStep.Write(stepPath, "Näidis", blank.Contour, blank.Holes, result.Marks.ToList(), result.Thickness, cutouts:=blank.Cutouts) > 0,
                   "märkustega PDF-ist peab saama painutatud STEP-i")
            Dim history As New PdfReadHistory(historyFolder, file)
            Expect(history.Previous() = "", "teise käe puhul algab eraldi võrdluskirje")
            Expect(history.Remember(blank, result.Marks, result.Thickness) = "", "esimene tulemus salvestub")
            Expect(history.Remember(blank, result.Marks, result.Thickness) = "", "sama avamistulemus sobib")
            Dim saved = history.Previous()
            result.Marks(0).Angle += 2
            Expect(history.Remember(blank, result.Marks, result.Thickness).Contains("erineb"), "muutunud nurk tuleb välja")
            Expect(history.Previous() = saved, "muutunud tulemus ei kirjuta varasemat üle")
        Next
    End Sub

    Private Sub Hands()
        Expect(PdfPartReader.ShownHand(HandNote) = "left" AndAlso PdfPartReader.ShownHand("Right hand shown, left mirrored.") = "right", "joonisel näidatud käsi")
        Expect(PdfPartReader.ShownHand("Left flange shown in section A-A.") = "", "ilma vastupidise detaili märketa suunda ei muudeta")
        Expect(PdfPartReader.FileHand("603_parem.pdf") = "right" AndAlso PdfPartReader.FileHand("603 VASAK.pdf") = "left" AndAlso
               PdfPartReader.FileHand("bright-leftover.pdf") = "", "käsi failinimest")
    End Sub

    ' ---- näidisleht (A4 rõhtpaigutus, ainult vektorjooned ja tekst) ----------------------------------

    Private Function Sheet(note As String, rotated As Boolean, Optional annotationOnly As Boolean = False) As Byte()
        Const t As Double = 8, r As Double = 8, a As Double = 180, b As Double = 70, width As Double = 80
        Dim angle = 30 * Math.PI / 180
        Dim k = 72 / 25.4 / 2   ' mõõtkava 1:2: mm detailil -> punkt lehel
        Dim content As New StringBuilder()
        Dim n = Function(v As Double) v.ToString("0.###", CultureInfo.InvariantCulture)

        ' Külgvaade: alumine ja ülemine pind (sirge, kaar, sirge) ja otsad.
        Dim ox = 70.0, oy = 420.0
        Dim at = Function(x As Double, y As Double) n(ox + x * k) & " " & n(oy + y * k)
        Dim cx = a, cy = t + r
        Dim line = Sub(x1 As Double, y1 As Double, x2 As Double, y2 As Double) content.Append(at(x1, y1) & " m " & at(x2, y2) & " l S" & vbLf)
        Dim arc = Sub(radius As Double)
                      Dim a0 = 1.5 * Math.PI, a1 = a0 + angle, h = 4.0 / 3 * Math.Tan((a1 - a0) / 4) * radius
                      content.Append(at(cx + radius * Math.Cos(a0), cy + radius * Math.Sin(a0)) & " m " &
                                     at(cx + radius * Math.Cos(a0) - h * Math.Sin(a0), cy + radius * Math.Sin(a0) + h * Math.Cos(a0)) & " " &
                                     at(cx + radius * Math.Cos(a1) + h * Math.Sin(a1), cy + radius * Math.Sin(a1) - h * Math.Cos(a1)) & " " &
                                     at(cx + radius * Math.Cos(a1), cy + radius * Math.Sin(a1)) & " c S" & vbLf)
                  End Sub
        content.Append("1.4 w 0 G" & vbLf)
        line(0, 0, a, 0) : line(0, t, a, t) : line(0, 0, 0, t)
        arc(r + t) : arc(r)
        Dim outerX = cx + (r + t) * Math.Cos(1.5 * Math.PI + angle), outerY = cy + (r + t) * Math.Sin(1.5 * Math.PI + angle)
        Dim innerX = cx + r * Math.Cos(1.5 * Math.PI + angle), innerY = cy + r * Math.Sin(1.5 * Math.PI + angle)
        Dim dx = Math.Cos(angle) * b, dy = Math.Sin(angle) * b
        line(outerX, outerY, outerX + dx, outerY + dy)
        line(innerX, innerY, innerX + dx, innerY + dy)
        line(outerX + dx, outerY + dy, innerX + dx, innerY + dy)

        ' Lahtilaotus: ristkülik, paindejoon ja kaks ava Ø12.
        ox = 70 : oy = 200
        Dim allowance = 1.42 * t * angle, total = a + b + allowance, bend = a + allowance / 2
        line(0, 0, total, 0) : line(total, 0, total, width) : line(total, width, 0, width) : line(0, width, 0, 0)
        line(bend, 0, bend, width)
        For Each hole In {(30.0, 40.0), (90.0, 40.0)}
            Const radius As Double = 6, q As Double = 0.5522847 * 6
            Dim x = hole.Item1, y = hole.Item2
            content.Append(at(x + radius, y) & " m " & at(x + radius, y + q) & " " & at(x + q, y + radius) & " " & at(x, y + radius) & " c " &
                           at(x - q, y + radius) & " " & at(x - radius, y + q) & " " & at(x - radius, y) & " c " &
                           at(x - radius, y - q) & " " & at(x - q, y - radius) & " " & at(x, y - radius) & " c " &
                           at(x + q, y - radius) & " " & at(x + radius, y - q) & " " & at(x + radius, y) & " c h S" & vbLf)
        Next

        Dim annotations As New List(Of String)
        Dim put = Sub(x As Double, y As Double, value As String)
                      Dim encoded = value.Replace("\", "\\").Replace("(", "\(").Replace(")", "\)").Replace("°", "\260")
                      If annotationOnly Then
                          Dim left = If(rotated, y, x), bottom = If(rotated, 841.89 - x - 24, y)
                          annotations.Add("<< /Type /Annot /Subtype /Text /T (AutoCAD SHX Text) /Rect [" &
                                          n(left) & " " & n(bottom) & " " & n(left + 8) & " " & n(bottom + 24) & "] /Contents (" & encoded & ") >>")
                      Else
                          content.Append("BT /F1 10 Tf " & n(x) & " " & n(y) & " Td (" & encoded & ") Tj ET" & vbLf)
                      End If
                  End Sub
        put(ox + (a + 20) * k, 432, "30°")
        put(520, 90, "PL.8x80x256") : put(640, 90, "Hardox 400")
        put(520, 70, "SCALE 1:2")
        If note <> "" Then put(70, 120, note)
        Return MakePdf(content.ToString(), rotated, annotations)
    End Function

    Private Function MakePdf(content As String, rotated As Boolean, annotations As List(Of String)) As Byte()
        ' Pööratud: püstine leht /Rotate 270, nagu paljudel CAD-i väljatrükkidel.
        If rotated Then content = "0 -1 1 0 0 841.89 cm" & vbLf & content
        Dim page = If(rotated, "/MediaBox [0 0 595.276 841.89] /Rotate 270", "/MediaBox [0 0 841.89 595.276]")
        Dim latin = Encoding.Latin1
        Dim objects As New List(Of Byte()) From {
            latin.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            latin.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            latin.GetBytes("<< /Type /Page /Parent 2 0 R " & page & " /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> /Annots [" &
                           String.Join(" ", Enumerable.Range(6, annotations.Count).Select(Function(i) i.ToString(CultureInfo.InvariantCulture) & " 0 R")) & "] >>"),
            latin.GetBytes("<< /Length " & latin.GetByteCount(content) & " >>" & vbLf & "stream" & vbLf & content & vbLf & "endstream"),
            latin.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")}
        objects.AddRange(annotations.Select(Function(note) latin.GetBytes(note)))
        Dim output As New MemoryStream
        Dim write = Sub(bytes As Byte()) output.Write(bytes, 0, bytes.Length)
        write(latin.GetBytes("%PDF-1.4" & vbLf))
        Dim offsets As New List(Of Long)
        For i = 0 To objects.Count - 1
            offsets.Add(output.Position)
            write(latin.GetBytes((i + 1) & " 0 obj" & vbLf))
            write(objects(i))
            write(latin.GetBytes(vbLf & "endobj" & vbLf))
        Next
        Dim xref = output.Position
        write(latin.GetBytes("xref" & vbLf & "0 " & (objects.Count + 1) & vbLf & "0000000000 65535 f " & vbLf))
        For Each offset In offsets
            write(latin.GetBytes(offset.ToString("0000000000", CultureInfo.InvariantCulture) & " 00000 n " & vbLf))
        Next
        write(latin.GetBytes("trailer" & vbLf & "<< /Size " & (objects.Count + 1) & " /Root 1 0 R >>" & vbLf & "startxref" & vbLf & xref & vbLf & "%%EOF" & vbLf))
        Return output.ToArray()
    End Function
End Module
