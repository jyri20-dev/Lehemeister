Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0: 3D lehtdetaili paneel lõuendi paremas servas (tema 3D CAD-i ja BySoft Designeri järgi): materjal ja paksus, millest tulevad
' tööriist, siseraadius ja mahaarvamine samadest andmetest mis Painutuses; uue või valitud seina mõõdud; all detaili andmed (laotuse
' mõõt, pindala, kaal). Keskmine osa oleneb valikust: uue seina vaikeväärtused, valitud sein, kaasa tulnud paine või ava. Väli muudab
' detaili kohe (Enter või järgmisele väljale minek).
Partial Friend NotInheritable Class CadWorkspace

    Private sheetThickness As Double = 2
    Private sheetRadius As Double = 2
    Private sheetNeutral As Double = BentSolidStep.KFactor
    Private sheetAngle As Double = 90
    Private sheetInside As Boolean = True
    Private sheetHeight As Double
    Private sheetFromStart As Double
    Private sheetFromEnd As Double
    Private sheetMaterial As String = ""
    Private sheetJoint As SheetPart.CornerJoint = SheetPart.CornerJoint.Open
    ''' <summary>Valitud tööriista siseraadius ja K-tegur; 0: tööriista ei leitud või andmed on veel lugemata.</summary>
    Private toolRadius As Double
    Private toolNeutral As Double
    ''' <summary>Tööriista mahaarvamine 90° juures; 0: tööriista ei ole.</summary>
    Private toolDeduction As Double

    Private Enum Chosen
        Nothing_
        Wall
        Mark
        Hole
    End Enum

    Private ReadOnly sheetPanel As New Panel With {.Dock = DockStyle.Right, .Width = 236, .Visible = False, .AutoScroll = True}
    Private ReadOnly materialBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly thicknessField As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDown, .TabStop = False}
    Private ReadOnly radiusField As New TextBox With {.TabStop = False}
    Private ReadOnly jointBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly toolNote As New Label With {.AutoSize = False}
    Private ReadOnly retoolButton As New Button With {.Text = "Arvuta tööriista järgi ümber", .FlatStyle = FlatStyle.Flat, .TabStop = False, .Visible = False}
    Private ReadOnly wallTitle As New Label With {.AutoSize = False, .Text = "Uus sein"}
    Private ReadOnly heightField As New TextBox With {.TabStop = False}
    Private ReadOnly angleField As New TextBox With {.TabStop = False}
    Private ReadOnly bendRadiusField As New TextBox With {.TabStop = False}
    Private ReadOnly startField As New TextBox With {.TabStop = False}
    Private ReadOnly endField As New TextBox With {.TabStop = False}
    Private ReadOnly holeXField As New TextBox With {.TabStop = False}
    Private ReadOnly holeYField As New TextBox With {.TabStop = False}
    Private ReadOnly holeWideField As New TextBox With {.TabStop = False}
    Private ReadOnly holeDeepField As New TextBox With {.TabStop = False}
    Private ReadOnly insideBox As New CheckBox With {.AutoSize = False, .Text = "Plaadi välismõõt jääb samaks", .TabStop = False}
    Private ReadOnly downBox As New CheckBox With {.AutoSize = False, .Text = "Sein alla", .TabStop = False}
    Private ReadOnly partNote As New Label With {.AutoSize = False}
    Private ReadOnly sheetTitle As New Label With {.AutoSize = False, .Text = "Leht"}
    Private ReadOnly partTitle As New Label With {.AutoSize = False, .Text = "Detail"}
    Private ReadOnly sheetRows As New Dictionary(Of Control, Label)
    Private bendData As BystronicData
    Private bendDataAsked As Boolean
    ' Taustal loetud andmed, mida paneel ei ole veel kasutusele võtnud.
    Private bendDataRead As BystronicData
    Private fillingPanel As Boolean
    Private radiusTyped As Boolean
    Private panelKind As String = ""
    Private panelInk As Color = Color.Black
    Private panelPaper As Color = Color.White
    Private ReadOnly noteFont As New Font("Segoe UI", 8.5F)

    Private Sub BuildSheetPanel()
        Dim row = Sub(caption As String, field As Control)
                      Dim label As New Label With {.AutoSize = False, .Text = DxfSorter.UiText.Translate(caption), .TextAlign = ContentAlignment.MiddleLeft}
                      sheetPanel.Controls.Add(label)
                      sheetPanel.Controls.Add(field)
                      sheetRows(field) = label
                  End Sub
        For Each title In {sheetTitle, wallTitle, partTitle}
            title.Text = DxfSorter.UiText.Translate(title.Text)
            sheetPanel.Controls.Add(title)
        Next
        row("Siseraadius", radiusField)
        row("Nurgad", jointBox)
        row("Kõrgus", heightField)
        row("Nurk", angleField)
        row("Painde raadius", bendRadiusField)
        row("Nihe algusest", startField)
        row("Nihe lõpust", endField)
        row("Ava X", holeXField)
        row("Ava Y", holeYField)
        row("Läbimõõt", holeWideField)
        row("Ava kõrgus", holeDeepField)
        For Each box In {insideBox, downBox}
            box.Text = DxfSorter.UiText.Translate(box.Text)
            sheetPanel.Controls.Add(box)
        Next
        jointBox.Items.AddRange({"Avatud", "Servad kokku", "Üks üle teise"}.Select(Function(text) DirectCast(DxfSorter.UiText.Translate(text), Object)).ToArray())
        retoolButton.Text = DxfSorter.UiText.Translate(retoolButton.Text)
        sheetPanel.Controls.Add(retoolButton)
        sheetPanel.Controls.Add(toolNote)
        sheetPanel.Controls.Add(partNote)
        flatTips.SetToolTip(insideBox, DxfSorter.UiText.Translate("Sees: sein tuleb plaadi serva kohale, välismõõt ei muutu. Väljas: paine algab plaadi servast ja sein tuleb plaadist väljapoole."))
        flatTips.SetToolTip(radiusField, DxfSorter.UiText.Translate("Kogu detaili siseraadius. See tuleb materjali ja paksuse järgi valitud tööriistast; oma arvu saab trükkida."))
        flatTips.SetToolTip(startField, DxfSorter.UiText.Translate("Kui kaugel serva algusest sein algab (0 = kogu serva pikkuses)."))
        flatTips.SetToolTip(endField, DxfSorter.UiText.Translate("Kui kaugel serva lõpust sein lõpeb (0 = kogu serva pikkuses)."))
        flatTips.SetToolTip(jointBox, DxfSorter.UiText.Translate("Kahe kõrvuti 90° seina nurk: avatud, servad kokku (pilu 0,2 mm) või üks sein üle teise serva."))
        flatTips.SetToolTip(retoolButton, DxfSorter.UiText.Translate("Detaili raadius või mahaarvamine erineb valitud tööriistast. Nupp arvutab lahtilaotuse ümber, välismõõdud jäävad samaks."))
        For Each field In {holeXField, holeYField}
            flatTips.SetToolTip(field, DxfSorter.UiText.Translate("Ava keskpunkt seina välisnurgast."))
        Next
        AddHandler materialBox.SelectedIndexChanged, Sub() If Not fillingPanel Then ApplyStock()
        AddHandler thicknessField.SelectedIndexChanged, Sub() If Not fillingPanel Then BeginInvoke(Sub() ApplyField(thicknessField))
        AddHandler jointBox.SelectedIndexChanged, Sub() If Not fillingPanel Then ApplyJoint()
        AddHandler retoolButton.Click, Sub()
                                         ApplyRadius(False)
                                         FocusCanvas()
                                     End Sub
        For Each field In New Control() {thicknessField, radiusField, heightField, angleField, bendRadiusField, startField, endField, holeXField, holeYField, holeWideField, holeDeepField}
            Dim now = field
            PickWholeOnClick(field)
            AddHandler field.Leave, Sub() ApplyField(now)
            AddHandler field.KeyDown, Sub(sender, e)
                                          If e.KeyCode <> Keys.Enter AndAlso e.KeyCode <> Keys.Escape Then Return
                                          e.SuppressKeyPress = True
                                          If e.KeyCode = Keys.Escape Then FillSheetPanel(True) Else ApplyField(now)
                                          FocusCanvas()
                                      End Sub
        Next
        AddHandler insideBox.CheckedChanged, Sub() If Not fillingPanel Then ApplyWall(Sub(wall) wall.Inside = insideBox.Checked, Sub() sheetInside = insideBox.Checked)
        AddHandler downBox.CheckedChanged, Sub() If Not fillingPanel Then ApplyWall(Sub(wall) wall.Up = Not downBox.Checked, Sub() panelKind = "")
        AddHandler sheetPanel.SizeChanged, AddressOf FitPanel
        Controls.Add(sheetPanel)
    End Sub

    ''' <summary>Numbriväli paneelil: käsurea klahvipüük ei tohi sinna trükitut endale võtta.</summary>
    Private Function InSheetPanel(target As Control) As Boolean
        Return target IsNot Nothing AndAlso (target Is sheetPanel OrElse sheetPanel.Contains(target) OrElse target Is tubePanel OrElse tubePanel.Contains(target) OrElse target Is partBar OrElse partBar.Contains(target))
    End Function

    Private Sub StyleSheetPanel(strip As Color, ink As Color, paper As Color)
        ShowRightPanel()
        sheetPanel.Width = CInt(236 * Math.Max(1.0, DeviceDpi / 96.0))
        sheetPanel.BackColor = strip
        panelInk = ink
        panelPaper = paper
        panelKind = ""
        If draftStyle Then Return
        LoadBendData()
        FillSheetPanel()
    End Sub

    ' Paigutus valiku järgi: read, mida valitud asjal ei ole, on peidus.
    Private Sub ArrangeSheetPanel(kind As Chosen, round As Boolean, retool As Boolean)
        Dim wanted = kind.ToString() & round.ToString() & retool.ToString() & DeviceDpi.ToString(Globalization.CultureInfo.InvariantCulture)
        If wanted = panelKind Then Return
        panelKind = wanted
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Double) CInt(value * ratio)
        Dim strip = sheetPanel.BackColor
        Dim y = px(8) + sheetPanel.AutoScrollPosition.Y, wide = px(236) - px(20)
        Dim place = Sub(title As Label)
                        title.Font = promptBoldFont
                        title.ForeColor = panelInk
                        title.BackColor = strip
                        title.SetBounds(px(10), y, wide, px(22))
                        y += px(25)
                    End Sub
        Dim line = Sub(field As Control, shown As Boolean)
                       Dim caption = sheetRows(field)
                       caption.Visible = shown
                       field.Visible = shown
                       If Not shown Then Return
                       caption.Font = promptFont : field.Font = promptFont
                       caption.ForeColor = panelInk : caption.BackColor = strip
                       field.BackColor = panelPaper : field.ForeColor = panelInk
                       Dim room = If(field Is jointBox, px(136), px(92))
                       caption.SetBounds(px(10), y, wide - room - px(4), px(25))
                       field.SetBounds(px(10) + wide - room, y, room, px(25))
                       y += px(29)
                   End Sub
        Dim note = Sub(label As Label, tall As Integer)
                       label.Font = noteFont
                       label.ForeColor = If(AppTheme.Dark, Color.FromArgb(160, 172, 188), Color.FromArgb(92, 102, 116))
                       label.BackColor = strip
                       label.SetBounds(px(10), y, wide, tall)
                       y += tall + px(6)
                   End Sub
        Dim check = Sub(box As CheckBox, shown As Boolean)
                        box.Visible = shown
                        If Not shown Then Return
                        box.Font = promptFont
                        box.ForeColor = panelInk
                        box.BackColor = strip
                        box.SetBounds(px(10), y, wide, px(24))
                        y += px(26)
                    End Sub
        sheetPanel.SuspendLayout()
        place(sheetTitle)
        ' Materjal ja paksus on lindi all detaili ribal (CadWorkspace.Detailiriba.vb).
        line(radiusField, True)
        note(toolNote, px(50))
        retoolButton.Visible = retool
        If retool Then
            retoolButton.Font = promptFont
            retoolButton.ForeColor = Color.White
            retoolButton.BackColor = Color.FromArgb(36, 113, 197)
            retoolButton.FlatAppearance.BorderSize = 0
            retoolButton.SetBounds(px(10), y, wide, px(28))
            y += px(36)
        End If
        line(jointBox, True)
        y += px(8)
        place(wallTitle)
        Dim wall = kind = Chosen.Nothing_ OrElse kind = Chosen.Wall
        line(heightField, wall) : line(angleField, wall OrElse kind = Chosen.Mark) : line(bendRadiusField, kind = Chosen.Wall OrElse kind = Chosen.Mark)
        line(startField, wall) : line(endField, wall)
        check(insideBox, wall) : check(downBox, kind = Chosen.Wall)
        sheetRows(holeWideField).Text = DxfSorter.UiText.Translate(If(round, "Läbimõõt", "Ava pikkus"))
        line(holeXField, kind = Chosen.Hole) : line(holeYField, kind = Chosen.Hole) : line(holeWideField, kind = Chosen.Hole) : line(holeDeepField, kind = Chosen.Hole AndAlso Not round)
        y += px(8)
        place(partTitle)
        note(partNote, px(110))
        sheetPanel.Tag = New Size(px(236), y - sheetPanel.AutoScrollPosition.Y)
        FitPanel(sheetPanel, EventArgs.Empty)
        sheetPanel.ResumeLayout()
    End Sub

    ''' <summary>Madalas aknas tuleb parempoolsele paneelile kerimisriba: paneel läheb selle võrra laiemaks, muidu jääksid väljad riba alla.</summary>
    Private Shared Sub FitPanel(sender As Object, e As EventArgs)
        Dim panel = DirectCast(sender, Panel)
        If Not TypeOf panel.Tag Is Size Then Return
        Dim content = DirectCast(panel.Tag, Size)
        Dim wanted = content.Width + If(content.Height > panel.Height, SystemInformation.VerticalScrollBarWidth, 0)
        If panel.Width <> wanted Then panel.Width = wanted
    End Sub

    ' ---------- materjal ja tööriist ----------

    ' Painutuse andmed loetakse taustal: 3D vaade avaneb kohe.
    Private Sub LoadBendData()
        ' Andmed said valmis enne, kui aken olemas oli (programmi käivitus): võtame need nüüd. Enne jäi materjalide loend siis tühjaks.
        If bendData Is Nothing AndAlso bendDataRead IsNot Nothing AndAlso IsHandleCreated Then TakeBendData(bendDataRead)
        If bendDataAsked Then Return
        bendDataAsked = True
        Task.Run(Sub()
                     Dim data As BystronicData = Nothing
                     Try
                         data = BystronicData.LoadDefault(BystronicData.DefaultFolder())
                     Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                         Diagnostics.EventInfo("Joonestus 3D: painutuse andmed", ex.Message)
                     End Try
                     bendDataRead = data
                     If data Is Nothing OrElse IsDisposed OrElse Not IsHandleCreated Then Return
                     Try
                         BeginInvoke(New System.Action(Sub() If bendData Is Nothing Then TakeBendData(data)))
                     Catch ex As InvalidOperationException
                         ' Aken suleti vahepeal.
                     End Try
                 End Sub)
    End Sub

    Private Sub ChooseMaterial(name As String)
        sheetMaterial = name
        If Not materialBox.Items.Contains(name) Then Return
        Dim was = fillingPanel
        fillingPanel = True
        Try
            materialBox.SelectedItem = name
        Finally
            fillingPanel = was
        End Try
    End Sub

    Friend Sub TakeBendData(data As BystronicData)
        bendData = data
        fillingPanel = True
        Try
            materialBox.Items.Clear()
            materialBox.Items.AddRange(data.Materials.Select(Function(one) one.Name).Distinct().OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).Cast(Of Object)().ToArray())
            Dim wanted = If(sheetMaterial <> "", sheetMaterial, data.Materials.FirstOrDefault(Function(one) one.Name.IndexOf("S235", StringComparison.OrdinalIgnoreCase) >= 0)?.Name)
            If wanted IsNot Nothing Then materialBox.SelectedItem = wanted
            If materialBox.SelectedIndex < 0 AndAlso materialBox.Items.Count > 0 Then materialBox.SelectedIndex = 0
            sheetMaterial = If(TryCast(materialBox.SelectedItem, String), "")
        Finally
            fillingPanel = False
        End Try
        ' Juba avatud detaili ise ei muudeta: kui see tööriistast erineb, on paneelil nupp.
        Dim keep = sheetRadius
        Suggest()
        If Sheets().Count > 0 Then sheetRadius = keep
        FillStock()
        FillSheetPanel()
    End Sub

    ''' <summary>Materjali ja paksuse järgi tööriist, siseraadius ja mahaarvamine; mudelis olev leht muutub kaasa, välismõõdud jäävad.</summary>
    Private Sub ApplyStock()
        Dim given As Double
        If BendInput.TryNumber(thicknessField.Text, given) AndAlso given >= 0.2 AndAlso given <= 40 Then sheetThickness = given
        sheetMaterial = If(TryCast(materialBox.SelectedItem, String), "")
        Suggest()
        Dim found = Sheets()
        If found.Count = 1 AndAlso OriginOf(found(0).Item) IsNot Nothing Then
            ' Joonisest tehtud detail: joonis (laotus) jääb samaks, volditakse uue paksusega.
            KeepPicked(Function()
                           If Refold(found(0).Item, found(0).Body.Spread IsNot Nothing) Then Return True
                           TakeStock(found(0).Body)
                           Return False
                       End Function)
            KeepStock()
        ElseIf found.Count = 1 Then
            Dim part = found(0).Body.Part
            If Math.Abs(part.Thickness - sheetThickness) > 0.0001 OrElse part.Material <> sheetMaterial OrElse Differs(part, sheetRadius, sheetNeutral) Then
                Dim made = part.Restocked(sheetThickness, sheetNeutral, sheetRadius)
                If made Is Nothing Then
                    Say("Selle raadiusega ei saa lahtilaotust ümber arvutada: detail jäi nagu oli.")
                    TakeStock(found(0).Body)
                Else
                    made.Material = sheetMaterial
                    KeepPicked(Function()
                                   ' Kui muudatus ei sobi (öeldud käsureal), näitab paneel jälle seda, mis detailil tegelikult on.
                                   If PlaceSheet(made, found(0).Item, found(0).Body.Spread IsNot Nothing) Then Return True
                                   TakeStock(found(0).Body)
                                   Return False
                               End Function)
                End If
            Else
                KeepStock()
            End If
        End If
        FillStock(True)
        FillSheetPanel(True)
    End Sub

    ' Detail, mille paksus, raadius ja materjal paneelil on. Tagasivõtmine (Ctrl+Z) vahetab detaili: siis loetakse need uuesti.
    Private stockBody As SheetBody

    ' Kasutaja andis raadiuse ise või võttis selle tööriistast: joonisest tehtud detailil see siis asendab joonisele kirjutatud raadiuse.
    Private takingRadius As Boolean

    Private Sub ApplyRadius(typed As Boolean)
        radiusTyped = typed
        takingRadius = True
        Try
            ApplyStock()
        Finally
            takingRadius = False
        End Try
    End Sub

    Private Sub KeepStock()
        Dim found = Sheets()
        If found.Count <> 1 Then Return
        stockBody = found(0).Body
        stockBody.Radius = sheetRadius
        stockBody.Neutral = sheetNeutral
        stockBody.RadiusTyped = radiusTyped
    End Sub

    Private Sub TakeStock(body As SheetBody)
        stockBody = body
        Dim changed = Math.Abs(sheetThickness - body.Part.Thickness) > 0.0001 OrElse (body.Part.Material <> "" AndAlso body.Part.Material <> sheetMaterial)
        sheetThickness = body.Part.Thickness
        radiusTyped = body.RadiusTyped
        If changed Then
            If body.Part.Material <> "" Then ChooseMaterial(body.Part.Material)
            ' Soovitatud tööriist käib paksuse ja materjali järgi.
            Suggest()
        End If
        sheetRadius = body.Radius
        sheetNeutral = body.Neutral
    End Sub

    ''' <summary>Kui mudelis on nüüd teine detail kui see, mille järgi paneel täideti (tagasivõtmine, uuesti tegemine), loeb paneel selle.</summary>
    Private Sub FollowSheet()
        Dim found = Sheets()
        If found.Count <> 1 Then Return
        ' Ka sama detail: vahepeal võis ribal olla teise joonise paksus või materjal (2D-s muudetud ja siis tagasi võetud).
        Dim body = found(0).Body, material = body.Part.Material
        If body Is stockBody AndAlso Math.Abs(sheetThickness - body.Part.Thickness) < 0.0001 AndAlso (material = "" OrElse material = sheetMaterial) Then Return
        If Not draftStyle AndAlso pickedHit.Found AndAlso pickedHit.Sheet IsNot body Then PickNothing()
        TakeStock(body)
        ' Joonis ja sellest tehtud detail on sama paksusega: ka siis, kui järgmine tagasivõtmine toob joonise (vt DrawingBehind).
        If OriginOf(found(0).Item) IsNot Nothing Then drawnThickness = sheetThickness
        FillStock()
        If Not draftStyle Then FillSheetPanel(True)
    End Sub

    Private Shared Function Differs(part As SheetPart, radius As Double, factor As Double) As Boolean
        Dim plain = part.Flanges.Where(Function(wall) Not part.KeepsRadius(wall.Angle, wall.Radius)).Select(Function(wall) wall.Radius).
            Concat(part.Marks.Where(Function(mark) Not part.KeepsRadius(mark.Angle, mark.Radius)).Select(Function(mark) If(Double.IsNaN(mark.Radius), part.Thickness, mark.Radius))).ToList()
        Return plain.Count > 0 AndAlso (Math.Abs(part.KFactor - factor) > 0.0005 OrElse plain.Any(Function(value) Math.Abs(value - radius) > 0.005))
    End Function

    Private Sub Suggest()
        toolNote.Text = ""
        toolRadius = 0
        toolNeutral = 0
        toolDeduction = 0
        Dim material = bendData?.Material(sheetMaterial)
        If material Is Nothing Then
            If Not radiusTyped Then sheetRadius = Math.Max(0.5, sheetThickness)
            sheetNeutral = BentSolidStep.KFactor
            Return
        End If
        Try
            Dim probe = {New BendFlange With {.Length = 500, .BendAngle = 90}, New BendFlange With {.Length = 500}}
            Dim best = BendAdvisor.Suggest(bendData, material, sheetThickness, probe, DimensionMode.Outer, 500, 1).FirstOrDefault()
            If best Is Nothing Then
                toolNote.Text = DxfSorter.UiText.Translate("Sellele paksusele tööriista ei leitud: raadius on paksuse järgi.")
                If Not radiusTyped Then sheetRadius = Math.Max(0.5, sheetThickness)
                sheetNeutral = BentSolidStep.KFactor
                Return
            End If
            Dim radius = BendAdvisor.RadiusOf(material, sheetThickness, best.Die, best.Punch)
            Dim die = best.Die, punch = best.Punch, flat = best.FlatLength
            ' Painutus valib detaili raadiuse järgi matriitsi painutajate reegliga (paksuse optimaalne V). Siin sama valik, muidu tuleks
            ' Painutuses teine tööriist ja lahtilaotus erineks joonisest.
            ' Uus raadius võib anda uue paari: korratakse, kuni Painutus valiks selle raadiusega sama paari.
            For round_ = 1 To 4
                Dim ruled = If(radius > 0, BendAdvisor.RadiusChoices(bendData, material, sheetThickness, radius, die, punch, PressBrakeMachine.Xpert320Name, False, 90, True).FirstOrDefault(), Nothing)
                If ruled Is Nothing OrElse (ruled.Die Is die AndAlso ruled.Punch Is punch) Then Exit For
                Dim setup As New BendSetup With {.Material = material, .Thickness = sheetThickness, .Die = ruled.Die, .Punch = ruled.Punch, .Machine = PressBrakeMachine.Xpert320Name}
                If BendCalculator.Validate(probe, setup) IsNot Nothing Then Exit For
                flat = BendCalculator.Calculate(probe, DimensionMode.Outer, setup).FlatLength
                die = ruled.Die
                punch = ruled.Punch
                radius = ruled.Radius
            Next
            Dim deduction = 1000 - flat
            toolDeduction = deduction
            toolRadius = If(Double.IsNaN(radius) OrElse radius <= 0, Math.Max(0.5, sheetThickness), Math.Round(radius, 2))
            If Not radiusTyped Then sheetRadius = toolRadius
            toolNeutral = SheetPart.KFactorFor(deduction, toolRadius, sheetThickness)
            sheetNeutral = SheetPart.NeutralFor({sheetRadius}, sheetThickness, toolRadius, toolNeutral, AddressOf DeductionFor)
            toolNote.Text = die.Name & Environment.NewLine & punch.Name & Environment.NewLine & DxfSorter.UiText.Translate("mahaarvamine 90°:") & " " & Mm(deduction) & " mm"
        Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
            sheetNeutral = BentSolidStep.KFactor
        End Try
    End Sub

    Private ReadOnly deductions As New Dictionary(Of String, Double)

    ''' <summary>1.44.1: 90° painde mahaarvamine selle siseraadiusega: tööriist, mille Painutus joonise raadiuse järgi valib. Soovitatud
    ''' tööriista mahaarvamine teise raadiusega detailil annaks Painutuses teise laotuse kui joonisel (proovis 1,3 mm painde kohta).</summary>
    Private Function DeductionFor(radius As Double) As Double
        Dim material = bendData?.Material(sheetMaterial)
        If Not (toolDeduction > 0) OrElse material Is Nothing OrElse Not (radius > 0) OrElse Math.Abs(radius - toolRadius) < 0.006 Then Return toolDeduction
        Dim key = sheetMaterial & "|" & Mm(sheetThickness) & "|" & Mm(Math.Round(radius, 3)), known As Double
        If deductions.TryGetValue(key, known) Then Return known
        known = toolDeduction
        Try
            Dim probe = {New BendFlange With {.Length = 500, .BendAngle = 90}, New BendFlange With {.Length = 500}}
            For Each choice In BendAdvisor.RadiusChoices(bendData, material, sheetThickness, radius, Nothing, Nothing, PressBrakeMachine.Xpert320Name, False, 90, True)
                Dim setup As New BendSetup With {.Material = material, .Thickness = sheetThickness, .Die = choice.Die, .Punch = choice.Punch, .Machine = PressBrakeMachine.Xpert320Name}
                If BendCalculator.Validate(probe, setup) IsNot Nothing Then Continue For
                known = 1000 - BendCalculator.Calculate(probe, DimensionMode.Outer, setup).FlatLength
                Exit For
            Next
        Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException
        End Try
        deductions(key) = known
        Return known
    End Function

    Private Sub ApplyJoint()
        sheetJoint = CType(Math.Max(0, jointBox.SelectedIndex), SheetPart.CornerJoint)
        Dim found = Sheets()
        If found.Count = 1 AndAlso found(0).Body.Part.Joint <> sheetJoint Then
            Dim part = found(0).Body.Part.Copy()
            part.Joint = sheetJoint
            KeepPicked(Function() PlaceSheet(part, found(0).Item, found(0).Body.Spread IsNot Nothing))
        End If
        FillSheetPanel()
        FocusCanvas()
    End Sub

    ' ---------- valik ----------

    ''' <summary>Mis on valitud: sein (Flange), kaasa tulnud paine (Marks) või ava; Id on selle number.</summary>
    Private Function PickedThing() As (Kind As Chosen, Id As Integer)
        If Not pickedHit.Found OrElse pickedHit.Sheet Is Nothing Then Return (Chosen.Nothing_, 0)
        Return ThingOf(pickedHit)
    End Function

    Private Shared Function ThingOf(hit As SceneHit) As (Kind As Chosen, Id As Integer)
        If IsHole(hit) Then
            Dim index = hit.Sheet.Part.CutoutAt(hit.Flat)
            Return If(index < 0, (Chosen.Nothing_, 0), (Chosen.Hole, index))
        End If
        Dim id = WallOf(hit)
        If id > 0 Then Return (Chosen.Wall, id)
        If hit.Piece.Patch.BendIndex >= 0 Then Return If(hit.Piece.Patch.BendIndex < hit.Sheet.Part.Marks.Count, (Chosen.Mark, hit.Piece.Patch.BendIndex), (Chosen.Nothing_, 0))
        Dim place = hit.Flat
        If hit.Piece.Patch.Side IsNot Nothing Then
            Dim a As New DPoint(hit.Piece.Patch.Side.AX, hit.Piece.Patch.Side.AY), b As New DPoint(hit.Piece.Patch.Side.BX, hit.Piece.Patch.Side.BY)
            place = 0.5 * (a + b) + 0.01 * (b - a).Unit().Left()
        End If
        Dim mark = hit.Sheet.Part.MarkBehind(hit.Sheet.Folded, place)
        Return If(mark < 0, (Chosen.Nothing_, 0), (Chosen.Mark, mark))
    End Function

    Private Function PickedWall() As SheetPart.Flange
        Dim thing = PickedThing()
        Return If(thing.Kind = Chosen.Wall, pickedHit.Sheet.Part.Flanges.FirstOrDefault(Function(wall) wall.Id = thing.Id), Nothing)
    End Function

    ' Väli, kus kasutaja parajasti trükib, jääb puutumata; all: ka see (Enter või Esc on vajutatud).
    Private Sub FillSheetPanel(Optional all As Boolean = False)
        If draftStyle Then Return
        Dim here = Sheets()
        If here.Count = 1 AndAlso here(0).Body IsNot stockBody Then TakeStock(here(0).Body)
        fillingPanel = True
        Try
            Dim number = Function(value As Double) value.ToString("0.###", Globalization.CultureInfo.CurrentCulture)
            Dim write = Sub(field As Control, text As String)
                            If (all OrElse Not field.Focused) AndAlso field.Text <> text Then field.Text = text
                        End Sub
            FillStock(all)
            write(radiusField, number(sheetRadius))
            Dim found = Sheets(), part = If(found.Count = 1, found(0).Body.Part, Nothing)
            jointBox.SelectedIndex = CInt(If(part?.Joint, sheetJoint))
            Dim thing = PickedThing(), wall = PickedWall()
            Dim shape As SheetPart.HoleShape = Nothing, room As SheetPart.WallRoom = Nothing, index = 0
            If thing.Kind = Chosen.Hole Then shape = HoleOf(pickedHit, index, room)
            Dim differs_ = toolRadius > 0 AndAlso part IsNot Nothing AndAlso Differs(part, If(radiusTyped, sheetRadius, toolRadius), If(radiusTyped, sheetNeutral, toolNeutral))
            ArrangeSheetPanel(thing.Kind, shape IsNot Nothing AndAlso shape.Kind = SheetPart.HoleKind.Round, differs_)
            wallTitle.Text = DxfSorter.UiText.Translate({"Uus sein", "Valitud sein", "Valitud paine", "Valitud ava"}(CInt(thing.Kind)))
            If thing.Kind = Chosen.Mark Then
                Dim mark = pickedHit.Sheet.Part.Marks(thing.Id)
                write(angleField, number(mark.Angle))
                write(bendRadiusField, number(If(Double.IsNaN(mark.Radius), pickedHit.Sheet.Part.Thickness, mark.Radius)))
            ElseIf shape IsNot Nothing Then
                Dim d = shape.Center - room.Corner
                write(holeXField, number(d.Dot(room.U)))
                write(holeYField, number(d.Dot(room.N)))
                write(holeWideField, number(shape.Wide))
                write(holeDeepField, number(shape.Deep))
                holeWideField.Enabled = shape.Kind <> SheetPart.HoleKind.Free
                holeDeepField.Enabled = holeWideField.Enabled
            Else
                write(heightField, If(wall Is Nothing, If(sheetHeight = 0, "", number(Math.Abs(sheetHeight))), number(wall.Height)))
                write(angleField, number(If(wall Is Nothing, sheetAngle, wall.Angle)))
                write(bendRadiusField, number(If(wall Is Nothing, sheetRadius, wall.Radius)))
                write(startField, number(If(wall Is Nothing, sheetFromStart, wall.FromStart)))
                write(endField, number(If(wall Is Nothing, sheetFromEnd, wall.FromEnd)))
                insideBox.Checked = If(wall Is Nothing, sheetInside, wall.Inside)
                downBox.Checked = wall IsNot Nothing AndAlso Not wall.Up
            End If
            partNote.Text = PartFacts()
        Finally
            fillingPanel = False
        End Try
    End Sub

    ' Tihedus materjali nime järgi (kg/dm³).
    Private Shared Function Density(material As String) As Double
        Dim name = material.ToUpperInvariant()
        If name.StartsWith("AL", StringComparison.Ordinal) AndAlso Not name.Contains("ALUZ") OrElse name.Contains("5754") OrElse name.Contains("5083") OrElse name.Contains("6082") OrElse name.Contains("ALMG") Then Return 2.7
        If name.Contains("AISI") OrElse name.Contains("1.43") OrElse name.Contains("1.44") OrElse name.Contains("1.45") OrElse name.Contains("X5CR") Then Return 7.9
        If name.StartsWith("CU", StringComparison.Ordinal) OrElse name.Contains("MS6") Then Return 8.7
        Return 7.85
    End Function

    Private Function PartFacts() As String
        Dim found = Sheets()
        If found.Count = 0 Then Return DxfSorter.UiText.Translate("Lehtdetaili veel ei ole.")
        If found.Count > 1 Then Return DxfSorter.UiText.Translate("Lehtdetaile:") & " " & found.Count.ToString(Globalization.CultureInfo.CurrentCulture)
        Dim part = found(0).Body.Part
        Try
            Dim flat = part.Flatten()
            Dim points = flat.Outline.SelectMany(Function(curve) curve.Outline(Math.PI / 12)).ToList()
            Dim wide = points.Max(Function(p) p.X) - points.Min(Function(p) p.X), tall = points.Max(Function(p) p.Y) - points.Min(Function(p) p.Y)
            Dim area = part.FlatArea()
            Dim box = SceneOfFold(found(0).Body.Folded).Box
            Dim culture = Globalization.CultureInfo.CurrentCulture
            Return DxfSorter.UiText.Translate("Laotus") & ": " & wide.ToString("0.0", culture) & " × " & tall.ToString("0.0", culture) & " mm" & Environment.NewLine &
                DxfSorter.UiText.Translate("Mõõdud") & ": " & (box.Xmax - box.Xmin).ToString("0.0", culture) & " × " & (box.Ymax - box.Ymin).ToString("0.0", culture) & " × " & (box.Zmax - box.Zmin).ToString("0.0", culture) & Environment.NewLine &
                DxfSorter.UiText.Translate("Painded") & ": " & flat.Marks.Count.ToString(culture) & "   " & DxfSorter.UiText.Translate("avad") & ": " & flat.Cutouts.Count.ToString(culture) & Environment.NewLine &
                If(found(0).Body.Folded.Skipped = 0, "", "⚠ " & DxfSorter.UiText.Translate("Avasid painde alas:") & " " & found(0).Body.Folded.Skipped.ToString(culture) & Environment.NewLine) &
                DxfSorter.UiText.Translate("Pindala") & ": " & (area / 1000000).ToString("0.0000", culture) & " m²" & Environment.NewLine &
                DxfSorter.UiText.Translate("Kaal") & ": " & (area * part.Thickness / 1000000 * Density(sheetMaterial)).ToString("0.00", culture) & " kg"
        Catch ex As InvalidDataException
            Return ""
        End Try
    End Function

    ''' <summary>Muudab valitud seina või uue seina vaikeväärtust.</summary>
    Private Sub ApplyWall(change As System.Action(Of SheetPart.Flange), otherwise As System.Action)
        Dim wall = PickedWall()
        If wall Is Nothing Then
            otherwise()
        Else
            Dim hit = pickedHit
            KeepPicked(Function() PlaceSheet(hit.Sheet.Part.Changed(wall.Id, change), hit.Item, hit.Sheet.Spread IsNot Nothing))
        End If
        FillSheetPanel(True)
        RefreshMarks()
    End Sub

    ''' <summary>Pärast muudatust jääb sama sein, paine või ava valituks (keha on uus objekt). holeNow: ava uus number.</summary>
    Private Sub KeepPicked(work As Func(Of Boolean), Optional holeNow As Integer = -1)
        Dim thing = PickedThing()
        Dim old = pickedHit
        If Not work() Then Return
        If Not old.Found Then Return
        PickNothing()
        If thing.Kind = Chosen.Nothing_ Then Return
        If thing.Kind = Chosen.Hole AndAlso holeNow >= 0 Then thing.Id = holeNow
        For Each one In Sheets()
            For Each piece In SceneOf(one.Item).Pieces.Where(Function(found) found.Patch IsNot Nothing AndAlso found.Patch.Rim = (thing.Kind = Chosen.Hole) AndAlso (found.Patch.Rim OrElse found.Patch.Top = old.Piece.Patch.Top OrElse old.Piece.Patch.Rim) AndAlso (found.Patch.BendIndex >= 0) = (old.Piece.Patch.BendIndex >= 0))
                If thing.Kind = Chosen.Hole AndAlso piece.Patch.LoopIndex = 0 Then Continue For
                Dim hit As New SceneHit With {.Found = True, .Item = one.Item, .Piece = piece, .Sheet = one.Body, .Place = Middle(piece)}
                If Not ThingOf(hit).Equals(thing) Then Continue For
                PickPiece(hit, False)
                Return
            Next
        Next
    End Sub

    Private Shared Function Middle(piece As ScenePiece) As CADability.GeoPoint
        Dim a = piece.Points(piece.Triangles(0)), b = piece.Points(piece.Triangles(1)), c = piece.Points(piece.Triangles(2))
        ' Ava küljel on koht serva peal (kolmnurga nurk), mitte kõõlul.
        If piece.Patch IsNot Nothing AndAlso piece.Patch.Rim Then Return a
        Return New CADability.GeoPoint((a.x + b.x + c.x) / 3, (a.y + b.y + c.y) / 3, (a.z + b.z + c.z) / 3)
    End Function

    ''' <summary>Kaasa tulnud paine uue nurga või raadiusega: välismõõdud jäävad.</summary>
    Private Sub ApplyMark(angle As Double?, radius As Double?)
        Dim thing = PickedThing(), hit = pickedHit, part = hit.Sheet.Part
        Dim old = Function(index As Integer) If(Double.IsNaN(part.Marks(index).Radius), part.Thickness, part.Marks(index).Radius)
        Dim made = part.Rebent(part.Thickness, part.KFactor, Function(index) If(index = thing.Id AndAlso radius.HasValue, radius.Value, old(index)), Function(index) If(index = thing.Id AndAlso angle.HasValue, angle.Value, part.Marks(index).Angle))
        If made Is Nothing Then Say("Seda painet ei saa nii muuta: detail jäi nagu oli.") Else KeepPicked(Function() PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing))
        FillSheetPanel(True)
        RefreshMarks()
    End Sub

    Private Sub ApplyHole(field As Control, value As Double)
        Dim index = 0, room As SheetPart.WallRoom = Nothing, problem = "", hit = pickedHit
        Dim shape = HoleOf(hit, index, room)
        If shape Is Nothing Then Return
        Dim d = shape.Center - room.Corner
        Dim x = d.Dot(room.U), y = d.Dot(room.N)
        Dim before = If(field Is holeXField, x, If(field Is holeYField, y, If(field Is holeWideField, shape.Wide, shape.Deep)))
        If Math.Abs(before - value) < 0.0005 Then Return
        If field Is holeXField Then x = value
        If field Is holeYField Then y = value
        If field Is holeWideField Then shape.Wide = value
        If field Is holeDeepField Then shape.Deep = value
        shape.Center = room.Corner + x * room.U + y * room.N
        Dim made = hit.Sheet.Part.WithHoleChanged(index, shape, problem)
        If made Is Nothing Then Say(problem) Else KeepPicked(Function() PlaceSheet(made, hit.Item, hit.Sheet.Spread IsNot Nothing), made.Cutouts.Count - 1)
        FillSheetPanel(True)
        RefreshMarks()
    End Sub

    Private Sub ApplyField(field As Control)
        If fillingPanel OrElse Not field.Visible Then Return
        Dim value As Double
        If Not BendInput.TryNumber(field.Text, value) Then
            If field Is thicknessField Then FillStock(True)
            FillSheetPanel(True)
            Return
        End If
        If field Is thicknessField Then
            GuessedThickness(False)
            If field.Text = stockShown Then
                FillStock(True)
                Return
            End If
            If Math.Abs(value - StockThickness()) > 0.0001 Then TakeThickness(value) Else FillStock(True)
            Return
        End If
        If field Is radiusField Then
            If value <= 0 OrElse Math.Abs(value - sheetRadius) < 0.0001 Then Return
            sheetRadius = value
            ApplyRadius(True)
            Return
        End If
        Dim thing = PickedThing(), wall = PickedWall()
        If field Is holeXField OrElse field Is holeYField OrElse field Is holeWideField OrElse field Is holeDeepField Then
            If thing.Kind = Chosen.Hole Then ApplyHole(field, value)
        ElseIf field Is heightField Then
            If value <= 0 OrElse (wall IsNot Nothing AndAlso Math.Abs(wall.Height - value) < 0.0001) Then Return
            ApplyWall(Sub(one) one.Height = value, Sub() sheetHeight = value)
        ElseIf field Is angleField Then
            If value < 1 OrElse value > 180 Then
                Say("Painde nurk peab olema 1 kuni 180 kraadi.")
                FillSheetPanel(True)
                Return
            End If
            If thing.Kind = Chosen.Mark Then
                If Math.Abs(pickedHit.Sheet.Part.Marks(thing.Id).Angle - value) > 0.0001 Then ApplyMark(value, Nothing)
                Return
            End If
            If Math.Abs(If(wall Is Nothing, sheetAngle, wall.Angle) - value) < 0.0001 Then Return
            ApplyWall(Sub(one) one.Angle = value, Sub() sheetAngle = value)
        ElseIf field Is bendRadiusField Then
            If value <= 0 Then Return
            If thing.Kind = Chosen.Mark Then
                If Math.Abs(pickedHit.Sheet.Part.Marks(thing.Id).Radius - value) > 0.0001 Then ApplyMark(Nothing, value)
            ElseIf wall IsNot Nothing AndAlso Math.Abs(wall.Radius - value) > 0.0001 Then
                ApplyWall(Sub(one) one.Radius = value, Sub() sheetRadius = value)
            End If
        ElseIf field Is startField Then
            If value < 0 OrElse Math.Abs(If(wall Is Nothing, sheetFromStart, wall.FromStart) - value) < 0.0001 Then Return
            ApplyWall(Sub(one) one.FromStart = value, Sub() sheetFromStart = value)
        ElseIf field Is endField Then
            If value < 0 OrElse Math.Abs(If(wall Is Nothing, sheetFromEnd, wall.FromEnd) - value) < 0.0001 Then Return
            ApplyWall(Sub(one) one.FromEnd = value, Sub() sheetFromEnd = value)
        End If
    End Sub
End Class
