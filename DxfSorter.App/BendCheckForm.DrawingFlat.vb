Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

' "Tee pinnalaotus": PDF + sama nimega DXF/DWG korraga. PDF annab paksuse, materjali, paindejooned ja nende nurgad (DOWN/UP 89° R 12),
' DXF/DWG annab täpse kontuuri (paindejoone pikkus lõigatakse kontuuriga). Tulemuseks on iga painde kontroll ilma simulatsioonita:
' mahaarvamine, jõud, pingi ja tööriistade piirid. Töötab ka ainult PDF-iga (pikkus on siis PDF-i paindejoone pikkus) ja ainult
' DXF-iga (siis märkmeid ei ole ja jääb lahtilaotuse mõõt, avad ning materjal/paksus joonise tekstist).
Partial Friend Class BendCheckForm

    Private ReadOnly flatDrawingButton As New Button With {.Text = "Tee pinnalaotus…", .AutoSize = True}
    Private lastFlatMarks As List(Of DrawingBendMark)
    Private lastFlatThickness As Double
    ' Laotus, millest painded tehti (loadedBlank kaob, kui Painutus läheb STEP-režiimi) ja painutatud detaili 3D-vaade STEP-režiimis.
    Private lastFlatBlank As FlatBlank
    Private bentPreview As List(Of MeshQuad)
    ' 1.28.1: joonise hoiatused, mis peavad olema otsuse real näha, kuni see joonis on avatud (nt mitu mõõtkava ühel lehel).
    Private ReadOnly drawingAlerts As New List(Of String)
    ' True: joonise tekstist paksust ei leitud – arvutus käib lahtri "Paksus" väärtusega, kuni kasutaja paksuse ise valib.
    Private drawingThicknessUnknown As Boolean
    ' Paksus, millega joonisest detaili uuesti teha ei õnnestunud (sama väärtusega ei proovita lõputult uuesti).
    Private drawingThicknessFailed As Double = Double.NaN

    Private Sub OpenFlatDrawing()
        Dim fileName As String
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Vali pinnalaotuse PDF või DXF/DWG (sama nimega paarilise leiab programm ise)"),
                                                 .Filter = UiMessage.DialogFilter("Joonis (PDF, DXF, DWG, GEO, IGES, SVG, PLT)|*.pdf;*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl|PDF|*.pdf|DXF/DWG|*.dxf;*.dwg|GEO, IGES, SVG, PLT|*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl")}
            If lastFolder IsNot Nothing Then dialog.InitialDirectory = lastFolder
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            fileName = dialog.FileName
        End Using
        lastFolder = Path.GetDirectoryName(fileName)
        Try
            fileName = ReadyDrawing(fileName)
            RunFlatDrawing(fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Pinnalaotuse lugemine", ex, fileName)
        End Try
    End Sub

    ''' <summary>1.42.0: TruTopsi GEO ja IGES teisendatakse DXF-iks (ForeignDrawing); muu fail jääb samaks.</summary>
    Private Function ReadyDrawing(fileName As String) As String
        If Not DxfSorter.ForeignDrawing.Needs(fileName) Then Return fileName
        Dim note As String = Nothing
        Dim prepared = DxfSorter.ForeignDrawing.AsDxf(fileName, note)
        ForeignNotice.Tell(Me, fileName, note)
        Return prepared
    End Function

    ''' <summary>Tavalisest avamisest ("Ava joonis…"): kui PDF-is (või DXF/DWG kõrval olevas sama nimega PDF-is) on paindemärked
    ''' DOWN/UP nurk R, tehakse pinnalaotus ja painete kontroll automaatselt. DWG/DXF joonislehe puhul loetakse märked ja
    ''' lahtilaotuse vaade ka joonisest endast (PDF-i pole vaja). False = märkeid ei ole, avamine jätkub vanaviisi.</summary>
    Private Function TryAutoFlatDrawing(fileName As String) As Boolean
        ' Uus fail: eelmise pinnalaotuse 3D-vaade ei kehti enam (ka STEP-i puhul).
        bentPreview = Nothing
        sheetCache = Nothing
        ResetDrawingAlerts()
        Dim extension = Path.GetExtension(fileName).ToLowerInvariant()
        If extension <> ".pdf" AndAlso extension <> ".dxf" AndAlso extension <> ".dwg" Then Return False
        Dim pdf = If(extension = ".pdf", fileName, DrawingMaterial.CompanionPdf(fileName))
        If pdf IsNot Nothing Then
            Dim found As PdfBendMarks = Nothing
            Try
                found = PdfBendMarks.Read(pdf)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Pinnalaotus: PDF-i paindemärkeid ei saanud lugeda", ex.Message, pdf)
            End Try
            If found IsNot Nothing AndAlso found.Marks.Any(Function(m) Not Double.IsNaN(m.Angle)) Then
                lastFolder = Path.GetDirectoryName(DxfSorter.ForeignDrawing.OriginalOf(fileName))
                RunFlatDrawing(fileName, found)
                Return True
            End If
            If found IsNot Nothing Then Diagnostics.EventInfo("Pinnalaotus: PDF-is ei ole DOWN/UP paindemärkeid", String.Join(" ", found.Notes), pdf)
        End If
        ' 1.13.95: kõrval olev sama nimega DXF/DWG ei tohi PDF-i lugemist ära jätta (enne jäi detail siis avamata).
        If extension = ".pdf" AndAlso TryProfileDrawing(fileName) Then Return True
        If extension = ".pdf" Then Return False
        ' Laotuse DXF (mitte joonisleht) ilma PDF-ita läheb vana teed; joonisleht loetakse siin.
        Dim flatProblem As String = Nothing
        ' 1.20.0: laotuse eksport, kus paindejooned on omaette kihil (Bend Lines Up / Down, BEND), loetakse koos painetega.
        Dim plainFlat = TryFlatBlank(fileName, flatProblem)
        If plainFlat IsNot Nothing AndAlso Not DrawingSheetBends.HasBendLayers(plainFlat.Document) Then Return False
        Dim sheet = ReadSheet(fileName, pdf)
        If sheet Is Nothing OrElse sheet.Blank Is Nothing OrElse sheet.Marks.Count = 0 Then Return False
        lastFolder = Path.GetDirectoryName(DxfSorter.ForeignDrawing.OriginalOf(fileName))
        RunFlatDrawing(fileName)
        Return True
    End Function

    ' Viimati loetud joonisleht (sama faili ei loeta automaatse avamise ja pinnalaotuse vahel kaks korda).
    Private sheetCache As DrawingSheetBends

    ' Järgmisena avatava STEP-i (joonisest tehtud painutatud detail) nurgaaruanne; LoadStep võtab selle mudelile ja tühjendab.
    Private pendingStepCorners As BentSolidReport

    ''' <summary>Laotus DXF/DWG-ist, kui see on lahtilaotuse fail; Nothing (ja põhjus), kui see on joonisleht või kontuuri ei ole.</summary>
    Private Shared Function TryFlatBlank(cad As String, ByRef problem As String) As FlatBlank
        Try
            Return FlatBlank.Load(cad)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
            problem = ex.Message
            Return Nothing
        End Try
    End Function

    ''' <summary>Loeb DWG/DXF joonislehelt paindemärked ja lahtilaotuse vaate (PDF-i tekst lisaks, kui see on kõrval). Logib, mida leiti.</summary>
    Private Function ReadSheet(cad As String, pdf As String) As DrawingSheetBends
        If sheetCache IsNot Nothing AndAlso String.Equals(sheetCache.SourceFile, cad, StringComparison.OrdinalIgnoreCase) Then Return sheetCache
        Dim pdfText = ""
        If pdf IsNot Nothing Then
            Try
                pdfText = PdfImporter.PlainText(pdf)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Pinnalaotus: PDF-i teksti ei saanud lugeda", ex.Message, pdf)
            End Try
        End If
        Dim sheet As DrawingSheetBends
        Try
            sheet = DrawingSheetBends.Read(cad, pdfText)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Pinnalaotus: joonislehte ei saanud lugeda", ex.ToString(), cad)
            Return Nothing
        End Try
        Diagnostics.EventInfo("Pinnalaotus: joonisleht", String.Join(Environment.NewLine, sheet.Notes.Concat(
            sheet.Marks.Select(Function(m, i) "P" & (i + 1).ToString(CultureInfo.InvariantCulture) & " " & Fmt(m.Angle) & "° " & If(m.Up, "üles", "alla") &
                               " R" & Fmt(m.Radius) & " · pikkus " & Fmt(m.Length) & " mm"))), cad)
        sheetCache = sheet
        Return sheet
    End Function

    ''' <summary>Ainult PDF, mis on profiilijoonis (lõige + eestvaade, kasutaja soov 11.12.2026: PDF sama moodi kui STEP, info kohe
    ''' olemas): lahtilaotus otsalõigetega, avad ja painded joonisest (ProfileDrawing), edasi Painutusse nagu STEP. Veebis sama
    ''' BendWork.ReadProfileDrawing. False = ei ole profiilijoonis (avamine jätkub vanaviisi).</summary>
    Private Function TryProfileDrawing(pdf As String) As Boolean
        Dim pdfText = ""
        Try
            pdfText = PdfImporter.PlainText(pdf)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("PDF-profiilijoonis: teksti ei saanud lugeda", ex.Message, pdf)
        End Try
        Dim facts = DrawingFacts.FromText(pdfText)
        ' 1.13.95: lugemise järjekord on veebiga ühine (PdfPartReader) ja kontrollitud (PdfReadingRegression).
        Dim reading = PdfPartReader.ReadPdfPart(pdf, facts, pdfText)
        For Each failure In reading.Errors
            Diagnostics.EventInfo("PDF lugemine", failure, pdf)
        Next
        Dim result = reading.Result
        If reading.Plate Then
            lastFolder = Path.GetDirectoryName(pdf)
            bentPreview = Nothing
            drawingSimSteps = Nothing
            LoadBlank(pdf, result.Blank, facts, plate:=True)
            lastFlatBlank = result.Blank
            lastFlatMarks = result.Marks
            lastFlatThickness = facts.Thickness
            Dim comparison = CheckPdfHistory(pdf, result.Blank, result.Marks, lastFlatThickness)
            If comparison <> "" Then result.Notes.Add(comparison)
            ShowFlatDrawingResult(String.Join(Environment.NewLine, result.Notes.Append(facts.Describe())), plate:=True)
            Return True
        End If
        If result Is Nothing Then
            Dim previous = CheckPdfHistory(pdf, Nothing, Nothing, 0)
            If previous <> "" Then Diagnostics.EventInfo("PDF-i varasem edukas avamine", previous, pdf)
            If reading.Problem = "" Then Return False
            If previous <> "" Then reading.Problem &= Environment.NewLine & previous
            ' Lõige ja eestvaade leiti, aga laotust ei saanud teha: põhjus kasutajale.
            Diagnostics.Warn("PDF-profiilijoonis", reading.Problem, pdf)
            Return True
        End If
        If Not (facts.Thickness > 0) AndAlso result.Thickness > 0 Then facts.Thickness = result.Thickness
        Dim companion = CompanionCad(pdf)
        If companion IsNot Nothing Then
            result.Notes.Add("Samas kaustas olevat faili " & Path.GetFileName(companion) & " ei kasutatud: detail on loetud PDF-ist. Võrdle mõõte selle failiga.")
        End If
        lastFolder = Path.GetDirectoryName(pdf)
        bentPreview = Nothing
        drawingSimSteps = Nothing
        Diagnostics.EventInfo("PDF-profiilijoonis", String.Join(Environment.NewLine, result.Notes), pdf)
        FinishFlatDrawing(pdf, pdf, Nothing, result.Blank, result.Marks.ToList(), facts, result.Notes.ToList(), True, Nothing, Path.GetFileName(pdf), reading.Production)
        Return True
    End Function

    Private Shared Function CompanionCad(pdf As String) As String
        For Each extension In {".dxf", ".dwg"}
            Dim candidate = Path.ChangeExtension(pdf, extension)
            If File.Exists(candidate) Then Return candidate
        Next
        Return Nothing
    End Function

    Private Sub RunFlatDrawing(fileName As String, Optional recognizedMarks As PdfBendMarks = Nothing)
        bentPreview = Nothing
        drawingSimSteps = Nothing
        lastFlatBlank = Nothing
        lastFlatMarks = Nothing
        ResetReliefOffer()
        ResetDrawingAlerts()
        Dim isPdf = Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
        Dim pdf = If(isPdf, fileName, DrawingMaterial.CompanionPdf(fileName))
        ' Sama nimega DXF eelistatakse (DWG on sageli joonisleht); kui kõrval CAD-faili ei ole, kasutatakse valitud faili.
        Dim cad = If(pdf Is Nothing, Nothing, CompanionCad(pdf))
        If cad Is Nothing AndAlso Not isPdf Then cad = fileName
        Dim notes As New List(Of String)
        ' Ainult PDF, mis on profiilijoonis (lõige + eestvaade): laotus ja painded joonisest.
        If isPdf AndAlso cad Is Nothing AndAlso recognizedMarks Is Nothing AndAlso TryProfileDrawing(fileName) Then Return

        ' Laotuse DXF + PDF: märked PDF-ist, kontuur DXF-ist (täpseim). Muidu (ainult DWG/DXF või DWG on joonisleht):
        ' märked, paindejooned ja lahtilaotuse vaade joonislehelt endalt.
        Dim flatProblem As String = Nothing
        Dim flatCad = If(cad Is Nothing, Nothing, TryFlatBlank(cad, flatProblem))
        ' 1.20.0: DXF-is on paindejooned kihil ja PDF-is paindemärkeid ei ole (või PDF-i ei ole): painded tulevad DXF-i kihist.
        Dim layeredCad = flatCad IsNot Nothing AndAlso DrawingSheetBends.HasBendLayers(flatCad.Document)
        If layeredCad AndAlso pdf IsNot Nothing Then
            If recognizedMarks Is Nothing Then
                Try
                    recognizedMarks = PdfBendMarks.Read(pdf)
                Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                    Diagnostics.EventInfo("Pinnalaotus: PDF-i paindemärkeid ei saanud lugeda", ex.Message, pdf)
                End Try
            End If
            layeredCad = recognizedMarks Is Nothing OrElse Not recognizedMarks.Marks.Any(Function(m) Not Double.IsNaN(m.Angle))
        End If
        If pdf Is Nothing OrElse flatCad Is Nothing OrElse layeredCad Then
            Dim candidates As New List(Of String)
            If Not isPdf Then candidates.Add(fileName)
            If cad IsNot Nothing Then candidates.Add(cad)
            If pdf IsNot Nothing Then
                For Each extension In {".dwg", ".dxf"}
                    Dim companion = Path.ChangeExtension(pdf, extension)
                    If File.Exists(companion) Then candidates.Add(companion)
                Next
            End If
            For Each candidate In candidates.Distinct(StringComparer.OrdinalIgnoreCase)
                Dim sheet = ReadSheet(candidate, pdf)
                If sheet Is Nothing OrElse sheet.Blank Is Nothing OrElse sheet.Marks.Count = 0 Then Continue For
                notes.AddRange(sheet.Notes)
                ' 1.28.2: mida lugeja eeldas, sest joonisel seda ei olnud (nurk 90°, suund üles), peab olema kasutajale näha – näiteks
                ' Joonestuses paindejoonte kihile lisatud uus joon, millel ei ole nurga teksti. Enne läks see ainult peidetud reale.
                For Each assumed In sheet.Notes.Where(Function(note) note.Contains("eeldatud"))
                    drawingAlerts.Add(assumed)
                Next
                ' Vaadetest tuletatud laotus (joonisel lahtilaotust ei ole) läheb Painutusse nagu PDF-profiilijoonis: töökoja laotus STEP-i teed.
                FinishFlatDrawing(fileName, pdf, candidate, sheet.Blank, sheet.Marks, sheet.Facts, notes, True, Nothing, Path.GetFileName(candidate), sheet.Derived)
                Return
            Next
        End If
        If pdf Is Nothing Then
            Diagnostics.Warn("Pinnalaotus", "Selle DXF/DWG-i kõrval ei ole sama nimega PDF-i ja joonisel endal ei leitud paindemärkeid (DOWN/UP 89° R 12) koos lahtilaotuse vaatega. Pane PDF samasse kausta sama nimega.", fileName)
            If cad IsNot Nothing Then TryLoadBlankOnly(cad)
            Return
        End If

        Dim pdfMarks = If(recognizedMarks, PdfBendMarks.Read(pdf))
        notes.AddRange(pdfMarks.Notes)
        If pdfMarks.Marks.Count = 0 Then
            If isPdf AndAlso cad IsNot Nothing AndAlso TryProfileDrawing(pdf) Then Return
            Diagnostics.Warn("Pinnalaotus", String.Join(" ", pdfMarks.Notes) &
                             " PDF-i vaadetest ei saanud kontrollitud lõikekontuuri ja paindeid kokku panna. Ava STEP või sama detaili lahtilaotuse DXF koos PDF-iga.", pdf)
            If cad IsNot Nothing Then TryLoadBlankOnly(cad)
            Return
        End If

        Dim facts = DrawingFactsFor(pdf, Nothing)
        Dim scaleMm = If(Double.IsFinite(facts.DrawingScale) AndAlso facts.DrawingScale > 0, facts.DrawingScale, 1.0) * 25.4 / 72

        Dim blank As FlatBlank = flatCad
        If cad IsNot Nothing Then
            If blank Is Nothing Then notes.Add("DXF/DWG-i ei saanud lahtilaotusena lugeda (" & flatProblem & "): kasutan PDF-i mõõte.")
        ElseIf pdfMarks.HasBox Then
            ' Ainult PDF (nt ORFER-i laotusjoonis): lõikekontuur PDF-i lahtilaotuse vaatest, mõõtkava PL-rea mõõtudest.
            Try
                Dim viewScale = pdfMarks.ViewScale(facts.DrawingScale, facts.FlatLength, facts.FlatWidth)
                Dim viewDoc = pdfMarks.ViewDocument(viewScale)
                If viewDoc IsNot Nothing Then
                    Try
                        blank = FlatBlank.FromDocument(viewDoc)
                    Catch sheetProblem As InvalidDataException When facts.FlatLength > 0 AndAlso facts.FlatWidth > 0
                        ' 1.13.59: vaate kastiks tuli lehe raam (vaates on ka teised vaated ja nurgatempel). Kui suurim kontuur on
                        ' tükiloendi laotuse mõõdus, võetakse ainult see vaade ja PDF-i kast nihutatakse selle peale.
                        Dim offsetX = 0.0, offsetY = 0.0
                        Dim cropped = FlatBlank.FlatViewInSheet(viewDoc, facts.FlatLength, facts.FlatWidth, offsetX, offsetY)
                        If cropped Is Nothing Then Throw
                        blank = FlatBlank.FromDocument(cropped)
                        Dim cb = ContourBounds(blank)
                        pdfMarks.BoxMinX += offsetX / viewScale : pdfMarks.BoxMinY += offsetY / viewScale
                        pdfMarks.BoxMaxX = pdfMarks.BoxMinX + cb.W / viewScale : pdfMarks.BoxMaxY = pdfMarks.BoxMinY + cb.H / viewScale
                        notes.Add("PDF-i lahtilaotuse vaade leiti joonislehelt tükiloendi mõõdu järgi (" & Fmt(facts.FlatLength) & " × " & Fmt(facts.FlatWidth) & " mm).")
                    End Try
                    notes.AddRange(pdfMarks.ViewNotes)
                    notes.Add("Samas kaustas ei ole sama nimega DXF/DWG-i: lõikekontuur on PDF-i lahtilaotuse vaatest (" & Fmt((pdfMarks.BoxMaxX - pdfMarks.BoxMinX) * viewScale) &
                              " × " & Fmt((pdfMarks.BoxMaxY - pdfMarks.BoxMinY) * viewScale) & " mm). Kontrolli mõõdud joonisega.")
                    ' 1.28.1 (Jüri joonis 24.12.2026: nurgatemplis 1:20, detailivaatel "SCALE 1 : 5"): mitme mõõtkavaga lehel ei ole kindel,
                    ' milline käib lahtilaotuse vaate kohta. Tükiloendi laotusmõõduga joonisel tuleb mõõtkava mõõdust, siis hoiatust pole vaja.
                    If facts.Scales.Count > 1 AndAlso Not (facts.FlatLength > 0 AndAlso facts.FlatWidth > 0) Then
                        drawingAlerts.Add("Mitu mõõtkava ühel joonisel (" & String.Join(", ", facts.Scales.Select(Function(value) "1:" & Fmt(value))) & "): lõikekontuur on võetud PDF-i vaatest mõõtkavaga 1:" &
                                          Fmt(facts.DrawingScale) & " (" & Fmt((pdfMarks.BoxMaxX - pdfMarks.BoxMinX) * viewScale) & " × " & Fmt((pdfMarks.BoxMaxY - pdfMarks.BoxMinY) * viewScale) &
                                          " mm). Kontrolli mõõdud joonisega.")
                    End If
                End If
            Catch ex As InvalidDataException
                notes.Add("PDF-i lahtilaotuse vaatest ei saanud lõikekontuuri (" & ex.Message & "): paindejoone pikkus on PDF-i joone pikkus.")
            End Try
            If blank Is Nothing AndAlso pdfMarks.BoxFromImage Then
                ' 1.18.0: vaade on pilt, kontuuri sealt ei võeta (piksli täpsus ei sobi lõikekontuuriks).
                notes.Add("PDF-i vaated on pildid (mustandkvaliteet), lõikekontuuri PDF-ist ei saa. Pane samasse kausta sama nimega lahtilaotuse DXF: paindejooned seotakse selle kontuuriga.")
            ElseIf blank Is Nothing AndAlso Not notes.Any(Function(n) n.StartsWith("PDF-i lahtilaotuse vaatest", StringComparison.Ordinal)) Then
                notes.Add("PDF-i lahtilaotuse vaates ei olnud kinnist kontuuri: paindejoone pikkus on PDF-i joone pikkus.")
            End If
        Else
            notes.Add("Samas kaustas ei ole sama nimega DXF/DWG-i: paindejoone pikkus on PDF-i joone pikkus.")
        End If

        ' PDF → DXF koordinaadid. Lahtilaotuse vaate kast PDF-is peab olema sama kujuga kui DXF-i kontuuri kast; 1.18.0 (kasutaja
        ' 23.12.2026, vealogi): DXF võib olla vaate suhtes pööratud või teiselt poolt vaadatud ja vaade võib olla PDF-is pilt
        ' (PdfFlatPairing). Kui sobivat asendit ei leita, jääb sidumata ja põhjus on märkustes.
        Dim pairing = PdfFlatPairing.Pair(pdfMarks, blank, scaleMm)
        Dim mapped = pairing.Mapped
        notes.AddRange(pairing.Notes)
        If mapped Then scaleMm = pairing.ScaleMm

        If blank IsNot Nothing AndAlso Not mapped Then
            notes.Add("DXF/DWG-i kontuur ei vasta PDF-i lahtilaotuse vaatele (võib olla joonisleht): kasutan ainult PDF-i. Lõike-DXF-i ja 3D mudelit ei tehta.")
            blank = Nothing
        End If

        ' 1.28.1 (Jüri joonis 24.12.2026): PDF-i paindejoon viiakse DXF-i kontuurile vaate kastide järgi. Mõõtkavas 1:20 joonisel oli
        ' sidumise hälve 0,7 mm ja sälgu servas lõppenud joone ots jäi kontuurist 0,6 mm kaugusele: lubatud oli 0,5 mm ja joon
        ' pikendati läbi naaberääre (painde pikkus 1880 mm, õige 1772). Lubatud vahe võetakse sidumise hälbe järgi (kuni 3 mm).
        Dim endTolerance = DrawingBendCheck.DrawnEndTolerance
        If mapped AndAlso Double.IsFinite(pairing.Deviation) Then endTolerance = Math.Max(endTolerance, Math.Min(3.0, 2.5 * pairing.Deviation))
        Dim marks As New List(Of DrawingBendMark)
        For Each m In pdfMarks.Marks.OrderBy(Function(q) Math.Min(q.X1, q.X2)).ThenBy(Function(q) Math.Min(q.Y1, q.Y2))
            ' Teiselt poolt vaadatud DXF-il on painde suund vastupidine (sama detail, teine pool üleval).
            Dim mark As New DrawingBendMark With {.Angle = m.Angle, .Up = m.Up Xor (mapped AndAlso pairing.Mirrored), .Radius = m.Radius, .Length = m.Length * scaleMm}
            If mapped Then
                Dim first = pairing.ToFlat(m.X1, m.Y1), second = pairing.ToFlat(m.X2, m.Y2)
                mark.X1 = first.X : mark.Y1 = first.Y
                mark.X2 = second.X : mark.Y2 = second.Y
                DrawingBendCheck.ClipToContour(mark, blank.Contour, pdfMarks.CompleteLines, endTolerance)
            Else
                mark.X1 = m.X1 * scaleMm : mark.Y1 = m.Y1 * scaleMm : mark.X2 = m.X2 * scaleMm : mark.Y2 = m.Y2 * scaleMm
            End If
            marks.Add(mark)
        Next

        Dim pdfFlatText = If(pdfMarks.HasBox, "Lahtilaotus PDF-ist: " & Fmt((pdfMarks.BoxMaxX - pdfMarks.BoxMinX) * scaleMm) & " × " & Fmt((pdfMarks.BoxMaxY - pdfMarks.BoxMinY) * scaleMm) & " mm.", Nothing)
        FinishFlatDrawing(fileName, pdf, cad, blank, marks, facts, notes, mapped, pdfFlatText, Path.GetFileName(pdf))
    End Sub

    ''' <summary>Pinnalaotuse ühine lõpp (PDF või joonisleht): materjal, paksus ja tööriistad vormi, painete kontroll, aruanne
    ''' ja painutatud detail Painutusse. mapped = paindejooned on laotuse koordinaatides (3D ja STEP on võimalikud).</summary>
    Private Sub FinishFlatDrawing(fileName As String, pdf As String, cad As String, blank As FlatBlank, marks As List(Of DrawingBendMark),
                                  facts As DrawingFacts, notes As List(Of String), mapped As Boolean, pdfFlatText As String, notesSource As String,
                                  Optional preferDrawingFacts As Boolean = False)
        If facts Is Nothing Then facts = New DrawingFacts()
        ' Materjal, paksus ja tööriistad lähevad vormi sama teed mis lahtilaotuse avamisel.
        If blank IsNot Nothing Then
            ' PDF-profiilijoonisel CAD-faili ei ole: laotus on PDF-ist (nimi, materjal ja paksus samuti).
            LoadBlank(If(cad, fileName), blank, If(preferDrawingFacts, facts, Nothing), bendsKnown:=marks.Count > 0)
        Else
            loadedBlank = Nothing
            Dim materialNote = AutoSelectMaterial(pdf, If(facts.Thickness > 0, facts.Thickness, Thickness()))
            If materialNote <> "" Then notes.Add(materialNote)
            If facts.Thickness > 0 AndAlso Math.Abs(facts.Thickness - Thickness()) > 0.001 Then
                Dim material = SelectedMaterial()
                If material IsNot Nothing AndAlso bystronic.ThicknessChoices(material).Any(Function(t) Math.Abs(t - facts.Thickness) < 0.001) Then
                    thicknessBox.Text = Fmt(facts.Thickness)
                Else
                    notes.Add("Joonisel on paksus " & Fmt(facts.Thickness) & " mm, aga valitud materjali tabelis seda ei ole.")
                End If
            End If
            Dim radii = marks.Where(Function(m) Not Double.IsNaN(m.Radius)).Select(Function(m) m.Radius).ToList()
            If radii.Count > 0 Then ApplyRadius(Fmt(radii.Min()), 90)
        End If

        Dim setup = CurrentSetupFromInputs()
        If facts.Thickness > 0 AndAlso Math.Abs(facts.Thickness - setup.Thickness) > 0.001 Then
            notes.Add("NB! Joonise paksus " & Fmt(facts.Thickness) & " mm, kontrolli arvutus on paksusega " & Fmt(setup.Thickness) & " mm.")
            ' 1.28.1: see peab olema otsuse real näha (sisendi kirjeldust alates 15.12.2026 ei näidata).
            drawingAlerts.Add("Joonise järgi on paksus " & Fmt(facts.Thickness) & " mm, arvutus on paksusega " & Fmt(setup.Thickness) & " mm. Kontrolli paksus.")
        End If
        ' 1.28.1 (Jüri 24.12.2026: 8 mm detail arvutati vaikimisi 0,5 mm paksusega, sest joonise paksust ei loetud): kui paksust
        ' jooniselt ei leitud, öeldakse see otsuse real välja, kuni kasutaja paksuse ise valib.
        drawingThicknessUnknown = Not (facts.Thickness > 0)
        If setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing OrElse Not (setup.Thickness > 0) Then
            Diagnostics.Warn("Pinnalaotus", "Vali materjal, paksus, matriits ja tempel, siis ava pinnalaotus uuesti.", fileName)
            Return
        End If
        Dim result = DrawingBendCheck.Check(marks, setup, verified, If(mapped, blank, Nothing))
        lastFlatMarks = If(mapped, marks, Nothing)
        lastFlatThickness = If(preferDrawingFacts AndAlso facts.Thickness > 0, facts.Thickness, setup.Thickness)
        lastFlatBlank = If(mapped, blank, Nothing)

        Dim lines As New List(Of String)
        Dim sources As New List(Of String)
        If pdf IsNot Nothing Then sources.Add(Path.GetFileName(pdf))
        If cad IsNot Nothing Then sources.Add(Path.GetFileName(cad))
        lines.Add("Fail: " & String.Join(" + ", sources) & If(cad Is Nothing, " (DXF/DWG-i ei ole)", ""))
        If facts.Any Then lines.Add(facts.Describe())
        If blank IsNot Nothing Then
            lines.Add("Lahtilaotus: " & blank.Describe())
        ElseIf pdfFlatText IsNot Nothing Then
            lines.Add(pdfFlatText)
        End If
        lines.Add("Valitud: " & setup.Material.Name & " · t " & Fmt(setup.Thickness) & " mm · " & If(String.IsNullOrWhiteSpace(setup.Machine), "pink valimata", setup.Machine))
        lines.Add(If(Not result.CanBend, "PIIRANG ÜLETATUD", If(result.MachineCheckComplete, "Pingi kontroll läbitud", "Pingi kontroll osaline")) &
                  If(Double.IsNaN(result.MaxTons), "", " · suurim paine ≈ " & Fmt(result.MaxTons) & " t"))
        lines.Add("")
        For Each bend In result.Bends
            lines.Add("Paine " & bend.Index.ToString() & " · " & Fmt(bend.Angle) & "° " & If(bend.Up, "üles", "alla") &
                      " · R" & Fmt(bend.Radius) & " · pikkus " & Fmt(bend.Length) & " mm · mahaarv. " & Fmt(bend.Deduction) & " mm" &
                      If(Double.IsNaN(bend.RequiredTons), "", " · ≈ " & Fmt(bend.RequiredTons) & " t") & " · " & bend.Source)
        Next
        lines.Add("")
        lines.AddRange(result.Problems.Select(Function(p) "✖ " & p))
        lines.AddRange(result.Notes.Concat(notes).Select(Function(n) "⚠ " & n))
        lines.Add("")
        lines.Add(If(preferDrawingFacts, "Painded tuletati faili " & notesSource & " lõikevaatest. Võrdle nurki ja suundi joonisega.",
                     "Märge DOWN/UP ja nurk on loetud failist " & notesSource & ", kontrolli need joonisega."))

        Diagnostics.EventInfo("Pinnalaotus: painete kontroll", String.Join(Environment.NewLine, lines), fileName)
        ' Painutatud detail Painutuse põhiaknasse (STEP-režiim: PL töökoja mahaarvamistega, tööriistad, 3D ja lahtilaotus).
        ' Kasutaja 15.12.2026: aruande akent ei näidata, detail avaneb kohe Painutuses (otsus ja põhjus on vaate all).
        ' Ainult siis, kui avada ei saa, tuleb lühike probleemi aken koos logiga, mille saab Jürile saata.
        Dim opened = lastFlatMarks IsNot Nothing AndAlso OpenBentInBending()
        If opened Then
            If pdf IsNot Nothing AndAlso cad Is Nothing Then
                Dim comparison = CheckPdfHistory(pdf, lastFlatBlank, lastFlatMarks, lastFlatThickness)
                If comparison <> "" Then
                    notes.Add(comparison)
                    Diagnostics.Warn("PDF-i avamistulemus muutus", comparison, pdf)
                    UiMessage.Show(Me, comparison, "Võrdle PDF-i avamistulemust", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End If
            End If
            stepLabel.Text = String.Join(Environment.NewLine, {stepLabel.Text, facts.Describe()}.Concat(notes))
            Return
        End If
        If pdf IsNot Nothing AndAlso cad Is Nothing Then
            Dim previous = CheckPdfHistory(pdf, Nothing, Nothing, 0)
            If previous <> "" Then lines.Add(previous)
        End If
        Dim reason = If(lastFlatMarks Is Nothing,
                        "Paindejooni ei õnnestunud lahtilaotuse kontuuriga siduda, seepärast ei saa detaili Painutuses avada.",
                        "Painutatud detaili ei õnnestunud lahtilaotusest teha (3D/STEP).")
        Diagnostics.Warn("Pinnalaotus", reason, fileName)
        ' Ka NAS-i vigade logisse (admin näeb, kellel milline joonis ei avanenud).
        NasErrorLog.Report("Painutus: detaili ei saanud avada", New System.IO.InvalidDataException(reason & Environment.NewLine & String.Join(Environment.NewLine, lines)), fileName, Diagnostics.LogPath)
        ' 1.18.0: joonised lähevad veateatega kaasa (vestluse kaudu), et viga saaks sama failiga uurida.
        ShowFlatProblem(reason, String.Join(Environment.NewLine, lines), {pdf, cad, fileName})
    End Sub

    Private Shared Function CheckPdfHistory(pdf As String, blank As FlatBlank, marks As IEnumerable(Of DrawingBendMark), thickness As Double) As String
        Dim folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "PDF-avamisajalugu")
        Try
            Dim history As New PdfReadHistory(folder, pdf)
            If blank IsNot Nothing Then Return history.Remember(blank, marks, thickness)
            Dim previous = history.Previous()
            Return If(previous = "", "", "See PDF avanes varem. Varem loeti " & previous & ".")
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.EventInfo("PDF-i võrdluskirjet ei saanud kasutada", ex.Message, pdf)
            Return ""
        End Try
    End Function

    ''' <summary>Probleem: lühike põhjus, logi (aruanne) ja nupp "Saada Jürile" (1.18.0: Lehemeistri vestluse kaudu koos
    ''' raporti ja joonistega; meiliprogrammi ei avata).</summary>
    Private Sub ShowFlatProblem(reason As String, report As String, Optional files As IEnumerable(Of String) = Nothing)
        Dim window As New Form With {.Text = "Detaili ei saanud Painutuses avada", .Width = 900, .Height = 460, .StartPosition = FormStartPosition.CenterParent, .ShowIcon = False}
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(12)}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {.Text = "✖ " & reason, .AutoSize = True, .MaximumSize = New Size(850, 0), .ForeColor = Color.FromArgb(180, 30, 30),
                                            .Font = New Font("Segoe UI", 11, FontStyle.Bold), .Margin = New Padding(0, 0, 0, 8)}, 0, 0)
        Dim box As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .WordWrap = False,
                                      .Dock = DockStyle.Fill, .Font = New Font("Consolas", 9.5F), .Text = reason & Environment.NewLine & Environment.NewLine & report}
        layout.Controls.Add(box, 0, 1)
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 8, 0, 0)}
        Dim close As New Button With {.Text = "Sulge", .AutoSize = True}
        Dim send As New Button With {.Text = "Saada Jürile", .AutoSize = True, .Tag = "primary"}
        AddHandler close.Click, Sub() window.Close()
        Dim attached = If(files, Enumerable.Empty(Of String)()).Where(Function(item) Not String.IsNullOrEmpty(item)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        AddHandler send.Click, Async Sub()
                                   send.Enabled = False
                                   send.Text = "Saadan…"
                                   Dim sent = Await Diagnostics.SendToDeveloperAsync(window, "Painutus: " & reason, box.Text, attached)
                                   If window.IsDisposed Then Return
                                   ' Saadetud teadet ei saadeta kogemata teist korda.
                                   send.Text = If(sent, "Saadetud ✓", "Saada Jürile")
                                   send.Enabled = Not sent
                               End Sub
        buttons.Controls.Add(close) : buttons.Controls.Add(send)
        layout.Controls.Add(buttons, 0, 2)
        window.Controls.Add(layout)
        AppTheme.Apply(window)
        box.Select(0, 0)
        window.Show(Me)
    End Sub

    Private Sub TryLoadBlankOnly(cad As String)
        Dim problem As String = Nothing
        If Not TryLoadBlank(cad, problem) Then Diagnostics.Warn("Pinnalaotus", "DXF/DWG-i ei saanud lahtilaotusena lugeda: " & problem, cad)
    End Sub

    Private Shared Function ContourBounds(blank As FlatBlank) As (MinX As Double, MinY As Double, W As Double, H As Double)
        Dim xs As New List(Of Double), ys As New List(Of Double)
        For Each segment In blank.Contour
            If segment.IsArc Then
                Dim sweep = segment.A1 - segment.A0
                If sweep <= 0 Then sweep += 2 * Math.PI
                For k = 0 To 36
                    xs.Add(segment.CX + segment.R * Math.Cos(segment.A0 + sweep * k / 36))
                    ys.Add(segment.CY + segment.R * Math.Sin(segment.A0 + sweep * k / 36))
                Next
            Else
                xs.Add(segment.X1) : xs.Add(segment.X2) : ys.Add(segment.Y1) : ys.Add(segment.Y2)
            End If
        Next
        If xs.Count = 0 Then Return (0.0, 0.0, 0.0, 0.0)
        Return (xs.Min(), ys.Min(), xs.Max() - xs.Min(), ys.Max() - ys.Min())
    End Function

    Private Sub ShowFlatDrawingResult(report As String, Optional plate As Boolean = False, Optional allowSourceCut As Boolean = True)
        Dim window As New Form With {.Text = If(plate, "PDF-ist loetud plaat", "Pinnalaotus · painete kontroll"), .Width = 980, .Height = 560, .StartPosition = FormStartPosition.CenterParent}
        Dim box As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .WordWrap = False,
                                      .Dock = DockStyle.Fill, .Font = New Font("Consolas", 10), .Text = report}
        window.Controls.Add(box)
        If lastFlatBlank IsNot Nothing OrElse loadedBlank IsNot Nothing Then
            Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 44, .FlowDirection = FlowDirection.LeftToRight}
            Dim save As New Button With {.Text = "Salvesta lõike-DXF (laserile)", .AutoSize = True}
            Dim reportedBlank = If(lastFlatBlank, loadedBlank)
            AddHandler save.Click, Sub()
                                       If Not plate OrElse reportedBlank Is loadedBlank Then ExportFlatCut()
                                   End Sub
            If allowSourceCut Then buttons.Controls.Add(save)
            If plate Then
                Dim stepExport As New Button With {.Text = "Salvesta STEP…", .AutoSize = True}
                AddHandler stepExport.Click, Sub()
                                                If reportedBlank Is loadedBlank AndAlso reportedBlank Is lastFlatBlank AndAlso lastFlatMarks IsNot Nothing AndAlso lastFlatMarks.Count = 0 Then SaveBentStep()
                                            End Sub
                AddHandler window.Activated, Sub()
                                                 save.Enabled = reportedBlank Is loadedBlank
                                                 stepExport.Enabled = save.Enabled AndAlso reportedBlank Is lastFlatBlank AndAlso lastFlatMarks IsNot Nothing AndAlso lastFlatMarks.Count = 0
                                             End Sub
                buttons.Controls.Add(stepExport)
            ElseIf lastFlatMarks IsNot Nothing Then
                Dim model As New Button With {.Text = "Salvesta 3D mudel (STEP, STL, DXF)", .AutoSize = True}
                AddHandler model.Click, Sub() ExportBentModel()
                buttons.Controls.Add(model)
                Dim openBent As New Button With {.Text = "Ava uuesti Painutuses (3D, PL, tööriistad)", .AutoSize = True}
                AddHandler openBent.Click, Sub()
                                               If OpenBentInBending() Then window.Close()
                                           End Sub
                buttons.Controls.Add(openBent)
            End If
            window.Controls.Add(buttons)
        End If
        box.Select(0, 0)
        window.Show(Me)
    End Sub

    ''' <summary>Voldib lahtilaotuse joonise nurkade järgi ja salvestab 3D mudeli (STEP, STL ja 3D DXF).</summary>
    Private Sub ExportBentModel()
        Try
            If lastFlatBlank Is Nothing OrElse lastFlatMarks Is Nothing OrElse Not (lastFlatThickness > 0) Then Return
            Dim folder As String
            Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali kaust 3D mudeli jaoks"), .UseDescriptionForTitle = True}
                dialog.SelectedPath = ExportDialogFolder()
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                folder = dialog.SelectedPath
            End Using
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: 3D mudel", "Kaust=" & folder)
                Dim mesh = BentModelBuilder.Build(lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, lastFlatBlank.Cutouts)
                Dim rawName = If(String.IsNullOrWhiteSpace(nameBox.Text), "detail", nameBox.Text.Trim())
                Dim baseName = String.Join("_", rawName.Split(Path.GetInvalidFileNameChars())) & "_painutatud"
                Dim stepFile = Path.Combine(folder, baseName & ".step")
                Dim stlFile = Path.Combine(folder, baseName & ".stl")
                Dim dxfFile = Path.Combine(folder, baseName & "_3D.dxf")
                For Each target In {stepFile, stlFile, dxfFile}
                    If File.Exists(target) Then Throw New IOException("Fail on juba olemas: " & target)
                Next
                Dim stepNote As String
                Dim cornerNote = ""
                Try
                    Dim faceCount = BentSolidStep.Write(stepFile, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, cutouts:=lastFlatBlank.Cutouts)
                    stepNote = "STEP: tahkis, " & faceCount.ToString(CultureInfo.CurrentCulture) & " tahku."
                Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
                    ' 1.20.0 (kasutaja 23.12.2026: programm ei teinud kandikust 3D mudelit, sest nurkades ei ole leevendusi): ristuvate
                    ' painete nurk tehakse leevendusega (kahe painde ühine tsoon välja lõigatud) ja see öeldakse teates välja.
                    Try
                        If File.Exists(stepFile) Then File.Delete(stepFile)
                        Dim cornerReport As New BentSolidReport With {.SimplifyCorners = True}
                        Dim faceCount = BentSolidStep.Write(stepFile, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, cornerReport, lastFlatBlank.Cutouts)
                        If cornerReport.CornerCuts.Count = 0 Then Throw New InvalidDataException(ex.Message)
                        stepNote = "STEP: tahkis, " & faceCount.ToString(CultureInfo.CurrentCulture) & " tahku."
                        cornerNote = "Nurga leevendused (" & cornerReport.CornerCuts.Count.ToString(CultureInfo.CurrentCulture) & "): STEP-is on ristuvate painete nurgas kuni " &
                            Fmt(cornerReport.ReliefSide) & " mm ruut välja lõigatud. Kontrolli, et see sobib detailile."
                        stepNote &= " " & cornerNote
                    Catch second As Exception When TypeOf second Is InvalidDataException OrElse TypeOf second Is InvalidOperationException OrElse TypeOf second Is IOException
                        If File.Exists(stepFile) Then File.Delete(stepFile)
                        stepNote = "STEP-i ei tehtud: " & second.Message
                        stepFile = ""
                    End Try
                End Try
                mesh.WriteStl(stlFile)
                mesh.WriteDxf(dxfFile)
                RememberExportFolder(folder)
                operation.Complete("STEP=" & stepFile & Environment.NewLine & "STL=" & stlFile & Environment.NewLine & "DXF=" & dxfFile & Environment.NewLine & mesh.Describe() & Environment.NewLine & stepNote)
                ' 1.13.76: tulemus teatena (enne aken, mida pidi OK-ga sulgema); STEP-i puudumine on hoiatus.
                UiToast.NotifyFolder(Me, "3D mudel salvestatud: " & String.Join(", ", New String() {stepFile, stlFile, dxfFile}.Where(Function(file) file <> "").Select(Function(file) Path.GetFileName(file))) &
                                     If(stepFile = "" AndAlso stepNote <> "", Environment.NewLine & stepNote, "") &
                                     If(cornerNote = "", "", Environment.NewLine & cornerNote), folder, If(stepFile = "" OrElse cornerNote <> "", ToastKind.Warning, ToastKind.Success))
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "3D mudeli salvestamine", ex, lastFolder)
        End Try
    End Sub

    ''' <summary>Kirjutab painutatud detaili tahkisena STEP-iks (ajutisse kausta) ja avab selle Painutuses nagu tavalise STEP-i:
    ''' lahtilaotus töökoja mahaarvamistega (PL), tööriistad, pingi kontroll ja lõike-DXF painde joontega.</summary>
    Private Function OpenBentInBending() As Boolean
        Try
            drawingSimSteps = Nothing
            If lastFlatBlank Is Nothing OrElse lastFlatMarks Is Nothing OrElse Not (lastFlatThickness > 0) Then Return False
            Dim rawName = If(String.IsNullOrWhiteSpace(nameBox.Text), "detail", nameBox.Text.Trim())
            Dim baseName = String.Join("_", rawName.Split(Path.GetInvalidFileNameChars()))
            Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "painutatud")
            Directory.CreateDirectory(folder)
            Dim stepFile = Path.Combine(folder, baseName & ".step")
            ' Kandik (ristuvad painded nurgasälguga): nurk lihtsustatakse mudelis, töökoja lahtilaotus paneb sälgu tipu tagasi.
            Dim cornerReport As New BentSolidReport With {.SimplifyCorners = True}
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: ava Painutuses", "STEP=" & stepFile)
                Dim faceCount = BentSolidStep.Write(stepFile, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, cornerReport, lastFlatBlank.Cutouts)
                operation.Complete("Tahke " & faceCount.ToString(CultureInfo.InvariantCulture) & If(cornerReport.Notes.Count = 0, "", Environment.NewLine & String.Join(Environment.NewLine, cornerReport.Notes)))
            End Using
            pendingStepCorners = cornerReport
            Try
                bentPreview = PreviewQuads(BentModelBuilder.Build(lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, lastFlatBlank.Cutouts))
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException
                bentPreview = Nothing
                Diagnostics.EventInfo("Pinnalaotus: 3D-vaadet ei tehtud", ex.Message, stepFile)
            End Try
            LoadStep(stepFile)
            ShowView("3d", view3dButton)
            FillDrawingBendGrid()
            UpdateDrawingBendPanel()
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Painutatud mudeli avamine Painutuses", ex, lastFolder)
            Return False
        End Try
    End Function

    ''' <summary>Painutatud võrk 3D-vaatele: lehe tasapind horisontaalseks (Y üles), iga kolmnurk nelinurgana (viimane tipp korduv).</summary>
    ' 1.13.67: murdeservad ja sujuv varjutus (BentMeshPreview); enne oli iga kolmnurk eraldi tahk kõigi külgedega (triibud ja diagonaalid).
    Private Shared Function PreviewQuads(mesh As BentMesh) As List(Of MeshQuad)
        Return BentMeshPreview.Quads(mesh)
    End Function

    ''' <summary>Salvestab joonise laotuse puhta lõike-DXF-ina (kontuur ja avad), nagu Lõike-DXF lahtilaotuse režiimis.</summary>
    Private Sub ExportFlatCut()
        Dim blank = If(lastFlatBlank, loadedBlank)
        If blank Is Nothing Then Return
        Try
            Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), "loige", nameBox.Text)
            Dim written = AskDxfTarget(DxfSorter.Drawing.CleanName(baseName) & "_loige.dxf")
            If written Is Nothing Then Return
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: lõike-DXF", "Fail=" & written)
                SaveDxfTo(written, Function(folder) blank.WriteCutDxf(folder, baseName))
                operation.Complete("Fail=" & written & Environment.NewLine & blank.Describe())
                ShowSavedDxf(written)
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Lõike-DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub

    ' ---- Joonise painete tabel Painutuses: nurk, suund ja siseraadius on muudetavad nagu tavalisel detailil ----

    Private ReadOnly drawingBendGrid As New DataGridView With {.Width = 402, .Height = 120, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly drawingBendPanel As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Margin = Padding.Empty, .Visible = False}
    Private fillingDrawingBends As Boolean
    Private drawingRebuildPending As Boolean

    Private Function BuildDrawingBendPanel() As Control
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Nr", .HeaderText = "Nr", .ReadOnly = True, .FillWeight = 30, .SortMode = DataGridViewColumnSortMode.NotSortable})
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Nurk", .HeaderText = "Nurk", .FillWeight = 50, .SortMode = DataGridViewColumnSortMode.NotSortable,
                                                                        .ToolTipText = "Paindenurk sirgest nagu PDF-i märkes (DOWN 89° = 89). Lõikevaates on sisenurk 180 − nurk (89 → 91°). Kui lõige ei ole paindejoonega risti, näitab see väiksemat nurka (10° kaldjoonel → 173° ehk 7°)."})
        Dim directionColumn As New DataGridViewComboBoxColumn With {.Name = "Suund", .HeaderText = "Suund", .FlatStyle = FlatStyle.Flat, .FillWeight = 62}
        directionColumn.Items.Add("Üles") : directionColumn.Items.Add("Alla")
        drawingBendGrid.Columns.Add(directionColumn)
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "SiseR", .HeaderText = "Sise-R", .FillWeight = 50, .SortMode = DataGridViewColumnSortMode.NotSortable,
                                                                        .ToolTipText = "Painde siseraadius (mm)"})
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Pikkus", .HeaderText = "Pikkus", .ReadOnly = True, .FillWeight = 58, .SortMode = DataGridViewColumnSortMode.NotSortable,
                                                                        .ToolTipText = "Paindejoone pikkus (mm), lõigatud kontuuriga"})
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Mahaarv", .HeaderText = "Maha", .ReadOnly = True, .FillWeight = 52, .SortMode = DataGridViewColumnSortMode.NotSortable,
                                                                        .ToolTipText = "Mahaarvamine (mm) valitud tööriistadega"})
        drawingBendGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Jõud", .HeaderText = "t", .ReadOnly = True, .FillWeight = 36, .SortMode = DataGridViewColumnSortMode.NotSortable,
                                                                        .ToolTipText = "Vajalik jõud (t)"})
        AddHandler drawingBendGrid.CurrentCellDirtyStateChanged, Sub()
                                                                     If drawingBendGrid.IsCurrentCellDirty AndAlso TypeOf drawingBendGrid.CurrentCell Is DataGridViewComboBoxCell Then drawingBendGrid.CommitEdit(DataGridViewDataErrorContexts.Commit)
                                                                 End Sub
        AddHandler drawingBendGrid.CellValueChanged, Sub(sender, e)
                                                         If fillingDrawingBends OrElse e.RowIndex < 0 Then Return
                                                         ApplyDrawingBendEdit(e.RowIndex, e.ColumnIndex)
                                                     End Sub
        AddHandler drawingBendGrid.DataError, Sub(sender, e) e.ThrowException = False
        Dim tableHint As New Label With {.Text = "Joonise painded. Nurk on sirgest nagu PDF-i märkes (DOWN 89° = 89, lõikes näha 91°). Muuda nurka, suunda või siseraadiust: 3D, lahtilaotus (PL) ja kontroll arvutatakse uuesti.",
                                    .AutoSize = True, .MaximumSize = New Size(410, 0), .Tag = "muted"}
        drawingBendPanel.Controls.Add(tableHint)
        drawingBendPanel.Controls.Add(drawingBendGrid)
        Dim saveStepButton As New Button With {.Text = "Salvesta STEP…", .AutoSize = True}
        AddHandler saveStepButton.Click, Sub() SaveBentStep()
        drawingBendPanel.Controls.Add(saveStepButton)
        Return drawingBendPanel
    End Function

    ' AppTheme seab tabelid kirjutuskaitstuks ja terve rea valikuga; see tabel on sisestuseks.
    Private Sub StyleDrawingBendGrid()
        drawingBendGrid.SelectionMode = DataGridViewSelectionMode.CellSelect
        drawingBendGrid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False
        drawingBendGrid.ColumnHeadersDefaultCellStyle.Font = New Font("Segoe UI", 9, FontStyle.Bold)
        drawingBendGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        drawingBendGrid.ScrollBars = ScrollBars.Vertical
        drawingBendGrid.ReadOnly = False
        For Each columnName In {"Nr", "Pikkus", "Mahaarv", "Jõud"}
            drawingBendGrid.Columns(columnName).ReadOnly = True
        Next
    End Sub

    Private Sub UpdateDrawingBendPanel()
        drawingBendPanel.Visible = inputMode = "step" AndAlso bentPreview IsNot Nothing AndAlso lastFlatMarks IsNot Nothing
    End Sub

    ''' <summary>Täidab tabeli joonise painetega. Sama ridade arvu korral uuendatakse ainult arvutatud veerge (sisestatav lahter võib olla redigeerimisel).</summary>
    ' Joonise painded, mille järgi tabel täideti.
    Private filledMarks As List(Of DrawingBendMark)

    Private Sub FillDrawingBendGrid()
        If lastFlatMarks Is Nothing Then Return
        fillingDrawingBends = True
        Try
            ' 1.40.0: ka siis, kui uuel joonisel on sama palju paindeid – muidu jäid tabelisse eelmise joonise nurk, suund ja raadius.
            Dim rebuildRows = drawingBendGrid.Rows.Count <> lastFlatMarks.Count OrElse filledMarks IsNot lastFlatMarks
            If rebuildRows Then
                filledMarks = lastFlatMarks
                drawingBendGrid.EndEdit()
                drawingBendGrid.Rows.Clear()
                For Each mark In lastFlatMarks
                    drawingBendGrid.Rows.Add("", If(Double.IsNaN(mark.Angle), "", Fmt(mark.Angle)), If(mark.Up, "Üles", "Alla"), If(Double.IsNaN(mark.Radius), "", Fmt(mark.Radius)), "", "", "")
                Next
            End If
            Dim result As StepShopResult = Nothing
            Try
                Dim setup = CurrentSetupFromInputs()
                If setup.Material IsNot Nothing AndAlso setup.Die IsNot Nothing AndAlso setup.Punch IsNot Nothing AndAlso setup.Thickness > 0 Then
                    result = DrawingBendCheck.Check(lastFlatMarks, setup, verified, lastFlatBlank)
                End If
            Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidDataException
                Diagnostics.EventInfo("Pinnalaotus: painete tabeli kontroll", ex.Message, Nothing)
            End Try
            Dim checkedIndex = 0
            For i = 0 To lastFlatMarks.Count - 1
                Dim mark = lastFlatMarks(i)
                Dim gridRow = drawingBendGrid.Rows(i)
                gridRow.Cells("Nr").Value = "P" & (i + 1).ToString(CultureInfo.InvariantCulture)
                gridRow.Cells("Pikkus").Value = Fmt(mark.Length)
                Dim bend As StepBendInfo = Nothing
                If Not Double.IsNaN(mark.Angle) Then
                    If result IsNot Nothing AndAlso checkedIndex < result.Bends.Count Then bend = result.Bends(checkedIndex)
                    checkedIndex += 1
                End If
                gridRow.Cells("Mahaarv").Value = If(bend Is Nothing OrElse Double.IsNaN(bend.Deduction), "", bend.Deduction.ToString("0.00", CultureInfo.CurrentCulture))
                gridRow.Cells("Mahaarv").ToolTipText = If(bend Is Nothing, "", bend.Source)
                gridRow.Cells("Jõud").Value = If(bend Is Nothing OrElse Double.IsNaN(bend.RequiredTons), "", bend.RequiredTons.ToString("0.#", CultureInfo.CurrentCulture))
            Next
            Dim rowHeight = If(drawingBendGrid.Rows.Count > 0, drawingBendGrid.Rows(0).Height, drawingBendGrid.RowTemplate.Height)
            Dim wanted = drawingBendGrid.ColumnHeadersHeight + Math.Min(Math.Max(drawingBendGrid.Rows.Count, 2), 10) * rowHeight + 4
            If drawingBendGrid.Height <> wanted Then drawingBendGrid.Height = wanted
        Finally
            fillingDrawingBends = False
        End Try
    End Sub

    Private Shared Function TryReadNumber(value As Object, ByRef number As Double) As Boolean
        Dim text = If(value?.ToString(), "").Trim().Replace("°", "").Replace(",", ".")
        Return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, number) AndAlso Double.IsFinite(number)
    End Function

    Private Sub ApplyDrawingBendEdit(rowIndex As Integer, columnIndex As Integer)
        If lastFlatMarks Is Nothing OrElse rowIndex >= lastFlatMarks.Count Then Return
        Dim mark = lastFlatMarks(rowIndex)
        Dim cell = drawingBendGrid.Rows(rowIndex).Cells(columnIndex)
        Dim editedColumn = drawingBendGrid.Columns(columnIndex).Name
        Dim number As Double
        Select Case editedColumn
            Case "Nurk"
                If Not TryReadNumber(cell.Value, number) OrElse number < 0.5 OrElse number > 179 Then
                    cell.ErrorText = "Nurk peab olema 0,5…179 kraadi."
                    Return
                End If
                mark.Angle = number
            Case "SiseR"
                If Not TryReadNumber(cell.Value, number) OrElse number <= 0 Then
                    cell.ErrorText = "Siseraadius peab olema suurem kui 0 mm."
                    Return
                End If
                ' 1.28.1: üle 1000 mm raadiuse korral ütles lahter "peab olema suurem kui 0 mm".
                If number > 1000 Then
                    cell.ErrorText = "Siseraadius võib olla kuni 1000 mm."
                    Return
                End If
                mark.Radius = number
            Case "Suund"
                mark.Up = String.Equals(If(cell.Value?.ToString(), ""), "Üles", StringComparison.Ordinal)
            Case Else
                Return
        End Select
        cell.ErrorText = ""
        If drawingRebuildPending Then Return
        drawingRebuildPending = True
        ' Ehitus käib pärast lahtri sündmust, et tabelit ei muudetaks selle enda sündmuse sees.
        BeginInvoke(New Action(Sub()
                                   drawingRebuildPending = False
                                   RebuildBentFromGrid()
                               End Sub))
    End Sub

    Private Sub ResetDrawingAlerts()
        drawingAlerts.Clear()
        drawingThicknessUnknown = False
        drawingThicknessFailed = Double.NaN
    End Sub

    ''' <summary>True: avatud detail on tehtud joonisest (lahtilaotus + paindemärked), mitte valmis STEP-mudelist.</summary>
    Private Function IsDrawingDerived() As Boolean
        Return inputMode = "step" AndAlso stepModel IsNot Nothing AndAlso stepModel.Corners IsNot Nothing AndAlso lastFlatMarks IsNot Nothing AndAlso lastFlatBlank IsNot Nothing
    End Function

    ''' <summary>Joonise hoiatused otsuse reale (tühi, kui neid ei ole või detail ei ole joonisest tehtud).</summary>
    Private Function DrawingAlertText() As String
        If Not IsDrawingDerived() Then Return ""
        Dim lines As New List(Of String)
        If drawingThicknessUnknown Then
            lines.Add("Paksust jooniselt ei leitud: arvutus on paksusega " & Fmt(Thickness()) & " mm. Kontrolli paksus joonisega; kui valid teise paksuse, arvutatakse detail uuesti.")
        End If
        lines.AddRange(drawingAlerts)
        Return String.Join(" ", lines)
    End Function

    ''' <summary>1.28.1 (Jüri 24.12.2026: joonisest avatud detailil õiget paksust valides tuli "STEP-i lehe paksus on 0,5 mm. Vali sama
    ''' paksus."): joonisest tehtud detailil ei ole paksus mudeli omadus, vaid kasutaja valik – detail ehitatakse valitud paksusega
    ''' uuesti (nagu painete tabeli muutmisel). False = see ei ole joonisest tehtud detail või selle paksusega ei õnnestunud.</summary>
    Private Function RebuildDrawingForThickness(newThickness As Double) As Boolean
        If Not IsDrawingDerived() OrElse loadingStep OrElse Not (newThickness > 0) Then Return False
        If Not Double.IsNaN(drawingThicknessFailed) AndAlso Math.Abs(drawingThicknessFailed - newThickness) < 0.0001 Then Return False
        If drawingRebuildPending Then Return True
        drawingRebuildPending = True
        ' Ehitus käib pärast arvutuse sündmust (LoadStep kutsub ise uue arvutuse).
        BeginInvoke(New Action(Sub()
                                   drawingRebuildPending = False
                                   If IsDisposed OrElse Not IsDrawingDerived() Then Return
                                   Dim previous = lastFlatThickness
                                   Diagnostics.EventInfo("Pinnalaotus: paksus muudetud", Fmt(previous) & " → " & Fmt(newThickness) & " mm", Nothing)
                                   ' Kasutaja valis paksuse ise: märkus "paksust jooniselt ei leitud" kaob juba uue arvutuse otsuse realt.
                                   Dim wasUnknown = drawingThicknessUnknown
                                   drawingThicknessUnknown = False
                                   lastFlatThickness = newThickness
                                   If RebuildBentKeepingView() Then
                                       drawingThicknessFailed = Double.NaN
                                   Else
                                       lastFlatThickness = previous
                                       drawingThicknessUnknown = wasUnknown
                                       drawingThicknessFailed = newThickness
                                       ' Viga on näidatud; otsuse rida ei tohi jääda arvutamise teate peale: uus arvutus ütleb, mis paksusega detail praegu on.
                                       RecalculateNow()
                                   End If
                               End Sub))
        Return True
    End Function

    ''' <summary>True: selle paksusega joonisest detaili teha ei õnnestunud (viga on kasutajale juba näidatud).</summary>
    Private Function DrawingThicknessRefused(asked As Double) As Boolean
        Return IsDrawingDerived() AndAlso Not Double.IsNaN(drawingThicknessFailed) AndAlso Math.Abs(drawingThicknessFailed - asked) < 0.0001
    End Function

    ''' <summary>Ehitab muudetud nurkade/raadiustega detaili uuesti ja avab Painutuses samas vaates, kus kasutaja oli.</summary>
    Private Sub RebuildBentFromGrid()
        Dim changes = String.Join("; ", lastFlatMarks.Select(Function(m, i) "P" & (i + 1).ToString(CultureInfo.InvariantCulture) & " " & Fmt(m.Angle) & "° " & If(m.Up, "üles", "alla") & " R" & Fmt(m.Radius)))
        Diagnostics.EventInfo("Pinnalaotus: painded muudetud", changes, Nothing)
        RebuildBentKeepingView()
    End Sub

    ''' <summary>Teeb joonisest detaili uuesti (painete tabeli või paksuse järgi) ja jätab ette sama vaate. False = ei õnnestunud.</summary>
    Private Function RebuildBentKeepingView() As Boolean
        Dim keepView = currentView
        Dim sideView = viewPicker.SelectedIndex = 1
        If Not OpenBentInBending() Then Return False
        Select Case keepView
            Case "flat"
                If viewFlatButton.Enabled Then ShowView("flat")
            Case "sim"
                If viewSimButton.Enabled Then ShowView("sim")
            Case "protocol"
                If viewProtocolButton.Enabled Then ShowView("protocol")
            Case Else
                If sideView Then ShowView("3d", viewSideButton)
        End Select
        Return True
    End Function

    ' ---- Pinnalaotuse simulatsioon: painded painutatakse 3D-s ükshaaval tabeli järjekorras (kokkupõrkeid tööriistadega ei kontrollita) ----

    Private Const DrawingSimFrames As Integer = 16
    Private drawingSimSteps As List(Of List(Of List(Of MeshQuad)))
    Private drawingSimOrder As List(Of Integer)
    Private drawingSimIndex As Integer
    Private drawingSimFraction As Double = 1

    ' Joonisest on olemas painutatud 3D-võrk (3D-detaili vaade).
    Private Function HasDrawingPreview() As Boolean
        Return inputMode = "step" AndAlso bentPreview IsNot Nothing AndAlso lastFlatMarks IsNot Nothing AndAlso lastFlatBlank IsNot Nothing
    End Function

    ' 1.15.0: kui sama detaili saab näidata pingis (profiil, plaan ja tegelik kontuur), käib simulatsioon seal, mitte eraldi voltimisena.
    Private Function IsDrawingSimMode() As Boolean
        ' 1.24.0: mitmes suunas painutatud STEP-detail painutatakse samas 3D-vaates mudeli enda pindadega (SolidFold).
        If HasStepFold() Then Return True
        Return HasDrawingPreview() AndAlso Not (simPlan IsNot Nothing AndAlso simTools IsNot Nothing AndAlso simPlan.Steps.Count + simPlan.Failures.Count > 0 AndAlso CurrentOutline() IsNot Nothing)
    End Function

    ' ---- STEP-mudeli simulatsioon (1.24.0, kasutaja 23.12.2026: "painutamise simulatsioon ei näita enam detaili") ----
    ' Pingi simulatsioon töötab ainult profiilil (kõik painded paralleelsed); karbil, kandikul ja hargneval detailil oli simulatsiooni
    ' vaade tühi. Nüüd painutatakse mudel 3D-s sammhaaval painete tabeli (või kasutaja) järjekorras. Kokkupõrkeid ei kontrollita.
    Private stepFold As SolidFold
    Private stepFoldModel As SheetMetalModel
    Private stepFoldProblem As String = ""
    Private stepFoldEnvelope As (Low As Vec3, High As Vec3)

    ' Seob mudeli pinnad äärte ja painetega üks kord mudeli kohta (tööriistade vahetus mudelit ei muuda).
    Private Sub EnsureStepFold()
        If stepFoldModel Is stepModel Then Return
        stepFoldModel = stepModel
        stepFold = Nothing
        stepFoldProblem = ""
        If stepModel Is Nothing Then Return
        Try
            stepFold = SolidFold.Create(stepModel, stepFoldProblem)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException OrElse
            TypeOf ex Is ArithmeticException OrElse TypeOf ex Is KeyNotFoundException OrElse TypeOf ex Is NullReferenceException
            stepFold = Nothing
            stepFoldProblem = ex.Message
        End Try
        If stepFold Is Nothing Then Diagnostics.EventInfo("Painde kontroll: STEP-i simulatsiooni ei saa näidata", stepFoldProblem, stepName)
    End Sub

    Private Function HasStepFold() As Boolean
        Return stepFold IsNot Nothing AndAlso stepFoldModel Is stepModel AndAlso bentPreview Is Nothing AndAlso IsGeneralStepPart()
    End Function

    ''' <summary>1.41.0: mitmes suunas painutatud STEP-detaili pinnad koos painde rea numbriga: tabelist valitud paine on 3D-pildil
    ''' roheline ja klõps paindel valib selle rea.</summary>
    Private Sub TagStepBends()
        If stepModel Is Nothing OrElse stepShop Is Nothing OrElse stepSolidMesh Is Nothing Then Return
        EnsureStepFold()
        If stepFold Is Nothing OrElse stepFoldModel IsNot stepModel Then Return
        Dim rows As New Dictionary(Of Integer, Integer)
        For number = 0 To stepShop.Bends.Count - 1
            rows(stepShop.Bends(number).Index) = number
        Next
        Dim tagged = stepFold.Frame(stepFold.StageFractions(Nothing, -1, 1), Function(bend) If(rows.ContainsKey(bend), rows(bend), -1))
        If tagged.Count > 0 Then stepSolidMesh = tagged
    End Sub

    ' Painete tabeli read → mudeli painete numbrid.
    Private Function StepFoldBends(rows As IEnumerable(Of Integer)) As List(Of Integer)
        Return rows.Select(Function(rowIndex) If(rowIndex >= 0 AndAlso rowIndex < stepShop.Bends.Count, stepShop.Bends(rowIndex).Index, -1)).ToList()
    End Function

    ' Järjekord ja vaate ümbris; kaadreid ette ei arvutata (pindade teisendus on kiire), loend annab ainult sammude arvu.
    Private Function BuildStepFoldSim() As Boolean
        drawingSimSteps = Nothing
        Dim count = stepShop.Bends.Count
        If count = 0 Then Return False
        Dim ownOrder = ActiveOrder(count)
        drawingSimOrder = If(ownOrder IsNot Nothing, ownOrder.ToList(), Enumerable.Range(0, count).ToList())
        stepFoldEnvelope = stepFold.Envelope(StepFoldBends(drawingSimOrder))
        drawingSimSteps = drawingSimOrder.Select(Function(unused) New List(Of List(Of MeshQuad))).ToList()
        Return True
    End Function

    Private Sub DrawStepFoldSim()
        If drawingSimSteps Is Nothing OrElse drawingSimSteps.Count = 0 OrElse drawingSimOrder Is Nothing Then Return
        drawingSimIndex = Math.Min(Math.Max(drawingSimIndex, 0), drawingSimSteps.Count - 1)
        Dim fraction = Math.Min(Math.Max(drawingSimFraction, 0), 1)
        Dim quads = stepFold.Frame(stepFold.StageFractions(StepFoldBends(drawingSimOrder), drawingSimIndex, fraction))
        ' Kogu liikumise ümbris nähtamatute punktidena, et vaade animatsiooni ajal ei hüppaks (nagu joonise simulatsioonil).
        quads.Add(New MeshQuad With {.Corners = New Vec3() {stepFoldEnvelope.Low, stepFoldEnvelope.Low, stepFoldEnvelope.Low, stepFoldEnvelope.Low}, .Normal = New Vec3(0, 0, 0)})
        quads.Add(New MeshQuad With {.Corners = New Vec3() {stepFoldEnvelope.High, stepFoldEnvelope.High, stepFoldEnvelope.High, stepFoldEnvelope.High}, .Normal = New Vec3(0, 0, 0)})
        canvas3D.Display(quads)
        Dim rowIndex = drawingSimOrder(drawingSimIndex)
        Dim bend = stepShop.Bends(rowIndex)
        canvas3D.SetOverlay(UiText.Translate("Samm") & " " & (drawingSimIndex + 1).ToString(CultureInfo.InvariantCulture) & "/" & drawingSimSteps.Count.ToString(CultureInfo.InvariantCulture) &
                            " · P" & (rowIndex + 1).ToString(CultureInfo.InvariantCulture) & " " & UiText.Translate(If(bend.Up, "üles", "alla")) &
                            " · " & Fmt(Math.Round(bend.Angle * fraction, 1)) & "° / " & Fmt(bend.Angle) & "°" & If(Double.IsNaN(bend.Radius), "", " · R" & Fmt(bend.Radius)) &
                            Environment.NewLine & UiText.Translate("Painutamise järjekord 3D-s; kokkupõrkeid tööriistade ja pingiga ei kontrollita."))
        RefreshOrderStripForFrame()
    End Sub

    ''' <summary>Kaadrid iga painde kohta: eelmised painded valmis, see paine nurgast 0 lõppnurgani, järgmised veel sirged.
    ''' Igale kaadrile lisatakse kogu liikumise ümbris nähtamatute punktidena, et vaade animatsiooni ajal ei hüppaks.</summary>
    Private Function BuildDrawingSim() As Boolean
        If HasStepFold() Then Return BuildStepFoldSim()
        drawingSimSteps = Nothing
        drawingSimOrder = Enumerable.Range(0, lastFlatMarks.Count).Where(Function(i) Not Double.IsNaN(lastFlatMarks(i).Angle) AndAlso lastFlatMarks(i).Angle > 0).ToList()
        If drawingSimOrder.Count = 0 Then Return False
        ' 1.17.0: kasutaja määratud järjekord (märkide numbrid); kokkupõrkeid siin ei kontrollita, nagu joonise järjekorralgi.
        If current Is Nothing Then
            Dim ownOrder = ActiveOrder(drawingSimOrder.Count)
            If ownOrder IsNot Nothing Then drawingSimOrder = BendOrdering.ArrangeBends(drawingSimOrder, ownOrder).ToList()
        End If
        Dim previousCursor = Cursor
        Cursor = Cursors.WaitCursor
        Try
            Dim steps As New List(Of List(Of List(Of MeshQuad)))
            Dim everyQuad As New List(Of MeshQuad)
            For stepNumber = 0 To drawingSimOrder.Count - 1
                Dim frames As New List(Of List(Of MeshQuad))
                For k = 0 To DrawingSimFrames
                    Dim fraction = k / CDbl(DrawingSimFrames)
                    Dim stepMarks As New List(Of DrawingBendMark)
                    For orderIndex = 0 To stepNumber
                        Dim source = lastFlatMarks(drawingSimOrder(orderIndex))
                        Dim angle = If(orderIndex < stepNumber, source.Angle, Math.Max(0.5, source.Angle * fraction))
                        stepMarks.Add(New DrawingBendMark With {.X1 = source.X1, .Y1 = source.Y1, .X2 = source.X2, .Y2 = source.Y2,
                                                              .Angle = angle, .Up = source.Up, .Radius = source.Radius, .Length = source.Length, .KFactor = source.KFactor})
                    Next
                    Dim quads = PreviewQuads(BentModelBuilder.Build(lastFlatBlank.Contour, lastFlatBlank.Holes, stepMarks, lastFlatThickness, lastFlatBlank.Cutouts))
                    ' Samad pooled samade värvidega nagu 3D-detailil (ApplyStepProfile).
                    If bentPreview IsNot Nothing AndAlso turnedBent Is bentPreview Then SheetSkins.Turn(quads)
                    frames.Add(quads)
                    everyQuad.AddRange(quads)
                Next
                steps.Add(frames)
            Next
            Dim minX = Double.MaxValue, minY = Double.MaxValue, minZ = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue, maxZ = Double.MinValue
            For Each quad In everyQuad
                For Each corner In quad.Corners
                    minX = Math.Min(minX, corner.X) : maxX = Math.Max(maxX, corner.X)
                    minY = Math.Min(minY, corner.Y) : maxY = Math.Max(maxY, corner.Y)
                    minZ = Math.Min(minZ, corner.Z) : maxZ = Math.Max(maxZ, corner.Z)
                Next
            Next
            ' Nullnormaaliga nelinurgad jäetakse joonistamisel välja, aga need loetakse vaate ümbrise sisse.
            Dim low As New Vec3(minX, minY, minZ), high As New Vec3(maxX, maxY, maxZ)
            For Each frames In steps
                For Each quads In frames
                    quads.Add(New MeshQuad With {.Corners = New Vec3() {low, low, low, low}, .Normal = New Vec3(0, 0, 0)})
                    quads.Add(New MeshQuad With {.Corners = New Vec3() {high, high, high, high}, .Normal = New Vec3(0, 0, 0)})
                Next
            Next
            drawingSimSteps = steps
            Return True
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            Diagnostics.EventInfo("Pinnalaotus: simulatsiooni ei saanud teha", ex.Message, Nothing)
            canvas3D.SetOverlay("Simulatsiooni ei saanud teha: " & ex.Message)
            Return False
        Finally
            Cursor = previousCursor
        End Try
    End Function

    ''' <summary>Simulatsiooni vaade avati: näidatakse valmis detaili, ▶ Esita painutab algusest.</summary>
    Private Sub StartDrawingSim()
        If drawingSimSteps Is Nothing AndAlso Not BuildDrawingSim() Then Return
        drawingSimIndex = drawingSimSteps.Count - 1
        drawingSimFraction = 1
        DrawDrawingSim()
    End Sub

    Private Sub StopDrawingSim()
        canvas3D.SetOverlay(Nothing)
        If bentPreview IsNot Nothing Then
            canvas3D.Display(bentPreview)
        ElseIf HasStepFold() Then
            canvas3D.Display(stepSolidMesh)
        End If
    End Sub

    Private Sub DrawDrawingSim()
        If HasStepFold() Then
            DrawStepFoldSim()
            Return
        End If
        If drawingSimSteps Is Nothing OrElse drawingSimSteps.Count = 0 Then Return
        drawingSimIndex = Math.Min(Math.Max(drawingSimIndex, 0), drawingSimSteps.Count - 1)
        Dim fraction = Math.Min(Math.Max(drawingSimFraction, 0), 1)
        Dim frame = CInt(Math.Round(fraction * DrawingSimFrames))
        canvas3D.Display(drawingSimSteps(drawingSimIndex)(frame))
        Dim markIndex = drawingSimOrder(drawingSimIndex)
        Dim mark = lastFlatMarks(markIndex)
        ' 1.24.0: pildile joonistatud tekst tõlgitakse siin (vaade ise seda ei tõlgi).
        canvas3D.SetOverlay(UiText.Translate("Samm") & " " & (drawingSimIndex + 1).ToString(CultureInfo.InvariantCulture) & "/" & drawingSimSteps.Count.ToString(CultureInfo.InvariantCulture) &
                            " · P" & (markIndex + 1).ToString(CultureInfo.InvariantCulture) & " " & UiText.Translate(If(mark.Up, "üles", "alla")) &
                            " · " & Fmt(Math.Round(mark.Angle * fraction, 1)) & "° / " & Fmt(mark.Angle) & "°" & If(Double.IsNaN(mark.Radius), "", " · R" & Fmt(mark.Radius)) &
                            Environment.NewLine & UiText.Translate("Painutamise järjekord 3D-s; kokkupõrkeid tööriistade ja pingiga ei kontrollita."))
        ' 1.13.32: esitamise ajal uuendatakse riba ainult sammu muutumisel (BendCheckForm.SimulationView).
        RefreshOrderStripForFrame()
    End Sub

    Private Sub StepDrawingSim(delta As Integer)
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        If drawingSimSteps Is Nothing AndAlso Not BuildDrawingSim() Then Return
        If drawingSimFraction < 1 AndAlso delta < 0 Then
            drawingSimFraction = 1
        Else
            drawingSimIndex = Math.Min(Math.Max(drawingSimIndex + delta, 0), drawingSimSteps.Count - 1)
            drawingSimFraction = 1
        End If
        DrawDrawingSim()
    End Sub

    Private Sub PlayDrawingSim()
        If simTimer.Enabled Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            Return
        End If
        If drawingSimSteps Is Nothing AndAlso Not BuildDrawingSim() Then Return
        If drawingSimIndex >= drawingSimSteps.Count - 1 AndAlso drawingSimFraction >= 1 Then
            drawingSimIndex = 0
            drawingSimFraction = 0
        End If
        simPlayButton.Text = "■ Peata"
        simClock.Restart()
        simTimer.Start()
        DrawDrawingSim()
    End Sub

    Private Sub AdvanceDrawingSim()
        If drawingSimSteps Is Nothing OrElse currentView <> "sim" Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            Return
        End If
        Dim drawnIndex = drawingSimIndex
        Dim drawnFraction = drawingSimFraction
        drawingSimFraction += 0.03 * simScrub.Speed * SimTickRatio()
        If drawingSimFraction >= 1.4 Then
            ' Lühike paus lõppnurgas, siis järgmine paine.
            If drawingSimIndex >= drawingSimSteps.Count - 1 Then
                drawingSimFraction = 1
                simTimer.Stop()
                simPlayButton.Text = "▶ Esita"
            Else
                drawingSimIndex += 1
                drawingSimFraction = 0
            End If
        End If
        ' 1.13.32 (jõudlus): paus lõppnurgas on seisev kaader (osa ≥ 1 näidatakse 1-na), seda ei joonistata uuesti.
        If simTimer.Enabled AndAlso drawnIndex = drawingSimIndex AndAlso drawnFraction >= 1 AndAlso drawingSimFraction >= 1 Then Return
        DrawDrawingSim()
    End Sub

    ''' <summary>Salvestab painutatud detaili (tabeli praeguste nurkade ja raadiustega) tahkise STEP-failina.</summary>
    Private Sub SaveBentStep()
        If lastFlatBlank Is Nothing OrElse lastFlatMarks Is Nothing OrElse Not (lastFlatThickness > 0) Then Return
        Dim rawName = If(String.IsNullOrWhiteSpace(nameBox.Text), "detail", nameBox.Text.Trim())
        Dim baseName = String.Join("_", rawName.Split(Path.GetInvalidFileNameChars()))
        Dim target As String = Nothing
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta detail STEP-ina"), .Filter = UiMessage.DialogFilter("STEP (*.step)|*.step|STEP (*.stp)|*.stp"),
                                                 .FileName = baseName & ".step", .OverwritePrompt = True}
            dialog.InitialDirectory = ExportDialogFolder()
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            target = dialog.FileName
        End Using
        Try
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: salvesta STEP", "Fail=" & target)
                Dim faceCount = BentSolidStep.Write(target, baseName, lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatMarks, lastFlatThickness, cutouts:=lastFlatBlank.Cutouts)
                Dim angles = String.Join(", ", lastFlatMarks.Select(Function(m, i) "P" & (i + 1).ToString(CultureInfo.InvariantCulture) & " " & Fmt(m.Angle) & "° " & If(m.Up, "üles", "alla") & " R" & Fmt(m.Radius)))
                operation.Complete("Tahke " & faceCount.ToString(CultureInfo.InvariantCulture) & Environment.NewLine & angles)
                ShowSavedDxf(target)
                UiToast.NotifyFolder(Me, "STEP salvestatud: " & Path.GetFileName(target) & Environment.NewLine & angles, Path.GetDirectoryName(target))
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "STEP-i salvestamine", ex, target)
        End Try
    End Sub
End Class
