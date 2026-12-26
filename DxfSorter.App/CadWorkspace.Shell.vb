Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

' 1.27.0: Joonestuse 2D joonise ja 3D mudeli ühine kest. Jüri 24.12.2026 (päris Windowsis proovitud 1.26.0 kohta): "2D on täitsa katki,
' vaated halvad, joonistada sellega ei saa; 3D ei ole ligilähedane". Põhjused, mis tema ekraanilt näha olid: paneeli "Muuda" tekst lõigati
' pooleks ja nupupildid olid 16 pikslit (suure eraldusega ekraan), jooned olid peened tumepunased mustal taustal, käsk lõppes pärast ühte
' joont, vaade algas väga suure suurendusega. Uus kest: lint sakkidega (CadRibbon), vasakul struktuur, valikud ja käsu sisestusväljad,
' hele lõuend võrgu ja telgedega, all tume olekuriba – paigutus nagu tema 3D CAD-il. Käskude sisu (CADability) jäi samaks.

Partial Friend NotInheritable Class CadWorkspace

    ' 1.28.0: vasakul on kitsas tööriistariba (CadSideBar), all üks riba: käsu juhis, täpne sisestus, haaramise ja muud lülitid,
    ' joone värv ja tüüp, objektide arv. Käsu väljad (CADability) on lõuendi paremas ülanurgas ja ilmuvad ainult siis, kui käsk käib või
    ' midagi on valitud – 1.27.x suur infopaneel vasakul on ära (Jüri: "vasakul seda suurt infot ei pea olema").
    Private sideBar As CadSideBar
    Private ReadOnly bottomBar As New Panel With {.Dock = DockStyle.Bottom, .Height = 34}
    Private ReadOnly optionsPanel As New FlowLayoutPanel With {.Dock = DockStyle.Right, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
        .FlowDirection = FlowDirection.LeftToRight, .WrapContents = False, .Margin = Padding.Empty}
    Private ReadOnly toolsPanel As New FlowLayoutPanel With {.Dock = DockStyle.Left, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
        .FlowDirection = FlowDirection.LeftToRight, .WrapContents = False, .Margin = Padding.Empty}
    ' Command: käsu nimi, mille käimise ajal nupp on esile tõstetud ("" – nupp ei käivita käsku).
    Private ReadOnly toolButtons As New List(Of (Box As Button, Icon As String, Command As String))
    Private ReadOnly penHost As New Panel With {.Dock = DockStyle.Right, .Width = 190}
    Private ReadOnly countLabel As New Label With {.Dock = DockStyle.Right, .AutoSize = False, .Width = 150, .TextAlign = ContentAlignment.MiddleCenter, .AutoEllipsis = True}
    Private ReadOnly commandHost As New Panel With {.Visible = False, .BorderStyle = BorderStyle.FixedSingle}
    Private ReadOnly lineTypeBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 140}
    Private ReadOnly colourSwatch As New Panel With {.Width = 28, .Height = 18, .BorderStyle = BorderStyle.FixedSingle, .BackColor = Color.Black}
    Private ReadOnly lineTypeCaption As Label = Nothing
    Private snapCaption As Label
    Private fieldsCheck As CheckBox
    Private showFields As Boolean = True
    Private darkCanvas As Boolean = True
    Private sideKeys As New Dictionary(Of String, List(Of String))
    Private ReadOnly stateChecks As New List(Of (Box As CheckBox, MenuId As String))
    Private repeatCheck As CheckBox
    Private auxCheck As CheckBox
    Private liveCheck As CheckBox
    Private explorerMoved As Boolean
    Private shownStyle As Integer = -1
    Private lastStructureCount As Integer = -1
    Private lastStructureCheck As Date
    Private drawingPen As CADability.Attribute.LineWidth
    Private selecting As Boolean = True
    Private optionsApplied As Boolean

    ' ---------- lint ----------

    ' Käsk, mis jääb käima (joonistamine, muutmine): nupp on esile tõstetud, kuni käsk lõpeb.
    Private Sub Cmd(caption As String, tip As String, menuId As String, icon As String, Optional large As Boolean = False, Optional iconOnly As Boolean = False)
        ribbon.AddItem(caption, tip, large, menuId, -1, Sub() RunFlatCommand(menuId, caption), iconOnly, iconKey:=icon, sticky:=True)
    End Sub

    ' Käsk, mis tehakse kohe ära (tagasivõtmine, suum, vaate suund).
    Private Sub Once(caption As String, tip As String, menuId As String, icon As String, Optional large As Boolean = False, Optional iconOnly As Boolean = False)
        ribbon.AddItem(caption, tip, large, menuId, -1, Sub() RunFlatCommand(menuId, caption), iconOnly, iconKey:=icon)
    End Sub

    Private Sub Act(caption As String, tip As String, icon As String, run As Action, Optional large As Boolean = False, Optional iconOnly As Boolean = False,
                    Optional isChecked As Func(Of Boolean) = Nothing, Optional sticky As Boolean = False)
        ribbon.AddItem(caption, tip, large, Nothing, -1, run, iconOnly, isChecked:=isChecked, iconKey:=icon, sticky:=sticky)
    End Sub

    Private Sub StepColumn()
        Once("Võta tagasi", "Võta viimane samm tagasi (Ctrl+Z).", "Edit.Undo", "undo", iconOnly:=True)
        Once("Tee uuesti", "Tee tagasi võetud samm uuesti (Ctrl+Y).", "Edit.Redo", "redo", iconOnly:=True)
        Once("Kustuta valitud", "Kustuta valitud objektid (Delete).", "Object.Delete", "delete", iconOnly:=True)
    End Sub

    Private Sub SelectGroup()
        ribbon.AddGroup("Vali")
        Act("Vali", "Lõpeta käsk ja vali objekte: klõps objektil või raam ümber. Sama teeb Esc.", "select", Sub() StopCommand(), True, isChecked:=Function() selecting)
        StepColumn()
    End Sub

    Private Sub ViewColumn()
        ribbon.AddGroup("Vaade")
        Once("Kõik nähtavale", "Mahuta kogu joonis vaatesse.", "Zoom.Total", "zoomfit", iconOnly:=True)
        Cmd("Suumi aknaga", "Tõmba raam ümber ala, mida suurendada.", "Zoom.Detail", "zoomwindow", iconOnly:=True)
        Once("Isomeetria", "Ruumiline vaade.", "Projection.Direction.Isometric", "viewiso", iconOnly:=True)
        Once("Pealt", "Vaade pealt.", "Projection.Direction.FromTop", "viewtop", iconOnly:=True)
        Once("Eest", "Vaade eest.", "Projection.Direction.FromFront", "viewfront", iconOnly:=True)
        Once("Paremalt", "Vaade paremalt.", "Projection.Direction.FromRight", "viewright", iconOnly:=True)
    End Sub

    Private Sub BuildRibbon()
        ribbon.AddTab("Fail", accent:=True)
        ribbon.AddGroup("Joonis")
        Act("Uus", "Alusta tühja joonist või mudelit.", "new", Sub() NewModel(), True)
        Act("Ava", "Ava joonis või mudel (DXF, DWG, STEP).", "open", Sub() ChooseFile(), True)
        Act("Salvesta DXF", "Salvesta 2D-joonis DXF-failina.", "savedxf", Sub() SaveAs("dxf"), True)
        Act("Salvesta STEP", "Salvesta mudel STEP-failina.", "savestep", Sub() SaveAs("stp"), True)
        ribbon.AddGroup("Painutus")
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)

        BuildFlatTabs()

        ' 3D töösakk: eskiis, eskiisist keha, valmis kehad, liitmine ja servad.
        BuildSheetTab()
        BuildTubeTab()
        ribbon.AddTab("Kehad", "3d")
        SelectGroup()
        ribbon.AddGroup("Eskiis")
        Cmd("Joon", "Joon: klõpsa alguspunkt, siis klõpsa lõpp-punkt või trüki pikkus (100) või pikkus ja nurk (100<45) ja vajuta Enter. Järgmine joon jätkub eelmise otsast; Esc lõpetab.", "Constr.Line.TwoPoints", "line", True)
        Cmd("Ristkülik", "Ristkülik: klõpsa esimene nurk, siis klõpsa vastasnurk või trüki laius ja kõrgus (300 200) ja vajuta Enter.", "Constr.Rect.2DiagonalPoints", "rect", True)
        Cmd("Ring", "Ring: klõpsa keskpunkt, siis klõpsa punkt ringil või trüki raadius (25) ja vajuta Enter.", "Constr.Circle.CenterRadius", "circle", True)
        Cmd("Murdjoon", "Mitmest lõigust joon; topeltklõps või Enter lõpetab.", "Constr.Polyline", "polyline")
        Cmd("Kaar", "Kaar läbi kolme punkti.", "Constr.Arc.3Points", "arc")
        Cmd("Ellips", "Ellips: keskpunkt ja kaks raadiust.", "Constr.Ellipse.CenterRadius", "ellipse")
        ribbon.AddGroup("Eskiisist kehaks")
        Cmd("Pressi välja", "Tee kinnisest kontuurist või pinnast keha (extrude).", "Constr.Solid.FaceExtrude", "extrude", True)
        Cmd("Pöördkeha", "Pööra kontuur ümber telje kehaks.", "Constr.Solid.FaceRotate", "revolve", True)
        Cmd("Tõmba pinda", "Lükka või tõmba keha pinda (push/pull).", "PushPull", "pushpull", True)
        ribbon.AddGroup("Kehad")
        Cmd("Kast", "Risttahukas.", "Constr.Box", "box", True)
        Cmd("Silinder", "Silinder.", "Constr.Cylinder", "cylinder", True)
        Cmd("Koonus", "Koonus.", "Constr.Cone", "cone")
        Cmd("Kera", "Kera.", "Constr.Sphere", "sphere")
        Cmd("Rõngas", "Rõngas (torus).", "Constr.Torus", "torus")
        ribbon.AddGroup("Liida ja lõika")
        Step3("Liida", "Liida kaks keha üheks.", "union", Function() StepsCombine(Merging.Unite), True)
        Step3("Lahuta", "Lõika üks keha teisest välja.", "subtract", Function() StepsCombine(Merging.Subtract), True)
        Step3("Ühisosa", "Jäta alles kahe keha ühisosa.", "intersect", Function() StepsCombine(Merging.Common), True)
        ribbon.AddGroup("Servad ja seinad")
        Cmd("Ümarda servad", "Ümarda keha servad.", "Fillet", "fillet3d", True)
        Cmd("Faasi servad", "Faasi keha servad.", "Chamfer", "chamfer3d", True)
        Cmd("Õõnesta", "Tee kehast kindla seinapaksusega kest.", "MakeHollow", "shell", True)
        ribbon.AddGroup("Leht ja keha")
        Act("Leht kehaks", "Tee lehtdetailist tavaline keha: siis töötavad sellel ka selle saki käsud.", "sheetsolid", Sub() SheetsToSolids())
        Act("Keha leheks", "Tee ühe paksusega kehast lehtdetail: seinu saab muuta ja detaili lahti laotada.", "solidsheet", Sub() SolidToSheet())
        ribbon.AddGroup("Painutus")
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)
        ViewColumn3D()

        ribbon.AddTab("Muuda", "3d")
        ribbon.AddGroup("Samm")
        StepColumn()
        ribbon.AddGroup("Teisalda")
        Cmd("Nihuta", "Nihuta valitud objekte.", "Object.Move", "move", True)
        Cmd("Pööra", "Pööra valitud objekte ümber punkti.", "Object.Rotate", "rotate", True)
        Cmd("Peegelda", "Peegelda valitud objekte joone suhtes.", "Object.Reflect", "mirror", True)
        Cmd("Skaleeri", "Muuda valitud objektide suurust.", "Object.Scale", "scale", True)
        ribbon.AddGroup("Kopeeri")
        Cmd("Ridadesse", "Kopeeri valitud objektid ridadesse ja veergudesse.", "Copy.Matrix", "copygrid", True)
        Cmd("Ringi", "Kopeeri valitud objektid ringi peale.", "Copy.Circular", "copyring", True)
        ribbon.AddGroup("Nurgad")
        Cmd("Faas", "Faas: lõika kahe joone nurk maha.", "Cut.Off", "chamfer", True)
        Cmd("Ümardus", "Ümarda kahe joone nurk raadiusega.", "Round.Off", "fillet", True)
        Cmd("Ümarda sissepoole", "Ümarda nurk sissepoole.", "Round.In", "filletin")
        Cmd("Mitu nurka", "Ümarda mitu nurka korraga.", "RoundMultiple", "filletmulti")
        ribbon.AddGroup("Paranda")
        Cmd("Kärbi", "Kärbi joont teise joone juurest.", "Trim", "trim", True)
        Cmd("Pikenda", "Pikenda joon teise jooneni.", "Expand", "extend", True)
        Cmd("Poolita", "Lõika joon lõikepunktist kaheks.", "Trim.Split", "split")
        Cmd("Ühenda", "Vii kahe joone otsad nende lõikepunktis kokku.", "Connect", "connect")
        Cmd("Samakaugus", "Joon või kontuur kindlal kaugusel olemasolevast.", "Aequidist", "offset")
        ribbon.AddGroup("Värv ja joonetüüp")
        Act("Joonise värv…", "Vali värv, millega uued jooned tehakse.", "colour", Sub() ChooseColour(False))
        Act("Valitute värv…", "Anna valitud objektidele teine värv.", "coloursel", Sub() ChooseColour(True))
        Act("Joonetüüp valitutele", "Anna valitud objektidele all ribal valitud joonetüüp.", "linetype", Sub() ApplyLineTypeToSelection())
        ribbon.AddGroup("Mõõt")
        Act("Raadius…", "Muuda valitud kaarte (ümarduste) raadiust.", "radius", Sub() ChangeRadius(False))
        Act("Läbimõõt…", "Muuda valitud ringide läbimõõtu.", "diameter", Sub() ChangeRadius(True))

        ribbon.AddTab("Mõõdud", "3d")
        ribbon.AddGroup("Mõõda (joonisele ei lisata)")
        Act("Mõõda kaugust", "Mõõda kaugust kahe punkti vahel: kaugus, ΔX, ΔY ja nurk. Tulemus on all olekuribal.", "measure", Sub() StartMeasure(), True, sticky:=True)
        Act("Mõõda valitut", "Valitud objektide pikkus, raadius, läbimõõt ja nurk. Tulemus on all olekuribal.", "measureobj", Sub() MeasureSelection(), True)
        ribbon.AddGroup("Lisa mõõt joonisele")
        Cmd("Horisontaalmõõt", "Horisontaalmõõt.", "Constr.Horizontal.Dimension", "dimh")
        Cmd("Vertikaalmõõt", "Vertikaalmõõt.", "Constr.Vertical.Dimension", "dimv")
        Cmd("Kaldmõõt", "Kaldmõõt piki joont.", "Constr.Sloping.Dimension", "dimslope")
        Cmd("Kaugus objektide vahel", "Kaugus kahe objekti vahel.", "Constr.Distance.Dimension", "dimdist")
        Cmd("Raadiuse mõõt", "Raadiuse mõõt.", "Constr.Radius.Dimension", "radius")
        Cmd("Läbimõõdu mõõt", "Läbimõõdu mõõt.", "Constr.Diameter.Dimension", "diameter")
        Cmd("Nurga mõõt", "Nurga mõõt.", "Constr.Angle.Dimension.Objects", "dimangle")
        Cmd("Punkti koordinaadid", "Punkti koordinaadid.", "Constr.Point.Dimension", "dimpoint")
        Cmd("Viide tekstiga", "Viide tekstiga.", "Constr.Labeling.Dimension", "label")

        ribbon.AddTab("Vaade", "3d")
        ribbon.AddGroup("Suum")
        Once("Kõik nähtavale", "Mahuta kogu joonis vaatesse.", "Zoom.Total", "zoomfit", True)
        Cmd("Suumi aknaga", "Tõmba raam ümber ala, mida suurendada.", "Zoom.Detail", "zoomwindow", True)
        Once("Suurenda", "Suurenda.", "Zoom.DetailPlus", "zoomin")
        Once("Vähenda", "Vähenda.", "Zoom.DetailMinus", "zoomout")
        Once("Värskenda pilti", "Joonista pilt uuesti.", "Repaint", "refresh")
        ViewColumn3D()
    End Sub

    ' Lõpetab käimasoleva käsu ja läheb tagasi valimisse (sama mis Esc).
    Private Sub StopCommand()
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            runningStatus = Nothing
            chainEnd = Nothing
            exactBox.Clear()
            If Not TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.SelectObjectsAction Then cad.CadFrame.RemoveActiveAction()
            Dim resumed = RunningSteps()
            If resumed IsNot Nothing Then
                ' Suum lõppes: pooleli käsk jätkab samalt sammult.
                StepShown(resumed)
                cad.CadCanvas.Focus()
                Return
            End If
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
            If copiesBox.Visible Then
                copiesBox.Visible = False
                copiesLabel.Visible = False
                PlaceCommandPanel()
            End If
            startSelection = New List(Of Piece)
            If distanceShown Then Report("")
            lastStateCheck = Date.MinValue
            ShowButtons()
            RefreshMarks()
            cad.CadCanvas.Focus()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: käsu lõpetamine", ex.Message)
        End Try
    End Sub

    ' ---------- alumine riba ja vasak tööriistariba ----------

    Private Function OptionCheck(caption As String, tip As String) As CheckBox
        Dim box As New CheckBox With {.Text = DxfSorter.UiText.Translate(caption), .AutoSize = True, .AutoCheck = False, .Appearance = Appearance.Button,
            .FlatStyle = FlatStyle.Flat, .TextAlign = ContentAlignment.MiddleCenter, .Margin = New Padding(1, 0, 1, 0), .Font = New Font("Segoe UI", 8.5F),
            .TabStop = False, .Tag = "cad-toggle"}
        flatTips.SetToolTip(box, DxfSorter.UiText.Translate(tip))
        optionsPanel.Controls.Add(box)
        Return box
    End Function

    Private Sub StateCheck(caption As String, tip As String, menuId As String)
        Dim box = OptionCheck(caption, tip)
        AddHandler box.Click, Sub()
                                  RunCommand(menuId)
                                  lastStateCheck = Date.MinValue
                                  SaveOptions()
                              End Sub
        stateChecks.Add((box, menuId))
    End Sub

    Private ReadOnly flatTips As New ToolTip()

    Private Sub BuildBars()
        sideBar = New CadSideBar(ribbon)
        AddHandler sideBar.ItemRightClicked, AddressOf SideItemMenu
        AddHandler ribbon.ItemRightClicked, AddressOf RibbonItemMenu
        StateCheck("Võrk", "Abivõrk: näita abivõrku ja haara selle punktidesse.", "Activate.Grid")
        StateCheck("Orto", "Orto: joonista ainult horisontaalis ja vertikaalis.", "Activate.Ortho")
        snapCaption = New Label With {.Text = DxfSorter.UiText.Translate("Haara:"), .AutoSize = True, .Margin = New Padding(10, 0, 2, 0), .Font = New Font("Segoe UI", 8.5F)}
        optionsPanel.Controls.Add(snapCaption)
        StateCheck("Otsad", "Haara joonte lõpp- ja keskpunkte.", "Snap.ObjectSnapPoint")
        StateCheck("Joonel", "Haara lähimat punkti joonel.", "Snap.ObjectPoint")
        StateCheck("Risti", "Haara punkti, kus joon on teisega risti.", "Snap.DropPoint")
        StateCheck("Keskpunkt", "Haara ringide ja kaarte keskpunkte.", "Snap.ObjectCenter")
        StateCheck("Puutuja", "Haara puutepunkte.", "Snap.TangentPoint")
        StateCheck("Lõikepunkt", "Haara joonte lõikepunkte.", "Snap.Intersections")
        repeatCheck = OptionCheck("Korda", "Korda joonistuskäsku, kuni vajutad Esc: pärast joone lõpetamist algab sama käsk uuesti.")
        repeatCheck.Margin = New Padding(10, 0, 1, 0)
        AddHandler repeatCheck.Click, Sub()
                                          ToggleRepeat()
                                          lastStateCheck = Date.MinValue
                                          SaveOptions()
                                      End Sub
        continueCheck = OptionCheck("Jätka", "Käsk Joon: järgmine joon algab eelmise joone lõpp-punktist, kuni vajutad Esc.")
        continueCheck.Checked = continueLines
        AddHandler continueCheck.Click, Sub()
                                            continueLines = Not continueLines
                                            continueCheck.Checked = continueLines
                                            If Not continueLines Then chainEnd = Nothing
                                            SaveOptions()
                                        End Sub
        auxCheck = OptionCheck("Abijooned", "Näita abijooni: peida abijooned ajutiselt või too need tagasi.")
        AddHandler auxCheck.Click, Sub()
                                       ShowAuxLines(Not auxShown)
                                       lastStateCheck = Date.MinValue
                                   End Sub
        liveCheck = OptionCheck("Mõõt hiirel", "Joonistamise ajal on hiire kõrval joone pikkus ja nurk, ringi läbimõõt või ristküliku laius ja kõrgus.")
        liveCheck.Checked = liveSizes
        AddHandler liveCheck.Click, Sub()
                                        liveSizes = Not liveSizes
                                        liveCheck.Checked = liveSizes
                                        SaveOptions()
                                    End Sub
        fieldsCheck = OptionCheck("Väljad", "Näita käsu välju ja valitud objekti omadusi lõuendi paremas ülanurgas, kui käsk või valik neid vajab.")
        fieldsCheck.Checked = showFields
        AddHandler fieldsCheck.Click, Sub()
                                          showFields = Not showFields
                                          fieldsCheck.Checked = showFields
                                          ShowFieldsIfNeeded()
                                          SaveOptions()
                                      End Sub
        flatTips.SetToolTip(colourSwatch, DxfSorter.UiText.Translate("Värv, millega uued jooned tehakse. Klõps muudab."))
        flatTips.SetToolTip(lineTypeBox, DxfSorter.UiText.Translate("Joonetüüp, millega uued jooned tehakse."))
        AddHandler colourSwatch.Click, Sub() ChooseColour(False)
        colourSwatch.Cursor = Cursors.Hand
        lineTypeBox.Font = New Font("Segoe UI", 9.0F)
        AddHandler lineTypeBox.SelectedIndexChanged, Sub() ChooseLineType()
        lineTypeBox.Dock = DockStyle.Fill
        colourSwatch.Dock = DockStyle.Left
        penHost.Controls.Add(lineTypeBox)
        penHost.Controls.Add(colourSwatch)
        BuildExactInput()
        BuildCommandPanel()
        BuildToolButtons()
        countLabel.Font = New Font("Segoe UI", 8.5F)
        ' Dokkimine: viimasena lisatu on kõige paremal (vasakpoolsel ribal kõige vasakul).
        bottomBar.Controls.Add(optionsPanel)
        bottomBar.Controls.Add(toolsPanel)
        bottomBar.Controls.Add(penHost)
        bottomBar.Controls.Add(countLabel)
        host.Controls.Add(commandHost)
        LoadSideKeys()
        AddHandler Resize, Sub() ApplySizes()
        AddHandler ribbon.TabChanged, Sub() ShowBottomTools()
        AddHandler ribbon.Pressing, Sub(e) e.Cancel = Not CommitPanel()
        AddHandler ribbon.TabChanged, Sub()
                                          ShowRightPanel()
                                          If SideMode() = shownSide OrElse Not sideKeys.ContainsKey(SideMode()) Then Return
                                          ApplySideBar()
                                      End Sub
        AddHandler host.Resize, Sub() PlaceFields()
    End Sub

    ' Mõõdud ekraani DPI järgi. Vormi automaatne skaleerimine käib ainult vormi avamisel olemas olnud juhtelementide kohta ja teeb seda
    ' ühe korra; siin pannakse õiged mõõdud iga kord uuesti, et tulemus oleks sama sõltumata sellest, millal osa loodi.
    Private Sub ApplySizes()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim dark = AppTheme.Dark
        Dim strip = If(dark, Color.FromArgb(30, 38, 48), Color.FromArgb(228, 232, 238))
        Dim ink = If(dark, Color.Gainsboro, Color.FromArgb(34, 42, 54))
        Dim paper = If(dark, Color.FromArgb(44, 54, 66), Color.White)
        Dim accent = If(dark, Color.FromArgb(52, 92, 150), Color.FromArgb(198, 220, 250))
        Dim barHeight = CInt(36 * ratio)
        bottomBar.BackColor = strip
        optionsPanel.BackColor = strip
        optionsPanel.Padding = New Padding(CInt(6 * ratio), CInt(4 * ratio), CInt(6 * ratio), 0)
        For Each child As Control In optionsPanel.Controls
            child.ForeColor = ink
            Dim toggle = TryCast(child, CheckBox)
            If toggle Is Nothing Then
                child.BackColor = strip
                child.Margin = New Padding(CInt(10 * ratio), CInt(6 * ratio), CInt(2 * ratio), 0)
                Continue For
            End If
            toggle.FlatAppearance.BorderColor = If(dark, Color.FromArgb(70, 84, 100), Color.FromArgb(178, 188, 202))
            toggle.FlatAppearance.CheckedBackColor = accent
            toggle.BackColor = paper
            toggle.MinimumSize = New Size(0, CInt(27 * ratio))
        Next
        toolsPanel.BackColor = strip
        toolsPanel.Padding = New Padding(CInt(6 * ratio), CInt(4 * ratio), 0, 0)
        For Each tool In toolButtons
            tool.Box.Size = New Size(CInt(30 * ratio), CInt(28 * ratio))
            tool.Box.FlatAppearance.BorderSize = 0
            tool.Box.MinimumSize = Size.Empty
            tool.Box.Padding = Padding.Empty
            tool.Box.Margin = New Padding(If(tool.Icon = "measure", CInt(12 * ratio), 0), 0, 0, 0)
            If CStr(tool.Box.Tag) <> ToolLook() Then
                tool.Box.Tag = ToolLook()
                Dim old = tool.Box.Image
                tool.Box.Image = CadIcons.Render(tool.Icon, CInt(20 * ratio), dark)
                old?.Dispose()
            End If
        Next
        StyleCommandPanel(strip, ink, paper)
        StyleSheetPanel(strip, ink, paper)
        StyleTubePanel(strip, ink, paper)
        StylePartBar(strip, ink, paper, accent)
        penHost.Width = CInt(190 * ratio)
        penHost.Padding = New Padding(CInt(8 * ratio), CInt(5 * ratio), CInt(4 * ratio), CInt(5 * ratio))
        penHost.BackColor = strip
        colourSwatch.Width = CInt(30 * ratio)
        countLabel.Width = CInt(130 * ratio)
        ShowBottomTools()
        ArrangeBottomBar(barHeight)
        ShowToolStates()
        countLabel.BackColor = strip
        countLabel.ForeColor = If(dark, Color.FromArgb(160, 172, 188), Color.FromArgb(104, 114, 128))
        commandHost.BackColor = paper
        PlaceFields()
        sideBar.Invalidate()
        ShowStatusColours()
    End Sub

    ' 1.39.0: kitsamas aknas kattusid mõõtmise nupud haaramise lülititega ja osa jäi peitu. Kui kõik ühte ritta ei mahu, on lülitid
    ' teisel real.
    ' 3D lehtdetaili sakil haaramise lüliteid ega joone värvi ei ole vaja (koht loetakse seinalt); üldiste kehade sakkidel on.
    Private Sub ShowBottomTools()
        Dim wanted = draftStyle OrElse ribbon.OnSideTab
        If bottomToolsShown = wanted Then Return
        bottomToolsShown = wanted
        optionsPanel.Visible = wanted
        penHost.Visible = wanted
        ArrangeBottomBar(CInt(36 * Math.Max(1.0, DeviceDpi / 96.0)))
    End Sub

    Private bottomToolsShown As Boolean = True

    Private Sub ArrangeBottomBar(rowHeight As Integer)
        Dim need = If(draftStyle, toolsPanel.PreferredSize.Width, 0) + If(bottomToolsShown, optionsPanel.PreferredSize.Width + penHost.Width, 0) + countLabel.Width
        Dim twoRows = bottomBar.ClientSize.Width > 0 AndAlso need > bottomBar.ClientSize.Width
        Dim wanted = If(twoRows, 2 * rowHeight, rowHeight)
        Dim side = If(twoRows, DockStyle.Bottom, DockStyle.Right)
        If optionsPanel.Dock <> side Then
            bottomBar.SuspendLayout()
            optionsPanel.AutoSize = Not twoRows
            optionsPanel.Dock = side
            If twoRows Then optionsPanel.Height = rowHeight
            ' Dokkimise järjekord: viimane laps saab koha esimesena.
            bottomBar.Controls.SetChildIndex(optionsPanel, If(twoRows, bottomBar.Controls.Count - 1, 0))
            bottomBar.ResumeLayout()
        End If
        If twoRows AndAlso optionsPanel.Height <> rowHeight Then optionsPanel.Height = rowHeight
        ' Kitsal ekraanil on tööriistad tähtsamad kui elementide arv.
        Dim counted = bottomBar.ClientSize.Width <= 0 OrElse If(draftStyle, toolsPanel.PreferredSize.Width, 0) + penHost.Width + countLabel.Width <= bottomBar.ClientSize.Width
        If countLabel.Visible <> counted Then countLabel.Visible = counted
        If bottomBar.Height <> wanted Then bottomBar.Height = wanted
    End Sub

    ''' <summary>All ribal on esile tõstetud nupp, mille käsk parajasti käib (kuni Esc), ja sisse lülitatud kontroll.</summary>
    Private Sub ShowToolStates()
        Dim running = RunningSteps()?.Title
        Dim strip = toolsPanel.BackColor
        Dim active = If(AppTheme.Dark, Color.FromArgb(52, 92, 150), Color.FromArgb(172, 206, 250))
        For Each tool In toolButtons
            Dim isOn = (tool.Command <> "" AndAlso tool.Command = running) OrElse (tool.Icon = "jointsopen" AndAlso jointsShown = 1) OrElse (tool.Icon = "joints" AndAlso jointsShown = 2)
            Dim wanted = If(isOn, active, strip)
            If tool.Box.BackColor <> wanted Then tool.Box.BackColor = wanted
        Next
    End Sub

    ' Käsu väljad (CADability sisestusväljad ja valitud objekti omadused) on lõuendi paremas ülanurgas lõuendi peal: lõuendi suurus
    ' ei muutu, kui need ilmuvad või kaovad.
    Private Sub PlaceFields()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim wide = CInt(Math.Min(310 * ratio, Math.Max(120.0, host.Width * 0.4)))
        Dim tall = CInt(Math.Min(440 * ratio, Math.Max(80.0, host.Height - 16 * ratio)))
        Dim place As New Rectangle(host.Width - wide - CInt(8 * ratio), CInt(8 * ratio), wide, tall)
        If commandHost.Bounds <> place Then commandHost.Bounds = place
        If commandHost.Visible Then commandHost.BringToFront()
    End Sub

    ' Väljad on ainult 3D mudelil ja ainult siis, kui neid on vaja: käsk käib või midagi on valitud (ja lüliti "Väljad" on sees).
    ' 2D-s neid ei ole (1.37.0, Jüri: "see ei meeldi mulle"): kõik mõõdud küsib käsurida lõuendi all.
    Private Sub ShowFieldsIfNeeded()
        If cad Is Nothing Then Return
        Dim wanted = False
        If showFields AndAlso Not draftStyle Then
            Dim current = cad.CadFrame.ActiveAction
            wanted = Not (current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction OrElse TypeOf current Is StepAction) OrElse SelectedObjects().Count > 0
        End If
        If commandHost.Visible = wanted Then Return
        If wanted Then PlaceFields()
        commandHost.Visible = wanted
        If wanted Then commandHost.BringToFront()
    End Sub

    ' Juhis käsureal: käsu ajal sinine ja paks, et see silma jääks.
    Private ReadOnly promptFont As New Font("Segoe UI", 9.5F)
    Private ReadOnly promptBoldFont As New Font("Segoe UI Semibold", 9.5F)

    Private Sub ShowStatusColours()
        statusLabel.BackColor = If(AppTheme.Dark, Color.FromArgb(30, 38, 48), Color.FromArgb(228, 232, 238))
        statusLabel.ForeColor = If(selecting, If(AppTheme.Dark, Color.Gainsboro, Color.FromArgb(34, 42, 54)), If(AppTheme.Dark, Color.FromArgb(130, 190, 255), Color.FromArgb(16, 92, 190)))
        statusLabel.Font = If(selecting, promptFont, promptBoldFont)
    End Sub

    Private Function ToolLook() As String
        Return If(AppTheme.Dark, "tume", "hele") & DeviceDpi.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    ' Väikesed pildinupud lõuendi all: vaade ja mõõtmine (samas kohas nagu tema 2D CAD-is).
    ' Käsk all ribal: sama nupp uuesti klõpsates lõpetab käsu nagu Esc.
    Private Sub ToolStep(icon As String, command As String, tip As String, plan As Func(Of IEnumerable(Of CadStep)))
        ToolButton(icon, tip, Sub()
                                  If RunningSteps()?.Title = command Then StopCommand() Else StartSteps(command, plan)
                              End Sub, command)
    End Sub

    Private Sub ToolButton(icon As String, tip As String, run As Action, Optional command As String = "")
        Dim box As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False, .AccessibleName = DxfSorter.UiText.Translate(tip), .Margin = Padding.Empty}
        flatTips.SetToolTip(box, DxfSorter.UiText.Translate(tip))
        AddHandler box.Click, Sub() run()
        toolButtons.Add((box, icon, command))
        toolsPanel.Controls.Add(box)
    End Sub

    Private Sub BuildToolButtons()
        ToolButton("zoomfit", "Mahuta kogu joonis vaatesse (Ctrl+Enter, kui käsk ei käi).", Sub() RunCommand("Zoom.Total"))
        ToolButton("zoomwindow", "Suurenda ala: klõpsa selle kahte vastasnurka.", Sub() StartSteps("Suumi aknaga", Function() StepsZoomWindow(), True))
        ToolButton("viewprev", "Mine tagasi eelmise vaate juurde.", Sub() PreviousView())
        ToolButton("viewsave", "Jäta praegune vaade meelde.", Sub() SaveView())
        ToolButton("viewget", "Too meelde jäetud vaade tagasi.", Sub() RecallView())
        ToolButton("jointsopen", "Näita lahtiseid otsi punaselt ja kohti, kus on üle kahe elemendi, kollaselt.", Sub() ShowJoints(1))
        ToolButton("joints", "Näita kõiki otspunkte: roheline = kinni, punane = lahti, kollane = üle kahe elemendi.", Sub() ShowJoints(2))
        ToolStep("doubles", "Topeltjooned", "Leia jooned, mis on teise joone all topelt (laser lõikaks sama koha kaks korda), ja kustuta need Enteriga.", Function() StepsDoubles())
        ' Mõõtmine nagu tema 2D CAD-is: klõps lülitab sisse, väärtus on hiire kõrval, kuni Esc.
        ToolStep("measure", "Mõõda kaugust", "Kaugus kahe punkti vahel: kaugus, ΔX, ΔY ja nurk.", Function() StepsMeasure(""))
        ToolStep("measurep", "Punkti koordinaadid", "Klõpsatud punkti X ja Y.", Function() StepsMeasurePoint())
        ToolStep("measurex", "Mõõda X", "Horisontaalne vahe kahe punkti vahel.", Function() StepsMeasure("X"))
        ToolStep("measurey", "Mõõda Y", "Vertikaalne vahe kahe punkti vahel.", Function() StepsMeasure("Y"))
        ToolStep("measurec", "Mõõda ringi", "Ringi või kaare raadius, läbimõõt ja keskpunkt.", Function() StepsMeasureCircle())
        ToolStep("measurea", "Mõõda nurka", "Nurk kahe sirge vahel; paralleelsetel sirgetel nende vahe.", Function() StepsMeasureAngle())
        ToolStep("measureobj", "Mõõda pikkust", "Elemendi pikkus ning kogu kontuuri pikkus ja pindala.", Function() StepsMeasureLength())
    End Sub

    ' ---------- valikute vaikeseaded ja meelespidamine ----------

    ' 1.27.3: haaramise valikud ja käsu kordamine jäävad meelde. Enne olid need pärast iga käivitamist välja lülitatud ja uut joont ei
    ' saanud eelmise joone otsa külge – kinnist kontuuri ei olnud võimalik joonistada. Esimesel korral on sees lõpp- ja keskpunktide,
    ' ringi keskpunkti ja lõikepunktide haaramine ning käsu kordamine.
    Private Shared ReadOnly OptionDefaults As New Dictionary(Of String, Boolean) From {
        {"Activate.Grid", False}, {"Activate.Ortho", False}, {"Snap.ObjectSnapPoint", True}, {"Snap.ObjectPoint", True}, {"Snap.DropPoint", False},
        {"Snap.ObjectCenter", True}, {"Snap.TangentPoint", False}, {"Snap.Intersections", True}, {"Kordus", True}, {"Jatka", False}, {"Tume", True}, {"Valjad", True}, {"Moothiirel", True}}

    Private Shared Function OptionsFile() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "joonestus-valikud.txt")
    End Function

    Private Function CommandChecked(menuId As String) As Boolean?
        Dim state As New CADability.UserInterface.CommandState()
        If cad.CadFrame.OnUpdateCommand("MenuId." & menuId, state) Then Return state.Checked
        Return Nothing
    End Function

    Private Sub ApplySavedOptions()
        If optionsApplied OrElse cad Is Nothing Then Return
        optionsApplied = True
        Try
            ' Haaramise ja valimise ulatus pikslites ekraani eralduse järgi: CADability vaikimisi 5 pikslit on 4K-ekraanil 150 % suurenduse
            ' juures nii väike, et joone otsa ei saanud pihta (proovitud: 8 piksli kauguselt ei haaranud, 3 piksli kauguselt haaras).
            Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
            CADability.Settings.GlobalSettings.SetValue("Select.PickRadius", CInt(Math.Round(7 * ratio)))
            CADability.Settings.GlobalSettings.SetValue("Select.HandleSize", CInt(Math.Round(3 * ratio)))
            CADability.Settings.GlobalSettings.SetValue("Select.DragWidth", CInt(Math.Round(5 * ratio)))
            Dim wanted As New Dictionary(Of String, Boolean)(OptionDefaults)
            If File.Exists(OptionsFile()) Then
                For Each row In File.ReadAllLines(OptionsFile())
                    Dim parts = row.Split("="c)
                    If parts.Length = 2 AndAlso wanted.ContainsKey(parts(0).Trim()) Then wanted(parts(0).Trim()) = parts(1).Trim() = "1"
                Next
                ' 1.36.0: kursor hakkab kinni ka joonele. Varem salvestatud valikutes oli see väljas; muudetakse üks kord.
                Dim stored = File.ReadAllLines(OptionsFile())
                If Not stored.Contains("Versioon=2") AndAlso Not stored.Contains("Versioon=3") Then
                    wanted("Snap.ObjectPoint") = True
                    wanted("Activate.Grid") = False
                End If
                ' 1.37.0: iga joon algab uuest kohast nagu tema 2D CAD-is; valik "Jätka" toob jätkamise tagasi.
                If Not stored.Contains("Versioon=3") Then wanted("Jatka") = False
            End If
            For Each entry In stateChecks
                Dim current = CommandChecked(entry.MenuId)
                If current.HasValue AndAlso wanted.ContainsKey(entry.MenuId) AndAlso current.Value <> wanted(entry.MenuId) Then SendCommand("MenuId." & entry.MenuId)
            Next
            CADability.Settings.GlobalSettings.SetValue("Action.RepeatConstruct", wanted("Kordus"))
            continueLines = wanted("Jatka")
            If continueCheck IsNot Nothing Then continueCheck.Checked = continueLines
            darkCanvas = wanted("Tume")
            showFields = wanted("Valjad")
            liveSizes = wanted("Moothiirel")
            If liveCheck IsNot Nothing Then liveCheck.Checked = liveSizes
            If fieldsCheck IsNot Nothing Then fieldsCheck.Checked = showFields
            lastStateCheck = Date.MinValue
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: valikute taastamine", ex.Message)
        End Try
    End Sub

    Private Sub SaveOptions()
        If cad Is Nothing Then Return
        Try
            Dim rows As New List(Of String)
            For Each entry In stateChecks
                Dim current = CommandChecked(entry.MenuId)
                If current.HasValue Then rows.Add(entry.MenuId & "=" & If(current.Value, "1", "0"))
            Next
            rows.Add("Versioon=3")
            rows.Add("Kordus=" & If(RepeatSetting(), "1", "0"))
            rows.Add("Jatka=" & If(continueLines, "1", "0"))
            rows.Add("Tume=" & If(darkCanvas, "1", "0"))
            rows.Add("Valjad=" & If(showFields, "1", "0"))
            rows.Add("Moothiirel=" & If(liveSizes, "1", "0"))
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile()))
            File.WriteAllLines(OptionsFile(), rows)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: valikute salvestamine", ex.Message)
        End Try
    End Sub

    ' CADability käsu sisestusväljad (algus- ja lõpp-punkt, pikkus, nurk …) tuuakse paremalt vasakule paneelile, et lõuend saaks kogu
    ' ülejäänud laiuse. Kui CADability akna ehitus ei ole selline, nagu oodatud, jäävad väljad paremale – midagi ei kao.
    Private Sub MoveExplorer()
        If explorerMoved OrElse cad Is Nothing Then Return
        explorerMoved = True
        Try
            Dim explorer As Control = cad.PropertiesExplorer
            Dim oldHome = TryCast(explorer.Parent, SplitterPanel)
            Dim split = If(oldHome Is Nothing, Nothing, TryCast(oldHome.Parent, SplitContainer))
            If split Is Nothing OrElse oldHome.Controls.Count <> 1 Then
                Diagnostics.EventInfo("Joonestus: käsu sisestusväljad jäid paremale", "CADability akna ehitus ei ole ootuspärane")
                Return
            End If
            commandHost.Controls.Add(explorer)
            explorer.Dock = DockStyle.Fill
            If split.Panel2 Is oldHome Then split.Panel2Collapsed = True Else split.Panel1Collapsed = True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: käsu sisestusväljad jäid paremale", ex.Message)
        End Try
    End Sub

    Private Sub RefreshStructure()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim model = cad.CadFrame.Project.GetActiveModel()
        If model Is Nothing Then Return
        Dim total = model.Count
        If total = lastStructureCount AndAlso (Date.UtcNow - lastStructureCheck).TotalSeconds < 3 Then Return
        lastStructureCount = total
        lastStructureCheck = Date.UtcNow
        If draftStyle Then
            FollowSheet()
        Else
            ' Tagasivõtmine või kustutamine: valitud osa ei pruugi enam olla.
            If pickedHit.Found AndAlso Not SceneItems().Contains(pickedHit.Item) Then PickNothing()
            FollowSheet()
            FollowTube()
            Dim facts = PartFacts()
            If partNote.Text <> facts Then partNote.Text = facts
        End If
        Dim lines = 0, curves = 0, chains = 0, texts = 0, sizes = 0, solids = 0, faces = 0, helpers = 0, others = 0
        If total <= 20000 Then
            Dim all = model.AllObjects
            For index = 0 To all.Count - 1
                Dim item = all(index)
                ' Teljed nullpunktis on alati olemas: neid ei loeta.
                If IsAxisGuide(item) Then
                    total -= 1
                ElseIf item.Layer IsNot Nothing AndAlso item.Layer.Name = AuxLayerName Then
                    helpers += 1
                ElseIf TypeOf item Is CADability.GeoObject.Line Then
                    lines += 1
                ElseIf TypeOf item Is CADability.GeoObject.Ellipse Then
                    curves += 1
                ElseIf TypeOf item Is CADability.GeoObject.Polyline OrElse TypeOf item Is CADability.GeoObject.Path Then
                    chains += 1
                ElseIf TypeOf item Is CADability.GeoObject.Text Then
                    texts += 1
                ElseIf TypeOf item Is CADability.GeoObject.Dimension Then
                    sizes += 1
                ElseIf TypeOf item Is CADability.GeoObject.Solid Then
                    solids += 1
                ElseIf TypeOf item Is CADability.GeoObject.Face OrElse TypeOf item Is CADability.GeoObject.Shell Then
                    faces += 1
                Else
                    others += 1
                End If
            Next
        End If
        Dim rows As New List(Of String)
        Dim add = Sub(caption As String, count As Integer)
                      If count > 0 Then rows.Add(DxfSorter.UiText.Translate(caption) & ": " & count.ToString(Globalization.CultureInfo.CurrentCulture))
                  End Sub
        add("Jooned", lines)
        add("Ringid ja kaared", curves)
        add("Murdjooned ja kontuurid", chains)
        add("Tekstid", texts)
        add("Mõõdud", sizes)
        add("Kehad", solids)
        add("Pinnad", faces)
        add("Abijooned", helpers)
        add("Muud objektid", others)
        Dim title = DxfSorter.UiText.Translate(If(draftStyle, "Joonis", "Mudel")) & " (" & total.ToString(Globalization.CultureInfo.CurrentCulture) & ")"
        If countLabel.Text <> title Then countLabel.Text = title
        Dim detail = If(rows.Count = 0, DxfSorter.UiText.Translate("Tühi: vali ülevalt käsk ja joonista."), String.Join(vbCrLf, rows))
        If CStr(countLabel.Tag) <> detail Then
            countLabel.Tag = detail
            flatTips.SetToolTip(countLabel, detail)
        End If
        ShowPartBar()
    End Sub

    ' ---------- vaate vahetus ja lõuend ----------

    ''' <summary>2D joonis (pealtvaade, abijooned) või 3D mudel; sama kest, lindil on režiimi sakid.</summary>
    Friend Sub ShowStyle(flat As Boolean)
        ClosePopup()
        If cad IsNot Nothing AndAlso draftStyle <> flat Then EndCommands()
        draftStyle = flat
        runningStatus = Nothing
        ribbon.ShowMode(If(flat, "2d", "3d"))
        ' Käsurida (sisestus, X ja Y) on 2D joonise jaoks; 3D käsud küsivad oma väärtused käsu väljadel.
        toolsPanel.Visible = flat
        If fieldsCheck IsNot Nothing Then fieldsCheck.Visible = Not flat
        If repeatCheck IsNot Nothing Then repeatCheck.Visible = Not flat
        If continueCheck IsNot Nothing Then continueCheck.Visible = flat
        If auxCheck IsNot Nothing Then auxCheck.Visible = flat
        If liveCheck IsNot Nothing Then liveCheck.Visible = flat
        commandHost.Visible = False
        ApplySideBar()
        ApplySizes()
        ShowImportPanel()
        statusLabel.Text = DxfSorter.UiText.Translate(If(flat, FlatPrompt, "Alusta käsuga Uus leht või tee leht joonisest. Keskmine nupp pöörab, Ctrl + keskmine nihutab, rullik suumib."))
        If cad Is Nothing Then Return
        Try
            AssignIcons()
            cad.ToolbarsVisible = False
            MoveExplorer()
            ApplySavedOptions()
            ' 1.37.0: CADability arvutab kaarte sujuvuse kogu mudeli ulatuse järgi (ulatus / 100000). Abijooned on 40 m pikad, seega olid
            ' 2D ringid 0,4 mm täpsusega nurgelised. Suurema jagajaga määrab täpsuse ainult ekraani piksel. 3D-s jääb CADability enda arv:
            ' suurema täpsusega võttis kuue rõnga näitamine 9 sekundit.
            CADability.Settings.GlobalSettings.SetValue("HighestDisplayPrecision", If(flat, 10000000.0, 100000.0))
            StyleActiveView()
            HookModel()
            ApplyAuxVisibility()
            FillLineTypes()
            ShowCurrentColour()
            Dim changed = shownStyle <> If(flat, 1, 0)
            shownStyle = If(flat, 1, 0)
            If changed Then curveScale = 0
            If flat Then
                LookFrom(-CADability.GeoVector.ZAxis, CADability.GeoVector.YAxis)
                EnsureAxes()
                If Not HasObjects() Then ShowStartArea() Else TryCast(cad.CadFrame.ActiveView, CADability.ModelView)?.ZoomTotal(1.1)
            ElseIf changed OrElse Not HasObjects() Then
                ' 3D mudel avaneb ruumilises vaates; tühjal mudelil on näha võrk nullpunkti ümber (enne jäi pealtvaade, nullpunkt akna nurgas).
                SeeHome()
            End If
            lastStructureCount = -1
            FillStock()
            ShowPartBar()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: vaate vahetus", ex)
        End Try
    End Sub

    ' Vaate suund kohe, ilma pöörlemiseta. CADability käsk (MenuId.Projection.Direction…) pöörab vaadet pool sekundit ja mahutab lõpus ise
    ' mudeli aknasse: tühjal joonisel jäi seepärast algvaade alles nullpunkti ümber 100 mm, mitte siin antud ala (1.39.0).
    Private Sub LookFrom(toward As CADability.GeoVector, up As CADability.GeoVector)
        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
        If view Is Nothing Then Return
        view.Projection.SetDirection(toward, up, view.Model.Extent)
        view.Invalidate()
    End Sub

    ' Tühi joonis algab vaatega, kuhu mahub umbes 400 mm laiune ala nullpunkti ümber (1.26.0-s oli näha umbes 40 mm ja joon tuli 8 mm pikk).
    Private Sub ShowStartArea()
        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
        If view Is Nothing Then Return
        Try
            view.ZoomToRect(If(draftStyle, New CADability.BoundingRect(-80, -60, 320, 240), New CADability.BoundingRect(-700, -500, 700, 500)))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: algvaade", ex.Message)
        End Try
    End Sub

    Private Sub StyleActiveView()
        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
        If view Is Nothing Then Return
        If hookedView IsNot view Then
            If hookedView IsNot Nothing Then RemoveHandler hookedView.PrePaintBackground, AddressOf PaintFlatBackground
            hookedView = view
            AddHandler view.PrePaintBackground, AddressOf PaintFlatBackground
        End If
        HookMarks(view)
        ' 2D joonis mustal lõuendil (Jüri 24.12: "tagataust võiks tume olla, must, 2D joonistamisel – selline selgem"); 3D mudel heledal.
        view.BackgroundColor = If(draftStyle AndAlso darkCanvas, Color.Black, Color.White)
        view.LineWidthMode = True
        view.Projection.UseLineWidth = True
        view.Invalidate()
    End Sub

    ''' <summary>Võrgu samm praeguse suurenduse juures: 1, 5, 10, 50, 100 … mm.</summary>
    Private Function GridPace() As Double
        Dim wanted = PixelsToMm(14)
        Dim pace = 1.0
        Dim turn = 0
        While pace < wanted AndAlso pace < 1000000.0
            pace *= If(turn Mod 2 = 0, 5.0, 2.0)
            turn += 1
        End While
        Return pace
    End Function

    ' Hele lõuend: võrk (samm valitakse suurenduse järgi: 1, 5, 10, 50, 100 … mm) ning X-telg punane ja Y-telg roheline läbi nullpunkti.
    ' 3D mudelil on sama võrk XY-tasandil kindla suurusega (± 500 mm) ja CADability oma teljerist jääb alles.
    Private Sub PaintFlatBackground(paint As CADability.IPaintTo3D, view As CADability.ModelView, ByRef handled As CADability.ModelView.BackgroundTaskHandled)
        handled = CADability.ModelView.BackgroundTaskHandled.Nothing
        Try
            If Not draftStyle Then
                PaintScene(paint, view)
                handled = CADability.ModelView.BackgroundTaskHandled.CoordCross Or CADability.ModelView.BackgroundTaskHandled.Grid Or CADability.ModelView.BackgroundTaskHandled.DrawingPlane
                Return
            End If
            ' Vaate suuna vahetus teeb uue projektsiooni, kus joone laiust ei kasutata – jooned jäid ühe piksli laiuseks.
            If Not view.Projection.UseLineWidth Then view.Projection.UseLineWidth = True
            paint.UseZBuffer(False)
            paint.SetLineWidth(Nothing)
            paint.SetLinePattern(Nothing)
            ' 1.36.0 (Jüri 24.12.2026: "ruudud ei oleks taga, vaid üld must"): 2D joonisel on ruudustik ja teljed ainult siis, kui „Võrk“ on sees.
            If draftStyle AndAlso Not CommandChecked("Activate.Grid").GetValueOrDefault() Then
                handled = CADability.ModelView.BackgroundTaskHandled.CoordCross
                Return
            End If
            Dim night = draftStyle AndAlso darkCanvas
            Dim minor = If(night, Color.FromArgb(26, 30, 36), Color.FromArgb(232, 236, 243)), major = If(night, Color.FromArgb(48, 54, 64), Color.FromArgb(206, 213, 226))
            Dim x0 = -500.0, x1 = 500.0, y0 = -500.0, y1 = 500.0, pace = 10.0
            If draftStyle Then
                Dim seen = view.GetVisibleBoundingRect()
                x0 = seen.Left : x1 = seen.Right : y0 = seen.Bottom : y1 = seen.Top
                pace = GridPace()
            End If
            If x1 > x0 AndAlso y1 > y0 AndAlso (x1 - x0) / pace < 600 AndAlso (y1 - y0) / pace < 600 Then
                Dim first = Math.Floor(x0 / pace), last = Math.Ceiling(x1 / pace)
                For index = CLng(first) To CLng(last)
                    paint.SetColor(If(index Mod 5 = 0, major, minor))
                    paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(index * pace, y0, 0), New CADability.GeoPoint(index * pace, y1, 0)})
                Next
                first = Math.Floor(y0 / pace) : last = Math.Ceiling(y1 / pace)
                For index = CLng(first) To CLng(last)
                    paint.SetColor(If(index Mod 5 = 0, major, minor))
                    paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(x0, index * pace, 0), New CADability.GeoPoint(x1, index * pace, 0)})
                Next
            End If
            paint.SetColor(If(night, Color.FromArgb(190, 64, 64), Color.FromArgb(214, 62, 62)))
            paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(x0, 0, 0), New CADability.GeoPoint(x1, 0, 0)})
            paint.SetColor(If(night, Color.FromArgb(52, 160, 84), Color.FromArgb(46, 150, 72)))
            paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(0, y0, 0), New CADability.GeoPoint(0, y1, 0)})
            If draftStyle Then handled = CADability.ModelView.BackgroundTaskHandled.CoordCross
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub

    ' Uue joonise pliiats: must ja ekraanil hästi nähtava paksusega (1.26.0-s oli peen punane). Olemasolevate objektide värvi ei muudeta.
    Private Sub UseDrawingPen()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Try
            Dim colours = cad.CadFrame.Project.ColorList
            If colours IsNot Nothing Then
                Dim black = If(colours.FindColor(Color.Black), colours.CreateOrFind("Must", Color.Black))
                colours.Current = black
                chosenColour = black
            End If
            Dim widths = cad.CadFrame.Project.LineWidthList
            If widths IsNot Nothing Then
                ' Ekraanil umbes kahe piksli laiune joon 150 % suurendusega ekraanil (1.27.2-s oli see üks piksel ja heledal taustal vaevu näha).
                ' Ekraani ühikutes laius korrutatakse CADability-s kümnega (Projection.LineWidthFactor): 0,21 → 2 pikslit.
                drawingPen = widths.CreateOrFind("Joon", Math.Round(0.14 * Math.Max(1.0, DeviceDpi / 96.0), 2))
                drawingPen.Scale = CADability.Attribute.LineWidth.Scaling.Device
                widths.Current = drawingPen
            End If
            ' 1.36.0: joonistamise ajal näidatakse objekti CADability stiili värviga (vaikimisi punane) – mustal lõuendil läks see punaste
            ' abijoontega segi. Stiil saab sama pliiatsi, mis valmis joon.
            Dim styles = cad.CadFrame.Project.StyleList
            If styles IsNot Nothing Then
                For Each purpose As CADability.Attribute.Style.EDefaultFor In [Enum].GetValues(GetType(CADability.Attribute.Style.EDefaultFor))
                    Dim used = styles.GetDefault(purpose)
                    If used Is Nothing Then Continue For
                    If chosenColour IsNot Nothing Then used.ColorDef = chosenColour
                    ' 3D keha on hall ka tegemise ajal (must keha näitas ainult piirjoont).
                    If purpose = CADability.Attribute.Style.EDefaultFor.Solids Then used.ColorDef = cad.CadFrame.Project.ColorList.CreateOrFind("Keha hall", PlainColour)
                    If drawingPen IsNot Nothing Then used.LineWidth = drawingPen
                Next
            End If
            Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
            If view IsNot Nothing Then view.LineWidthMode = True
            ShowCurrentColour()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: joonise pliiats", ex.Message)
        End Try
    End Sub

    ' ---------- nupupildid ja olek ----------

    Private Sub AssignIcons()
        If iconsAssigned OrElse cad Is Nothing Then Return
        iconsAssigned = True
        For Each item In ribbon.AllItems
            Try
                If Not CadIcons.Has(item.IconKey) AndAlso item.MenuId IsNot Nothing Then item.Icon = PickIcon(item.MenuId, item.Spare, item.Aux)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            End Try
        Next
        ribbon.IconsChanged()
    End Sub

    Private Sub RefreshFlatState(sender As Object, e As EventArgs)
        If cad Is Nothing OrElse Not Visible Then Return
        If (Date.UtcNow - lastStateCheck).TotalMilliseconds < 250 Then Return
        lastStateCheck = Date.UtcNow
        Try
            RefreshImportPanel()
            ' 1.27.1: abijoone režiim lõpeb alles siis, kui käsk on päriselt läbi (tagasi valimises). Enne lõppes see ka siis, kui käsu
            ' ajal oli korraks peal mõni teine tegevus (keskmise nupuga nihutamine, suum) – ja joon tuli tavaline, mitte abijoon.
            Dim current = cad.CadFrame.ActiveAction
            Dim idle = current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction
            If idle Then
                auxMode = False
                runningStatus = Nothing
                ribbon.ClearRunning()
            End If
            If idle <> selecting Then
                selecting = idle
                ribbon.Invalidate()
                ShowStatusColours()
            End If
            If repeatCheck IsNot Nothing Then
                Dim repeats = RepeatSetting()
                If repeatCheck.Checked <> repeats Then repeatCheck.Checked = repeats
            End If
            If auxCheck IsNot Nothing Then
                If auxCheck.Checked <> auxShown Then
                    auxCheck.Checked = auxShown
                    ribbon.Invalidate()
                End If
                If auxCheck.Enabled <> draftStyle Then auxCheck.Enabled = draftStyle
            End If
            For Each entry In stateChecks
                Dim state As New CADability.UserInterface.CommandState()
                If cad.CadFrame.OnUpdateCommand("MenuId." & entry.MenuId, state) Then
                    If entry.Box.Checked <> state.Checked Then entry.Box.Checked = state.Checked
                End If
            Next
            RefreshStructure()
            ShowFieldsIfNeeded()
            NoteView()
            ShowButtons()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub


    ' ---------- vasak tööriistariba: sisu ja kohandamine ----------

    Private Shared ReadOnly SideDefaults3D As String() = {"Uus leht|sheetnew", "Sein|wall", "Tõmba serva|pulledge", "Ring-ava|holeround", "Nelinurkne ava|holerect", "Laota lahti|unfold", "Mõõda|measure", "-",
        "Algvaade|viewiso", "Kogu detail aknasse|zoomfit", "Otsevaade pinnale|viewplan", "Pealt|viewtop", "Eest|viewfront", "Paremalt|viewright"}

    ' 1.43.0: sakil Toru on vasakul toru tööriistad.
    Private Shared ReadOnly SideDefaultsTube As String() = {"Ümartoru|tuberound", "Nelikanttoru|tubebox", "Kaldlõige|tubemiter", "Sadul|tubesaddle", "Ring-ava|tubehole", "Nelinurkne ava|tubesquare", "Laotus joonisele|tubespread", "Mõõda|measure", "-",
        "Algvaade|viewiso", "Kogu detail aknasse|zoomfit", "Otsevaade pinnale|viewplan", "Pealt|viewtop", "Eest|viewfront", "Paremalt|viewright"}

    Private Shared Function SideFile() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "joonestus-kulgriba.txt")
    End Function

    Private Function SideMode() As String
        Return If(draftStyle, "2d", If(ribbon.OpenTab = "Toru", "toru", "3d"))
    End Function

    Private Sub LoadSideKeys()
        sideKeys("2d") = New List(Of String)(SideDefaults2D)
        sideKeys("3d") = New List(Of String)(SideDefaults3D)
        sideKeys("toru") = New List(Of String)(SideDefaultsTube)
        Try
            If Not File.Exists(SideFile()) Then Return
            Dim read As New Dictionary(Of String, List(Of String))
            For Each row In File.ReadAllLines(SideFile())
                Dim cut = row.IndexOf(vbTab)
                If cut <= 0 Then Continue For
                Dim mode = row.Substring(0, cut)
                If Not read.ContainsKey(mode) Then read(mode) = New List(Of String)
                If row.Length > cut + 1 Then read(mode).Add(row.Substring(cut + 1))
            Next
            For Each pair In read
                If sideKeys.ContainsKey(pair.Key) Then sideKeys(pair.Key) = pair.Value
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: vasaku riba lugemine", ex.Message)
        End Try
    End Sub

    Private Sub SaveSideKeys()
        Try
            Dim rows As New List(Of String)
            For Each pair In sideKeys
                ' Tühi riba jääb samuti meelde (rida ilma käsuta), muidu tuleks algne sisu tagasi.
                If pair.Value.Count = 0 Then rows.Add(pair.Key & vbTab)
                For Each key In pair.Value
                    rows.Add(pair.Key & vbTab & key)
                Next
            Next
            Directory.CreateDirectory(Path.GetDirectoryName(SideFile()))
            File.WriteAllLines(SideFile(), rows)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: vasaku riba salvestamine", ex.Message)
        End Try
    End Sub

    Private Sub ApplySideBar()
        Dim available = ribbon.ItemsForMode(If(draftStyle, "2d", "3d"))
        Dim list As New List(Of RibbonItem)
        For Each key In sideKeys(SideMode())
            If key = "-" Then
                If list.Count > 0 AndAlso list(list.Count - 1) IsNot Nothing Then list.Add(Nothing)
                Continue For
            End If
            Dim wantedKey = key
            Dim found = available.FirstOrDefault(Function(item) item.Key = wantedKey)
            If found IsNot Nothing AndAlso Not list.Contains(found) Then list.Add(found)
        Next
        sideBar.SetItems(list)
        shownSide = SideMode()
    End Sub

    Private shownSide As String = ""

    Private Sub ChangeSide(change As Action)
        change()
        SaveSideKeys()
        ApplySideBar()
    End Sub

    Private Sub ShowSideMenu(menu As ContextMenuStrip, place As Point)
        AddHandler menu.Closed, Sub()
                                    If IsHandleCreated Then BeginInvoke(New Action(Sub() menu.Dispose()))
                                End Sub
        menu.Show(place)
    End Sub

    ' Paremklõps lindi nupul: lisa käsk vasakule ribale või võta sealt ära.
    Private Sub RibbonItemMenu(item As RibbonItem, place As Point)
        Dim keys = sideKeys(SideMode())
        Dim menu As New ContextMenuStrip()
        If keys.Contains(item.Key) Then
            menu.Items.Add(DxfSorter.UiText.Translate("Eemalda vasakult tööriistaribalt"), Nothing, Sub(sender, e) ChangeSide(Sub() keys.Remove(item.Key)))
        Else
            menu.Items.Add(DxfSorter.UiText.Translate("Lisa vasakule tööriistaribale"), Nothing, Sub(sender, e) ChangeSide(Sub() keys.Add(item.Key)))
        End If
        ShowSideMenu(menu, place)
    End Sub

    Private Shared Sub MoveSideKey(keys As List(Of String), key As String, shift As Integer)
        Dim at = keys.IndexOf(key)
        Dim target = at + shift
        If at < 0 OrElse target < 0 OrElse target >= keys.Count Then Return
        keys.RemoveAt(at)
        keys.Insert(target, key)
    End Sub

    ' Paremklõps vasakul ribal: võta käsk ära, nihuta, lisa eraldaja või taasta algne riba.
    Private Sub SideItemMenu(index As Integer, place As Point)
        Dim mode = SideMode()
        Dim keys = sideKeys(mode)
        Dim menu As New ContextMenuStrip()
        If index >= 0 AndAlso index < sideBar.Items.Count AndAlso sideBar.Items(index) IsNot Nothing Then
            Dim key = sideBar.Items(index).Key
            menu.Items.Add(DxfSorter.UiText.Translate("Eemalda vasakult tööriistaribalt"), Nothing, Sub(sender, e) ChangeSide(Sub() keys.Remove(key)))
            menu.Items.Add(DxfSorter.UiText.Translate("Nihuta üles"), Nothing, Sub(sender, e) ChangeSide(Sub() MoveSideKey(keys, key, -1)))
            menu.Items.Add(DxfSorter.UiText.Translate("Nihuta alla"), Nothing, Sub(sender, e) ChangeSide(Sub() MoveSideKey(keys, key, 1)))
            menu.Items.Add(DxfSorter.UiText.Translate("Lisa eraldaja selle alla"), Nothing, Sub(sender, e) ChangeSide(Sub() keys.Insert(keys.IndexOf(key) + 1, "-")))
            menu.Items.Add(New ToolStripSeparator())
        End If
        menu.Items.Add(DxfSorter.UiText.Translate("Taasta algne tööriistariba"), Nothing,
                       Sub(sender, e) ChangeSide(Sub()
                                                    keys.Clear()
                                                    keys.AddRange(If(mode = "2d", SideDefaults2D, If(mode = "toru", SideDefaultsTube, SideDefaults3D)))
                                                End Sub))
        menu.Items.Add(New ToolStripMenuItem(DxfSorter.UiText.Translate("Käsu lisamiseks tee lindi nupul paremklõps")) With {.Enabled = False})
        ShowSideMenu(menu, place)
    End Sub

    Private Sub ToggleDarkCanvas()
        darkCanvas = Not darkCanvas
        If cad IsNot Nothing Then
            StyleActiveView()
            UseDrawingPen()
        End If
        ribbon.Invalidate()
        SaveOptions()
    End Sub
End Class
