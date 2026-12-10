Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' „DXF + Pink“: lõike-DXF ja Xpert 320 pingi programm (.bpx) samast lahtilaotusest samasse kausta.
Partial Friend Class BendCheckForm
    Private ReadOnly pressButton As New Button With {.Text = "DXF + Pink…", .AutoSize = True, .Enabled = False}

    Private Sub ExportWithPress(sender As Object, e As EventArgs)
        If currentSetup Is Nothing OrElse currentSetup.Die Is Nothing OrElse currentSetup.Punch Is Nothing OrElse currentSetup.Material Is Nothing Then
            MessageBox.Show(Me, "Vali enne materjal, matriits ja tempel.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If SelectedMachine() <> PressBrakeMachine.Xpert320Name Then
            MessageBox.Show(Me, "Pingi programmi oskab Lehemeister praegu teha ainult Xpert 320 jaoks (.bpx)." & Environment.NewLine &
                            "Xpert 150 jaoks on vaja üht väikese pingi enda salvestatud programmi näidiseks.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If inputMode = "tray" OrElse pdfLayout IsNot Nothing OrElse loadedBlank IsNot Nothing AndAlso stepShop Is Nothing Then
            MessageBox.Show(Me, "Selle sisendi (karp, PDF-laotus, jooniselt loetud kontuur) pingi programmi veel ei tehta. Kasuta STEP-i, DWG/DXF joonist painde märgetega või mõõte.",
                            "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim pattern As FlatPattern
        Dim bends As List(Of BpxBend)
        ' STEP-i tegelik kontuur (avad, aknad, väljalõiked) alati, kui see on olemas — ka siis, kui STEP tunti ära profiilina.
        ' Mõõtudest ristkülik ainult käsitsi sisestatud mõõtudel (kontuuri pole).
        Dim fromStep = stepShop IsNot Nothing AndAlso stepShop.Pattern IsNot Nothing AndAlso stepShop.Pattern.Contours.Count > 0
        If fromStep Then
            If stepShop.CornersMissing Then
                MessageBox.Show(Me, "Kandiku nurgasälke ei saanud lahtilaotuses taastada: seda lahtilaotust ei salvestata.", "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            pattern = stepShop.Pattern
            bends = stepShop.Bends.Select(Function(b) New BpxBend With {.BendIndex = b.Index, .Angle = b.Angle, .Up = b.Up, .Deduction = b.Deduction, .Tons = b.RequiredTons}).ToList()
        ElseIf current IsNot Nothing Then
            Dim profile = BpxExport.ProfilePattern(current, CDbl(partWidthBox.Value))
            pattern = profile.Pattern
            bends = profile.Bends
        Else
            Return
        End If
        Dim settings As New BpxSettings With {
            .Thickness = currentSetup.Thickness, .Material = BpxExport.MachineMaterial(currentSetup.Material.Name),
            .UpperTool = currentSetup.Punch.Name, .LowerTool = currentSetup.Die.Name}
        Try
            ' Programm enne kausta valikut: vigane lahtilaotus ei jäta poolikut paari.
            BpxExport.Split(pattern, bends)
            Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust lõike-DXF-i ja pingi programmi jaoks", .UseDescriptionForTitle = True}
                If lastFolder IsNot Nothing Then dialog.SelectedPath = lastFolder
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                lastFolder = dialog.SelectedPath
            End Using
            Using operation = Diagnostics.BeginOperation("Painde kontroll: DXF + Pink", "Kaust=" & lastFolder)
                Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), If(stepName = "", "painutus", stepName), nameBox.Text)
                settings.Name = baseName
                Dim dxf = If(fromStep, StepFlatExport.Export(pattern, lastFolder, baseName, markingsBox.Checked),
                    FlatPatternExport.Export(current, CDbl(partWidthBox.Value), lastFolder, baseName, currentSetup.Thickness, markingsBox.Checked))
                Dim program = Path.ChangeExtension(dxf, ".bpx")
                Dim part As BpxPart
                Try
                    part = BpxExport.Write(program, pattern, bends, settings)
                Catch
                    File.Delete(dxf)
                    Throw
                End Try
                operation.Complete(String.Join(Environment.NewLine, New String() {
                    "DXF=" & dxf, "Programm=" & program, "Materjal=" & settings.Material & " (" & currentSetup.Material.Name & ")", "Paksus=" & Fmt(settings.Thickness),
                    "Tööriistad=" & settings.UpperTool & " / " & settings.LowerTool, "Pinnad=" & part.Surfaces.Count.ToString(),
                    "Painded=" & String.Join(" | ", part.Lines.Select(Function(l) Fmt(180 - l.Bend.Angle) & "° " & If(l.Bend.Up, "üles", "alla") & " L" & Fmt(l.Bend.Deduction)))}))
                lastExport = dxf
                dirty = False
                exportInfo.Text = "Salvestatud · " & Path.GetFileName(dxf) & " + " & Path.GetFileName(program)
                openFolderButton.Visible = True
                MessageBox.Show(Me, "Salvestatud:" & Environment.NewLine & Path.GetFileName(dxf) & Environment.NewLine & Path.GetFileName(program) & Environment.NewLine & Environment.NewLine &
                    "Pingis: ava programm, lase pingil arvutada järjestus, tööriistade paigutus ja tagatoed, vaata simulatsioon läbi." & Environment.NewLine &
                    "Materjal pingis: " & settings.Material & ". Esimene detail proovimaterjalist ja mõõda üle.",
                    "DXF + Pink", MessageBoxButtons.OK, MessageBoxIcon.Information)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "DXF + Pink", ex, lastFolder)
        End Try
    End Sub
End Class
