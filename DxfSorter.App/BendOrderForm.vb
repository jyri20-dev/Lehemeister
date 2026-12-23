Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>Painete järjekord (1.17.0, kasutaja 23.12.2026: "eraldi menüü või võimalus painete järjekorda muuta"): painded tõstetakse
''' nupuga või lohistades; all on kohe näha, kas selles järjekorras läheb midagi vastu. Ülemine rida tehakse pingis esimesena.
''' 1.18.0: kõrval on pilt (BendOrderPicture) – 3D-detail valitud sammuni ja lahtilaotus sammu numbritega.</summary>
Friend NotInheritable Class BendOrderForm
    Inherits Form

    Friend Class BendOrderRow
        Public Property Id As Integer
        Public Property Name As String = ""
        Public Property Up As Boolean
        Public Property Angle As Double
        Public Property Length As Double
    End Class

    Private ReadOnly rows As Dictionary(Of Integer, BendOrderRow)
    Private ReadOnly automatic As Integer()
    Private ReadOnly check As Func(Of Integer(), (Ok As Boolean, Text As String))
    Private order As Integer()
    Private ReadOnly list As New ListView With {.View = View.Details, .FullRowSelect = True, .HideSelection = False, .MultiSelect = False,
        .AllowDrop = True, .Dock = DockStyle.Fill, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .AccessibleName = "Painete järjekord"}
    Private ReadOnly status As New Label With {.AutoSize = True, .MaximumSize = New Size(560, 0), .Margin = New Padding(3, 8, 3, 8)}
    Private ReadOnly upButton As New Button With {.Text = "▲ Üles", .AutoSize = True}
    Private ReadOnly downButton As New Button With {.Text = "▼ Alla", .AutoSize = True}
    Private ReadOnly picture As BendOrderPicture
    ' Loendi täitmise ajal valiku muutused pilti ei uuenda (üks uuendus täitmise lõpus).
    Private filling As Boolean

    ''' <summary>Valitud järjekord; Nothing = kasutaja valis automaatse.</summary>
    Public Property ResultOrder As Integer()

    ''' <param name="current">Näidatav algjärjekord (kasutaja oma või automaatne).</param>
    ''' <param name="automaticOrder">Programmi enda järjekord nupule "Automaatne".</param>
    ''' <param name="checkOrder">Kokkupõrke kontroll; Nothing = sellel detailil ei kontrollita.</param>
    ''' <param name="scene">Pilt (lahtilaotus ja 3D-detail); Nothing = aken ilma pildita.</param>
    Public Sub New(bends As IEnumerable(Of BendOrderRow), current As IEnumerable(Of Integer), automaticOrder As IEnumerable(Of Integer),
                   checkOrder As Func(Of Integer(), (Ok As Boolean, Text As String)), Optional scene As BendOrderScene = Nothing)
        rows = bends.ToDictionary(Function(row) row.Id)
        automatic = BendOrdering.ArrangeBends(rows.Keys.OrderBy(Function(id) id), automaticOrder)
        order = BendOrdering.ArrangeBends(rows.Keys.OrderBy(Function(id) id), If(current, automatic))
        check = checkOrder
        AppTheme.Initialize(Me)
        Text = "Painete järjekord"
        StartPosition = FormStartPosition.CenterParent
        Dim withPicture = scene IsNot Nothing
        Dim screen = System.Windows.Forms.Screen.FromPoint(Cursor.Position).WorkingArea
        Size = If(withPicture, New Size(Math.Min(LogicalToDeviceUnits(1180), screen.Width - 40), Math.Min(LogicalToDeviceUnits(700), screen.Height - 40)), New Size(640, 540))
        MinimumSize = If(withPicture, New Size(Math.Min(LogicalToDeviceUnits(860), screen.Width - 40), Math.Min(LogicalToDeviceUnits(480), screen.Height - 40)), New Size(520, 420))
        ShowInTaskbar = False
        MinimizeBox = False

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 4, .Padding = New Padding(18, 12, 18, 12), .Tag = "card"}
        ' Pildiga: loend kindla laiusega, pilt saab ülejäänud ruumi. Pildita: loend täidab akna nagu enne.
        layout.ColumnStyles.Add(If(withPicture, New ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(400)), New ColumnStyle(SizeType.Percent, 100)))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.ColumnStyles.Add(If(withPicture, New ColumnStyle(SizeType.Percent, 100), New ColumnStyle(SizeType.Absolute, 0)))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Dim header = AppTheme.Header(Text, If(withPicture, "Ülemine paine tehakse esimesena. Tõsta nupuga või lohista. Pildil on valitud samm.",
                                                 "Ülemine paine tehakse esimesena. Tõsta nupuga või lohista."))
        layout.Controls.Add(header, 0, 0)
        layout.SetColumnSpan(header, 3)

        list.Columns.Add("Samm", LogicalToDeviceUnits(60))
        list.Columns.Add("Paine", LogicalToDeviceUnits(90))
        list.Columns.Add("Suund", LogicalToDeviceUnits(90))
        list.Columns.Add("Nurk", LogicalToDeviceUnits(80))
        list.Columns.Add("Pikkus", LogicalToDeviceUnits(100))
        layout.Controls.Add(list, 0, 1)
        ' Viimane veerg täidab ülejäänud laiuse (rõhtsat kerimisriba ei teki).
        Dim fitColumns = Sub()
                             Dim used = 0
                             For i = 0 To list.Columns.Count - 2
                                 used += list.Columns(i).Width
                             Next
                             Dim rest = list.ClientSize.Width - used - 2
                             If rest > LogicalToDeviceUnits(40) AndAlso list.Columns(list.Columns.Count - 1).Width <> rest Then list.Columns(list.Columns.Count - 1).Width = rest
                         End Sub
        AddHandler list.Resize, Sub() fitColumns()

        Dim reverseButton As New Button With {.Text = "Tagurpidi", .AutoSize = True}
        Dim side As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Margin = New Padding(10, 0, 0, 0)}
        side.Controls.AddRange(New Control() {upButton, downButton, reverseButton})
        layout.Controls.Add(side, 1, 1)
        ' Kolm nuppu ühelaiuseks (pärast teema ja kirja suuruse rakendumist).
        AddHandler Load, Sub()
                             Dim sideButtons = New Button() {upButton, downButton, reverseButton}
                             Dim widest = sideButtons.Max(Function(button) button.Width)
                             For Each button In sideButtons
                                 button.AutoSize = False
                                 button.Width = widest
                             Next
                             fitColumns()
                         End Sub

        If withPicture Then
            picture = New BendOrderPicture(scene, Function(id) rows(id).Name,
                Function(id) rows(id).Name & If(rows(id).Up, " ↑ ", " ↓ ") & rows(id).Angle.ToString("0.#", CultureInfo.CurrentCulture) & "°") With {.Dock = DockStyle.Fill}
            layout.Controls.Add(picture, 2, 1)
            AddHandler picture.BendPicked, Sub(id)
                                               Dim row = Array.IndexOf(order, id)
                                               If row < 0 OrElse row >= list.Items.Count Then Return
                                               list.Items(row).Selected = True
                                               list.Items(row).Focused = True
                                               list.EnsureVisible(row)
                                               list.Focus()
                                           End Sub
        End If

        layout.Controls.Add(status, 0, 2)
        layout.SetColumnSpan(status, 3)

        Dim confirm As New Button With {.Text = "Kasuta seda järjekorda", .AutoSize = True, .Tag = "primary"}
        Dim automaticButton As New Button With {.Text = "Automaatne järjekord", .AutoSize = True}
        Dim cancel As New Button With {.Text = "Loobu", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim actions As New FlowLayoutPanel With {.Anchor = AnchorStyles.Right, .AutoSize = True, .WrapContents = False}
        actions.Controls.AddRange(New Control() {cancel, automaticButton, confirm})
        layout.Controls.Add(actions, 0, 3)
        layout.SetColumnSpan(actions, 3)
        Controls.Add(layout)
        AcceptButton = confirm
        CancelButton = cancel

        AddHandler upButton.Click, Sub() MoveSelected(-1)
        AddHandler downButton.Click, Sub() MoveSelected(1)
        AddHandler reverseButton.Click, Sub()
                                            order = order.Reverse().ToArray()
                                            ShowOrder(SelectedRow())
                                        End Sub
        AddHandler confirm.Click, Sub()
                                      ResultOrder = order.ToArray()
                                      DialogResult = DialogResult.OK
                                  End Sub
        AddHandler automaticButton.Click, Sub()
                                              ResultOrder = Nothing
                                              DialogResult = DialogResult.OK
                                          End Sub
        AddHandler list.SelectedIndexChanged, Sub()
                                                  UpdateButtons()
                                                  ' Valiku vahetus tuleb kahe sündmusena (vana maha, uus peale): pilt uueneb ainult uue valikuga.
                                                  If Not filling AndAlso SelectedRow() >= 0 Then picture?.ShowStep(order, SelectedRow(), True)
                                              End Sub
        ' Esimene pilt, kui aken on nähtaval (siis saab paine ka sujuvalt painduda).
        AddHandler Shown, Sub() picture?.ShowStep(order, SelectedRow(), True)
        AddHandler list.KeyDown, Sub(sender, args)
                                     If Not args.Alt AndAlso Not args.Control Then Return
                                     If args.KeyCode <> Keys.Up AndAlso args.KeyCode <> Keys.Down Then Return
                                     args.Handled = True
                                     MoveSelected(If(args.KeyCode = Keys.Up, -1, 1))
                                 End Sub
        AddHandler list.ItemDrag, Sub(sender, args) list.DoDragDrop(args.Item, DragDropEffects.Move)
        AddHandler list.DragEnter, Sub(sender, args) args.Effect = If(args.Data.GetDataPresent(GetType(ListViewItem)), DragDropEffects.Move, DragDropEffects.None)
        AddHandler list.DragDrop, Sub(sender, args)
                                      Dim dragged = TryCast(args.Data.GetData(GetType(ListViewItem)), ListViewItem)
                                      If dragged Is Nothing OrElse dragged.ListView IsNot list Then Return
                                      Dim target = list.GetItemAt(4, list.PointToClient(New Point(args.X, args.Y)).Y)
                                      Dim destination = If(target Is Nothing, order.Length - 1, target.Index)
                                      order = BendOrdering.MovedBend(order, dragged.Index, destination)
                                      ShowOrder(destination)
                                  End Sub
        AppTheme.Apply(Me, showStatus:=False)
        ShowOrder(0)
    End Sub

    Private Function SelectedRow() As Integer
        Return If(list.SelectedIndices.Count = 0, -1, list.SelectedIndices(0))
    End Function

    Private Sub MoveSelected(delta As Integer)
        Dim index = SelectedRow()
        If index < 0 OrElse index + delta < 0 OrElse index + delta >= order.Length Then Return
        order = BendOrdering.MovedBend(order, index, index + delta)
        ShowOrder(index + delta)
    End Sub

    Private Sub ShowOrder(selected As Integer)
        filling = True
        list.BeginUpdate()
        list.Items.Clear()
        For position = 0 To order.Length - 1
            Dim row = rows(order(position))
            list.Items.Add(New ListViewItem(New String() {(position + 1).ToString(CultureInfo.CurrentCulture), row.Name,
                If(row.Up, "↑ üles", "↓ alla"), row.Angle.ToString("0.#", CultureInfo.CurrentCulture) & "°",
                If(row.Length > 0, row.Length.ToString("0.#", CultureInfo.CurrentCulture) & " mm", "")}))
        Next
        list.EndUpdate()
        If selected >= 0 AndAlso selected < list.Items.Count Then
            list.Items(selected).Selected = True
            list.Items(selected).Focused = True
            list.EnsureVisible(selected)
        End If
        filling = False
        UpdateButtons()
        ShowCheck()
        picture?.ShowStep(order, SelectedRow(), True)
    End Sub

    Private Sub UpdateButtons()
        Dim index = SelectedRow()
        upButton.Enabled = index > 0
        downButton.Enabled = index >= 0 AndAlso index < order.Length - 1
    End Sub

    Private Sub ShowCheck()
        If check Is Nothing Then
            status.Text = "Selle detaili puhul kokkupõrkeid järjekorra järgi ei kontrollita: kontrolli pingis."
            status.ForeColor = AppTheme.WarningText
            Return
        End If
        Try
            Dim result = check(order.ToArray())
            status.Text = If(result.Ok, "✔ ", "✖ ") & result.Text
            status.ForeColor = If(result.Ok, AppTheme.SuccessText, AppTheme.ErrorText)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException
            status.Text = "Järjekorda ei saanud kontrollida: " & ex.Message
            status.ForeColor = AppTheme.WarningText
            Diagnostics.Record("Painete järjekord: kontroll", ex)
        End Try
    End Sub
End Class
