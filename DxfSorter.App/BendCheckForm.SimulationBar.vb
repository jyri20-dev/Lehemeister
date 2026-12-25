Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

' 1.41.0 (Jüri 25.12.2026: "vaata ka bysofy kui võtad painutus detaili millisena seal näitab"): simulatsiooni esitusriba (lohista
' suvalisse kohta, kiirus) ja nupp "Näita": mis on pildil – pink, tööriistad, tagapiire, operaatori pool; pink läbipaistev või tihe.
Partial Friend Class BendCheckForm
    Private ReadOnly simScrub As New SimScrubBar With {.Visible = False}
    Private ReadOnly simShowButton As New Button With {.Text = "Näita ▾", .AutoSize = True, .Tag = "compact"}
    Private simOptions As New SceneOptions
    Private simShowMenu As ContextMenuStrip

    ' "Suur pilt" (F11): vasak veerg ja tulemuse kast peidetakse, 3D-vaade saab kogu akna. Otsus ja selle põhjus jäävad pildi alla ühele reale.
    Private ReadOnly bigPictureButton As New Button With {.Text = "Suur pilt", .AutoSize = True, .Tag = "compact"}
    Private ReadOnly bigVerdict As New Label With {.AutoSize = True, .Padding = New Padding(8, 4, 8, 4), .Margin = New Padding(0, 0, 8, 0)}
    Private ReadOnly bigReason As New Label With {.AutoSize = True, .Anchor = AnchorStyles.Left Or AnchorStyles.Right, .Margin = New Padding(0, 4, 0, 4)}
    Private ReadOnly bigBar As New TableLayoutPanel With {.ColumnCount = 2, .RowCount = 1, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Fill,
                                                          .Visible = False, .Margin = New Padding(0, 6, 0, 0)}
    Private bigPicture As Boolean
    ' Väike aken: valitud painde rida on peidus, et pilt mahuks (fitResultBar).
    Private tightView As Boolean
    ' Väli, kus kasutaja enne suurt pilti oli (tagasi tulles jätkab ta sealt).
    Private bigPictureReturn As Control
    ' Esitamise kiirus käib kella järgi: aeglasema pildi korral on samm pikem, kestus jääb samaks.
    Private ReadOnly simClock As New Stopwatch

    Private Function BuildBigBar() As Control
        bigBar.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        bigBar.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        bigBar.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        bigBar.Controls.Add(bigVerdict, 0, 0)
        bigBar.Controls.Add(bigReason, 1, 0)
        Return bigBar
    End Function

    ''' <summary>Eelmisest kaadrist möödunud aeg taimeri sammudes (1 = täpselt üks samm); pikk seisak ei hüppa üle painde.</summary>
    Private Function SimTickRatio() As Double
        Dim elapsed = simClock.ElapsedMilliseconds
        simClock.Restart()
        Return Math.Clamp(elapsed / simTimer.Interval, 0.25, 6)
    End Function

    ''' <summary>F11 avab ja sulgeb suure pildi, Esc sulgeb. Põhiaken annab klahvi edasi ka siis, kui fookus on tema nupul.</summary>
    Friend Function BigPictureKey(keyData As Keys) As Boolean
        If keyData = Keys.Escape Then
            If Not bigPicture Then Return False
            ' Pooleli lõik ja lahtine valikuloend võtavad Esc endale.
            If inputMode = "sketch" AndAlso sketchCanvas.HasPendingSegment Then Return False
            Dim picker = TryCast(ActiveEditorControl(), ComboBox)
            If picker IsNot Nothing AndAlso picker.DroppedDown Then Return False
        ElseIf keyData <> Keys.F11 Then
            Return False
        End If
        bigPictureButton.PerformClick()
        Return True
    End Function

    ' Peidetud väli ei tohi fookust hoida (Enter vajutaks nähtamatut nuppu).
    Private Sub FocusAfterBigPicture()
        If Not bigPicture AndAlso bigPictureReturn IsNot Nothing AndAlso bigPictureReturn.CanSelect Then
            bigPictureReturn.Select()
            Return
        End If
        For Each view In New Control() {simCanvas, canvas3D, flatCanvas, sketchCanvas, protocolGrid}
            If Not view.CanSelect Then Continue For
            view.Select()
            Return
        Next
    End Sub

    Private Sub ShowBigVerdict()
        bigVerdict.Text = summaryVerdict.Text
        bigVerdict.ForeColor = summaryVerdict.ForeColor
        bigVerdict.BackColor = summaryVerdict.BackColor
        bigReason.Text = summaryReason.Text
        bigReason.ForeColor = summaryReason.ForeColor
        bigReason.Font = summaryReason.Font
        bigBar.Visible = bigPicture AndAlso summaryVerdict.Text.Trim() <> ""
    End Sub

    Private Sub BuildSimulationBar()
        AddHandler summaryVerdict.TextChanged, Sub() ShowBigVerdict()
        AddHandler summaryVerdict.BackColorChanged, Sub() ShowBigVerdict()
        AddHandler summaryReason.TextChanged, Sub() ShowBigVerdict()
        AddHandler summaryReason.ForeColorChanged, Sub() ShowBigVerdict()
        AddHandler summaryReason.FontChanged, Sub() ShowBigVerdict()
        simCanvas.IsPlaying = Function() simTimer.Enabled
        Dim barHints As New ToolTip
        barHints.SetTipText(bigPictureButton, "Pilt üle kogu akna (F11). Esc toob tagasi.")
        barHints.SetTipText(simShowButton, "Mis on pildil: pink, tööriistad, tagapiire, põrand. Takistav osa on alati näha.")
        barHints.SetTipText(simScrub, "Lohista: painutamine liigub valitud kohta. Paremal on esitamise kiirus.")
        AddHandler Disposed, Sub() barHints.Dispose()
        LoadSimOptions()
        simCanvas.SetOptions(simOptions)
        AddHandler simShowButton.Click, AddressOf OpenSimShowMenu
        AddHandler simScrub.Scrubbed, AddressOf ScrubSimulation
        AddHandler Disposed, Sub() simShowMenu?.Dispose()
    End Sub

    Private Sub OpenSimShowMenu(sender As Object, args As EventArgs)
        simShowMenu?.Dispose()
        Dim menu As New ContextMenuStrip
        simShowMenu = menu
        Dim add = Sub(caption As String, checked As Boolean, change As Action(Of SceneOptions))
                      Dim item As New ToolStripMenuItem(UiText.Translate(caption)) With {.Checked = checked}
                      AddHandler item.Click, Sub()
                                                 Dim changed = simOptions.Copy()
                                                 change(changed)
                                                 ApplySimOptions(changed)
                                             End Sub
                      menu.Items.Add(item)
                  End Sub
        add("Pink (tala ja laud)", simOptions.Press, Sub(o) o.Press = Not o.Press)
        add("Tööriistad", simOptions.Tools, Sub(o) o.Tools = Not o.Tools)
        add("Tagapiire", simOptions.Gauge, Sub(o) o.Gauge = Not o.Gauge)
        add("Põrand ja operaatori pool", simOptions.Guides, Sub(o) o.Guides = Not o.Guides)
        menu.Items.Add(New ToolStripSeparator)
        add("Tööriistad läbipaistvad", simOptions.ClearTools, Sub(o) o.ClearTools = Not o.ClearTools)
        add("Pink läbipaistev", Not simOptions.SolidPress, Sub(o) o.SolidPress = Not o.SolidPress)
        menu.Items.Add(New ToolStripSeparator)
        Dim onlyPart = Not simOptions.Press AndAlso Not simOptions.Tools AndAlso Not simOptions.Gauge AndAlso Not simOptions.Guides
        add("Ainult detail", onlyPart, Sub(o)
                                           o.Press = onlyPart : o.Tools = onlyPart : o.Gauge = onlyPart : o.Guides = onlyPart
                                       End Sub)
        menu.Show(simShowButton, New Point(0, simShowButton.Height))
    End Sub

    Private Sub ApplySimOptions(changed As SceneOptions)
        If changed.Same(simOptions) Then Return
        simOptions = changed
        simCanvas.SetOptions(simOptions)
        SaveSimOptions()
        If currentView = "sim" AndAlso Not IsDrawingSimMode() Then DrawSimulation()
    End Sub

    Private ReadOnly Property SimOptionsFile As String
        Get
            Return Path.Combine(Path.GetDirectoryName(settingsFile), "simulatsiooni-vaade.txt")
        End Get
    End Property

    Private Sub LoadSimOptions()
        Try
            If Not File.Exists(SimOptionsFile) Then Return
            Dim hidden = File.ReadAllText(SimOptionsFile).Split({" "c, ChrW(13), ChrW(10)}, StringSplitOptions.RemoveEmptyEntries)
            simOptions = New SceneOptions With {.Press = Not hidden.Contains("pink"), .Tools = Not hidden.Contains("riistad"), .Gauge = Not hidden.Contains("piire"),
                                                .Guides = Not hidden.Contains("porand"), .SolidPress = hidden.Contains("tihe"), .ClearTools = Not hidden.Contains("terased")}
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.Record("Simulatsiooni vaate valikud", ex)
        End Try
    End Sub

    ' Failis on peidetud osad (ja "tihe"); tühi = kõik näha.
    Private Sub SaveSimOptions()
        Try
            Dim words = {If(simOptions.Press, "", "pink"), If(simOptions.Tools, "", "riistad"), If(simOptions.Gauge, "", "piire"),
                         If(simOptions.Guides, "", "porand"), If(simOptions.SolidPress, "tihe", ""), If(simOptions.ClearTools, "", "terased")}
            File.WriteAllText(SimOptionsFile, String.Join(" ", words.Where(Function(word) word <> "")))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.Record("Simulatsiooni vaate valikud", ex)
        End Try
    End Sub

    ''' <summary>Esitusriba praeguse oleku järgi: mitu painet, kus ollakse ja mis nurk on.</summary>
    Private Sub UpdateScrubBar()
        Dim segments = 0, at = 0.0, caption = "", stuck = False
        If currentView = "sim" Then
            If IsDrawingSimMode() Then
                If drawingSimSteps IsNot Nothing AndAlso drawingSimOrder IsNot Nothing AndAlso drawingSimSteps.Count > 0 Then
                    segments = drawingSimSteps.Count
                    Dim index = Math.Clamp(drawingSimIndex, 0, segments - 1), part = Math.Clamp(drawingSimFraction, 0, 1)
                    at = index + part
                    Dim row = drawingSimOrder(index)
                    Dim angle = If(HasStepFold(), stepShop.Bends(row).Angle, lastFlatMarks(row).Angle)
                    caption = ScrubCaption(row, angle * part, angle)
                End If
            ElseIf HasPressScene() Then
                stuck = Not simPlan.Feasible AndAlso simPlan.Failures.Count > 0
                segments = simPlan.Steps.Count + If(stuck, 1, 0)
                Dim index = Math.Clamp(simIndex, 0, segments - 1)
                Dim atFailure = index >= simPlan.Steps.Count
                If atFailure Then
                    Dim part = Math.Clamp(simFraction, 0, 1), failure = simPlan.Failures(0)
                    at = index + part
                    caption = ScrubCaption(failure.BendIndex, failure.Angle * part, SimBendAngle(failure.BendIndex))
                Else
                    Dim part = If(inputMode = "tray", Math.Clamp(simFraction, 0, 1), BendSequence.SequenceBendProgress(simFraction)), planned = simPlan.Steps(index)
                    at = index + part
                    caption = ScrubCaption(planned.BendIndex, planned.Angle * part, planned.Angle)
                End If
            End If
        End If
        simScrub.ShowPosition(segments, stuck, at, caption)
        If simScrub.Visible <> (segments > 0) Then simScrub.Visible = segments > 0
    End Sub

    Private Function SimBendAngle(bend As Integer) As Double
        If inputMode <> "tray" AndAlso current IsNot Nothing AndAlso bend >= 0 AndAlso bend < current.BendCount Then Return current.Angles(bend)
        Return Double.NaN
    End Function

    ' Karbi painetel on oma nimed (PL1 paine A), need on järjekorra ribal; siin ainult nurk.
    Private Function ScrubCaption(row As Integer, angle As Double, full As Double) As String
        Return If(inputMode = "tray", "", "P" & (row + 1).ToString(CultureInfo.InvariantCulture) & " · ") & angle.ToString("0", CultureInfo.CurrentCulture) & "°" &
            If(Double.IsNaN(full), "", " / " & full.ToString("0.#", CultureInfo.CurrentCulture) & "°")
    End Function

    ' Lohistamine ribal: esitus peatub, pilt läheb valitud kohta.
    Private Sub ScrubSimulation(position As Double)
        simTimer.Stop()
        simPlayButton.Text = "▶ Esita"
        If currentView <> "sim" OrElse simScrub.SegmentCount = 0 Then Return
        Dim index = Math.Min(CInt(Math.Floor(position)), simScrub.SegmentCount - 1)
        Dim part = position - index
        ' Täisarv = eelmise painde lõpp, mitte järgmise algus.
        If part = 0 AndAlso index > 0 Then
            index -= 1
            part = 1
        End If
        If IsDrawingSimMode() Then
            drawingSimIndex = index
            drawingSimFraction = part
            DrawDrawingSim()
        Else
            simIndex = index
            simFraction = If(inputMode = "tray" OrElse (simPlan IsNot Nothing AndAlso index >= simPlan.Steps.Count), part, BendSequence.SequencePhaseOf(part))
            DrawSimulation()
        End If
    End Sub

    ' "Esita": lõpus olles algusest, muidu samast kohast edasi.
    Private Function SimAtEnd() As Boolean
        If simPlan Is Nothing Then Return True
        Dim last = simPlan.Steps.Count - If(simPlan.Feasible OrElse simPlan.Failures.Count = 0, 1, 0)
        Return simIndex > last OrElse (simIndex = last AndAlso simFraction >= 1)
    End Function
End Class
