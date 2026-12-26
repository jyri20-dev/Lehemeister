Imports System.Windows.Forms

' 1.27.3: klahvid Joonestuses. CADability oma aknas (CadForm) saadab aken klahvid Esc, Delete, Enter ja Tab käimasolevale käsule;
' meie kasutame ainult selle sisemist osa (CadControl), mis seda ei tee – pilves pärisaknas proovitud: Esc ei lõpetanud joone käsku
' (olekuriba lubas "Esc katkestab") ja Delete ei kustutanud valitud joont. Siin tehakse sama, mida CadForm teeb, ja lisaks tavalised
' kiirklahvid: Ctrl+Z tagasi, Ctrl+Y uuesti, Ctrl+A vali kõik, Ctrl+C / Ctrl+X / Ctrl+V kopeeri, lõika ja kleebi.
Partial Friend NotInheritable Class CadWorkspace

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If cad IsNot Nothing AndAlso Visible Then
            Try
                If HandleCadKey(keyData) Then Return True
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Joonestus: klahv", ex.Message)
            End Try
        End If
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Private Shared Function FocusedLeaf(root As Control) As Control
        For Each child As Control In root.Controls
            If child.ContainsFocus Then Return FocusedLeaf(child)
        Next
        Return If(root.Focused, root, Nothing)
    End Function

    ''' <summary>1.43.0: paremal paneelil (leht, toru, import) on kursor väljal.</summary>
    Private Function PanelTyping() As Panel
        Return {partBar, sheetPanel, tubePanel, importPanel}.FirstOrDefault(Function(one) one.Visible AndAlso one.ContainsFocus)
    End Function

    ''' <summary>Lint, lõuend ja klahvid võtavad enne pooleli välja arvesse: muidu läheks tööle või faili vana mõõt.
    ''' False: väljal oli mõõt, mida detail ei luba (põhjus on käsureal).</summary>
    Private Function CommitPanel() As Boolean
        If PanelTyping() Is Nothing Then Return True
        Refused = False
        FocusCanvas()
        Return Not Refused
    End Function

    ' Tab liigub paneeli järgmisele nähtavale väljale (Shift+Tab eelmisele); lahkumine kinnitab väärtuse.
    Private Shared Sub NextField(panel As Panel, back As Boolean)
        Dim list = Function() panel.Controls.Cast(Of Control)().Where(Function(one) one.Visible AndAlso one.Enabled AndAlso (TypeOf one Is TextBoxBase OrElse TypeOf one Is ComboBox)).OrderBy(Function(one) one.Top).ThenBy(Function(one) one.Left).ToList()
        Dim fields = list(), at = fields.FindIndex(Function(one) one.ContainsFocus)
        If fields.Count = 0 Then Return
        Dim target = fields(((at + If(back, -1, 1)) Mod fields.Count + fields.Count) Mod fields.Count)
        target.Focus()
        ' Lahkumine võis detaili uuesti ehitada ja sihtvälja hetkeks peita (valitud sein või ava): siis läheb kursor sinna uuesti.
        If Not target.ContainsFocus AndAlso target.Visible Then target.Focus()
        TryCast(target, TextBoxBase)?.SelectAll()
    End Sub

    Private Function HandleCadKey(keyData As Keys) As Boolean
        Dim plain = keyData And Keys.KeyCode
        ' 1.43.0: paneeli väljal kuuluvad Enter, Esc ja Tab väljale. Enne võttis need CADability ja trükitud mõõt jäi rakendamata.
        Dim panel = PanelTyping()
        If panel IsNot Nothing AndAlso (keyData = Keys.Enter OrElse keyData = Keys.Escape OrElse keyData = Keys.Tab OrElse keyData = (Keys.Shift Or Keys.Tab)) Then
            If keyData = Keys.Enter OrElse keyData = Keys.Escape OrElse panel Is importPanel Then Return False
            NextField(panel, (keyData And Keys.Shift) = Keys.Shift)
            Return True
        End If
        ' Ctrl+A väljal valib välja teksti, mitte joonise.
        If panel IsNot Nothing AndAlso keyData = (Keys.Control Or Keys.A) AndAlso (TypeOf FocusedLeaf(Me) Is TextBoxBase OrElse TypeOf FocusedLeaf(Me) Is ComboBox) Then
            PickWhole(FocusedLeaf(Me), True)
            Return True
        End If
        ' 1.44.0: loendi (materjal, paksus, kiht …) nooled valivad loendist. Enne võttis need CADability ja loend ei liikunud.
        If (keyData = Keys.Up OrElse keyData = Keys.Down OrElse keyData = Keys.PageUp OrElse keyData = Keys.PageDown OrElse keyData = Keys.F4 OrElse keyData = (Keys.Alt Or Keys.Down)) AndAlso
            TypeOf FocusedLeaf(Me) Is ComboBox Then Return False
        ' Käsurida (2D): Enter = OK, Ctrl+Enter = Kõik (või kogu joonis vaatesse), nool üles ja alla = varem sisestatud väärtused.
        If LineInput() Then
            Dim steps = RunningSteps()
            Dim typing2D = TypeOf FocusedLeaf(Me) Is ComboBox OrElse copiesBox.ContainsFocus OrElse sheetPanel.ContainsFocus OrElse tubePanel.ContainsFocus OrElse importPanel.ContainsFocus
            If keyData = (Keys.Control Or Keys.Enter) Then
                If steps IsNot Nothing AndAlso steps.CanTakeAll Then steps.TakeAll() Else SendCommand("MenuId.Zoom.Total")
                Return True
            End If
            If keyData = Keys.F5 Then
                SendCommand("MenuId.Repaint")
                Return True
            End If
            If keyData = Keys.Enter AndAlso Not typing2D AndAlso (exactBox.Focused OrElse steps IsNot Nothing) Then
                ApplyExact()
                Return True
            End If
            If copiesBox.ContainsFocus AndAlso keyData = Keys.Enter Then
                FocusCanvas()
                Return True
            End If
            If steps IsNot Nothing AndAlso Not typing2D AndAlso (keyData = Keys.Up OrElse keyData = Keys.Down) Then
                exactBox.Focus()
                WalkTyped(keyData = Keys.Up)
                Return True
            End If
            If steps IsNot Nothing AndAlso Not exactBox.Focused AndAlso keyData = Keys.Back AndAlso exactBox.TextLength > 0 Then
                exactBox.Focus()
                exactBox.Text = exactBox.Text.Substring(0, exactBox.TextLength - 1)
                exactBox.SelectionStart = exactBox.TextLength
                Return True
            End If
        End If
        If exactBox.Focused AndAlso Not (exactBox.TextLength = 0 AndAlso (keyData = (Keys.Control Or Keys.Z) OrElse keyData = (Keys.Control Or Keys.Y))) Then Return False
        Dim leaf = FocusedLeaf(Me)
        ' Kui kasutaja trükib arvu sisestusväljale, jäävad Delete ja kiirklahvid tekstikastile.
        Dim typing = cad.PropertiesExplorer.EntryWithTextBox IsNot Nothing OrElse (TypeOf leaf Is TextBoxBase AndAlso leaf IsNot exactBox) OrElse TypeOf leaf Is ComboBox
        If Not typing Then
            Dim shortcut As String = Nothing
            Select Case keyData
                Case Keys.Control Or Keys.Z : shortcut = "Edit.Undo"
                Case Keys.Control Or Keys.Y : shortcut = "Edit.Redo"
                Case Keys.Control Or Keys.A : shortcut = "Edit.SelectAll"
                Case Keys.Control Or Keys.C : shortcut = "Edit.Copy"
                Case Keys.Control Or Keys.X : shortcut = "Edit.Cut"
                Case Keys.Control Or Keys.V : shortcut = "Edit.Paste"
            End Select
            If shortcut IsNot Nothing AndAlso shortcut <> "Edit.Undo" AndAlso shortcut <> "Edit.Redo" AndAlso ShortcutOnBodies(shortcut) Then Return True
            If shortcut IsNot Nothing Then
                Dim kept = RunningSteps()
                ' Tagasivõtmine käsu ajal ei lõpeta käsku; muu kiirklahv (kopeeri, kleebi, vali kõik) lõpetab selle enne.
                If kept IsNot Nothing AndAlso shortcut <> "Edit.Undo" AndAlso shortcut <> "Edit.Redo" Then
                    StopCommand()
                    kept = Nothing
                End If
                If shortcut = "Edit.Cut" AndAlso draftStyle Then
                    RunCommand("Edit.Copy")
                    EraseSelected()
                Else
                    RunCommand(shortcut)
                End If
                If kept IsNot Nothing AndAlso RunningSteps() Is kept Then ResumeSteps(kept)
                If shortcut = "Edit.SelectAll" AndAlso draftStyle Then LeaveGuidesOut()
                lastStructureCount = -1
                Return True
            End If
        End If
        Dim wanted = (plain >= Keys.F1 AndAlso plain <= Keys.F24) OrElse plain = Keys.Escape OrElse plain = Keys.Up OrElse plain = Keys.Down OrElse
                     plain = Keys.Tab OrElse plain = Keys.Enter OrElse (keyData And Keys.Control) = Keys.Control OrElse (keyData And Keys.Alt) = Keys.Alt
        If Not typing AndAlso plain = Keys.Delete Then
            If Not draftStyle AndAlso RunningSteps() Is Nothing AndAlso scenePicked.Count > 0 Then
                RemovePicked()
                Return True
            End If
            ' 2D: valitud ümarduse või sälgu kustutamisel taastub nurk nagu käsuga Kustuta.
            If draftStyle AndAlso RunningSteps() Is Nothing AndAlso SelectedObjects().Count > 0 Then
                EraseSelected()
                Return True
            End If
            wanted = True
        End If
        If Not wanted Then Return False
        Dim pressed As New CADability.Substitutes.KeyEventArgs(CType(CInt(keyData), CADability.Substitutes.Keys))
        ' Lõuendilt tulnud klahvi on CadControl sisestusväljadele juba pakkunud; vasaku paneeli väljadelt tulnud klahvi pakume siin.
        If Not cad.ContainsFocus Then
            cad.PropertiesExplorer.PreProcessKeyDown(pressed)
            If pressed.Handled Then Return True
        End If
        cad.CadFrame.PreProcessKeyDown(pressed)
        If pressed.Handled Then
            lastStateCheck = Date.MinValue
            lastStructureCount = -1
        End If
        Return pressed.Handled
    End Function
End Class
