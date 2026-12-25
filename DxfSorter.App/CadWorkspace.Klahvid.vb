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

    Private Function HandleCadKey(keyData As Keys) As Boolean
        Dim plain = keyData And Keys.KeyCode
        ' Käsurida (2D): Enter = OK, Ctrl+Enter = Kõik (või kogu joonis vaatesse), nool üles ja alla = varem sisestatud väärtused.
        If LineInput() Then
            Dim steps = RunningSteps()
            Dim typing2D = TypeOf FocusedLeaf(Me) Is ComboBox OrElse copiesBox.ContainsFocus OrElse sheetPanel.ContainsFocus OrElse importPanel.ContainsFocus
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
