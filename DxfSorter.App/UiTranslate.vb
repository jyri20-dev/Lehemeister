Imports System.Runtime.CompilerServices
Imports System.Windows.Forms

' 1.13.47: akende tekstid valitud keelde (DxfSorter.UiText, tõlkefail Core/Localization/tolked.csv). Kutsutakse AppTheme.Apply lõpus.
' Tõlgitakse nähtavad sildid, nupud, linnukesed, raadionupud, rühmad, vahelehed, tööriista- ja olekuribad ning tabeli päised;
' sisestusväljad, valikuloendid ja joonised mitte. Hiljem lisatud juhtelemendid (ControlAdded) ja muutunud tekstid (TextChanged)
' tõlgitakse samuti. Eesti keeles ei tehta midagi.
' 1.13.48: kohtspikrid (SetTipText, tabeli veergude ToolTipText) ja teateaknad (UiMessage.Show) tõlgitakse samuti.
' 1.13.49: kirjutuskaitstud tekstiväljad (olekud, kokkuvõtted, aruanded) rida-realt ja akna väljadel hoitud paremklõpsu menüüd
' (ContextMenuStrip, leitakse akna avamisel).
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
        Dim box = TryCast(control, TextBoxBase)
        If box IsNot Nothing Then Return box.ReadOnly
        Return TypeOf control Is Form OrElse TypeOf control Is Label OrElse TypeOf control Is ButtonBase OrElse
            TypeOf control Is GroupBox OrElse TypeOf control Is TabPage
    End Function

    ''' <summary>Hiljem loodud menüü valitud keelde (nt konto menüü luuakse iga klõpsuga uuesti).</summary>
    Friend Sub TranslateMenu(strip As ToolStrip)
        If DxfSorter.UiText.Language = "et" OrElse strip Is Nothing Then Return
        HookItems(strip)
    End Sub

    ''' <summary>Akna või oma juhtelemendi väljadel hoitud menüüd (paremklõps, rippmenüü), mis ei ole juhtelemendi küljes.</summary>
    Private Sub HookMenuFields(owner As Control)
        If owner Is Nothing OrElse owner.GetType().Assembly IsNot GetType(UiTranslate).Assembly Then Return
        Dim flags = System.Reflection.BindingFlags.Instance Or System.Reflection.BindingFlags.Public Or System.Reflection.BindingFlags.NonPublic Or System.Reflection.BindingFlags.DeclaredOnly
        Dim type = owner.GetType()
        While type IsNot Nothing AndAlso type.Assembly Is GetType(UiTranslate).Assembly
            For Each field In type.GetFields(flags)
                If Not GetType(ToolStrip).IsAssignableFrom(field.FieldType) Then Continue For
                Dim strip = TryCast(field.GetValue(owner), ToolStrip)
                If strip IsNot Nothing Then HookItems(strip)
            Next
            type = type.BaseType
        End While
    End Sub

    Private Sub Hook(control As Control)
        If control Is Nothing OrElse Not FirstTime(control) Then Return
        If Translatable(control) Then
            Apply(control)
            AddHandler control.TextChanged, Sub(sender, e) Apply(DirectCast(sender, Control))
        End If
        AddHandler control.ControlAdded, Sub(sender, e) Hook(e.Control)
        HookMenuFields(control)
        If TypeOf control Is Form OrElse TypeOf control Is UserControl Then
            ' Menüü võidakse luua alles pärast AppTheme.Apply: vaata väljad uuesti, kui aken ekraanile tuleb.
            AddHandler control.VisibleChanged, Sub(sender, e) HookMenuFields(DirectCast(sender, Control))
        End If
        If control.ContextMenuStrip IsNot Nothing Then HookItems(control.ContextMenuStrip)
        Dim strip = TryCast(control, ToolStrip)
        If strip IsNot Nothing Then HookItems(strip)
        Dim grid = TryCast(control, DataGridView)
        If grid IsNot Nothing Then
            For Each column As DataGridViewColumn In grid.Columns
                ApplyColumn(column)
            Next
            AddHandler grid.ColumnAdded, Sub(sender, e) ApplyColumn(e.Column)
            ' Veergude kohtspikrid võidakse panna pärast veeru lisamist: tõlgi uuesti, kui tabel ekraanile tuleb.
            AddHandler grid.HandleCreated, Sub(sender, e)
                                               For Each column As DataGridViewColumn In DirectCast(sender, DataGridView).Columns
                                                   ApplyColumn(column)
                                               Next
                                           End Sub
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

    Private Sub ApplyColumn(column As DataGridViewColumn)
        If column Is Nothing Then Return
        Dim header = DxfSorter.UiText.Translate(column.HeaderText)
        If header <> column.HeaderText Then column.HeaderText = header
        If Not String.IsNullOrEmpty(column.ToolTipText) Then
            Dim tip = DxfSorter.UiText.Translate(column.ToolTipText)
            If tip <> column.ToolTipText Then column.ToolTipText = tip
        End If
    End Sub

    ''' <summary>Kohtspikker valitud keeles (ToolTip.SetToolTip asemel).</summary>
    <Extension>
    Friend Sub SetTipText(tip As ToolTip, control As Control, caption As String)
        tip.SetToolTip(control, DxfSorter.UiText.Translate(caption))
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
