Imports System.Runtime.CompilerServices
Imports System.Windows.Forms

' 1.13.47: akende tekstid valitud keelde (DxfSorter.UiText, tõlkefail Core/Localization/tolked.csv). Kutsutakse AppTheme.Apply lõpus.
' Tõlgitakse nähtavad sildid, nupud, linnukesed, raadionupud, rühmad, vahelehed, tööriista- ja olekuribad ning tabeli päised;
' sisestusväljad, valikuloendid ja joonised mitte. Hiljem lisatud juhtelemendid (ControlAdded) ja muutunud tekstid (TextChanged)
' tõlgitakse samuti. Eesti keeles ei tehta midagi. Kohtspikrid ja teateaknad tulevad järgmises etapis.
Friend Module UiTranslate
    Private ReadOnly seen As New ConditionalWeakTable(Of Object, Object)()
    Private ReadOnly marker As New Object()
    Private updating As Boolean

    Friend Sub Attach(form As Form)
        If DxfSorter.UiText.Language = "et" OrElse form Is Nothing Then Return
        Hook(form)
    End Sub

    Private Function FirstTime(item As Object) As Boolean
        Dim existing As Object = Nothing
        If seen.TryGetValue(item, existing) Then Return False
        seen.Add(item, marker)
        Return True
    End Function

    Private Function Translatable(control As Control) As Boolean
        Return TypeOf control Is Form OrElse TypeOf control Is Label OrElse TypeOf control Is ButtonBase OrElse
            TypeOf control Is GroupBox OrElse TypeOf control Is TabPage
    End Function

    Private Sub Hook(control As Control)
        If control Is Nothing OrElse Not FirstTime(control) Then Return
        If Translatable(control) Then
            Apply(control)
            AddHandler control.TextChanged, Sub(sender, e) Apply(DirectCast(sender, Control))
        End If
        AddHandler control.ControlAdded, Sub(sender, e) Hook(e.Control)
        If control.ContextMenuStrip IsNot Nothing Then HookItems(control.ContextMenuStrip)
        Dim strip = TryCast(control, ToolStrip)
        If strip IsNot Nothing Then HookItems(strip)
        Dim grid = TryCast(control, DataGridView)
        If grid IsNot Nothing Then
            For Each column As DataGridViewColumn In grid.Columns
                column.HeaderText = DxfSorter.UiText.Translate(column.HeaderText)
            Next
            AddHandler grid.ColumnAdded, Sub(sender, e) e.Column.HeaderText = DxfSorter.UiText.Translate(e.Column.HeaderText)
        End If
        For Each child As Control In control.Controls
            Hook(child)
        Next
    End Sub

    Private Sub HookItems(strip As ToolStrip)
        If Not FirstTime(strip) Then Return
        For Each item As ToolStripItem In strip.Items
            HookItem(item)
        Next
        AddHandler strip.ItemAdded, Sub(sender, e) HookItem(e.Item)
    End Sub

    Private Sub HookItem(item As ToolStripItem)
        If item Is Nothing OrElse Not FirstTime(item) Then Return
        ApplyItem(item)
        AddHandler item.TextChanged, Sub(sender, e) ApplyItem(DirectCast(sender, ToolStripItem))
        Dim dropDown = TryCast(item, ToolStripDropDownItem)
        If dropDown IsNot Nothing Then HookItems(dropDown.DropDown)
    End Sub

    Private Sub Apply(control As Control)
        If updating OrElse control Is Nothing OrElse control.IsDisposed Then Return
        Dim translated = DxfSorter.UiText.Translate(control.Text)
        If translated = control.Text Then Return
        updating = True
        Try
            control.Text = translated
        Finally
            updating = False
        End Try
    End Sub

    Private Sub ApplyItem(item As ToolStripItem)
        If updating OrElse item Is Nothing OrElse item.IsDisposed Then Return
        updating = True
        Try
            Dim translated = DxfSorter.UiText.Translate(item.Text)
            If translated <> item.Text Then item.Text = translated
            If Not String.IsNullOrEmpty(item.ToolTipText) Then
                Dim tip = DxfSorter.UiText.Translate(item.ToolTipText)
                If tip <> item.ToolTipText Then item.ToolTipText = tip
            End If
        Finally
            updating = False
        End Try
    End Sub
End Module
