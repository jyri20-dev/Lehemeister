Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.GeoObject
Imports DxfSorter.Bending

' 1.43.0: toru paneel lõuendi paremas servas. Kõik toru mõõdud on siin arvudena: ristlõige, pikkus, mõlema otsa lõige ja iga ava koht.
' Väli muudab toru kohe (Enter või järgmisele väljale minek); klõps toru otsal või aval toob selle andmed siia.
Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>Toru, mille andmed paneelil on; Nothing: paneel kirjeldab järgmist uut toru.</summary>
    Private currentTube As IGeoObject
    Private lastRound As TubePart = TubePart.Round(60.3, 3, 500)
    Private lastBox As TubePart = TubePart.Box(60, 40, 3, 500)
    Private nextTube As TubePart = TubePart.Round(60.3, 3, 500)

    Private NotInheritable Class PanelRow
        Public Caption As Label
        Public Field As Control
        Public Shown As Func(Of TubePart, Boolean)
        Public Title As Boolean
        Public Wide As Boolean
    End Class

    Private ReadOnly tubePanel As New Panel With {.Dock = DockStyle.Right, .Width = 236, .Visible = False, .AutoScroll = True}
    Private ReadOnly tubeRows As New List(Of PanelRow)
    Private ReadOnly tubeSizeBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDown, .TabStop = False}
    Private ReadOnly tubeCornerField As New TextBox With {.TabStop = False}
    Private ReadOnly tubeLengthField As New TextBox With {.TabStop = False}
    Private ReadOnly tubeMetalBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly tubeSideBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly tubeCutBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly tubeCutAngle As New TextBox With {.TabStop = False}
    Private ReadOnly tubeMateField As New TextBox With {.TabStop = False}
    Private ReadOnly tubeLeanField As New TextBox With {.TabStop = False}
    Private ReadOnly tubeCutTurn As New TextBox With {.TabStop = False}
    Private ReadOnly tubeCutShift As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .TabStop = False}
    Private ReadOnly tubeHoleX As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleTurn As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleShift As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleLong As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleWide As New TextBox With {.TabStop = False}
    Private ReadOnly tubeHoleBoth As New CheckBox With {.AutoSize = False, .Text = "Läbi mõlema seina", .TabStop = False}
    Private ReadOnly tubeFacts As New Label With {.AutoSize = False}
    Private tubeSideAtFinish As Boolean
    Private tubeHoleIndex As Integer
    Private tubeLayout As String = ""
    ' Mida paneel väljale kirjutas: puutumata väljalt lahkumine ei tohi toru muuta (väljal on arv kolme kohani).
    Private ReadOnly tubeWritten As New Dictionary(Of Control, String)

    Private Sub BuildTubePanel()
        Dim title = Sub(text As String, shown As Func(Of TubePart, Boolean))
                        Dim label As New Label With {.AutoSize = False, .Text = DxfSorter.UiText.Translate(text)}
                        tubePanel.Controls.Add(label)
                        tubeRows.Add(New PanelRow With {.Caption = label, .Title = True, .Shown = shown})
                    End Sub
        Dim row = Sub(caption As String, field As Control, shown As Func(Of TubePart, Boolean), wide As Boolean)
                      Dim label As New Label With {.AutoSize = False, .Text = DxfSorter.UiText.Translate(caption), .TextAlign = ContentAlignment.MiddleLeft}
                      tubePanel.Controls.Add(label)
                      tubePanel.Controls.Add(field)
                      tubeRows.Add(New PanelRow With {.Caption = label, .Field = field, .Shown = shown, .Wide = wide})
                  End Sub
        Dim always = Function(part As TubePart) True
        Dim placed = Function(part As TubePart) CurrentTubeBody() IsNot Nothing
        Dim cut = Function(kind As TubeEndKind) Function(part As TubePart) placed(part) AndAlso ShownCut(part).Kind = kind
        Dim hole = Function(part As TubePart) placed(part) AndAlso part.Holes.Count > 0
        title("Toru", always)
        row("Mõõt", tubeSizeBox, always, True)
        row("Nurga raadius", tubeCornerField, Function(part) part.Shape = TubeShape.Box, False)
        row("Pikkus", tubeLengthField, placed, False)
        row("Materjal", tubeMetalBox, always, True)
        title("Toru ots", placed)
        row("Ots", tubeSideBox, placed, True)
        row("Lõige", tubeCutBox, placed, True)
        row("Lõike nurk", tubeCutAngle, cut(TubeEndKind.Miter), False)
        row("Teine toru Ø", tubeMateField, cut(TubeEndKind.Saddle), False)
        row("Telgede nurk", tubeLeanField, cut(TubeEndKind.Saddle), False)
        row("Suund (0 = üles)", tubeCutTurn, Function(part) placed(part) AndAlso ShownCut(part).Kind <> TubeEndKind.Straight, False)
        row("Telje nihe", tubeCutShift, cut(TubeEndKind.Saddle), False)
        title("Toru ava", hole)
        row("Ava nr", tubeHoleBox, hole, True)
        row("Kaugus algusest", tubeHoleX, hole, False)
        row("Suund (0 = üles)", tubeHoleTurn, hole, False)
        row("Nihe keskjoonest", tubeHoleShift, hole, False)
        row("Läbimõõt", tubeHoleLong, hole, False)
        row("Laius risti", tubeHoleWide, Function(part) hole(part) AndAlso ShownHole(part).Kind <> TubeHoleKind.Round, False)
        tubeHoleBoth.Text = DxfSorter.UiText.Translate(tubeHoleBoth.Text)
        tubePanel.Controls.Add(tubeHoleBoth)
        tubeRows.Add(New PanelRow With {.Field = tubeHoleBoth, .Shown = hole})
        title("Detail", always)
        tubePanel.Controls.Add(tubeFacts)
        tubeRows.Add(New PanelRow With {.Field = tubeFacts, .Shown = always})
        tubeSizeBox.Items.AddRange(CommonRoundTubes.Concat(CommonBoxTubes).Cast(Of Object)().ToArray())
        Dim fill = Sub(box As ComboBox, names As String()) box.Items.AddRange(names.Select(Function(text) DirectCast(DxfSorter.UiText.Translate(text), Object)).ToArray())
        fill(tubeMetalBox, {"Teras", "Roostevaba", "Alumiinium"})
        tubeMetalBox.SelectedIndex = 0
        fill(tubeSideBox, {"Algus", "Lõpp"})
        fill(tubeCutBox, {"Sirge ots", "Kaldlõige", "Sadul"})
        flatTips.SetToolTip(tubeSizeBox, DxfSorter.UiText.Translate("Ümartoru: läbimõõt × sein (60,3×3). Nelikanttoru: laius × kõrgus × sein (60×40×3). Vali nimekirjast või kirjuta oma."))
        flatTips.SetToolTip(tubeCornerField, DxfSorter.UiText.Translate("Välisnurga raadius. Tavaline külmvormitud nelikanttoru: 2 × sein; pressitud alumiiniumtoru: 0,1–0,5."))
        flatTips.SetToolTip(tubeLengthField, DxfSorter.UiText.Translate("Üldpikkus pikima serva järgi."))
        flatTips.SetToolTip(tubeCutAngle, DxfSorter.UiText.Translate("Nurk täisnurga all oleva otsa suhtes: 45 = geering."))
        For Each field In {tubeCutTurn, tubeHoleTurn}
            flatTips.SetToolTip(field, DxfSorter.UiText.Translate("Suund ümber toru: 0 = üles, 90 = paremale (vaadates toru algusest lõpu poole), 180 = alla."))
        Next
        flatTips.SetToolTip(tubeLeanField, DxfSorter.UiText.Translate("Nurk kahe toru telje vahel: 90 = risti."))
        AddHandler tubeSizeBox.SelectedIndexChanged, Sub() If Not fillingPanel Then BeginInvoke(Sub() ApplyTubeField(tubeSizeBox))
        AddHandler tubeMetalBox.SelectedIndexChanged, Sub() If Not fillingPanel Then ShowTubeFacts()
        AddHandler tubeSideBox.SelectedIndexChanged, Sub()
                                                         If fillingPanel Then Return
                                                         tubeSideAtFinish = tubeSideBox.SelectedIndex = 1
                                                         FillTubePanel(True)
                                                     End Sub
        AddHandler tubeCutBox.SelectedIndexChanged, Sub() If Not fillingPanel Then ApplyTubeField(tubeCutBox)
        AddHandler tubeHoleBox.SelectedIndexChanged, Sub()
                                                         If fillingPanel Then Return
                                                         tubeHoleIndex = Math.Max(0, tubeHoleBox.SelectedIndex)
                                                         MarkTubeHole()
                                                         FillTubePanel(True)
                                                     End Sub
        AddHandler tubeHoleBoth.CheckedChanged, Sub() If Not fillingPanel Then ApplyTubeField(tubeHoleBoth)
        For Each field In New Control() {tubeSizeBox, tubeCornerField, tubeLengthField, tubeCutAngle, tubeMateField, tubeLeanField, tubeCutTurn, tubeCutShift, tubeHoleX, tubeHoleTurn, tubeHoleShift, tubeHoleLong, tubeHoleWide}
            Dim now = field
            PickWholeOnClick(field)
            AddHandler field.Leave, Sub() ApplyTubeField(now)
            AddHandler field.KeyDown, Sub(sender, e)
                                          If e.KeyCode <> Keys.Enter AndAlso e.KeyCode <> Keys.Escape Then Return
                                          e.SuppressKeyPress = True
                                          If e.KeyCode = Keys.Escape Then FillTubePanel(True) Else ApplyTubeField(now)
                                          FocusCanvas()
                                      End Sub
        Next
        AddHandler tubePanel.SizeChanged, AddressOf FitPanel
        Controls.Add(tubePanel)
    End Sub

    ''' <summary>Paremal on toru paneel, kui avatud on sakk Toru, valitud on toru või mudelis on ainult torud; muidu lehe paneel.</summary>
    Private Sub ShowRightPanel()
        Dim tubeWanted = Not draftStyle AndAlso (ribbon.OpenTab = "Toru" OrElse (pickedHit.Found AndAlso pickedHit.Tube IsNot Nothing) OrElse
            (Not pickedHit.Found AndAlso ribbon.OpenTab <> "Leht" AndAlso Sheets().Count = 0 AndAlso Tubes().Count > 0))
        Dim sheetWanted = Not draftStyle AndAlso Not tubeWanted
        If sheetPanel.Visible <> sheetWanted Then sheetPanel.Visible = sheetWanted
        If tubePanel.Visible <> tubeWanted Then
            tubePanel.Visible = tubeWanted
            ' Äsja nähtavale tulnud paneeli taust joonistatakse üle.
            If tubeWanted Then tubePanel.Invalidate(True) Else sheetPanel.Invalidate(True)
        End If
        If tubeWanted Then FillTubePanel()
    End Sub

    Private Sub StyleTubePanel(strip As Color, ink As Color, paper As Color)
        tubePanel.Width = CInt(236 * Math.Max(1.0, DeviceDpi / 96.0))
        tubePanel.BackColor = strip
        tubeLayout = ""
        If Not draftStyle Then FillTubePanel()
    End Sub

    Private Function CurrentTubeBody() As TubeBody
        Return TubeOf(currentTube)
    End Function

    Private Function ShownCut(part As TubePart) As TubeEnd
        Return If(tubeSideAtFinish, part.EndCut, part.StartCut)
    End Function

    Private Function ShownHole(part As TubePart) As TubeHole
        Return part.Holes(Math.Min(tubeHoleIndex, part.Holes.Count - 1))
    End Function

    Private Sub KeepShape(part As TubePart)
        nextTube = part.Copy()
        nextTube.Holes.Clear()
        nextTube.StartCut = New TubeEnd
        nextTube.EndCut = New TubeEnd
        If part.Shape = TubeShape.Round Then lastRound = nextTube.Copy() Else lastBox = nextTube.Copy()
    End Sub

    ''' <summary>Tagasivõtmine või kustutamine: paneel näitab toru, mis mudelis päriselt on.</summary>
    Private Sub FollowTube()
        If draftStyle Then Return
        Dim found = Tubes()
        Dim wanted = currentTube
        If wanted IsNot Nothing AndAlso Not found.Any(Function(one) one.Item Is wanted) Then wanted = Nothing
        If wanted Is Nothing AndAlso found.Count = 1 AndAlso RunningSteps()?.Title <> "Ümartoru" AndAlso RunningSteps()?.Title <> "Nelikanttoru" Then wanted = found(0).Item
        If wanted Is currentTube Then Return
        currentTube = wanted
        If pickedHit.Found AndAlso pickedHit.Tube IsNot Nothing AndAlso Not found.Any(Function(one) one.Item Is pickedHit.Item) Then PickNothing()
        ShowRightPanel()
        FillTubePanel(True)
    End Sub

    Private Sub ArrangeTubePanel(part As TubePart)
        Dim shown = tubeRows.Select(Function(row) row.Shown(part)).ToList()
        Dim wanted = String.Concat(shown.Select(Function(one) If(one, "1", "0"))) & DeviceDpi.ToString(Globalization.CultureInfo.InvariantCulture)
        If wanted = tubeLayout Then Return
        tubeLayout = wanted
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Double) CInt(value * ratio)
        Dim strip = tubePanel.BackColor, wide = px(236) - px(20), y = px(8) + tubePanel.AutoScrollPosition.Y
        tubePanel.SuspendLayout()
        For index = 0 To tubeRows.Count - 1
            Dim row = tubeRows(index)
            If row.Caption IsNot Nothing Then row.Caption.Visible = shown(index)
            If row.Field IsNot Nothing Then row.Field.Visible = shown(index)
            If Not shown(index) Then Continue For
            If row.Title Then
                If index > 0 Then y += px(8)
                row.Caption.Font = promptBoldFont : row.Caption.ForeColor = panelInk : row.Caption.BackColor = strip
                row.Caption.SetBounds(px(10), y, wide, px(22))
                y += px(25)
            ElseIf row.Field Is tubeFacts Then
                tubeFacts.Font = noteFont
                tubeFacts.ForeColor = If(AppTheme.Dark, Color.FromArgb(160, 172, 188), Color.FromArgb(92, 102, 116))
                tubeFacts.BackColor = strip
                tubeFacts.SetBounds(px(10), y, wide, px(110))
                y += px(116)
            ElseIf row.Caption Is Nothing Then
                row.Field.Font = promptFont : row.Field.ForeColor = panelInk : row.Field.BackColor = strip
                row.Field.SetBounds(px(10), y, wide, px(24))
                y += px(28)
            Else
                row.Caption.Font = promptFont : row.Field.Font = promptFont
                row.Caption.ForeColor = panelInk : row.Caption.BackColor = strip
                row.Field.ForeColor = panelInk : row.Field.BackColor = panelPaper
                Dim room = px(If(row.Wide, 136, 84))
                row.Caption.SetBounds(px(10), y, wide - room - px(4), px(25))
                row.Field.SetBounds(px(10) + wide - room, y, room, px(25))
                y += px(29)
            End If
        Next
        tubePanel.Tag = New Size(px(236), y - tubePanel.AutoScrollPosition.Y)
        FitPanel(tubePanel, EventArgs.Empty)
        tubePanel.ResumeLayout()
    End Sub

    ' Väli, kus kasutaja parajasti trükib, jääb puutumata; all: ka see (Enter või Esc on vajutatud).
    Private Sub FillTubePanel(Optional all As Boolean = False)
        If draftStyle OrElse fillingPanel Then Return
        Dim body = CurrentTubeBody()
        Dim part = If(body Is Nothing, nextTube, body.Tube.Part)
        fillingPanel = True
        Try
            Dim number = Function(value As Double) value.ToString("0.###", Globalization.CultureInfo.CurrentCulture)
            Dim write = Sub(field As Control, text As String)
                            If Not all AndAlso field.Focused Then Return
                            If field.Text <> text Then field.Text = text
                            tubeWritten(field) = text
                        End Sub
            If pickedHit.Found AndAlso pickedHit.Tube Is body AndAlso body IsNot Nothing Then
                Select Case pickedHit.Piece.Tube.Face
                    Case TubeFace.StartEnd : tubeSideAtFinish = False
                    Case TubeFace.FinishEnd : tubeSideAtFinish = True
                    Case TubeFace.Hole : tubeHoleIndex = pickedHit.Piece.Tube.Index
                End Select
            End If
            tubeHoleIndex = Math.Max(0, Math.Min(tubeHoleIndex, part.Holes.Count - 1))
            write(tubeSizeBox, part.Name.TrimStart("⌀"c))
            write(tubeCornerField, number(part.Corner))
            write(tubeLengthField, number(part.Length))
            tubeSideBox.SelectedIndex = If(tubeSideAtFinish, 1, 0)
            Dim cut = ShownCut(part)
            tubeCutBox.SelectedIndex = CInt(cut.Kind)
            write(tubeCutAngle, number(cut.Angle))
            write(tubeMateField, number(cut.MateDiameter))
            write(tubeLeanField, number(cut.MateAngle))
            write(tubeCutTurn, number(ShownTurn(cut.Turn)))
            write(tubeCutShift, number(cut.MateOffset))
            Dim names = part.Holes.Select(Function(one, index) (index + 1).ToString(Globalization.CultureInfo.CurrentCulture) & ": " & SizeOfHole(one)).ToList()
            If Not names.SequenceEqual(tubeHoleBox.Items.Cast(Of String)()) Then
                tubeHoleBox.Items.Clear()
                tubeHoleBox.Items.AddRange(names.Cast(Of Object)().ToArray())
            End If
            If part.Holes.Count > 0 Then
                Dim hole = ShownHole(part)
                tubeHoleBox.SelectedIndex = tubeHoleIndex
                write(tubeHoleX, number(hole.X))
                write(tubeHoleTurn, number(ShownTurn(hole.Turn)))
                write(tubeHoleShift, number(hole.Offset))
                write(tubeHoleLong, number(hole.Length))
                write(tubeHoleWide, number(hole.Width))
                tubeHoleBoth.Checked = hole.Through
                tubeRows.First(Function(row) row.Field Is tubeHoleLong).Caption.Text = DxfSorter.UiText.Translate(If(hole.Kind = TubeHoleKind.Round, "Läbimõõt", "Pikkus piki"))
            End If
            ArrangeTubePanel(part)
        Finally
            fillingPanel = False
        End Try
        ShowTubeFacts()
    End Sub

    Private Sub ShowTubeFacts()
        Dim body = CurrentTubeBody()
        If body Is Nothing Then
            Dim one = nextTube.Copy()
            one.Length = 1000
            Dim fault = one.Problem()
            tubeFacts.Text = If(fault <> "", "⚠ " & DxfSorter.UiText.Translate(fault), DxfSorter.UiText.Translate("Kaal") & ": " & (New TubeSection(one).WallArea() * TubeDensity() / 1000).ToString("0.00", Globalization.CultureInfo.CurrentCulture) & " kg/m")
            Return
        End If
        Dim part = body.Tube.Part, section As New TubeSection(part), culture = Globalization.CultureInfo.CurrentCulture
        Dim outside = section.Outer.Sum(Function(piece) piece.Extent) * part.Length / 1000000
        tubeFacts.Text = DxfSorter.UiText.Translate("Toru") & ": " & part.Name & "   L " & part.Length.ToString("0.##", culture) & Environment.NewLine &
            DxfSorter.UiText.Translate("Lühim külg") & ": " & section.ShortestLength().ToString("0.0", culture) & " mm" & Environment.NewLine &
            DxfSorter.UiText.Translate("Ümbermõõt") & ": " & section.Outer.Sum(Function(piece) piece.Extent).ToString("0.0", culture) & " mm" & Environment.NewLine &
            DxfSorter.UiText.Translate("Kaal") & ": " & (section.Volume() * TubeDensity() / 1000000).ToString("0.00", culture) & " kg" & Environment.NewLine &
            DxfSorter.UiText.Translate("Välispind") & ": " & outside.ToString("0.000", culture) & " m²   " & DxfSorter.UiText.Translate("avad") & ": " & part.Holes.Count.ToString(culture)
    End Sub

    Private Function TubeDensity() As Double
        Return {7.85, 7.9, 2.7}(Math.Max(0, tubeMetalBox.SelectedIndex))
    End Function

    ' Paneelilt valitud ava on ka mudelis oranž.
    Private Sub MarkTubeHole()
        Dim body = CurrentTubeBody()
        If body Is Nothing Then Return
        Dim piece = SceneOf(currentTube).Pieces.FirstOrDefault(Function(one) one.Tube.Face = TubeFace.Hole AndAlso one.Tube.Index = tubeHoleIndex)
        If piece Is Nothing Then Return
        scenePicked.Clear()
        scenePicked.Add(piece)
        Dim p = body.Mesh.Rims.First(Function(rim) rim.Hole = tubeHoleIndex).Points(0)
        pickedHit = New SceneHit With {.Found = True, .Item = currentTube, .Piece = piece, .Tube = body, .Place = Gp3(body.Tube.Place(p))}
        RefreshMarks()
    End Sub

    ''' <summary>Välja muudatus torule. Kui toru nii teha ei saa, öeldakse põhjus ja väljale tuleb endine arv tagasi.</summary>
    Private Sub ApplyTubeField(field As Control)
        If fillingPanel OrElse IsDisposed Then Return
        Dim was As String = Nothing
        If tubeWritten.TryGetValue(field, was) AndAlso was = field.Text Then Return
        Dim body = CurrentTubeBody()
        Dim part = If(body Is Nothing, nextTube, body.Tube.Part).Copy()
        Dim value As Double, known = field Is tubeSizeBox OrElse field Is tubeCutBox OrElse field Is tubeHoleBoth OrElse BendInput.TryNumber(field.Text, value)
        If Not known Then
            FillTubePanel(True)
            Return
        End If
        Dim tube = body?.Tube
        Select Case True
            Case field Is tubeSizeBox
                Dim shape As TubeShape, wide, tall, wall As Double
                If Not TryTubeSize(tubeSizeBox.Text, shape, wide, tall, wall) Then
                    Say("Toru mõõt: ümartoru 60,3×3 või nelikanttoru 60×40×3.")
                    FillTubePanel(True)
                    Return
                End If
                If shape = part.Shape AndAlso wide = part.Width AndAlso tall = part.Height AndAlso wall = part.Thickness Then
                    FillTubePanel(True)
                    Return
                End If
                If shape = TubeShape.Box AndAlso (part.Shape = TubeShape.Round OrElse wall <> part.Thickness) Then part.Corner = TubePart.UsualCorner(wall)
                If tube IsNot Nothing AndAlso Math.Abs(tube.Axis(2)) < 0.001 AndAlso Math.Abs(tube.Origin(2) - part.Height / 2) < 0.001 Then tube = tube.Moved(0, 0, (tall - part.Height) / 2)
                part.Shape = shape : part.Width = wide : part.Height = tall : part.Thickness = wall
            Case field Is tubeCornerField : part.Corner = value
            Case field Is tubeLengthField : part.Length = value
            Case field Is tubeCutBox
                Dim cut = ShownCut(part)
                cut.Kind = CType(Math.Max(0, tubeCutBox.SelectedIndex), TubeEndKind)
                If cut.Kind = TubeEndKind.Miter AndAlso cut.Angle = 0 Then cut.Angle = 45
                If cut.Kind = TubeEndKind.Saddle AndAlso cut.MateDiameter = 0 Then cut.MateDiameter = Math.Max(saddleSize.X, Math.Sqrt(part.Width * part.Width + part.Height * part.Height) * If(part.Shape = TubeShape.Box, 1, 0.7072))
            Case field Is tubeCutAngle : ShownCut(part).Angle = value
            Case field Is tubeMateField : ShownCut(part).MateDiameter = value
            Case field Is tubeLeanField : ShownCut(part).MateAngle = value
            Case field Is tubeCutTurn : ShownCut(part).Turn = InnerTurn(value)
            Case field Is tubeCutShift : ShownCut(part).MateOffset = value
            Case part.Holes.Count = 0 : Return
            Case field Is tubeHoleX : ShownHole(part).X = value
            Case field Is tubeHoleTurn : ShownHole(part).Turn = InnerTurn(value)
            Case field Is tubeHoleShift : ShownHole(part).Offset = value
            Case field Is tubeHoleLong : ShownHole(part).Length = value
            Case field Is tubeHoleWide : ShownHole(part).Width = value
            Case field Is tubeHoleBoth : ShownHole(part).Through = tubeHoleBoth.Checked
        End Select
        If body Is Nothing Then
            Dim probe = part.Copy()
            probe.Length = Math.Max(1000, 4 * Math.Max(part.Width, part.Height))
            Dim trouble = probe.Problem()
            If trouble <> "" Then
                Say(trouble)
                FillTubePanel(True)
                Return
            End If
            KeepShape(part)
            Dim running = RunningSteps()
            If running?.Current IsNot Nothing AndAlso running.Current.Lead <> "" AndAlso (running.Title = "Ümartoru" OrElse running.Title = "Nelikanttoru") Then
                running.Current.Lead = nextTube.Name
                StepShown(running)
            End If
        ElseIf part.ToText() <> body.Tube.Part.ToText() Then
            If PlaceTube(tube.WithPart(part), currentTube) Then KeepShape(part)
        End If
        FillTubePanel(True)
    End Sub
End Class
