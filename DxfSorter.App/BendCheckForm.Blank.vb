Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Import

' Lahtilaotus ilma paindejoonteta: CAD-i lehtmetalli laotuse eksport, kus on ainult lõikekontuur ja avad
' (SolidWorksi "flat pattern" DXF, ka DWG). Paindejooni failis ei ole, seega painded jäävad kasutaja sisestuseks,
' aga mõõt, avad ja lõike-DXF tulevad otse jooniselt. Paksus, materjal, raadiused ja nurgad loetakse joonise tekstist.
Partial Friend Class BendCheckForm

    Private loadedBlank As FlatBlank

    ''' <summary>Proovib faili lugeda lahtilaotusena. False = ei ole laotus (põhjus problem'is), siis proovitakse külgvaadet.</summary>
    Private Function TryLoadBlank(fileName As String, ByRef problem As String, Optional preferSideProfile As Boolean = False) As Boolean
        Dim blank As FlatBlank
        Try
            blank = FlatBlank.Load(fileName)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
            problem = ex.Message
            Return False
        End Try
        ' Külgvaade võib samuti olla suletud kontuur. Mõlemast otsast suletud ühtlase paksusega profiil
        ' on tugevam tunnus kui pelgalt kontuuri sulgumine. Laotuse märge või avad kinnitavad laotuse.
        If preferSideProfile AndAlso blank.Holes.Count = 0 AndAlso blank.InnerLoops = 0 AndAlso
            blank.SplinesAsArcs = 0 AndAlso blank.SplinesAsLines = 0 Then
            Dim profiles = BendProfileDetector.DetectDrawing(blank.Document, requireClosedEnds:=True)
            If profiles.Count = 1 AndAlso profiles(0).Certain Then
                Dim facts = DrawingFactsFor(fileName, blank.Document)
                If Not facts.MentionsFlatPattern AndAlso Not Double.IsFinite(facts.FlatLength) AndAlso
                    (Not Double.IsFinite(facts.Thickness) OrElse BendProfileDetector.MatchingThickness(profiles, facts).Count = 1) Then
                    LoadSideProfiles(fileName, profiles)
                    Return True
                End If
            End If
        End If
        LoadBlank(fileName, blank)
        Return True
    End Function

    ''' <summary>Joonise tekstist loetud andmed: kõrval olev sama nimega PDF ja joonise enda tekstid kokku.</summary>
    Private Function DrawingFactsFor(fileName As String, document As netDxf.DxfDocument) As DrawingFacts
        Dim text As New Text.StringBuilder()
        Dim pdf = If(Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase), fileName, DrawingMaterial.CompanionPdf(fileName))
        If pdf IsNot Nothing Then
            Try
                text.AppendLine(PdfImporter.PlainText(pdf))
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Painde kontroll: joonise PDF-i teksti ei saanud lugeda", ex.Message, pdf)
            End Try
        End If
        Try
            text.AppendLine(DrawingFacts.TextFromDocument(document))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Painde kontroll: joonise tekste ei saanud lugeda", ex.Message, fileName)
        End Try
        Return DrawingFacts.FromText(text.ToString())
    End Function

    ''' <summary>Näitab jooniselt loetud laotust: mõõt, avad, joonise andmed; täidab materjali, paksuse ja tööriistad.</summary>
    Private Sub LoadBlank(fileName As String, blank As FlatBlank, Optional readFacts As DrawingFacts = Nothing,
                          Optional plate As Boolean = False, Optional bendsKnown As Boolean = False)
        Dim facts = If(readFacts, DrawingFactsFor(fileName, blank.Document))
        Dim notes As New List(Of String)

        ' Materjal enne paksust: paksuse valik sõltub materjali tabelist.
        Dim materialNote = AutoSelectMaterial(fileName, If(facts.Thickness > 0, facts.Thickness, Thickness()), If(readFacts?.MaterialToken, Nothing))
        If materialNote <> "" Then notes.Add(materialNote)
        If facts.Thickness > 0 AndAlso Math.Abs(facts.Thickness - Thickness()) > 0.001 Then
            Dim material = SelectedMaterial()
            If material IsNot Nothing AndAlso bystronic.ThicknessChoices(material).Any(Function(t) Math.Abs(t - facts.Thickness) < 0.001) Then
                thicknessBox.Text = Fmt(facts.Thickness)
                notes.Add("Paksus joonise järgi: " & Fmt(facts.Thickness) & " mm.")
            Else
                notes.Add("Joonisel on paksus " & Fmt(facts.Thickness) & " mm, aga valitud materjali tabelis seda ei ole: paksus jäi muutmata.")
            End If
        End If

        CloseStep()
        ' Eelmise detaili ääred ei kehti uuele joonisele (kasutaja 18.12.2026: lahtilaotuse kõrval oli eelmise U-profiili 3D).
        ' Tühi tabel = 3D tühi ja teade "sisesta ääred", kuni kasutaja sisestab või painded tulevad jooniselt.
        SetRows(Array.Empty(Of Double)())
        loadedBlank = blank
        nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
        ' Paindejoon jookseb üle kitsama külje: pikkus on laotuse pikkus, laius paindepikkus.
        If blank.Width >= CDbl(partWidthBox.Minimum) AndAlso blank.Width <= CDbl(partWidthBox.Maximum) Then
            partWidthBox.Value = CDec(Math.Round(blank.Width, 2))
        Else
            notes.Add("Paindepikkus " & Fmt(blank.Width) & " mm ei mahu sisestusvälja: jäi muutmata.")
        End If

        ' Väikseim joonisel olev siseraadius valib tööriistad (suurema raadiusega painded tuleb eraldi üle vaadata).
        If facts.Radii.Count > 0 Then
            ApplyRadius(Fmt(facts.Radii.Min()), 90)
            If facts.Radii.Count > 1 Then
                notes.Add("Joonisel on mitu raadiust (" & String.Join("; ", facts.Radii.Select(Function(r) "R" & Fmt(r))) &
                          "): tööriistad on valitud väikseima järgi, teised painded vaata eraldi üle.")
            End If
        End If

        Dim lines As New List(Of String) From {"Lõikekontuur jooniselt · " & blank.Describe()}
        If facts.Any Then lines.Add(facts.Describe())
        If facts.FlatLength > 0 Then
            Dim gap = Math.Abs(facts.FlatLength - blank.Length)
            lines.Add(If(gap <= 1,
                "Joonise laotusmõõt ja mõõdetud kontuur langevad kokku (vahe " & Fmt(gap) & " mm).",
                "NB! Joonisel on laotus " & Fmt(facts.FlatLength) & " mm, kontuurist mõõdetud " & Fmt(blank.Length) &
                " mm (vahe " & Fmt(gap) & " mm). Kontrolli, kas DXF on sama detaili laotus."))
        End If
        lines.Add(If(plate, "Tasapinnaline plaat · paindeid pole.",
                     "Paindejooni failis ei ole: sisesta ääremõõdud ja nurgad tabelisse, siis arvutab programm mahaarvamised. " &
                     "Lõike-DXF-i saad salvestada kohe nupuga all."))
        lines.AddRange(notes)
        stepLabel.Text = String.Join(Environment.NewLine, lines)

        Diagnostics.EventInfo("Painde kontroll: lõikekontuur jooniselt", blank.Describe() & Environment.NewLine & facts.Describe(), fileName)
        SetInputMode("blank")
        ShowView("3d", view3dButton)
        exportButton.Enabled = True
        dirty = False
        RecalculateNow()
        ' Paindejoonteta kontuuri järel on 3D tühi ja ääri ei ole: miks nii on ja mida teha, peab olema näha.
        If Not plate AndAlso Not bendsKnown Then
            UiToast.Notify(Me, DxfSorter.UiText.Translate("Joonisel ei ole paindejooni: lisa need Joonestuses (Paindejoon) või sisesta ääremõõdud ja nurgad tabelisse.") &
                           If(blank.Separate > 0, Environment.NewLine & DxfSorter.UiText.Translate("Joonisel on mitu eraldi kontuuri, loeti ainult suurim."), ""), ToastKind.Warning)
        End If
    End Sub

    ''' <summary>Salvestab jooniselt loetud lõikekontuuri DXF-ina (kaared kaartena, avad ringidena).</summary>
    Private Sub ExportBlank()
        Try
            Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), "loige", nameBox.Text)
            Dim written = AskDxfTarget(DxfSorter.Drawing.CleanName(baseName) & "_loige.dxf")
            If written Is Nothing Then Return
            Using operation = Diagnostics.BeginOperation("Pinnalaotus: lõike-DXF", "Fail=" & written)
                SaveDxfTo(written, Function(folder) loadedBlank.WriteCutDxf(folder, baseName))
                operation.Complete("Fail=" & written & Environment.NewLine & "Liik=lõikekontuur jooniselt" & Environment.NewLine & loadedBlank.Describe())
                ShowSavedDxf(written)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Lõike-DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub
End Class
