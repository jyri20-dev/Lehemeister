Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Pingi programm (.bpx) tagasi Painutusse (1.13.80, kasutaja 22.12.2026: "saaks selle faili laadida tagasi ka programmi, et vajadusel
' muuta painutusel"). Loetakse profiil: välismõõdud, nurgad, suunad, paksus, materjal, tööriistad ja pink. Avasid programmis ei ole, seega
' sellisest detailist lõike-DXF-i ei salvestata (reegel: DXF on alati detaili tegelik kontuur); salvestatakse uus pingi programm.
Partial Friend Class BendCheckForm
    ' Avatud pingi programmi või külgvaatega PDF-i tee (detail ilma kontuurita); tühi, kui detail on joonisest, STEP-ist või käsitsi.
    Private openedProgram As String = ""

    Private Sub OpenPressProgram(fileName As String)
        Dim profile = BpxImport.ReadProfile(fileName)
        ResetDetail()
        Dim missing As New List(Of String)
        If profile.PressMachine <> "" AndAlso machineBox.Items.Contains(profile.PressMachine) Then
            machineBox.SelectedItem = profile.PressMachine
        Else
            missing.Add("pink " & profile.Machine)
        End If
        Dim small = profile.PressMachine = PressBrakeMachine.Xpert150Name
        Dim same = Function(a As String, b As String) String.Equals(If(a, "").Replace(" ", ""), If(b, "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
        ' Pingi nimi → meie nimi: täpne nimi, muidu sama pingi vaste. Üldnimele (By Steel) vastab mitu materjali: siis valib kasutaja.
        Dim materials = materialBox.Items.OfType(Of BendMaterial)().ToList()
        Dim matches = materials.Where(Function(m) same(m.Name, profile.Material)).ToList()
        If matches.Count = 0 Then matches = materials.Where(Function(m) same(If(small, BpxExport.Xpert150Material(m.Name), BpxExport.MachineMaterial(m.Name)), profile.Material)).ToList()
        If matches.Count = 1 Then
            materialBox.SelectedItem = matches(0)
        Else
            missing.Add("materjal " & profile.Material & If(matches.Count > 1, " (sobib mitu, vali õige)", ""))
        End If
        thicknessBox.Text = Fmt(profile.Thickness)
        outerOption.Checked = True
        Dim die = dieBox.Items.OfType(Of DieChoice)().FirstOrDefault(Function(c) same(BpxExport.MachineTool(c.Tool.Name, profile.PressMachine, True), profile.LowerTool))
        If die Is Nothing Then missing.Add("matriits " & profile.LowerTool.Trim()) Else dieBox.SelectedItem = die
        Dim punch = punchBox.Items.OfType(Of PunchChoice)().FirstOrDefault(Function(c) same(BpxExport.MachineTool(c.Tool.Name, profile.PressMachine, False), profile.UpperTool))
        If punch Is Nothing Then missing.Add("tempel " & profile.UpperTool.Trim()) Else punchBox.SelectedItem = punch
        FillProfileRows(profile.Sides, profile.Angles)
        If Double.IsFinite(profile.Length) AndAlso profile.Length >= CDbl(partWidthBox.Minimum) AndAlso profile.Length <= CDbl(partWidthBox.Maximum) Then
            partWidthBox.Value = CDec(profile.Length)
        Else
            missing.Add("painde pikkus")
        End If
        nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
        openedProgram = fileName
        ' 1.17.0: programmis salvestatud painete järjekord jääb alles ja läheb uuesti salvestades faili tagasi.
        If profile.Order IsNot Nothing AndAlso profile.Order.Length > 1 AndAlso profile.Order.Length = profile.Angles.Length Then
            userOrder = profile.Order
            userOrderPart = OrderPartKey(profile.Order.Length)
        End If
        RecalculateNow()
        Dim lines As New List(Of String) From {"Avatud pingi programm " & Path.GetFileName(fileName) & " (" & profile.Material & ", " & profile.UpperTool.Trim() & " / " & profile.LowerTool.Trim() & ")."}
        If missing.Count > 0 Then lines.Add("Vali ise: " & String.Join(", ", missing) & ".")
        lines.AddRange(profile.Notes)
        lines.Add("Programmis ei ole avasid ega väljalõikeid: salvestada saab ainult pingi programmi, lõike-DXF tee joonisest.")
        stepLabel.Text = String.Join(Environment.NewLine, lines)
        dirty = False
    End Sub

    Private Sub FillProfileRows(sides As IList(Of Double), angles As IList(Of Double))
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Clear()
            ForgetOrder()
            For i = 0 To sides.Count - 1
                Dim last = i = sides.Count - 1
                Dim index = flangeGrid.Rows.Add("", Fmt(sides(i)), If(last, "", Fmt(Math.Abs(angles(i)))), If(Not last AndAlso angles(i) < 0, "Alla", "Üles"), "", "")
                flangeGrid.Rows(index).Cells("Sirgelt").Value = False
            Next
            StyleRows()
        Finally
            filling = False
        End Try
    End Sub

    ''' <summary>True, kui detail on pingi programmist ja lõikefaili sellest teha ei tohi (kasutajale öeldakse põhjus).</summary>
    Private Function ProgramWithoutContour() As Boolean
        If openedProgram = "" OrElse inputMode <> "manual" Then Return False
        UiMessage.Show(Me, "See detail on loetud pingi programmist või joonise külgvaatest, kus ei ole avasid ega kuju. Lõike-DXF-i sellest ei salvestata: ava detaili lahtilaotus (DXF/DWG) või STEP." & Environment.NewLine &
                       "Muudetud pingi programmi salvestab nupp ""BPX"".", "Lõike-DXF", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return True
    End Function

    ''' <summary>Pingi programmist avatud ja muudetud detail: ainult uus .bpx.</summary>
    Private Sub SaveChangedProgram(machine As String)
        If machine <> PressBrakeMachine.Xpert150Name Then
            UiMessage.Show(Me, "Xpert 320 programm sisaldab detaili kontuuri koos avadega, mida pingi failist tagasi ei loeta. Ava detaili joonis või STEP ja salvesta programm sealt." & Environment.NewLine &
                           "Xpert 150 programmi (ainult profiil) saad siit salvestada.", "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
        Dim settings = BpxExport.SettingsFor(machine, currentSetup, "", toolContours)
        settings.BendOrder = ActiveOrder(current.BendCount)
        Dim profile = BpxExport.ProfileFrom(current)
        Dim target As String
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Salvesta pingi programm"), .Filter = UiMessage.DialogFilter("Pingi programm (*.bpx)|*.bpx"), .DefaultExt = "bpx",
            .AddExtension = True, .OverwritePrompt = True, .InitialDirectory = Path.GetDirectoryName(openedProgram), .FileName = nameBox.Text.Trim() & ".bpx"}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            target = dialog.FileName
        End Using
        settings.Name = Path.GetFileNameWithoutExtension(target)
        If Not PressNamesForm.Confirm(Me, machine, currentSetup.Material.Name, currentSetup.Punch.Name, currentSetup.Die.Name, settings) Then Return
        ' Kõigepealt ajutine fail: vigane programm ei kirjuta olemasolevat üle.
        Dim staging = CreateExportStaging(target)
        Try
            Dim staged = Path.Combine(staging.FullName, "programm.bpx")
            BpxExport.WriteProfile(staged, profile.Sides, profile.Angles, CDbl(partWidthBox.Value), settings)
            File.Move(staged, target, True)
        Finally
            staging.Delete(True)
        End Try
        dirty = False
        Diagnostics.EventInfo("Pingi programm muudetud", settings.Material & ", " & settings.UpperTool & " / " & settings.LowerTool, target)
        If settings.Notes.Count = 0 Then
            UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(target), Path.GetDirectoryName(target))
        Else
            UiMessage.Show(Me, "Salvestatud: " & Path.GetFileName(target) & Environment.NewLine & Environment.NewLine & String.Join(Environment.NewLine, settings.Notes), "Pingi fail", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub
End Class
