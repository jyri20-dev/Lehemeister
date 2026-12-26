Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting
Imports DxfSorter.Import
Imports DxfSorter.Laser

' 1.40.0 (Jüri 25.12.2026: "võiksin saada sisse importida pdf dxf joonist ja seda seal muuta ... ning automaatselt puhastaks ära ka"):
' PDF-, DXF- või DWG-joonis avaneb 2D joonisena juba puhastatult. Alles jäävad kontuur, avad ja paindejooned; raam ja nurgatempel,
' mõõdud, tekstid, teljed, peitjooned ja täited on välja võetud. Midagi ei kao vaikselt: paremal on kirjas, mida ja kui palju välja
' võeti, ja linnuke toob selle liigi joonisele tagasi. PDF-il ei ole suurust, ainult paber: mõõtkava loetakse joonise mõõtudest, seda
' näidatakse ja seda saab muuta või ühe teadaoleva mõõdu järgi paika panna. Puhastus ja mõõtkava muutmine on tavalised sammud (Ctrl+Z).
Partial Friend NotInheritable Class CadWorkspace

    Private Const ImportKey As String = "Lehemeister.Import"
    Private Const ImportViewKey As String = "Lehemeister.Vaade"

    ''' <summary>Avatud joonise algandmed. Paigutus muutub mõõtkava ja vaate valikuga ning käib tagasivõtmisega kaasas.</summary>
    Private NotInheritable Class ImportState
        Public File As String
        Public Scan As SheetScan
        ''' <summary>Väljavõetud objektid liigi kaupa, avamise hetke kohal ja suuruses.</summary>
        Public ReadOnly Removed As New Dictionary(Of SheetRole, List(Of IGeoObject))
        ''' <summary>Avamise hetkest praeguseni: suurendus ja nihe.</summary>
        Public Placement As ModOp = ModOp.Identity
        Public Factor As Double = 1
        ''' <summary>Alles jäetud vaade; -1 = kõik.</summary>
        Public OnlyView As Integer = -1
        ''' <summary>DXF-il ja DWG-l: mõõtude järgi leitud tegur, mida ei rakendata ise.</summary>
        Public Suggested As Double
        Public SuggestedNote As String = ""
        Public Warnings As New List(Of String)
        ''' <summary>Faili ühik ei ole millimeeter: mitu millimeetrit on üks ühik.</summary>
        Public UnitSize As Double = 1
    End Class

    Private imported As ImportState
    Private ReadOnly importPanel As New Panel With {.Dock = DockStyle.Right, .Width = 262, .Visible = False, .AutoScroll = True}
    Private ReadOnly importTitle As New Label With {.AutoSize = False, .Text = "Imporditud joonis"}
    Private ReadOnly importName As New Label With {.AutoSize = False, .AutoEllipsis = True, .UseMnemonic = False}
    Private ReadOnly pageCaption As New Label With {.AutoSize = False, .Text = "Leht", .TextAlign = ContentAlignment.MiddleLeft}
    Private ReadOnly pageBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly factorCaption As New Label With {.AutoSize = False, .Text = "Mõõtkava 1:", .TextAlign = ContentAlignment.MiddleLeft}
    Private ReadOnly factorField As New TextBox With {.TabStop = False}
    Private ReadOnly factorNote As New Label With {.AutoSize = False}
    Private ReadOnly suggestButton As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly factorButton As New Button With {.Text = "Määra teadaoleva mõõdu järgi", .FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly removedTitle As New Label With {.AutoSize = False, .Text = "Välja võeti"}
    Private ReadOnly removedNote As New Label With {.AutoSize = False, .Text = "Linnuke toob joonisele tagasi."}
    Private ReadOnly contourButton As New Button With {.Text = "Loe jooned kontuuriks", .FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly importWarnings As New Label With {.AutoSize = False, .UseMnemonic = False}
    Private ReadOnly viewTitle As New Label With {.AutoSize = False}
    Private ReadOnly flatViewButton As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly oneViewButton As New Button With {.Text = "Jäta alles üks vaade", .FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly importClose As New Button With {.Text = "Sulge paneel", .FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly roleBoxes As New Dictionary(Of SheetRole, CheckBox)
    Private fillingImport As Boolean

    ''' <summary>Avatav joonis on tasapinnaline: aken läheb 2D joonise režiimi.</summary>
    Public Event WantsDraftStyle()

    Private Shared Function RoleName(role As SheetRole) As String
        Select Case role
            Case SheetRole.Sheet : Return "Raam ja nurgatempel"
            Case SheetRole.Measure : Return "Mõõdud ja märgid"
            Case SheetRole.Note : Return "Tekstid"
            Case SheetRole.Axis : Return "Teljejooned"
            Case SheetRole.Hidden : Return "Peitjooned"
            Case SheetRole.Fill : Return "Täited ja logo"
        End Select
        Return ""
    End Function

    ' Tagasi toodud vormistus on oma kihil, mida Painutus, 3D ja kontuuri käsud lõikejoonteks ei loe.
    Private Shared Function RoleLayer(role As SheetRole) As String
        Select Case role
            Case SheetRole.Sheet : Return "Vormistus raam"
            Case SheetRole.Measure : Return "Vormistus mõõdud"
            Case SheetRole.Note : Return "Vormistus tekst"
            Case SheetRole.Axis : Return "Vormistus teljed"
            Case SheetRole.Hidden : Return "Vormistus peitjooned"
        End Select
        Return "Vormistus täited"
    End Function

    Private Sub BuildImportPanel()
        For Each item In New Control() {importTitle, importName, pageCaption, pageBox, factorCaption, factorField, factorNote, suggestButton, factorButton, removedTitle, removedNote, contourButton, importWarnings, viewTitle, flatViewButton, oneViewButton, importClose}
            If Not String.IsNullOrEmpty(item.Text) Then item.Text = DxfSorter.UiText.Translate(item.Text)
            importPanel.Controls.Add(item)
        Next
        For Each role In {SheetRole.Sheet, SheetRole.Measure, SheetRole.Note, SheetRole.Axis, SheetRole.Hidden, SheetRole.Fill}
            Dim now = role
            Dim box As New CheckBox With {.AutoSize = False, .TabStop = False, .UseMnemonic = False}
            roleBoxes(role) = box
            importPanel.Controls.Add(box)
            AddHandler box.CheckedChanged, Sub() If Not fillingImport Then ShowRole(now, box.Checked)
        Next
        AddHandler pageBox.SelectedIndexChanged, Sub() If Not fillingImport AndAlso imported IsNot Nothing Then OpenPdfPage(imported.File, pageBox.SelectedIndex + 1, True)
        AddHandler factorField.KeyDown, Sub(sender, e)
                                            If e.KeyCode <> Keys.Enter AndAlso e.KeyCode <> Keys.Escape Then Return
                                            e.SuppressKeyPress = True
                                            If e.KeyCode = Keys.Enter Then TakeFactor() Else FillImportPanel()
                                            FocusCanvas()
                                        End Sub
        AddHandler factorField.Leave, Sub() TakeFactor()
        AddHandler suggestButton.Click, Sub()
                                            If imported IsNot Nothing AndAlso imported.Suggested > 0 Then Rescale(imported.Suggested / imported.Factor)
                                            FocusCanvas()
                                        End Sub
        AddHandler factorButton.Click, Sub() StartSteps("Määra teadaoleva mõõdu järgi", Function() StepsFactorByMeasure())
        AddHandler oneViewButton.Click, Sub() StartSteps("Jäta alles üks vaade", Function() StepsKeepView())
        AddHandler contourButton.Click, Sub() StartSteps("Loe jooned kontuuriks", Function() StepsToContour())
        AddHandler flatViewButton.Click, Sub()
                                             KeepFlatView()
                                             FocusCanvas()
                                         End Sub
        AddHandler importClose.Click, Sub()
                                          importPanel.Visible = False
                                          FocusCanvas()
                                      End Sub
        AddHandler importPanel.SizeChanged, AddressOf FitPanel
        Controls.Add(importPanel)
    End Sub

    ' ---------- avamine ----------

    ''' <summary>PDF-i leht muudetavaks jooniseks.</summary>
    Private Async Sub OpenPdfPage(fileName As String, page As Integer, Optional samePlace As Boolean = False)
        If Not samePlace AndAlso Not ConfirmReplace() Then Return
        If samePlace AndAlso Not ConfirmReplace() Then
            FillImportPanel()
            Return
        End If
        EndCommands()
        Enabled = False
        Cursor = Cursors.WaitCursor
        statusLabel.Text = DxfSorter.UiText.Translate("Loen joonist:") & " " & IO.Path.GetFileName(fileName)
        Try
            Dim scan = Await Task.Run(Function() PdfSheetReader.Read(fileName, If(page > 0, page, PdfSheetReader.BestPage(fileName))))
            If IsDisposed Then Return
            If scan.Items.Count = 0 OrElse scan.Views.Count = 0 Then
                Enabled = True
                Cursor = Cursors.Default
                Dim kept = imported
                OpenPicturePage(fileName, scan)
                ' Loobumisel jääb lahti eelmine leht: paneel ja olekurida näitavad jälle seda.
                If imported Is kept AndAlso kept IsNot Nothing AndAlso importPanel.Visible Then FillImportPanel()
                If statusLabel.Text.StartsWith(DxfSorter.UiText.Translate("Loen joonist:"), StringComparison.Ordinal) Then statusLabel.Text = ""
                Return
            End If
            If Not draftStyle Then RaiseEvent WantsDraftStyle()
            cad.CadFrame.Project = Project.CreateSimpleProject()
            openedName = IO.Path.GetFileNameWithoutExtension(fileName)
            drawnNeutral = 0
            drawnThickness = If(scan.Thickness > 0 AndAlso scan.Thickness <= 50, scan.Thickness, 0)
            Dim stock = GuessStock(fileName, False)
            ShowStyle(True)
            Dim state As New ImportState With {.File = fileName, .Scan = scan, .Factor = scan.Factor}
            PlaceScan(state)
            imported = state
            cad.CadFrame.Project.Undo.Clear()
            ShowImportPanel()
            SendCommand("MenuId.Zoom.Total")
            statusLabel.Text = DxfSorter.UiText.Translate("Avatud ja puhastatud:") & " " & IO.Path.GetFileName(fileName) & stock
            Diagnostics.EventInfo("Joonestus 2D: PDF imporditud", "leht " & scan.Page.ToString(CultureInfo.InvariantCulture) & "/" & scan.PageCount.ToString(CultureInfo.InvariantCulture) &
                "; mõõtkava 1:" & scan.Factor.ToString("0.###", CultureInfo.InvariantCulture) & " (" & scan.FactorSource.ToString() & "); vaateid " & scan.Views.Count.ToString(CultureInfo.InvariantCulture) & "; " &
                String.Join(", ", scan.Items.GroupBy(Function(one) one.Role).Select(Function(g) g.Key.ToString() & " " & g.Count().ToString(CultureInfo.InvariantCulture))), fileName)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "PDF-i avamine Joonestuses", ex, fileName)
        Finally
            Enabled = True
            Cursor = Cursors.Default
        End Try
    End Sub

    ' Skannitud leht: jooni ei ole, ainult pilt. Olemasolev pildi importaken teeb pildist kontuurid, kui skann on puhas.
    Private Sub OpenPicturePage(fileName As String, scan As SheetScan)
        If Not scan.PictureOnly Then
            UiMessage.Show(Me, "PDF-i sellel lehel ei ole jooni, millest saaks joonise.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If UiMessage.Show(Me, "PDF-i sellel lehel on ainult pilt (skannitud joonis), jooni ei ole." & Environment.NewLine & Environment.NewLine &
                          "Kas proovin pildilt kontuurid üles võtta? Täpsus sõltub skannist, mõõdud tuleb üle kontrollida.", "Joonestus", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Using window As New ImportForm(fileName, firstPage:=scan.Page)
            If window.ShowDialog(FindForm()) = DialogResult.OK AndAlso window.ResultPath IsNot Nothing Then OpenFile(window.ResultPath, True)
        End Using
    End Sub

    Private Sub PlaceScan(state As ImportState)
        Dim scan = state.Scan
        Dim originX = scan.Views.Min(Function(view) view.MinX), originY = scan.Views.Min(Function(view) view.MinY)
        Dim finished = SheetSort.Finish(scan, scan.Items, scan.Factor, originX, originY)
        Dim project = cad.CadFrame.Project
        Dim model = DrawingModel
        For index = 0 To scan.Items.Count - 1
            Dim source = scan.Items(index)
            Dim curve = AsDraft(finished(index))
            If curve Is Nothing OrElse curve.Length < 0.001 Then Continue For
            If source.Role = SheetRole.Bend Then
                Dim fold = MakeShape(curve)
                project.SetDefaults(fold)
                SetBendNote(fold, New BendNote With {.Up = source.Up, .Known = Double.IsFinite(source.Angle), .Angle = If(Double.IsFinite(source.Angle), source.Angle, 0), .Radius = If(Double.IsFinite(source.Radius), source.Radius, 0)})
                fold.UserData(ImportViewKey) = source.View
                model.Add(fold)
                Continue For
            End If
            Dim item = MakeShape(curve)
            project.SetDefaults(item)
            item.UserData(ImportViewKey) = source.View
            If source.Role = SheetRole.Contour Then model.Add(item) Else PutAside(state, item, source.Role)
        Next
        For Each word In scan.Words
            Dim item = CADability.GeoObject.Text.Construct()
            project.SetDefaults(item)
            If String.IsNullOrEmpty(item.Font) Then item.Font = "Arial"
            Dim turn = word.Angle * Math.PI / 180, size = word.Height * scan.Factor
            Dim along As New GeoVector(Math.Cos(turn), Math.Sin(turn), 0), up As New GeoVector(-Math.Sin(turn), Math.Cos(turn), 0)
            item.TextString = word.Value
            item.SetDirections(along, up)
            item.TextSize = size
            item.Location = New GeoPoint((word.X - originX) * scan.Factor - Math.Cos(turn) * word.Width * scan.Factor / 2 + Math.Sin(turn) * size * 0.45,
                                         (word.Y - originY) * scan.Factor - Math.Sin(turn) * word.Width * scan.Factor / 2 - Math.Cos(turn) * size * 0.45, 0)
            item.Alignment = CADability.GeoObject.Text.AlignMode.Baseline
            item.LineAlignment = CADability.GeoObject.Text.LineAlignMode.Left
            item.UserData(ImportViewKey) = word.View
            PutAside(state, item, SheetRole.Note)
        Next
    End Sub

    Private Shared Function AsDraft(curve As LaserCurve) As DraftCurve
        Select Case curve.Kind
            Case LaserCurveKind.Line : Return DraftCurve.Line(New DPoint(curve.X1, curve.Y1), New DPoint(curve.X2, curve.Y2))
            Case LaserCurveKind.Circle : Return DraftCurve.Circle(New DPoint(curve.CX, curve.CY), curve.Radius)
        End Select
        If curve.Radius <= 0 Then Return Nothing
        Return DraftCurve.ArcBetween(New DPoint(curve.CX, curve.CY), New DPoint(curve.X1, curve.Y1), New DPoint(curve.X2, curve.Y2), curve.Ccw)
    End Function

    ' Väljavõetud objekt jääb ootele, halli värviga ja oma kihil.
    Private Sub PutAside(state As ImportState, item As IGeoObject, role As SheetRole)
        Dim list As List(Of IGeoObject) = Nothing
        If Not state.Removed.TryGetValue(role, list) Then
            list = New List(Of IGeoObject)
            state.Removed(role) = list
        End If
        item.UserData(ImportKey) = role.ToString()
        Dim project = cad.CadFrame.Project
        item.Layer = project.LayerList.CreateOrFind(RoleLayer(role))
        Dim colours = TryCast(item, CADability.Attribute.IColorDef)
        If colours IsNot Nothing Then colours.ColorDef = project.ColorList.CreateOrFind("Vormistus", Color.FromArgb(128, 134, 142))
        list.Add(item)
    End Sub

    ''' <summary>DXF või DWG: algne joonis avatakse, vormistus võetakse ühe sammuga välja. Kaks kihti: puhastaja (kihireeglid, mõõdud, tekstid,
    ''' vormistuse plokid) ja sama kuju järgi eristamine, mis PDF-il (raam, nurgatempel, lõike nooled, teljed). False: joonisel ei olnud
    ''' midagi puhastada või faili ei saanud lugeda – siis jääb tavaline avamine.</summary>
    Private Function OpenCleaned(fileName As String) As Boolean
        Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "Lehemeister", "joonestus")
        IO.Directory.CreateDirectory(folder)
        Dim wholeFile = IO.Path.Combine(folder, "algne.dxf"), cleanFile = IO.Path.Combine(folder, "puhas.dxf")
        For Each leftover In {wholeFile, cleanFile}
            IO.File.Delete(leftover)
        Next
        Dim state As New ImportState With {.File = fileName}
        Dim whole As Project = Nothing, clean As Project = Nothing
        Dim scene As DxfSorter.DrawingScene = Nothing
        Try
            Dim plan = DxfSorter.DrawingCleaner.Analyze(fileName, New DxfSorter.CleaningOptions With {.RemoveRuleLayers = True, .RemoveHatches = True, .RemoveZeroLengthLines = True})
            Dim missing As String = Nothing
            Dim original = DxfSorter.DrawingCleaner.AnalyzeForViewing(fileName, missing)
            original.Export(wholeFile)
            whole = Project.ReadFromFile(wholeFile, "dxf")
            If plan.KeptCount > 0 Then
                plan.Export(cleanFile)
                clean = Project.ReadFromFile(cleanFile, "dxf")
            End If
            scene = original.Scene()
            state.Warnings.AddRange(plan.Warnings)
            If missing IsNot Nothing Then state.Warnings.Add(missing)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            ' Mida puhastaja ei loe, selle loeb Joonestuse enda lugeja; vormistus eristatakse siis ainult kuju järgi.
            Diagnostics.EventInfo("Joonestus 2D: puhastaja ei saanud joonist lugeda", ex.Message, fileName)
            state.Warnings.Add("Puhastaja ei saanud seda faili lugeda: vormistus on eristatud ainult kuju järgi. Võrdle algse joonisega.")
            whole = Nothing
            clean = Nothing
        End Try
        If whole Is Nothing Then whole = Project.ReadFromFile(fileName, If(IO.Path.GetExtension(fileName).Equals(".dwg", StringComparison.OrdinalIgnoreCase), "dwg", "dxf"))
        If whole Is Nothing OrElse whole.GetActiveModel().Count = 0 Then Return False
        If Not draftStyle Then RaiseEvent WantsDraftStyle()
        cad.CadFrame.Project = whole
        openedName = IO.Path.GetFileNameWithoutExtension(fileName)
        AbsorbBendNotes()
        Dim stock = GuessStock(fileName)
        Dim model = DrawingModel
        Dim items = Enumerable.Range(0, model.Count).Select(Function(index) model(index)).Where(Function(item) Not IsAuxObject(item)).ToList()
        Dim roles As New Dictionary(Of IGeoObject, SheetRole)
        Dim fresh As New List(Of IGeoObject)
        If clean IsNot Nothing AndAlso clean.GetActiveModel().Count > 0 Then CompareCleaned(items, clean.GetActiveModel(), roles, fresh)
        ' Plokid lahti: ploki sees olevat kontuuri ei saaks muuta ega trimmida, ja nurgatempel on sageli kontuuriga samas plokis.
        Dim broken As New List(Of IGeoObject)
        Dim parts As New List(Of IGeoObject)
        ' Mõõt ja viitejoon tulevad CADability lugejast plokina (mõõt nii, nagu CAD selle joonistas).
        For Each item In items.Concat(fresh).Where(Function(one) Not roles.ContainsKey(one) AndAlso IsMeasureBlock(one)).ToList()
            roles(item) = SheetRole.Measure
        Next
        ' Oma varem salvestatud joonise vormistus on oma kihtidel: see ei ole kontuur ka siis, kui kuju järgi võiks olla.
        For Each item In items.Concat(fresh).ToList()
            ' Failis on täpitähed koodina (m\U+00F5\U+00F5dud).
            Dim layer = System.Text.RegularExpressions.Regex.Replace(If(item.Layer?.Name, ""), "\\[Uu]\+([0-9A-Fa-f]{4})", Function(hit) ChrW(Convert.ToInt32(hit.Groups(1).Value, 16)))
            If Not layer.StartsWith("Vormistus ", StringComparison.OrdinalIgnoreCase) Then Continue For
            For Each role In {SheetRole.Sheet, SheetRole.Measure, SheetRole.Note, SheetRole.Axis, SheetRole.Hidden, SheetRole.Fill}
                If layer.Equals(RoleLayer(role), StringComparison.OrdinalIgnoreCase) Then roles(item) = role
            Next
        Next
        fresh.RemoveAll(Function(item) roles.ContainsKey(item))
        ' Mis puhastaja juba välja võttis, aitab raami ja nurgatemplit ära tunda (raami jooned ja kiri võivad olla juba väljas).
        Dim settled As New List(Of (Item As IGeoObject, Role As SheetRole, Part As Boolean))
        For Each pair In roles
            Dim block = TryCast(pair.Key, Block)
            Dim inside As New List(Of IGeoObject)
            If block Is Nothing Then inside.Add(pair.Key) Else AddBroken(block, inside, 0)
            For Each piece In inside
                settled.Add((piece, pair.Value, block IsNot Nothing))
            Next
        Next
        For Each item In items.Where(Function(one) Not roles.ContainsKey(one)).Concat(fresh)
            Dim block = TryCast(item, Block)
            If block Is Nothing Then
                parts.Add(item)
            Else
                If Not fresh.Contains(item) Then broken.Add(item)
                AddBroken(block, parts, 0)
            End If
        Next
        Dim known As New HashSet(Of IGeoObject)(items)
        Dim sheetBends As New List(Of (Item As IGeoObject, Curve As DraftCurve))
        SortByShape(parts, settled, roles, sheetBends)
        Dim gone = parts.Where(Function(item) roles.ContainsKey(item)).Concat(items.Where(Function(item) roles.ContainsKey(item) AndAlso Not parts.Contains(item))).ToList()
        If gone.Count = 0 AndAlso broken.Count = 0 Then
            ' Puhas detail: tavaline avamine, paneeli ei ole vaja.
            Return False
        End If
        If parts.All(Function(item) roles.ContainsKey(item)) Then
            Diagnostics.EventInfo("Joonestus 2D: puhastamisel ei jääks midagi alles", "objekte " & items.Count.ToString(CultureInfo.InvariantCulture), fileName)
            Return False
        End If
        If scene IsNot Nothing AndAlso state.Suggested = 0 Then
            Try
                Dim guess = DxfSorter.AutoDimensions.GuessScale(scene)
                If guess.Confirmed AndAlso Math.Abs(guess.Factor - 1) > 0.01 Then
                    state.Suggested = guess.Factor
                    state.SuggestedNote = guess.Note
                End If
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Joonestus 2D: mõõtkava ei saanud mõõtudest lugeda", ex.Message, fileName)
            End Try
        End If
        state.UnitSize = UnitOf(If(IO.File.Exists(wholeFile), wholeFile, fileName))
        If state.Suggested = 0 AndAlso Math.Abs(state.UnitSize - 1) > 0.0001 Then
            state.Suggested = state.UnitSize
            state.SuggestedNote = ""
        End If
        ' Ootele jäävad koopiad: Ctrl+Z toob algsed objektid tagasi ja neid ei tohi samal ajal muuta.
        For Each item In gone
            PutAside(state, item.Clone(), roles(item))
            If known.Contains(item) Then item.UserData(ImportKey) = roles(item).ToString()
        Next
        cad.CadFrame.Project.Undo.Clear()
        Dim bends = New HashSet(Of IGeoObject)(sheetBends.Select(Function(one) one.Item))
        AsOneStep(Sub()
                      For Each item In items.Where(Function(one) roles.ContainsKey(one) OrElse bends.Contains(one)).Concat(broken).ToList()
                          model.Remove(item)
                      Next
                      For Each item In parts.Where(Function(one) Not known.Contains(one) AndAlso Not roles.ContainsKey(one) AndAlso Not bends.Contains(one))
                          model.Add(item)
                      Next
                      For Each fold In sheetBends
                          PlaceBend(fold.Curve, New BendNote With {.Up = True})
                      Next
                  End Sub)
        imported = state
        ShowStyle(True)
        ShowImportPanel()
        SendCommand("MenuId.Zoom.Total")
        statusLabel.Text = DxfSorter.UiText.Translate("Avatud ja puhastatud:") & " " & IO.Path.GetFileName(fileName) & stock
        Diagnostics.EventInfo("Joonestus 2D: joonis imporditud ja puhastatud", "objekte " & items.Count.ToString(CultureInfo.InvariantCulture) & ", välja võetud " &
                              gone.Count.ToString(CultureInfo.InvariantCulture) & " (" & String.Join(", ", gone.GroupBy(Function(item) roles(item)).Select(Function(g) g.Key.ToString() & " " & g.Count().ToString(CultureInfo.InvariantCulture))) & ")" &
                              Environment.NewLine & String.Join(Environment.NewLine, state.Warnings), fileName)
        Return True
    End Function

    ' DXF-i päise ühik ($INSUNITS): toll, jalg, sentimeeter või meeter millimeetrites; 1 = millimeeter või märkimata.
    Private Shared Function UnitOf(fileName As String) As Double
        If Not IO.Path.GetExtension(fileName).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then Return 1
        Try
            Dim found = False
            For Each line In IO.File.ReadLines(fileName).Take(4000)
                Dim text = line.Trim()
                If text = "$INSUNITS" Then
                    found = True
                ElseIf found AndAlso text <> "70" Then
                    Select Case text
                        Case "1" : Return 25.4
                        Case "2" : Return 304.8
                        Case "5" : Return 10
                        Case "6" : Return 1000
                    End Select
                    Return 1
                End If
            Next
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        Return 1
    End Function

    ' Mis puhastatud failis puudub, on vormistus; mis seal on uut (Tekla plokk lahti võetud), tuleb juurde.
    Private Shared Sub CompareCleaned(items As List(Of IGeoObject), target As Model, roles As Dictionary(Of IGeoObject, SheetRole), fresh As List(Of IGeoObject))
        Dim left As New Dictionary(Of String, List(Of IGeoObject))(StringComparer.Ordinal)
        For index = 0 To target.Count - 1
            Dim key = ShapeKey(target(index))
            Dim same As List(Of IGeoObject) = Nothing
            If Not left.TryGetValue(key, same) Then
                same = New List(Of IGeoObject)
                left(key) = same
            End If
            same.Add(target(index))
        Next
        For Each item In items
            Dim same As List(Of IGeoObject) = Nothing
            If left.TryGetValue(ShapeKey(item), same) AndAlso same.Count > 0 Then
                same.RemoveAt(same.Count - 1)
            ElseIf Not IsBendLine(item) Then
                roles(item) = RoleOfItem(item)
            End If
        Next
        ' Paindejoone kiht ja nurk on siin juba üle võetud (AbsorbBendNotes): kihi nimi ei klapi enam, aga joon on sama ega tohi teist korda tulla.
        Dim bends = New HashSet(Of String)(items.Where(AddressOf IsBendLine).Select(AddressOf PlaceOnly), StringComparer.Ordinal)
        For Each same In left.Values
            same.RemoveAll(Function(item) TypeOf item Is Line AndAlso bends.Contains(PlaceOnly(item)))
            fresh.AddRange(same.Select(Function(item) item.Clone()))
        Next
    End Sub

    Private Shared Function IsMeasureBlock(item As IGeoObject) As Boolean
        Dim block = TryCast(item, Block)
        Return block IsNot Nothing AndAlso (block.UserData.GetData("CADability.DxfDimension") IsNot Nothing OrElse If(block.Name, "").StartsWith("Leader:", StringComparison.Ordinal))
    End Function

    Private Shared Sub AddBroken(block As Block, parts As List(Of IGeoObject), depth As Integer)
        For index = 0 To block.Count - 1
            Dim inner = TryCast(block.Child(index), Block)
            If inner IsNot Nothing AndAlso depth < 6 Then AddBroken(inner, parts, depth + 1) Else parts.Add(block.Child(index).Clone())
        Next
    End Sub

    ' Kuju järgi (raam, nurgatempel, mõõdud joontena, nooled, teljed): sama eristus mis PDF-i lehel.
    Private Sub SortByShape(parts As List(Of IGeoObject), settled As List(Of (Item As IGeoObject, Role As SheetRole, Part As Boolean)), roles As Dictionary(Of IGeoObject, SheetRole), sheetBends As List(Of (Item As IGeoObject, Curve As DraftCurve)))
        Dim drawn As New List(Of (Item As IGeoObject, Curve As DraftCurve, Known As SheetRole?, Part As Boolean))
        Dim words As New List(Of CADability.GeoObject.Text)
        Dim shapes As New List(Of IGeoObject)
        For Each item In parts
            If IsBendLine(item) Then Continue For
            Dim label = TryCast(item, CADability.GeoObject.Text)
            If label IsNot Nothing Then words.Add(label)
            If label IsNot Nothing OrElse TypeOf item Is Dimension OrElse TypeOf item Is Hatch Then
                roles(item) = RoleOfItem(item)
                Continue For
            End If
            If TryCast(item, ICurve) Is Nothing Then shapes.Add(item)
            For Each found In RawPieces(item)
                If found.Curve IsNot Nothing Then drawn.Add((item, found.Curve, Nothing, False))
            Next
        Next
        For Each one In settled
            Dim label = TryCast(one.Item, CADability.GeoObject.Text)
            If label IsNot Nothing Then words.Add(label)
            If label IsNot Nothing OrElse TypeOf one.Item Is Dimension OrElse TypeOf one.Item Is Hatch Then Continue For
            For Each found In RawPieces(one.Item)
                If found.Curve IsNot Nothing Then drawn.Add((one.Item, found.Curve, one.Role, one.Part))
            Next
        Next
        If drawn.Count = 0 OrElse drawn.Count > 60000 Then Return
        Dim raw = drawn.Select(Function(one) AsLaser(one.Curve)).ToList()
        Dim page = SheetSort.PageOf(raw)
        Dim factor = SheetSort.PaperFactor(page.Width, page.Height, words.Select(Function(label) label.TextSize))
        Dim scan As New SheetScan With {.Width = page.Width / factor, .Height = page.Height / factor}
        For index = 0 To raw.Count - 1
            Dim c = raw(index)
            Dim source = drawn(index).Item
            Dim pattern = TryCast(source, CADability.Attribute.ILinePattern)?.LinePattern?.Pattern
            Dim colour = TryCast(source, CADability.Attribute.IColorDef)?.ColorDef
            Dim width = TryCast(source, CADability.Attribute.ILineWidth)?.LineWidth
            scan.Items.Add(New SheetItem With {
                .Curve = New LaserCurve With {.Kind = c.Kind, .X1 = (c.X1 - page.MinX) / factor, .Y1 = (c.Y1 - page.MinY) / factor, .X2 = (c.X2 - page.MinX) / factor, .Y2 = (c.Y2 - page.MinY) / factor,
                    .CX = (c.CX - page.MinX) / factor, .CY = (c.CY - page.MinY) / factor, .Radius = c.Radius / factor, .Ccw = c.Ccw},
                .Colour = If(colour Is Nothing, 0, colour.Color.ToArgb() And &HFFFFFF), .Weight = If(width Is Nothing, 0, Math.Min(5, width.Width)), .Group = index,
                .Layer = If(source.Layer?.Name, ""), .Settled = drawn(index).Known.HasValue, .InBlock = drawn(index).Part, .Role = If(drawn(index).Known, SheetRole.Contour),
                .Dashed = pattern IsNot Nothing AndAlso pattern.Length > 0, .DashDot = pattern IsNot Nothing AndAlso pattern.Length >= 4 AndAlso pattern.Max() > 2 * pattern.Min()})
        Next
        ' Täidetud nool noolena: selle järgi leitakse mõõt- ja viitejooned, mis on joonisel lihtsate joontena.
        For index = 0 To shapes.Count - 1
            Dim b = shapes(index).GetBoundingBox()
            If TypeOf shapes(index) Is CADability.GeoObject.Point Then Continue For
            Dim x1 = (b.Xmin - page.MinX) / factor, y1 = (b.Ymin - page.MinY) / factor, x2 = (b.Xmax - page.MinX) / factor, y2 = (b.Ymax - page.MinY) / factor
            If Math.Max(x2 - x1, y2 - y1) > 6 Then Continue For
            scan.Items.Add(New SheetItem With {.Curve = New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = x1, .Y1 = y1, .X2 = x2, .Y2 = y2}, .Filled = True, .Settled = True, .Role = SheetRole.Measure, .Group = -1 - index})
        Next
        For Each label In words
            Dim box = label.GetBoundingBox()
            scan.Words.Add(New SheetWord With {.Value = label.TextString, .X = ((box.Xmin + box.Xmax) / 2 - page.MinX) / factor, .Y = ((box.Ymin + box.Ymax) / 2 - page.MinY) / factor, .Height = label.TextSize / factor,
                .Width = Math.Max(box.Xmax - box.Xmin, box.Ymax - box.Ymin) / factor, .Angle = Math.Atan2(label.LineDirection.y, label.LineDirection.x) * 180 / Math.PI})
        Next
        Dim owners = scan.Items.Take(drawn.Count).Select(Function(one, index) (Sheet:=one, Source:=drawn(index))).ToList()
        SheetSort.Classify(scan)
        ' Objekt (murdjoon) läheb välja ainult siis, kui kõik tema osad on vormistus.
        For Each group In owners.Where(Function(one) Not one.Sheet.InBlock).GroupBy(Function(one) one.Source.Item)
            Dim kinds = group.Select(Function(one) one.Sheet.Role).ToList()
            If group.First().Source.Known.HasValue Then
                ' Külgvaade, mille puhastaja välja võttis, jääb joonisele.
                If kinds.All(Function(role) role = SheetRole.Contour) Then roles.Remove(group.Key)
                Continue For
            End If
            If kinds.Count = 1 AndAlso kinds(0) = SheetRole.Bend Then
                sheetBends.Add((group.Key, group.First().Source.Curve))
            ElseIf kinds.All(Function(role) role <> SheetRole.Contour AndAlso role <> SheetRole.Bend) Then
                roles(group.Key) = kinds.GroupBy(Function(role) role).OrderByDescending(Function(g) g.Count()).First().Key
            End If
        Next
        ' Täidetud kujund ei ole lõikejoon: väike on nool, suur logo või viirutus. Punkt jääb alles ainult vaate sees (märkimise punkt).
        For Each item In shapes.Where(Function(one) Not roles.ContainsKey(one))
            Dim box = item.GetBoundingBox()
            If TypeOf item Is CADability.GeoObject.Point Then
                Dim x = (box.Xmin - page.MinX) / factor, y = (box.Ymin - page.MinY) / factor
                If Not scan.Views.Any(Function(view) view.Holds(x, y, 0.5)) Then roles(item) = SheetRole.Measure
            Else
                roles(item) = If(Math.Max(box.Xmax - box.Xmin, box.Ymax - box.Ymin) <= 20 * factor, SheetRole.Measure, SheetRole.Fill)
            End If
        Next
    End Sub

    Private Shared Function AsLaser(c As DraftCurve) As LaserCurve
        If Not c.IsArc Then Return New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = c.A.X, .Y1 = c.A.Y, .X2 = c.B.X, .Y2 = c.B.Y}
        If c.IsCircle Then Return New LaserCurve With {.Kind = LaserCurveKind.Circle, .CX = c.Center.X, .CY = c.Center.Y, .Radius = c.Radius, .X1 = c.Center.X + c.Radius, .Y1 = c.Center.Y, .X2 = c.Center.X + c.Radius, .Y2 = c.Center.Y}
        Return New LaserCurve With {.Kind = LaserCurveKind.Arc, .X1 = c.A.X, .Y1 = c.A.Y, .X2 = c.B.X, .Y2 = c.B.Y, .CX = c.Center.X, .CY = c.Center.Y, .Radius = c.Radius, .Ccw = c.Sweep > 0}
    End Function

    Private Shared Function ShapeKey(item As IGeoObject) As String
        Dim box = item.GetBoundingBox()
        Dim round = Function(value As Double) Math.Round(value, 2).ToString("0.00", CultureInfo.InvariantCulture)
        Return item.GetType().Name & "|" & If(item.Layer?.Name, "") & "|" & round(box.Xmin) & "|" & round(box.Ymin) & "|" & round(box.Xmax) & "|" & round(box.Ymax)
    End Function

    Private Shared Function PlaceOnly(item As IGeoObject) As String
        Dim box = item.GetBoundingBox()
        Dim round = Function(value As Double) Math.Round(value, 2).ToString("0.00", CultureInfo.InvariantCulture)
        Return round(box.Xmin) & "|" & round(box.Ymin) & "|" & round(box.Xmax) & "|" & round(box.Ymax)
    End Function

    Private Shared Function RoleOfItem(item As IGeoObject) As SheetRole
        If TypeOf item Is Dimension Then Return SheetRole.Measure
        If TypeOf item Is CADability.GeoObject.Text Then Return SheetRole.Note
        If TypeOf item Is Hatch Then Return SheetRole.Fill
        Dim role = If(DxfSorter.LayerRules.RoleOf(If(item.Layer?.Name, "")), "")
        If role.StartsWith("mõõ", StringComparison.OrdinalIgnoreCase) OrElse role = "vaate märge" Then Return SheetRole.Measure
        If role = "tekst" Then Return SheetRole.Note
        If role = "keskjoon" Then Return SheetRole.Axis
        If role = "varjatud" Then Return SheetRole.Hidden
        If role = "viirutus" Then Return SheetRole.Fill
        Dim pattern = If(TryCast(item, CADability.Attribute.ILinePattern)?.LinePattern?.Name, "")
        If pattern.Contains("cent", StringComparison.OrdinalIgnoreCase) Then Return SheetRole.Axis
        If pattern.Contains("hidden", StringComparison.OrdinalIgnoreCase) Then Return SheetRole.Hidden
        Return SheetRole.Sheet
    End Function

    ' ---------- väljavõetud liigid ----------

    Private Shared Function ImportRole(item As IGeoObject) As String
        Return TryCast(item.UserData.GetData(ImportKey), String)
    End Function

    Private Sub ShowRole(role As SheetRole, shown As Boolean)
        If imported Is Nothing OrElse Not imported.Removed.ContainsKey(role) Then Return
        EndCommands()
        Dim name = role.ToString()
        AsOneStep(Sub()
                      Dim model = DrawingModel
                      For Each item In SceneItems().Where(Function(one) ImportRole(one) = name).ToList()
                          model.Remove(item)
                      Next
                      If Not shown Then Return
                      ' Mille joonestaja luges kontuuriks, on juba joonisel.
                      Dim taken As New HashSet(Of String)(SceneItems().Where(Function(one) ImportRole(one) Is Nothing).Select(AddressOf PlaceKey))
                      For Each item In imported.Removed(role)
                          Dim view = item.UserData.GetData(ImportViewKey)
                          If imported.OnlyView >= 0 AndAlso TypeOf view Is Integer AndAlso CInt(view) <> imported.OnlyView AndAlso role <> SheetRole.Sheet Then Continue For
                          Dim copy = item.Clone()
                          copy.Modify(imported.Placement)
                          If Not taken.Contains(PlaceKey(copy)) Then model.Add(copy)
                      Next
                  End Sub)
        FillImportPanel()
        FocusCanvas()
    End Sub

    Private Shared Function PlaceKey(item As IGeoObject) As String
        Dim box = item.GetBoundingBox()
        Dim round = Function(value As Double) Math.Round(value, 3).ToString("0.000", CultureInfo.InvariantCulture)
        Return round(box.Xmin) & "|" & round(box.Ymin) & "|" & round(box.Xmax) & "|" & round(box.Ymax)
    End Function

    ''' <summary>Tagasi toodud joon on ikka vormistus (oma kihil, Painutus ja laser seda ei loe). Kui programm eksis ja joon on detaili
    ''' osa, teeb see käsk sellest tavalise lõikejoone.</summary>
    Private Iterator Function StepsToContour() As IEnumerable(Of CadStep)
        Do
            Dim pick = AskSet("Klõpsa jooni, mis kuuluvad detaili, või tõmba raam kahe klõpsuga: need loetakse kontuuriks.", Function(found) ImportRole(found.Item) IsNot Nothing)
            Yield pick
            Dim chosen = pick.Hits.Select(Function(hit) hit.Item).Distinct().ToList()
            AsOneStep(Sub()
                          For Each item In chosen
                              Dim copy = item.Clone()
                              copy.UserData.RemoveUserData(ImportKey)
                              copy.Layer = Nothing
                              cad.CadFrame.Project.SetDefaults(copy)
                              DrawingModel.Remove(item)
                              DrawingModel.Add(copy)
                          Next
                      End Sub)
            FillImportPanel()
            Report(DxfSorter.UiText.Translate("Kontuuriks loeti jooni:") & " " & chosen.Count.ToString(CultureInfo.CurrentCulture))
        Loop
    End Function

    ' ---------- mõõtkava ja vaade ----------

    ' Suurus ja nihe kogu joonisele ühe sammuga; paneeli arvud käivad tagasivõtmisega kaasas.
    Private Sub MoveImport(change As ModOp, factor As Double, onlyView As Integer, Optional alsoRemove As IEnumerable(Of IGeoObject) = Nothing)
        Dim state = imported
        AsOneStep(Sub()
                      Dim model = DrawingModel
                      If alsoRemove IsNot Nothing Then
                          For Each item In alsoRemove
                              model.Remove(item)
                          Next
                      End If
                      For Each item In SceneItems()
                          item.Modify(change)
                      Next
                      SetImport(state, change * state.Placement, factor, onlyView)
                  End Sub)
    End Sub

    Private Sub SetImport(state As ImportState, placement As ModOp, factor As Double, onlyView As Integer)
        Dim oldPlacement = state.Placement, oldFactor = state.Factor, oldView = state.OnlyView
        state.Placement = placement
        state.Factor = factor
        state.OnlyView = onlyView
        cad.CadFrame.Project.Undo.AddUndoStep(New ReversibleChange(Function()
                                                                       SetImport(state, oldPlacement, oldFactor, oldView)
                                                                       Return True
                                                                   End Function))
    End Sub

    Private Sub Rescale(ratio As Double)
        If imported Is Nothing OrElse Not (ratio > 0) OrElse Math.Abs(ratio - 1) < 0.0000001 Then Return
        EndCommands()
        MoveImport(ModOp.Scale(GeoPoint.Origin, ratio), imported.Factor * ratio, imported.OnlyView)
        FillImportPanel()
        SendCommand("MenuId.Zoom.Total")
    End Sub

    Private Sub TakeFactor()
        If fillingImport OrElse imported Is Nothing OrElse Not factorField.Modified Then Return
        Dim value = 0.0
        If ReadNumber(factorField.Text.Trim().Replace("1:", ""), value) AndAlso value >= 0.001 AndAlso value <= 1000 Then
            Rescale(value / imported.Factor)
        Else
            Say("Mõõtkava peab olema arv, näiteks 20 (joonis on 1:20) või 0,5 (joonis on 2:1).")
        End If
        FillImportPanel()
    End Sub

    ''' <summary>Mõõtkava ühe teadaoleva mõõdu järgi: kaks punkti joonisel ja nende õige vahe.</summary>
    Private Iterator Function StepsFactorByMeasure() As IEnumerable(Of CadStep)
        Dim first = AskSpot("Klõpsa punkti, millest teadaolev mõõt algab.")
        Yield first
        Dim a = first.Spot
        Dim second = AskSpot("Klõpsa punkti, kus see mõõt lõpeb.", a, Function(p) Ghosts(DraftCurve.Line(a, p)))
        Yield second
        Dim measured = a.DistanceTo(second.Spot)
        If measured < 0.0001 Then
            Say("Punktid on samas kohas.")
            Return
        End If
        Dim wanted = AskValue("Praegu on see vahe " & Mm(measured) & ". Sisesta õige mõõt.")
        wanted.Prompt = DxfSorter.UiText.Translate("Praegu on see vahe") & " " & Mm(measured) & ". " & DxfSorter.UiText.Translate("Sisesta õige mõõt.")
        wanted.Chosen = New List(Of DraftCurve) From {DraftCurve.Line(a, second.Spot)}
        Yield wanted
        If wanted.Number > 0 Then
            Dim ratio = wanted.Number / measured
            BeginInvoke(New System.Action(Sub() Rescale(ratio)))
        Else
            Say("Mõõt peab olema nullist suurem.")
        End If
    End Function

    ''' <summary>Joonise vaated praeguste joonte järgi (kasutaja võib olla midagi juba muutnud).</summary>
    Private Function ViewGroups() As List(Of List(Of IGeoObject))
        Dim items = SceneItems().Where(Function(one) ImportRole(one) Is Nothing).ToList()
        Dim curves As New List(Of LaserCurve)
        Dim owners As New List(Of Integer)
        For index = 0 To items.Count - 1
            For Each found In PiecesOf(items(index))
                If found.Curve Is Nothing Then Continue For
                Dim c = found.Curve
                curves.Add(AsLaser(c))
                owners.Add(index)
            Next
        Next
        If curves.Count = 0 Then Return New List(Of List(Of IGeoObject))
        Dim factor = If(imported Is Nothing, 1, imported.Factor)
        Return SheetSort.Cluster(curves, factor).Select(Function(group) group.Select(Function(index) items(owners(index))).Distinct().ToList()).ToList()
    End Function

    Private Shared Function BoxOf(items As IEnumerable(Of IGeoObject)) As RectangleF
        Dim x1 = Double.MaxValue, y1 = Double.MaxValue, x2 = Double.MinValue, y2 = Double.MinValue
        For Each item In items
            Dim box = item.GetBoundingBox()
            x1 = Math.Min(x1, box.Xmin) : y1 = Math.Min(y1, box.Ymin) : x2 = Math.Max(x2, box.Xmax) : y2 = Math.Max(y2, box.Ymax)
        Next
        Return RectangleF.FromLTRB(CSng(x1), CSng(y1), CSng(x2), CSng(y2))
    End Function

    Private Iterator Function StepsKeepView() As IEnumerable(Of CadStep)
        Dim groups = ViewGroups()
        Dim boxes = groups.Select(Function(group) BoxOf(group)).ToList()
        If groups.Count < 2 Then
            Say("Joonisel on ainult üks vaade.")
            Return
        End If
        Dim over = Function(p As DPoint) As Integer
                       Dim best = -1
                       For index = 0 To boxes.Count - 1
                           If boxes(index).Contains(CSng(p.X), CSng(p.Y)) AndAlso (best < 0 OrElse boxes(index).Width * boxes(index).Height < boxes(best).Width * boxes(best).Height) Then best = index
                       Next
                       Return best
                   End Function
        Do
            Dim place = AskSpot("Klõpsa vaatel, mis jääb alles. Teised kustutatakse (Ctrl+Z toob tagasi).", Nothing,
                                Function(p)
                                    Dim index = over(p)
                                    If index < 0 Then Return NoCurves
                                    Dim b = boxes(index)
                                    Return Ghosts(DraftCurve.Line(New DPoint(b.Left, b.Top), New DPoint(b.Right, b.Top)), DraftCurve.Line(New DPoint(b.Right, b.Top), New DPoint(b.Right, b.Bottom)),
                                                  DraftCurve.Line(New DPoint(b.Right, b.Bottom), New DPoint(b.Left, b.Bottom)), DraftCurve.Line(New DPoint(b.Left, b.Bottom), New DPoint(b.Left, b.Top)))
                                End Function)
            place.FreeSpot = True
            Yield place
            Dim chosen = over(place.Spot)
            If chosen < 0 Then
                Say("Siin ei ole vaadet.")
                Continue Do
            End If
            Dim kept = groups(chosen)
            BeginInvoke(New System.Action(Sub() KeepOnly(kept)))
            Return
        Loop
    End Function

    Private Sub KeepFlatView()
        Dim best = ViewGroups().OrderByDescending(Function(group) group.Where(AddressOf IsBendLine).Count()).FirstOrDefault()
        If best IsNot Nothing AndAlso best.Any(AddressOf IsBendLine) Then KeepOnly(best)
    End Sub

    ' Üks vaade jääb alles ja tuleb nurgaga nullpunkti; vaate oma mõõtkava (nt detail 1:5 lehel 1:20) rakendub kohe.
    Private Sub KeepOnly(kept As List(Of IGeoObject))
        If imported Is Nothing Then Return
        EndCommands()
        Dim stay As New HashSet(Of IGeoObject)(kept)
        Dim box = BoxOf(kept)
        Dim views = kept.Select(Function(item) item.UserData.GetData(ImportViewKey)).OfType(Of Integer)().Where(Function(view) view >= 0).ToList()
        Dim number = If(views.Count = 0, -1, views.GroupBy(Function(view) view).OrderByDescending(Function(g) g.Count()).First().Key)
        Dim factor = imported.Factor
        If number >= 0 AndAlso imported.Scan IsNot Nothing AndAlso Math.Abs(imported.Factor / imported.Scan.Factor - 1) < 0.000001 Then factor = imported.Scan.Views(number).Factor
        Dim ratio = factor / imported.Factor
        MoveImport(ModOp.Scale(GeoPoint.Origin, ratio) * ModOp.Translate(-box.Left, -box.Top, 0), factor, number, SceneItems().Where(Function(item) Not stay.Contains(item)).ToList())
        FillImportPanel()
        SendCommand("MenuId.Zoom.Total")
        If Math.Abs(ratio - 1) > 0.001 Then Report(DxfSorter.UiText.Translate("Sellel vaatel on oma mõõtkava 1:") & factor.ToString("0.###", CultureInfo.CurrentCulture))
    End Sub

    ' ---------- paneel ----------

    Private Sub ForgetImport()
        imported = Nothing
        importPanel.Visible = False
    End Sub

    Private Sub ShowImportPanel()
        importPanel.Visible = draftStyle AndAlso imported IsNot Nothing
        If importPanel.Visible Then FillImportPanel()
    End Sub

    Private importShown As String = ""

    ''' <summary>Jõudeolekus: Ctrl+Z võis mõõtkava, vaate või mõne liigi tagasi muuta.</summary>
    Private Sub RefreshImportPanel()
        If imported Is Nothing OrElse Not importPanel.Visible OrElse factorField.ContainsFocus Then Return
        Dim wanted = imported.Factor.ToString("R", CultureInfo.InvariantCulture) & "|" & imported.OnlyView.ToString(CultureInfo.InvariantCulture) & "|" & cad.CadFrame.Project.GetActiveModel().Count.ToString(CultureInfo.InvariantCulture)
        If wanted <> importShown Then FillImportPanel()
    End Sub

    Private Sub FillImportPanel()
        If imported Is Nothing Then Return
        importShown = imported.Factor.ToString("R", CultureInfo.InvariantCulture) & "|" & imported.OnlyView.ToString(CultureInfo.InvariantCulture) & "|" & cad.CadFrame.Project.GetActiveModel().Count.ToString(CultureInfo.InvariantCulture)
        Dim culture = CultureInfo.CurrentCulture
        Dim tr = Function(text As String) DxfSorter.UiText.Translate(text)
        Dim scan = imported.Scan
        fillingImport = True
        Try
            importName.Text = IO.Path.GetFileName(imported.File)
            flatTips.SetToolTip(importName, importName.Text)
            Dim pages = scan IsNot Nothing AndAlso scan.PageCount > 1
            If pages AndAlso pageBox.Items.Count <> scan.PageCount Then
                pageBox.Items.Clear()
                For number = 1 To scan.PageCount
                    pageBox.Items.Add(number.ToString(culture) & " / " & scan.PageCount.ToString(culture))
                Next
            End If
            If pages Then pageBox.SelectedIndex = scan.Page - 1
            factorField.Text = imported.Factor.ToString("0.####", culture)
            factorField.Modified = False
            Dim good = Color.FromArgb(30, 130, 60), doubt = Color.FromArgb(190, 95, 0)
            If AppTheme.Dark Then
                good = Color.FromArgb(110, 210, 130)
                doubt = Color.FromArgb(255, 170, 80)
            End If
            Dim suggest = imported.Suggested > 0 AndAlso Math.Abs(imported.Suggested / imported.Factor - 1) > 0.005
            If scan IsNot Nothing Then
                Dim same = Function(value As Double) Math.Abs(value / imported.Factor - 1) < 0.000001
                Dim single_ = If(imported.OnlyView >= 0 AndAlso imported.OnlyView < scan.Views.Count, scan.Views(imported.OnlyView), Nothing)
                Dim others = If(single_ Is Nothing, scan.Views.Where(Function(view) view.Confirmed AndAlso Not same(view.Factor)).Select(Function(view) view.Factor).Distinct().ToList(), New List(Of Double))
                If Not same(If(single_ Is Nothing, scan.Factor, single_.Factor)) Then
                    factorNote.Text = tr("Mõõtkava on sinu antud.")
                    factorNote.ForeColor = good
                ElseIf others.Count > 0 Then
                    factorNote.Text = tr("NB! Joonisel on ka vaade teises mõõtkavas:") & " " & String.Join(", ", others.Select(Function(value) "1:" & value.ToString("0.###", culture))) & ". " & tr("Jäta alles üks vaade, siis tuleb selle suurus õige.")
                    factorNote.ForeColor = doubt
                ElseIf single_ IsNot Nothing AndAlso Not same(scan.Factor) Then
                    factorNote.Text = tr("Selle vaate mõõdud kinnitavad mõõtkava.")
                    factorNote.ForeColor = good
                ElseIf scan.FactorSource = SheetScaleSource.Dimensions Then
                    factorNote.Text = tr("Joonise mõõdud kinnitavad:") & " " & scan.FactorNote & "."
                    factorNote.ForeColor = good
                ElseIf scan.FactorSource = SheetScaleSource.TitleBlock Then
                    factorNote.Text = tr("Ainult nurgatemplist loetud. Kontrolli üht mõõtu enne kasutamist.")
                    factorNote.ForeColor = doubt
                Else
                    factorNote.Text = tr("Mõõtkava joonisel ei leitud. Sisesta see või määra ühe teadaoleva mõõdu järgi.")
                    factorNote.ForeColor = doubt
                End If
                If scan.Grain > 0 Then factorNote.Text &= Environment.NewLine & tr("PDF-i punktide täpsus") & " ±" & (scan.Grain * imported.Factor / 2).ToString(If(scan.Grain * imported.Factor < 0.1, "0.00", "0.0"), culture) & " mm."
            ElseIf suggest Then
                factorNote.Text = If(imported.SuggestedNote = "", tr("Faili ühik ei ole millimeeter. Kontrolli üht mõõtu."), tr("Joonise mõõdud ütlevad teist suurust.") & " " & tr(imported.SuggestedNote))
                factorNote.ForeColor = doubt
            Else
                factorNote.Text = tr("Suurus on failist.")
                factorNote.ForeColor = good
            End If
            suggestButton.Text = If(imported.SuggestedNote = "" AndAlso scan Is Nothing, tr("Tee millimeetriteks:") & " × ", tr("Tee mõõtude järgi: 1:")) & imported.Suggested.ToString("0.###", culture)
            Dim told = imported.Warnings.Where(Function(line) Not String.IsNullOrWhiteSpace(line)).Select(tr).Distinct().ToList()
            importWarnings.Text = String.Join(Environment.NewLine, told.Take(3).Select(Function(line) If(line.Length > 170, line.Substring(0, 168) & "…", line)))
            flatTips.SetToolTip(importWarnings, String.Join(Environment.NewLine, told))
            Dim present As New HashSet(Of String)(SceneItems().Select(Function(item) ImportRole(item)).Where(Function(name) name IsNot Nothing))
            For Each pair In roleBoxes
                Dim list As List(Of IGeoObject) = Nothing
                Dim count = If(imported.Removed.TryGetValue(pair.Key, list), list.Count, 0)
                pair.Value.Text = tr(RoleName(pair.Key)) & " (" & count.ToString(culture) & ")"
                pair.Value.Checked = present.Contains(pair.Key.ToString())
            Next
            Dim groups = ViewGroups()
            viewTitle.Text = tr("Vaateid joonisel:") & " " & groups.Count.ToString(culture)
            Dim flat = groups.Where(Function(group) group.Any(AddressOf IsBendLine)).ToList()
            flatViewButton.Text = tr("Jäta ainult lahtilaotus, paindeid:") & " " & If(flat.Count = 0, 0, flat(0).Where(AddressOf IsBendLine).Count()).ToString(culture)
            ArrangeImportPanel(pages, suggest, groups.Count > 1, groups.Count > 1 AndAlso flat.Count = 1)
        Finally
            fillingImport = False
        End Try
    End Sub

    Private Sub ArrangeImportPanel(pages As Boolean, suggest As Boolean, several As Boolean, withFlat As Boolean)
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Double) CInt(value * ratio)
        Dim dark = AppTheme.Dark
        Dim strip = If(dark, Color.FromArgb(44, 54, 66), Color.FromArgb(250, 251, 253)), ink = If(dark, Color.FromArgb(226, 232, 240), Color.FromArgb(32, 40, 50))
        Dim soft = If(dark, Color.FromArgb(160, 172, 188), Color.FromArgb(92, 102, 116)), paper = If(dark, Color.FromArgb(30, 38, 48), Color.White)
        importPanel.SuspendLayout()
        importPanel.BackColor = strip
        Dim y = px(8) + importPanel.AutoScrollPosition.Y, wide = px(262) - px(24)
        Dim put = Sub(item As Control, shown As Boolean, tall As Integer, font As Font, colour As Color, after As Integer)
                      item.Visible = shown
                      If Not shown Then Return
                      item.Font = font
                      item.ForeColor = colour
                      item.BackColor = strip
                      item.SetBounds(px(10), y, wide, tall)
                      y += tall + after
                  End Sub
        Dim text = Sub(item As Label, shown As Boolean, colour As Color, after As Integer)
                       Dim tall = TextRenderer.MeasureText(item.Text, noteFont, New Size(wide - 2, 0), TextFormatFlags.WordBreak).Height + 2
                       put(item, shown, tall, noteFont, colour, after)
                   End Sub
        Dim press = Sub(item As Button, shown As Boolean, main As Boolean)
                        put(item, shown, px(30), promptFont, If(main, Color.White, ink), px(6))
                        item.BackColor = If(main, Color.FromArgb(36, 113, 197), paper)
                        item.FlatAppearance.BorderColor = If(main, Color.FromArgb(36, 113, 197), If(dark, Color.FromArgb(84, 98, 116), Color.FromArgb(190, 198, 210)))
                    End Sub
        Dim row = Sub(caption As Label, field As Control, shown As Boolean)
                      caption.Visible = shown
                      field.Visible = shown
                      If Not shown Then Return
                      caption.Font = promptFont : field.Font = promptFont
                      caption.ForeColor = ink : caption.BackColor = strip
                      field.ForeColor = ink : field.BackColor = paper
                      caption.SetBounds(px(10), y, wide - px(100), px(25))
                      field.SetBounds(px(10) + wide - px(96), y, px(96), px(25))
                      y += px(30)
                  End Sub
        put(importTitle, True, px(22), promptBoldFont, ink, 0)
        put(importName, True, px(18), noteFont, soft, px(6))
        row(pageCaption, pageBox, pages)
        row(factorCaption, factorField, True)
        text(factorNote, True, factorNote.ForeColor, px(6))
        press(suggestButton, suggest, True)
        press(factorButton, True, False)
        y += px(8)
        Dim any = roleBoxes.Any(Function(pair) imported.Removed.ContainsKey(pair.Key))
        put(removedTitle, any, px(22), promptBoldFont, ink, 0)
        text(removedNote, any, soft, px(2))
        For Each pair In roleBoxes
            put(pair.Value, imported.Removed.ContainsKey(pair.Key), px(24), promptFont, ink, 0)
        Next
        If roleBoxes.Any(Function(pair) pair.Value.Visible AndAlso pair.Value.Checked) Then y += px(4)
        press(contourButton, any AndAlso roleBoxes.Any(Function(pair) imported.Removed.ContainsKey(pair.Key) AndAlso pair.Value.Checked), False)
        text(importWarnings, importWarnings.Text <> "", If(dark, Color.FromArgb(255, 170, 80), Color.FromArgb(190, 95, 0)), px(4))
        y += px(10)
        put(viewTitle, several, px(24), promptBoldFont, ink, 0)
        press(flatViewButton, withFlat, True)
        press(oneViewButton, several, Not withFlat)
        y += px(6)
        press(importClose, True, False)
        importPanel.Tag = New Size(px(262), y - importPanel.AutoScrollPosition.Y)
        FitPanel(importPanel, EventArgs.Empty)
        importPanel.ResumeLayout()
    End Sub
End Class
