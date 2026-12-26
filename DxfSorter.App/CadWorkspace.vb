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
    ''' <summary>Ribal valitud materjal: Painutus arvutab sama materjaliga.</summary>
    Friend ReadOnly Property StockMaterial As String
        Get
            Return sheetMaterial
        End Get
    End Property

    ''' <summary>Lahtilaotuse režiimi detail painutatud tahkisena (STEP-faili tee) või Nothing, kui seda ei saa teha.</summary>
    Friend Property BentStepSource As Func(Of String)

    Private cad As CadControl
    ' 1.28.2: viimati avatud faili nimi (laiendita) – 2D joonis läheb Painutusse sama nimega, nii jääb detaili nimi alles.
    Private openedName As String = ""

    ' 1.27.0: menüüriba ja väikeste nupuribade asemel lint sakkidega (CadRibbon), vasakul struktuur, valikud ja käsu sisestusväljad,
    ' all tume olekuriba – paigutus nagu Jüri 3D CAD-il (24.12.2026). Sama paigutus 2D joonisel ja 3D mudelil.
    Private ReadOnly ribbon As New CadRibbon()
    Private ReadOnly host As New Panel With {.Dock = DockStyle.Fill}
    Private ReadOnly statusLabel As New Label With {.Dock = DockStyle.Bottom, .AutoSize = False, .Height = 28, .TextAlign = ContentAlignment.MiddleLeft,
        .Tag = "workspace-header", .Padding = New Padding(8, 0, 0, 0), .Font = New Font("Segoe UI", 9.5F), .AutoEllipsis = True,
        .Text = "Vali käsk ülevalt või vasakult; väärtused küsib käsk lõuendi paremas ülanurgas. Hiire rullik suumib, keskmine nupp nihutab."}

    Public Sub New()
        Dock = DockStyle.Fill
        BuildRibbon()
        BuildBars()
        Controls.Add(host)
        BuildSheetPanel()
        BuildTubePanel()
        BuildPartBar()
        BuildImportPanel()
        Controls.Add(sideBar)
        Controls.Add(bottomBar)
        Controls.Add(commandPanel)
        Controls.Add(partBar)
        Controls.Add(ribbon)
        FileDrop.Enable(Me, {".step", ".stp", ".dxf", ".dwg", ".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl", ".pdf"}, Sub(names) OpenFile(names(0)))
    End Sub


    ''' <summary>Teeb CADability akna esimesel kasutamisel (alles siis laaditakse tuum).</summary>
    Friend Function EnsureStarted() As Boolean
        If cad IsNot Nothing Then Return True
        Try
            Cursor = Cursors.WaitCursor
            ' Liides inglise keeles (teine keel on saksa); eestikeelne on meie käsuriba.
            CADability.UserInterface.StringTable.LanguageFromGlobalSettings = False
            CADability.UserInterface.StringTable.ActiveLanguage = "english"
            CadEstonian.Apply()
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
            Application.AddMessageFilter(Me)
            AddHandler Disposed, Sub() Application.RemoveMessageFilter(Me)
            Diagnostics.EventInfo("Joonestus 2D/3D", "CADability aken avatud")
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: akna avamine", ex)
            Return False
        Finally
            Cursor = Cursors.Default
        End Try
    End Function


    ' 1.27.2: vaate suuna käsud (pealt, eest, paremalt, isomeetria) kuuluvad CADability vaatele, mitte aknale – akna kaudu saadetuna ei
    ' juhtunud midagi (Jüri 24.12.2026: "iso ei tööta üldse"). Need saadetakse nüüd otse aktiivsele vaatele; muu käsk, mida aken ei
    ' tunnista, proovitakse samuti vaate peal.
    Private Function SendCommand(id As String) As Boolean
        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.UserInterface.ICommandHandler)
        If view IsNot Nothing AndAlso id.StartsWith("MenuId.Projection.", StringComparison.Ordinal) Then
            If view.OnCommand(id) Then Return True
        End If
        If cad.CadFrame.OnCommand(id) Then Return True
        Return view IsNot Nothing AndAlso view.OnCommand(id)
    End Function

    Private Sub RunCommand(menuId As String, Optional aux As Boolean = False)
        If Not EnsureStarted() Then Return
        Try
            ' 1.26.0: abijoone režiim kehtib ainult abijoone nupust käivitatud käsu ajal.
            auxMode = aux
            Dim history = menuId = "Edit.Undo" OrElse menuId = "Edit.Redo", folded = If(history, BodyAlone(), Nothing)
            SendCommand("MenuId." & menuId)
            If history Then
                FollowSheet()
                FollowTube()
                FollowView(folded)
            End If
            cad.CadCanvas.Focus()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: käsk " & menuId, ex)
        End Try
    End Sub

    Private Function HasObjects() As Boolean
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return False
        ' 1.37.0: abijooned (ka teljed nullpunktis) ei ole joonis.
        Dim model = cad.CadFrame.Project.GetActiveModel()
        For index = 0 To model.Count - 1
            If Not IsAuxObject(model(index)) Then Return True
        Next
        Return False
    End Function

    Private Function ConfirmReplace() As Boolean
        If Not HasObjects() Then Return True
        ' Toru ei tule Ctrl+Z-ga tagasi, kui mudel asendatakse (näiteks laotuse avamisel).
        If Tubes().Count > 0 Then Return UiMessage.Show(Me, "Mudelis on toru. See asendatakse ja Ctrl+Z seda tagasi ei too: kui toru on veel vaja, salvesta see enne STEP-ina. Kas jätkan?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
        Return UiMessage.Show(Me, "Praegune mudel asendatakse. Kas jätkan?", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes
    End Function

    Private Sub NewModel()
        If Not EnsureStarted() OrElse Not ConfirmReplace() Then Return
        Try
            cad.CadFrame.Project = CADability.Project.CreateSimpleProject()
            openedName = ""
            drawnThickness = 0
            drawnNeutral = 0
            radiusTyped = False
            ForgetImport()
            statusLabel.Text = "Uus tühi mudel."
            ShowStyle(draftStyle)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: uus mudel", ex)
        End Try
    End Sub

    Private Sub ChooseFile()
        Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Ava mudel või joonis"),
                                                 .Filter = UiMessage.DialogFilter("Mudelid ja joonised (STEP, DXF, DWG, PDF, GEO, IGES, SVG, PLT)|*.step;*.stp;*.dxf;*.dwg;*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl;*.pdf")}
            If dialog.ShowDialog(FindForm()) = DialogResult.OK Then OpenFile(dialog.FileName)
        End Using
    End Sub

    ''' <summary>Viimasel avamisel vastati küsimusele „Kas jätkan?“ ei: mudel jäi alles.</summary>
    Friend Property Declined As Boolean

    ''' <summary>Avab STEP-, DXF-, DWG- või PDF-faili (asendab praeguse mudeli pärast küsimist). Joonis puhastatakse vormistusest;
    ''' asIs = True: avatakse täpselt nii, nagu failis on (Painutusest tulnud laotus).</summary>
    Friend Sub OpenFile(fileName As String, Optional asIs As Boolean = False, Optional material As String = "", Optional replace As Boolean = False)
        Declined = False
        If Not EnsureStarted() Then Return
        If IO.Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then
            OpenPdfPage(fileName, 0)
            Return
        End If
        If Not replace AndAlso Not ConfirmReplace() Then
            Declined = True
            Return
        End If
        ForgetImport()
        ' Eelmise detaili jaoks trükitud raadius ja teade uuele ei kehti.
        radiusTyped = False
        Report("")
        If material <> "" Then ChooseMaterial(material)
        Dim given = fileName
        Try
            Cursor = Cursors.WaitCursor
            ' 1.42.0: TruTopsi GEO ja IGES teisendatakse DXF-iks.
            If DxfSorter.ForeignDrawing.Needs(given) Then
                Dim note As String = Nothing
                fileName = DxfSorter.ForeignDrawing.AsDxf(given, note)
                ForeignNotice.Tell(Me, given, note)
            End If
            Dim kind = Path.GetExtension(fileName).ToLowerInvariant()
            Dim format = If(kind = ".dxf", "dxf", If(kind = ".dwg", "dwg", "stp"))
            ' 1.40.0: ühe paksusega lehtdetail avaneb muudetavana (seinad, avad, laotus); muu STEP tavalise kehana.
            If format = "stp" AndAlso OpenAsTubes(fileName) Then Return
            If format = "stp" AndAlso Not draftStyle Then
                Dim part = TrySheet(fileName)
                Dim unread = False
                Dim wires = If(part Is Nothing, Nothing, WiresBeside(fileName, part, unread))
                If wires IsNot Nothing Then
                    cad.CadFrame.Project = CADability.Project.CreateSimpleProject()
                    openedName = Path.GetFileNameWithoutExtension(fileName)
                    ShowStyle(False)
                    ShowOpenedSheet(part, material)
                    For Each wire In wires
                        DrawingModel.Add(wire)
                    Next
                    statusLabel.Text = DxfSorter.UiText.Translate("Avatud lehtdetailina:") & " " & Path.GetFileName(fileName) &
                        If(unread, ". " & DxfSorter.UiText.Translate("Failis on ka jooni, mida ei saanud lugeda: avanes ainult leht."), "")
                    Diagnostics.EventInfo("Joonestus 2D/3D: fail avatud", "lehtdetail", fileName)
                    Return
                End If
            End If
            If format <> "stp" AndAlso Not asIs AndAlso OpenCleaned(fileName) Then Return
            Dim loaded = CADability.Project.ReadFromFile(fileName, format)
            If loaded Is Nothing Then
                UiMessage.Show(Me, "Faili ei saanud avada: " & Path.GetFileName(fileName), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            ' 1.28.2: fail, millest tuum ei lugenud ühtegi objekti (nt STEP ilma toote ja kuju kirjeteta), jättis ette tühja mudeli ja
            ' olekureale "Avatud: …". Nüüd öeldakse see välja ja praegune mudel jääb alles.
            If loaded.GetActiveModel().Count = 0 Then
                Diagnostics.EventInfo("Joonestus 2D/3D: failist ei loetud ühtegi objekti", format, fileName)
                UiMessage.Show(Me, "Failist ei leitud ühtegi objekti, mida Joonestus oskab näidata: " & Path.GetFileName(fileName), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            cad.CadFrame.Project = loaded
            openedName = Path.GetFileNameWithoutExtension(fileName)
            AbsorbBendNotes()
            Dim stock = If(format = "stp", "", GuessStock(given))
            ' 1.25.0: uus mudel tähendab uut vaadet – 2D joonise taust, teljed ja pealtvaade pannakse uuesti.
            ShowStyle(draftStyle)
            ' 1.28.2: uue mudeli vaade on vaikimisi pealtvaade – 3D mudel avatakse ruumilises vaates (enne jäi STEP pealt vaadatuna lapik).
            If draftStyle Then SendCommand("MenuId.Zoom.Total") Else SeeHome()
            statusLabel.Text = DxfSorter.UiText.Translate("Avatud:") & " " & Path.GetFileName(given) & stock
            Diagnostics.EventInfo("Joonestus 2D/3D: fail avatud", format, given)
        Catch ex As InvalidDataException
            ' Fail on loetav, aga selles ei ole seda, mida Joonestus näitab (nt IGES-is on ainult 3D-pinnad): selgitus, mitte veateade.
            Diagnostics.EventInfo("Joonestus 2D/3D: faili ei avatud", ex.Message, given, "rejected_input")
            UiMessage.Show(Me, Path.GetFileName(given) & Environment.NewLine & Environment.NewLine & ex.Message, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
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
            ' 1.39.0: laseri programm loeb mõõdu jooned samasugusteks joonteks nagu kontuuri.
            Dim measured = If(asStep, 0, cad.CadFrame.Project.GetActiveModel().AllObjects.OfType(Of CADability.GeoObject.Dimension)().Count())
            Dim bare = False
            If measured > 0 Then
                Dim answer = UiMessage.Show(Me, DxfSorter.UiText.Translate("Mõõte joonisel:") & " " & measured.ToString(Globalization.CultureInfo.CurrentCulture) & Environment.NewLine & Environment.NewLine &
                    DxfSorter.UiText.Translate("Kas jätan mõõdud failist välja? Laser võib mõõtjooned kaasa lõigata.") & Environment.NewLine &
                    DxfSorter.UiText.Translate("Jah = ainult lõikejooned (laserile). Ei = koos mõõtudega, need on kihil Dimension."),
                    "Joonestus", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question)
                If answer = DialogResult.Cancel Then Return
                bare = answer = DialogResult.Yes
            End If
            Try
                Cursor = Cursors.WaitCursor
                ' 1.26.0: abijooned on konstrueerimise abi – faili neid ei salvestata (öeldakse teates, mitu jäi välja).
                Dim leftOut = 0
                If asStep Then
                    WriteStep(dialog.FileName, leftOut)
                    Dim lost = LostNote(Sheets().Select(Function(one) one.Body).FirstOrDefault(Function(one) one.Folded.Skipped > 0))
                    If lost <> "" Then UiMessage.Show(Me, lost, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                ElseIf Not draftStyle AndAlso Sheets().Count = 1 AndAlso SceneItems().Count = 1 Then
                    ' 3D lehtdetailist läheb DXF-i lahtilaotus koos paindejoonte kihiga.
                    Dim body = Sheets()(0).Body
                    body.Part.ToDxf(TextHeightFor(body)).Save(dialog.FileName)
                ElseIf Not draftStyle AndAlso Tubes().Count > 0 AndAlso SceneItems().Count = Tubes().Count Then
                    ' Torust läheb DXF-i välispinna laotus 1 : 1; mitme toru korral valitud toru oma.
                    Dim pipe = OneTube()
                    If pipe Is Nothing Then Return
                    Dim spread As New DxfSorter.Bending.TubeSpread(pipe.Tube.Part)
                    spread.ToDxf().Save(dialog.FileName)
                Else
                    leftOut = ExportDrawing(dialog.FileName, bare)
                End If
                UiToast.NotifyFolder(Me, "Salvestatud: " & Path.GetFileName(dialog.FileName) &
                                     If(leftOut > 0, " · " & DxfSorter.UiText.Translate("abijooni faili ei salvestatud:") & " " & leftOut.ToString(Globalization.CultureInfo.CurrentCulture), "") &
                                     If(bare, " · " & DxfSorter.UiText.Translate("mõõdud jäid välja:") & " " & measured.ToString(Globalization.CultureInfo.CurrentCulture), ""),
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
    Friend Function ExportDrawing(target As String, Optional withoutDimensions As Boolean = False) As Integer
        Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "joonestus")
        Directory.CreateDirectory(folder)
        Dim raw = Path.Combine(folder, "eksport.dxf")
        Dim leftOut = 0
        If Not ProjectForExport(leftOut, withoutDimensions).Export(raw, "dxf") Then Throw New IOException("Eksport ei õnnestunud.")
        Dim converted = 0, relayered = 0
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
                ' Mõõt on failis plokk kihil Dimension, aga selle jooned olid kihil 0: laseri programmis lõhutud plokk jääks lõikejoonte sekka.
                For Each measure In document.Entities.Inserts.Where(Function(one) one.Layer IsNot Nothing AndAlso one.Layer.Name = "Dimension").ToList()
                    For Each part In measure.Block.Entities
                        part.Layer = measure.Layer
                    Next
                    relayered += 1
                Next
                If converted + relayered > 0 AndAlso document.Save(target) Then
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
        If Tubes().Count > 0 Then
            UiMessage.Show(Me, "Mudelis on toru. Painutus töötab lehtdetailiga; toru salvesta STEP-ina.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If HasObjects() Then solids = cad.CadFrame.Project.GetActiveModel().AllObjects.OfType(Of CADability.GeoObject.Solid)().Count() + Sheets().Count
        ' 1.28.2: 2D joonis (laotus paindejoonte kihiga või ainult kontuur) läheb Painutusse DXF-ina – Painutus loeb selle nagu iga teise
        ' joonise, paindejooned kihtidel Bend Lines Up / Down jäävad painetena. Kehaga mudel läheb endiselt STEP-ina.
        If solids = 0 AndAlso draftStyle AndAlso HasObjects() Then
            SendDrawingToBending()
            Return
        End If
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
            Dim target = Path.Combine(folder, If(openedName = "", "mudel", openedName) & ".step")
            Dim leftOut = 0
            Dim sheet = Sheets()
            If sheet.Count = 1 AndAlso SceneItems().Count = 1 AndAlso (sheet(0).Body.Folded.Skipped > 0 OrElse OriginOf(sheet(0).Item) IsNot Nothing) Then
                ' STEP-is ei oleks painde alasse ulatuvat ava: Painutusse läheb lahtilaotus, kus see on alles.
                ' 1.44.1: joonisest tehtud detaili alus on joonis. STEP-ist arvutaks Painutus laotuse uuesti ja see tuleks joonisest erinev
                ' (proovis 2694,5 × 992,0 asemel 2695,8 × 993,8 mm).
                target = Path.Combine(folder, If(openedName = "", "mudel", openedName) & ".dxf")
                sheet(0).Body.Part.ToDxf(TextHeightFor(sheet(0).Body), OriginOf(sheet(0).Item) IsNot Nothing).Save(target)
            Else
                WriteStep(target, leftOut)
            End If
            Diagnostics.EventInfo("Joonestus 2D/3D: edasi Painutusse", "kehi 1", target)
            RaiseEvent OpenInBending(target)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D/3D: mudeli saatmine Painutusse", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub
End Class
