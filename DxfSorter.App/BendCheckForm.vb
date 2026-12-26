Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Painde kontroll (1.8.0): materjal, paksus, matriits, tempel ja ääred ridadena (pikkus, paindenurk, suund) → pinnalaotus Bystronicu tabelist või operaatorite
' kinnitustest; profiili visand ja lahtilõige; DXF painde joontega (kiht BEND); kinnitatud tulemuse lisamine (kinnitatud.csv).
' Arvutus on DxfSorter.Core/Bending-is (kontroll BendRegression); see aken ainult kogub valikud ja näitab tulemust.
Partial Friend Class BendCheckForm
    Inherits Form

    Private ReadOnly materialBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 240}
    Private ReadOnly thicknessBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDown, .Width = 240}
    Private ReadOnly dieBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 240}
    Private ReadOnly punchBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 240}
    ' Painutuspink: pingi kinnitused (kinnitatud.csv veerg pink) kehtivad ainult sellele pingile.
    ' Väljad ühe laiusega (240), et vasak paneel oleks joondatud (kasutaja 19.12.2026: "vaata seda disaini ilusamaks").
    Private ReadOnly machineBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 240}
    ' Siseraadius: näitab arvutatud raadiust; muutmisel (Enter või lahtrist lahkumine) valitakse selle järgi matriits ja tempel.
    Private ReadOnly radiusField As New TextBox With {.Width = 240, .AccessibleName = "Esimese painde siseraadius millimeetrites"}
    Private ReadOnly outerRadiusValue As New Label With {.AutoSize = True, .Text = "—", .Margin = New Padding(3, 6, 3, 0),
        .AccessibleName = "Esimese painde välisraadius millimeetrites"}
    Private ReadOnly radiusNote As New Label With {.AutoSize = True, .MaximumSize = New Size(410, 0), .Tag = "muted", .Visible = False}
    Private radiusShown As String = ""
    Private radiusNoteTools As String = ""
    Private ReadOnly outerOption As New RadioButton With {.Text = "Välismõõdud", .AutoSize = True, .Checked = True}
    Private ReadOnly innerOption As New RadioButton With {.Text = "Sisemõõdud", .AutoSize = True}
    ' Üks rida = üks äär ja sellele järgnev paine (nurk sirgest, suund); viimase rea painet ei kasutata.
    Private ReadOnly flangeGrid As New DataGridView With {.Width = 400, .Height = 210, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .EditMode = DataGridViewEditMode.EditOnEnter}
    Private ReadOnly addRowButton As New Button With {.Text = "+ Lisa", .AutoSize = True, .Tag = "compact", .AccessibleName = "Lisa järgmine äär"}
    Private ReadOnly removeRowButton As New Button With {.Text = "Eemalda", .AutoSize = True, .Tag = "compact", .AccessibleName = "Eemalda viimane äär"}
    Private Const DefaultBendLength As Decimal = 100D
    Private ReadOnly partWidthBox As New NumericUpDown With {.Minimum = 1, .Maximum = 20000, .DecimalPlaces = 1, .Value = DefaultBendLength, .Width = 240}
    Private ReadOnly nameBox As New TextBox With {.Width = 240, .Text = "painutus"}
    Private ReadOnly resultLabel As New Label With {.AutoSize = True, .Text = "—", .Margin = New Padding(0, 10, 0, 0)}
    ' Kas pink (320 t, 4100 mm) jõuab: roheline või punane rida.
    Private ReadOnly machineLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(640, 0), .Margin = New Padding(4, 2, 0, 0)}
    Private ReadOnly detailLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0)}
    Private ReadOnly warningLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .ForeColor = Color.DarkOrange}
    Private ReadOnly sourceLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(380, 0), .Tag = "muted"}
    Private ReadOnly exportButton As New Button With {.Text = "DXF", .AutoSize = True, .Tag = "primary", .Enabled = False, .AccessibleName = "Salvesta lõike-DXF"}
    Private ReadOnly verifyButton As New Button With {.Text = "Lisa kinnitatud tulemus…", .AutoSize = True, .Enabled = False}
    Private ReadOnly folderButton As New Button With {.Text = "Ava andmekaust", .AutoSize = True}
    ' Painde kontroll käib põhiakna sees: eraldi akent ei avata ja "← Tagasi" viib Lehemeistri töölaua vaatesse.
    Private ReadOnly backItem As New ToolStripButton("← Tagasi") With {.Visible = False, .AccessibleName = "Tagasi Lehemeistri töölauale"}
    Private embedded As Boolean
    Private compactCloseItem As ToolStripItem
    Private ReadOnly canvas3D As New Bend3DCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly flatCanvas As New BendFlatCanvas With {.Dock = DockStyle.Fill}
    Private ReadOnly simCanvas As New BendSimCanvas With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly simLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(640, 0), .Margin = New Padding(4, 2, 0, 0)}
    Private ReadOnly simPanel As New FlowLayoutPanel With {.AutoSize = True, .Visible = False, .Margin = New Padding(0)}
    Private ReadOnly simPrevButton As New Button With {.Text = "◀", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly simPlayButton As New Button With {.Text = "▶ Esita", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly simNextButton As New Button With {.Text = "▶|", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly simTimer As New System.Windows.Forms.Timer With {.Interval = 40}
    Private ReadOnly importButton As New Button With {.Text = "Ava joonis…", .AutoSize = True}
    Private ReadOnly stepExportButton As New Button With {.Text = "Salvesta STEP-i lahtilaotus DXF…", .AutoSize = True, .Enabled = False}
    Private ReadOnly stepCloseButton As New Button With {.Text = "Sule STEP", .AutoSize = True, .Enabled = False}
    Private ReadOnly stepLabel As New Label With {.AutoSize = True, .MaximumSize = New Size(400, 0), .Tag = "muted"}
    ' Kokkuvõte vaadete all: tööriistad, PL ja pingi otsus (alati nähtav, ei vaja vasaku paneeli kerimist).
    Private ReadOnly summaryTools As New Label With {.AutoSize = True, .MaximumSize = New Size(640, 0), .Margin = New Padding(4, 2, 0, 0), .Tag = "muted"}
    Private ReadOnly summaryFlat As New Label With {.AutoSize = True, .Margin = New Padding(0, 0, 0, 0)}
    Private ReadOnly summaryVerdict As New Label With {.AutoSize = True, .MaximumSize = New Size(640, 0),
        .Padding = New Padding(8, 3, 8, 3), .Margin = New Padding(0, 0, 0, 3)}
    Private ReadOnly summaryReason As New Label With {.AutoSize = True, .MaximumSize = New Size(640, 0), .Margin = New Padding(0, 2, 0, 0), .Tag = "muted"}
    Private ReadOnly summaryBends As New Label With {.AutoSize = True, .Margin = New Padding(4, 2, 0, 6)}
    ' 1.13.77 (kasutaja 22.12.2026: "tee teised ka ära" – Painutuse vaade silmaga loetavaks): tulemuse kaardi vasak serv otsuse värvi.
    Private resultCard As Control
    Private verdictAccent As Color = Color.FromArgb(50, 76, 101)
    ' Käsitsi sisestuse osad, mis peidetakse STEP-i üldise lahtilaotuse ajal.
    Private ReadOnly manualControls As New List(Of Control)
    ' Ainult käsitsi sisestuse juurde kuuluvad osad (mõõtude liik, mallid).
    Private ReadOnly manualOnly As New List(Of Control)
    Private ReadOnly bendSetupRows As New List(Of Control)
    Private ReadOnly manualHints As New List(Of Control)
    Private ReadOnly showHelpItem As New ToolStripMenuItem("Näita abitekste") With {.CheckOnClick = True}
    Private ReadOnly importHint As New Label With {.Text = "Ava STEP-, DXF-, DWG- või PDF-joonis. Vali korraga DXF ja PDF, et siduda karbi kontuur ja paindejoonis.", .AutoSize = True, .MaximumSize = New Size(402, 0), .Tag = "muted"}
    Private ReadOnly manualButton As New Button With {.Text = "Mõõdud", .AutoSize = True}
    Private ReadOnly sketchButton As New Button With {.Text = "Joonista", .AutoSize = True}
    ' Nähtav lohistamise ala nagu veebis (kasutaja 19.12.2026); luuakse konstruktoris, sest klõps avab failivaliku.
    Private ReadOnly dropArea As DropZone
    Private ReadOnly sketchHint As New Label With {.Text = "Mõõdu ja nurga muutmiseks tee lõigul topeltklõps. Esc katkestab poolelioleva lõigu. Lõpetamiseks vali 'Kanna tabelisse'.", .AutoSize = True, .MaximumSize = New Size(410, 0), .Tag = "muted", .Visible = False}
    Private ReadOnly view3dButton As New Button With {.Text = "3D-detail", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly viewSideButton As New Button With {.Text = "Külgvaade", .AutoSize = True}
    Private ReadOnly viewFlatButton As New Button With {.Text = "Lahtilaotus", .AutoSize = True}
    Private ReadOnly viewSimButton As New Button With {.Text = "Simulatsioon", .AutoSize = True}
    Private ReadOnly viewPicker As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 212, .Visible = False, .AccessibleName = "Vaade"}
    Private ReadOnly compactActions As New ToolStripMenuItem("Toimingud") With {.Visible = False}
    Private ReadOnly fitButton As New Button With {.Text = "Mahuta", .AccessibleName = "Mahuta detail vaatesse", .AutoSize = True, .Margin = New Padding(10, 3, 3, 3)}
    Private ReadOnly sideBySideBox As New CheckBox With {.Text = "Kõrvuti", .AccessibleName = "3D ja lahtilaotus kõrvuti",
        .AutoSize = True, .Checked = True, .Margin = New Padding(12, 10, 3, 3)}
    Private ReadOnly viewArea As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1}
    Private ReadOnly mainView As New Panel With {.Dock = DockStyle.Fill}
    Private ReadOnly mainViewTitle As New Label With {.Text = "3D-detail", .AutoSize = True}
    Private mainViewFrame As Control
    Private flatViewFrame As Control
    Private ReadOnly exportInfo As New Label With {.AutoSize = True, .MaximumSize = New Size(300, 0), .Tag = "muted"}
    Private ReadOnly openFolderButton As New Button With {.Text = "Ava kaust", .AutoSize = True, .Visible = False}
    Private ReadOnly detailsToggle As New Button With {.Text = "Näita üksikasju ▾", .AutoSize = True}
    Private ReadOnly detailsBody As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Visible = False}
    Private ReadOnly viewProtocolButton As New Button With {.Text = "Protokoll", .AutoSize = True}
    Private ReadOnly protocolPanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Visible = False}
    Private ReadOnly protocolGrid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly protocolCopyButton As New Button With {.Text = "Kopeeri protokoll", .AutoSize = True}
    Private protocolRows As New List(Of BendProtocolRow)
    ' Tabelis on käsitsi sisestatud mõõte, mida ei ole DXF-ina salvestatud ega kinnitatud.
    Private dirty As Boolean
    Private smokeRunning As Boolean
    Private ReadOnly settingsFile As String = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(BystronicData.DefaultFolder()), "painde-aken.txt")
    ' Tundmatu äär: ühe rea pikkuseks võib kirjutada x ja anda kogupikkuse (välisgabariit piki x-äärt); vt BendSolver.
    Private ReadOnly totalBox As New TextBox With {.Width = 100}
    Private totalRow As Control
    Private ReadOnly projectionNotes As New List(Of String)
    ' Rea number → arvutatud ääre pikkus (sirgelt mõõdust või x-ist); näidatakse lahtris sulgudes sisestatud väärtuse järel.
    Private ReadOnly computedLengths As New Dictionary(Of Integer, String)
    Private ReadOnly labelsBox As New CheckBox With {.Text = "Mõõdud peal", .AutoSize = True, .Margin = New Padding(12, 10, 3, 3)}
    Private inputMode As String = "manual"
    Private currentView As String = "3d"
    Private simState As SimulationState = SimulationState.NotRun
    Private simNote As String = ""
    Private lastExport As String
    Private stepModel As SheetMetalModel
    Private stepIsProfile As Boolean
    Private stepConstantSection As Boolean
    Private stepRolledProfile As Boolean
    Private ReadOnly stepsBox As New NumericUpDown With {.Minimum = 2, .Maximum = 40, .Value = 8, .Width = 70}
    Private stepsRow As Control
    Private ReadOnly sketchCanvas As New BendSketchCanvas With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly sketchPanel As New FlowLayoutPanel With {.AutoSize = True, .Visible = False, .Margin = New Padding(12, 0, 0, 0)}
    Private stepName As String = ""
    Private stepShop As StepShopResult
    Private loadingStep As Boolean
    Private toolContours As BendTools
    Private simTools As BendToolSet
    Private simPlan As SimulationResult
    Private simIndex As Integer
    Private simFraction As Double = 1
    Private ReadOnly recalcTimer As New System.Windows.Forms.Timer With {.Interval = 300}

    Private ReadOnly userFolder As String = BystronicData.DefaultFolder()
    Private toolInventory As ToolInventory
    Private bystronic As BystronicData
    Private verified As VerifiedBends
    Private current As FlatResult
    Private currentSetup As BendSetup
    Private currentFlanges As List(Of BendFlange)
    Private filling As Boolean
    Private lastFolder As String

    Private Class DieChoice
        Public Tool As DieTool
        Public InTable As Boolean
        Public Overrides Function ToString() As String
            Return Tool.ToString() & If(InTable, "  ✓ tabelis", "")
        End Function
    End Class

    Private Class PunchChoice
        Public Tool As PunchTool
        Public InTable As Boolean
        Public Overrides Function ToString() As String
            Return Tool.ToString() & If(InTable, "  ✓ tabelis", "")
        End Function
    End Class

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Painde kontroll"
        Size = New Size(1440, 900)
        MinimumSize = New Size(1000, 700)
        StartPosition = FormStartPosition.CenterParent

        ' 1.13.62 (kasutaja 21.12.2026: "seda akent võiks saada suuremaks ja väiksemaks teha, lohistada vasakule-paremale"): vasak veerg ja
        ' vaated on SplitContaineris; veeru laius jääb meelde ja sisu (kaardid, tabel, väljad, tekstid) venib kaasa (BendCheckForm.LeftColumn).
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 1, .Padding = New Padding(14, 8, 14, 8)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.Controls.Add(mainSplit, 0, 0)

        ' ---- Vasak paneel: detail, painded ja seadistus ----
        Dim leftPanel As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoScroll = True}

        Dim detailCard = Card("Detail")
        ' 1.13.40 (kasutaja 21.12.2026): nupp "Ava joonis…" ära – lohistamisala avab klõpsuga sama akna. Lohistamisala, Joonista ja Puhasta
        ' on ühel real (vasak paneel madalam, mahub väiksemale ekraanile). Kui lohistamisalale jääb alla 150 px, läheb see eraldi reale.
        Dim inputRow As New TableLayoutPanel With {.ColumnCount = 3, .RowCount = 1, .Margin = New Padding(0, 2, 0, 6)}
        ' 1.13.53: kaherealine tekst (pealkiri + failitüübid), Puhasta punase tekstiga (Tag "danger").
        dropArea = New DropZone("Lohista joonis siia" & Environment.NewLine & "või klõpsa · STEP, DXF, DWG, PDF, GEO…", Sub() OpenDrawing()) With {.AutoSize = False, .Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 6, 6)}
        Dim inputButtons = New Button() {sketchButton, clearDetailButton}
        dropArea.TabIndex = 0
        sketchButton.TabIndex = 1
        clearDetailButton.TabIndex = 2
        inputRow.Controls.Add(dropArea)
        For Each inputButton In inputButtons
            inputButton.AutoSize = False
            inputButton.Dock = DockStyle.Fill
            inputButton.Margin = New Padding(0, 0, 6, 6)
            inputRow.Controls.Add(inputButton)
        Next
        Dim arrangeInputs = Sub()
                                Dim dpiScale = DeviceDpi / 96.0 * uiZoom
                                Dim widths = inputButtons.Select(Function(b) TextRenderer.MeasureText(b.Text, b.Font).Width + CInt(36 * dpiScale)).ToArray()
                                Dim tallest = Math.Max(inputButtons.Max(Function(b) TextRenderer.MeasureText(b.Text, b.Font).Height) + CInt(18 * dpiScale), CInt(38 * dpiScale))
                                Dim room = If(leftContent > 0, leftContent, CInt(406 * dpiScale))
                                Dim dropWidth = room - widths.Sum() - 6 * (widths.Length + 1)
                                Dim oneRow = dropWidth >= CInt(150 * dpiScale)
                                Dim textWidth = If(oneRow, dropWidth, room - 6) - dropArea.Padding.Horizontal
                                Dim dropHeight = Math.Max(tallest, TextRenderer.MeasureText(dropArea.Text, dropArea.Font, New Size(Math.Max(40, textWidth), 0), TextFormatFlags.WordBreak).Height + dropArea.Padding.Vertical + 4)
                                inputRow.SuspendLayout()
                                inputRow.ColumnStyles.Clear() : inputRow.RowStyles.Clear()
                                inputRow.ColumnCount = 3
                                inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
                                For Each w In widths
                                    inputRow.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, w + 6))
                                Next
                                If oneRow Then
                                    inputRow.RowCount = 1
                                    inputRow.RowStyles.Add(New RowStyle(SizeType.Absolute, dropHeight + 6))
                                    inputRow.SetColumnSpan(dropArea, 1)
                                    inputRow.SetCellPosition(dropArea, New TableLayoutPanelCellPosition(0, 0))
                                    For i = 0 To inputButtons.Length - 1
                                        inputRow.SetCellPosition(inputButtons(i), New TableLayoutPanelCellPosition(i + 1, 0))
                                    Next
                                    inputRow.Size = New Size(room, dropHeight + 6)
                                Else
                                    ' Kitsas (suur kirjasuurus): lohistamisala üleval üle kogu rea, nupud all paremal.
                                    inputRow.RowCount = 2
                                    inputRow.RowStyles.Add(New RowStyle(SizeType.Absolute, dropHeight + 6))
                                    inputRow.RowStyles.Add(New RowStyle(SizeType.Absolute, tallest + 6))
                                    inputRow.SetCellPosition(dropArea, New TableLayoutPanelCellPosition(0, 0))
                                    inputRow.SetColumnSpan(dropArea, 3)
                                    For i = 0 To inputButtons.Length - 1
                                        inputRow.SetCellPosition(inputButtons(i), New TableLayoutPanelCellPosition(i + 1, 1))
                                    Next
                                    inputRow.Size = New Size(room, dropHeight + tallest + 12)
                                End If
                                inputRow.ResumeLayout()
                            End Sub
        AddHandler inputRow.HandleCreated, Sub() arrangeInputs()
        arrangeInputRow = arrangeInputs
        AddHandler inputRow.FontChanged, Sub() arrangeInputs()
        detailCard.Controls.Add(inputRow)
        detailCard.Controls.Add(importHint)
        detailCard.Controls.Add(stepLabel)
        stepsRow = Row("Valtsimise sammud:", stepsBox)
        stepsRow.Visible = False
        detailCard.Controls.Add(stepsRow)
        detailCard.Controls.Add(sketchHint)
        Dim modes As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False}
        modes.Controls.Add(outerOption) : modes.Controls.Add(innerOption)
        Dim presets As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = True, .MaximumSize = New Size(406, 0), .Margin = Padding.Empty}
        presets.Controls.Add(New Label With {.Text = "Mallid", .AutoSize = True, .Tag = "muted", .Margin = New Padding(2, 8, 6, 0)})
        For Each preset In New(Caption As String, Values As Double())() {("L", New Double() {50, 90, 50}), ("U", New Double() {50, 90, 100, 90, 50}), ("Z", New Double() {50, 90, 100, -90, 50}), ("Kübar", New Double() {30, 90, 50, -90, 100, -90, 50, 90, 30})}
            Dim presetButton As New Button With {.Text = preset.Caption, .AutoSize = True, .Tag = "compact", .AutoSizeMode = AutoSizeMode.GrowAndShrink}
            Dim values = preset.Values
            AddHandler presetButton.Click, Sub()
                                               If Not ConfirmDiscard("Kas asendan need malliga?") Then Return
                                               CloseStep()
                                               SetRows(values)
                                               SetInputMode("manual")
                                               dirty = False
                                               Schedule()
                                           End Sub
            presets.Controls.Add(presetButton)
        Next
        trayButton.Tag = "compact"
        AddHandler trayButton.Click, Sub() OpenTray()
        presets.Controls.Add(trayButton)
        detailCard.Controls.Add(presets)
        detailCard.Controls.Add(modes)
        manualOnly.Add(modes)
        detailCard.Controls.Add(Row("Detaili nimi:", nameBox))
        ' 1.28.2: avatud detail otse Joonestusse (BendCheckForm.Joonestus.vb).
        detailCard.Controls.Add(BuildToSketchRow())
        leftPanel.Controls.Add(detailCard)

        Dim setupCard = Card("Pink ja tööriistad")
        LoadPressSettings()
        RefreshMachineChoices(PressBrakeMachine.Xpert320Name)
        bendSetupRows.Add(Row("Pink:", machineBox))
        bendSetupRows.Add(Row("Materjal:", materialBox))
        setupCard.Controls.AddRange(bendSetupRows.ToArray())
        setupCard.Controls.Add(Row("Paksus (mm):", thicknessBox))
        ' 1.13.57 (kasutaja 21.12.2026: vasaku veeru alumised nupud ei jäänud näha): sise- ja välisraadius ühel real, veerg on ühe rea võrra madalam.
        radiusField.Width = 90
        Dim radiusPair As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Padding.Empty}
        radiusPair.Controls.Add(radiusField)
        radiusPair.Controls.Add(New Label With {.Text = "välis-R", .AutoSize = True, .Tag = "muted", .Margin = New Padding(10, 6, 0, 0)})
        radiusPair.Controls.Add(outerRadiusValue)
        Dim toolRows = {Row("Matriits:", dieBox), Row("Tempel:", punchBox), Row("Sise-R · P1 (mm)", radiusPair)}
        bendSetupRows.AddRange(toolRows)
        setupCard.Controls.AddRange(toolRows)
        setupCard.Controls.Add(radiusNote)
        Dim widthRow = Row("Painde pikkus (mm):", partWidthBox)
        bendSetupRows.Add(widthRow)
        setupCard.Controls.Add(widthRow)
        ' 1.13.33 (kasutaja 21.12.2026): «Vali tööriistad…» on siin pingi ja tööriistade all; eraldi «Soovita tööriistad…» nuppu enam ei ole.
        ' 1.13.92 (kasutaja 22.12.2026): «Kontrolli» asemel «Paku tööriistad»: ilmub siis, kui praegustega ei saa, aga teistega saab.
        Dim setupButtons As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .Margin = Padding.Empty}
        setupButtons.Controls.AddRange(New Control() {chooseToolsButton, alternativeButton})
        setupCard.Controls.Add(setupButtons)

        Dim bendCard = Card("Painded")
        For Each column In New String()() {New String() {"Nr", "Nr"}, New String() {"Pikkus", "Äär mm"}, New String() {"Nurk", "Nurk"}}
            flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = column(0), .HeaderText = column(1), .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        Dim directionColumn As New DataGridViewComboBoxColumn With {.Name = "Suund", .HeaderText = "Suund", .FlatStyle = FlatStyle.Flat}
        directionColumn.Items.Add("Üles") : directionColumn.Items.Add("Alla")
        flangeGrid.Columns.Add(directionColumn)
        flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Mahaarv", .HeaderText = "Maha", .ReadOnly = True, .SortMode = DataGridViewColumnSortMode.NotSortable})
        flangeGrid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = "Allikas", .HeaderText = "Allikas", .ReadOnly = True, .SortMode = DataGridViewColumnSortMode.NotSortable})
        flangeGrid.Columns("Nr").ReadOnly = True
        flangeGrid.Columns("Nr").FillWeight = 30 : flangeGrid.Columns("Pikkus").FillWeight = 92 : flangeGrid.Columns("Nurk").FillWeight = 50
        flangeGrid.Columns("Suund").FillWeight = 62 : flangeGrid.Columns("Mahaarv").FillWeight = 58 : flangeGrid.Columns("Allikas").FillWeight = 62
        ' Linnuke "Sirgelt": ääre mõõt on antud sirgelt (projektsioon naaberääre suunas), programm arvutab kaldääre tegeliku pikkuse.
        ' Veerg lisatakse viimasena (ridade lisamine käib veergude järjekorras), aga näidatakse kohe pikkuse kõrval.
        flangeGrid.Columns.Add(New DataGridViewCheckBoxColumn With {.Name = "Sirgelt", .HeaderText = "Sirge", .FillWeight = 46, .SortMode = DataGridViewColumnSortMode.NotSortable, .ToolTipText = "Märgi, kui kaldääre mõõt on joonisel antud sirgelt (nt astme horisontaalne samm), mitte piki kaldäärt."})
        flangeGrid.Columns("Sirgelt").DisplayIndex = 2
        Dim gridHint As New Label With {.Text = "Üks rida = äär (mm) ja sellele järgnev paine. Nurk on sirgest: 90 = täisnurk.", .AutoSize = True, .MaximumSize = New Size(410, 0), .Tag = "muted"}
        bendCard.Controls.Add(gridHint)
        bendCard.Controls.Add(flangeGrid)
        bendCard.Controls.Add(BuildDrawingBendPanel())
        BuildTrayInputs()
        bendCard.Controls.Add(trayInputs)
        Dim rowButtons As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .Margin = Padding.Empty}
        rowButtons.Controls.Add(addRowButton) : rowButtons.Controls.Add(removeRowButton)
        bendCard.Controls.Add(rowButtons)
        Dim unknownHint As New Label With {.Text = "Kaldäär: kui mõõt on joonisel antud sirgelt, märgi linnuke 'Sirgelt'. Kui ühte äärt ei tea, kirjuta selle pikkuseks x ja sisesta detaili kogupikkus piki seda äärt.", .AutoSize = True, .MaximumSize = New Size(410, 0), .Tag = "muted"}
        bendCard.Controls.Add(unknownHint)
        totalRow = Row("Kogupikkus (mm):", totalBox)
        totalRow.Visible = False
        bendCard.Controls.Add(totalRow)
        manualHints.Add(unknownHint) : manualHints.Add(gridHint)
        manualControls.Add(flangeGrid) : manualControls.Add(rowButtons) : manualControls.Add(widthRow)
        ' Järjekord: detail → selle painded (tabel kohe sisendi all, alati näha) → seadistus.
        leftPanel.Controls.Add(bendCard)
        leftPanel.Controls.Add(setupCard)
        ' Arvutuse üksikasjad ja hoiatused eraldi plokis kõige all, et tabel ja seadistus püsiksid üleval.
        ' Vaikimisi peidus: nupp avab ja sulgeb; nupul on hoiatuste arv, et oleks näha, kas tasub avada.
        Dim detailsCard = Card("Arvutuse üksikasjad")
        detailsCard.Controls.Add(detailsToggle)
        detailsBody.Controls.Add(machineLabel)
        detailsBody.Controls.Add(simLabel)
        detailsBody.Controls.Add(detailLabel)
        detailsBody.Controls.Add(warningLabel)
        detailsBody.Controls.Add(verifyButton)
        detailsBody.Controls.Add(sourceLabel)
        detailsCard.Controls.Add(detailsBody)
        ' Kasutaja 15.12.2026: üksikasjade plokki ei näidata – otsus ja põhjus on vaate all (kollane/punane). Sisu jääb logisse ja suitsutesti.
        AddHandler detailsToggle.Click, Sub()
                                            detailsBody.Visible = Not detailsBody.Visible
                                            UpdateDetailsToggle()
                                        End Sub
        mainSplit.Panel1.Controls.Add(leftPanel)
        leftColumn = leftPanel

        ' ---- Parem pool: vaated (suurim osa aknast) ja all alati nähtav otsus + eksport ----
        Dim rightPanel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 6, .Margin = New Padding(10, 0, 0, 0)}
        ' 1.41.0: veeru laius tuleb aknast, mitte sisust (järjekorra riba oma laius ei lasknud paneelil tagasi kitsaks minna).
        rightPanel.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rightPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        rightPanel.Controls.Add(BuildBigBar(), 0, 5)
        Dim viewButtons As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True, .Dock = DockStyle.Fill,
            .Margin = New Padding(0, 0, 0, 6), .Padding = New Padding(5, 3, 5, 3), .Tag = "card"}
        For Each viewAction In {viewSideButton, viewFlatButton, viewSimButton, viewProtocolButton, fitButton}
            viewAction.Tag = "compact"
        Next
        ' Kasutaja 15.12.2026: Lahtilaotus, Protokoll, Mahuta ja Kõrvuti nupud ära – 3D ja lahtilaotus on alati kõrvuti
        ' (kitsas aknas valikust), topeltklõps taastab vaate.
        viewPicker.Items.AddRange({"3D-detail", "Külgvaade", "Lahtilaotus", "Simulatsioon"}.Select(Function(text) DirectCast(UiText.Translate(text), Object)).ToArray())
        viewButtons.Controls.Add(viewPicker)
        viewButtons.Controls.Add(view3dButton) : viewButtons.Controls.Add(viewSideButton)
        viewButtons.Controls.Add(viewSimButton)
        ' 1.17.0 (kasutaja 23.12.2026: "eraldi menüü või võimalus painete järjekorda muuta").
        viewButtons.Controls.Add(orderButton)
        viewButtons.Controls.Add(bigPictureButton)
        viewButtons.Controls.Add(labelsBox)
        ' 1.13.66 (kasutaja 21.12.2026): 3D "Mõõda" ja "Lõige" nupureal "Mõõdud peal" kõrval, mitte detaili peal.
        canvas3D.DockTools(viewButtons)
        viewButtons.Controls.Add(trayOriginal)
        simPanel.Controls.Add(simPrevButton) : simPanel.Controls.Add(simPlayButton) : simPanel.Controls.Add(simNextButton)
        simScenePicker.Items.AddRange({"3D tööala", "3D pink", "Ristlõige"}.Select(Function(text) DirectCast(UiText.Translate(text), Object)).ToArray())
        simScenePicker.SelectedIndex = 0
        simPanel.Controls.Add(simScenePicker)
        simPanel.Controls.Add(simOrientationButton)
        simPanel.Controls.Add(simShowButton)
        BuildSimulationBar()
        AddHandler simOrientationButton.Click, AddressOf SelectSimulationOrientation
        AddHandler simScenePicker.SelectedIndexChanged, Sub()
                                                            simCanvas.SetSceneMode(simScenePicker.SelectedIndex)
                                                            ' Uus vaate tüüp: ühine ümbris arvutatakse uuesti.
                                                            If currentView = "sim" AndAlso Not IsDrawingSimMode() Then DrawSimulation()
                                                        End Sub
        viewButtons.Controls.Add(simPanel)
        ' Painde järjekord omaette real vaatenuppude all (1.13.31): riba murrab rea ainult siis, kui see on nähtav.
        viewButtons.Controls.Add(simOrderStrip)
        viewButtons.Controls.Add(simScrub)
        AddHandler simOrderStrip.StepChosen, AddressOf JumpToSimStep
        AddHandler simOrderStrip.VisibleChanged, Sub() viewButtons.SetFlowBreak(simPanel, simOrderStrip.Visible OrElse simScrub.Visible)
        AddHandler simScrub.VisibleChanged, Sub() viewButtons.SetFlowBreak(simPanel, simOrderStrip.Visible OrElse simScrub.Visible)
        AddHandler viewButtons.SizeChanged, Sub()
                                                simOrderStrip.FitWidth(viewButtons.ClientSize.Width - viewButtons.Padding.Horizontal)
                                                simScrub.FitWidth(viewButtons.ClientSize.Width - viewButtons.Padding.Horizontal)
                                            End Sub
        Dim sketchDoneButton As New Button With {.Text = "Kanna tabelisse", .AutoSize = True, .Tag = "primary"}
        Dim sketchUndoButton As New Button With {.Text = "Samm tagasi", .AutoSize = True}
        Dim sketchClearButton As New Button With {.Text = "Tühjenda", .AutoSize = True}
        sketchDoneButton.Enabled = False
        sketchUndoButton.Enabled = False
        sketchClearButton.Enabled = False
        Dim sketchSnap As New CheckBox With {.Text = "Haara 15° / 5 mm", .Checked = True, .AutoSize = True}
        sketchPanel.Controls.Add(sketchDoneButton) : sketchPanel.Controls.Add(sketchUndoButton) : sketchPanel.Controls.Add(sketchClearButton)
        sketchPanel.Controls.Add(sketchSnap)
        AddHandler sketchSnap.CheckedChanged, Sub() sketchCanvas.SnapEnabled = sketchSnap.Checked
        AddHandler sketchCanvas.PointsChanged, Sub()
                                                  sketchDoneButton.Enabled = sketchCanvas.Flanges().Count >= 2
                                                  sketchUndoButton.Enabled = sketchCanvas.CanUndo
                                                  sketchClearButton.Enabled = sketchCanvas.PointCount > 0
                                              End Sub
        viewButtons.Controls.Add(sketchPanel)
        rightPanel.Controls.Add(viewButtons, 0, 0)
        viewArea.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 55))
        viewArea.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 45))
        viewArea.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        mainView.Controls.Add(canvas3D) : mainView.Controls.Add(simCanvas) : mainView.Controls.Add(sketchCanvas)
        ' Paindeprotokoll: painde kaupa nurk, mahaarvamine, allikas ja koormus; kopeeritav.
        protocolPanel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        protocolPanel.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        protocolPanel.Controls.Add(protocolCopyButton, 0, 0)
        For Each headerText In BendProtocol.Headers
            protocolGrid.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = headerText, .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        protocolPanel.Controls.Add(protocolGrid, 0, 1)
        mainView.Controls.Add(protocolPanel)
        mainViewFrame = ViewFrame(mainViewTitle, mainView, New Padding(0, 0, 4, 0))
        flatViewFrame = ViewFrame(New Label With {.Text = "Lahtilaotus", .AutoSize = True}, flatCanvas, New Padding(4, 0, 0, 0))
        viewArea.Controls.Add(mainViewFrame, 0, 0)
        viewArea.Controls.Add(flatViewFrame, 1, 0)
        rightPanel.Controls.Add(viewArea, 0, 1)

        Dim resultBar As New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .ColumnCount = 2, .RowCount = 2, .Tag = "card",
            .Padding = New Padding(12, 8, 12, 8), .Margin = New Padding(0, 8, 0, 0)}
        resultBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        resultBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        resultBar.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        resultBar.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        resultBar.Padding = New Padding(20, 10, 12, 10)
        resultCard = resultBar
        AddHandler resultBar.Paint, Sub(sender, e)
                                        Using bar As New SolidBrush(verdictAccent)
                                            e.Graphics.FillRectangle(bar, 0, 0, 7, resultBar.Height)
                                        End Using
                                    End Sub
        Dim resultText As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Dock = DockStyle.Fill}
        resultText.Controls.Add(summaryVerdict) : resultText.Controls.Add(summaryFlat) : resultText.Controls.Add(summaryReason)
        resultText.Controls.Add(summaryTools) : resultText.Controls.Add(exportInfo)
        resultBar.Controls.Add(resultText, 0, 0)
        Dim resultActions As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Anchor = AnchorStyles.Top Or AnchorStyles.Right}
        ' 1.13.92 (kasutaja 22.12.2026, punane kast): üleval „Salvesta“, all DXF ja BPX, nende all „Edasta vestlusesse“ ja
        ' graveerimise linnuke; muid nuppe siin ei ole (salvestuskaust on menüüs Toimingud).
        Dim saveCaption As New Label With {.Text = "Salvesta", .AutoSize = True, .Anchor = AnchorStyles.Left,
            .Font = New Font("Segoe UI", 11.5F, FontStyle.Bold), .Margin = New Padding(3, 0, 8, 2)}
        Dim mainActions As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .Margin = Padding.Empty}
        For Each saveButton In {exportButton, pressButton}
            saveButton.MinimumSize = New Size(LogicalToDeviceUnits(120), LogicalToDeviceUnits(38))
        Next
        mainActions.Controls.AddRange({exportButton, pressButton})
        shareButton.MinimumSize = New Size(LogicalToDeviceUnits(246), LogicalToDeviceUnits(36))
        shareButton.Anchor = AnchorStyles.Left
        markingsBox.Anchor = AnchorStyles.Left
        reliefBox.Anchor = AnchorStyles.Left
        SetUpSharing()
        resultActions.Controls.AddRange(New Control() {saveCaption, mainActions, shareButton, markingsBox, reliefBox})
        AddHandler reliefBox.CheckedChanged, Sub() If Not settingRelief Then RecalculateNow()
        AddHandler alternativeButton.Click, Sub() ApplyAlternative()
        AddHandler chooseToolsButton.Click, Sub() ChooseProductionTools()
        AddHandler markingsBox.CheckedChanged, Sub() flatCanvas.ShowMarkings(markingsBox.Checked)
        resultBar.Controls.Add(resultActions, 1, 0)
        ' 1.13.78 (kasutaja 22.12.2026: "nupud jne ei mahu ekraanile ära ning jäävad poolikult"): kitsas vaates olid nupud otsuse teksti
        ' all kerimisalas ja jäid poolikult peitu. Nüüd on need kitsas vaates kerimisala all omal real (actionsRow), alati täies suuruses
        ' näha ja murduvad vajadusel järgmisele reale. Laias vaates jäävad nad nagu enne otsuse kõrvale.
        Dim actionsRow As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .WrapContents = True, .Margin = New Padding(0, 6, 0, 0), .Visible = False}
        rightPanel.Controls.Add(actionsRow, 0, 4)
        Dim fitActionRows = Sub()
                                Dim room = Math.Max(120, actionsRow.ClientSize.Width - actionsRow.Padding.Horizontal - 2)
                                For Each group As Control In {resultActions, mainActions}
                                    group.MaximumSize = If(actionsRow.Visible, New Size(room, 0), Size.Empty)
                                Next
                            End Sub
        AddHandler actionsRow.SizeChanged, Sub() fitActionRows()
        AddHandler resultBar.Resize, Sub()
            ' Laius ei tohi sõltuda sellest, kas kerimisriba on parajasti näha: muidu lülitaks riba ilmumine nupud teisele reale, see muudaks kõrgust, riba kaoks ja paigutus käiks ringi.
            Dim stacked = If(resultBar.Parent Is Nothing, resultBar.ClientSize.Width, resultBar.Parent.Width - SystemInformation.VerticalScrollBarWidth) < 790 * DeviceDpi / 96.0 * uiZoom
            If (resultActions.Parent Is actionsRow) <> stacked Then
                resultBar.SuspendLayout()
                actionsRow.SuspendLayout()
                If stacked Then
                    resultBar.Controls.Remove(resultActions)
                    resultActions.FlowDirection = FlowDirection.LeftToRight
                    resultActions.WrapContents = True
                    resultActions.Anchor = AnchorStyles.Top Or AnchorStyles.Left
                    actionsRow.Controls.Add(resultActions)
                Else
                    actionsRow.Controls.Remove(resultActions)
                    resultActions.FlowDirection = FlowDirection.TopDown
                    resultActions.WrapContents = False
                    resultActions.Anchor = AnchorStyles.Top Or AnchorStyles.Right
                    resultBar.Controls.Add(resultActions, 1, 0)
                End If
                mainActions.WrapContents = stacked
                actionsRow.Visible = stacked AndAlso Not bigPicture
                resultBar.SetColumnSpan(resultText, If(stacked, 2, 1))
                fitActionRows()
                actionsRow.ResumeLayout()
                resultBar.ResumeLayout()
            End If
            Dim textWidth = Math.Max(150, resultBar.ClientSize.Width - 36 - If(stacked, 0, resultActions.PreferredSize.Width))
            For Each caption As Control In resultText.Controls
                caption.MaximumSize = New Size(textWidth, 0)
            Next
        End Sub
        rightPanel.Controls.Add(selectedBendLabel, 0, 2)
        Dim resultViewport As New Panel With {.Dock = DockStyle.Fill, .AutoScroll = True,
            .Margin = New Padding(0, 6, 0, 0), .Tag = "card"}
        resultViewport.Controls.Add(resultBar)
        rightPanel.Controls.Add(resultViewport, 0, 3)
        Dim fitResultBar = Sub()
                               Dim available = rightPanel.ClientSize.Height - If(actionsRow.Visible, actionsRow.Height + actionsRow.Margin.Vertical, 0)
                               Dim preferred = resultBar.GetPreferredSize(New Size(resultViewport.ClientSize.Width, 0)).Height + resultViewport.Margin.Vertical
                               ' 1.41.0: väikeses aknas (või suure kirjaga) peab pilt alles jääma: enne väheneb tulemuse kast otsuse reani (ülejäänu on
                               ' keritav) ja kaob valitud painde rida, mis on niikuinii tabelis.
                               Dim least = LogicalToDeviceUnits(120), verdictOnly = LogicalToDeviceUnits(CInt(46 * uiZoom))
                               Dim room = available - viewButtons.Height - viewButtons.Margin.Vertical
                               Dim noteHeight = If(selectedBendLabel.Text.Length = 0 OrElse currentView = "sketch", 0,
                                                   selectedBendLabel.GetPreferredSize(New Size(Math.Max(1, rightPanel.ClientSize.Width), 0)).Height + selectedBendLabel.Margin.Vertical)
                               Dim tight = Not bigPicture AndAlso room - noteHeight - verdictOnly < least
                               If tight <> tightView Then
                                   tightView = tight
                                   selectedBendLabel.Visible = noteHeight > 0 AndAlso Not tight
                               End If
                               Dim height = Math.Min(preferred, Math.Min(CInt(available * 0.35), Math.Max(verdictOnly, room - If(tight, 0, noteHeight) - least)))
                               If bigPicture Then height = 0
                               If (height > 0 OrElse bigPicture) AndAlso (rightPanel.RowStyles(3).SizeType <> SizeType.Absolute OrElse rightPanel.RowStyles(3).Height <> height) Then
                                   rightPanel.RowStyles(3).SizeType = SizeType.Absolute
                                   rightPanel.RowStyles(3).Height = height
                               End If
                           End Sub
        ' Ridade kõrgused muutuvad üksteise järel: lõplik mõõt võetakse siis, kui paigutus on valmis.
        Dim fitQueued = False, fitRounds = 0, fitTime = 0L, fitSize = Size.Empty
        ' Väga kiirel vaadete vahetamisel (piir täis) mõõdetakse natuke hiljem veel üks kord (1.43.0).
        Dim fitAgain As New Timer With {.Interval = 900}
        AddHandler fitAgain.Tick, Sub()
                                      fitAgain.Stop()
                                      If IsDisposed OrElse Not IsHandleCreated Then Return
                                      fitResultBar()
                                      rightPanel.PerformLayout()
                                  End Sub
        AddHandler Disposed, Sub() fitAgain.Dispose()
        Dim fitLater = Sub()
                           fitResultBar()
                           If fitQueued OrElse Not IsHandleCreated Then Return
                           ' Kaitse: kui sama suures aknas ei jää mõõdud mõne ringiga paigale, jääb viimane paigutus.
                           If Environment.TickCount64 - fitTime > 700 OrElse rightPanel.Size <> fitSize Then fitRounds = 0
                           fitTime = Environment.TickCount64
                           fitSize = rightPanel.Size
                           fitRounds += 1
                           If fitRounds > 8 Then
                               If Not fitAgain.Enabled Then fitAgain.Start()
                               Return
                           End If
                           fitQueued = True
                           BeginInvoke(Sub()
                                           fitQueued = False
                                           If IsDisposed Then Return
                                           fitResultBar()
                                           ' Paigutamise ajal muudetud reakõrgus jõuab pildile alles uue paigutusega.
                                           rightPanel.PerformLayout()
                                       End Sub)
                       End Sub
        ' Aken põhiaknasse paigutamisel luuakse uuesti: siis ootel olnud mõõtmine kaob.
        AddHandler HandleCreated, Sub() fitQueued = False
        AddHandler resultBar.SizeChanged, Sub() fitLater()
        AddHandler rightPanel.SizeChanged, Sub() fitLater()
        AddHandler viewButtons.SizeChanged, Sub() fitLater()
        AddHandler actionsRow.SizeChanged, Sub() fitLater()
        AddHandler selectedBendLabel.TextChanged, Sub() fitLater()
        AddHandler resultViewport.HandleCreated, Sub() fitResultBar()
        AddHandler bigPictureButton.Click, Sub()
                                               Dim leaving = ActiveEditorControl()
                                               bigPicture = Not bigPicture
                                               If bigPicture Then bigPictureReturn = If(leaving Is bigPictureButton, Nothing, leaving)
                                               mainSplit.Panel1Collapsed = bigPicture
                                               resultViewport.Visible = Not bigPicture
                                               actionsRow.Visible = Not bigPicture AndAlso actionsRow.Controls.Count > 0
                                               MarkActive(bigPictureButton, bigPicture)
                                               ShowBigVerdict()
                                               resultViewport.AutoScroll = False
                                               fitResultBar()
                                               resultViewport.AutoScroll = True
                                               UpdateViewArea()
                                               FocusAfterBigPicture()
                                           End Sub
        mainSplit.Panel2.Controls.Add(rightPanel)
        SetUpLeftColumn()

        ' Menüü Abi: andmekaust ja logid (ei võta töövoos ruumi).
        Dim helpStrip As New MenuStrip
        taskMenu = helpStrip
        Dim helpMenu As New ToolStripMenuItem("Abi")
        Dim dataFolderItem As New ToolStripMenuItem("Ava andmekaust (Bystronicu tabelid, kinnitatud.csv, painutus_reeglid.csv)")
        Dim logsItem As New ToolStripMenuItem("Ava logid")
        helpMenu.DropDownItems.Add(dataFolderItem) : helpMenu.DropDownItems.Add(logsItem)
        Dim settingsMenu As New ToolStripMenuItem("Seaded")
        Dim pressSettingsItem As New ToolStripMenuItem("Painutuspingid ja paindetabelid…")
        AddHandler pressSettingsItem.Click, Sub() OpenPressSettings()
        settingsMenu.DropDownItems.Add(pressSettingsItem)
        Dim toolInventoryMenu As New ToolStripMenuItem("Tööriistade pikkused")
        toolInventoryMenu.DropDownItems.Add("Ava pikkuste tabel…", Nothing, Sub() OpenToolInventory())
        toolInventoryMenu.DropDownItems.Add("Laadi pikkused uuesti", Nothing, Sub() ReloadToolInventory())
        settingsMenu.DropDownItems.Add(toolInventoryMenu)
        Dim workshopMeasurementsMenu As New ToolStripMenuItem("Operaatori pinnalaotused")
        workshopMeasurementsMenu.DropDownItems.Add("Ava CSV…", Nothing, Sub() ImportWorkshopMeasurements(fromClipboard:=False))
        workshopMeasurementsMenu.DropDownItems.Add("Kleebi CSV…", Nothing, Sub() ImportWorkshopMeasurements(fromClipboard:=True))
        settingsMenu.DropDownItems.Add(workshopMeasurementsMenu)
        settingsMenu.DropDownItems.Add("Kinnituste lahknevused tabelist…", Nothing, Sub() ShowVerifiedDiscrepancies())
        settingsMenu.DropDownItems.Add(showHelpItem)
        AddHandler showHelpItem.CheckedChanged, Sub() UpdateHelpTexts()
        settingsMenu.DropDownItems.Add(New ToolStripSeparator())
        settingsMenu.DropDownItems.Add("Impordi Xpert 320 BySofti kaust…", Nothing, Sub() ImportXpert320Package(fromFolder:=True))
        settingsMenu.DropDownItems.Add("Ekspordi Xpert 320 BySofti kausta…", Nothing, Sub() ExportXpert320Package(toFolder:=True))
        settingsMenu.DropDownItems.Add("Impordi Xpert 320 BySofti ZIP…", Nothing, Sub() ImportXpert320Package())
        settingsMenu.DropDownItems.Add("Ekspordi Xpert 320 BySofti ZIP…", Nothing, Sub() ExportXpert320Package())
        helpStrip.Items.Add(backItem)
        AddHandler backItem.Click, Sub() GoBack()
        helpStrip.Items.Add(settingsMenu)
        helpStrip.Items.Add(helpMenu)
        helpStrip.Items.Add(compactActions)
        taskMenuItems = New ToolStripItem() {settingsMenu, helpMenu, compactActions}
        Dim compactToolItem = compactActions.DropDownItems.Add("Vali tööriistad…", Nothing, Sub() ChooseProductionTools())
        AddHandler chooseToolsButton.EnabledChanged, Sub() compactToolItem.Enabled = chooseToolsButton.Enabled
        Dim compactMarking As New ToolStripMenuItem("Graveeri painde jooned") With {.CheckOnClick = True, .Checked = markingsBox.Checked}
        compactActions.DropDownItems.Add(compactMarking)
        AddHandler compactMarking.CheckedChanged, Sub() markingsBox.Checked = compactMarking.Checked
        AddHandler markingsBox.CheckedChanged, Sub() compactMarking.Checked = markingsBox.Checked
        Dim compactRelief As New ToolStripMenuItem("Lisa nurga leevendused") With {.CheckOnClick = True, .Visible = False}
        compactActions.DropDownItems.Add(compactRelief)
        AddHandler compactRelief.CheckedChanged, Sub() reliefBox.Checked = compactRelief.Checked
        AddHandler reliefBox.CheckedChanged, Sub() compactRelief.Checked = reliefBox.Checked
        AddHandler compactActions.DropDownOpening, Sub() compactRelief.Visible = ReliefOfferActive()
        Dim verifyItem = compactActions.DropDownItems.Add("Lisa kinnitatud tulemus…", Nothing, Sub() If verifyButton.Enabled Then verifyButton.PerformClick())
        AddHandler compactActions.DropDownOpening, Sub() verifyItem.Enabled = verifyButton.Enabled
        compactActions.DropDownItems.Add("Paindeprotokoll", Nothing, Sub() If viewProtocolButton.Enabled Then ShowView("protocol"))
        compactActions.DropDownItems.Add("Mahuta detail vaatesse", Nothing, Sub() canvas3D.Fit())
        compactActions.DropDownItems.Add("Mõõdud detailil", Nothing, Sub() labelsBox.Checked = Not labelsBox.Checked)
        compactActions.DropDownItems.Add("Ava salvestuskaust", Nothing, Sub() OpenExportFolder())
        compactCloseItem = compactActions.DropDownItems.Add("Sulge", Nothing, Sub() If embedded Then GoBack() Else Close())
        AddHandler dataFolderItem.Click, Sub() OpenDataFolder()
        AddHandler logsItem.Click, Sub() Diagnostics.OpenFolder(Me)
        ' Täitev paneel lisatakse esimesena, et menüü ja olekuriba saaksid oma serva enne.
        Controls.Add(layout)
        Controls.Add(helpStrip)
        MainMenuStrip = helpStrip
        AppTheme.Apply(Me)
        SetUpZoom()
        FileDrop.Enable(Me, DrawingExtensions, AddressOf OpenDrawingFiles, feedback:=AddressOf dropArea.Dragging)
        machineLabel.Font = New Font("Segoe UI", 9.5F, FontStyle.Regular)
        simLabel.Font = New Font("Segoe UI", 9.5F, FontStyle.Regular)
        ' 1.13.77: otsus suuremalt (10 → 12,5 pt), põhjus 10 → 10,5 pt.
        summaryVerdict.Font = New Font("Segoe UI", 12.5F, FontStyle.Bold)
        summaryVerdict.Padding = New Padding(10, 5, 12, 5)
        summaryFlat.Font = New Font("Segoe UI", 21, FontStyle.Bold)
        summaryReason.Font = New Font("Segoe UI", 10.5F)
        summaryTools.Font = New Font("Segoe UI", 9.5F, FontStyle.Regular)
        exportInfo.Font = New Font("Segoe UI", 9, FontStyle.Regular)
        canvas3D.BackColor = Color.White
        flatCanvas.BackColor = Color.White
        ' AppTheme seab tabelile terve rea valiku; sisestuseks on vaja lahtri valikut.
        flangeGrid.SelectionMode = DataGridViewSelectionMode.CellSelect
        ' Päised ühel real (kahele reale murdudes lõigati need ära).
        flangeGrid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False
        flangeGrid.ColumnHeadersDefaultCellStyle.Font = New Font("Segoe UI", 9, FontStyle.Bold)
        flangeGrid.Width = 402
        flangeGrid.Columns("Mahaarv").ToolTipText = "Mahaarvamine (mm) selle rea painde kohta"
        flangeGrid.Columns("Sirgelt").ToolTipText = "Märgi, kui kaldääre mõõt on joonisel antud sirgelt; tegelik pikkus ilmub sulgudes."
        flangeGrid.Columns("Nurk").ToolTipText = "Paindenurk kraadides sirgest (90 = täisnurk)"
        flangeGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        flangeGrid.ScrollBars = ScrollBars.Vertical
        flangeGrid.ReadOnly = False
        flangeGrid.Columns("Nr").ReadOnly = True : flangeGrid.Columns("Mahaarv").ReadOnly = True : flangeGrid.Columns("Allikas").ReadOnly = True
        SetRows(New Double() {50, 90, 100, 90, 50})
        trayGrid.SelectionMode = DataGridViewSelectionMode.CellSelect
        StyleDrawingBendGrid()
        SetInputMode("manual")
        ShowView("3d")
        ShowStatus(BendStatus.Calculating())
        AddHandler view3dButton.Click, Sub()
                                           ShowView("3d", view3dButton)
                                           canvas3D.SetView(-35, 25)
                                       End Sub
        AddHandler viewSideButton.Click, Sub()
                                             ShowView("3d", viewSideButton)
                                             canvas3D.SetView(0, 0)
                                         End Sub
        AddHandler viewFlatButton.Click, Sub() ShowView("flat")
        AddHandler viewSimButton.Click, Sub() ShowView("sim")
        AddHandler viewPicker.SelectionChangeCommitted, Sub() SelectCompactView()
        AddHandler fitButton.Click, Sub()
                                        canvas3D.Fit()
                                        flatCanvas.Invalidate()
                                        simCanvas.ResetCamera()
                                    End Sub
        AddHandler sideBySideBox.CheckedChanged, Sub() UpdateViewArea()
        AddHandler labelsBox.CheckedChanged, Sub() canvas3D.ShowAllLabels(labelsBox.Checked)
        AddHandler viewArea.Resize, Sub()
                                        selectedBendLabel.MaximumSize = New Size(Math.Max(1, viewArea.Width - 6), 0)
                                        UpdateViewArea()
                                    End Sub
        AddHandler ClientSizeChanged, Sub() UpdateViewArea()
        AddHandler manualButton.Click, Sub()
                                           If inputMode = "tray" AndAlso Not ConfirmDiscard("Kas asendan karbi mõõtude sisestusega?") Then Return
                                           If inputMode = "tray" Then dirty = False
                                           CloseStep()
                                           SetInputMode("manual")
                                           Schedule()
                                       End Sub
        AddHandler sketchButton.Click, Sub()
                                           Dim wasTray = inputMode = "tray"
                                           If wasTray AndAlso Not ConfirmDiscard("Kas asendan karbi visandiga?") Then Return
                                           If wasTray Then dirty = False
                                           SetInputMode("sketch")
                                           If wasTray Then Schedule()
                                       End Sub
        AddHandler clearDetailButton.Click, Sub() ClearDetail()
        AddHandler openFolderButton.Click, Sub() OpenExportFolder()
        AddHandler importButton.Click, Sub() OpenDrawing()
        AddHandler flatDrawingButton.Click, Sub() OpenFlatDrawing()
        AddHandler viewProtocolButton.Click, Sub() ShowView("protocol")
        AddHandler protocolCopyButton.Click, Sub()
                                                 If protocolRows.Count > 0 Then Clipboard.SetText(BendProtocol.ToText(protocolRows))
                                             End Sub
        ' Klõps 3D-mudelil või lahtilaotuse paindejoonel valib sama rea tabelis (ja vastupidi, vt HighlightCurrent).
        AddHandler canvas3D.RowPicked, Sub(rowIndex) SelectRow(rowIndex)
        AddHandler canvas3D.LabelClicked, Sub(onBend, elementIndex)
                                            If inputMode = "tray" Then
                                                If onBend Then SelectRow(elementIndex)
                                            Else
                                                EditDimension(onBend, elementIndex)
                                            End If
                                        End Sub
        AddHandler flatCanvas.RowPicked, Sub(rowIndex) SelectRow(rowIndex)
        AddHandler protocolGrid.CurrentCellChanged, Sub()
                                                        If stepModel IsNot Nothing AndAlso Not stepIsProfile AndAlso protocolGrid.CurrentCell IsNot Nothing Then ShowBendSelection(protocolGrid.CurrentCell.RowIndex)
                                                    End Sub
        AddHandler FormClosing, Sub(sender, e)
                                    If e.CloseReason = CloseReason.UserClosing AndAlso Not ConfirmDiscard("Kas sulgen akna?", includeSketch:=True) Then e.Cancel = True
                                End Sub
        AddHandler FormClosed, Sub() SaveWindowSettings()
        ApplyWindowSettings()
        AddHandler sketchDoneButton.Click, Sub() FinishSketch()
        AddHandler sketchUndoButton.Click, Sub() sketchCanvas.Undo()
        AddHandler sketchClearButton.Click, Sub() sketchCanvas.Clear()
        AddHandler sketchCanvas.Finished, Sub() FinishSketch()
        AddHandler simPrevButton.Click, Sub() StepSimulation(-1)
        AddHandler simNextButton.Click, Sub() StepSimulation(1)
        AddHandler simPlayButton.Click, Sub() PlaySimulation()
        AddHandler simTimer.Tick, Sub() AdvanceSimulation()
        AddHandler Disposed, Sub()
                                 recalcTimer.Dispose()
                                 simTimer.Dispose()
                             End Sub
        AddHandler stepsBox.ValueChanged, Sub()
                                              If loadingStep OrElse stepModel Is Nothing Then Return
                                              ApplyStepProfile()
                                              RecalculateNow()
                                          End Sub
        AddHandler stepCloseButton.Click, Sub()
                                              CloseStep()
                                              Schedule()
                                          End Sub
        AddHandler addRowButton.Click, Sub()
                                           CloseStep()
                                           dirty = True
                                           AddFlangeRow()
                                       End Sub
        AddHandler removeRowButton.Click, Sub()
                                              CloseStep()
                                              dirty = True
                                              RemoveFlangeRow()
                                          End Sub
        AddHandler flangeGrid.CellValueChanged, Sub(sender, e)
                                                    ' Käsitsi muudetud read ei vasta enam STEP-ile.
                                                    If Not filling AndAlso Not loadingStep AndAlso e.RowIndex >= 0 AndAlso IsInputColumn(e.ColumnIndex) Then
                                                        CloseStep()
                                                        dirty = True
                                                    End If
                                                    If Not filling AndAlso e.RowIndex >= 0 AndAlso IsInputColumn(e.ColumnIndex) Then Schedule()
                                                End Sub
        AddHandler flangeGrid.CurrentCellDirtyStateChanged, Sub()
                                                                If flangeGrid.IsCurrentCellDirty AndAlso (TypeOf flangeGrid.CurrentCell Is DataGridViewComboBoxCell OrElse TypeOf flangeGrid.CurrentCell Is DataGridViewCheckBoxCell) Then flangeGrid.CommitEdit(DataGridViewDataErrorContexts.Commit)
                                                            End Sub
        AddHandler flangeGrid.DataError, Sub(sender, e) e.ThrowException = False
        ' Arvutatud pikkus sulgudes sisestatud mõõdu järel, nt "20 (28,28)" või "x (134,18)". Lahtris, mida parajasti muudetakse,
        ' näidatakse ainult sisestatud väärtust, et sulud ei satuks sisestusse.
        AddHandler flangeGrid.CellFormatting, Sub(sender, e)
                                                  If e.RowIndex < 0 OrElse e.ColumnIndex <> flangeGrid.Columns("Pikkus").Index OrElse e.Value Is Nothing Then Return
                                                  Dim active = flangeGrid.CurrentCell
                                                  If active IsNot Nothing AndAlso active.RowIndex = e.RowIndex AndAlso active.ColumnIndex = e.ColumnIndex Then Return
                                                  Dim computed As String = Nothing
                                                  If computedLengths.TryGetValue(e.RowIndex, computed) Then
                                                      e.Value = e.Value.ToString() & " (" & computed & ")"
                                                      e.FormattingApplied = True
                                                  End If
                                              End Sub
        AddHandler flangeGrid.CurrentCellChanged, Sub() flangeGrid.InvalidateColumn(flangeGrid.Columns("Pikkus").Index)
        AddHandler flangeGrid.CurrentCellChanged, Sub() HighlightCurrent()

        AddHandler materialBox.SelectedIndexChanged, Sub() MaterialChanged()
        AddHandler thicknessBox.TextChanged, Sub() ToolsChanged()
        AddHandler dieBox.SelectedIndexChanged, Sub() PunchesChanged()
        AddHandler punchBox.SelectedIndexChanged, Sub() Schedule()
        AddHandler machineBox.SelectedIndexChanged, Sub()
                                                       If Not filling Then ApplyMachineData()
                                                       Schedule()
                                                   End Sub
        AddHandler radiusField.Leave, Sub() RadiusEdited()
        AddHandler radiusField.KeyDown, Sub(sender, e)
                                            If e.KeyCode = Keys.Enter Then
                                                e.SuppressKeyPress = True
                                                RadiusEdited()
                                            End If
                                        End Sub
        AddHandler outerOption.CheckedChanged, Sub() Schedule()
        AddHandler innerOption.CheckedChanged, Sub() Schedule()
        AddHandler partWidthBox.ValueChanged, Sub() Schedule()
        AddHandler totalBox.TextChanged, Sub() Schedule()
        AddHandler recalcTimer.Tick, Sub()
                                         recalcTimer.Stop()
                                         RecalculateNow()
                                     End Sub
        AddHandler exportButton.Click, AddressOf ExportAny
        AddHandler pressButton.Click, AddressOf ExportWithPress
        AddHandler orderButton.Click, AddressOf ChangeBendOrder
        AddHandler exportButton.EnabledChanged, Sub() UpdatePressExport()
        AddHandler verifyButton.Click, AddressOf AddVerified
        AddHandler Shown, Sub()
                              LoadData()
                              OpenWaitingWork()
                          End Sub
    End Sub

    ' Vasaku paneeli plokk: valge kaart pealkirjaga.
    Private Shared Function ViewFrame(caption As Label, view As Control, spacing As Padding) As Control
        Dim frame As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Tag = "card", .Margin = spacing,
            .Padding = New Padding(1), .ColumnCount = 1, .RowCount = 3}
        frame.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        frame.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        frame.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        frame.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        caption.Font = New Font("Segoe UI", 10, FontStyle.Bold)
        caption.Margin = New Padding(12, 6, 8, 6)
        view.Margin = Padding.Empty
        frame.Controls.Add(caption, 0, 0)
        frame.Controls.Add(AppTheme.Separator(), 0, 1)
        frame.Controls.Add(view, 0, 2)
        Return frame
    End Function

    Private Shared Function Card(title As String) As FlowLayoutPanel
        Dim panel As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .WrapContents = False, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Tag = "card", .Padding = New Padding(12, 8, 12, 8), .Margin = New Padding(0, 0, 0, 8), .MinimumSize = New Size(432, 0)}
        panel.Controls.Add(New Label With {.Text = title, .AutoSize = True, .Font = New Font("Segoe UI", 12.5F, FontStyle.Bold), .Margin = New Padding(0, 0, 0, 4)})
        Return panel
    End Function

    ' Valitud sisendi või vaate nupp on sinine.
    Private Shared Sub MarkActive(button As Button, active As Boolean)
        AppTheme.Highlight(button, active)
    End Sub

    ' Sisend: "step", "manual" või "sketch" — näidatakse ainult sellele sobivaid välju.
    Private Sub SetInputMode(mode As String)
        Dim leavingTray = inputMode = "tray" AndAlso mode <> "tray"
        If inputMode = "pdf-layout" AndAlso mode <> "pdf-layout" Then
            pdfLayout = Nothing
            flatCanvas.DisplayPattern(Nothing)
            exportButton.Enabled = False
        End If
        If inputMode = "blank" AndAlso mode <> "blank" Then loadedBlank = Nothing
        If mode <> "step" AndAlso mode <> "solid" Then stepSolidMesh = Nothing
        inputMode = mode
        Dim isTray = mode = "tray"
        Dim isPdfLayout = mode = "pdf-layout"
        If leavingTray Then
            traySource = Nothing
            ClearPairedTray()
            trayPattern = Nothing
            trayOriginal.Checked = False
            flatCanvas.DisplayPattern(Nothing)
            exportButton.Enabled = False
        End If
        ShowManualInput(Not isTray AndAlso Not isPdfLayout AndAlso mode <> "solid" AndAlso (mode <> "step" OrElse stepIsProfile))
        If isTray OrElse isPdfLayout Then totalRow.Visible = False
        For Each optionRow In bendSetupRows
            optionRow.Visible = Not isPdfLayout
        Next
        If isPdfLayout Then radiusNote.Visible = False
        trayInputs.Visible = isTray
        trayOriginal.Visible = isTray AndAlso HasTraySource
        ' Tekst ei tohi jääda poolikuks (kasutaja 15.12.2026: "Algne DXF" lõigati ära).
        trayOriginal.MinimumSize = New Size(TextRenderer.MeasureText(trayOriginal.Text, trayOriginal.Font).Width + 30 * DeviceDpi \ 96, 0)
        viewFlatButton.Enabled = Not isTray OrElse HasTraySource
        sideBySideBox.Enabled = viewFlatButton.Enabled
        chooseToolsButton.Enabled = Not isPdfLayout
        view3dButton.Enabled = Not isPdfLayout
        viewSideButton.Enabled = Not isPdfLayout
        viewSimButton.Enabled = Not isPdfLayout
        viewProtocolButton.Enabled = Not isTray AndAlso Not isPdfLayout
        labelsBox.Enabled = Not isTray
        MarkActive(trayButton, isTray AndAlso Not HasTraySource)
        ' 1.13.40: "Ava joonis…" nuppu enam ei näidata (lohistamisala avab); olek jääb nupule, mida mujal kasutatakse.
        MarkActive(importButton, isPdfLayout OrElse mode = "step" OrElse mode = "drawing" OrElse mode = "flat-dxf" OrElse mode = "blank" OrElse (isTray AndAlso HasTraySource))
        MarkActive(manualButton, mode = "manual")
        MarkActive(sketchButton, mode = "sketch")
        For Each item In manualOnly
            item.Visible = mode = "manual" OrElse mode = "flat-dxf" OrElse mode = "blank"
        Next
        UpdateHelpTexts()
        ' Sisendi kirjeldust ei näidata (kasutaja 15.12.2026: müra); tekst jääb logisse ja kontrollidesse.
        stepLabel.Visible = False
        If mode = "sketch" Then
            ShowView("sketch")
        ElseIf currentView = "sketch" Then
            ShowView("3d")
        End If
        UpdateDrawingBendPanel()
    End Sub

    Private Sub UpdateHelpTexts()
        Dim show = showHelpItem.Checked
        importHint.Visible = show
        sketchHint.Visible = show AndAlso inputMode = "sketch"
        flangeGrid.Columns("Mahaarv").Visible = show
        flangeGrid.Columns("Allikas").Visible = show
        For Each hint In manualHints
            hint.Visible = show AndAlso inputMode <> "tray" AndAlso (inputMode <> "step" OrElse stepIsProfile)
        Next
    End Sub

    ' Kõrvuti (3D + lahtilaotus) ainult 3D-vaates ja piisavalt laias aknas; muidu üks vaade korraga.
    Private Sub UpdateViewArea()
        If mainViewFrame Is Nothing OrElse flatViewFrame Is Nothing Then Return
        Dim onlyFlat = currentView = "flat"
        Dim workspace = TryCast(viewArea.Parent?.Parent, TableLayoutPanel)
        Dim available = viewArea.Width
        If workspace IsNot Nothing Then
            available = Math.Min(available, ClientSize.Width - workspace.Padding.Horizontal - CInt(workspace.ColumnStyles(0).Width) - 16)
        End If
        ' Piirid on 96 DPI pikslites; nupud ja kiri kasvavad Windowsi skaleeringuga, seega ka piirid.
        Dim dpiScale = DeviceDpi / 96.0 * uiZoom
        Dim compact = available < 700 * dpiScale
        Dim roomForBoth = available >= 760 * dpiScale
        viewPicker.Visible = compact AndAlso currentView <> "sketch" AndAlso inputMode <> "pdf-layout"
        compactActions.Visible = True
        For Each viewButton In {view3dButton, viewFlatButton, viewSimButton, viewProtocolButton}
            viewButton.Visible = Not compact AndAlso (inputMode <> "pdf-layout" OrElse viewButton Is viewFlatButton)
        Next
        For Each tool In New Control() {viewSideButton, fitButton, labelsBox}
            tool.Visible = Not compact AndAlso currentView = "3d"
        Next
        canvas3D.ToolsAllowed = currentView = "3d"
        For Each action In New Control() {summaryTools}
            action.Visible = Not compact
        Next
        sideBySideBox.Visible = currentView = "3d" AndAlso viewFlatButton.Enabled AndAlso roomForBoth
        Dim both = currentView = "3d" AndAlso viewFlatButton.Enabled AndAlso sideBySideBox.Checked AndAlso roomForBoth
        Dim leftShare = If(onlyFlat, 0.0F, If(both, 55.0F, 100.0F))
        viewArea.SuspendLayout()
        Try
            mainViewFrame.Visible = Not onlyFlat
            flatViewFrame.Visible = both OrElse onlyFlat
            ' 1.17.0 (kasutaja 23.12.2026): üksiku vaate korral kordab pealkiri valitud nuppu ja võtab detaililt kõrgust.
            ' Kõrvuti vaates ning joonistamisel ja protokollil jääb pealkiri.
            Dim captionNeeded = both OrElse currentView = "sketch" OrElse currentView = "protocol"
            Dim frameTable = DirectCast(mainViewFrame, TableLayoutPanel)
            For Each part As Control In frameTable.Controls
                If frameTable.GetRow(part) < 2 Then part.Visible = captionNeeded
            Next
            If viewArea.ColumnStyles(0).Width <> leftShare Then
                viewArea.ColumnStyles(0).Width = leftShare
                viewArea.ColumnStyles(1).Width = 100.0F - leftShare
            End If
        Finally
            viewArea.ResumeLayout(True)
        End Try
    End Sub

    Private Sub SelectCompactView()
        Select Case viewPicker.SelectedIndex
            Case 0
                canvas3D.SetView(-35, 25)
                ShowView("3d", view3dButton)
            Case 1
                canvas3D.SetView(0, 0)
                ShowView("3d", viewSideButton)
            Case 2
                If viewFlatButton.Enabled Then ShowView("flat") Else ShowView("3d")
            Case 3
                If viewSimButton.Enabled Then ShowView("sim") Else ShowView("3d")
            Case 4
                If viewProtocolButton.Enabled Then ShowView("protocol") Else ShowView("3d")
        End Select
    End Sub

    ' Üksikasjade nupu tekst: avatud/suletud ja mitu keeldu (✖) ning hoiatust (⚠) seal on.
    Private Sub UpdateDetailsToggle()
        Dim lines = warningLabel.Text.Split(New String() {Environment.NewLine}, StringSplitOptions.RemoveEmptyEntries)
        Dim blocks = lines.Where(Function(line) line.StartsWith("✖")).Count()
        Dim notes = lines.Where(Function(line) line.StartsWith("⚠")).Count()
        Dim counts = If(blocks > 0, "   ✖ " & blocks.ToString(), "") & If(notes > 0, "   ⚠ " & notes.ToString(), "")
        detailsToggle.Text = If(detailsBody.Visible, "Peida üksikasjad ▴", "Näita üksikasju ▾") & counts
    End Sub

    Private Sub ShowStatus(status As BendCheckStatus)
        UpdateDetailsToggle()
        Dim collision = CollisionVerdict(status)
        If collision IsNot Nothing Then status = collision
        lastStatus = status
        simCanvas.SetOutcome(status)
        If status.State <> BendCheckState.Alternative Then availableAlternative = Nothing
        summaryVerdict.Text = status.Icon & "  " & status.Title
        summaryVerdict.AccessibleDescription = status.Detail
        summaryReason.Text = status.Detail
        summaryReason.Visible = status.Detail.Length > 0
        alternativeButton.Visible = status.State = BendCheckState.Alternative AndAlso availableAlternative IsNot Nothing
        ScheduleAutoCheck(status)
        Select Case status.State
            Case BendCheckState.Passed
                summaryVerdict.ForeColor = Color.FromArgb(23, 91, 65)
                summaryVerdict.BackColor = Color.FromArgb(222, 243, 232)
            Case BendCheckState.Incomplete, BendCheckState.Alternative
                summaryVerdict.ForeColor = Color.FromArgb(121, 67, 11)
                summaryVerdict.BackColor = Color.FromArgb(255, 242, 215)
            Case BendCheckState.Blocked
                summaryVerdict.ForeColor = Color.FromArgb(153, 35, 44)
                summaryVerdict.BackColor = Color.FromArgb(251, 229, 232)
            Case Else
                summaryVerdict.ForeColor = Color.FromArgb(50, 76, 101)
                summaryVerdict.BackColor = Color.FromArgb(232, 240, 248)
        End Select
        If collision IsNot Nothing Then
            ' Kokkupõrge: lihtne punane otsus, ka siis, kui pingi mõõt (tala laius) on eeldatud.
            summaryVerdict.ForeColor = Color.FromArgb(153, 35, 44)
            summaryVerdict.BackColor = Color.FromArgb(251, 229, 232)
        End If
        ' 1.13.64 (kasutaja 21.12.2026: "tumedal režiimil see hoiatuse tekst võiks punane olla, et hakkaks silma, sama heledal"): põhjus
        ' (keeld, teine tööriistapaar) punasega, mis on mõlemas vaates loetav (AppTheme.ErrorText), rasvaselt.
        ' 1.13.87 (kasutaja 22.12.2026: "all eraldi väikselt kiri, mis seal probleemne on"): muu märkus on väike ja tavaline.
        Dim warningReason = status.State = BendCheckState.Blocked OrElse status.State = BendCheckState.Alternative OrElse collision IsNot Nothing
        summaryReason.ForeColor = If(warningReason, AppTheme.ErrorText, If(status.State = BendCheckState.Incomplete, AppTheme.WarningText, AppTheme.MutedText))
        verdictAccent = summaryVerdict.ForeColor
        resultCard?.Invalidate()
        reasonWarning = warningReason
        ApplyReasonFont()
        UpdatePressExport()
    End Sub

    ' Simulatsioon leidis kokkupõrke: „Läheb vastu – ei saa painutada“ ja üks lühike rida põhjusega (14.12.2026).
    ' Pingi või tööriista muu keeld (Blocked ilma simulatsioonita) ja teise tööriistapaari pakkumine jäävad nagu on.
    Private Function CollisionVerdict(status As BendCheckStatus) As BendCheckStatus
        If status Is Nothing OrElse simPlan Is Nothing OrElse simPlan.Feasible OrElse simPlan.Failures.Count = 0 Then Return Nothing
        If status.State <> BendCheckState.Blocked AndAlso status.State <> BendCheckState.Incomplete Then Return Nothing
        If status.State = BendCheckState.Blocked AndAlso simState <> SimulationState.Infeasible Then Return Nothing
        Dim hit = simPlan.Failures.FirstOrDefault(Function(failure) failure.Kind = SimFailureKind.Collision)
        If hit Is Nothing Then Return Nothing
        Dim reason = hit.Text.Trim()
        If hit.Assumed Then reason &= " Pingi mõõt on eeldatud – kontrolli pingis."
        Return New BendCheckStatus With {.State = If(hit.Assumed, BendCheckState.Incomplete, BendCheckState.Blocked), .Icon = "✖",
            .Title = "Läheb vastu – ei saa painutada", .Detail = reason}
    End Function

    Private Sub OpenDataFolder()
        Try
            Directory.CreateDirectory(userFolder)
            Global.System.Diagnostics.Process.Start(New Global.System.Diagnostics.ProcessStartInfo(userFolder) With {.UseShellExecute = True})
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Andmekausta avamine", ex, userFolder)
        End Try
    End Sub

    Private Sub OpenExportFolder()
        If String.IsNullOrEmpty(lastExport) Then Return
        Dim folder = System.IO.Path.GetDirectoryName(lastExport)
        ' 1.18.0 (vealogi 23.12.2026: "The system cannot find the drive specified", kaust D:\): mälupulk või võrguketas on vahepeal
        ' eemaldatud. See ei ole programmi viga: öeldakse kasutajale, vealogisse ei lähe.
        If String.IsNullOrEmpty(folder) Then folder = System.IO.Path.GetPathRoot(lastExport)
        If String.IsNullOrEmpty(folder) OrElse Not System.IO.Directory.Exists(folder) Then
            UiMessage.Show(Me, "Kausta ei leitud: " & folder & Environment.NewLine & "Kui salvestasid mälupulgale või võrgukettale, ei ole see enam ühendatud.", "Kausta avamine",
                           MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Global.System.Diagnostics.Process.Start(New Global.System.Diagnostics.ProcessStartInfo(folder) With {.UseShellExecute = True})
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Kausta avamine", ex, folder)
        End Try
    End Sub

    Private Shared Function Row(caption As String, control As Control) As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 4, 0, 0)}
        panel.Controls.Add(New Label With {.Text = caption, .AutoSize = True, .MinimumSize = New Size(150, 0), .MaximumSize = New Size(150, 0), .Margin = New Padding(0, 6, 6, 0)})
        panel.Controls.Add(control)
        Return panel
    End Function

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Sub LoadPressSettings()
        Try
            PressSettings.Active = PressSettings.Load(userFolder)
            ' 1.13.32: salvestatud pingitabeli sisseehitatud read sünkroniseeritakse lugemisel programmi omadega; erinevused logisse.
            If PressSettings.Active.BuiltInSyncCount > 0 Then Diagnostics.EventInfo("Painutuse seaded", PressSettings.Active.BuiltInSyncNote, Path.Combine(userFolder, PressSettings.FileName))
        Catch ex As Exception
            PressSettings.Active = PressSettings.CreateDefault()
            Diagnostics.Warn("Painutuse seaded", ex.Message, userFolder)
        End Try
    End Sub

    Private Sub RefreshMachineChoices(selected As String)
        filling = True
        Try
            machineBox.Items.Clear()
            For Each profile In PressSettings.Active.Machines
                machineBox.Items.Add(profile.Name)
            Next
            Dim match = PressSettings.Active.Find(selected)
            machineBox.SelectedItem = If(match?.Name, PressBrakeMachine.Xpert320Name)
        Finally
            filling = False
        End Try
    End Sub

    Private Sub OpenPressSettings()
        Dim selected = SelectedMachine()
        Try
            Dim settings As PressSettings
            Try
                settings = PressSettings.Load(userFolder)
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is System.Text.Json.JsonException
                Diagnostics.Warn("Painutuse seaded", ex.Message, userFolder)
                settings = PressSettings.PrepareRecovery(userFolder)
                UiMessage.Show(Me, "Seadete fail on vigane. Avasin algseaded. Varasema seisu taastamiseks kasuta varukoopia avamise nuppu.",
                                "Painutuse seaded", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
            Using editor As New PressSettingsForm(userFolder, settings, CurrentSetupFromInputs(), defaultBendData, xpert320Data)
                If editor.ShowDialog(Me) <> DialogResult.OK Then Return
                PressSettings.Active = editor.Settings
                RefreshMachineChoices(selected)
                ApplyMachineData()
                If verified IsNot Nothing Then UpdateDataSources()
                RecalculateNow()
                Diagnostics.EventInfo("Painutuse seaded salvestatud", "Varukoopia=" & editor.BackupPath)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Painutuse seadete avamine", ex, userFolder)
        End Try
    End Sub

    Private Sub LoadData()
        Try
            defaultBendData = BystronicData.LoadDefault(userFolder)
            LoadInstalledXpert320()
            verified = VerifiedBends.Load(Path.Combine(userFolder, VerifiedBends.FileName))
            ApplyMachineData()
            Diagnostics.EventInfo("Painde andmed", "Allikas=" & bystronic.Origin & "; materjale=" & bystronic.Materials.Count.ToString() & "; matriitse=" & bystronic.Dies.Count.ToString() & "; tempeid=" & bystronic.Punches.Count.ToString() & "; kinnitusi=" & verified.Records.Count.ToString() & If(bystronic.Problems.Count + verified.Problems.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, bystronic.Problems.Concat(verified.Problems)), ""))
            If verified.Problems.Count > 0 Then Diagnostics.Warn("Painde kinnitused", VerifiedBends.FileName & ": " & verified.Problems.Count.ToString() & " rida jäeti vahele (" & verified.Problems(0) & ")", Path.Combine(userFolder, VerifiedBends.FileName))
            ' Painutajate reeglid (painutus_reeglid.csv: kasutaja kaust või reeglite_asukoht.txt) ja töökoja tööriistastatistika.
            BendRules.Active = BendRules.LoadDefault(userFolder)
            ShopToolStats.Active = ShopToolStats.LoadDefault(userFolder)
            ' Operaatorite lehtede tööriistavalik (operaatori_tooriistad.csv; kasutaja kaustas olev fail asendab).
            OperatorToolStats.Active = OperatorToolStats.LoadDefault(userFolder)
            toolInventory = ToolInventory.LoadDefault(userFolder)
            For Each issue In toolInventory.InvalidRows
                Diagnostics.EventInfo("Tööriistade pikkused", issue)
            Next
            Diagnostics.EventInfo("Painutajate reeglid", "Allikas=" & BendRules.Active.Origin & "; reegleid=" & BendRules.Active.Rules.Count.ToString() & "; statistika=" & ShopToolStats.Active.Origin & " (" & ShopToolStats.Active.Entries.Count.ToString() & " rida)")
            For Each ruleProblem In BendRules.Active.Problems.Concat(ShopToolStats.Active.Problems)
                Diagnostics.Warn("Painutajate reeglid", ruleProblem, BendRules.Active.Origin)
            Next
            ' 1.13.32: operaatorite lehtede tabeli allikas ja vigased read logisse nagu teistel tabelitel.
            Diagnostics.EventInfo("Operaatori tööriistavalik", "Allikas=" & OperatorToolStats.Active.Origin & "; ridu=" & OperatorToolStats.Active.Entries.Count.ToString())
            For Each sheetProblem In OperatorToolStats.Active.Problems
                Diagnostics.Warn("Operaatori tööriistavalik", sheetProblem, OperatorToolStats.Active.Origin)
            Next
            UpdateDataSources()
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Painde andmete laadimine", ex, userFolder)
        End Try
    End Sub

    Private Sub UpdateDataSources()
        sourceLabel.Text = "Tööriistaandmed: " & bystronic.Origin &
            Environment.NewLine & "Pingipõhised tabelid: " & Path.Combine(userFolder, PressSettings.FileName) &
            Environment.NewLine & "Kinnitused: " & verified.Records.Count.ToString() & " (" & Path.Combine(userFolder, VerifiedBends.FileName) & ")" &
            Environment.NewLine & "Reeglid: " & BendRules.Active.Origin & " (" & BendRules.Active.Rules.Count.ToString() & ")" &
            Environment.NewLine & "Tööriistastatistika: " & ShopToolStats.Active.Origin & " (" & ShopToolStats.Active.Entries.Count.ToString() & ")"
    End Sub

    Private Function SelectedMaterial() As BendMaterial
        Return TryCast(materialBox.SelectedItem, BendMaterial)
    End Function

    Private Function SelectedMachine() As String
        Return If(TryCast(machineBox.SelectedItem, String), "")
    End Function

    Private Function Thickness() As Double
        Dim value As Double
        If Double.TryParse(thicknessBox.Text.Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return value
        Return Double.NaN
    End Function

    Private Sub MaterialChanged()
        If filling Then Return
        Dim material = SelectedMaterial()
        If material Is Nothing Then Return
        Dim previous = thicknessBox.Text
        filling = True
        thicknessBox.Items.Clear()
        ' Sama pere materjalidel (nt 1.4301 ja 1.4401) sama paksuste valik; tabelita paksusel interpoleeritakse.
        For Each t In bystronic.ThicknessChoices(material) : thicknessBox.Items.Add(Fmt(t)) : Next
        thicknessBox.Text = If(stepModel IsNot Nothing, Fmt(stepModel.Thickness),
            If(thicknessBox.Items.Contains(previous), previous, If(thicknessBox.Items.Count > 0, thicknessBox.Items(0).ToString(), "")))
        filling = False
        ToolsChanged()
    End Sub

    ' Matriitsid: need, millega materjalil on selle paksusega tabel, eespool (✓).
    Private Sub ToolsChanged()
        If filling OrElse bystronic Is Nothing Then Return
        Dim material = SelectedMaterial()
        Dim t = Thickness()
        If material Is Nothing Then Return
        Dim previous = TryCast(dieBox.SelectedItem, DieChoice)
        filling = True
        dieBox.Items.Clear()
        Dim choices = bystronic.Dies.Select(Function(d) New DieChoice With {.Tool = d, .InTable = material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, d.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, t, 0.001))}).
            OrderByDescending(Function(c) c.InTable).ThenBy(Function(c) c.Tool.OpeningWidth).ThenBy(Function(c) c.Tool.Name).ToList()
        For Each choice In choices : dieBox.Items.Add(choice) : Next
        Dim keep = If(previous Is Nothing, Nothing, choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name))
        ' Eelmine matriits jääb ainult siis, kui see uue paksusega sobib: on tabelis või V on vahemikus 5…14 × paksus.
        ' Muidu valitakse tabelis olev (või selle puudumisel ükskõik milline) matriits, mille V on lähim 8 × paksusele.
        If keep IsNot Nothing AndAlso t > 0 AndAlso Not keep.InTable AndAlso (choices.Any(Function(c) c.InTable) OrElse keep.Tool.OpeningWidth < 5 * t OrElse keep.Tool.OpeningWidth > 14 * t) Then keep = Nothing
        If keep Is Nothing AndAlso t > 0 Then
            Dim pool = If(choices.Any(Function(c) c.InTable), choices.Where(Function(c) c.InTable).ToList(), choices)
            keep = pool.OrderBy(Function(c) Math.Abs(c.Tool.OpeningWidth - 8 * t)).ThenBy(Function(c) c.Tool.LastChoice).ThenBy(Function(c) c.Tool.Name.Length).FirstOrDefault()
        End If
        filling = False
        dieBox.SelectedItem = If(keep, choices.FirstOrDefault())
        PunchesChanged()
    End Sub

    Private Sub PunchesChanged()
        If filling OrElse bystronic Is Nothing Then Return
        Dim material = SelectedMaterial()
        Dim die = TryCast(dieBox.SelectedItem, DieChoice)
        Dim t = Thickness()
        If material Is Nothing Then Return
        Dim previous = TryCast(punchBox.SelectedItem, PunchChoice)
        filling = True
        punchBox.Items.Clear()
        Dim choices = bystronic.Punches.Select(Function(p) New PunchChoice With {.Tool = p, .InTable = die IsNot Nothing AndAlso material.Tables.Any(Function(x) BystronicData.Same(x.DieWidth, die.Tool.OpeningWidth) AndAlso BystronicData.Same(x.Thickness, t, 0.001) AndAlso BystronicData.Same(x.PunchRadius, p.Radius))}).
            OrderByDescending(Function(c) c.InTable).ThenBy(Function(c) If(c.Tool.Name.StartsWith("R900", StringComparison.OrdinalIgnoreCase), 1, 0)).ThenBy(Function(c) c.Tool.Radius).ThenBy(Function(c) c.Tool.Name).ToList()
        For Each choice In choices : punchBox.Items.Add(choice) : Next
        Dim keep = If(previous Is Nothing, Nothing, choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name AndAlso c.InTable = previous.InTable))
        If keep Is Nothing AndAlso previous IsNot Nothing Then keep = choices.FirstOrDefault(Function(c) c.Tool.Name = previous.Tool.Name AndAlso c.InTable)
        filling = False
        punchBox.SelectedItem = If(keep, choices.FirstOrDefault())
        Schedule()
    End Sub

    ' Read paaridena: pikkus, nurk (miinus = alla), pikkus, nurk, …, viimase ääre pikkus.
    Private Sub SetRows(values As Double())
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Clear()
            ForgetOrder()
            For i = 0 To values.Length - 1 Step 2
                Dim hasBend = i < values.Length - 1
                flangeGrid.Rows.Add("", Fmt(values(i)), If(hasBend, Fmt(Math.Abs(values(i + 1))), "90"), If(hasBend AndAlso values(i + 1) < 0, "Alla", "Üles"), "", "")
            Next
            StyleRows()
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    Private Sub AddFlangeRow()
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.Add("", "50", "90", "Üles", "", "")
            StyleRows()
            flangeGrid.CurrentCell = flangeGrid.Rows(flangeGrid.Rows.Count - 1).Cells("Pikkus")
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    Private Sub RemoveFlangeRow()
        If flangeGrid.Rows.Count <= 2 Then Return
        filling = True
        Try
            flangeGrid.EndEdit()
            flangeGrid.Rows.RemoveAt(flangeGrid.Rows.Count - 1)
            StyleRows()
        Finally
            filling = False
        End Try
        Schedule()
    End Sub

    ' Numbrid ja viimase rea painde lahtrid (hallid, ei kasutata).
    Private Sub StyleRows()
        Dim shut = If(AppTheme.Dark, Color.FromArgb(58, 68, 80), Color.Gainsboro)
        For i = 0 To flangeGrid.Rows.Count - 1
            Dim lastRow = i = flangeGrid.Rows.Count - 1
            Dim gridRow = flangeGrid.Rows(i)
            gridRow.Cells("Nr").Value = If(i < flangeGrid.Rows.Count - 1, "P" & (i + 1).ToString(CultureInfo.InvariantCulture), "")
            gridRow.Cells("Nurk").ReadOnly = lastRow
            gridRow.Cells("Suund").ReadOnly = lastRow
            gridRow.Cells("Nurk").Style.BackColor = If(lastRow, shut, Color.Empty)
            gridRow.Cells("Nurk").Style.ForeColor = If(lastRow, shut, Color.Empty)
            gridRow.Cells("Suund").Style.BackColor = If(lastRow, shut, Color.Empty)
            gridRow.Cells("Suund").Style.ForeColor = If(lastRow, shut, Color.Empty)
        Next
        FitGridHeight()
    End Sub

    ' Tabel on täpselt ridade kõrgune (3…10 rida; rohkem ridu → kerimisriba), et selle alla ei jääks tühja auku.
    Private Sub FitGridHeight()
        Dim rowHeight = If(flangeGrid.Rows.Count > 0, flangeGrid.Rows(0).Height, flangeGrid.RowTemplate.Height)
        Dim shown = Math.Min(Math.Max(flangeGrid.Rows.Count, 3), 10)
        Dim wanted = flangeGrid.ColumnHeadersHeight + shown * rowHeight + 4
        If flangeGrid.Height <> wanted Then flangeGrid.Height = wanted
    End Sub

    Private Shared Function CellText(gridRow As DataGridViewRow, columnName As String) As String
        Dim value = gridRow.Cells(columnName).Value
        Return If(value Is Nothing, "", value.ToString().Trim())
    End Function

    Private Function ReadFlanges() As List(Of BendFlange)
        Dim flanges As New List(Of BendFlange)
        For i = 0 To flangeGrid.Rows.Count - 1
            Dim gridRow = flangeGrid.Rows(i)
            Dim lengthText = CellText(gridRow, "Pikkus")
            If lengthText = "" Then Throw New FormatException("Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": sisesta ääre pikkus.")
            ' x = tundmatu äär: ajutine pikkus, mille RecalculateNow asendab kogupikkusest arvutatud väärtusega.
            Dim flange As New BendFlange With {.Length = If(BendSolver.IsUnknown(lengthText), 1.0, BendCalculator.ParseNumber(lengthText))}
            If i < flangeGrid.Rows.Count - 1 Then
                Dim angleText = CellText(gridRow, "Nurk")
                If angleText <> "" Then flange.BendAngle = BendCalculator.ParseNumber(angleText)
                flange.Up = CellText(gridRow, "Suund") <> "Alla"
            End If
            flanges.Add(flange)
        Next
        ' "Sirgelt" märgitud read: sisestatud mõõt on projektsioon järgmise ääre suunas (viimasel real eelmise ääre suunas).
        projectionNotes.Clear()
        computedLengths.Clear()
        For i = 0 To flanges.Count - 1
            Dim gridRow = flangeGrid.Rows(i)
            Dim marked = TypeOf gridRow.Cells("Sirgelt").Value Is Boolean AndAlso CBool(gridRow.Cells("Sirgelt").Value)
            If Not marked OrElse BendSolver.IsUnknown(CellText(gridRow, "Pikkus")) OrElse flanges.Count < 2 Then
                gridRow.Cells("Sirgelt").ToolTipText = ""
                Continue For
            End If
            Dim reference = If(i < flanges.Count - 1, flanges(i).BendAngle, flanges(i - 1).BendAngle)
            Dim entered = flanges(i).Length
            Try
                flanges(i).Length = BendSolver.FromProjection(entered, reference)
            Catch ex As FormatException
                Throw New FormatException("Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": " & ex.Message)
            End Try
            Dim note = "Rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": sirgelt " & Fmt(entered) & " mm, " & Fmt(reference) & "° all → äär " & flanges(i).Length.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
            gridRow.Cells("Sirgelt").ToolTipText = note
            projectionNotes.Add(note)
            computedLengths(i) = flanges(i).Length.ToString("0.00", CultureInfo.CurrentCulture)
        Next
        Return flanges
    End Function

    ' Sisestusveerud: äär, nurk, suund ja linnuke "Sirgelt".
    Private Function IsInputColumn(columnIndex As Integer) As Boolean
        Return (columnIndex >= 1 AndAlso columnIndex <= 3) OrElse columnIndex = flangeGrid.Columns("Sirgelt").Index
    End Function

    Private Sub ShowRowResults(result As FlatResult)
        filling = True
        Try
            For i = 0 To flangeGrid.Rows.Count - 1
                Dim hasBend = result IsNot Nothing AndAlso i < result.Bends.Length
                flangeGrid.Rows(i).Cells("Mahaarv").Value = If(hasBend, result.Bends(i).Deduction.ToString("0.00", CultureInfo.CurrentCulture), "")
                flangeGrid.Rows(i).Cells("Allikas").Value = If(hasBend, BendCalculator.SourceText(result.Bends(i).Source), "")
                flangeGrid.Rows(i).Cells("Allikas").ToolTipText = If(hasBend, result.Bends(i).Detail, "")
            Next
        Finally
            filling = False
        End Try
    End Sub

    Private Sub Schedule()
        If filling OrElse Disposing OrElse IsDisposed Then Return
        exportButton.Enabled = False
        verifyButton.Enabled = False
        ShowStatus(BendStatus.Calculating())
        recalcTimer.Stop() : recalcTimer.Start()
    End Sub

    Private Function CurrentSetupFromInputs() As BendSetup
        Dim die = TryCast(dieBox.SelectedItem, DieChoice), punch = TryCast(punchBox.SelectedItem, PunchChoice)
        Return New BendSetup With {.Material = SelectedMaterial(), .Thickness = Thickness(), .Die = If(die Is Nothing, Nothing, die.Tool),
            .Punch = If(punch Is Nothing, Nothing, punch.Tool), .Machine = SelectedMachine(), .Inventory = toolInventory}
    End Function

    Friend Sub RecalculateNow()
        If Disposing OrElse IsDisposed Then Return
        recalcTimer.Stop()
        ResetAutoCheck()
        current = Nothing
        stepShop = Nothing
        trayPattern = Nothing
        exportButton.Enabled = False
        verifyButton.Enabled = False
        reliefBox.Visible = ReliefOfferActive()
        Try
            If inputMode = "pdf-layout" Then
                ShowPdfLayout()
                Return
            End If
            If inputMode = "solid" Then
                ShowProblem(stepSolidNote)
                Return
            End If
            Dim setup = CurrentSetupFromInputs()
            If inputMode = "tray" Then
                RecalculateTray(setup)
                Return
            End If
            If stepModel IsNot Nothing AndAlso Not StepBending.MatchesThickness(stepModel, setup.Thickness) Then
                ' 1.28.1: joonisest tehtud detail ehitatakse valitud paksusega uuesti (BendCheckForm.DrawingFlat); valmis STEP-mudelil
                ' on paksus mudeli omadus ja jääb teade.
                If RebuildDrawingForThickness(setup.Thickness) Then
                    ShowStatus(BendStatus.Calculating())
                    Return
                End If
                If DrawingThicknessRefused(setup.Thickness) Then
                    ShowProblem("Detaili ei õnnestunud joonisest teha paksusega " & Fmt(setup.Thickness) & " mm. Detail on praegu paksusega " & Fmt(stepModel.Thickness) & " mm: vali see või muu paksus.")
                    Return
                End If
                ShowProblem("STEP-i lehe paksus on " & Fmt(stepModel.Thickness) & " mm. Vali sama paksus.")
                Return
            End If
            If stepModel IsNot Nothing AndAlso Not stepIsProfile Then
                ShowStepGeneral(setup)
                Return
            End If
            UnknownRowIndex()
            Dim cellProblem = MarkInvalidCells()
            If cellProblem IsNot Nothing Then
                ShowProblem(cellProblem)
                Return
            End If
            Dim flanges = ReadFlanges()
            flangeGrid.InvalidateColumn(flangeGrid.Columns("Pikkus").Index)
            Dim problem = BendCalculator.Validate(flanges, setup)
            If problem IsNot Nothing Then
                ShowProblem(problem)
                Return
            End If
            Dim mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer)
            ' Tundmatu äär x: arvutatakse kogupikkusest enne pinnalaotust.
            Dim unknownRow = UnknownRowIndex()
            Dim solvedText = ""
            If unknownRow >= 0 Then
                Dim total As Double
                If Not BendInput.TryNumber(totalBox.Text, total) OrElse Not (total > 0) Then
                    ShowProblem("Rida " & (unknownRow + 1).ToString() & " on x: sisesta kogupikkus (detaili välisgabariit piki seda äärt).")
                    Return
                End If
                flanges(unknownRow).Length = BendSolver.Solve(flanges, unknownRow, total, mode, setup, verified)
                solvedText = "x = " & flanges(unknownRow).Length.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
                computedLengths(unknownRow) = flanges(unknownRow).Length.ToString("0.00", CultureInfo.CurrentCulture)
                flangeGrid.InvalidateColumn(flangeGrid.Columns("Pikkus").Index)
            End If
            current = BendCalculator.Calculate(flanges, mode, setup, verified)
            currentSetup = setup
            currentFlanges = flanges
            resultLabel.Text = "Pinnalaotus: " & current.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
            resultLabel.ForeColor = If(current.Value.Source = BendSource.Formula, Color.DarkOrange, ForeColor)
            Dim tableFlat = current.OuterSegments.Sum() - current.TableValues.Sum(Function(b) b.Deduction)
            Dim usesVerified = current.Bends.Any(Function(b) b.Source = BendSource.VerifiedPart OrElse b.Source = BendSource.VerifiedRecords OrElse b.Source = BendSource.VerifiedCorrected OrElse b.Source = BendSource.WorkshopProfile)
            Dim radiusPairs = current.BendRadii.Select(Function(radius) RadiusPairText(radius, current.Thickness)).Distinct()
            detailLabel.Text = "Mahaarvamine kokku " & current.Bends.Sum(Function(b) b.Deduction).ToString("0.00", CultureInfo.CurrentCulture) & " mm (" & current.BendCount.ToString() & " painet; iga painde väärtus ja allikas on tabelis)" & Environment.NewLine &
                String.Join(" / ", radiusPairs) & If(Double.IsNaN(current.TonsPerMetre), "", " · jõud ≈ " & current.TonsPerMetre.ToString("0", CultureInfo.CurrentCulture) & " t meetri kohta") &
                If(usesVerified, Environment.NewLine & "Tabeli järgi oleks pinnalaotus " & tableFlat.ToString("0.00", CultureInfo.CurrentCulture) & " mm", "") & Environment.NewLine &
                "Välismõõdud: " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm" & Environment.NewLine &
                "Painde jooned: " & String.Join("; ", current.BendLines.Select(Function(x) x.ToString("0.00", CultureInfo.CurrentCulture))) & " mm"
            ' Detaili laius on painde pikkus.
            Dim verdict = BendCalculator.CheckMachine(current, setup, CDbl(partWidthBox.Value))
            machineLabel.Text = verdict.Summary
            machineLabel.ForeColor = If(Not verdict.CanBend, Color.Firebrick, If(verdict.IsComplete, Color.ForestGreen, Color.SaddleBrown))
            canvas3D.SetEmptyMessage(Nothing)
            Dim edgeWarnings = If(stepModel Is Nothing, FlatEdgeCheck.ForProfile(current, setup), New List(Of String))
            If edgeWarnings.Count > 0 Then verdict.IsComplete = False
            warningLabel.Text = String.Join(Environment.NewLine, verdict.Problems.Select(Function(w) "✖ " & w).Concat(verdict.Notes.Concat(edgeWarnings).Concat(current.Warnings).Select(Function(w) "⚠ " & w)))
            ShowRowResults(current)
            ' 1.13.41 (kasutaja 21.12.2026: kaarjas nuga – pärast tööriistade valikut näitas 3D sirget riba): kui profiil tuli STEP-ist
            ' või joonisest ja lõige ei ole kogu pikkuses sama (kaar, avad, väljalõiked), näidatakse tegelikku painutatud kuju
            ' (joonisest painutatud võrk või STEP-i tahkis). Arvutus, PL ja tööriistad käivad endiselt profiili järgi.
            Dim realShape = If(stepModel IsNot Nothing AndAlso Not stepConstantSection, If(bentPreview, stepSolidMesh), Nothing)
            If realShape IsNot Nothing Then
                canvas3D.Display(realShape)
                ShowRadius(current.RadiusAt(0), current.Thickness)
                canvas3D.SetLabels(Nothing, Nothing)
            Else
                canvas3D.Display(BendGeometry.BuildMesh(BendGeometry.BuildProfile(current), CDbl(partWidthBox.Value)))
                ShowRadius(current.RadiusAt(0), current.Thickness)
                ' 3D-mõõdusildid näitavad painde nurka ja raadiusi. Valiku ribal on lisaks mahaarvamine ja selle allikas.
                canvas3D.SetLabels(current.OuterSegments.Select(Function(length) Fmt(length) & " mm").ToArray(),
                    Enumerable.Range(0, current.BendCount).Select(Function(index) BendMeasureText(current.Angles(index), current.RadiusAt(index), current.Thickness)).ToArray())
            End If
            flatCanvas.Display(current, CDbl(partWidthBox.Value))
            If currentView <> "sim" Then HighlightCurrent()
            Simulate(setup)
            Dim rows = BendProtocol.Rows(current, setup, CDbl(partWidthBox.Value))
            If simPlan IsNot Nothing Then
                For Each stepInfo In simPlan.Steps
                    rows(stepInfo.BendIndex).Overbend = Fmt(stepInfo.SweepAngle - stepInfo.Angle) & "° · " & If(stepInfo.UsesTableSpringBack, "BySoft", "hinnang")
                Next
            End If
            FillProtocol(rows)
            ShowStepProfilePattern(setup)
            If stepShop IsNot Nothing AndAlso currentView = "sim" Then
                ' Tegelik kontuur on alles nüüd olemas: joonise detail võib liikuda voltimise vaatelt pingi vaatele.
                If simCanvas.Visible = IsDrawingSimMode() Then ShowView("sim", viewSimButton) Else DrawSimulation()
            End If
            Dim displayedLength = If(stepShop IsNot Nothing AndAlso Not Double.IsNaN(stepShop.FlatLength), stepShop.FlatLength, current.FlatLength)
            ShowSummary(setup, "PL = " & displayedLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm" & If(solvedText = "", "", "      " & solvedText),
                If(stepShop Is Nothing, verdict.CanBend, stepShop.CanBend),
                If(stepShop Is Nothing, verdict.Problems, stepShop.Problems), If(stepShop Is Nothing, verdict.IsComplete, stepShop.MachineCheckComplete),
                If(stepShop Is Nothing, If(edgeWarnings.FirstOrDefault(), If(verdict.IsComplete, Nothing, verdict.Notes.FirstOrDefault())),
                   If(OperatorNote(stepShop.Notes), If(stepShop.MachineCheckComplete, Nothing, stepShop.Notes.FirstOrDefault()))))
            If projectionNotes.Count > 0 Then
                ' Sirgelt mõõdetud äärte tegelik pikkus on näha kohe tööriistade real ja üksikasjades.
                summaryTools.Text = String.Join("   ·   ", projectionNotes) & Environment.NewLine & summaryTools.Text
                detailLabel.Text = String.Join(Environment.NewLine, projectionNotes) & Environment.NewLine & detailLabel.Text
            End If
            If unknownRow >= 0 Then
                flangeGrid.Rows(unknownRow).Cells("Pikkus").ToolTipText = solvedText & " (kogupikkusest " & totalBox.Text.Trim() & " mm)"
                detailLabel.Text = "Rida " & (unknownRow + 1).ToString() & ": " & solvedText & ", arvutatud kogupikkusest " & totalBox.Text.Trim() & " mm piki seda äärt." & Environment.NewLine & detailLabel.Text
            End If
            summaryFlat.ForeColor = If(current.Value.Source = BendSource.Formula, Color.DarkOrange, ForeColor)
            exportButton.Enabled = True
            verifyButton.Enabled = True
        Catch ex As FormatException
            ShowProblem(ex.Message)
        Catch ex As SheetMetalException
            ' Kinnine toru või karp: lahtilaotust ei ole, see ei ole programmi viga (3D-vaates on mudel).
            ShowProblem(ex.Message)
        Catch ex As Exception
            ShowProblem(ex.Message)
            Diagnostics.Record("Painde kontroll: arvutus", ex)
        Finally
            UpdateOrderButton()
            SyncSimPicture()
        End Try
    End Sub

    Private Sub ShowProblem(message As String)
        resultLabel.Text = "—"
        resultLabel.ForeColor = ForeColor
        machineLabel.Text = ""
        detailLabel.Text = message
        warningLabel.Text = ""
        ShowRowResults(Nothing)
        canvas3D.Display(If(inputMode = "solid" OrElse inputMode = "step", stepSolidMesh, Nothing))
        canvas3D.SetLabels(Nothing, Nothing)
        flatCanvas.DisplayPattern(Nothing)
        flatCanvas.Display(Nothing, 0)
        If inputMode = "tray" Then ShowTrayFlat()
        ' 1.26.0: põhjus läheb ka Simulatsiooni vaatesse (enne jäi see seal tühjaks); kui mudel on olemas, on pildil mudel ja põhjus.
        ClearSimulation(message)
        FillProtocol(New List(Of BendProtocolRow))
        ShowBendSelection(-1)
        ShowRadius(Double.NaN, Double.NaN)
        summaryTools.Text = ""
        summaryFlat.Text = "PL = —"
        summaryFlat.ForeColor = Color.Gray
        ShowStatus(BendStatus.NoInput(message))
    End Sub

    ' Alumine riba: otsus (ikoon + tekst + värv), PL ja tööriistad. Kutsutakse pärast simulatsiooni, et otsus arvestaks ka kokkupõrget.
    Private Sub ShowSummary(setup As BendSetup, flatText As String, canBend As Boolean, problems As IEnumerable(Of String), machineCheckComplete As Boolean,
                            Optional advisory As String = Nothing)
        summaryTools.Text = "Matriits " & setup.Die.ToString().Trim() & "   ·   Tempel " & setup.Punch.ToString().Trim() & "   ·   " & setup.Material.Name & " " & Fmt(setup.Thickness) & " mm"
        summaryFlat.Text = flatText
        summaryFlat.ForeColor = ForeColor
        ' 1.28.1: joonisest tehtud detaili hoiatused (paksust jooniselt ei leitud, mitu mõõtkava) on otsuse real esimesena.
        Dim drawingAlert = DrawingAlertText()
        If drawingAlert <> "" Then advisory = If(String.IsNullOrEmpty(advisory), drawingAlert, drawingAlert & " " & advisory)
        ShowStatus(BendStatus.Decide(canBend, problems, simState, simNote, machineCheckComplete, advisory,
            possibleObstacle:=simState = SimulationState.NotRun AndAlso simPlan IsNot Nothing AndAlso Not simPlan.Feasible))
        ' Kui simulatsiooni põhjus on juba otsuse real, siis seda teist korda ei näidata.
        simLabel.Visible = Not (canBend AndAlso simState = SimulationState.Infeasible)
    End Sub

    Private Sub ShowManualInput(visible As Boolean)
        For Each item In manualControls
            item.Visible = visible
        Next
    End Sub

    ' ---- Sisestus: lahtri kontroll, klaviatuur, kleepimine, valiku sidumine, muudatuste kaitse (ülesanne #5) ----

    ' Märgib vigased lahtrid (punakas taust + veaikoon koos juhisega) ja tagastab esimese vea teksti; Nothing = kõik korras.
    Private Function MarkInvalidCells() As String
        Dim first As String = Nothing
        Dim unknownCount = 0
        For i = 0 To flangeGrid.Rows.Count - 1
            Dim lastRow = i = flangeGrid.Rows.Count - 1
            For Each columnName In New String() {"Pikkus", "Nurk"}
                Dim cell = flangeGrid.Rows(i).Cells(columnName)
                If columnName = "Nurk" AndAlso lastRow Then
                    cell.ErrorText = ""
                    Continue For
                End If
                Dim problem = If(columnName = "Pikkus", BendInput.CheckLength(CellText(flangeGrid.Rows(i), columnName)), BendInput.CheckAngle(CellText(flangeGrid.Rows(i), columnName)))
                If columnName = "Pikkus" AndAlso BendSolver.IsUnknown(CellText(flangeGrid.Rows(i), columnName)) Then
                    unknownCount += 1
                    problem = If(unknownCount > 1, "Ainult üks äär võib olla x. Sisesta siia pikkus.", Nothing)
                End If
                cell.ErrorText = If(problem, "")
                cell.Style.BackColor = If(problem Is Nothing, Color.Empty, If(AppTheme.Dark, Color.FromArgb(104, 40, 46), Color.MistyRose))
                cell.Style.ForeColor = If(problem Is Nothing, Color.Empty, AppTheme.Ink)
                If problem IsNot Nothing AndAlso first Is Nothing Then first = "Rida " & (i + 1).ToString() & ", veerg '" & flangeGrid.Columns(columnName).HeaderText & "': " & problem
            Next
        Next
        Return first
    End Function

    ' Enter viimasel real lisab uue ääre; Ctrl+V kleebib Excelist terve tabeli (äär, nurk, suund).
    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Dim inGrid = flangeGrid.Visible AndAlso flangeGrid.ContainsFocus
        If inGrid AndAlso keyData = (Keys.Control Or Keys.V) AndAlso PasteRows() Then Return True
        If inGrid AndAlso keyData = Keys.Enter AndAlso flangeGrid.CurrentCell IsNot Nothing AndAlso flangeGrid.CurrentCell.RowIndex = flangeGrid.Rows.Count - 1 AndAlso flangeGrid.CurrentCell.ColumnIndex = flangeGrid.Columns("Pikkus").Index Then
            flangeGrid.EndEdit()
            CloseStep()
            dirty = True
            AddFlangeRow()
            Return True
        End If
        If BigPictureKey(keyData) Then Return True
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Function ProcessDialogKey(keyData As Keys) As Boolean
        Dim active = ActiveEditorControl()
        If keyData = Keys.Tab AndAlso active Is sketchButton AndAlso clearDetailButton.CanSelect Then
            clearDetailButton.Select()
            Return True
        End If
        If keyData = (Keys.Shift Or Keys.Tab) AndAlso active Is clearDetailButton AndAlso sketchButton.CanSelect Then
            sketchButton.Select()
            Return True
        End If
        If keyData = Keys.Escape AndAlso inputMode = "sketch" Then
            sketchCanvas.CancelPendingSegment()
            Return True
        End If
        ' Põhiakna sees ei ole Esc jaoks dialoogi, mida sulgeda: Esc viib tagasi Lehemeistri töölauale.
        If keyData = Keys.Escape Then
            If embedded Then GoBack() Else Close()
            Return True
        End If
        Return MyBase.ProcessDialogKey(keyData)
    End Function

    ' Avab painde kontrolli põhiakna sees: eraldi akent ei teki ja alati on näha "← Tagasi".
    Public Sub UseEmbedded()
        If embedded Then Return
        embedded = True
        WindowState = FormWindowState.Normal
        TopLevel = False
        FormBorderStyle = FormBorderStyle.None
        Dock = DockStyle.Fill
        MinimumSize = Size.Empty
        ' Põhiaknal on oma olekuriba (autor, probleemide teated, logid): teist samasugust vaate alla ei jäeta.
        For Each strip In Controls.OfType(Of StatusStrip)().ToList()
            strip.Visible = False
        Next
        ' 1.13.67 (kasutaja 21.12.2026): "Seaded, Abi ja Toimingud võiksid olla Help-i all ja Tagasi ei ole üldse vaja": põhiaknas
        ' menüürida peidetud, selle menüüd näitab päise Help-nupp (MoveTaskMenus); tagasi saab ülemiste tööülesande nuppudega (ja Esc).
        If taskMenu IsNot Nothing Then taskMenu.Visible = False
        If compactCloseItem IsNot Nothing Then compactCloseItem.Visible = False
    End Sub

    ' Painutuse menüüd (Seaded, Abi, Toimingud): põhiaknas tõstetakse need Help-nupu menüüsse.
    Private taskMenu As MenuStrip
    Private taskMenuItems As ToolStripItem()

    ''' <summary>Lisab Painutuse menüüd (Seaded, Abi, Toimingud) antud menüüsse (nt päise Help-nupu menüü).</summary>
    Friend Sub MoveTaskMenus(target As ToolStripItemCollection)
        If taskMenuItems Is Nothing OrElse target Is Nothing Then Return
        For Each item In taskMenuItems
            If item Is Nothing Then Continue For
            target.Add(item)
            ' Toimingud on menüüreal nähtav ainult kitsas aknas; Help-i all alati.
            item.Visible = True
        Next
    End Sub

    ' Tagasi Lehemeistri töölauale; salvestamata mõõdud küsitakse üle nagu akna sulgemisel.
    Private Sub GoBack()
        If Not ConfirmDiscard("Kas lähen tagasi?", includeSketch:=True) Then Return
        ' Põhiakna sees seda vormi ei suleta (FormClosed ei tule): pink, kaust ja vaated salvestatakse siin.
        SaveWindowSettings()
        RaiseEvent BackRequested(Me, EventArgs.Empty)
    End Sub

    ' Põhiaken küsib enne programmi sulgemist, kas salvestamata mõõdud võib ära visata; nõusoleku korral salvestatakse seaded.
    Public Function ConfirmClose() As Boolean
        If Not ConfirmDiscard("Kas sulgen programmi?", includeSketch:=True) Then Return False
        If embedded Then SaveWindowSettings()
        Return True
    End Function

    Public Event BackRequested As EventHandler

    ' True = lõikelaual oli tabel ja see on käsitletud; False = tavaline kleepimine ühte lahtrisse.
    Private Function PasteRows() As Boolean
        Dim clip As String
        Try
            clip = Clipboard.GetText()
        Catch ex As System.Runtime.InteropServices.ExternalException
            Return False
        End Try
        If String.IsNullOrWhiteSpace(clip) Then Return False
        Dim trimmed = clip.Trim()
        If Not (trimmed.Contains(ControlChars.Tab) OrElse trimmed.Contains(ControlChars.Lf) OrElse trimmed.Contains(";"c) OrElse trimmed.Contains(" "c)) Then Return False
        Try
            Dim flanges = BendInput.ParsePaste(clip)
            If flanges.Count < 2 Then Return False
            flangeGrid.EndEdit()
            If Not ConfirmDiscard("Kas asendan need kleebitud ridadega?") Then Return True
            CloseStep()
            Dim values As New List(Of Double)
            For i = 0 To flanges.Count - 1
                values.Add(flanges(i).Length)
                If i < flanges.Count - 1 Then values.Add(flanges(i).BendAngle * If(flanges(i).Up, 1, -1))
            Next
            SetRows(values.ToArray())
            dirty = True
        Catch ex As FormatException
            UiMessage.Show(Me, ex.Message, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
        Return True
    End Function

    ' Rea number, mille pikkus on x; -1, kui sellist ei ole. Hoiab kogupikkuse välja nähtaval ainult siis, kui seda on vaja.
    Private Function UnknownRowIndex() As Integer
        Dim found = -1
        For i = 0 To flangeGrid.Rows.Count - 1
            If BendSolver.IsUnknown(CellText(flangeGrid.Rows(i), "Pikkus")) Then
                found = i
                Exit For
            End If
        Next
        If totalRow.Visible <> (found >= 0) Then totalRow.Visible = found >= 0
        Return found
    End Function

    ' Klõps mõõdusildil vaates: mõõdu saab lukku panna ja muuta. Lukus mõõdu muutmine kirjutab uue väärtuse tabelisse ja kontuur
    ' arvutatakse ümber; lukustamata mõõt on ainult vaatamiseks.
    Private Sub EditDimension(onBend As Boolean, elementIndex As Integer)
        If Not flangeGrid.Visible OrElse elementIndex < 0 OrElse elementIndex >= flangeGrid.Rows.Count Then Return
        Dim columnName = If(onBend, "Nurk", "Pikkus")
        Dim gridRow = flangeGrid.Rows(elementIndex)
        Dim before = CellText(gridRow, columnName)
        Dim straight = Not onBend AndAlso TypeOf gridRow.Cells("Sirgelt").Value Is Boolean AndAlso CBool(gridRow.Cells("Sirgelt").Value)
        Using dialog As New Form With {.Text = If(onBend, "Paine " & (elementIndex + 1).ToString() & ": nurk", "Äär " & (elementIndex + 1).ToString() & ": mõõt"), .FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, .StartPosition = FormStartPosition.CenterParent, .MinimizeBox = False, .MaximizeBox = False, .ClientSize = New Size(460, 230)}
            AppTheme.Initialize(dialog)
            Dim lockBox As New CheckBox With {.Text = "Lukus: selle mõõdu muutmine muudab kontuuri", .AutoSize = True, .Checked = True}
            Dim valueBox As New TextBox With {.Width = 140, .Text = before}
            Dim note As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Tag = "muted",
                .Text = If(onBend, "Paindenurk kraadides sirgest (90 = täisnurk).", If(straight, "Äär on märgitud 'Sirgelt': siin on sirgelt mõõdetud väärtus (mm).", "Ääre pikkus millimeetrites."))}
            Dim saveButton As New Button With {.Text = "Rakenda", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelEdit As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim panel As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Padding = New Padding(14)}
            panel.Controls.Add(note)
            panel.Controls.Add(valueBox)
            ' Paindel saab eraldi muuta ka siseraadiust: programm valib selle järgi matriitsi ja templi.
            Dim radiusBefore = If(onBend AndAlso current IsNot Nothing, Fmt(current.RadiusAt(elementIndex)), "")
            Dim radiusBox As New TextBox With {.Width = 140, .Text = radiusBefore}
            If onBend Then
                panel.Controls.Add(New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .Tag = "muted", .Margin = New Padding(3, 10, 3, 0),
                    .Text = "Siseraadius (mm). Uue raadiuse sisestamisel otsib programm sellele nurgale sobiva tööriistapaari. Valitud paar rakendub kogu detailile."})
                panel.Controls.Add(radiusBox)
            End If
            panel.Controls.Add(lockBox)
            Dim editButtons As New FlowLayoutPanel With {.AutoSize = True}
            editButtons.Controls.Add(saveButton) : editButtons.Controls.Add(cancelEdit)
            panel.Controls.Add(editButtons)
            dialog.Controls.Add(panel)
            dialog.AcceptButton = saveButton
            dialog.CancelButton = cancelEdit
            AppTheme.Apply(dialog)
            AddHandler lockBox.CheckedChanged, Sub() valueBox.Enabled = lockBox.Checked
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            canvas3D.SetLocked(onBend, elementIndex, lockBox.Checked)
            Dim after = valueBox.Text.Trim()
            Dim radiusAfter = radiusBox.Text.Trim()
            If onBend AndAlso radiusAfter <> radiusBefore AndAlso radiusAfter.Length > 0 Then
                Dim angle = If(current IsNot Nothing AndAlso elementIndex < current.Angles.Length, current.Angles(elementIndex), 90.0)
                Dim editedAngle As Double
                If lockBox.Checked AndAlso BendInput.CheckAngle(after) Is Nothing AndAlso BendInput.TryNumber(after, editedAngle) Then angle = editedAngle
                ApplyRadius(radiusAfter, angle)
            End If
            If Not lockBox.Checked OrElse after = before Then Return
            Dim problem = If(onBend, BendInput.CheckAngle(after), If(BendSolver.IsUnknown(after), Nothing, BendInput.CheckLength(after)))
            If problem IsNot Nothing Then
                UiMessage.Show(Me, problem, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            flangeGrid.EndEdit()
            ' Lahtri muutmine käivitab sama tee mis käsitsi sisestus: STEP suletakse, tabel märgitakse muudetuks, arvutus uueneb.
            gridRow.Cells(columnName).Value = after
        End Using
    End Sub

    ' Soovitud siseraadius → matriits ja tempel, kohe ja ilma vaheaknata. Raadiust ei saa vabalt määrata: selle annavad V ja templi
    ' raadius, seega valitakse lähim paar; lahtri all öeldakse, mis vahetus ja mis raadius tegelikult tuleb.
    Private Sub ApplyRadius(wanted As String, bendAngle As Double)
        Dim target As Double
        If Not BendInput.TryNumber(wanted, target) OrElse Not (target > 0) Then
            RadiusMessage("Siseraadius '" & wanted & "' ei ole nullist suurem arv.", True)
            radiusField.Text = radiusShown
            Return
        End If
        Dim dieNow = TryCast(dieBox.SelectedItem, DieChoice), punchNow = TryCast(punchBox.SelectedItem, PunchChoice)
        Dim choice = BendAdvisor.ForRadius(bystronic, SelectedMaterial(), Thickness(), target, If(dieNow Is Nothing, Nothing, dieNow.Tool),
            If(punchNow Is Nothing, Nothing, punchNow.Tool), machine:=SelectedMachine(), bendAngle:=bendAngle)
        If choice Is Nothing Then
            RadiusMessage("Selle materjali, paksuse ja pingiga ei leitud sobivat tööriistapaari.", True)
            radiusField.Text = radiusShown
            Return
        End If
        SelectTools(choice.Die, choice.Punch)
        Dim changes As New List(Of String)
        If choice.DieChanged Then changes.Add("matriits " & choice.Die.Name.Trim())
        If choice.PunchChanged Then changes.Add("tempel " & choice.Punch.Name.Trim())
        RadiusMessage(If(changes.Count = 0, "Praegused tööriistad", "Pandud " & String.Join(" ja ", changes)) & " · " & BendMeasureText(bendAngle, choice.Radius, Thickness()) & "." &
            If(choice.Exact, "", " Täpselt " & Fmt(target) & " mm meie tööriistadega ei saa: see on lähim.") &
            If(choice.InTable OrElse changes.Count = 0, "", " Paari Bystronicu tabelis ei ole: mahaarvamine on arvutatud, kontrolli proovipaindega."), Not choice.Exact)
        radiusNoteTools = ToolsKey()
        ' Lahtrisse läheb tegelik raadius (ka siis, kui soovitud väärtust täpselt ei saanud).
        radiusShown = Fmt(choice.Radius)
        radiusField.Text = radiusShown
        radiusField.SelectAll()
        Schedule()
    End Sub

    Private Sub RadiusEdited()
        Dim wanted = radiusField.Text.Trim()
        If wanted.Length = 0 Then
            radiusField.Text = radiusShown
        ElseIf wanted <> radiusShown Then
            ApplyRadius(wanted, FirstToolBendAngle())
        End If
    End Sub

    Private Function ToolsKey() As String
        Dim dieNow = TryCast(dieBox.SelectedItem, DieChoice), punchNow = TryCast(punchBox.SelectedItem, PunchChoice)
        Return String.Join("|", If(dieNow Is Nothing, "", dieNow.Tool.Name), If(punchNow Is Nothing, "", punchNow.Tool.Name),
            SelectedMachine(), SelectedMaterial()?.Name, Thickness().ToString("R", CultureInfo.InvariantCulture))
    End Function

    Private Sub RadiusMessage(note As String, warn As Boolean)
        radiusNote.Text = note
        radiusNote.ForeColor = If(warn, Color.DarkOrange, Color.ForestGreen)
        radiusNote.Visible = note.Length > 0
        radiusNoteTools = ""
    End Sub

    ' Arvutatud raadius lahtrisse (mitte siis, kui kasutaja seal parajasti kirjutab). Selgitus kaob, kui tööriistu on vahepeal käsitsi muudetud.
    Private Sub ShowRadius(radius As Double, thickness As Double)
        Dim available = Double.IsFinite(radius) AndAlso Double.IsFinite(thickness) AndAlso radius >= 0 AndAlso thickness > 0
        radiusShown = If(available, Fmt(radius), "")
        If Not radiusField.Focused Then radiusField.Text = radiusShown
        outerRadiusValue.Text = If(available, Fmt(radius + thickness), "—")
        If radiusNote.Visible AndAlso radiusNoteTools.Length > 0 AndAlso (Not available OrElse radiusNoteTools <> ToolsKey()) Then radiusNote.Visible = False
    End Sub

    Private Function ConfirmDiscard(question As String, Optional includeSketch As Boolean = False) As Boolean
        If Not (dirty OrElse (includeSketch AndAlso HasUnsavedDetail)) OrElse smokeRunning Then Return True
        Return UiMessage.Show(Me, "Praegusel detailil on salvestamata muudatusi." & Environment.NewLine & question,
                               "Painde kontroll", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
    End Function

    ' Akna asukoht, suurus, vaate valikud ja viimane töökaust jäetakse järgmiseks korraks meelde.
    Private Sub ApplyWindowSettings()
        Dim saved = BendWindowSettings.Load(settingsFile)
        If saved.HasBounds Then
            Dim area As New Rectangle(saved.Left, saved.Top, saved.Width, saved.Height)
            If Screen.AllScreens.Any(Function(display) display.WorkingArea.IntersectsWith(area)) Then
                StartPosition = FormStartPosition.Manual
                Bounds = area
            End If
        End If
        If saved.Maximized Then WindowState = FormWindowState.Maximized
        sideBySideBox.Checked = True
        detailsBody.Visible = saved.DetailsOpen
        showHelpItem.Checked = saved.ShowHelpTexts
        If saved.LastFolder <> "" AndAlso Directory.Exists(saved.LastFolder) Then lastFolder = saved.LastFolder
        lastExportFolder = saved.ExportFolder
        If machineBox.Items.Contains(saved.Machine) Then machineBox.SelectedItem = saved.Machine
    End Sub

    Private Sub SaveWindowSettings()
        If smokeRunning Then Return
        ' Põhiakna sees ei ole oma akna mõõte: suurus ja asukoht jäävad eelmisest eraldi aknas käigust.
        If embedded Then
            Dim inside = BendWindowSettings.Load(settingsFile)
            inside.SideBySide = sideBySideBox.Checked : inside.DetailsOpen = detailsBody.Visible
            inside.ShowHelpTexts = showHelpItem.Checked : inside.LastFolder = If(lastFolder, "")
            inside.ExportFolder = lastExportFolder
            inside.Machine = SelectedMachine()
            inside.Save(settingsFile)
            Return
        End If
        Dim area = If(WindowState = FormWindowState.Normal, Bounds, RestoreBounds)
        Dim saved As New BendWindowSettings With {.Left = area.Left, .Top = area.Top, .Width = area.Width, .Height = area.Height, .Maximized = WindowState = FormWindowState.Maximized,
            .SideBySide = sideBySideBox.Checked, .DetailsOpen = detailsBody.Visible, .ShowHelpTexts = showHelpItem.Checked, .LastFolder = If(lastFolder, ""),
            .ExportFolder = lastExportFolder, .Machine = SelectedMachine()}
        saved.Save(settingsFile)
    End Sub

    Private Sub FillProtocol(rows As List(Of BendProtocolRow))
        protocolRows = rows
        protocolGrid.Rows.Clear()
        ' NB: muutuja nimi ei tohi olla "row" — VB ei erista suurtähti ja see kattuks funktsiooniga Row(caption, control).
        For Each protocolRow In rows
            Dim index = protocolGrid.Rows.Add(DirectCast(BendProtocol.Cells(protocolRow), Object()))
            If Not protocolRow.Allowed Then protocolGrid.Rows(index).DefaultCellStyle.ForeColor = Color.Firebrick
            protocolGrid.Rows(index).Cells(5).ToolTipText = protocolRow.Detail
        Next
        protocolCopyButton.Enabled = rows.Count > 0
    End Sub

    ' ---- Ühine import STEP-mudelile, DXF-laotusele ja DXF/DWG-külgvaatele ----

    Private Sub OpenDrawing()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Ava joonis või vali koos DXF ja PDF"), .Multiselect = True,
            .Filter = UiMessage.DialogFilter("Joonised (STEP, DXF, DWG, PDF, GEO, IGES, SVG, PLT, BPX)|*.step;*.stp;*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl;*.pdf;*.bpx|STEP-mudel (*.step;*.stp)|*.step;*.stp|DXF/DWG-joonis (*.dxf;*.dwg)|*.dxf;*.dwg|TruTops GEO, IGES, SVG, PLT|*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl|PDF-joonis (*.pdf)|*.pdf|Pingi programm (*.bpx)|*.bpx")}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            OpenDrawingFiles(dialog.FileNames)
        End Using
    End Sub

    Friend Shared ReadOnly DrawingExtensions As String() = {".step", ".stp", ".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl", ".pdf", ".bpx"}

    ''' <summary>1.22.0: Joonestuses tehtud laotus (DXF paindejoonte kihiga) avatakse nagu iga teine joonis.</summary>
    ''' <summary>Joonestuse detail; material: Joonestuse ribal valitud materjal ("" = Painutuse valik jääb).</summary>
    Friend Sub OpenDrawingFromSketch(fileName As String, Optional material As String = "")
        sketchMaterial = material
        ' Värskelt loodud vaates laetakse painde andmed alles esimesel näitamisel (Shown): joonis avatakse pärast seda.
        If Not bendDataLoaded Then
            sketchFileWaiting = fileName
            Return
        End If
        Try
            OpenDrawingFiles(New String() {fileName})
        Finally
            sketchMaterial = ""
        End Try
    End Sub

    Private bendDataLoaded As Boolean
    Private sketchMaterial As String = ""
    Private sketchFileWaiting As String
    Private shareWaiting As (Message As NasShare.ShareMessage, Files As List(Of String))

    ''' <summary>Pärast painde andmete laadimist: avab selle, mis jäi ootele (Joonestuse laotus või saadetud painutus).</summary>
    Private Sub OpenWaitingWork()
        bendDataLoaded = True
        If sketchFileWaiting IsNot Nothing Then
            Dim waiting = sketchFileWaiting
            sketchFileWaiting = Nothing
            OpenDrawingFromSketch(waiting, sketchMaterial)
        ElseIf shareWaiting.Message IsNot Nothing Then
            Dim waiting = shareWaiting
            shareWaiting = Nothing
            OpenShareMessage(waiting.Message, waiting.Files)
        End If
    End Sub

    ' Valitud või aknasse lohistatud joonis(ed): üks joonis või koos DXF-laotus ja PDF (lohistamine nagu veebis, kasutaja 15.12.2026).
    Private Sub OpenDrawingFiles(names As String())
        If names Is Nothing OrElse names.Length = 0 Then Return
        If Not ConfirmDiscard("Kas asendan praeguse detaili valitud joonisega?") Then Return
        ' 1.44.0: sama materjal mis Joonestuses, muidu tuleks siin teine tööriist ja teine mahaarvamine kui sealsel 3D detailil.
        Dim sent = If(sketchMaterial = "", Nothing, bystronic?.Material(sketchMaterial))
        If sent IsNot Nothing Then materialBox.SelectedItem = sent
        Try
            If Not Path.GetExtension(names(0)).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then Cursor = Cursors.WaitCursor
            If names.Length = 1 AndAlso Path.GetExtension(names(0)).Equals(".bpx", StringComparison.OrdinalIgnoreCase) Then
                OpenPressProgram(names(0))
                Return
            End If
            ' 1.43.0: ka GEO, IGES, SVG või PLT koos paindejoonise PDF-iga.
            If names.Length = 2 AndAlso names.Any(Function(file) DxfSorter.ForeignDrawing.Needs(file)) Then names = names.Select(Function(file) If(DxfSorter.ForeignDrawing.Needs(file), ReadyDrawing(file), file)).ToArray()
            If names.Length = 1 Then
                ImportDrawing(ReadyDrawing(names(0)))
            ElseIf names.All(Function(file) Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) Then
                ' 1.13.95: mitu PDF-i korraga (nt vasak ja parem detail) - enne keelduti, nüüd valib kasutaja, milline avada.
                Dim chosen = ChooseDrawing(names)
                If chosen Is Nothing Then Return
                names = {chosen}
                ImportDrawing(chosen)
            Else
                Dim dxf = names.FirstOrDefault(Function(file) Path.GetExtension(file).Equals(".dxf", StringComparison.OrdinalIgnoreCase))
                Dim pdf = names.FirstOrDefault(Function(file) Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                If names.Length <> 2 OrElse dxf Is Nothing OrElse pdf Is Nothing Then Throw New InvalidDataException("Vali üks joonis või koos üks DXF-laotus ja üks PDF-paindejoonis.")
                OpenPairedTray(dxf, pdf)
            End If
            ' Edasta painutus: need failid lähevad sõnumiga kaasa. Uus joonis ei ole enam saadud sõnumi detail.
            openedFiles = names.ToArray()
            If Not names.Contains(openedProgram, StringComparer.OrdinalIgnoreCase) Then openedProgram = ""
            ' 1.13.64: uue joonise juures eelmise joonise märgid ei kehti.
            If Not openingShare Then flatCanvas.ClearDrawingMarks()
            If Not openingShare Then
                shareContext = Nothing
                UpdateShareButton()
            End If
        Catch ex As InvalidDataException
            ' Kasutajale selgitus, logisse sama tekst koos failiga, et tagasilükatud joonist saaks hiljem uurida.
            Diagnostics.EventInfo("Painde kontroll: joonist ei avatud", ex.Message, names(0), "rejected_input")
            UiMessage.Show(Me, ex.Message, "Ava joonis", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Joonise avamine", ex, names(0))
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ''' <summary>Mitmest valitud PDF-ist üks avamiseks; Nothing = loobuti.</summary>
    Private Function ChooseDrawing(names As String()) As String
        Using window As New Form With {.Text = "Vali joonis", .ClientSize = New Size(480, 280), .StartPosition = FormStartPosition.CenterParent,
                                       .MinimizeBox = False, .MaximizeBox = False, .ShowIcon = False}
            Dim picks As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False, .Font = New Font("Segoe UI", 10.5F)}
            For Each item In names
                picks.Items.Add(Path.GetFileName(item))
            Next
            picks.SelectedIndex = 0
            Dim hint As New Label With {.Text = "Painutuses avaneb üks detail korraga. Vali, milline joonis avada:", .Dock = DockStyle.Top, .Height = 32}
            Dim buttons As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 44, .FlowDirection = FlowDirection.RightToLeft}
            Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim accept As New Button With {.Text = "Ava", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            buttons.Controls.Add(cancel) : buttons.Controls.Add(accept)
            window.Controls.Add(picks)
            window.Controls.Add(hint)
            window.Controls.Add(buttons)
            window.AcceptButton = accept
            window.CancelButton = cancel
            AddHandler picks.DoubleClick, Sub() window.DialogResult = DialogResult.OK
            AppTheme.Apply(window)
            If window.ShowDialog(Me) <> DialogResult.OK OrElse picks.SelectedIndex < 0 Then Return Nothing
            Return names(picks.SelectedIndex)
        End Using
    End Function

    Private Sub ImportDrawing(fileName As String)
        ' Paindemärkidega pinnalaotuse PDF (+ sama nimega DXF/DWG): automaatne pinnalaotus ja painete kontroll.
        If TryAutoFlatDrawing(fileName) Then Return
        Select Case Path.GetExtension(fileName).ToLowerInvariant()
            Case ".pdf"
                OpenPdf(fileName)
            Case ".step", ".stp"
                LoadStep(fileName)
            Case ".dwg"
                ' DWG-s võib olla lahtilaotus (lõikekontuur) või joonisleht külgvaatega.
                Dim blankProblem As String = Nothing
                If TryLoadBlank(fileName, blankProblem, preferSideProfile:=True) Then Return
                Diagnostics.EventInfo("Painde kontroll: DWG ei ole lahtilaotus, proovin külgvaadet", blankProblem, fileName)
                LoadSideDrawing(fileName, blankProblem)
            Case ".dxf"
                Dim profile As FlatDxfProfile
                Try
                    profile = FlatDxfProfile.Load(fileName)
                Catch ex As InvalidDataException
                    Diagnostics.EventInfo("Painde kontroll: DXF ei ole pinnalaotus, proovin lõikekontuuri", ex.Message, fileName)
                    ' Paindejoonteta laotus (CAD-i lehtmetalli eksport): loeme kontuuri ja avad.
                    Dim blankProblem As String = Nothing
                    If TryLoadBlank(fileName, blankProblem, preferSideProfile:=True) Then Return
                    Diagnostics.EventInfo("Painde kontroll: DXF ei ole lahtilaotus, proovin külgvaadet", blankProblem, fileName)
                    LoadSideDrawing(fileName, ex.Message & Environment.NewLine & blankProblem)
                    Return
                End Try
                LoadFlatDxf(fileName, profile)
            Case Else
                Throw New InvalidDataException("Vali STEP-, DXF-, DWG-, PDF-, GEO-, IGES-, SVG- või PLT-fail.")
        End Select
    End Sub

    Private Sub LoadFlatDxf(fileName As String, profile As FlatDxfProfile)
        If profile.IsTray Then
            OpenTray(profile, Path.GetFileNameWithoutExtension(fileName), confirmReplacement:=False)
            Return
        End If
        ' Materjal ja tööriistad enne välismõõtude hindamist: mahaarvamine sõltub neist.
        Dim materialNote = AutoSelectMaterial(fileName, Thickness())
        Dim toolNote = AutoSelectShopTools(profile.StripWidths, profile.Width, fileName)
        If materialNote <> "" Then toolNote = materialNote & If(toolNote = "", "", Environment.NewLine & toolNote)
        Dim setup = CurrentSetupFromInputs()
        Dim outerLengths = OuterLengthsFromFlat(profile.StripWidths, setup)
        If profile.Width < CDbl(partWidthBox.Minimum) OrElse profile.Width > CDbl(partWidthBox.Maximum) Then
            Throw New InvalidDataException("DXF-i paindejoone pikkus " & Fmt(profile.Width) & " mm ei mahu sisestusvälja vahemikku.")
        End If
        Dim values As New List(Of Double)
        For i = 0 To outerLengths.Length - 1
            values.Add(outerLengths(i))
            If i < outerLengths.Length - 1 Then values.Add(90)
        Next

        CloseStep()
        outerOption.Checked = True
        SetRows(values.ToArray())
        partWidthBox.Value = CDec(profile.Width)
        nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
        Dim source = If(Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase), "PDF-laotus", "DXF-laotus")
        If profile.SourceVersion <> "" AndAlso source = "DXF-laotus" Then source &= " " & profile.SourceVersion
        Diagnostics.EventInfo("Painde kontroll: DXF-laotus", source & "; " & Fmt(profile.FlatLength) & " × " & Fmt(profile.Width) & " mm; paindejooni=" &
            profile.BendPositions.Length.ToString() & If(profile.AssumedMillimeters, "; ühik puudus (mm)", ""), fileName)
        stepLabel.Text = source & " · " & Fmt(profile.FlatLength) & " × " & Fmt(profile.Width) & " mm · " &
            profile.BendPositions.Length.ToString() & " paindejoont." &
            If(profile.AssumedMillimeters, " DXF-is puudus ühik, kasutatud on millimeetreid.", "") & Environment.NewLine &
            "Välismõõdud on hinnatud valitud materjali, paksuse ja tööriistade järgi. Algväärtus on 90° üles. Muuda tabelis nurka, suunda või mõõtu." &
            If(toolNote = "", "", Environment.NewLine & toolNote)
        SetInputMode("flat-dxf")
        ShowView("3d", view3dButton)
        canvas3D.SetView(-35, 25)
        dirty = False
        flatStrips = profile.StripWidths
        RecalculateNow()
        ChooseBestPress(fileName)
    End Sub

    Private Shared Function OuterLengthsFromFlat(strips As Double(), setup As BendSetup) As Double()
        Dim assumed = strips.Select(Function(length) New BendFlange With {.Length = length, .BendAngle = 90, .Up = True}).ToList()
        Dim problem = BendCalculator.Validate(assumed, setup)
        If problem IsNot Nothing Then Throw New InvalidDataException(problem)
        ' Paindetsooni keskkoht jagab mahaarvamise võrdselt kummagi naaberääre vahel.
        Dim deductions = BendCalculator.Calculate(assumed, DimensionMode.Outer, setup).Bends
        Dim outerLengths(strips.Length - 1) As Double
        For i = 0 To strips.Length - 1
            Dim before = If(i > 0, deductions(i - 1).Deduction / 2, 0)
            Dim after = If(i < deductions.Length, deductions(i).Deduction / 2, 0)
            outerLengths(i) = strips(i) + before + after
            If Math.Round(outerLengths(i), 2) <= 0 Then Throw New InvalidDataException("Valitud tööriistadega ei saanud DXF-laotusest positiivseid ääremõõte.")
        Next
        Return outerLengths
    End Function

    Private Sub LoadSideDrawing(fileName As String, Optional flatProblem As String = Nothing)
        Dim profiles As List(Of DetectedProfile)
        Try
            profiles = BendProfileDetector.DetectFile(fileName)
        Catch ex As InvalidDataException When flatProblem IsNot Nothing
            ' Mõlemad lugemisviisid ebaõnnestusid: näita mõlemat põhjust, mitte ainult viimast.
            Throw New InvalidDataException("Joonist ei saanud avada pinnalaotuse ega külgvaatena." & Environment.NewLine &
                "DXF-laotus: " & flatProblem & Environment.NewLine & "Külgvaade: " & ex.Message, ex)
        End Try
        If profiles.Count = 0 Then
            Throw New InvalidDataException("Jooniselt ei leitud painutusprofiili. Külgvaates peab lehe paindel olema sise- ja väliskaar." &
                If(flatProblem Is Nothing, "", Environment.NewLine & "DXF-laotus: " & flatProblem))
        End If
        ' Joonislehelt (nurgatempel, lõiked) leiab otsija kergesti juhusliku "lehe". Kui joonisel on paksus kirjas, peab see klappima.
        Dim sideFacts = DrawingFactsFor(fileName, Nothing)
        If sideFacts.Thickness > 0 Then
            Dim matching = BendProfileDetector.MatchingThickness(profiles, sideFacts)
            If matching.Count = 0 Then
                Throw New InvalidDataException("Jooniselt leitud külgvaade ei klapi joonisega: leitud lehe paksus " &
                    Fmt(profiles.Min(Function(p) p.Thickness)) & "…" & Fmt(profiles.Max(Function(p) p.Thickness)) &
                    " mm, joonisel on kirjas " & Fmt(sideFacts.Thickness) & " mm." & Environment.NewLine &
                    "Küllap on see joonisleht (nurgatempel ja lõiked), mitte detaili külgvaade. Ava lahtilaotuse DXF või joonista külgvaade eraldi failina." &
                    If(flatProblem Is Nothing, "", Environment.NewLine & "DXF-laotus: " & flatProblem))
            End If
            profiles = matching
        End If
        LoadSideProfiles(fileName, profiles)
    End Sub

    Private Sub LoadSideProfiles(fileName As String, profiles As List(Of DetectedProfile), Optional bendLength As Double? = Nothing)
        Dim profile = If(profiles.Count = 1, profiles(0), ChooseProfile(profiles))
        If profile Is Nothing Then Return
        CloseStep()
        loadingStep = True
        Try
            thicknessBox.Text = profile.Thickness.ToString("0.##", CultureInfo.CurrentCulture)
            outerOption.Checked = True
            Dim values As New List(Of Double)
            For i = 0 To profile.Flanges.Count - 1
                values.Add(Math.Round(profile.Flanges(i).Length, 2))
                If i < profile.Flanges.Count - 1 Then values.Add(Math.Round(profile.Flanges(i).BendAngle, 2) * If(profile.Flanges(i).Up, 1, -1))
            Next
            SetRows(values.ToArray())
            If bendLength.HasValue Then partWidthBox.Value = CDec(bendLength.Value)
            nameBox.Text = Path.GetFileNameWithoutExtension(fileName)
            stepLabel.Text = If(bendLength.HasValue, "PDF-külgvaade", "Külgvaade") & " · " & profile.Describe() &
                ", siseraadius " & String.Join(" / ", profile.InnerRadii.Select(AddressOf Fmt)) & " mm." &
                Environment.NewLine & If(bendLength.HasValue, "Painde pikkus " & Fmt(bendLength.Value) & " mm. Vali materjal ja tööriistad.", "Sisesta painde pikkus ja vali tööriistad.") &
                If(profile.Warnings.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, profile.Warnings.Distinct()), "")
        Finally
            loadingStep = False
        End Try
        SetInputMode("drawing")
        dirty = False
        ShowView("3d", viewSideButton)
        canvas3D.SetView(0, 0)
        RecalculateNow()
        Dim materialNote = AutoSelectMaterial(fileName, Math.Round(profile.Thickness, 2))
        If materialNote <> "" Then stepLabel.Text &= Environment.NewLine & materialNote
        AutoSelectToolsForRadius(profile.InnerRadii, fileName)
        ChooseBestPress(fileName)
    End Sub

    ' Mitu erinevat profiili joonisel: kasutaja valib.
    Private Function ChooseProfile(profiles As List(Of DetectedProfile)) As DetectedProfile
        Using dialog As New Form With {.Text = "Jooniselt leiti mitu profiili", .FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, .StartPosition = FormStartPosition.CenterParent, .MinimizeBox = False, .MaximizeBox = False, .ClientSize = New Size(560, 300)}
            AppTheme.Initialize(dialog)
            Dim list As New ListBox With {.Dock = DockStyle.Fill}
            For Each profile In profiles
                list.Items.Add(profile.Describe() & If(profile.Certain, "", "  (ebakindel)"))
            Next
            list.SelectedIndex = 0
            Dim useButton As New Button With {.Text = "Kasuta valitud", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelChoice As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim grid As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Padding = New Padding(14)}
            grid.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            grid.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            grid.Controls.Add(list, 0, 0)
            Dim choiceButtons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill}
            choiceButtons.Controls.Add(cancelChoice) : choiceButtons.Controls.Add(useButton)
            grid.Controls.Add(choiceButtons, 0, 1)
            dialog.Controls.Add(grid)
            dialog.AcceptButton = useButton
            dialog.CancelButton = cancelChoice
            AppTheme.Apply(dialog)
            If dialog.ShowDialog(Me) <> DialogResult.OK OrElse list.SelectedIndex < 0 Then Return Nothing
            Return profiles(list.SelectedIndex)
        End Using
    End Function

    ' ---- Tööriistapaaride soovitus (DxfSorter.Core/Bending/BendAdvisor) ----

    Private Sub ShowSuggestions()
        If bystronic Is Nothing Then Return
        Dim material = SelectedMaterial()
        Dim sheet = Thickness()
        Dim flanges As List(Of BendFlange) = Nothing
        Dim bendLength = CDbl(partWidthBox.Value)
        If stepModel IsNot Nothing AndAlso Not StepBending.MatchesThickness(stepModel, sheet) Then
            UiMessage.Show(Me, "Vali enne STEP-i lehe paksus " & Fmt(stepModel.Thickness) & " mm.", "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim generalStep = stepModel IsNot Nothing AndAlso Not stepIsProfile
        Try
            If generalStep Then
                If stepShop Is Nothing OrElse stepShop.Bends.Count = 0 Then
                    UiMessage.Show(Me, "Üldisel STEP-lahtilaotusel puuduvad arvutatud painded.", "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    Return
                End If
                ' Üldine STEP: soovitus kõige teravama painde ja pikima paindejoone järgi.
                ' Tagasipööre (180°) tehakse eraldi teravnurga ja kinnipressimise tööriistadega: soovitus tavaliste painete järgi.
                Dim sharpest = stepShop.Bends.Where(Function(b) Not b.IsHem).Select(Function(b) b.Angle / Math.Max(1, b.Steps)).DefaultIfEmpty(90).Max()
                flanges = New List(Of BendFlange) From {New BendFlange With {.Length = 1000, .BendAngle = sharpest}, New BendFlange With {.Length = 1000}}
                bendLength = stepShop.Bends.Max(Function(b) b.WorkingSpan)
            Else
                flanges = ReadFlanges()
            End If
        Catch ex As FormatException
            UiMessage.Show(Me, "Paranda enne tabeli mõõdud: " & ex.Message, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End Try
        Dim suggestions = BendAdvisor.Suggest(bystronic, material, sheet, flanges, If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer), bendLength, machine:=SelectedMachine(), verified:=If(generalStep, Nothing, verified))
        If suggestions.Count = 0 Then
            UiMessage.Show(Me, "Selle detaili jaoks ei leitud paari, mis mahuks valitud pingi ja tööriistade teadaolevatesse piiridesse.", "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New Form With {.Text = "Sobivad tööriistapaarid", .FormBorderStyle = System.Windows.Forms.FormBorderStyle.Sizable, .StartPosition = FormStartPosition.CenterParent, .MinimizeBox = False, .ClientSize = New Size(980, 420)}
            AppTheme.Initialize(dialog)
            Dim table As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
            For Each headerText In New String() {"Matriits", "Tempel", "Jõud t/m", "Lubatud t/m", "Pingi jõud (t)", "PL mm", "Märkus"}
                table.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = headerText, .SortMode = DataGridViewColumnSortMode.NotSortable})
            Next
            table.Columns(5).Visible = Not generalStep
            For Each suggestion In suggestions
                table.Rows.Add(suggestion.Die.ToString().Trim(), suggestion.Punch.ToString().Trim(), suggestion.TonsPerMetre.ToString("0.#", CultureInfo.CurrentCulture),
                    If(Double.IsNaN(suggestion.LimitTonsPerMetre), "—", suggestion.LimitTonsPerMetre.ToString("0.#", CultureInfo.CurrentCulture)), suggestion.RequiredTons.ToString("0.#", CultureInfo.CurrentCulture),
                    suggestion.FlatLength.ToString("0.00", CultureInfo.CurrentCulture), suggestion.Note)
            Next
            Dim useButton As New Button With {.Text = "Kasuta valitud paari", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelChoice As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim grid As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(14)}
            grid.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            grid.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
            grid.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            Dim machineName = If(String.IsNullOrWhiteSpace(SelectedMachine()), PressBrakeMachine.MachineNames(0), SelectedMachine())
            Dim basis = If(generalStep, " · hinnang suurima paindeulatuse ja paindenurga järgi.", " · tabelis olevad paarid eespool.")
            grid.Controls.Add(New Label With {.Text = machineName & basis, .AutoSize = True, .Tag = "muted"}, 0, 0)
            grid.Controls.Add(table, 0, 1)
            Dim choiceButtons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill}
            choiceButtons.Controls.Add(cancelChoice) : choiceButtons.Controls.Add(useButton)
            grid.Controls.Add(choiceButtons, 0, 2)
            dialog.Controls.Add(grid)
            dialog.AcceptButton = useButton
            dialog.CancelButton = cancelChoice
            AppTheme.Apply(dialog)
            AddHandler table.CellDoubleClick, Sub() dialog.DialogResult = DialogResult.OK
            If dialog.ShowDialog(Me) <> DialogResult.OK OrElse table.CurrentRow Is Nothing Then Return
            Dim chosen = suggestions(table.CurrentRow.Index)
            SelectTools(chosen.Die, chosen.Punch)
            RecalculateNow()
        End Using
    End Sub

    ' ---- Akna suitsutest (--bend-smoke-test): käsitsi sisestus, vigane väärtus, blokeeriv hoiatus, STEP ja nuputekstide mahtumine ----

    Friend Function RunSmokeChecks(stepFile As String, Optional plateFile As String = Nothing, Optional pdfSamples As String = Nothing) As String
        smokeRunning = True
        AutoSuggestTools = False
        Dim problems As New List(Of String)
        If bystronic Is Nothing Then LoadData()
        CloseStep()
        SetInputMode("manual")
        machineBox.SelectedIndex = 0
        SetRows(New Double() {50, 90, 100, 90, 50})
        partWidthBox.Value = 100D
        RecalculateNow()
        If current Is Nothing OrElse Not summaryFlat.Text.StartsWith("PL = ") OrElse summaryFlat.Text.Contains("—") Then problems.Add("Käsitsi U: pinnalaotust ei arvutatud (" & summaryVerdict.Text & ").")
        CheckRadiusRefresh(problems)
        flangeGrid.Rows(1).Cells("Pikkus").Value = "abc"
        RecalculateNow()
        If Not summaryVerdict.Text.Contains("Sisend puudub") OrElse flangeGrid.Rows(1).Cells("Pikkus").ErrorText = "" Then problems.Add("Vigane väärtus: olek või lahtri märge puudub (" & summaryVerdict.Text & ").")
        If outerRadiusValue.Text <> "—" Then problems.Add("Vigase sisendi järel jäi varasem välisraadius nähtavale.")
        flangeGrid.Rows(1).Cells("Pikkus").Value = "100"
        partWidthBox.Value = 5000D
        RecalculateNow()
        CheckProduction()
        If Not summaryVerdict.Text.Contains("Painutus blokeeritud") OrElse summaryVerdict.Width <= 0 Then problems.Add("Blokeeriv hoiatus ei ole nähtav (" & summaryVerdict.Text & ").")
        partWidthBox.Value = 100D
        RecalculateNow()
        ' Tundmatu äär: L 50 / x kogupikkusega 80 → x = 80.
        SetRows(New Double() {50, 90, 50})
        flangeGrid.Rows(1).Cells("Pikkus").Value = "x"
        totalBox.Text = "80"
        RecalculateNow()
        If Not summaryFlat.Text.Contains("x = 80") Then problems.Add("Tundmatu äär x: tulemus puudub (" & summaryFlat.Text & " / " & summaryVerdict.Text & ").")
        totalBox.Text = ""
        ' Sirgelt mõõdetud kaldäär: 20 sirgelt 45° all → 28,28.
        SetRows(New Double() {130, 45, 20, -45, 45})
        flangeGrid.Rows(1).Cells("Sirgelt").Value = True
        RecalculateNow()
        If Not summaryTools.Text.Contains(28.28.ToString("0.00", CultureInfo.CurrentCulture)) Then problems.Add("Sirgelt mõõt: kaldääre pikkus puudub (" & summaryTools.Text & " / " & summaryVerdict.Text & ").")
        SetRows(New Double() {50, 90, 100, 90, 50})
        RecalculateNow()
        If Not String.IsNullOrEmpty(plateFile) Then
            ImportDrawing(plateFile)
            If stepModel Is Nothing OrElse stepIsProfile OrElse stepShop Is Nothing OrElse Not exportButton.Enabled OrElse Not summaryFlat.Text.StartsWith("Lahtilaotus") Then problems.Add("Üldine STEP-lahtilaotus: tulemus puudub (" & summaryFlat.Text & " / " & summaryVerdict.Text & ").")
            If stepSolidMesh Is Nothing OrElse stepSolidMesh.Count = 0 OrElse canvas3D.QuadCount <> stepSolidMesh.Count Then problems.Add("Üldine STEP-lahtilaotus: 3D-vaates ei ole mudelit.")
            ' 1.13.12: 3D lõige ja mõõtmine mudelil.
            Dim viewProblem = canvas3D.SelfCheck()
            If viewProblem IsNot Nothing Then problems.Add(viewProblem)
            CloseStep()
            If stepSolidMesh IsNot Nothing Then problems.Add("STEP-i sulgemise järel jäi mudeli 3D alles.")
            ' Koost ja kinnine toru: lahtilaotust ei ole, mudel peab 3D-vaates olema ja teade olekuribal (ilma teateaknata).
            Dim stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(plateFile)), Path.GetFileNameWithoutExtension(plateFile))
            If File.Exists(stem & "-koost.step") Then
                ImportDrawing(stem & "-koost.step")
                If inputMode <> "solid" OrElse stepSolidMesh Is Nothing OrElse canvas3D.QuadCount = 0 OrElse exportButton.Enabled OrElse Not stepSolidNote.Contains("2 keha") Then
                    problems.Add("STEP-koost: mudelit ei näidatud 3D-s (" & inputMode & " / " & summaryVerdict.Text & ").")
                End If
                RecalculateNow()
                If canvas3D.QuadCount = 0 Then problems.Add("STEP-koost: 3D kadus ümberarvutusel.")
            End If
            If File.Exists(stem & "-toru.step") Then
                ImportDrawing(stem & "-toru.step")
                If inputMode <> "step" OrElse stepSolidMesh Is Nothing OrElse canvas3D.QuadCount = 0 OrElse exportButton.Enabled Then
                    problems.Add("STEP-toru: mudelit ei näidatud 3D-s (" & inputMode & " / " & summaryVerdict.Text & ").")
                End If
            End If
            CloseStep()
            SetInputMode("manual")
            SetRows(New Double() {50, 90, 100, 90, 50})
            RecalculateNow()
            If canvas3D.QuadCount = 0 OrElse stepSolidMesh IsNot Nothing Then problems.Add("STEP-i järel ei taastunud käsitsi sisestuse 3D.")
        End If
        If Not String.IsNullOrEmpty(stepFile) Then
            ImportDrawing(stepFile)
            If stepModel Is Nothing OrElse stepShop Is Nothing OrElse Not exportButton.Enabled Then
                problems.Add("STEP-profiil: lahtilaotust ei tekkinud (" & summaryVerdict.Text & ").")
            ElseIf Not stepLabel.Text.Contains("Tööriistad valiti joonise siseraadiuse") Then
                problems.Add("STEP-profiil: tööriistu ei valitud mudeli siseraadiuse järgi (" & stepLabel.Text & ").")
            ElseIf File.Exists(Path.ChangeExtension(stepFile, ".pdf")) AndAlso (SelectedMaterial()?.Name <> "1.4301" OrElse Not stepLabel.Text.Contains("AISI304 → 1.4301")) Then
                problems.Add("STEP-profiil: materjali ei valitud joonise PDF-i järgi (" & SelectedMaterial()?.Name & "; " & stepLabel.Text & ").")
            ElseIf flatCanvas.MarkedHoleCount <> stepShop.HoleIssues.Select(Function(issue) issue.HoleIndex).Distinct().Count() OrElse
                stepShop.HoleIssues.Any(Function(issue) Not warningLabel.Text.Contains(issue.Message)) Then
                problems.Add("STEP-profiil: paindele liiga lähedal olevad avad ei ole laotusel ega hoiatustes näha.")
            Else
                Dim originalThickness = thicknessBox.Text
                thicknessBox.Text = Fmt(stepModel.Thickness + 1)
                If exportButton.Enabled Then problems.Add("STEP: muutunud paksusega eelmise tulemuse eksport on aktiivne.")
                RecalculateNow()
                If exportButton.Enabled OrElse stepShop IsNot Nothing Then problems.Add("STEP: erineva paksusega lahtilaotus jäi aktiivseks.")
                thicknessBox.Text = originalThickness
                RecalculateNow()
                If Not exportButton.Enabled Then problems.Add("STEP: õige paksusega lahtilaotus ei taastunud.")
                If stepShop IsNot Nothing AndAlso stepIsProfile AndAlso current IsNot Nothing AndAlso current.BendCount > 0 Then
                    ShowView("flat")
                    Application.DoEvents()
                    Dim expected = Math.Min(1, current.BendCount - 1)
                    Dim line = stepShop.Pattern.MarkingLines.First(Function(mark) ProfileBendRow(mark) = expected)
                    Try
                        flatCanvas.CheckBendClick(line, expected)
                    Catch ex As InvalidOperationException
                        problems.Add(ex.Message & " (STEP)")
                    End Try
                    If flangeGrid.CurrentCell?.RowIndex <> expected OrElse flatCanvas.SelectedBend <> expected OrElse Not selectedBendLabel.Text.StartsWith("P" & (expected + 1).ToString() & " ") Then
                        problems.Add("STEP-laotuse klõps ei valinud sama painet tabelis.")
                    End If
                    ShowView("3d")
                End If
            End If
            CloseStep()
        End If
        Try
            CheckFlatDxfImport(problems)
            CheckTrayInMainWindow(problems)
            CheckSideDxfImport(problems)
            If Not String.IsNullOrEmpty(pdfSamples) Then CheckPdfBendImport(pdfSamples, problems)
            CheckAlternativeSmoke(problems)
            CheckSaveAndClear(problems)
        Catch ex As Exception
            problems.Add("Joonise import: " & ex.Message)
        End Try
        Try
            CheckPressSettingsEditor()
        Catch ex As Exception
            problems.Add("Painutuse seaded: " & ex.Message)
        End Try
        Try
            sketchButton.PerformClick()
            sketchCanvas.CheckEscapeSmoke(sketchButton)
            If DialogResult <> DialogResult.None OrElse Not sketchCanvas.Visible Then problems.Add("Esc sulges joonistusvaate.")
        Catch ex As InvalidOperationException
            problems.Add(ex.Message)
        Finally
            SetInputMode("manual")
        End Try
        Try
            AppTheme.CheckButtonLayout(Me)
            CheckSidebarLayout(problems)
            CheckKeyboardNavigation(problems)
            Dim original = Size, originalState = WindowState
            Try
                ' Salvestatud seadetest maksimeeritud aken ei muuda suurust; kitsa akna kontroll vajab tavaolekut.
                WindowState = FormWindowState.Normal
                Size = New Size(Math.Max(MinimumSize.Width, 1000), Math.Max(MinimumSize.Height, 740))
                ShowView("3d")
                Application.DoEvents()
                If Not viewPicker.Visible Then problems.Add("Kitsas aknas puudub vaate valik (aken " & ClientSize.Width.ToString() & ", vaade " & viewArea.Width.ToString() & ").")
                If sideBySideBox.Visible OrElse flatCanvas.Visible Then problems.Add("Kitsas aken peab kuvama ühe detailivaate korraga.")
                viewPicker.SelectedIndex = 2
                SelectCompactView()
                If Not flatCanvas.Visible OrElse canvas3D.Visible Then problems.Add("Kitsas aknas ei saanud laotuse vaadet valida.")
            Finally
                Size = original
                WindowState = originalState
                ShowView("3d")
            End Try
        Catch ex As InvalidOperationException
            problems.Add(ex.Message)
        End Try
        Return If(problems.Count = 0, Nothing, String.Join(" ", problems))
    End Function

    Private Function ActiveEditorControl() As Control
        Dim selected = ActiveControl
        While TypeOf selected Is ContainerControl
            selected = DirectCast(selected, ContainerControl).ActiveControl
        End While
        Return selected
    End Function

    Friend Function CheckEmbeddedEscape() As Boolean
        Return ProcessDialogKey(Keys.Escape)
    End Function

    Private Sub CheckKeyboardNavigation(problems As List(Of String))
        sketchButton.Select()
        If Not ProcessDialogKey(Keys.Tab) OrElse ActiveEditorControl() IsNot clearDetailButton Then problems.Add("Tab ei liigu joonistamiselt puhastamisele.")
        If Not ProcessDialogKey(Keys.Shift Or Keys.Tab) OrElse ActiveEditorControl() IsNot sketchButton Then problems.Add("Shift+Tab ei liigu tagasi joonistamisele.")
    End Sub

    Private Sub CheckSidebarLayout(problems As List(Of String))
        Dim original = showHelpItem.Checked
        Try
            showHelpItem.Checked = False
            If importHint.Visible OrElse manualHints.Any(Function(hint) hint.Visible) Then problems.Add("Vasaku paneeli abitekstid jäid nähtavaks.")
            showHelpItem.Checked = True
            If Not importHint.Visible OrElse manualHints.Any(Function(hint) Not hint.Visible) Then problems.Add("Vasaku paneeli abitekstid ei avanenud.")
            If sketchButton.Top <> clearDetailButton.Top Then problems.Add("Joonista ja Puhasta ei ole kõrvuti.")
            If dropArea.Right > dropArea.Parent.ClientSize.Width OrElse clearDetailButton.Right > clearDetailButton.Parent.ClientSize.Width Then problems.Add("Lohistamisala ja nupud ei mahu kaardile.")
            If Not addRowButton.Bounds.IntersectsWith(New Rectangle(0, removeRowButton.Top, removeRowButton.Left, removeRowButton.Height)) Then problems.Add("Lisa ja Eemalda ei ole kõrvuti.")
            If trayButton.Right > trayButton.Parent.ClientSize.Width Then problems.Add("Karbi mall ei mahu paneeli.")
        Finally
            showHelpItem.Checked = original
        End Try
    End Sub

    Private Sub CheckSideDxfImport(problems As List(Of String))
        Dim testFile = Path.Combine(Path.GetTempPath(), "painde-kulgvaade-" & Guid.NewGuid().ToString("N") & ".dxf")
        Try
            Dim drawing As New netDxf.DxfDocument
            For Each radius In {2D, 5D}
                drawing.Entities.Add(New netDxf.Entities.Arc(netDxf.Vector2.Zero, radius, 0, 90))
                drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(radius, 0), New netDxf.Vector2(radius, -50)))
                drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(0, radius), New netDxf.Vector2(-60, radius)))
            Next
            drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(2, -50), New netDxf.Vector2(5, -50)))
            drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(-60, 2), New netDxf.Vector2(-60, 5)))
            drawing.Save(testFile)
            ImportDrawing(testFile)
            If inputMode <> "drawing" OrElse current Is Nothing OrElse current.BendCount <> 1 OrElse thicknessBox.Text <> "3" Then
                problems.Add("Ühine import ei tuvastanud DXF-i külgvaadet.")
            End If
        Finally
            CloseStep()
            If File.Exists(testFile) Then File.Delete(testFile)
        End Try
    End Sub

    Private Sub CheckPressSettingsEditor()
        Dim testFolder = Path.Combine(Path.GetTempPath(), "press-settings-" & Guid.NewGuid().ToString("N"))
        Try
            Dim setup = CurrentSetupFromInputs()
            setup.Machine = PressBrakeMachine.Xpert150Name
            Using editor As New PressSettingsForm(testFolder, PressSettings.CreateDefault(), setup)
                editor.RunSmokeCheck()
            End Using
        Finally
            If Directory.Exists(testFolder) Then Directory.Delete(testFolder, True)
        End Try
    End Sub

    Private Sub CheckFlatDxfImport(problems As List(Of String))
        Dim testFile = Path.Combine(Path.GetTempPath(), "paindelaotus-" & Guid.NewGuid().ToString("N") & ".dxf")
        Try
            Dim drawing As New netDxf.DxfDocument
            Dim outline As New netDxf.Entities.Polyline2D(New netDxf.Vector2() {
                New netDxf.Vector2(0, 0), New netDxf.Vector2(150, 0), New netDxf.Vector2(150, 72), New netDxf.Vector2(0, 72)}, True)
            drawing.Entities.Add(outline)
            drawing.Entities.Add(New netDxf.Entities.Line(New netDxf.Vector2(45, 0), New netDxf.Vector2(45, 72)) With {.Color = netDxf.AciColor.Green})
            drawing.Save(testFile)
            ImportDrawing(testFile)
            If current Is Nothing OrElse current.BendCount <> 1 OrElse Math.Abs(current.FlatLength - 150) > 0.02 OrElse partWidthBox.Value <> 72D OrElse Not outerOption.Checked Then
                problems.Add("DXF-laotus ei täitnud välismõõte või paindejoont.")
                Return
            End If
            Dim editedLength = current.OuterSegments(0) + 10
            flangeGrid.Rows(0).Cells("Pikkus").Value = Fmt(editedLength)
            flangeGrid.Rows(0).Cells("Nurk").Value = "60"
            RecalculateNow()
            If current Is Nothing OrElse Math.Abs(current.OuterSegments(0) - editedLength) > 0.01 OrElse current.Angles(0) <> 60 Then
                problems.Add("DXF-laotuse mõõdu või nurga muutmine ei jõudnud 3D-mudeli arvutusse.")
            End If
            dirty = False
        Finally
            If File.Exists(testFile) Then File.Delete(testFile)
        End Try
    End Sub

    ' ---- STEP: 3D-mudelist lahtilaotus (DxfSorter.Core/Step; kontroll StepRegression) ----

    Private Sub LoadStep(fileName As String)
        Dim replaced = False
        Dim cornerReport = pendingStepCorners
        pendingStepCorners = Nothing
        Try
            Cursor = Cursors.WaitCursor
            Dim model = SheetMetalModel.Load(fileName, cornerReport)
            stepModel = model
            replaced = True
            stepSolidMesh = SolidPreview(model)
            stepName = System.IO.Path.GetFileNameWithoutExtension(fileName)
            stepShop = Nothing
            nameBox.Text = stepName
            stepCloseButton.Enabled = True
            Dim rolledBend = model.Bends.FirstOrDefault(Function(b) b.IsRolled)
            loadingStep = True
            Try
                stepsRow.Visible = rolledBend IsNot Nothing
                If rolledBend IsNot Nothing Then stepsBox.Value = Math.Min(stepsBox.Maximum, Math.Max(stepsBox.Minimum, StepBending.DefaultRolledSteps(rolledBend.Angle, rolledBend.InnerRadius, model.Thickness)))
                thicknessBox.Text = Math.Round(model.Thickness, 2).ToString("0.##", CultureInfo.CurrentCulture)
            Finally
                loadingStep = False
            End Try
            ApplyStepProfile()
            SetInputMode("step")
            dirty = False
            RecalculateNow()
            Dim materialNote = AutoSelectMaterial(fileName, Math.Round(model.Thickness, 2))
            If materialNote <> "" Then stepLabel.Text &= Environment.NewLine & materialNote
            ' Valtsitud osad painutatakse sammudena; tööriista raadius tuleb tavalistest painetest.
            AutoSelectToolsForRadius(model.Bends.Where(Function(b) Not b.IsRolled AndAlso Not ClosedHem.IsHem(b.Angle)).Select(Function(b) b.InnerRadius), fileName)
            ChooseBestPress(fileName)
        Catch ex As SheetMetalException
            If replaced Then CloseStep()
            ' Koost, toru või muu keha: lahti laotada ei saa, aga mudel on 3D-vaates näha koos põhjusega.
            If ShowStepSolidOnly(fileName, ex.Message) Then Return
            UiMessage.Show(Me, "Seda STEP-faili ei saa lehtmetallina lahti laotada:" & Environment.NewLine & ex.Message, "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            If replaced Then Schedule()
        Catch ex As Exception
            If replaced Then CloseStep()
            Diagnostics.ShowError(Me, "STEP-faili avamine", ex, fileName)
            If replaced Then Schedule()
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ' STEP-i enda pinnad 3D-vaatele (üldine lahtilaotus, toru, koost): kasutaja 18.12.2026, STEP-il peab pilt alati olema.
    Private stepSolidMesh As List(Of MeshQuad)
    Private stepSolidNote As String = ""

    Private stepSeenBelow As Boolean
    ' Võrk, mille pooled on praegu vahetatud (Nothing = mudeli enda järgi).
    Private turnedSolid As List(Of MeshQuad)
    Private turnedBent As List(Of MeshQuad)

    Private Shared Sub TurnSides(mesh As List(Of MeshQuad), ByRef turnedMesh As List(Of MeshQuad), turned As Boolean)
        If mesh IsNot Nothing AndAlso turned <> (mesh Is turnedMesh) Then SheetSkins.Turn(mesh)
        turnedMesh = If(turned, mesh, Nothing)
    End Sub

    Private Shared Function SolidPreview(model As SheetMetalModel) As List(Of MeshQuad)
        Try
            If model?.Solid Is Nothing Then Return Nothing
            Dim view = StepMesh.BuildSheet(model)
            Return If(view.Quads.Count = 0, Nothing, view.ViewQuads())
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Painde kontroll: STEP-i 3D-vaadet ei saanud teha", ex.Message, "")
            Return Nothing
        End Try
    End Function

    Private Function ShowStepSolidOnly(fileName As String, reason As String) As Boolean
        Dim view As StepSolidView
        Try
            view = StepMesh.Load(fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return False
        End Try
        If view.Quads.Count = 0 Then Return False
        CloseStep()
        SetRows(Array.Empty(Of Double)())
        nameBox.Text = System.IO.Path.GetFileNameWithoutExtension(fileName)
        stepSolidMesh = view.ViewQuads()
        stepSolidNote = "Seda STEP-faili ei saa lehtmetallina lahti laotada: " & reason & " 3D-vaates on mudel (" & view.Describe() & ")."
        stepLabel.Text = stepSolidNote
        Diagnostics.EventInfo("Painde kontroll: STEP ainult 3D-vaates", reason & Environment.NewLine & view.Describe(), fileName)
        SetInputMode("solid")
        ShowView("3d", view3dButton)
        dirty = False
        RecalculateNow()
        Return True
    End Function

    ' Valtsitud osa sammude arv (kõigile suure raadiusega osadele sama).
    Private Function RolledSteps() As Func(Of Double, Double, Integer)
        Dim count = CInt(stepsBox.Value)
        Return Function(angle, radius) count
    End Function

    ' STEP → äärte tabel (kui detail on profiil) või üldise lahtilaotuse režiim. Kutsutakse ka sammude arvu muutmisel.
    Private Sub ApplyStepProfile()
        If stepModel Is Nothing Then Return
        Dim reason As String = Nothing
        Dim profile = Unfolder.TryProfile(stepModel, reason, RolledSteps())
        stepIsProfile = profile IsNot Nothing
        stepConstantSection = profile IsNot Nothing AndAlso profile.IsConstantSection
        profileBendReferences = If(profile?.BendReferences, New List(Of (BendIndex As Integer, SourceStep As Integer)))
        stepRolledProfile = stepIsProfile AndAlso profile.RolledBends > 0
        stepSeenBelow = stepIsProfile AndAlso profile.IsTurned
        ' 1.41.0: tabelis ja simulatsioonis võib profiil olla teistpidi kui mudelis; 3D-detail näitab siis samu pooli samade värvidega.
        TurnSides(stepSolidMesh, turnedSolid, stepIsProfile AndAlso profile.IsTurned)
        ' Joonisest painutatud võrgu pooled tulevad joonise märgetest, mudeli põhipind võib olla joonise teine pool.
        Dim turnedBefore = turnedBent IsNot Nothing
        TurnSides(bentPreview, turnedBent, stepIsProfile AndAlso profile.IsTurned <> SheetSkins.SkinIsDrawingBottom(stepModel))
        If turnedBefore <> (turnedBent IsNot Nothing) Then drawingSimSteps = Nothing
        loadingStep = True
        Try
            If stepIsProfile Then
                ' Profiil: ääred lähevad tabelisse välismõõtudena ja arvutus käib nagu käsitsi sisestusel.
                outerOption.Checked = True
                Dim values As New List(Of Double)
                For i = 0 To profile.Flanges.Count - 1
                    values.Add(Math.Round(profile.Flanges(i).Length, 2))
                    If i < profile.Flanges.Count - 1 Then values.Add(Math.Round(profile.Flanges(i).BendAngle, 2) * If(profile.Flanges(i).Up, 1, -1))
                Next
                SetRows(values.ToArray())
                partWidthBox.Value = CDec(Math.Min(Math.Max(Math.Round(profile.Width, 1), CDbl(partWidthBox.Minimum)), CDbl(partWidthBox.Maximum)))
                stepLabel.Text = "STEP: " & stepName & " — " & (profile.Flanges.Count - 1).ToString() & " painet, paksus " & Fmt(stepModel.Thickness) & " mm. Ääred on tabelisse pandud automaatselt." &
                    If(profile.IsConstantSection, "", " Detailil on avad või väljalõiked: tegelik kontuur on lahtilaotuse pildil ja STEP-i DXF-is.") &
                    If(profile.Warnings.Count > 0, Environment.NewLine & String.Join(Environment.NewLine, profile.Warnings.Distinct()), "")
            Else
                stepLabel.Text = "STEP: " & stepName & " — üldine lahtilaotus (" & reason & "), paksus " & Fmt(stepModel.Thickness) & " mm. Äärte tabelit ja kokkupõrkekontrolli selle detaili jaoks ei kasutata; tulemus on pildi all."
            End If
        Finally
            loadingStep = False
        End Try
        ShowManualInput(stepIsProfile)
        UpdateHelpTexts()
    End Sub

    Private Sub CloseStep()
        ' Jooniselt loetud profiil: käsitsi muutmisel läheb sisend tagasi mõõtude peale.
        If inputMode = "drawing" AndAlso Not loadingStep Then
            stepLabel.Text = ""
            SetInputMode("manual")
        End If
        If stepModel Is Nothing AndAlso stepShop Is Nothing Then Return
        stepModel = Nothing
        stepShop = Nothing
        reliefBox.Visible = False
        stepIsProfile = False
        stepConstantSection = False
        stepRolledProfile = False
        profileBendReferences.Clear()
        stepsRow.Visible = False
        stepLabel.Text = ""
        stepExportButton.Enabled = False
        stepCloseButton.Enabled = False
        ShowManualInput(inputMode <> "tray")
        canvas3D.SetEmptyMessage(Nothing)
        flatCanvas.DisplayPattern(Nothing)
        If inputMode = "step" Then SetInputMode("manual")
    End Sub

    ' Profiildetail: äärte arvutuse kõrvale tegelik kontuur (avad, väljalõiked) samade mahaarvamistega.
    Private Sub ShowStepProfilePattern(setup As BendSetup)
        If stepModel Is Nothing Then Return
        Try
            stepShop = StepBending.ShopPattern(stepModel, setup, verified, RolledSteps())
            ' Kui tabelis on detail teistpidi kui mudelis, on lahtilaotus alumiselt poolelt nähtud: nooled on siis tabeliga vastupidi.
            flatCanvas.DisplayPattern(stepShop.Pattern, If(stepSeenBelow, "STEP-i lahtilaotus alumiselt poolelt", "STEP-i lahtilaotus"), rowForLine:=AddressOf ProfileBendRow)
            flatCanvas.MarkHoles(stepShop.HoleIssues.Select(Function(issue) issue.HoleIndex))
            If currentView <> "sim" Then HighlightCurrent()
            Dim stepNotes = String.Join(Environment.NewLine, stepShop.Problems.Select(Function(problem) "✖ " & problem).
                Concat(stepShop.Notes.Concat(current.Warnings).Distinct().Select(Function(note) "⚠ " & note)))
            warningLabel.Text = String.Join(Environment.NewLine, {warningLabel.Text, stepNotes}.Where(Function(line) line.Length > 0))
            machineLabel.Text = If(stepShop.MachineCheckComplete, "Pingi ja tööriistade kontroll", "Pingi kontroll osaline") &
                If(Double.IsNaN(stepShop.MaxTons), "", " · suurim paine ≈ " & Fmt(stepShop.MaxTons) & " / " & Fmt(PressBrakeMachine.ForceLimit(setup.Machine)) & " t")
            machineLabel.ForeColor = If(Not stepShop.CanBend, Color.Firebrick, If(stepShop.MachineCheckComplete, Color.ForestGreen, Color.SaddleBrown))
            stepExportButton.Enabled = True
        Catch ex As Exception
            stepShop = Nothing
            stepExportButton.Enabled = False
            flatCanvas.DisplayPattern(Nothing)
            warningLabel.Text &= If(warningLabel.Text.Length = 0, "", Environment.NewLine) &
                "⚠ STEP-i tegelikku kontuuri ei saanud lahti laotada. Näidatakse äärte põhjal arvutatud pinnalaotust. " & ex.Message
            Diagnostics.Record("Painde kontroll: STEP-i lahtilaotus", ex)
        End Try
    End Sub

    ' Mitteprofiil (painded eri suundades või valtsitud osa): lahtilaotus ja iga painde pingi kontroll ilma äärte tabelita.
    Private Sub ShowStepGeneral(setup As BendSetup)
        stepExportButton.Enabled = False
        If setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing OrElse Not (setup.Thickness > 0) Then
            ShowProblem("Vali materjal, paksus, matriits ja tempel.")
            Return
        End If
        Dim selected = If(protocolGrid.CurrentCell?.RowIndex, -1)
        ' 1.20.0: nurga leevendus on kasutaja valik (pakkumine), mitte vaikimisi muudatus.
        Dim reliefOffer = ReliefOfferActive()
        If reliefOffer Then stepModel.Corners.KeepCornerRelief = reliefBox.Checked
        stepShop = StepBending.ShopPattern(stepModel, setup, verified, RolledSteps())
        currentSetup = setup
        ShowRadius(StepToolRadius(stepShop.Bends.FirstOrDefault(Function(b) Not b.IsHem), setup), setup.Thickness)
        Dim pattern = stepShop.Pattern
        Dim sizeText = pattern.Width.ToString("0.00", CultureInfo.CurrentCulture) & " × " & pattern.Height.ToString("0.00", CultureInfo.CurrentCulture) & " mm"
        Dim flatText = If(Double.IsNaN(stepShop.FlatLength), "Lahtilaotus " & sizeText,
            "PL = " & stepShop.FlatLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm   (laius " & stepShop.AlongLength.ToString("0.00", CultureInfo.CurrentCulture) & " mm)")
        resultLabel.Text = flatText
        resultLabel.ForeColor = ForeColor
        Dim machineName = If(String.IsNullOrWhiteSpace(setup.Machine), PressBrakeMachine.MachineNames(0), setup.Machine)
        machineLabel.Text = machineName & " · " & If(Not stepShop.CanBend, "Piirang ületatud",
            If(stepShop.MachineCheckComplete, "Pingi kontroll läbitud", "Pingi kontroll osaline")) &
            If(Double.IsNaN(stepShop.MaxTons), "", " · suurim paine ≈ " & stepShop.MaxTons.ToString("0.#", CultureInfo.CurrentCulture) & " t")
        machineLabel.ForeColor = If(Not stepShop.CanBend, Color.Firebrick, If(stepShop.MachineCheckComplete, Color.ForestGreen, Color.SaddleBrown))
        Dim lines As New List(Of String)
        For i = 0 To stepShop.Bends.Count - 1
            Dim bend = stepShop.Bends(i)
            lines.Add("Paine " & (i + 1).ToString() & " · " & Fmt(bend.Angle) & "° " & If(bend.Up, "üles", "alla") & If(bend.IsHem, " · kinnipressitud tagasipööre", "") &
                " · STEP " & RadiusPairText(bend.Radius, stepModel.Thickness) & " · pikkus " & bend.Length.ToString("0.#", CultureInfo.CurrentCulture) & " mm" &
                If(bend.IsRolled AndAlso bend.Steps <= 1, ", valtsitud", If(bend.Steps > 1, ", " & bend.Steps.ToString() & " sammu à " & Fmt(bend.Angle / bend.Steps) & "°", "") & ", mahaarv. " & bend.Deduction.ToString("0.00", CultureInfo.CurrentCulture) & " (" & bend.Source & ")" & If(Double.IsNaN(bend.RequiredTons), "", ", ≈ " & bend.RequiredTons.ToString("0", CultureInfo.CurrentCulture) & " t")))
        Next
        detailLabel.Text = String.Join(Environment.NewLine, lines)
        If drawingBendPanel.Visible Then FillDrawingBendGrid()
        warningLabel.Text = String.Join(Environment.NewLine, stepShop.Problems.Select(Function(w) "✖ " & w).Concat(stepShop.Notes.Select(Function(w) "⚠ " & w)))
        If reliefOffer AndAlso Not reliefBox.Checked Then
            warningLabel.Text = String.Join(Environment.NewLine, {warningLabel.Text, "⚠ " & ReliefOfferText()}.Where(Function(line) line.Length > 0))
            OfferCornerRelief()
        End If
        ShowRowResults(Nothing)
        If bentPreview IsNot Nothing Then
            ' Pinnalaotuse joonisest painutatud detail: 3D-vaade tuleb painutatud võrgust (BendCheckForm.DrawingFlat).
            canvas3D.SetEmptyMessage(Nothing)
            canvas3D.Display(bentPreview)
        Else
            canvas3D.SetEmptyMessage("STEP-i üldise lahtilaotuse korral 3D-vaadet ei ole. Tulemus on all: tööriistad, PL ja painded.")
            TagStepBends()
            canvas3D.Display(stepSolidMesh)
        End If
        canvas3D.SetLabels(Nothing, Nothing)
        flatCanvas.DisplayPattern(pattern, rowForLine:=Function(bendLine) stepShop.Bends.FindIndex(Function(bend) bend.Index = bendLine.BendIndex))
        flatCanvas.MarkHoles(stepShop.HoleIssues.Select(Function(issue) issue.HoleIndex))
        If bentPreview IsNot Nothing Then
            ClearSimulation("Simulatsioon: painutamise järjekord 3D-s (kokkupõrkeid tööriistadega ei kontrollita).")
            If currentView = "sim" AndAlso IsDrawingSimMode() Then StartDrawingSim()
        Else
            ' 1.24.0: mitmes suunas painutatud STEP-detail painutatakse 3D-s mudeli enda pindadega (BendCheckForm.DrawingFlat, SolidFold).
            EnsureStepFold()
            drawingSimSteps = Nothing
            If HasStepFold() Then
                ClearSimulation("Simulatsioon: painutamise järjekord 3D-s (kokkupõrkeid tööriistadega ei kontrollita).")
                If currentView = "sim" AndAlso IsDrawingSimMode() Then StartDrawingSim()
            Else
                ClearSimulation("Simulatsiooni ei saa selle detaili kohta näidata: " & If(stepFoldProblem = "", "mudeli pindu ei saanud 3D-s näidata.", stepFoldProblem))
            End If
        End If
        Dim generalRows As New List(Of BendProtocolRow)
        For i = 0 To stepShop.Bends.Count - 1
            Dim bend = stepShop.Bends(i)
            Dim bendLabel = "Paine " & (i + 1).ToString() & ":"
            generalRows.Add(New BendProtocolRow With {.Number = i + 1, .Angle = bend.Angle, .Up = bend.Up, .Deduction = bend.Deduction, .Source = bend.Source & If(bend.Steps > 1, " (" & bend.Steps.ToString() & " sammu)", ""), .RequiredTons = bend.RequiredTons,
                .TonsPerMetre = If(bend.Length > 0, bend.RequiredTons / bend.Length * 1000, Double.NaN), .Allowed = Not stepShop.Problems.Any(Function(p) p.StartsWith(bendLabel)), .MachineCheckComplete = stepShop.MachineCheckComplete})
        Next
        FillProtocol(generalRows)
        If selected >= 0 AndAlso selected < generalRows.Count Then protocolGrid.CurrentCell = protocolGrid.Rows(selected).Cells(0)
        HighlightCurrent()
        ' 1.28.1: joonise hoiatused (paksust ei leitud, mitu mõõtkava) ka üksikasjade loendis; otsuse reale paneb need ShowSummary.
        Dim drawingAlert = DrawingAlertText()
        If drawingAlert <> "" Then warningLabel.Text = String.Join(Environment.NewLine, {"⚠ " & drawingAlert, warningLabel.Text}.Where(Function(line) line.Length > 2))
        ShowSummary(setup, flatText, stepShop.CanBend, stepShop.Problems, stepShop.MachineCheckComplete,
                    If(OperatorNote(stepShop.Notes), If(stepShop.MachineCheckComplete, Nothing, stepShop.Notes.FirstOrDefault())))
        exportButton.Enabled = True
    End Sub

    ' ---- Simulatsioon: painutusjärjekord ja kokkupõrked tööriistadega (DxfSorter.Core/Bending/BendSimulation) ----

    Private Sub ClearSimulation(message As String)
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        simPlan = Nothing
        simTools = Nothing
        simOrientationButton.Enabled = False
        simState = SimulationState.NotRun
        simNote = message
        simLabel.Text = message
        simLabel.ForeColor = Color.Gray
        simCanvas.Display(Nothing, message)
        RefreshOrderStrip()
    End Sub

    Private Sub Simulate(setup As BendSetup)
        Try
            If current.BendCount = 0 Then
                ClearSimulation("")
                Return
            End If
            If Not PressBrakeMachine.SupportsSimulation(setup.Machine) Then
                ClearSimulation(setup.Machine & " kokkupõrkemudel puudub.")
                Return
            End If
            If stepRolledProfile Then
                ClearSimulation("Simulatsiooni ei tehta, kui suure raadiusega osa on jagatud sammudeks.")
                Return
            End If
            If current.BendCount > BendSimulation.MaxBends Then
                ClearSimulation("Simulatsioon: kuni " & BendSimulation.MaxBends.ToString() & " painet.")
                Return
            End If
            If toolContours Is Nothing Then toolContours = BendTools.LoadDefault(userFolder)
            If toolContours.FindDie(setup.Die.Name) Is Nothing OrElse toolContours.FindPunch(setup.Punch.Name) Is Nothing Then
                ClearSimulation("Simulatsioon: selle tööriista kontuuri ei ole andmetes.")
                Return
            End If
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            simTools = OrientedSimulationTools(setup)
            simOrientationButton.Enabled = True
            ' 1.17.0: kasutaja määratud järjekord kontrollitakse samamoodi; automaatset siis ei otsita.
            Dim ownOrder = ActiveOrder(current.BendCount)
            simPlan = If(ownOrder Is Nothing, BendSimulation.FindOrder(current, simTools), BendSimulation.CheckOrder(current, simTools, ownOrder))
            Dim nativeMachine = toolContours.MachineModel
            Dim nativePackage = xpert320Data IsNot Nothing AndAlso bystronic Is xpert320Data
            Dim varyingSection = stepModel IsNot Nothing AndAlso Not stepConstantSection
            Dim changedOrientation = IsReversed(setup, True) OrElse IsReversed(setup, False)
            Dim needsMachineCheck = Not simTools.PunchContourMatches OrElse nativePackage OrElse changedOrientation
            If changedOrientation Then warningLabel.Text &= Environment.NewLine & "⚠ Kontrolli pööratud tööriista kinnitust ja suunda pingis."
            If nativeMachine IsNot Nothing Then
                detailLabel.Text &= Environment.NewLine & "BySofti masina teljed: " & nativeMachine.DescribeAxes()
                If simTools.Machine Is Nothing Then
                    warningLabel.Text &= Environment.NewLine & "⚠ Tööriistade ühenduspunktid puuduvad. Simulatsioon kasutab ligikaudset tala ja lauda."
                End If
            End If
            If simPlan.Feasible Then
                Dim moves = New List(Of String)
                If simPlan.Flips > 0 Then moves.Add(simPlan.Flips.ToString() & " ümberpööramist")
                If simPlan.Turns > 0 Then moves.Add(simPlan.Turns.ToString() & " otsa vahetust")
                simLabel.Text = If(ownOrder Is Nothing, "Painutusjärjekord: ", "Sinu järjekord: ") & String.Join(" → ", simPlan.Order.Select(Function(b) "P" & (b + 1).ToString())) &
                    If(moves.Count > 0, " (" & String.Join(", ", moves) & ")", "") &
                    If(varyingSection, " · kontrollitud ühel ristlõikel", "")
                simLabel.ForeColor = If(needsMachineCheck, Color.SaddleBrown, Color.ForestGreen)
                simState = If(needsMachineCheck, SimulationState.NotRun, SimulationState.Feasible)
                simNote = If(Not simTools.PunchContourMatches, "Templi " & setup.Punch.Name.Trim() & " kontuur ja raadius ei klapi. Kokkupõrge vajab pingi kontrolli.",
                    If(changedOrientation, "Pööratud tööriista kinnitus ja paigutus vajavad pingi kontrolli.",
                       If(nativePackage, "BySofti ristlõike mudel: Y/R/Z telgede asendid ja tööjärjekord vajavad pingi kontrolli.", "")))
                simIndex = simPlan.Steps.Count - 1
                simFraction = 1
            Else
                If BendSimulation.RestsOnAssumptions(simPlan) Then
                    Dim punchData = Not simTools.PunchContourMatches AndAlso simPlan.Failures.Any(Function(f) f.Element = SimElement.Punch)
                    simLabel.Text = If(punchData, "Simulatsioon: templiga kokkupõrget ei saa kontrollida — templi " & setup.Punch.Name.Trim() &
                        " kontuur tööriistaandmetes ei vasta selle raadiusele. Kontrolli pingis.", "Simulatsioon: " & simPlan.Message)
                    simLabel.ForeColor = Color.DarkOrange
                    simState = SimulationState.NotRun
                    simNote = If(Not simTools.PunchContourMatches AndAlso simPlan.Failures.Any(Function(f) f.Element = SimElement.Punch),
                        "Templi " & setup.Punch.Name.Trim() & " kontuur tööriistaandmetes ei vasta templi raadiusele: templiga kokkupõrget ei saa kontrollida. Kontrolli pingis.",
                        If(needsMachineCheck, "Masinafaili ristlõike järgi on võimalik takistus. Võrdle asendit BySoftis.",
                        "Simulatsioon peatus oletusliku tala, laua või tagapiirde mõõdu juures."))
                Else
                    simLabel.Text = If(ownOrder Is Nothing, "Simulatsioon: ", "Sinu järjekord ei sobi: ") & simPlan.Message
                    simLabel.ForeColor = Color.Firebrick
                    simState = SimulationState.Infeasible
                    simNote = simPlan.Message
                    AddSimulationFindings()
                End If
                simIndex = simPlan.Steps.Count
                simFraction = 1
            End If
            DrawSimulation()
        Catch ex As Exception
            ClearSimulation("Simulatsiooni ei saanud teha: " & ex.Message)
            Diagnostics.Record("Painde kontroll: simulatsioon", ex)
        End Try
    End Sub

    ' Simulatsiooni takistus üksikasjade alla: mis põrkab, millega, kus, kuidas detail on pingis, lahendus.
    Private Sub AddSimulationFindings()
        If simPlan Is Nothing OrElse simPlan.Failures.Count = 0 Then Return
        Dim failure = simPlan.Failures(0)
        Dim lines = {"✖ Simulatsioon: " & failure.Text}.Concat(failure.Details.Select(Function(line) "    • " & line))
        warningLabel.Text = String.Join(Environment.NewLine, {warningLabel.Text}.Concat(lines).Where(Function(line) line <> ""))
        UpdateDetailsToggle()
    End Sub

    ' 1.13.32 (jõudlus esitamisel): sammu selgitusread arvutatakse üks kord sammu kohta, mitte iga kaadri juures.
    Private simStepLinesFor As SimStep
    Private simStepLinesResult As FlatResult
    Private simStepLinesText As String = ""

    Private Sub DrawSimulation()
        Try
            If inputMode = "tray" Then
                DrawTraySimulation()
                Return
            End If
            If simPlan Is Nothing OrElse simTools Is Nothing OrElse current Is Nothing Then Return
            Dim total = simPlan.Steps.Count
            If simIndex >= total AndAlso simPlan.Failures.Count > 0 Then
                ' Teostamatu: näita esimest paindet, mida teha ei saa, kokkupõrke nurga juures.
                Dim failure = simPlan.Failures(0)
                ' Esitamisel liigub paine takistuseni (simFraction 0…1), muidu näidatakse takistuse nurka.
                Dim view = BendSimulation.FrameAtFailure(current, simTools, simPlan, failure, Math.Clamp(simFraction, 0, 1))
                ShowPressFrame(view, failure.Report, failure.BendIndex)
                ' Takistatud paine märgitakse ka 3D-vaates ja lahtilaotusel.
                If currentView = "sim" Then ShowBendSelection(failure.BendIndex)
                Return
            End If
            If total = 0 Then
                simCanvas.Display(Nothing, simPlan.Message)
                Return
            End If
            Dim index = Math.Min(Math.Max(simIndex, 0), total - 1)
            Dim planned = simPlan.Steps(index)
            ' Esitamise ajatelg (BendSequence): enne painet tempel laskub, paine algab ja lõpeb sujuvalt, pärast pausi tempel tõuseb.
            Dim frame = BendSimulation.Frame(current, simTools, simPlan, index, BendSequence.SequenceBendProgress(simFraction))
            Dim lift = BendSequence.SequencePunchLift(simFraction, BendSequence.PunchOpenHeight(frame))
            If lift > 0 Then frame = BendSequence.RaisedFrame(frame, lift)
            If simStepLinesFor IsNot planned OrElse simStepLinesResult IsNot current Then
                simStepLinesText = String.Join(Environment.NewLine, BendSimulation.StepLines(current, planned).Select(Function(line) "• " & line))
                simStepLinesFor = planned
                simStepLinesResult = current
            End If
            Dim stepText = "Samm " & (index + 1).ToString() & "/" & total.ToString() & " · P" & (planned.BendIndex + 1).ToString() &
                " · lõppnurk " & Fmt(planned.Angle) & "° · käik " & Fmt(planned.SweepAngle) & "° (" &
                If(planned.UsesTableSpringBack, "BySofti tagasivetrumine", "hinnang") & ")" & Environment.NewLine &
                "Tagapiire " & Fmt(planned.GaugeDistance) & " mm" &
                If(frame.GaugeAxis.HasValue, " · X " & Fmt(frame.GaugeAxis.GetValueOrDefault()) & " mm", "") &
                If(planned.FlipNeeded, " · ↻ pööra detail ümber", "") & If(planned.TurnNeeded, " · ↔ vaheta otsad", "") & Environment.NewLine &
                simStepLinesText
            ShowPressFrame(frame, stepText, planned.BendIndex)
            If currentView = "sim" Then ShowBendSelection(planned.BendIndex)
        Catch ex As Exception
            simCanvas.Display(Nothing, "Simulatsiooni kaadrit ei saanud joonistada: " & ex.Message)
        Finally
            ' 1.13.32: esitamise ajal uuendatakse riba ainult sammu või plaani muutumisel (BendCheckForm.SimulationView).
            RefreshOrderStripForFrame()
        End Try
    End Sub

    ' Parema ala vaade: "3d" (ka külgvaade), "flat", "sim" või "sketch". activeButton = esile tõstetav vaatenupp.
    Private Sub ShowView(mode As String, Optional activeButton As Button = Nothing)
        If inputMode = "pdf-layout" Then
            mode = "flat"
            activeButton = viewFlatButton
        End If
        currentView = mode
        ' Pinnalaotuse joonisest painutatud detail: simulatsioon on 3D-vaates (BendCheckForm.DrawingFlat).
        Dim drawingSim = mode = "sim" AndAlso IsDrawingSimMode()
        ' 1.26.0: kui pingi simulatsiooni ega 3D-voltimist ei ole, näitab Simulatsiooni vaade detaili ennast koos põhjusega (SimulationView).
        Dim partOnly = mode = "sim" AndAlso Not drawingSim AndAlso SimShowsPartOnly()
        simScenePicker.Visible = Not drawingSim AndAlso Not partOnly
        simOrientationButton.Visible = Not drawingSim AndAlso Not partOnly
        simShowButton.Visible = Not drawingSim AndAlso Not partOnly
        simOrientationButton.Enabled = simTools IsNot Nothing
        simCanvas.Visible = mode = "sim" AndAlso Not drawingSim AndAlso Not partOnly
        sketchCanvas.Visible = mode = "sketch"
        canvas3D.Visible = mode = "3d" OrElse drawingSim OrElse partOnly
        simPanel.Visible = mode = "sim"
        sketchPanel.Visible = mode = "sketch"
        protocolPanel.Visible = mode = "protocol"
        If activeButton Is Nothing Then activeButton = If(mode = "3d", view3dButton, If(mode = "flat", viewFlatButton, If(mode = "sim", viewSimButton, If(mode = "protocol", viewProtocolButton, Nothing))))
        Select Case mode
            Case "sketch" : mainViewTitle.Text = "Joonistus"
            Case "sim" : mainViewTitle.Text = "Simulatsioon"
            Case "protocol" : mainViewTitle.Text = "Paindeprotokoll"
            Case Else : mainViewTitle.Text = If(activeButton Is viewSideButton, "Külgvaade", "3D-detail")
        End Select
        mainViewTitle.Text = UiText.Translate(mainViewTitle.Text)
        viewPicker.SelectedIndex = If(mode = "3d", If(activeButton Is viewSideButton, 1, 0), If(mode = "flat", 2, If(mode = "sim", 3, -1)))
        For Each viewButton In New Button() {view3dButton, viewSideButton, viewFlatButton, viewSimButton, viewProtocolButton}
            MarkActive(viewButton, viewButton Is activeButton)
        Next
        UpdateViewArea()
        If mode <> "sim" Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            canvas3D.SetOverlay(Nothing)
            If HasDrawingPreview() Then
                canvas3D.Display(bentPreview)
            ElseIf HasStepFold() Then
                canvas3D.Display(stepSolidMesh)
            End If
        ElseIf drawingSim Then
            StartDrawingSim()
        ElseIf partOnly Then
            ShowPartOnlySim()
        Else
            DrawSimulation()
        End If
        selectedBendLabel.Visible = mode <> "sketch" AndAlso Not tightView AndAlso selectedBendLabel.Text.Length > 0
        If mode = "3d" OrElse mode = "flat" Then HighlightCurrent()
        If mode = "sketch" Then sketchCanvas.Focus()
        RefreshOrderStrip()
    End Sub

    ' Visand → äärte tabel: kuju ja nurgad joonisest, mõõdud kirjutab kasutaja tabelis üle.
    Private Sub FinishSketch()
        Dim flanges = sketchCanvas.Flanges()
        If flanges.Count < 2 Then
            UiMessage.Show(Me, "Joonista vähemalt kaks äärt ning vali 'Kanna tabelisse'.", "Painde kontroll", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If Not ConfirmDiscard("Kas asendan need visandiga?") Then Return
        CloseStep()
        dirty = True
        Dim values As New List(Of Double)
        For i = 0 To flanges.Count - 1
            values.Add(flanges(i).Length)
            If i < flanges.Count - 1 Then values.Add(flanges(i).BendAngle * If(flanges(i).Up, 1, -1))
        Next
        outerOption.Checked = True
        SetRows(values.ToArray())
        SetInputMode("manual")
        ShowView("3d", viewSideButton)
        canvas3D.SetView(0, 0)
        RecalculateNow()
        If flangeGrid.Rows.Count > 0 Then
            flangeGrid.CurrentCell = flangeGrid.Rows(0).Cells("Pikkus")
            flangeGrid.Focus()
        End If
    End Sub

    Private Sub StepSimulation(delta As Integer)
        If currentView = "sim" AndAlso IsDrawingSimMode() Then
            StepDrawingSim(delta)
            Return
        End If
        If simPlan Is Nothing OrElse simPlan.Steps.Count = 0 Then Return
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        Dim last = simPlan.Steps.Count - If(simPlan.Feasible, 1, 0)
        simIndex = Math.Min(Math.Max(simIndex + delta, 0), last)
        simFraction = 1
        DrawSimulation()
    End Sub

    Private Sub PlaySimulation()
        If currentView = "sim" AndAlso IsDrawingSimMode() Then
            PlayDrawingSim()
            Return
        End If
        If simPlan Is Nothing OrElse (simPlan.Steps.Count = 0 AndAlso simPlan.Failures.Count = 0) Then Return
        If simTimer.Enabled Then
            simTimer.Stop()
            simPlayButton.Text = "▶ Esita"
            simCanvas.Invalidate()
            Return
        End If
        ' 1.41.0: lõpus olles algab esitus algusest, muidu läheb samast kohast edasi (peatatud või esitusribal valitud koht).
        If SimAtEnd() Then
            simIndex = 0
            ' Profiilil algab samm templi laskumisega (negatiivne ajatelg); karbi kaadrid algavad nurgast 0 nagu enne.
            simFraction = If(inputMode = "tray", 0, -BendSequence.SequenceLeadIn)
        End If
        simPlayButton.Text = "■ Peata"
        simClock.Restart()
        simTimer.Start()
        DrawSimulation()
    End Sub

    Private Sub AdvanceSimulation()
        If IsDrawingSimMode() Then
            AdvanceDrawingSim()
            Return
        End If
        If simPlan Is Nothing OrElse (simPlan.Steps.Count = 0 AndAlso simPlan.Failures.Count = 0) Then
            simTimer.Stop()
            Return
        End If
        Dim tray = inputMode = "tray"
        Dim drawnIndex = simIndex
        Dim drawnPhase = SimStillPhase(tray)
        simFraction += 0.04 * simScrub.Speed * SimTickRatio()
        ' Profiil: paus lõppnurgas ja templi tõus (BendSequence ajatelg); karp: lühike paus nagu enne.
        If simFraction >= If(tray, 1.3, 1 + BendSequence.SequenceHold + BendSequence.SequenceLeadOut) Then
            ' Siis järgmine samm. Teostamatu plaani viimane samm on takistus: paine liigub kokkupõrkeni.
            Dim lastIndex = simPlan.Steps.Count - If(simPlan.Feasible OrElse simPlan.Failures.Count = 0, 1, 0)
            If simIndex >= lastIndex Then
                simFraction = 1
                simTimer.Stop()
                simPlayButton.Text = "▶ Esita"
            Else
                simIndex += 1
                simFraction = If(tray, 0, -BendSequence.SequenceLeadIn)
            End If
        End If
        Dim shown = simFraction
        If tray Then simFraction = Math.Min(simFraction, 1)
        ' 1.13.32 (jõudlus): seisvat kaadrit (paus lõppnurgas) ei joonistata uuesti. Eelmine kaader on juba ekraanil; kui samm on sama
        ' ja pilti määrav ajatelje punkt ei muutunud, jääb see alles. Taimeri peatumisel joonistatakse alati.
        If Not simTimer.Enabled OrElse drawnIndex <> simIndex OrElse drawnPhase <> SimStillPhase(tray) Then DrawSimulation()
        simFraction = shown
    End Sub

    ' Ajatelje punkt, millest kaadri pilt sõltub: karbil ja takistuse kaadril kuni 1 (edasi sama pilt), profiilil on pausi ajal
    ' (1 … 1 + SequenceHold) paine lõppnurgas ja tempel all, seega sama pilt.
    Private Function SimStillPhase(tray As Boolean) As Double
        If simPlan Is Nothing Then Return simFraction
        Dim obstruction = simIndex >= simPlan.Steps.Count AndAlso simPlan.Failures.Count > 0
        If tray OrElse obstruction Then Return Math.Min(simFraction, 1)
        Return If(simFraction >= 1 AndAlso simFraction <= 1 + BendSequence.SequenceHold, 1.0, simFraction)
    End Function

    ' Üks ekspordinupp. 1.13.39 (kasutaja 21.12.2026: "see peab alati olema tegelik kontuur"): kui on STEP-i/joonise/karbi tegelik kontuur,
    ' salvestatakse see ilma küsimata; mõõtudest tuletatud ristkülik ainult siis, kui tegelikku kontuuri ei ole.
    Private Sub ExportAny(sender As Object, e As EventArgs)
        If ProgramWithoutContour() Then Return
        If loadedBlank IsNot Nothing Then
            ' Jooniselt loetud laotus: alati joonise enda lõikekontuur (avad ja kaared).
            ExportBlank()
            Return
        End If
        Dim isTray = inputMode = "tray"
        If isTray Then
            If Not trayGrid.EndEdit() Then Return
            RecalculateNow()
        End If
        If Not isTray AndAlso pdfLayout Is Nothing AndAlso stepShop IsNot Nothing AndAlso stepShop.CornersMissing Then
            UiMessage.Show(Me, "Kandiku nurgasälke ei saanud lahtilaotuses joonise järgi taastada: seda lahtilaotust ei salvestata. Lõika joonise laotuse järgi.",
                            "Lahtilaotuse DXF", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Dim contour = If(isTray, trayPattern, If(pdfLayout, stepShop?.Pattern))
        Dim hasContour = contour IsNot Nothing AndAlso contour.Contours.Count > 0
        Dim hasProfile = current IsNot Nothing AndAlso currentSetup IsNot Nothing
        If Not hasContour AndAlso Not hasProfile Then Return
        Dim useContour = hasContour
        Try
            Dim includeMarkings = markingsBox.Checked
            Dim baseName = If(String.IsNullOrWhiteSpace(nameBox.Text), If(stepName = "", "painutus", stepName), nameBox.Text)
            Dim suggested = If(useContour, StepFlatExport.FileNameFor(baseName, contour),
                               FlatPatternExport.FileNameFor(baseName, currentSetup.Thickness, current.FlatLength))
            Dim written = AskDxfTarget(suggested)
            If written Is Nothing Then Return
            Using operation = Diagnostics.BeginOperation("Painde kontroll: DXF", "Fail=" & written)
                If useContour Then
                    SaveDxfTo(written, Function(folder) If(trayDrawing IsNot Nothing, trayDrawing.Export(folder, baseName, includeMarkings),
                        StepFlatExport.Export(contour, folder, baseName, includeMarkings)))
                    operation.Complete("Fail=" & written & Environment.NewLine & "Liik=" & If(isTray, "Karbi kontuur", If(pdfLayout IsNot Nothing, "PDF-laotus", "STEP-i tegelik kontuur")) &
                        Environment.NewLine & "Painded=" & contour.BendLines.Count.ToString() & Environment.NewLine & "Mõõt=" & Fmt(contour.Width) & "x" & Fmt(contour.Height))
                Else
                    SaveDxfTo(written, Function(folder) FlatPatternExport.Export(current, CDbl(partWidthBox.Value), folder, baseName, currentSetup.Thickness, includeMarkings))
                    operation.Complete(String.Join(Environment.NewLine, New String() {
                        "Fail=" & written, "Liik=ristkülik mõõtudest", "Materjal=" & currentSetup.Material.Name, "Paksus=" & Fmt(currentSetup.Thickness), "Matriits=" & currentSetup.Die.Name, "Tempel=" & currentSetup.Punch.Name,
                        "Välismõõdud=" & String.Join("+", current.OuterSegments.Select(AddressOf Fmt)), "Pinnalaotus=" & Fmt(current.FlatLength),
                        "Painded=" & String.Join(" | ", current.Bends.Select(Function(b) Fmt(b.BendAngle) & "° " & Fmt(b.Deduction) & " (" & BendCalculator.SourceText(b.Source) & ")"))}))
                End If
                ShowSavedDxf(written)
            End Using
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Lahtilaotuse DXF-i salvestamine", ex, lastFolder)
        End Try
    End Sub

    ' Väike aken: tegelik pinnalaotus (eeltäidetud), kes ja märkus → kinnitatud.csv.
    Private Sub AddVerified(sender As Object, e As EventArgs)
        If current Is Nothing OrElse currentSetup Is Nothing Then Return
        Using dialog As New Form With {.Text = "Lisa kinnitatud tulemus", .FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog, .StartPosition = FormStartPosition.CenterParent, .MinimizeBox = False, .MaximizeBox = False, .AutoSize = True, .AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink, .Padding = New Padding(16)}
            AppTheme.Initialize(dialog)
            Dim flatBox As New NumericUpDown With {.Minimum = 0.01D, .Maximum = 100000, .DecimalPlaces = 2, .Value = CDec(Math.Round(current.FlatLength, 2)), .Width = 120}
            Dim whoBox As New TextBox With {.Width = 200}
            Dim noteBox As New TextBox With {.Width = 300}
            Dim saveButton As New Button With {.Text = "Salvesta", .AutoSize = True, .DialogResult = DialogResult.OK, .Tag = "primary"}
            Dim cancelDialog As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
            Dim panel As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False}
            panel.Controls.Add(New Label With {.Text = currentSetup.Material.Name & " " & Fmt(currentSetup.Thickness) & " mm, " & currentSetup.Die.Name & ", " & currentSetup.Punch.Name & Environment.NewLine & "Välismõõdud " & String.Join(" + ", current.OuterSegments.Select(AddressOf Fmt)) & " mm", .AutoSize = True})
            panel.Controls.Add(Row("Pinnalaotus, mis sobis (mm):", flatBox))
            panel.Controls.Add(Row("Kes:", whoBox))
            panel.Controls.Add(Row("Märkus:", noteBox))
            Dim actions As New FlowLayoutPanel With {.AutoSize = True}
            actions.Controls.Add(saveButton) : actions.Controls.Add(cancelDialog)
            panel.Controls.Add(actions)
            dialog.Controls.Add(panel)
            dialog.AcceptButton = saveButton
            dialog.CancelButton = cancelDialog
            AppTheme.Apply(dialog)
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Dim record As New VerifiedRecord With {
                    .Date = DateTime.Today, .Material = currentSetup.Material.Name, .Thickness = currentSetup.Thickness,
                    .DieWidth = currentSetup.Die.OpeningWidth, .DieRadius = currentSetup.Die.OpeningRadius, .PunchRadius = currentSetup.Punch.Radius,
                    .DieName = currentSetup.Die.Name, .PunchName = currentSetup.Punch.Name,
                    .Mode = If(innerOption.Checked, DimensionMode.Inner, DimensionMode.Outer), .Segments = currentFlanges.Select(Function(f) f.Length).ToArray(),
                    .Angles = Enumerable.Range(0, currentFlanges.Count - 1).Select(Function(i) If(currentFlanges(i).Up, 1, -1) * currentFlanges(i).BendAngle).ToArray(),
                    .FlatLength = CDbl(flatBox.Value), .Who = whoBox.Text, .Note = noteBox.Text, .Machine = If(currentSetup.Machine, "")}
                Dim fileName = Path.Combine(userFolder, VerifiedBends.FileName)
                VerifiedBends.Append(fileName, record)
                Diagnostics.EventInfo("Painde kinnitus lisatud", VerifiedBends.FormatLine(record) & Environment.NewLine & "Tabeli järgi pinnalaotus=" & Fmt(current.OuterSegments.Sum() - current.TableValues.Sum(Function(b) b.Deduction)), fileName)
                verified = VerifiedBends.Load(fileName)
                dirty = False
                UpdateDataSources()
                RecalculateNow()
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Kinnituse salvestamine", ex)
            End Try
        End Using
    End Sub
End Class
