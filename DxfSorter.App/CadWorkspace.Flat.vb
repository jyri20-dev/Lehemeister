Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

' 1.25.0 (kasutaja 23.12.2026, pilt oma 2D CAD-i aknast: "2D võiks olla nagu mul see on mis pildi andsin"): Joonestuse 2D vaade.
' Sama CADability mudel mis 3D vaates, aga paigutus on nagu tavalises 2D joonestusprogrammis: must lõuend punaste telgedega,
' üleval joonistusnupud (punkt, joon, horisontaal- ja vertikaaljoon, ristkülik, ring, kaar, tekst, nurgad), vasakul abijoonte ja
' ringide tulp, paremal paneel "Muuda" (nihuta, pööra, skaleeri, peegelda, värv, joonetüüp, raadius, läbimõõt), all haaramine,
' suum ja mõõdud ning kõige all käsurida ("Käsk?"). Ikoonid on CADability enda nupupildid (MIT, ButtonImages), käsud tema MenuId-d.
Partial Friend NotInheritable Class CadWorkspace
    Private draftStyle As Boolean
    Private ReadOnly drawBar As New ToolStrip With {.Dock = DockStyle.Top, .GripStyle = ToolStripGripStyle.Hidden, .ImageScalingSize = New Size(24, 22),
        .ShowItemToolTips = True, .Visible = False, .Padding = New Padding(6, 2, 6, 2)}
    Private ReadOnly sideBar As New ToolStrip With {.Dock = DockStyle.Left, .GripStyle = ToolStripGripStyle.Hidden, .ImageScalingSize = New Size(24, 22),
        .LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow, .ShowItemToolTips = True, .Visible = False, .Padding = New Padding(2, 4, 2, 4)}
    Private ReadOnly bottomBar As New ToolStrip With {.Dock = DockStyle.Bottom, .GripStyle = ToolStripGripStyle.Hidden, .ImageScalingSize = New Size(24, 22),
        .ShowItemToolTips = True, .Visible = False, .Padding = New Padding(6, 2, 6, 2)}
    Private ReadOnly lineTypeBox As New ToolStripComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .AutoSize = False, .Width = 150,
        .ToolTipText = "Joonetüüp, millega uued jooned tehakse."}
    Private modifyPanel As Panel
    Private colourSwatch As Panel
    Private lineTypeCaption As Label
    ' Nupp ja selle CADability käsk: ikoon võetakse käsu järgi (varuks pildi number), sees/väljas olek küsitakse CADabilitylt.
    Private ReadOnly iconItems As New List(Of (Item As ToolStripItem, MenuId As String, Spare As Integer, Aux As Boolean))
    Private ReadOnly iconButtons As New List(Of (Item As Button, MenuId As String, Spare As Integer))
    Private ReadOnly stateItems As New List(Of (Item As ToolStripButton, MenuId As String))
    Private iconsAssigned As Boolean
    Private hookedView As CADability.ModelView
    Private fillingLineTypes As Boolean
    Private lastStateCheck As Date
    Private Const FlatPrompt As String = "Käsk?"

    ' ---------- nupuribad ----------

    Private Function BarButton(bar As ToolStrip, caption As String, menuId As String, spare As Integer, Optional run As Action = Nothing,
                               Optional aux As Boolean = False) As ToolStripButton
        Dim item As New ToolStripButton(caption) With {.DisplayStyle = ToolStripItemDisplayStyle.Text, .AutoToolTip = True, .Margin = New Padding(1)}
        If run IsNot Nothing Then
            AddHandler item.Click, Sub() run()
        ElseIf aux Then
            AddHandler item.Click, Sub() RunAuxCommand(menuId, caption)
        Else
            AddHandler item.Click, Sub() RunFlatCommand(menuId, caption)
        End If
        bar.Items.Add(item)
        iconItems.Add((item, menuId, spare, aux))
        Return item
    End Function

    Private Sub BarToggle(bar As ToolStrip, caption As String, menuId As String, spare As Integer)
        stateItems.Add((BarButton(bar, caption, menuId, spare), menuId))
    End Sub

    ' Nupp koos valikutega (1.26.0): klõps nupul teeb esimese käsu, nool avab samalaadsed käsud (need olid 1.25.0-s vasakus tulbas,
    ' kuhu nüüd tulid abijooned).
    Private Sub BarChoice(bar As ToolStrip, ParamArray choices As (Caption As String, MenuId As String, Spare As Integer)())
        Dim first = choices(0)
        Dim item As New ToolStripSplitButton(first.Caption) With {.DisplayStyle = ToolStripItemDisplayStyle.Text, .AutoToolTip = True, .Margin = New Padding(1)}
        AddHandler item.ButtonClick, Sub() RunFlatCommand(first.MenuId, first.Caption)
        iconItems.Add((item, first.MenuId, first.Spare, False))
        For Each choice In choices
            Dim entry As New ToolStripMenuItem(choice.Caption)
            Dim picked = choice
            AddHandler entry.Click, Sub() RunFlatCommand(picked.MenuId, picked.Caption)
            item.DropDownItems.Add(entry)
            iconItems.Add((entry, choice.MenuId, choice.Spare, False))
        Next
        bar.Items.Add(item)
    End Sub

    Private Sub BuildFlatBars()
        ' Ülemine rida: joonetüüp, tagasivõtmine, failid, siis joonistamine nagu pildil.
        drawBar.Items.Add(lineTypeBox)
        AddHandler lineTypeBox.SelectedIndexChanged, Sub() ChooseLineType()
        drawBar.Items.Add(New ToolStripSeparator())
        BarButton(drawBar, "Võta tagasi", "Edit.Undo", 6)
        BarButton(drawBar, "Tee uuesti", "Edit.Redo", 7)
        drawBar.Items.Add(New ToolStripSeparator())
        BarButton(drawBar, "Uus joonis", Nothing, 0, Sub() NewModel())
        BarButton(drawBar, "Ava joonis (DXF, DWG, STEP)", Nothing, 1, Sub() ChooseFile())
        BarButton(drawBar, "Salvesta DXF", Nothing, 2, Sub() SaveAs("dxf"))
        drawBar.Items.Add(New ToolStripSeparator())
        BarButton(drawBar, "Kustuta valitud objektid", "Object.Delete", 149)
        BarButton(drawBar, "Kustuta kõik abijooned", Nothing, AuxIconDelete, Sub() DeleteAuxLines())
        drawBar.Items.Add(New ToolStripSeparator())
        BarButton(drawBar, "Punkt", "Constr.Point", 27)
        BarChoice(drawBar, ("Joon kahe punkti vahel", "Constr.Line.TwoPoints", 40), ("Joon: punkt, pikkus ja nurk", "Constr.Line.PointLengthAngle", 41),
                  ("Paralleeljoon kindlal kaugusel", "Constr.Line.ParallelDist", 47), ("Paralleeljoon läbi punkti", "Constr.Line.ParallelPoint", 48),
                  ("Ristjoon punktist joonele", "Constr.Line.PointPerp", 45), ("Puutuja punktist ringile", "Constr.Line.PointTangent", 42),
                  ("Puutuja kahele ringile", "Constr.Line.TwoTangents", 43), ("Puutuja kindla nurga all", "Constr.Line.TangentAngle", 44),
                  ("Nurgapoolitaja", "Constr.Line.BisectAngle", 46), ("Keskristsirge kahe punkti vahel", "Constr.Line.MiddlePerp", 49),
                  ("Murdjoon (mitu lõiku)", "Constr.Polyline", 37))
        BarButton(drawBar, "Horisontaaljoon", Nothing, AxisIconHorizontal, Sub() StartAxisLine(True))
        BarButton(drawBar, "Vertikaaljoon", Nothing, AxisIconVertical, Sub() StartAxisLine(False))
        drawBar.Items.Add(New ToolStripSeparator())
        BarChoice(drawBar, ("Ristkülik kahe nurga järgi", "Constr.Rect.2DiagonalPoints", 52), ("Ristkülik: punkt, laius, kõrgus ja nurk", "Constr.Rect.PointWidthHeightAngle", 50),
                  ("Korrapärane hulknurk", "Constr.Polygon", 80))
        BarChoice(drawBar, ("Ring: keskpunkt ja raadius", "Constr.Circle.CenterRadius", 53), ("Ring kahe punkti järgi", "Constr.Circle.2Points", 55),
                  ("Ring kolme punkti järgi", "Constr.Circle.3Points", 56), ("Ring: puutuja, punkt ja raadius", "Constr.Circle.TangentPointRadius", 57),
                  ("Ring: kaks puutujat ja raadius", "Constr.Circle.TwoTangentsRadius", 58), ("Ring kolme puutujaga", "Constr.Circle.ThreeTangents", 59),
                  ("Ellips", "Constr.Ellipse.CenterRadius", 81))
        BarChoice(drawBar, ("Kaar läbi kolme punkti", "Constr.Arc.3Points", 64), ("Kaar: keskpunkt, algus ja lõpp", "Constr.Arc.CenterStartEnd", 60),
                  ("Kaar: kaks punkti ja raadius", "Constr.Arc.2PointsRadius", 62), ("Kaar: kaks puutujat ja raadius", "Constr.Arc.TwoTangentsRadius", 63))
        BarButton(drawBar, "Tekst", "Constr.Text.1Point", 19)
        BarButton(drawBar, "Viirutus kontuuri sisse", "Constr.Hatch.Inside", 25)
        drawBar.Items.Add(New ToolStripSeparator())
        BarButton(drawBar, "Faas: lõika nurk maha", "Cut.Off", 76)
        BarButton(drawBar, "Ümarda nurk raadiusega", "Round.Off", 77)
        BarButton(drawBar, "Ümarda nurk sissepoole", "Round.In", 79)
        BarButton(drawBar, "Ümarda mitu nurka korraga", "RoundMultiple", 78)

        ' Vasak tulp (1.26.0): abijooned ja abiringid nagu kasutaja 2D CAD-is. Sama joonistuskäsk, tulemus läheb abijooneks.
        BarButton(sideBar, "Abijoon läbi kahe punkti", "Constr.Line.TwoPoints", 40, aux:=True)
        BarButton(sideBar, "Paralleelne abijoon kindlal kaugusel", "Constr.Line.ParallelDist", 47, aux:=True)
        BarButton(sideBar, "Paralleelne abijoon läbi punkti", "Constr.Line.ParallelPoint", 48, aux:=True)
        BarButton(sideBar, "Horisontaalne abijoon", Nothing, AuxIconHorizontal, Sub() StartAuxAxis(True))
        BarButton(sideBar, "Vertikaalne abijoon", Nothing, AuxIconVertical, Sub() StartAuxAxis(False))
        BarButton(sideBar, "Abijoon puutujana punktist ringile", "Constr.Line.PointTangent", 42, aux:=True)
        BarButton(sideBar, "Ristuv abijoon punktist joonele", "Constr.Line.PointPerp", 45, aux:=True)
        BarButton(sideBar, "Abijoon nurga all: punkt ja nurk", "Constr.Line.PointLengthAngle", 41, aux:=True)
        BarButton(sideBar, "Nurgapoolitaja abijoonena", "Constr.Line.BisectAngle", 46, aux:=True)
        BarButton(sideBar, "Abijoon puutujana kahele ringile", "Constr.Line.TwoTangents", 43, aux:=True)
        BarButton(sideBar, "Keskristsirge abijoonena", "Constr.Line.MiddlePerp", 49, aux:=True)
        sideBar.Items.Add(New ToolStripSeparator())
        BarButton(sideBar, "Abiring: keskpunkt ja raadius", "Constr.Circle.CenterRadius", 53, aux:=True)
        BarButton(sideBar, "Abiring kahe punkti järgi", "Constr.Circle.2Points", 55, aux:=True)
        BarButton(sideBar, "Abiring kolme punkti järgi", "Constr.Circle.3Points", 56, aux:=True)
        BarButton(sideBar, "Abiring: puutuja, punkt ja raadius", "Constr.Circle.TangentPointRadius", 57, aux:=True)
        BarButton(sideBar, "Abiring: kaks puutujat ja raadius", "Constr.Circle.TwoTangentsRadius", 58, aux:=True)
        BarButton(sideBar, "Abiring kolme puutujaga", "Constr.Circle.ThreeTangents", 59, aux:=True)
        sideBar.Items.Add(New ToolStripSeparator())
        auxToggle = BarButton(sideBar, "Näita või peida abijooned", Nothing, AuxIconShow, Sub() ShowAuxLines(Not auxShown))
        auxToggle.Checked = True
        BarButton(sideBar, "Kustuta kõik abijooned", Nothing, AuxIconDelete, Sub() DeleteAuxLines())

        ' Alumine rida: abivõrk ja haaramine, käsu kordamine, suum, mõõtmine ja mõõdud.
        BarToggle(bottomBar, "Abivõrk", "Activate.Grid", 36)
        BarToggle(bottomBar, "Orto: ainult horisontaalis ja vertikaalis", "Activate.Ortho", 37)
        BarToggle(bottomBar, "Haara lõpp- ja keskpunkte", "Snap.ObjectSnapPoint", 38)
        BarToggle(bottomBar, "Haara punkti joonel", "Snap.ObjectPoint", 92)
        BarToggle(bottomBar, "Haara ristipunkti", "Snap.DropPoint", 73)
        BarToggle(bottomBar, "Haara ringi keskpunkti", "Snap.ObjectCenter", 93)
        BarToggle(bottomBar, "Haara puutepunkti", "Snap.TangentPoint", 91)
        BarToggle(bottomBar, "Haara lõikepunkte", "Snap.Intersections", 39)
        repeatToggle = BarButton(bottomBar, "Korda joonistuskäsku, kuni vajutad Esc", Nothing, RepeatIcon, Sub() ToggleRepeat())
        bottomBar.Items.Add(New ToolStripSeparator())
        BarButton(bottomBar, "Kõik nähtavale", "Zoom.Total", 31)
        BarButton(bottomBar, "Suumi aknaga", "Zoom.Detail", 30)
        BarButton(bottomBar, "Suurenda", "Zoom.DetailPlus", 151)
        BarButton(bottomBar, "Vähenda", "Zoom.DetailMinus", 152)
        BarButton(bottomBar, "Värskenda pilti", "Repaint", 174)
        bottomBar.Items.Add(New ToolStripSeparator())
        BarButton(bottomBar, "Mõõda kaugust kahe punkti vahel", Nothing, MeasureIconDistance, Sub() StartMeasure())
        BarButton(bottomBar, "Mõõda valitud objekte (pikkus, raadius, nurk)", Nothing, MeasureIconObject, Sub() MeasureSelection())
        bottomBar.Items.Add(New ToolStripSeparator())
        BarButton(bottomBar, "Horisontaalmõõt", "Constr.Horizontal.Dimension", 66)
        BarButton(bottomBar, "Vertikaalmõõt", "Constr.Vertical.Dimension", 67)
        BarButton(bottomBar, "Kaldmõõt (piki joont)", "Constr.Sloping.Dimension", 68)
        BarButton(bottomBar, "Kaugus kahe objekti vahel", "Constr.Distance.Dimension", 143)
        BarButton(bottomBar, "Raadiuse mõõt", "Constr.Radius.Dimension", 69)
        BarButton(bottomBar, "Läbimõõdu mõõt", "Constr.Diameter.Dimension", 70)
        BarButton(bottomBar, "Nurga mõõt", "Constr.Angle.Dimension.Objects", 71)
        BarButton(bottomBar, "Punkti koordinaadid", "Constr.Point.Dimension", 114)
        BarButton(bottomBar, "Viide tekstiga", "Constr.Labeling.Dimension", 115)
    End Sub

    ' ---------- paneel "Muuda" ----------

    Private Function PanelTitle(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = False, .Height = 20, .Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft, .Margin = New Padding(0, 2, 0, 0),
            .Font = New Font(Font, FontStyle.Bold), .Padding = New Padding(4, 0, 0, 0), .BackColor = AppTheme.HighlightBack, .ForeColor = AppTheme.HighlightText}
    End Function

    Private Function PanelButton(caption As String, tip As String, menuId As String, spare As Integer, Optional run As Action = Nothing) As Button
        Dim item As New Button With {.Text = caption, .Dock = DockStyle.Fill, .Height = 26, .Margin = New Padding(1), .FlatStyle = FlatStyle.Flat, .TextAlign = ContentAlignment.MiddleLeft,
            .ImageAlign = ContentAlignment.MiddleLeft, .TextImageRelation = TextImageRelation.ImageBeforeText, .Padding = New Padding(2, 0, 0, 0), .AutoEllipsis = True,
            .UseVisualStyleBackColor = False, .BackColor = If(AppTheme.Dark, Color.FromArgb(40, 52, 66), Color.FromArgb(240, 243, 246)),
            .ForeColor = If(AppTheme.Dark, Color.White, AppTheme.Ink), .Cursor = Cursors.Hand, .TabStop = False}
        item.FlatAppearance.BorderSize = 0
        If run Is Nothing Then
            AddHandler item.Click, Sub() RunFlatCommand(menuId, caption)
        Else
            AddHandler item.Click, Sub() run()
        End If
        flatTips.SetToolTip(item, DxfSorter.UiText.Translate(tip))
        iconButtons.Add((item, menuId, spare))
        Return item
    End Function

    Private ReadOnly flatTips As New ToolTip()
    Private modifyTable As TableLayoutPanel

    ' Paneel tehakse CADability omaduste paneeli kohale (sama parem veerg): üleval "Muuda" kahes veerus, selle all käsu
    ' sisestusväljad. Paneeli kõrgus jätab sisestusväljadele alati ruumi (väiksel ekraanil keritav).
    Private Sub EnsureModifyPanel()
        If modifyPanel IsNot Nothing OrElse cad Is Nothing OrElse cad.PropertiesExplorer.Parent Is Nothing Then Return
        modifyPanel = New Panel With {.Dock = DockStyle.Top, .Height = 300, .AutoScroll = True,
            .BackColor = If(AppTheme.Dark, Color.FromArgb(30, 40, 52), Color.FromArgb(250, 251, 252))}
        modifyTable = New TableLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2,
            .Padding = New Padding(2, 0, 2, 2)}
        modifyTable.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50.0F))
        modifyTable.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50.0F))
        colourSwatch = New Panel With {.Width = 26, .Height = 18, .BorderStyle = BorderStyle.FixedSingle, .BackColor = Color.Black, .Margin = New Padding(6, 4, 0, 2)}
        lineTypeCaption = New Label With {.AutoSize = False, .Dock = DockStyle.Fill, .Height = 22, .TextAlign = ContentAlignment.MiddleLeft, .Padding = New Padding(4, 0, 0, 0),
            .ForeColor = If(AppTheme.Dark, Color.Gainsboro, AppTheme.Ink)}
        Dim wide = Sub(item As Control)
                       modifyTable.Controls.Add(item)
                       modifyTable.SetColumnSpan(item, 2)
                   End Sub
        wide(PanelTitle("Muuda"))
        modifyTable.Controls.Add(PanelButton("Nihuta", "Nihuta valitud objekte.", "Object.Move", 120))
        modifyTable.Controls.Add(PanelButton("Pööra", "Pööra valitud objekte ümber punkti.", "Object.Rotate", 127))
        modifyTable.Controls.Add(PanelButton("Skaleeri", "Muuda valitud objektide suurust.", "Object.Scale", 124))
        modifyTable.Controls.Add(PanelButton("Peegelda", "Peegelda valitud objekte joone suhtes.", "Object.Reflect", 123))
        modifyTable.Controls.Add(PanelButton("Kärbi", "Kärbi joont teise joone juurest.", "Trim", 23))
        modifyTable.Controls.Add(PanelButton("Poolita", "Lõika joon lõikepunktist kaheks.", "Trim.Split", 74))
        modifyTable.Controls.Add(PanelButton("Pikenda", "Pikenda joon teise jooneni.", "Expand", 75))
        modifyTable.Controls.Add(PanelButton("Ühenda", "Vii kahe joone otsad nende lõikepunktis kokku.", "Connect", 186))
        modifyTable.Controls.Add(PanelButton("Samakaugus", "Joon või kontuur kindlal kaugusel olemasolevast.", "Aequidist", 116))
        modifyTable.Controls.Add(PanelButton("Kustuta", "Kustuta valitud objektid.", "Object.Delete", 149))
        modifyTable.Controls.Add(PanelButton("Ridadesse", "Kopeeri valitud objektid ridadesse ja veergudesse.", "Copy.Matrix", 106))
        modifyTable.Controls.Add(PanelButton("Ringi", "Kopeeri valitud objektid ringi peale.", "Copy.Circular", 107))
        wide(PanelTitle("Värv ja joonetüüp"))
        modifyTable.Controls.Add(colourSwatch)
        modifyTable.Controls.Add(lineTypeCaption)
        modifyTable.Controls.Add(PanelButton("Joonise värv…", "Vali värv, millega uued jooned tehakse.", Nothing, 196, Sub() ChooseColour(False)))
        modifyTable.Controls.Add(PanelButton("Valitute värv…", "Anna valitud objektidele teine värv.", Nothing, 196, Sub() ChooseColour(True)))
        wide(PanelButton("Anna valitutele ülal valitud joonetüüp", "Anna valitud objektidele ülemisel ribal valitud joonetüüp.", Nothing, 198, Sub() ApplyLineTypeToSelection()))
        wide(PanelTitle("Mõõt"))
        modifyTable.Controls.Add(PanelButton("Raadius…", "Muuda valitud kaarte (ümarduste) raadiust.", Nothing, 77, Sub() ChangeRadius(False)))
        modifyTable.Controls.Add(PanelButton("Läbimõõt…", "Muuda valitud ringide läbimõõtu.", Nothing, 70, Sub() ChangeRadius(True)))
        modifyPanel.Controls.Add(modifyTable)
        Dim side = cad.PropertiesExplorer.Parent
        side.Controls.Add(modifyPanel)
        ' Omaduste paneel täidab ülejäänud ruumi: "Muuda" peab dokkimisel olema tagapool (dokitakse enne).
        modifyPanel.SendToBack()
        UiTranslateNow(modifyPanel)
        AssignPanelIcons()
        AddHandler side.Resize, Sub() SizeModifyPanel()
        SizeModifyPanel()
    End Sub

    ' "Muuda" on nii kõrge kui sisu, aga käsu sisestusväljadele jääb vähemalt 230 pikslit.
    Private Sub SizeModifyPanel()
        If modifyPanel Is Nothing OrElse modifyPanel.Parent Is Nothing OrElse modifyTable Is Nothing Then Return
        Dim wanted = modifyTable.PreferredSize.Height + 4
        modifyPanel.Height = Math.Max(110, Math.Min(wanted, modifyPanel.Parent.ClientSize.Height - 230))
    End Sub

    ' Hiljem lisatud juhtelementide tekstid valitud keelde (vormi avamisel tehtud tõlge neid ei näinud).
    Private Shared Sub UiTranslateNow(root As Control)
        For Each child As Control In root.Controls
            If TypeOf child Is Button OrElse TypeOf child Is Label Then child.Text = DxfSorter.UiText.Translate(child.Text)
            UiTranslateNow(child)
        Next
    End Sub

    ' ---------- vaate vahetus ----------

    ''' <summary>2D joonis (True) või 3D mudel (False): sama mudel, teine paigutus.</summary>
    Friend Sub ShowStyle(flat As Boolean)
        draftStyle = flat
        runningStatus = Nothing
        drawBar.Visible = flat
        sideBar.Visible = flat
        bottomBar.Visible = flat
        For Each item As ToolStripItem In commandBar.Items
            If CStr(item.Tag) = "3d" Then item.Visible = Not flat
            If CStr(item.Tag) = "2d" Then item.Visible = flat
        Next
        statusLabel.Text = DxfSorter.UiText.Translate(If(flat, FlatPrompt, "Vali käsk ülevalt; mõõdud ja valikud küsib käsk paremal paneelil. Hiire rullik suumib, keskmine nupp nihutab."))
        If cad Is Nothing Then Return
        Try
            AssignIcons()
            cad.ToolbarsVisible = Not flat
            EnsureModifyPanel()
            If modifyPanel IsNot Nothing Then modifyPanel.Visible = flat
            SizeModifyPanel()
            StyleActiveView()
            HookModel()
            ApplyAuxVisibility()
            If flat Then
                cad.CadFrame.OnCommand("MenuId.Projection.Direction.FromTop")
                FillLineTypes()
                ShowCurrentColour()
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: vaate vahetus", ex)
        End Try
    End Sub

    ' Must taust ja punased teljed 2D vaates; 3D vaates CADability tavaline taust.
    Private Sub StyleActiveView()
        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
        If view Is Nothing Then Return
        If hookedView IsNot view Then
            If hookedView IsNot Nothing Then RemoveHandler hookedView.PrePaintBackground, AddressOf PaintFlatBackground
            hookedView = view
            AddHandler view.PrePaintBackground, AddressOf PaintFlatBackground
        End If
        view.BackgroundColor = If(draftStyle, Color.Black, cad.CadFrame.GetColorSetting("Colors.Background", Color.AliceBlue))
        view.Invalidate()
    End Sub

    Private Sub PaintFlatBackground(paint As CADability.IPaintTo3D, view As CADability.ModelView, ByRef handled As CADability.ModelView.BackgroundTaskHandled)
        handled = CADability.ModelView.BackgroundTaskHandled.Nothing
        If Not draftStyle Then Return
        ' Teljed läbi nullpunkti üle kogu lõuendi (punane kriipspunktjoon nagu pildil); CADability väikest teljeristi siis ei joonistata.
        Try
            Dim far = 1000000.0
            paint.UseZBuffer(False)
            paint.SetColor(Color.FromArgb(220, 40, 40))
            paint.SetLineWidth(Nothing)
            paint.SetLinePattern(axisPattern)
            paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(-far, 0, 0), New CADability.GeoPoint(far, 0, 0)})
            paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(0, -far, 0), New CADability.GeoPoint(0, far, 0)})
            paint.SetLinePattern(Nothing)
            handled = CADability.ModelView.BackgroundTaskHandled.CoordCross
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            ' Telgede joonistamine ei tohi joonestamist takistada: jääb CADability enda teljerist.
        End Try
    End Sub

    Private ReadOnly axisPattern As New CADability.Attribute.LinePattern("teljed", 6.0, 2.0, 1.0, 2.0)

    ' ---------- ikoonid ja nuppude olek ----------

    Private Shared Sub CollectIcons(items As CADability.UserInterface.MenuWithHandler(), found As Dictionary(Of String, Integer))
        If items Is Nothing Then Return
        For Each item In items
            If item Is Nothing Then Continue For
            If item.ID IsNot Nothing AndAlso item.ImageIndex >= 0 AndAlso Not found.ContainsKey(item.ID) Then found(item.ID) = item.ImageIndex
            CollectIcons(item.SubMenus, found)
        Next
    End Sub

    ' CADability nupupilt 16 × 15; tumedas vaates tehakse mustad jooned heledaks, punane jääb.
    Private Shared Function IconFor(source As Image) As Image
        If Not AppTheme.Dark Then Return source
        Dim result As New Bitmap(source)
        For y = 0 To result.Height - 1
            For x = 0 To result.Width - 1
                Dim pixel = result.GetPixel(x, y)
                If pixel.A > 0 AndAlso pixel.R < 70 AndAlso pixel.G < 70 AndAlso pixel.B < 70 Then result.SetPixel(x, y, Color.FromArgb(pixel.A, 232, 236, 240))
            Next
        Next
        Return result
    End Function

    Private iconIndex As Dictionary(Of String, Integer)

    Private Function PickIcon(menuId As String, spare As Integer, Optional aux As Boolean = False) As Image
        If iconIndex Is Nothing Then
            iconIndex = New Dictionary(Of String, Integer)(StringComparer.Ordinal)
            Try
                CollectIcons(CADability.UserInterface.MenuResource.LoadMenuDefinition("SDI Menu", True, cad.CadFrame), iconIndex)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Joonestus 2D: nupupiltide loend", ex.Message)
            End Try
        End If
        If spare = AxisIconHorizontal OrElse spare = AxisIconVertical Then Return IconFor(AxisIcon(spare = AxisIconHorizontal))
        If spare <= AuxIconHorizontal AndAlso spare >= RepeatIcon Then Return IconFor(OwnIcon(spare))
        Dim images = ButtonImages.ButtonImageList.Images
        Dim index = spare
        If menuId IsNot Nothing AndAlso iconIndex.ContainsKey("MenuId." & menuId) Then index = iconIndex("MenuId." & menuId)
        If index < 0 OrElse index >= images.Count Then Return Nothing
        Return IconFor(If(aux, AuxTint(images(index)), images(index)))
    End Function

    Private Const AxisIconHorizontal As Integer = -11
    Private Const AxisIconVertical As Integer = -12
    ' Oma joonistatud nupupildid (1.26.0): abijooned, mõõtmine, käsu kordamine.
    Private Const AuxIconHorizontal As Integer = -21
    Private Const AuxIconVertical As Integer = -22
    Private Const AuxIconShow As Integer = -23
    Private Const AuxIconDelete As Integer = -24
    Private Const MeasureIconDistance As Integer = -25
    Private Const MeasureIconObject As Integer = -26
    Private Const RepeatIcon As Integer = -27

    ' Abijoone nupupilt: sama pilt mis joonistuskäsul, aga punane (joonistatav joon) on oranž nagu abijooned lõuendil.
    Private Shared Function AuxTint(source As Image) As Image
        Dim result As New Bitmap(source)
        For y = 0 To result.Height - 1
            For x = 0 To result.Width - 1
                Dim pixel = result.GetPixel(x, y)
                If pixel.A > 0 AndAlso pixel.R > 150 AndAlso pixel.G < 90 AndAlso pixel.B < 90 Then result.SetPixel(x, y, Color.FromArgb(pixel.A, AuxColour))
            Next
        Next
        Return result
    End Function

    Private Shared Function OwnIcon(kind As Integer) As Image
        Dim picture As New Bitmap(16, 15)
        Using g = Graphics.FromImage(picture), orange As New Pen(AuxColour), black As New Pen(Color.Black), red As New Pen(Color.FromArgb(255, 0, 0))
            orange.DashStyle = Drawing2D.DashStyle.Dot
            Select Case kind
                Case AuxIconHorizontal
                    g.DrawLine(orange, 0, 7, 15, 7)
                    g.DrawRectangle(black, 6, 5, 4, 4)
                Case AuxIconVertical
                    g.DrawLine(orange, 8, 0, 8, 14)
                    g.DrawRectangle(black, 6, 5, 4, 4)
                Case AuxIconShow
                    g.DrawLine(orange, 0, 4, 15, 4)
                    g.DrawLine(orange, 4, 0, 4, 14)
                    g.DrawEllipse(black, 7, 7, 7, 5)
                    g.FillRectangle(Brushes.Black, 10, 9, 2, 2)
                Case AuxIconDelete
                    g.DrawLine(orange, 0, 4, 15, 4)
                    g.DrawLine(orange, 4, 0, 4, 14)
                    g.DrawLine(red, 8, 7, 14, 13) : g.DrawLine(red, 14, 7, 8, 13)
                    g.DrawLine(red, 9, 7, 15, 13) : g.DrawLine(red, 13, 7, 7, 13)
                Case MeasureIconDistance
                    g.DrawLine(black, 1, 3, 1, 11) : g.DrawLine(black, 14, 3, 14, 11)
                    g.DrawLine(red, 2, 7, 13, 7)
                    g.DrawLine(red, 2, 7, 4, 5) : g.DrawLine(red, 2, 7, 4, 9)
                    g.DrawLine(red, 13, 7, 11, 5) : g.DrawLine(red, 13, 7, 11, 9)
                Case MeasureIconObject
                    g.DrawEllipse(black, 1, 1, 10, 10)
                    g.DrawLine(red, 6, 6, 14, 13)
                    g.DrawLine(red, 14, 13, 11, 13) : g.DrawLine(red, 14, 13, 14, 10)
                Case Else
                    ' Käsu kordamine: ringnool.
                    g.DrawArc(black, 2, 2, 11, 10, 30, 290)
                    g.DrawLine(black, 12, 1, 12, 5) : g.DrawLine(black, 12, 5, 8, 5)
            End Select
        End Using
        Return picture
    End Function

    ' Horisontaal- ja vertikaaljoone nupupilt (CADabilitys sellist käsku ei ole): punane joon mustade otsaristidega, 16 × 15.
    Private Shared Function AxisIcon(horizontal As Boolean) As Image
        Dim picture As New Bitmap(16, 15)
        Using g = Graphics.FromImage(picture), red As New Pen(Color.FromArgb(255, 0, 0)), black As New Pen(Color.Black)
            If horizontal Then
                g.DrawLine(red, 2, 7, 13, 7)
                g.DrawLine(black, 2, 5, 2, 9) : g.DrawLine(black, 13, 5, 13, 9)
            Else
                g.DrawLine(red, 8, 2, 8, 12)
                g.DrawLine(black, 6, 2, 10, 2) : g.DrawLine(black, 6, 12, 10, 12)
            End If
        End Using
        Return picture
    End Function

    Private Sub AssignIcons()
        If iconsAssigned OrElse cad Is Nothing Then Return
        iconsAssigned = True
        For Each entry In iconItems
            Dim picture = PickIcon(entry.MenuId, entry.Spare, entry.Aux)
            If picture Is Nothing Then Continue For
            entry.Item.Image = picture
            ' Valikute menüüs jääb pildi kõrvale ka tekst.
            If Not TypeOf entry.Item Is ToolStripMenuItem Then entry.Item.DisplayStyle = ToolStripItemDisplayStyle.Image
        Next
    End Sub

    Private Sub AssignPanelIcons()
        For Each entry In iconButtons
            Dim picture = PickIcon(entry.MenuId, entry.Spare)
            If picture IsNot Nothing Then entry.Item.Image = picture
        Next
    End Sub

    ' Lülitite (võrk, orto, haaramine) olek CADabilityst; küsitakse jõudeajal, kõige rohkem neli korda sekundis.
    Private Sub RefreshFlatState(sender As Object, e As EventArgs)
        If Not draftStyle OrElse cad Is Nothing OrElse Not Visible Then Return
        If (Date.UtcNow - lastStateCheck).TotalMilliseconds < 250 Then Return
        lastStateCheck = Date.UtcNow
        Try
            ' Abijoone režiim kestab ainult joonistuskäsu ajal (Esc või käsu lõpp viib tagasi tavalisele joonele).
            If Not TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.ConstructAction Then
                auxMode = False
                runningStatus = Nothing
            End If
            If repeatToggle IsNot Nothing Then
                Dim repeats = RepeatSetting()
                If repeatToggle.Checked <> repeats Then repeatToggle.Checked = repeats
            End If
            For Each entry In stateItems
                Dim state As New CADability.UserInterface.CommandState()
                If cad.CadFrame.OnUpdateCommand("MenuId." & entry.MenuId, state) Then
                    If entry.Item.Checked <> state.Checked Then entry.Item.Checked = state.Checked
                End If
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub

    ' ---------- käsud ----------

    ' Käsud, mis töötavad valitud objektidega: ilma valikuta ei teeks CADability midagi ega ütleks ka, miks.
    Private Shared ReadOnly selectionCommands As String() = {"Object.Move", "Object.Rotate", "Object.Scale", "Object.Reflect", "Object.Delete", "Copy.Matrix", "Copy.Circular"}

    Private Sub RunFlatCommand(menuId As String, caption As String, Optional aux As Boolean = False)
        If selectionCommands.Contains(menuId) AndAlso Not NeedSelection(SelectedObjects().Count) Then Return
        RunCommand(menuId, aux)
        If Not draftStyle OrElse cad Is Nothing Then Return
        ' Kohe tehtav käsk (suum, tagasivõtmine, lüliti) ei jäta käsku pooleli: käsurida jääb ootele.
        Dim running = cad.CadFrame.ActiveAction
        If running Is Nothing OrElse TypeOf running Is CADability.Actions.SelectObjectsAction Then
            runningStatus = Nothing
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
        Else
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate(caption) & " — " &
                DxfSorter.UiText.Translate("mõõdud ja valikud paremal paneelil; Esc katkestab."))
        End If
    End Sub

    ' Käsurea tekst käsu ajal. Korduv käsk (abijoon järjest, "korda joonistuskäsku") lõpeb ja algab iga objekti järel uuesti:
    ' lõpp paneb käsureale "Käsk?", uus algus toob sama teksti tagasi (FlatActionStarted).
    Private runningStatus As String

    Private Sub ShowCommandStatus(text As String)
        runningStatus = text
        statusLabel.Text = text
    End Sub

    Private Sub FlatActionStarted(action As CADability.Actions.Action)
        If draftStyle AndAlso runningStatus IsNot Nothing AndAlso TypeOf action Is CADability.Actions.ConstructAction Then statusLabel.Text = runningStatus
    End Sub

    Private Sub StartAxisLine(horizontal As Boolean)
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            cad.CadFrame.SetAction(New AxisLineAction(horizontal))
            cad.CadCanvas.Focus()
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate(If(horizontal, "Horisontaaljoon", "Vertikaaljoon")) & " — " &
                DxfSorter.UiText.Translate("mõõdud ja valikud paremal paneelil; Esc katkestab."))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: telgjoon", ex)
        End Try
    End Sub

    ' Ülal valitud joonetüüp ja värv lähevad uuele objektile siis, kui see mudelisse lisatakse joonistuskäsu ajal (CADability enda
    ' vaikestiil paneks muidu alati pidevjoone). Kopeerimisel, nihutamisel ja tagasivõtmisel jäävad objekti enda omadused.
    Private chosenPattern As CADability.Attribute.LinePattern
    Private chosenColour As CADability.Attribute.ColorDef
    Private hookedModel As CADability.Model

    Private Sub HookModel()
        Dim model = cad.CadFrame.Project?.GetActiveModel()
        If model Is hookedModel Then Return
        If hookedModel IsNot Nothing Then
            RemoveHandler hookedModel.AddingGeoObjectEvent, AddressOf StyleNewObject
            RemoveHandler hookedModel.CalculateExtentForZoomTotalEvent, AddressOf DrawingExtent
        End If
        hookedModel = model
        chosenPattern = Nothing
        chosenColour = Nothing
        If model IsNot Nothing Then
            AddHandler model.AddingGeoObjectEvent, AddressOf StyleNewObject
            ' 1.26.0: "Kõik nähtavale" ei arvesta abijooni (CadWorkspace.Abijooned.vb).
            AddHandler model.CalculateExtentForZoomTotalEvent, AddressOf DrawingExtent
        End If
    End Sub

    Private Sub StyleNewObject(item As CADability.GeoObject.IGeoObject, ByRef cancel As Boolean)
        If Not draftStyle OrElse (Not auxMode AndAlso chosenPattern Is Nothing AndAlso chosenColour Is Nothing) Then Return
        Try
            Dim running = TryCast(cad.CadFrame.ActiveAction, CADability.Actions.ConstructAction)
            If running Is Nothing Then Return
            Dim id = If(running.GetID(), "")
            If Not (id.StartsWith("Constr.", StringComparison.Ordinal) OrElse id.StartsWith("Lehemeister.", StringComparison.Ordinal)) Then Return
            If auxMode Then
                ' 1.26.0: abijoone nupust käivitatud käsk – tulemus on abijoon (kiht, oranž punktiir, sirge venitatud pikaks).
                MakeAux(item)
                Return
            End If
            Dim withPattern = TryCast(item, CADability.Attribute.ILinePattern)
            If chosenPattern IsNot Nothing AndAlso withPattern IsNot Nothing Then withPattern.LinePattern = chosenPattern
            Dim withColour = TryCast(item, CADability.Attribute.IColorDef)
            If chosenColour IsNot Nothing AndAlso withColour IsNot Nothing Then withColour.ColorDef = chosenColour
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub

    Private Sub FlatActionEnded(action As CADability.Actions.Action)
        If Not draftStyle OrElse TypeOf action Is CADability.Actions.SelectObjectsAction Then Return
        ' 1.26.0: mõõtmise tulemus jääb käsureale, kuni algab järgmine käsk.
        If TypeOf action Is MeasureAction AndAlso measureResult IsNot Nothing Then
            statusLabel.Text = measureResult
        Else
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
        End If
    End Sub

    ' ---------- joonetüüp ja värv ----------

    Private Sub FillLineTypes()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.LinePatternList
        If list Is Nothing Then Return
        fillingLineTypes = True
        Try
            lineTypeBox.Items.Clear()
            For index = 0 To list.Count - 1
                lineTypeBox.Items.Add(LineTypeName(list(index)))
            Next
            Dim current = list.Current
            For index = 0 To list.Count - 1
                If list(index) Is current Then lineTypeBox.SelectedIndex = index
            Next
            If lineTypeCaption IsNot Nothing Then lineTypeCaption.Text = If(lineTypeBox.SelectedItem Is Nothing, "", CStr(lineTypeBox.SelectedItem))
        Finally
            fillingLineTypes = False
        End Try
    End Sub

    ' CADability vaikimisi joonetüüpide nimed eesti keeles; muud nimed (nt avatud DXF-ist) jäävad nii, nagu on.
    Private Shared Function LineTypeName(pattern As CADability.Attribute.LinePattern) As String
        Select Case If(pattern.Name, "").Trim().ToLowerInvariant()
            Case "solid", "continuous" : Return DxfSorter.UiText.Translate("Pidevjoon")
            Case "dashed" : Return DxfSorter.UiText.Translate("Kriipsjoon")
            Case "dash dotted", "dashdotted", "dash-dotted" : Return DxfSorter.UiText.Translate("Kriipspunktjoon")
            Case "dotted" : Return DxfSorter.UiText.Translate("Punktjoon")
            Case "abijoon" : Return DxfSorter.UiText.Translate("Abijoon (punktiir)")
        End Select
        Return pattern.Name
    End Function

    Private Sub ChooseLineType()
        If fillingLineTypes OrElse cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.LinePatternList
        Dim index = lineTypeBox.SelectedIndex
        If list Is Nothing OrElse index < 0 OrElse index >= list.Count Then Return
        list.Current = list(index)
        chosenPattern = list(index)
        If lineTypeCaption IsNot Nothing Then lineTypeCaption.Text = CStr(lineTypeBox.SelectedItem)
        cad.CadCanvas.Focus()
    End Sub

    Private Function SelectedObjects() As List(Of CADability.GeoObject.IGeoObject)
        Dim result As New List(Of CADability.GeoObject.IGeoObject)
        If cad Is Nothing Then Return result
        Dim picked = cad.CadFrame.SelectedObjects
        If picked Is Nothing Then Return result
        For index = 0 To picked.Count - 1
            result.Add(picked(index))
        Next
        Return result
    End Function

    Private Function NeedSelection(picked As Integer) As Boolean
        If picked > 0 Then Return True
        UiMessage.Show(Me, "Vali enne objektid, mida muuta (klõps objektil või raam ümber).", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return False
    End Function

    Private Sub ApplyLineTypeToSelection()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim wanted = cad.CadFrame.Project.LinePatternList?.Current
        Dim targets = SelectedObjects().OfType(Of CADability.Attribute.ILinePattern)().ToList()
        If Not NeedSelection(targets.Count) Then Return
        Try
            For Each target In targets
                target.LinePattern = wanted
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: joonetüübi muutmine", ex)
        End Try
    End Sub

    Private Sub ShowCurrentColour()
        If colourSwatch Is Nothing OrElse cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim current = cad.CadFrame.Project.ColorList?.Current
        If current IsNot Nothing Then colourSwatch.BackColor = current.Color
    End Sub

    Private Sub ChooseColour(forSelection As Boolean)
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.ColorList
        If list Is Nothing Then Return
        Dim targets = If(forSelection, SelectedObjects().OfType(Of CADability.Attribute.IColorDef)().ToList(), Nothing)
        If forSelection AndAlso Not NeedSelection(targets.Count) Then Return
        Using dialog As New ColorDialog With {.FullOpen = False, .Color = If(list.Current Is Nothing, Color.Black, list.Current.Color)}
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Try
                Dim picked = dialog.Color
                Dim name = "RGB " & picked.R.ToString(Globalization.CultureInfo.InvariantCulture) & " " & picked.G.ToString(Globalization.CultureInfo.InvariantCulture) & " " &
                    picked.B.ToString(Globalization.CultureInfo.InvariantCulture)
                Dim chosen = If(list.FindColor(picked), list.CreateOrFind(name, picked))
                If forSelection Then
                    For Each target In targets
                        target.ColorDef = chosen
                    Next
                Else
                    list.Current = chosen
                    chosenColour = chosen
                    ShowCurrentColour()
                End If
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus 2D: värvi muutmine", ex)
            End Try
        End Using
    End Sub

    ' ---------- ringi läbimõõt ja ümarduse raadius ----------

    Private Sub ChangeRadius(circles As Boolean)
        ' Ainult ringjoone kaared ja täisringid: ellipsil ja ellipsi kaarel ei ole üht raadiust (CADability annaks vea).
        Dim targets = SelectedObjects().OfType(Of CADability.GeoObject.Ellipse)().Where(Function(shape) shape.IsCircle AndAlso shape.IsArc <> circles).ToList()
        If targets.Count = 0 Then
            UiMessage.Show(Me, If(circles, "Vali enne ring või ringid, mille läbimõõtu muuta.", "Vali enne kaar või kaared (ümardused), mille raadiust muuta."), "Joonestus",
                           MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim present = If(circles, targets(0).Radius * 2, targets(0).Radius)
        Dim answer = UiMessage.AskText(If(circles, "Uus läbimõõt (mm):", "Uus raadius (mm):"), "Joonestus", present.ToString("0.###", Globalization.CultureInfo.CurrentCulture))
        If String.IsNullOrWhiteSpace(answer) Then Return
        Dim value As Double
        If Not Double.TryParse(answer.Trim().Replace(","c, "."c), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, value) OrElse value <= 0 Then
            UiMessage.Show(Me, "See ei ole positiivne arv: " & answer, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            For Each shape In targets
                shape.Radius = If(circles, value / 2, value)
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: raadiuse muutmine", ex)
        End Try
    End Sub
End Class

''' <summary>Horisontaal- või vertikaaljoon (1.25.0): alguspunkt ja lõpp-punkt; lõpp-punktist võetakse ainult see koordinaat, mis jääb
''' joone sihti. Pikkuse saab ka sisestada. Sisendite nimed on CADability joonekäsu omad.</summary>
Friend NotInheritable Class AxisLineAction
    Inherits CADability.Actions.ConstructAction

    Private ReadOnly horizontal As Boolean
    Private segment As CADability.GeoObject.Line
    Private startInput As GeoPointInput
    Private endInput As GeoPointInput

    Public Sub New(horizontal As Boolean)
        Me.horizontal = horizontal
    End Sub

    Public Overrides Function GetID() As String
        Return If(horizontal, "Lehemeister.Line.Horizontal", "Lehemeister.Line.Vertical")
    End Function

    Private Sub SetStart(p As CADability.GeoPoint)
        segment.StartPoint = p
        If Not endInput.Fixed Then segment.EndPoint = p Else ShowActiveObject = True
    End Sub

    Private Sub SetEnd(p As CADability.GeoPoint)
        Dim first = segment.StartPoint
        segment.EndPoint = If(horizontal, New CADability.GeoPoint(p.x, first.y, first.z), New CADability.GeoPoint(first.x, p.y, first.z))
        If startInput.Fixed Then ShowActiveObject = True
    End Sub

    Private Function SetLength(value As Double) As Boolean
        If value <= 0 Then Return False
        Dim first = segment.StartPoint, last = segment.EndPoint
        Dim direction = If(If(horizontal, last.x - first.x, last.y - first.y) < 0, -1.0, 1.0)
        segment.EndPoint = If(horizontal, New CADability.GeoPoint(first.x + direction * value, first.y, first.z), New CADability.GeoPoint(first.x, first.y + direction * value, first.z))
        Return True
    End Function

    Public Overrides Sub OnSetAction()
        segment = CADability.GeoObject.Line.Construct()
        segment.StartPoint = CADability.GeoPoint.Origin
        segment.EndPoint = CADability.GeoPoint.Origin
        ActiveObject = segment
        ShowActiveObject = False
        TitleId = "Constr.Line.TwoPoints"
        startInput = New GeoPointInput("Line.StartPoint")
        startInput.DefinesBasePoint = True
        AddHandler startInput.SetGeoPointEvent, AddressOf SetStart
        endInput = New GeoPointInput("Line.EndPoint")
        AddHandler endInput.SetGeoPointEvent, AddressOf SetEnd
        AddHandler endInput.GetGeoPointEvent, Function() segment.EndPoint
        Dim lengthInput As New LengthInput("Line.Length")
        lengthInput.Optional = True
        AddHandler lengthInput.SetLengthEvent, AddressOf SetLength
        AddHandler lengthInput.GetLengthEvent, Function() segment.Length
        SetInput(startInput, endInput, lengthInput)
        ShowAttributes = True
        MyBase.OnSetAction()
    End Sub
End Class
