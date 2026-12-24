Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

' 1.27.0: Joonestuse 2D joonise ja 3D mudeli ühine kest. Jüri 24.12.2026 (päris Windowsis proovitud 1.26.0 kohta): "2D on täitsa katki,
' vaated halvad, joonistada sellega ei saa; 3D ei ole ligilähedane". Põhjused, mis tema ekraanilt näha olid: paneeli "Muuda" tekst lõigati
' pooleks ja nupupildid olid 16 pikslit (suure eraldusega ekraan), jooned olid peened tumepunased mustal taustal, käsk lõppes pärast ühte
' joont, vaade algas väga suure suurendusega. Uus kest: lint sakkidega (CadRibbon), vasakul struktuur, valikud ja käsu sisestusväljad,
' hele lõuend võrgu ja telgedega, all tume olekuriba – paigutus nagu tema 3D CAD-il. Käskude sisu (CADability) jäi samaks.

Partial Friend NotInheritable Class CadWorkspace

    Private ReadOnly leftPanel As New Panel With {.Dock = DockStyle.Left, .Width = 280}
    Private ReadOnly structureTree As New TreeView With {.Dock = DockStyle.Top, .Height = 150, .BorderStyle = BorderStyle.None, .ShowLines = False, .ShowRootLines = False,
        .ShowPlusMinus = False, .FullRowSelect = True, .HideSelection = True, .TabStop = False}
    Private ReadOnly optionsPanel As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
        .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Padding = New Padding(8, 4, 4, 6)}
    Private ReadOnly commandHost As New Panel With {.Dock = DockStyle.Fill}
    Private ReadOnly lineTypeBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 200, .Margin = New Padding(0, 2, 0, 2)}
    Private ReadOnly colourSwatch As New Panel With {.Width = 28, .Height = 18, .BorderStyle = BorderStyle.FixedSingle, .BackColor = Color.Black, .Margin = New Padding(0, 4, 6, 2)}
    Private ReadOnly lineTypeCaption As Label = Nothing
    Private ReadOnly stateChecks As New List(Of (Box As CheckBox, MenuId As String))
    Private repeatCheck As CheckBox
    Private auxCheck As CheckBox
    Private explorerMoved As Boolean
    Private shownStyle As Integer = -1
    Private lastStructureCount As Integer = -1
    Private lastStructureCheck As Date
    Private drawingPen As CADability.Attribute.LineWidth

    ' ---------- lint ----------

    Private Sub Cmd(caption As String, tip As String, menuId As String, spare As Integer, Optional large As Boolean = False, Optional iconOnly As Boolean = False)
        ribbon.AddItem(caption, tip, large, menuId, spare, Sub() RunFlatCommand(menuId, caption), iconOnly)
    End Sub

    Private Sub Act(caption As String, tip As String, spare As Integer, run As Action, Optional large As Boolean = False, Optional iconOnly As Boolean = False,
                    Optional isChecked As Func(Of Boolean) = Nothing, Optional menuId As String = Nothing)
        ribbon.AddItem(caption, tip, large, menuId, spare, run, iconOnly, isChecked:=isChecked)
    End Sub

    Private Sub AuxCmd(caption As String, menuId As String, spare As Integer)
        ribbon.AddItem(caption, "", False, menuId, spare, Sub() RunAuxCommand(menuId, caption), True, True)
    End Sub

    Private Sub Choice(owner As RibbonItem, caption As String, menuId As String, spare As Integer)
        CadRibbon.AddChoice(owner, caption, menuId, spare, Sub() RunFlatCommand(menuId, caption))
    End Sub

    Private Sub StepGroup()
        ribbon.AddGroup("Samm")
        Cmd("Võta tagasi", "Võta viimane samm tagasi.", "Edit.Undo", 6, iconOnly:=True)
        Cmd("Tee uuesti", "Tee tagasi võetud samm uuesti.", "Edit.Redo", 7, iconOnly:=True)
        Cmd("Kustuta valitud objektid", "Kustuta valitud objektid.", "Object.Delete", 149, iconOnly:=True)
    End Sub

    Private Sub BuildRibbon()
        ribbon.AddTab("Fail")
        ribbon.AddGroup("Joonis")
        Act("Uus", "Alusta tühja joonist või mudelit.", 0, Sub() NewModel(), True)
        Act("Ava", "Ava joonis või mudel (DXF, DWG, STEP).", 1, Sub() ChooseFile(), True)
        Act("Salvesta DXF", "Salvesta 2D-joonis DXF-failina.", 2, Sub() SaveAs("dxf"), True)
        Act("Salvesta STEP", "Salvesta mudel STEP-failina.", 2, Sub() SaveAs("stp"), True)
        ribbon.AddGroup("Lahtilaotus ja painutus")
        Act("Too lahtilaotus", "Too lahtilaotuse režiimis tehtud detail painutatud 3D-kehana siia.", 1, Sub() BringFlat(), True)
        Act("Edasi Painutusse", "Salvesta mudel STEP-ina ja ava see Painutuses (lahtilaotus, pingi kontroll).", 2, Sub() SendToBending(), True)

        ribbon.AddTab("Eskiis")
        StepGroup()
        ribbon.AddGroup("Vali")
        Act("Vali", "Lõpeta käsk ja vali objekte: klõps objektil või raam ümber. Sama teeb Esc.", -1, Sub() StopCommand(), True, menuId:="Edit.SelectAll")
        ribbon.AddGroup("Joonista")
        Cmd("Joon kahe punkti vahel", "Klõpsa algus- ja lõpp-punkt; pikkuse ja nurga saab sisestada vasakul.", "Constr.Line.TwoPoints", 40, iconOnly:=True)
        Act("Horisontaaljoon", "Joon, mis on alati horisontaalne.", AxisIconHorizontal, Sub() StartAxisLine(True), iconOnly:=True)
        Act("Vertikaaljoon", "Joon, mis on alati vertikaalne.", AxisIconVertical, Sub() StartAxisLine(False), iconOnly:=True)
        Cmd("Murdjoon (mitu lõiku)", "Mitmest lõigust joon; topeltklõps või Enter lõpetab.", "Constr.Polyline", 37, iconOnly:=True)
        Cmd("Ristkülik kahe nurga järgi", "Klõpsa kaks vastasnurka; laiuse ja kõrguse saab sisestada vasakul.", "Constr.Rect.2DiagonalPoints", 52, iconOnly:=True)
        Cmd("Korrapärane hulknurk", "Korrapärane hulknurk.", "Constr.Polygon", 80, iconOnly:=True)
        Cmd("Ring: keskpunkt ja raadius", "Klõpsa keskpunkt ja punkt ringil; raadiuse saab sisestada vasakul.", "Constr.Circle.CenterRadius", 53, iconOnly:=True)
        Cmd("Kaar läbi kolme punkti", "Kaar läbi kolme punkti.", "Constr.Arc.3Points", 64, iconOnly:=True)
        Cmd("Ellips", "Ellips.", "Constr.Ellipse.CenterRadius", 81, iconOnly:=True)
        Cmd("Punkt", "Punkt.", "Constr.Point", 27, iconOnly:=True)
        Cmd("Tekst", "Tekst joonisele.", "Constr.Text.1Point", 19, iconOnly:=True)
        Cmd("Viirutus kontuuri sisse", "Viiruta kinnine kontuur.", "Constr.Hatch.Inside", 25, iconOnly:=True)
        Dim lines = ribbon.AddMenu("Jooned", "Joone kõik variandid.", False, "Constr.Line.TwoPoints", 40)
        Choice(lines, "Joon kahe punkti vahel", "Constr.Line.TwoPoints", 40)
        Choice(lines, "Joon: punkt, pikkus ja nurk", "Constr.Line.PointLengthAngle", 41)
        Choice(lines, "Paralleeljoon kindlal kaugusel", "Constr.Line.ParallelDist", 47)
        Choice(lines, "Paralleeljoon läbi punkti", "Constr.Line.ParallelPoint", 48)
        Choice(lines, "Ristjoon punktist joonele", "Constr.Line.PointPerp", 45)
        Choice(lines, "Puutuja punktist ringile", "Constr.Line.PointTangent", 42)
        Choice(lines, "Puutuja kahele ringile", "Constr.Line.TwoTangents", 43)
        Choice(lines, "Puutuja kindla nurga all", "Constr.Line.TangentAngle", 44)
        Choice(lines, "Nurgapoolitaja", "Constr.Line.BisectAngle", 46)
        Choice(lines, "Keskristsirge kahe punkti vahel", "Constr.Line.MiddlePerp", 49)
        Dim circles = ribbon.AddMenu("Ringid", "Ringi kõik variandid.", False, "Constr.Circle.CenterRadius", 53)
        Choice(circles, "Ring: keskpunkt ja raadius", "Constr.Circle.CenterRadius", 53)
        Choice(circles, "Ring kahe punkti järgi", "Constr.Circle.2Points", 55)
        Choice(circles, "Ring kolme punkti järgi", "Constr.Circle.3Points", 56)
        Choice(circles, "Ring: puutuja, punkt ja raadius", "Constr.Circle.TangentPointRadius", 57)
        Choice(circles, "Ring: kaks puutujat ja raadius", "Constr.Circle.TwoTangentsRadius", 58)
        Choice(circles, "Ring kolme puutujaga", "Constr.Circle.ThreeTangents", 59)
        Choice(circles, "Ristkülik: punkt, laius, kõrgus ja nurk", "Constr.Rect.PointWidthHeightAngle", 50)
        Dim arcs = ribbon.AddMenu("Kaared", "Kaare kõik variandid.", False, "Constr.Arc.3Points", 64)
        Choice(arcs, "Kaar läbi kolme punkti", "Constr.Arc.3Points", 64)
        Choice(arcs, "Kaar: keskpunkt, algus ja lõpp", "Constr.Arc.CenterStartEnd", 60)
        Choice(arcs, "Kaar: kaks punkti ja raadius", "Constr.Arc.2PointsRadius", 62)
        Choice(arcs, "Kaar: kaks puutujat ja raadius", "Constr.Arc.TwoTangentsRadius", 63)
        ribbon.AddGroup("Nurgad")
        Cmd("Faas", "Faas: lõika kahe joone nurk maha.", "Cut.Off", 76, True)
        Cmd("Ümardus", "Ümarda kahe joone nurk raadiusega.", "Round.Off", 77, True)
        Cmd("Ümarda sissepoole", "Ümarda nurk sissepoole.", "Round.In", 79)
        Cmd("Mitu nurka", "Ümarda mitu nurka korraga.", "RoundMultiple", 78)
        ribbon.AddGroup("Paranda")
        Cmd("Kärbi", "Kärbi joont teise joone juurest.", "Trim", 23, True)
        Cmd("Pikenda", "Pikenda joon teise jooneni.", "Expand", 75, True)
        Cmd("Poolita", "Lõika joon lõikepunktist kaheks.", "Trim.Split", 74)
        Cmd("Ühenda", "Vii kahe joone otsad nende lõikepunktis kokku.", "Connect", 186)
        Cmd("Samakaugus", "Joon või kontuur kindlal kaugusel olemasolevast.", "Aequidist", 116)

        ribbon.AddTab("Muuda")
        StepGroup()
        ribbon.AddGroup("Teisalda")
        Cmd("Nihuta", "Nihuta valitud objekte.", "Object.Move", 120, True)
        Cmd("Pööra", "Pööra valitud objekte ümber punkti.", "Object.Rotate", 127, True)
        Cmd("Peegelda", "Peegelda valitud objekte joone suhtes.", "Object.Reflect", 123, True)
        Cmd("Skaleeri", "Muuda valitud objektide suurust.", "Object.Scale", 124, True)
        ribbon.AddGroup("Kopeeri")
        Cmd("Ridadesse", "Kopeeri valitud objektid ridadesse ja veergudesse.", "Copy.Matrix", 106, True)
        Cmd("Ringi", "Kopeeri valitud objektid ringi peale.", "Copy.Circular", 107, True)
        ribbon.AddGroup("Värv ja joonetüüp")
        Act("Joonise värv…", "Vali värv, millega uued jooned tehakse.", 196, Sub() ChooseColour(False))
        Act("Valitute värv…", "Anna valitud objektidele teine värv.", 196, Sub() ChooseColour(True))
        Act("Joonetüüp valitutele", "Anna valitud objektidele vasakul valitud joonetüüp.", 198, Sub() ApplyLineTypeToSelection())
        ribbon.AddGroup("Mõõt")
        Act("Raadius…", "Muuda valitud kaarte (ümarduste) raadiust.", 77, Sub() ChangeRadius(False))
        Act("Läbimõõt…", "Muuda valitud ringide läbimõõtu.", 70, Sub() ChangeRadius(True))

        ribbon.AddTab("Abijooned", "2d")
        ribbon.AddGroup("Abijooned")
        AuxCmd("Abijoon läbi kahe punkti", "Constr.Line.TwoPoints", 40)
        Act("Horisontaalne abijoon", "", AuxIconHorizontal, Sub() StartAuxAxis(True), iconOnly:=True)
        Act("Vertikaalne abijoon", "", AuxIconVertical, Sub() StartAuxAxis(False), iconOnly:=True)
        AuxCmd("Paralleelne abijoon kindlal kaugusel", "Constr.Line.ParallelDist", 47)
        AuxCmd("Paralleelne abijoon läbi punkti", "Constr.Line.ParallelPoint", 48)
        AuxCmd("Ristuv abijoon punktist joonele", "Constr.Line.PointPerp", 45)
        AuxCmd("Abijoon puutujana punktist ringile", "Constr.Line.PointTangent", 42)
        AuxCmd("Abijoon puutujana kahele ringile", "Constr.Line.TwoTangents", 43)
        AuxCmd("Abijoon nurga all: punkt ja nurk", "Constr.Line.PointLengthAngle", 41)
        AuxCmd("Nurgapoolitaja abijoonena", "Constr.Line.BisectAngle", 46)
        AuxCmd("Keskristsirge abijoonena", "Constr.Line.MiddlePerp", 49)
        ribbon.AddGroup("Abiringid")
        AuxCmd("Abiring: keskpunkt ja raadius", "Constr.Circle.CenterRadius", 53)
        AuxCmd("Abiring kahe punkti järgi", "Constr.Circle.2Points", 55)
        AuxCmd("Abiring kolme punkti järgi", "Constr.Circle.3Points", 56)
        AuxCmd("Abiring: puutuja, punkt ja raadius", "Constr.Circle.TangentPointRadius", 57)
        AuxCmd("Abiring: kaks puutujat ja raadius", "Constr.Circle.TwoTangentsRadius", 58)
        AuxCmd("Abiring kolme puutujaga", "Constr.Circle.ThreeTangents", 59)
        ribbon.AddGroup("Näita ja kustuta")
        Act("Näita abijooni", "Peida abijooned ajutiselt või too need tagasi.", AuxIconShow, Sub() ShowAuxLines(Not auxShown), True, isChecked:=Function() auxShown)
        Act("Kustuta kõik abijooned", "Kustuta joonise kõik abijooned ja abiringid.", AuxIconDelete, Sub() DeleteAuxLines(), True)

        ribbon.AddTab("Mõõdud")
        ribbon.AddGroup("Mõõda (joonisele ei lisata)")
        Act("Mõõda kaugust", "Mõõda kaugust kahe punkti vahel: kaugus, ΔX, ΔY ja nurk. Tulemus on all olekuribal.", MeasureIconDistance, Sub() StartMeasure(), True)
        Act("Mõõda valitud objekte", "Valitud objektide pikkus, raadius, läbimõõt ja nurk. Tulemus on all olekuribal.", MeasureIconObject, Sub() MeasureSelection(), True)
        ribbon.AddGroup("Lisa mõõt joonisele")
        Cmd("Horisontaalmõõt", "Horisontaalmõõt.", "Constr.Horizontal.Dimension", 66)
        Cmd("Vertikaalmõõt", "Vertikaalmõõt.", "Constr.Vertical.Dimension", 67)
        Cmd("Kaldmõõt (piki joont)", "Kaldmõõt piki joont.", "Constr.Sloping.Dimension", 68)
        Cmd("Kaugus kahe objekti vahel", "Kaugus kahe objekti vahel.", "Constr.Distance.Dimension", 143)
        Cmd("Raadiuse mõõt", "Raadiuse mõõt.", "Constr.Radius.Dimension", 69)
        Cmd("Läbimõõdu mõõt", "Läbimõõdu mõõt.", "Constr.Diameter.Dimension", 70)
        Cmd("Nurga mõõt", "Nurga mõõt.", "Constr.Angle.Dimension.Objects", 71)
        Cmd("Punkti koordinaadid", "Punkti koordinaadid.", "Constr.Point.Dimension", 114)
        Cmd("Viide tekstiga", "Viide tekstiga.", "Constr.Labeling.Dimension", 115)

        ribbon.AddTab("3D", "3d")
        StepGroup()
        ribbon.AddGroup("Eskiisist kehaks")
        Cmd("Pressi välja", "Tee kinnisest kontuurist või pinnast keha (extrude).", "Constr.Solid.FaceExtrude", -1, True)
        Cmd("Pöördkeha", "Pööra kontuur ümber telje kehaks.", "Constr.Solid.FaceRotate", -1, True)
        Cmd("Tõmba pinda", "Lükka või tõmba keha pinda (push/pull).", "PushPull", -1, True)
        ribbon.AddGroup("Kehad")
        Cmd("Kast", "Risttahukas.", "Constr.Box", -1, True)
        Cmd("Silinder", "Silinder.", "Constr.Cylinder", -1, True)
        Cmd("Koonus", "Koonus.", "Constr.Cone", -1, True)
        Cmd("Kera", "Kera.", "Constr.Sphere", -1, True)
        ribbon.AddGroup("Liida ja lõika")
        Cmd("Liida", "Liida kaks keha üheks.", "Constr.Solid.Fuse", -1, True)
        Cmd("Lahuta", "Lõika üks keha teisest välja.", "Constr.Solid.Difference", -1, True)
        Cmd("Ühisosa", "Jäta alles kahe keha ühisosa.", "Constr.Solid.Intersect", -1, True)
        ribbon.AddGroup("Servad")
        Cmd("Ümarda servad", "Ümarda keha servad.", "Fillet", -1, True)
        Cmd("Faasi servad", "Faasi keha servad.", "Chamfer", -1, True)
        Cmd("Õõnesta", "Tee kehast kindla seinapaksusega kest.", "MakeHollow", -1, True)

        ribbon.AddTab("Vaade")
        ribbon.AddGroup("Suum")
        Cmd("Kõik nähtavale", "Mahuta kogu joonis vaatesse.", "Zoom.Total", 31, True)
        Cmd("Suumi aknaga", "Tõmba raam ümber ala, mida suurendada.", "Zoom.Detail", 30, True)
        Cmd("Suurenda", "Suurenda.", "Zoom.DetailPlus", 151)
        Cmd("Vähenda", "Vähenda.", "Zoom.DetailMinus", 152)
        Cmd("Värskenda pilti", "Joonista pilt uuesti.", "Repaint", 174)
        ribbon.AddGroup("Vaate suund")
        Cmd("Pealt", "Vaade pealt.", "Projection.Direction.FromTop", -1, True)
        Cmd("Eest", "Vaade eest.", "Projection.Direction.FromFront", -1, True)
        Cmd("Paremalt", "Vaade paremalt.", "Projection.Direction.FromRight", -1, True)
        Cmd("Isomeetria", "Ruumiline vaade.", "Projection.Direction.Isometric", -1, True)
    End Sub

    ' Lõpetab käimasoleva käsu ja läheb tagasi valimisse (sama mis Esc).
    Private Sub StopCommand()
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            runningStatus = Nothing
            If Not TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.SelectObjectsAction Then cad.CadFrame.RemoveActiveAction()
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
            cad.CadCanvas.Focus()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: käsu lõpetamine", ex.Message)
        End Try
    End Sub

    ' ---------- vasak paneel: struktuur, valikud, käsu sisestusväljad ----------

    Private Shared Function SideTitle(text As String) As Label
        Return New Label With {.Text = DxfSorter.UiText.Translate(text), .Dock = DockStyle.Top, .AutoSize = False, .Height = 24, .TextAlign = ContentAlignment.MiddleLeft,
            .Padding = New Padding(8, 0, 0, 0), .Font = New Font("Segoe UI", 9.0F, FontStyle.Bold), .Tag = "side-title"}
    End Function

    Private Function OptionCheck(caption As String, tip As String) As CheckBox
        Dim box As New CheckBox With {.Text = DxfSorter.UiText.Translate(caption), .AutoSize = True, .AutoCheck = False, .Margin = New Padding(0, 1, 0, 1),
            .Font = New Font("Segoe UI", 9.0F), .TabStop = False}
        flatTips.SetToolTip(box, DxfSorter.UiText.Translate(tip))
        optionsPanel.Controls.Add(box)
        Return box
    End Function

    Private Sub StateCheck(caption As String, tip As String, menuId As String)
        Dim box = OptionCheck(caption, tip)
        AddHandler box.Click, Sub()
                                  RunCommand(menuId)
                                  lastStateCheck = Date.MinValue
                              End Sub
        stateChecks.Add((box, menuId))
    End Sub

    Private ReadOnly flatTips As New ToolTip()

    Private Sub BuildLeftPanel()
        StateCheck("Abivõrk", "Näita abivõrku ja haara selle punktidesse.", "Activate.Grid")
        StateCheck("Orto: ainult horisontaalis ja vertikaalis", "Joonista ainult horisontaalis ja vertikaalis.", "Activate.Ortho")
        StateCheck("Haara lõpp- ja keskpunkte", "Haara joonte lõpp- ja keskpunkte.", "Snap.ObjectSnapPoint")
        StateCheck("Haara punkti joonel", "Haara lähimat punkti joonel.", "Snap.ObjectPoint")
        StateCheck("Haara ristipunkti", "Haara punkti, kus joon on teisega risti.", "Snap.DropPoint")
        StateCheck("Haara ringi keskpunkti", "Haara ringide ja kaarte keskpunkte.", "Snap.ObjectCenter")
        StateCheck("Haara puutepunkti", "Haara puutepunkte.", "Snap.TangentPoint")
        StateCheck("Haara lõikepunkte", "Haara joonte lõikepunkte.", "Snap.Intersections")
        repeatCheck = OptionCheck("Korda joonistuskäsku, kuni vajutad Esc", "Pärast joone lõpetamist algab sama käsk uuesti; Esc või nupp Vali lõpetab.")
        AddHandler repeatCheck.Click, Sub()
                                          ToggleRepeat()
                                          lastStateCheck = Date.MinValue
                                      End Sub
        auxCheck = OptionCheck("Näita abijooni", "Peida abijooned ajutiselt või too need tagasi.")
        AddHandler auxCheck.Click, Sub()
                                       ShowAuxLines(Not auxShown)
                                       lastStateCheck = Date.MinValue
                                   End Sub
        Dim penRow As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.LeftToRight, .WrapContents = False,
            .Margin = New Padding(0, 4, 0, 0)}
        flatTips.SetToolTip(colourSwatch, DxfSorter.UiText.Translate("Värv, millega uued jooned tehakse. Klõps muudab."))
        flatTips.SetToolTip(lineTypeBox, DxfSorter.UiText.Translate("Joonetüüp, millega uued jooned tehakse."))
        AddHandler colourSwatch.Click, Sub() ChooseColour(False)
        colourSwatch.Cursor = Cursors.Hand
        lineTypeBox.Font = New Font("Segoe UI", 9.0F)
        AddHandler lineTypeBox.SelectedIndexChanged, Sub() ChooseLineType()
        penRow.Controls.Add(colourSwatch)
        penRow.Controls.Add(lineTypeBox)
        optionsPanel.Controls.Add(penRow)

        ' Dokkimine: viimasena lisatu on kõige üleval.
        leftPanel.Controls.Add(commandHost)
        leftPanel.Controls.Add(SideTitle("Käsk: mõõdud ja valikud"))
        leftPanel.Controls.Add(optionsPanel)
        leftPanel.Controls.Add(SideTitle("Valikud"))
        leftPanel.Controls.Add(structureTree)
        leftPanel.Controls.Add(SideTitle("Struktuur"))
        AddHandler Resize, Sub() ApplySizes()
    End Sub

    ' Mõõdud ekraani DPI järgi. Vormi automaatne skaleerimine käib ainult vormi avamisel olemas olnud juhtelementide kohta ja teeb seda
    ' ühe korra; siin pannakse õiged mõõdud iga kord uuesti, et tulemus oleks sama sõltumata sellest, millal osa loodi.
    Private Sub ApplySizes()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim wantedWidth = CInt(Math.Min(290 * ratio, Math.Max(200 * ratio, Width * 0.24)))
        If leftPanel.Width <> wantedWidth Then leftPanel.Width = wantedWidth
        Dim treeHeight = CInt(118 * ratio)
        If structureTree.Height <> treeHeight Then structureTree.Height = treeHeight
        Dim statusHeight = CInt(28 * ratio)
        If statusLabel.Height <> statusHeight Then statusLabel.Height = statusHeight
        For Each child As Control In leftPanel.Controls
            If CStr(child.Tag) = "side-title" Then
                Dim titleHeight = CInt(24 * ratio)
                If child.Height <> titleHeight Then child.Height = titleHeight
                child.BackColor = If(AppTheme.Dark, Color.FromArgb(52, 64, 78), Color.FromArgb(226, 230, 236))
                child.ForeColor = If(AppTheme.Dark, Color.White, Color.FromArgb(30, 30, 30))
            End If
        Next
        Dim boxWidth = Math.Max(CInt(120 * ratio), wantedWidth - CInt(64 * ratio))
        If lineTypeBox.Width <> boxWidth Then lineTypeBox.Width = boxWidth
        Dim swatch = CInt(22 * ratio)
        If colourSwatch.Height <> swatch Then colourSwatch.Size = New Size(CInt(28 * ratio), swatch)
        Dim paper = If(AppTheme.Dark, Color.FromArgb(36, 46, 58), Color.White)
        leftPanel.BackColor = paper
        optionsPanel.BackColor = paper
        structureTree.BackColor = paper
        structureTree.ForeColor = If(AppTheme.Dark, Color.Gainsboro, Color.FromArgb(30, 30, 30))
        statusLabel.BackColor = If(AppTheme.Dark, Color.FromArgb(24, 32, 42), Color.FromArgb(63, 78, 95))
        statusLabel.ForeColor = Color.White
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
        Dim lines = 0, curves = 0, chains = 0, texts = 0, sizes = 0, solids = 0, faces = 0, helpers = 0, others = 0
        If total <= 20000 Then
            Dim all = model.AllObjects
            For index = 0 To all.Count - 1
                Dim item = all(index)
                If item.Layer IsNot Nothing AndAlso item.Layer.Name = AuxLayerName Then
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
        Dim wanted = title & vbLf & String.Join(vbLf, rows)
        If CStr(structureTree.Tag) = wanted Then Return
        structureTree.Tag = wanted
        structureTree.BeginUpdate()
        structureTree.Nodes.Clear()
        Dim root = structureTree.Nodes.Add(title)
        For Each row In rows
            root.Nodes.Add(row)
        Next
        If rows.Count = 0 Then root.Nodes.Add(DxfSorter.UiText.Translate("Tühi: vali ülevalt käsk ja joonista."))
        root.Expand()
        structureTree.EndUpdate()
    End Sub

    ' ---------- vaate vahetus ja lõuend ----------

    ''' <summary>2D joonis (pealtvaade, abijooned) või 3D mudel; sama kest, lindil on režiimi sakid.</summary>
    Friend Sub ShowStyle(flat As Boolean)
        draftStyle = flat
        runningStatus = Nothing
        ribbon.ShowMode(If(flat, "2d", "3d"))
        ApplySizes()
        statusLabel.Text = DxfSorter.UiText.Translate(If(flat, FlatPrompt, "Vali käsk ülevalt; mõõdud ja valikud küsib käsk vasakul paneelil. Hiire rullik suumib, keskmine nupp nihutab."))
        If cad Is Nothing Then Return
        Try
            AssignIcons()
            cad.ToolbarsVisible = False
            MoveExplorer()
            StyleActiveView()
            HookModel()
            ApplyAuxVisibility()
            FillLineTypes()
            ShowCurrentColour()
            Dim changed = shownStyle <> If(flat, 1, 0)
            shownStyle = If(flat, 1, 0)
            If flat Then
                SendCommand("MenuId.Projection.Direction.FromTop")
                If Not HasObjects() Then ShowStartArea()
            ElseIf changed OrElse Not HasObjects() Then
                ' 3D mudel avaneb ruumilises vaates; tühjal mudelil on näha võrk nullpunkti ümber (enne jäi pealtvaade, nullpunkt akna nurgas).
                SendCommand("MenuId.Projection.Direction.Isometric")
                If HasObjects() Then SendCommand("MenuId.Zoom.Total") Else ShowStartArea()
            End If
            lastStructureCount = -1
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: vaate vahetus", ex)
        End Try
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
        view.BackgroundColor = Color.White
        view.Invalidate()
    End Sub

    ' Hele lõuend: võrk (samm valitakse suurenduse järgi: 1, 5, 10, 50, 100 … mm) ning X-telg punane ja Y-telg roheline läbi nullpunkti.
    ' 3D mudelil on sama võrk XY-tasandil kindla suurusega (± 500 mm) ja CADability oma teljerist jääb alles.
    Private Sub PaintFlatBackground(paint As CADability.IPaintTo3D, view As CADability.ModelView, ByRef handled As CADability.ModelView.BackgroundTaskHandled)
        handled = CADability.ModelView.BackgroundTaskHandled.Nothing
        Try
            paint.UseZBuffer(False)
            paint.SetLineWidth(Nothing)
            paint.SetLinePattern(Nothing)
            Dim x0 = -500.0, x1 = 500.0, y0 = -500.0, y1 = 500.0, pace = 10.0
            If draftStyle Then
                Dim seen = view.GetVisibleBoundingRect()
                x0 = seen.Left : x1 = seen.Right : y0 = seen.Bottom : y1 = seen.Top
                Dim unit = Math.Max(view.Projection.DeviceToWorldFactor, 0.0000001)
                Dim wanted = unit * 14 * Math.Max(1.0, DeviceDpi / 96.0)
                pace = 1.0
                Dim turn = 0
                While pace < wanted AndAlso pace < 1000000.0
                    pace *= If(turn Mod 2 = 0, 5.0, 2.0)
                    turn += 1
                End While
            End If
            If x1 > x0 AndAlso y1 > y0 AndAlso (x1 - x0) / pace < 600 AndAlso (y1 - y0) / pace < 600 Then
                Dim first = Math.Floor(x0 / pace), last = Math.Ceiling(x1 / pace)
                For index = CLng(first) To CLng(last)
                    paint.SetColor(If(index Mod 5 = 0, Color.FromArgb(206, 213, 226), Color.FromArgb(232, 236, 243)))
                    paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(index * pace, y0, 0), New CADability.GeoPoint(index * pace, y1, 0)})
                Next
                first = Math.Floor(y0 / pace) : last = Math.Ceiling(y1 / pace)
                For index = CLng(first) To CLng(last)
                    paint.SetColor(If(index Mod 5 = 0, Color.FromArgb(206, 213, 226), Color.FromArgb(232, 236, 243)))
                    paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(x0, index * pace, 0), New CADability.GeoPoint(x1, index * pace, 0)})
                Next
            End If
            paint.SetColor(Color.FromArgb(214, 62, 62))
            paint.Polyline(New CADability.GeoPoint() {New CADability.GeoPoint(x0, 0, 0), New CADability.GeoPoint(x1, 0, 0)})
            paint.SetColor(Color.FromArgb(46, 150, 72))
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
                drawingPen = widths.CreateOrFind("Joon 0,35", 0.35)
                drawingPen.Scale = CADability.Attribute.LineWidth.Scaling.Device
                widths.Current = drawingPen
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
                item.Icon = PickIcon(item.MenuId, item.Spare, item.Aux)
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
            ' 1.27.1: abijoone režiim lõpeb alles siis, kui käsk on päriselt läbi (tagasi valimises). Enne lõppes see ka siis, kui käsu
            ' ajal oli korraks peal mõni teine tegevus (keskmise nupuga nihutamine, suum) – ja joon tuli tavaline, mitte abijoon.
            Dim current = cad.CadFrame.ActiveAction
            If current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction Then
                auxMode = False
                runningStatus = Nothing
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
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub

End Class
