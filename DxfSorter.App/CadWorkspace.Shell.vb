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
    Private ReadOnly exactHost As New Panel With {.Dock = DockStyle.Right, .Width = 240}
    Private ReadOnly exactCaption As New Label With {.Dock = DockStyle.Left, .AutoSize = False, .Width = 60, .TextAlign = ContentAlignment.MiddleRight, .Text = "Mõõt:"}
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

    Private Sub AuxCmd(caption As String, tip As String, menuId As String, icon As String, Optional large As Boolean = False)
        ribbon.AddItem(caption, tip, large, menuId, -1, Sub() RunAuxCommand(menuId, caption), aux:=True, iconKey:="aux:" & icon, sticky:=True)
    End Sub

    Private Sub Choice(owner As RibbonItem, caption As String, menuId As String, icon As String)
        CadRibbon.AddChoice(owner, caption, menuId, -1, Sub() RunFlatCommand(menuId, caption), iconKey:=icon)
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

    Private Sub LineMenus()
        Dim lines = ribbon.AddMenu("Jooned", "Joone kõik variandid.", False, Nothing, -1, "line")
        Choice(lines, "Joon kahe punkti vahel", "Constr.Line.TwoPoints", "line")
        Choice(lines, "Joon: punkt, pikkus ja nurk", "Constr.Line.PointLengthAngle", "lineangle")
        Choice(lines, "Paralleeljoon kindlal kaugusel", "Constr.Line.ParallelDist", "parallel")
        Choice(lines, "Paralleeljoon läbi punkti", "Constr.Line.ParallelPoint", "parallelpt")
        Choice(lines, "Ristjoon punktist joonele", "Constr.Line.PointPerp", "perp")
        Choice(lines, "Puutuja punktist ringile", "Constr.Line.PointTangent", "tangent")
        Choice(lines, "Puutuja kahele ringile", "Constr.Line.TwoTangents", "tangent2")
        Choice(lines, "Puutuja kindla nurga all", "Constr.Line.TangentAngle", "tangent")
        Choice(lines, "Nurgapoolitaja", "Constr.Line.BisectAngle", "bisect")
        Choice(lines, "Keskristsirge kahe punkti vahel", "Constr.Line.MiddlePerp", "midperp")
        Dim circles = ribbon.AddMenu("Ringid", "Ringi ja ristküliku kõik variandid.", False, Nothing, -1, "circle")
        Choice(circles, "Ring: keskpunkt ja raadius", "Constr.Circle.CenterRadius", "circle")
        Choice(circles, "Ring kahe punkti järgi", "Constr.Circle.2Points", "circle2p")
        Choice(circles, "Ring kolme punkti järgi", "Constr.Circle.3Points", "circle3p")
        Choice(circles, "Ring: puutuja, punkt ja raadius", "Constr.Circle.TangentPointRadius", "circletpr")
        Choice(circles, "Ring: kaks puutujat ja raadius", "Constr.Circle.TwoTangentsRadius", "circlettr")
        Choice(circles, "Ring kolme puutujaga", "Constr.Circle.ThreeTangents", "circlettt")
        Choice(circles, "Ristkülik: punkt, laius, kõrgus ja nurk", "Constr.Rect.PointWidthHeightAngle", "rectwh")
        Choice(circles, "Ristkülik: kaks punkti ja kõrgus", "Constr.Rect.2PointsHeight", "rectwh")
        Dim arcs = ribbon.AddMenu("Kaared", "Kaare kõik variandid.", False, Nothing, -1, "arc")
        Choice(arcs, "Kaar läbi kolme punkti", "Constr.Arc.3Points", "arc")
        Choice(arcs, "Kaar: keskpunkt, algus ja lõpp", "Constr.Arc.CenterStartEnd", "arccse")
        Choice(arcs, "Kaar: kaks punkti ja raadius", "Constr.Arc.2PointsRadius", "arc2pr")
        Choice(arcs, "Kaar: kaks puutujat ja raadius", "Constr.Arc.TwoTangentsRadius", "arcttr")
    End Sub

    Private Sub ViewColumn(solid As Boolean)
        ribbon.AddGroup("Vaade")
        Once("Kõik nähtavale", "Mahuta kogu joonis vaatesse.", "Zoom.Total", "zoomfit", iconOnly:=True)
        Cmd("Suumi aknaga", "Tõmba raam ümber ala, mida suurendada.", "Zoom.Detail", "zoomwindow", iconOnly:=True)
        If solid Then
            Once("Isomeetria", "Ruumiline vaade.", "Projection.Direction.Isometric", "viewiso", iconOnly:=True)
            Once("Pealt", "Vaade pealt.", "Projection.Direction.FromTop", "viewtop", iconOnly:=True)
            Once("Eest", "Vaade eest.", "Projection.Direction.FromFront", "viewfront", iconOnly:=True)
            Once("Paremalt", "Vaade paremalt.", "Projection.Direction.FromRight", "viewright", iconOnly:=True)
        Else
            Once("Värskenda pilti", "Joonista pilt uuesti.", "Repaint", "refresh", iconOnly:=True)
        End If
    End Sub

    Private Sub BuildRibbon()
        ribbon.AddTab("Fail", accent:=True)
        ribbon.AddGroup("Joonis")
        Act("Uus", "Alusta tühja joonist või mudelit.", "new", Sub() NewModel(), True)
        Act("Ava", "Ava joonis või mudel (DXF, DWG, STEP).", "open", Sub() ChooseFile(), True)
        Act("Salvesta DXF", "Salvesta 2D-joonis DXF-failina.", "savedxf", Sub() SaveAs("dxf"), True)
        Act("Salvesta STEP", "Salvesta mudel STEP-failina.", "savestep", Sub() SaveAs("stp"), True)
        ribbon.AddGroup("Lahtilaotus ja painutus")
        Act("Too lahtilaotus", "Too lahtilaotuse režiimis tehtud detail painutatud 3D-kehana siia.", "bringflat", Sub() BringFlat(), True)
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)

        ' 2D töösakk: kõik, millega joonis valmis saab, on ühel sakil kohe näha. Lai ekraan: suured nupud ja nimed; kitsas aken:
        ' lint jätab parempoolsetel rühmadel nimed ära (CadRibbon.Arrange).
        ribbon.AddTab("Joonesta", "2d", home:=True)
        SelectGroup()
        ribbon.AddGroup("Joonista")
        Cmd("Joon", "Joon: klõpsa alguspunkt, siis klõpsa lõpp-punkt või trüki pikkus (100) või pikkus ja nurk (100<45) ja vajuta Enter. Järgmine joon jätkub eelmise otsast; Esc lõpetab.", "Constr.Line.TwoPoints", "line", True)
        Cmd("Ristkülik", "Ristkülik: klõpsa esimene nurk, siis klõpsa vastasnurk või trüki laius ja kõrgus (300 200) ja vajuta Enter.", "Constr.Rect.2DiagonalPoints", "rect", True)
        Cmd("Ring", "Ring: klõpsa keskpunkt, siis klõpsa punkt ringil või trüki raadius (25) ja vajuta Enter.", "Constr.Circle.CenterRadius", "circle", True)
        Cmd("Murdjoon", "Mitmest lõigust joon; topeltklõps või Enter lõpetab.", "Constr.Polyline", "polyline", True)
        Cmd("Kaar", "Kaar läbi kolme punkti.", "Constr.Arc.3Points", "arc", True)
        Act("Horisontaaljoon", "Joon, mis on alati horisontaalne.", "hline", Sub() StartAxisLine(True), sticky:=True)
        Act("Vertikaaljoon", "Joon, mis on alati vertikaalne.", "vline", Sub() StartAxisLine(False), sticky:=True)
        Cmd("Paralleeljoon", "Paralleeljoon kindlal kaugusel olemasolevast joonest.", "Constr.Line.ParallelDist", "parallel")
        Cmd("Ellips", "Ellips: keskpunkt ja kaks raadiust.", "Constr.Ellipse.CenterRadius", "ellipse")
        Cmd("Hulknurk", "Korrapärane hulknurk.", "Constr.Polygon", "polygon")
        Cmd("Punkt", "Punkt.", "Constr.Point", "point")
        Cmd("Tekst", "Tekst joonisele.", "Constr.Text.1Point", "text")
        Cmd("Viirutus", "Viiruta kinnine kontuur.", "Constr.Hatch.Inside", "hatch")
        Cmd("Ristjoon", "Ristjoon punktist joonele.", "Constr.Line.PointPerp", "perp")
        LineMenus()
        ribbon.AddGroup("Abijooned")
        AuxCmd("Abijoon", "Lõpmatu abijoon läbi kahe punkti. Abijooni faili ei salvestata.", "Constr.Line.TwoPoints", "line", True)
        Act("Horisontaalne", "Horisontaalne abijoon läbi punkti.", "aux:hline", Sub() StartAuxAxis(True), sticky:=True)
        Act("Vertikaalne", "Vertikaalne abijoon läbi punkti.", "aux:vline", Sub() StartAuxAxis(False), sticky:=True)
        AuxCmd("Paralleelne", "Paralleelne abijoon kindlal kaugusel olemasolevast joonest.", "Constr.Line.ParallelDist", "parallel")
        AuxCmd("Ristuv joonele", "Ristuv abijoon punktist joonele.", "Constr.Line.PointPerp", "perp")
        AuxCmd("Nurga all", "Abijoon nurga all: punkt ja nurk.", "Constr.Line.PointLengthAngle", "lineangle")
        AuxCmd("Abiring", "Abiring: keskpunkt ja raadius.", "Constr.Circle.CenterRadius", "circle")
        ribbon.AddGroup("Muuda")
        Cmd("Nihuta", "Nihuta valitud objekte.", "Object.Move", "move", True)
        Cmd("Pööra", "Pööra valitud objekte ümber punkti.", "Object.Rotate", "rotate", True)
        Cmd("Peegelda", "Peegelda valitud objekte joone suhtes.", "Object.Reflect", "mirror", True)
        Cmd("Skaleeri", "Muuda valitud objektide suurust.", "Object.Scale", "scale")
        Cmd("Kopeeri ridadesse", "Kopeeri valitud objektid ridadesse ja veergudesse.", "Copy.Matrix", "copygrid")
        Cmd("Kopeeri ringi", "Kopeeri valitud objektid ringi peale.", "Copy.Circular", "copyring")
        ribbon.AddGroup("Paranda")
        Cmd("Kärbi", "Kärbi joont teise joone juurest.", "Trim", "trim", True)
        Cmd("Pikenda", "Pikenda joon teise jooneni.", "Expand", "extend", True)
        Cmd("Faas", "Faas: lõika kahe joone nurk maha.", "Cut.Off", "chamfer")
        Cmd("Ümardus", "Ümarda kahe joone nurk raadiusega.", "Round.Off", "fillet")
        Cmd("Samakaugus", "Joon või kontuur kindlal kaugusel olemasolevast.", "Aequidist", "offset")
        Cmd("Poolita", "Lõika joon lõikepunktist kaheks.", "Trim.Split", "split")
        Cmd("Ühenda", "Vii kahe joone otsad nende lõikepunktis kokku.", "Connect", "connect")
        Cmd("Mitu nurka", "Ümarda mitu nurka korraga.", "RoundMultiple", "filletmulti")
        ribbon.AddGroup("Mõõda")
        Act("Mõõda kaugust", "Mõõda kaugust kahe punkti vahel: kaugus, ΔX, ΔY ja nurk. Tulemus on all olekuribal.", "measure", Sub() StartMeasure(), True, sticky:=True)
        Act("Mõõda valitut", "Valitud objektide pikkus, raadius, läbimõõt ja nurk. Tulemus on all olekuribal.", "measureobj", Sub() MeasureSelection())
        Dim sizes = ribbon.AddMenu("Mõõt joonisele", "Lisa mõõt joonisele.", False, Nothing, -1, "dimh")
        Choice(sizes, "Horisontaalmõõt", "Constr.Horizontal.Dimension", "dimh")
        Choice(sizes, "Vertikaalmõõt", "Constr.Vertical.Dimension", "dimv")
        Choice(sizes, "Kaldmõõt (piki joont)", "Constr.Sloping.Dimension", "dimslope")
        Choice(sizes, "Raadiuse mõõt", "Constr.Radius.Dimension", "radius")
        Choice(sizes, "Läbimõõdu mõõt", "Constr.Diameter.Dimension", "diameter")
        Choice(sizes, "Nurga mõõt", "Constr.Angle.Dimension.Objects", "dimangle")
        ' 1.28.2: Painutusest toodud laotus läheb pärast muutmist samalt sakilt tagasi.
        ribbon.AddGroup("Painutus")
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)
        ViewColumn(False)

        ' 3D töösakk: eskiis, eskiisist keha, valmis kehad, liitmine ja servad.
        ribbon.AddTab("Mudel", "3d", home:=True)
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
        Cmd("Liida", "Liida kaks keha üheks.", "Constr.Solid.Fuse", "union", True)
        Cmd("Lahuta", "Lõika üks keha teisest välja.", "Constr.Solid.Difference", "subtract", True)
        Cmd("Ühisosa", "Jäta alles kahe keha ühisosa.", "Constr.Solid.Intersect", "intersect", True)
        ribbon.AddGroup("Servad ja seinad")
        Cmd("Ümarda servad", "Ümarda keha servad.", "Fillet", "fillet3d", True)
        Cmd("Faasi servad", "Faasi keha servad.", "Chamfer", "chamfer3d", True)
        Cmd("Õõnesta", "Tee kehast kindla seinapaksusega kest.", "MakeHollow", "shell", True)
        ribbon.AddGroup("Painutus")
        Act("Too lahtilaotus", "Too lahtilaotuse režiimis tehtud detail painutatud 3D-kehana siia.", "bringflat", Sub() BringFlat(), True)
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)
        ViewColumn(True)

        ribbon.AddTab("Muuda")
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

        ribbon.AddTab("Abijooned", "2d")
        ribbon.AddGroup("Abijooned")
        AuxCmd("Läbi kahe punkti", "Lõpmatu abijoon läbi kahe punkti.", "Constr.Line.TwoPoints", "line", True)
        Act("Horisontaalne", "Horisontaalne abijoon läbi punkti.", "aux:hline", Sub() StartAuxAxis(True), True, sticky:=True)
        Act("Vertikaalne", "Vertikaalne abijoon läbi punkti.", "aux:vline", Sub() StartAuxAxis(False), True, sticky:=True)
        AuxCmd("Paralleelne kaugusel", "Paralleelne abijoon kindlal kaugusel.", "Constr.Line.ParallelDist", "parallel")
        AuxCmd("Paralleelne läbi punkti", "Paralleelne abijoon läbi punkti.", "Constr.Line.ParallelPoint", "parallelpt")
        AuxCmd("Ristuv joonele", "Ristuv abijoon punktist joonele.", "Constr.Line.PointPerp", "perp")
        AuxCmd("Puutuja ringile", "Abijoon puutujana punktist ringile.", "Constr.Line.PointTangent", "tangent")
        AuxCmd("Puutuja kahele ringile", "Abijoon puutujana kahele ringile.", "Constr.Line.TwoTangents", "tangent2")
        AuxCmd("Nurga all", "Abijoon nurga all: punkt ja nurk.", "Constr.Line.PointLengthAngle", "lineangle")
        AuxCmd("Nurgapoolitaja", "Nurgapoolitaja abijoonena.", "Constr.Line.BisectAngle", "bisect")
        AuxCmd("Keskristsirge", "Keskristsirge abijoonena.", "Constr.Line.MiddlePerp", "midperp")
        ribbon.AddGroup("Abiringid")
        AuxCmd("Abiring", "Abiring: keskpunkt ja raadius.", "Constr.Circle.CenterRadius", "circle", True)
        AuxCmd("Kaks punkti", "Abiring kahe punkti järgi.", "Constr.Circle.2Points", "circle2p")
        AuxCmd("Kolm punkti", "Abiring kolme punkti järgi.", "Constr.Circle.3Points", "circle3p")
        AuxCmd("Puutuja, punkt, raadius", "Abiring: puutuja, punkt ja raadius.", "Constr.Circle.TangentPointRadius", "circletpr")
        AuxCmd("Kaks puutujat, raadius", "Abiring: kaks puutujat ja raadius.", "Constr.Circle.TwoTangentsRadius", "circlettr")
        AuxCmd("Kolm puutujat", "Abiring kolme puutujaga.", "Constr.Circle.ThreeTangents", "circlettt")
        ribbon.AddGroup("Näita ja kustuta")
        Act("Näita abijooni", "Peida abijooned ajutiselt või too need tagasi.", "auxshow", Sub() ShowAuxLines(Not auxShown), True, isChecked:=Function() auxShown)
        Act("Kustuta abijooned", "Kustuta joonise kõik abijooned ja abiringid.", "auxdelete", Sub() DeleteAuxLines(), True)

        ribbon.AddTab("Mõõdud")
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

        ribbon.AddTab("Vaade")
        ribbon.AddGroup("Suum")
        Once("Kõik nähtavale", "Mahuta kogu joonis vaatesse.", "Zoom.Total", "zoomfit", True)
        Cmd("Suumi aknaga", "Tõmba raam ümber ala, mida suurendada.", "Zoom.Detail", "zoomwindow", True)
        Once("Suurenda", "Suurenda.", "Zoom.DetailPlus", "zoomin")
        Once("Vähenda", "Vähenda.", "Zoom.DetailMinus", "zoomout")
        Once("Värskenda pilti", "Joonista pilt uuesti.", "Repaint", "refresh")
        ribbon.AddGroup("Vaate suund")
        Once("Pealt", "Vaade pealt.", "Projection.Direction.FromTop", "viewtop", True)
        Once("Eest", "Vaade eest.", "Projection.Direction.FromFront", "viewfront", True)
        Once("Paremalt", "Vaade paremalt.", "Projection.Direction.FromRight", "viewright", True)
        Once("Isomeetria", "Ruumiline vaade.", "Projection.Direction.Isometric", "viewiso", True)
        ribbon.AddGroup("Lõuend")
        Act("Tume lõuend", "2D joonise taust: must (jooned valged) või valge (jooned mustad).", "darkcanvas", Sub() ToggleDarkCanvas(), True, isChecked:=Function() darkCanvas)
    End Sub

    ' Lõpetab käimasoleva käsu ja läheb tagasi valimisse (sama mis Esc).
    Private Sub StopCommand()
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            runningStatus = Nothing
            chainEnd = Nothing
            If Not TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.SelectObjectsAction Then cad.CadFrame.RemoveActiveAction()
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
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
        exactCaption.Text = DxfSorter.UiText.Translate(exactCaption.Text)
        exactCaption.Font = New Font("Segoe UI", 8.5F)
        exactHost.Controls.Add(exactBox)
        exactHost.Controls.Add(exactCaption)
        countLabel.Font = New Font("Segoe UI", 8.5F)
        ' Dokkimine: viimasena lisatu on kõige paremal; olekutekst täidab ülejäänud laiuse.
        statusLabel.Dock = DockStyle.Fill
        bottomBar.Controls.Add(statusLabel)
        bottomBar.Controls.Add(exactHost)
        bottomBar.Controls.Add(optionsPanel)
        bottomBar.Controls.Add(penHost)
        bottomBar.Controls.Add(countLabel)
        host.Controls.Add(commandHost)
        LoadSideKeys()
        AddHandler Resize, Sub() ApplySizes()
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
        If bottomBar.Height <> barHeight Then bottomBar.Height = barHeight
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
        exactHost.Width = CInt(250 * ratio)
        exactHost.Padding = New Padding(0, CInt(5 * ratio), CInt(6 * ratio), 0)
        exactHost.BackColor = strip
        exactCaption.Width = CInt(56 * ratio)
        exactCaption.ForeColor = ink
        exactCaption.BackColor = strip
        penHost.Width = CInt(190 * ratio)
        penHost.Padding = New Padding(CInt(8 * ratio), CInt(5 * ratio), CInt(4 * ratio), CInt(5 * ratio))
        penHost.BackColor = strip
        colourSwatch.Width = CInt(30 * ratio)
        countLabel.Width = CInt(130 * ratio)
        countLabel.BackColor = strip
        countLabel.ForeColor = If(dark, Color.FromArgb(160, 172, 188), Color.FromArgb(104, 114, 128))
        commandHost.BackColor = paper
        PlaceFields()
        sideBar.Invalidate()
        ShowStatusColours()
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

    ' Väljad on näha ainult siis, kui neid on vaja: käsk käib või midagi on valitud (ja lüliti "Väljad" on sees).
    Private Sub ShowFieldsIfNeeded()
        If cad Is Nothing Then Return
        Dim wanted = False
        If showFields Then
            Dim current = cad.CadFrame.ActiveAction
            wanted = Not (current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction) OrElse SelectedObjects().Count > 0
        End If
        If commandHost.Visible = wanted Then Return
        If wanted Then PlaceFields()
        commandHost.Visible = wanted
        If wanted Then commandHost.BringToFront()
    End Sub

    ' Olekuriba: hele nagu lint; kui käsk käib, on riba sinine, et käsu juhis jääks silma.
    Private Sub ShowStatusColours()
        If selecting Then
            statusLabel.BackColor = If(AppTheme.Dark, Color.FromArgb(30, 38, 48), Color.FromArgb(228, 232, 238))
            statusLabel.ForeColor = If(AppTheme.Dark, Color.Gainsboro, Color.FromArgb(34, 42, 54))
        Else
            statusLabel.BackColor = If(AppTheme.Dark, Color.FromArgb(40, 84, 150), Color.FromArgb(22, 108, 214))
            statusLabel.ForeColor = Color.White
        End If
    End Sub

    ' ---------- valikute vaikeseaded ja meelespidamine ----------

    ' 1.27.3: haaramise valikud ja käsu kordamine jäävad meelde. Enne olid need pärast iga käivitamist välja lülitatud ja uut joont ei
    ' saanud eelmise joone otsa külge – kinnist kontuuri ei olnud võimalik joonistada. Esimesel korral on sees lõpp- ja keskpunktide,
    ' ringi keskpunkti ja lõikepunktide haaramine ning käsu kordamine.
    Private Shared ReadOnly OptionDefaults As New Dictionary(Of String, Boolean) From {
        {"Activate.Grid", False}, {"Activate.Ortho", False}, {"Snap.ObjectSnapPoint", True}, {"Snap.ObjectPoint", False}, {"Snap.DropPoint", False},
        {"Snap.ObjectCenter", True}, {"Snap.TangentPoint", False}, {"Snap.Intersections", True}, {"Kordus", True}, {"Jatka", True}, {"Tume", True}, {"Valjad", True}}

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
            rows.Add("Kordus=" & If(RepeatSetting(), "1", "0"))
            rows.Add("Jatka=" & If(continueLines, "1", "0"))
            rows.Add("Tume=" & If(darkCanvas, "1", "0"))
            rows.Add("Valjad=" & If(showFields, "1", "0"))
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
        If countLabel.Text <> title Then countLabel.Text = title
        Dim detail = If(rows.Count = 0, DxfSorter.UiText.Translate("Tühi: vali ülevalt käsk ja joonista."), String.Join(vbCrLf, rows))
        If CStr(countLabel.Tag) <> detail Then
            countLabel.Tag = detail
            flatTips.SetToolTip(countLabel, detail)
        End If
    End Sub

    ' ---------- vaate vahetus ja lõuend ----------

    ''' <summary>2D joonis (pealtvaade, abijooned) või 3D mudel; sama kest, lindil on režiimi sakid.</summary>
    Friend Sub ShowStyle(flat As Boolean)
        draftStyle = flat
        runningStatus = Nothing
        ribbon.ShowMode(If(flat, "2d", "3d"))
        ' Täpne sisestus (kaugus ja nurk XY-tasandil) on 2D joonise jaoks; 3D käsud küsivad oma väärtused käsu väljadel.
        exactHost.Visible = flat
        ApplySideBar()
        ApplySizes()
        statusLabel.Text = DxfSorter.UiText.Translate(If(flat, FlatPrompt, "Vali käsk ülevalt või vasakult; väärtused küsib käsk lõuendi paremas ülanurgas. Hiire rullik suumib, keskmine nupp nihutab."))
        If cad Is Nothing Then Return
        Try
            AssignIcons()
            cad.ToolbarsVisible = False
            MoveExplorer()
            ApplySavedOptions()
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
        ' 2D joonis mustal lõuendil (Jüri 24.12: "tagataust võiks tume olla, must, 2D joonistamisel – selline selgem"); 3D mudel heledal.
        view.BackgroundColor = If(draftStyle AndAlso darkCanvas, Color.Black, Color.White)
        view.LineWidthMode = True
        view.Projection.UseLineWidth = True
        view.Invalidate()
    End Sub

    ' Hele lõuend: võrk (samm valitakse suurenduse järgi: 1, 5, 10, 50, 100 … mm) ning X-telg punane ja Y-telg roheline läbi nullpunkti.
    ' 3D mudelil on sama võrk XY-tasandil kindla suurusega (± 500 mm) ja CADability oma teljerist jääb alles.
    Private Sub PaintFlatBackground(paint As CADability.IPaintTo3D, view As CADability.ModelView, ByRef handled As CADability.ModelView.BackgroundTaskHandled)
        handled = CADability.ModelView.BackgroundTaskHandled.Nothing
        Try
            ' Vaate suuna vahetus teeb uue projektsiooni, kus joone laiust ei kasutata – jooned jäid ühe piksli laiuseks.
            If Not view.Projection.UseLineWidth Then view.Projection.UseLineWidth = True
            paint.UseZBuffer(False)
            paint.SetLineWidth(Nothing)
            paint.SetLinePattern(Nothing)
            Dim night = draftStyle AndAlso darkCanvas
            Dim minor = If(night, Color.FromArgb(26, 30, 36), Color.FromArgb(232, 236, 243)), major = If(night, Color.FromArgb(48, 54, 64), Color.FromArgb(206, 213, 226))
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
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
    End Sub


    ' ---------- vasak tööriistariba: sisu ja kohandamine ----------

    ' Algne sisu 2D-s: abijooned ja abiringid samas järjekorras nagu TruTops CAD-i püstisel ribal (Jüri pilt 24.12.2026).
    Private Shared ReadOnly SideDefaults2D As String() = {"Läbi kahe punkti|aux:line", "Paralleelne kaugusel|aux:parallel", "Paralleelne läbi punkti|aux:parallelpt",
        "Horisontaalne|aux:hline", "Vertikaalne|aux:vline", "Puutuja ringile|aux:tangent", "Ristuv joonele|aux:perp", "Nurga all|aux:lineangle",
        "Nurgapoolitaja|aux:bisect", "Puutuja kahele ringile|aux:tangent2", "Keskristsirge|aux:midperp", "-", "Abiring|aux:circle", "Kaks punkti|aux:circle2p",
        "Kolm punkti|aux:circle3p", "Puutuja, punkt, raadius|aux:circletpr", "Kaks puutujat, raadius|aux:circlettr", "Kolm puutujat|aux:circlettt", "-",
        "Näita abijooni|auxshow", "Kustuta abijooned|auxdelete"}
    Private Shared ReadOnly SideDefaults3D As String() = {"Isomeetria|viewiso", "Pealt|viewtop", "Eest|viewfront", "Paremalt|viewright", "-",
        "Kõik nähtavale|zoomfit", "Suumi aknaga|zoomwindow", "-", "Pressi välja|extrude", "Tõmba pinda|pushpull", "Kast|box", "Silinder|cylinder"}

    Private Shared Function SideFile() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "joonestus-kulgriba.txt")
    End Function

    Private Function SideMode() As String
        Return If(draftStyle, "2d", "3d")
    End Function

    Private Sub LoadSideKeys()
        sideKeys("2d") = New List(Of String)(SideDefaults2D)
        sideKeys("3d") = New List(Of String)(SideDefaults3D)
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
        Dim available = ribbon.ItemsForMode(SideMode())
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
    End Sub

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
                                                    keys.AddRange(If(mode = "2d", SideDefaults2D, SideDefaults3D))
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
