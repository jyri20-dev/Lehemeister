Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

''' <summary>1.23.0 (kasutaja 23.12.2026: Joonestuses võiks olla ka 3D joonestamine ning SolidWorksi ja AutoCADi laadsed tööriistad;
''' "lisa need juurde ... saame kujundada enda jaoks"): üldine 2D/3D joonestus avatud lähtekoodiga CADability tuuma peal
''' (MIT, lähtekood kaustas ThirdParty/CADability). Ülemine rida on meie oma eestikeelne käsuriba; selle all on CADability enda
''' ikooniribad, lõuend ja omaduste paneel (inglise keeles), kuhu käsk küsib oma mõõdud ja valikud.
''' 1.25.0: sama mudel kahes paigutuses – "3D mudel" (see fail) ja "2D joonis" (CadWorkspace.Flat.vb, ShowStyle).</summary>
Partial Friend NotInheritable Class CadWorkspace
    Inherits UserControl

    ''' <summary>Mudel salvestati STEP-failina ja tuleb avada Painutuses.</summary>
    Public Event OpenInBending(fileName As String)

    ''' <summary>Lahtilaotuse režiimi detail painutatud tahkisena (STEP-faili tee) või Nothing, kui seda ei saa teha.</summary>
    Friend Property BentStepSource As Func(Of String)

    Private cad As CadControl
    ' Käsud on ühel menüüreal (Fail, Muuda, 2D, 3D, Vaade), et lõuendile jääks ruumi; nupuridu oli neli.
    Private ReadOnly commandBar As New MenuStrip With {.Dock = DockStyle.Top, .ShowItemToolTips = True, .Padding = New Padding(6, 3, 6, 3),
        .Font = New Font("Segoe UI", 10.0F)}
    Private currentGroup As ToolStripMenuItem
    Private ReadOnly host As New Panel With {.Dock = DockStyle.Fill}
    Private ReadOnly statusLabel As New Label With {.Dock = DockStyle.Bottom, .AutoSize = False, .Height = 24, .TextAlign = ContentAlignment.MiddleLeft,
        .Tag = "muted", .Padding = New Padding(6, 0, 0, 0),
        .Text = "Vali käsk ülevalt; mõõdud ja valikud küsib käsk paremal paneelil. Hiire rullik suumib, keskmine nupp nihutab."}
    Private ReadOnly bendingItem As New ToolStripMenuItem("Edasi Painutusse")

    Public Sub New()
        Dock = DockStyle.Fill
        AddGroup("Fail")
        AddAction("Uus", "Alusta tühja mudelit.", Sub() NewModel())
        AddAction("Ava…", "Ava STEP, DXF või DWG.", Sub() ChooseFile())
        AddAction("Too lahtilaotus", "Too lahtilaotuse režiimis tehtud detail painutatud 3D-kehana siia.", Sub() BringFlat())
        AddAction("Salvesta STEP…", "Salvesta mudel STEP-failina.", Sub() SaveAs("stp"))
        AddAction("Salvesta DXF…", "Salvesta 2D-joonis DXF-failina.", Sub() SaveAs("dxf"))
        AddGroup("Muuda")
        AddCommand("Võta tagasi", "Edit.Undo", "Võta viimane samm tagasi.")
        AddCommand("Tee uuesti", "Edit.Redo", "Tee tagasi võetud samm uuesti.")
        AddCommand("Kustuta", "Object.Delete", "Kustuta valitud objektid.")
        AddCommand("Nihuta", "Object.Move", "Nihuta valitud objekte.")
        AddCommand("Pööra", "Object.Rotate", "Pööra valitud objekte.")
        AddCommand("Peegelda", "Object.Reflect", "Peegelda valitud objekte.")
        AddCommand("Skaleeri", "Object.Scale", "Muuda valitud objektide suurust.")
        AddCommand("Reamuster", "Copy.Matrix", "Kopeeri valitud objektid ridadesse ja veergudesse.")
        AddCommand("Ringmuster", "Copy.Circular", "Kopeeri valitud objektid ringi peale.")
        AddGroup("2D")
        AddCommand("Joon", "Constr.Line.TwoPoints", "Joon kahe punkti vahel.")
        AddCommand("Murdjoon", "Constr.Polyline", "Mitmest lõigust joon.")
        AddCommand("Ristkülik", "Constr.Rect.2DiagonalPoints", "Ristkülik kahe vastasnurga järgi.")
        AddCommand("Ringjoon", "Constr.Circle.CenterRadius", "Ringjoon keskpunkti ja raadiuse järgi.")
        AddCommand("Kaar", "Constr.Arc.3Points", "Kaar läbi kolme punkti.")
        AddCommand("Kärbi", "Trim", "Kärbi joont teise joone juurest.")
        AddCommand("Poolita", "Trim.Split", "Lõika joon lõikepunktist kaheks.")
        AddCommand("Ümarda nurk", "Round.Off", "Ümarda kahe joone nurk raadiusega.")
        AddCommand("Faas", "Cut.Off", "Lõika kahe joone nurk faasiga.")
        AddCommand("Samakaugus", "Aequidist", "Joon või kontuur kindlal kaugusel olemasolevast (offset).")
        AddCommand("Mõõt", "Constr.Dimension", "Lisa mõõt.")
        AddCommand("Tekst", "Constr.Text", "Lisa tekst.")
        AddAction("Mõõda kaugust", "Mõõda kaugust kahe punkti vahel; joonisele ei lisata midagi.", Sub() StartMeasure())
        ' 1.26.0: abijooned on ainult 2D joonise vaates (3D vaates on need peidus); samad käsud on nuppudena vasakus tulbas.
        AddGroup("Abijooned")
        currentGroup.Tag = "2d"
        AddAction("Horisontaalne abijoon", "Lõpmatu horisontaalne abijoon läbi punkti.", Sub() StartAuxAxis(True))
        AddAction("Vertikaalne abijoon", "Lõpmatu vertikaalne abijoon läbi punkti.", Sub() StartAuxAxis(False))
        AddAction("Abijoon läbi kahe punkti", "Lõpmatu abijoon läbi kahe punkti.", Sub() RunAuxCommand("Constr.Line.TwoPoints", "Abijoon läbi kahe punkti"))
        AddAction("Näita või peida abijooned", "Peida abijooned ajutiselt või too need tagasi.", Sub() ShowAuxLines(Not auxShown))
        AddAction("Kustuta kõik abijooned", "Kustuta joonise kõik abijooned ja abiringid.", Sub() DeleteAuxLines())
        AddGroup("3D")
        currentGroup.Tag = "3d"
        AddCommand("Kast", "Constr.Box", "Risttahukas.")
        AddCommand("Silinder", "Constr.Cylinder", "Silinder.")
        AddCommand("Koonus", "Constr.Cone", "Koonus.")
        AddCommand("Kera", "Constr.Sphere", "Kera.")
        AddCommand("Pressi välja", "Constr.Solid.FaceExtrude", "Tee kinnisest kontuurist või pinnast keha (extrude).")
        AddCommand("Pöördkeha", "Constr.Solid.FaceRotate", "Pööra kontuur ümber telje kehaks.")
        AddCommand("Tõmba pinda", "PushPull", "Lükka või tõmba keha pinda (push/pull).")
        AddCommand("Liida", "Constr.Solid.Fuse", "Liida kaks keha üheks.")
        AddCommand("Lahuta", "Constr.Solid.Difference", "Lõika üks keha teisest välja.")
        AddCommand("Ühisosa", "Constr.Solid.Intersect", "Jäta alles kahe keha ühisosa.")
        AddCommand("Ümarda servad", "Fillet", "Ümarda keha servad.")
        AddCommand("Faasi servad", "Chamfer", "Faasi keha servad.")
        AddCommand("Õõnesta", "MakeHollow", "Tee kehast kindla seinapaksusega kest.")
        AddGroup("Vaade")
        AddCommand("Pealt", "Projection.Direction.FromTop", "Vaade pealt.")
        AddCommand("Eest", "Projection.Direction.FromFront", "Vaade eest.")
        AddCommand("Paremalt", "Projection.Direction.FromRight", "Vaade paremalt.")
        AddCommand("Isomeetria", "Projection.Direction.Isometric", "Ruumiline vaade.")
        AddCommand("Mahuta", "Zoom.Total", "Mahuta kogu mudel vaatesse.")
        bendingItem.Font = New Font(commandBar.Font, FontStyle.Bold)
        bendingItem.ToolTipText = DxfSorter.UiText.Translate("Salvesta mudel STEP-ina ja ava see Painutuses (lahtilaotus, pingi kontroll).")
        AddHandler bendingItem.Click, Sub() SendToBending()
        commandBar.Items.Add(bendingItem)
        ' Dokkimise järjekord: tagumine (viimasena lisatud) dokitakse esimesena. 2D joonise ribad (1.25.0) jäävad menüürea ja
        ' käsurea vahele: üleval joonistusnupud, all haaramine/suum/mõõdud, vasakul abijoonte tulp.
        BuildFlatBars()
        Controls.Add(host)
        Controls.Add(sideBar)
        Controls.Add(bottomBar)
        Controls.Add(drawBar)
        Controls.Add(statusLabel)
        Controls.Add(commandBar)
        FileDrop.Enable(Me, {".step", ".stp", ".dxf", ".dwg"}, Sub(names) OpenFile(names(0)))
    End Sub

    Private Sub AddGroup(caption As String)
        currentGroup = New ToolStripMenuItem(caption)
        commandBar.Items.Add(currentGroup)
    End Sub

    Private Sub AddAction(caption As String, tip As String, action As Action)
        Dim item As New ToolStripMenuItem(caption) With {.ToolTipText = DxfSorter.UiText.Translate(tip)}
        AddHandler item.Click, Sub() action()
        currentGroup.DropDownItems.Add(item)
    End Sub

    Private Sub AddCommand(caption As String, menuId As String, tip As String)
        AddAction(caption, tip, Sub() RunCommand(menuId))
    End Sub

    ''' <summary>Teeb CADability akna esimesel kasutamisel (alles siis laaditakse tuum).</summary>
    Friend Function EnsureStarted() As Boolean
        If cad IsNot Nothing Then Return True
        Try
            Cursor = Cursors.WaitCursor
            ' Liides inglise keeles (teine keel on saksa); eestikeelne on meie käsuriba.
            CADability.UserInterface.StringTable.LanguageFromGlobalSettings = False
            CADability.UserInterface.StringTable.ActiveLanguage = "english"
            Dim control As New CadControl With {.Dock = DockStyle.Fill}
            host.Controls.Add(control)
            control.CreateControl()
            control.CadFrame.GenerateNewProject()
            cad = control
            ' 1.25.0: 2D joonise käsurida ja lülitite olek.
            AddHandler control.CadFrame.ActionTerminatedEvent, AddressOf FlatActionEnded
            AddHandler control.CadFrame.ActionStartedEvent, AddressOf FlatActionStarted
            AddHandler Application.Idle, AddressOf RefreshFlatState
            AddHandler Disposed, Sub() RemoveHandler Application.Idle, AddressOf RefreshFlatState
            Diagnostics.EventInfo("Joonestus 2D/3D", "CADability aken avatud")
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: akna avamine", ex)
            Return False
        Finally
            Cursor = Cursors.Default
        End Try
    End Function

    Private Sub RunCommand(menuId As String, Optional aux As Boolean = False)
        If Not EnsureStarted() Then Return
        Try
            ' 1.26.0: abijoone režiim kehtib ainult abijoone nupust käivitatud käsu ajal.
            auxMode = aux
            cad.CadFrame.OnCommand("MenuId." & menuId)
            cad.CadCanvas.Focus()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: käsk " & menuId, ex)
        End Try
    End Sub

    Private Function HasObjects() As Boolean
        Return cad IsNot Nothing AndAlso cad.CadFrame.Project IsNot Nothing AndAlso cad.CadFrame.Project.GetActiveModel().Count > 0
    End Function

    Private Function ConfirmReplace() As Boolean
        If Not HasObjects() Then Return True
        Return UiMessage.Show(Me, "Praegune mudel asendatakse. Kas jätkan?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
    End Function

    Private Sub NewModel()
        If Not EnsureStarted() OrElse Not ConfirmReplace() Then Return
        Try
            cad.CadFrame.Project = CADability.Project.CreateSimpleProject()
            statusLabel.Text = "Uus tühi mudel."
            If draftStyle Then ShowStyle(True)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: uus mudel", ex)
        End Try
    End Sub

    Private Sub ChooseFile()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Ava mudel või joonis"),
                                                 .Filter = UiMessage.DialogFilter("Mudelid ja joonised (*.step;*.stp;*.dxf;*.dwg)|*.step;*.stp;*.dxf;*.dwg")}
            If dialog.ShowDialog(FindForm()) = DialogResult.OK Then OpenFile(dialog.FileName)
        End Using
    End Sub

    ''' <summary>Avab STEP-, DXF- või DWG-faili mudelina (asendab praeguse mudeli pärast küsimist).</summary>
    Friend Sub OpenFile(fileName As String)
        If Not EnsureStarted() OrElse Not ConfirmReplace() Then Return
        Try
            Cursor = Cursors.WaitCursor
            Dim kind = Path.GetExtension(fileName).ToLowerInvariant()
            Dim format = If(kind = ".dxf", "dxf", If(kind = ".dwg", "dwg", "stp"))
            Dim loaded = CADability.Project.ReadFromFile(fileName, format)
            If loaded Is Nothing Then
                UiMessage.Show(Me, "Faili ei saanud avada: " & Path.GetFileName(fileName), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            cad.CadFrame.Project = loaded
            ' 1.25.0: uus mudel tähendab uut vaadet – 2D joonise taust, teljed ja pealtvaade pannakse uuesti.
            If draftStyle Then ShowStyle(True)
            cad.CadFrame.OnCommand("MenuId.Zoom.Total")
            statusLabel.Text = "Avatud: " & Path.GetFileName(fileName)
            Diagnostics.EventInfo("Joonestus 2D/3D: fail avatud", format, fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: faili avamine", ex, fileName)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Sub BringFlat()
        Dim source = BentStepSource
        Dim stepFile = If(source Is Nothing, Nothing, source())
        If stepFile Is Nothing Then
            UiMessage.Show(Me, "Lahtilaotuse režiimis ei ole detaili, mida 3D-sse tuua (kontuur ja vähemalt üks paindejoon).", "Joonestus",
                           MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        OpenFile(stepFile)
    End Sub

    Private Sub SaveAs(format As String)
        If Not EnsureStarted() Then Return
        If Not HasObjects() Then
            UiMessage.Show(Me, "Mudel on tühi: ei ole midagi salvestada.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim asStep = format = "stp"
        Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle(If(asStep, "Salvesta STEP", "Salvesta DXF")),
                                                 .Filter = UiMessage.DialogFilter(If(asStep, "STEP-mudel (*.step)|*.step", "DXF-joonis (*.dxf)|*.dxf")),
                                                 .FileName = If(asStep, "mudel.step", "joonis.dxf"), .OverwritePrompt = True}
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Try
                Cursor = Cursors.WaitCursor
                ' 1.26.0: abijooned on konstrueerimise abi – faili neid ei salvestata (öeldakse teates, mitu jäi välja).
                Dim leftOut = 0
                If asStep Then
                    If Not ProjectForExport(leftOut).Export(dialog.FileName, format) Then Throw New IOException("Eksport ei õnnestunud.")
                Else
                    leftOut = ExportDrawing(dialog.FileName)
                End If
                UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(dialog.FileName) &
                                     If(leftOut > 0, " · " & DxfSorter.UiText.Translate("abijooni faili ei salvestatud:") & " " & leftOut.ToString(Globalization.CultureInfo.CurrentCulture), ""),
                                     Path.GetDirectoryName(dialog.FileName))
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus 2D/3D: salvestamine", ex, dialog.FileName)
            Finally
                Cursor = Cursors.Default
            End Try
        End Using
    End Sub

    ''' <summary>DXF-i salvestamine (1.25.0). CADability kirjutab murdjoone ja ristküliku 3D-polüjoonena, mida laseri ettevalmistus ei
    ''' taha (LaserReady: "3D-polüjoon"). Tasapinnalised (Z = 0) tehakse siin 2D-polüjooneks. Fail kirjutatakse selleks netDxf-iga
    ''' uuesti; kui netDxf ei lugenud kõiki objekte (arv ei klapi failis olevaga), ühtegi 3D-polüjoont ei ole või teisendus ei
    ''' õnnestu, jääb CADability enda fail muutmata – midagi ei jäeta vaikselt välja.
    ''' 1.26.0: abijooned (kiht "Abijooned") jäetakse failist välja; tagastab, mitu neid oli.</summary>
    Friend Function ExportDrawing(target As String) As Integer
        Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "joonestus")
        Directory.CreateDirectory(folder)
        Dim raw = Path.Combine(folder, "eksport.dxf")
        Dim leftOut = 0
        If Not ProjectForExport(leftOut).Export(raw, "dxf") Then Throw New IOException("Eksport ei õnnestunud.")
        Dim converted = 0
        Try
            Dim document = DxfSorter.DxfStructureCheck.Load(raw)
            Dim written = DxfEntityCount(raw)
            If document IsNot Nothing Then document.Entities.ActiveLayout = "Model"
            If document IsNot Nothing AndAlso document.Entities.All.Count() <> written Then
                Diagnostics.EventInfo("Joonestus: DXF-i polüjoonte teisendus jäi ära", "failis objekte " & written.ToString(Globalization.CultureInfo.InvariantCulture) &
                                      ", loeti " & document.Entities.All.Count().ToString(Globalization.CultureInfo.InvariantCulture), target)
            ElseIf document IsNot Nothing Then
                For Each curve In document.Entities.Polylines3D.ToList()
                    Dim points = curve.Vertexes.ToList()
                    If points.Count < 2 OrElse points.Any(Function(p) Math.Abs(p.Z) > 0.0000001) Then Continue For
                    Dim closed = curve.IsClosed
                    ' CADability sulgeb kontuuri esimese tipu kordamisega.
                    If points.Count > 2 AndAlso Math.Abs(points(0).X - points(points.Count - 1).X) < 0.000000001 AndAlso Math.Abs(points(0).Y - points(points.Count - 1).Y) < 0.000000001 Then
                        closed = True
                        points.RemoveAt(points.Count - 1)
                    End If
                    Dim flat As New netDxf.Entities.Polyline2D(points.Select(Function(p) New netDxf.Entities.Polyline2DVertex(p.X, p.Y)), closed) With {
                        .Layer = curve.Layer, .Linetype = curve.Linetype, .Color = curve.Color, .Lineweight = curve.Lineweight}
                    document.Entities.Remove(curve)
                    document.Entities.Add(flat)
                    converted += 1
                Next
                If converted > 0 AndAlso document.Save(target) Then
                    Diagnostics.EventInfo("Joonestus: DXF salvestatud", "3D-polüjooni 2D-ks " & converted.ToString(Globalization.CultureInfo.InvariantCulture) &
                                          ", abijooni välja jäetud " & leftOut.ToString(Globalization.CultureInfo.InvariantCulture), target)
                    Return leftOut
                End If
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: DXF-i polüjoonte teisendus jäi ära", ex.Message, target)
        End Try
        File.Copy(raw, target, True)
        Return leftOut
    End Function

    ''' <summary>Mitu joonise objekti on DXF-i tekstifaili osas ENTITIES. Polüjoone tipud ja ploki atribuudid ei ole eraldi objektid;
    ''' paberilehe vaateaken (VIEWPORT, CADability kirjutab selle alati) ei ole joonise osa.</summary>
    Friend Shared Function DxfEntityCount(fileName As String) As Integer
        Dim lines = File.ReadAllLines(fileName)
        Dim count = 0
        Dim inEntities = False
        For index = 0 To lines.Length - 2 Step 2
            Dim code = lines(index).Trim()
            Dim value = lines(index + 1).Trim()
            If code = "0" Then
                If value = "ENDSEC" Then
                    inEntities = False
                ElseIf inEntities AndAlso value <> "VERTEX" AndAlso value <> "SEQEND" AndAlso value <> "ATTRIB" AndAlso value <> "VIEWPORT" Then
                    count += 1
                End If
            ElseIf code = "2" AndAlso value = "ENTITIES" AndAlso index >= 2 AndAlso lines(index - 1).Trim() = "SECTION" Then
                inEntities = True
            End If
        Next
        Return count
    End Function

    Private Sub SendToBending()
        If Not EnsureStarted() Then Return
        Dim solids = 0
        If HasObjects() Then solids = cad.CadFrame.Project.GetActiveModel().AllObjects.OfType(Of CADability.GeoObject.Solid)().Count()
        If solids = 0 Then
            UiMessage.Show(Me, "Mudelis ei ole tahket keha. Painutus avab tahke keha: tee kontuurist keha käsuga ""Pressi välja"" või too lahtilaotuse detail.",
                           "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If solids > 1 Then
            UiMessage.Show(Me, "Mudelis on " & solids.ToString(Globalization.CultureInfo.CurrentCulture) & " keha. Painutus avab ühe keha: liida kehad või kustuta üleliigsed.",
                           "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Cursor = Cursors.WaitCursor
            Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "joonestus")
            Directory.CreateDirectory(folder)
            Dim target = Path.Combine(folder, "mudel.step")
            Dim leftOut = 0
            If Not ProjectForExport(leftOut).Export(target, "stp") Then Throw New IOException("STEP-i eksport ei õnnestunud.")
            Diagnostics.EventInfo("Joonestus 2D/3D: edasi Painutusse", "kehi 1", target)
            RaiseEvent OpenInBending(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: mudeli saatmine Painutusse", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub
End Class
