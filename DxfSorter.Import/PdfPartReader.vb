Imports System.IO
Imports System.Text.RegularExpressions
Imports DxfSorter.Bending

' 1.13.95 (kasutaja 22.12.2026: "jälle ei taha neid lugeda ... vahepeal loeb, siis mingi uuendusega unustab"): PDF-joonisest detaili
' lugemise ainus järjekord. Windows (BendCheckForm.TryProfileDrawing) ja veeb (BendWork.ReadProfileDrawing) kutsuvad seda ning
' kontroll PdfReadingRegression kontrollib sama funktsiooni. Uus lugeja lisatakse siia, mitte akna või lehe koodi.
' Reegel: ühe lugeja viga ei tohi järgmisi lugejaid ära jätta.
''' <summary>PDF-ist lugemise tulemus.</summary>
Public NotInheritable Class PdfPartReading
    ''' <summary>Loetud detail; Nothing, kui ükski lugeja ei tundnud joonist ära.</summary>
    Public Property Result As ProfileDrawingResult
    ''' <summary>Painueta plaat mõõdistatud vaadetest (ProductionPdf).</summary>
    Public Property Plate As Boolean
    ''' <summary>Tulemus on mõõdistatud vaadetest (ProductionPdf), mitte profiili- või lahtilaotuse joonisest.</summary>
    Public Property Production As Boolean
    ''' <summary>Lõige ja eestvaade leiti, aga laotust ei saanud teha, ja ka teised lugejad ei saanud: põhjus kasutajale.</summary>
    Public Property Problem As String = ""
    ''' <summary>Lugejate vead logi jaoks.</summary>
    Public ReadOnly Property Errors As New List(Of String)
End Class

Public Module PdfPartReader

    Public Function ReadPdfPart(pdfFile As String, facts As DrawingFacts, pdfText As String) As PdfPartReading
        Dim reading As New PdfPartReading
        If facts Is Nothing Then facts = DrawingFacts.FromText(If(pdfText, ""))

        ' 1) Mõõdistatud vaated (painutatud tootejoonis või painueta plaat).
        Try
            reading.Result = ProductionPdf.Read(pdfFile, facts)
            reading.Production = reading.Result IsNot Nothing
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            reading.Errors.Add("Mõõdistatud vaated: " & ex.ToString())
        End Try
        If reading.Production AndAlso reading.Result.Marks.Count = 0 Then
            reading.Plate = True
            Return reading
        End If

        ' 2) Profiilijoonis (lõige + eestvaade), kuni kolm esimest lehte.
        If reading.Result Is Nothing Then
            Try
                For page = 1 To Math.Min(PdfImporter.PageCount(pdfFile), 3)
                    Try
                        Dim document = PdfImporter.Import(pdfFile, New PdfImportOptions With {.Page = page, .ScaleFactor = 1, .IncludeTexts = True, .BendingGeometry = True}).ToDxf(False)
                        reading.Result = ProfileDrawing.Read(document, facts)
                        If reading.Result IsNot Nothing Then Exit For
                    Catch ex As InvalidDataException
                        reading.Problem = ex.Message
                    Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                        reading.Errors.Add("Profiilijoonis, leht " & page.ToString() & ": " & ex.Message)
                    End Try
                Next
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                reading.Errors.Add("Profiilijoonis: " & ex.Message)
            End Try
        End If

        ' 3) Külgvaade + lahtilaotus paindejoonega, paindemärget ei ole (1.13.82).
        If reading.Result Is Nothing Then
            Try
                reading.Result = PdfSheetDimensions.ReadBentFlat(pdfFile, facts, reading.Errors)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                reading.Errors.Add("Külgvaade ja lahtilaotus: " & ex.ToString())
            End Try
        End If

        If reading.Result IsNot Nothing Then
            reading.Problem = ""
            ApplyHand(reading.Result, pdfFile, pdfText)
        End If
        Return reading
    End Function

    ''' <summary>Joonisel on kujutatud üks käsi ("left issue shown. Right issue bended opposite way"): failinime järgi teine käsi
    ''' saab vastupidise painde suuna. Alati koos märkusega, joonestaja kontrollib.</summary>
    Private Sub ApplyHand(result As ProfileDrawingResult, pdfFile As String, pdfText As String)
        If result.Marks.Count = 0 Then Return
        Dim shown = ShownHand(pdfText)
        If shown = "" Then Return
        Dim wanted = FileHand(pdfFile)
        Dim shownName = If(shown = "left", "vasak", "parem")
        Dim otherName = If(shown = "left", "parem", "vasak")
        If wanted = "" Then
            result.Notes.Add("NB! Joonisel on näidatud " & shownName & " detail, " & otherName & " painutatakse vastassuunas: vali painete tabelis õige suund.")
        ElseIf wanted = shown Then
            result.Notes.Add("Joonisel on näidatud " & shownName & " detail ja failinime järgi on see " & shownName & ": painde suund on nagu joonisel.")
        Else
            For Each mark In result.Marks
                mark.Up = Not mark.Up
            Next
            For i = result.Notes.Count - 1 To 0 Step -1
                If result.Notes(i).StartsWith("Painde suund on võetud", StringComparison.Ordinal) Then result.Notes.RemoveAt(i)
            Next
            result.Notes.Add("NB! Joonisel on näidatud " & shownName & " detail, failinime järgi on see " & otherName & ": painde suund on pööratud (" &
                             String.Join(" | ", result.Marks.Select(Function(m) If(m.Up, "üles", "alla"))) & "). Kontrolli joonisega.")
        End If
    End Sub

    ''' <summary>"left" või "right", kui joonisel on kirjas, kumb käsi on näidatud ja et teine on vastupidine; muidu "".</summary>
    Public Function ShownHand(pdfText As String) As String
        Dim text = Regex.Replace(If(pdfText, ""), "\s+", " ")
        If Not Regex.IsMatch(text, "\b(opposite|mirrored|mirror image)\b|vastassuu|peegelpil", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant) Then Return ""
        Dim found = Regex.Match(text, "\b(left|right|vasak|parem)\b[^.]{0,30}?(\bshown\b|\bdrawn\b|näidatud|joonisel)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        If Not found.Success Then Return ""
        Dim hand = found.Groups(1).Value.ToLowerInvariant()
        Return If(hand = "left" OrElse hand = "vasak", "left", "right")
    End Function

    ''' <summary>Käsi failinime lõpust või eraldi sõnast (…_parem, …-vasak, … LH).</summary>
    Public Function FileHand(pdfFile As String) As String
        Dim words = Regex.Split(Path.GetFileNameWithoutExtension(If(pdfFile, "")).ToLowerInvariant(), "[^\p{L}]+")
        Dim right = words.Any(Function(w) w = "parem" OrElse w = "right" OrElse w = "rh")
        Dim left = words.Any(Function(w) w = "vasak" OrElse w = "left" OrElse w = "lh")
        If right = left Then Return ""
        Return If(right, "right", "left")
    End Function
End Module
