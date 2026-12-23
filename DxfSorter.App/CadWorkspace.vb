Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

''' <summary>1.23.0 (kasutaja 23.12.2026: Joonestuses võiks olla ka 3D joonestamine ning SolidWorksi ja AutoCADi laadsed tööriistad;
''' "lisa need juurde ... saame kujundada enda jaoks"): üldine 2D/3D joonestus avatud lähtekoodiga CADability tuuma peal
''' (MIT, lähtekood kaustas ThirdParty/CADability). Ülemine rida on meie oma eestikeelne käsuriba; selle all on CADability enda
''' ikooniribad, lõuend ja omaduste paneel (inglise keeles), kuhu käsk küsib oma mõõdud ja valikud.</summary>
Friend NotInheritable Class CadWorkspace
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
        AddGroup("3D")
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
        ' Dokkimise järjekord: tagumine (viimasena lisatud) dokitakse esimesena.
        Controls.Add(host)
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
            Diagnostics.EventInfo("Joonestus 2D/3D", "CADability aken avatud")
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: akna avamine", ex)
            Return False
        Finally
            Cursor = Cursors.Default
        End Try
    End Function

    Private Sub RunCommand(menuId As String)
        If Not EnsureStarted() Then Return
        Try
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
                If Not cad.CadFrame.Project.Export(dialog.FileName, format) Then Throw New IOException("Eksport ei õnnestunud.")
                UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(dialog.FileName), Path.GetDirectoryName(dialog.FileName))
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus 2D/3D: salvestamine", ex, dialog.FileName)
            Finally
                Cursor = Cursors.Default
            End Try
        End Using
    End Sub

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
            If Not cad.CadFrame.Project.Export(target, "stp") Then Throw New IOException("STEP-i eksport ei õnnestunud.")
            Diagnostics.EventInfo("Joonestus 2D/3D: edasi Painutusse", "kehi 1", target)
            RaiseEvent OpenInBending(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: mudeli saatmine Painutusse", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub
End Class
