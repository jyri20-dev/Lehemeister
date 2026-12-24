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
        ' Täpse sisestuse rida: Enter annab väärtuse käsule; teised klahvid jäävad tekstikastile.
        If exactBox.Focused Then
            If keyData = Keys.Enter Then
                ApplyExact()
                Return True
            End If
            Return False
        End If
        Dim leaf = FocusedLeaf(Me)
        ' Kui kasutaja trükib arvu sisestusväljale, jäävad Delete ja kiirklahvid tekstikastile.
        Dim typing = cad.PropertiesExplorer.EntryWithTextBox IsNot Nothing OrElse TypeOf leaf Is TextBoxBase OrElse TypeOf leaf Is ComboBox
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
                RunCommand(shortcut)
                lastStructureCount = -1
                Return True
            End If
        End If
        Dim wanted = (plain >= Keys.F1 AndAlso plain <= Keys.F24) OrElse plain = Keys.Escape OrElse plain = Keys.Up OrElse plain = Keys.Down OrElse
                     plain = Keys.Tab OrElse plain = Keys.Enter OrElse (keyData And Keys.Control) = Keys.Control OrElse (keyData And Keys.Alt) = Keys.Alt
        If Not typing AndAlso plain = Keys.Delete Then wanted = True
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
