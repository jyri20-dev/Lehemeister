Imports System.Drawing
Imports System.Drawing.Printing
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>Pinkide hooldusplaan (1.14.0): tööd intervallide järgi, tehtuks märkimine nime ja kuupäevaga ning väljaprint.
''' Plaan tuleb Core'ist (Rules/hooldusplaan.csv), märked failist hooldus_tehtud.csv andmebaasi kaustas (käib NAS-i).</summary>
Public NotInheritable Class MaintenanceForm
    Inherits Form

    Private Const ShowDue As String = "Teha ja hilinenud"
    Private Const ShowAll As String = "Kõik tööd"

    Private ReadOnly machineBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 180}
    Private ReadOnly filterBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 200}
    Private ReadOnly personBox As New TextBox With {.Width = 180}
    Private ReadOnly noteBox As New TextBox With {.Width = 260}
    Private ReadOnly doneButton As New Button With {.Text = "Märgi tehtuks", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly printButton As New Button With {.Text = "Prindi…", .AutoSize = True}
    Private ReadOnly summary As New Label With {.AutoSize = True}
    Private ReadOnly history As New Label With {.AutoSize = True, .Tag = "muted", .MaximumSize = New Size(1100, 0)}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False,
        .RowHeadersVisible = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells}
    Private ReadOnly folder As String
    Private tasks As New List(Of MaintenanceTask)
    Private records As New List(Of MaintenanceRecord)
    Private filling As Boolean

    Public Sub New(Optional dataFolder As String = Nothing)
        AppTheme.Initialize(Me)
        folder = If(dataFolder, BystronicData.DefaultFolder())
        Text = "Hooldus"
        StartPosition = FormStartPosition.CenterParent
        Size = New Size(1280, 820)
        MinimumSize = New Size(860, 560)

        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5, .Padding = New Padding(10)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For Each style In {New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.Percent, 100),
                           New RowStyle(SizeType.AutoSize), New RowStyle(SizeType.AutoSize)}
            layout.RowStyles.Add(style)
        Next
        layout.Controls.Add(AppTheme.Header("Hooldus", "Pinkide hooldusplaan: vali seade, märgi tehtud tööd linnukesega ja vajuta Märgi tehtuks."), 0, 0)

        Dim bar As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 6)}
        bar.Controls.Add(Caption("Seade:")) : bar.Controls.Add(machineBox)
        bar.Controls.Add(Caption("Näita:")) : bar.Controls.Add(filterBox)
        summary.Margin = New Padding(16, 7, 3, 0)
        bar.Controls.Add(summary)
        layout.Controls.Add(bar, 0, 1)

        grid.Columns.Add(New DataGridViewCheckBoxColumn With {.Name = "Valik", .HeaderText = "✓", .FillWeight = 26, .MinimumWidth = 36})
        AddColumn("Intervall", "Intervall", 66)
        AddColumn("Töö", "Töö", 320)
        AddColumn("Kes", "Kes teeb", 62)
        AddColumn("Viimati", "Viimati tehtud", 78)
        AddColumn("Tegija", "Tegija", 74)
        AddColumn("Seis", "Seis", 74)
        grid.Columns("Töö").DefaultCellStyle.WrapMode = DataGridViewTriState.True
        layout.Controls.Add(grid, 0, 2)
        layout.Controls.Add(history, 0, 3)

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 8, 0, 0)}
        actions.Controls.Add(Caption("Tegija:")) : actions.Controls.Add(personBox)
        actions.Controls.Add(Caption("Märkus:")) : actions.Controls.Add(noteBox)
        actions.Controls.Add(doneButton) : actions.Controls.Add(printButton)
        layout.Controls.Add(actions, 0, 4)
        Controls.Add(layout)
        AppTheme.Apply(Me)

        personBox.Text = NasAccount.UserName
        filterBox.Items.AddRange(New Object() {ShowAll, ShowDue})
        filterBox.SelectedIndex = 0
        Reload()

        AddHandler machineBox.SelectedIndexChanged, Sub() If Not filling Then Fill()
        AddHandler filterBox.SelectedIndexChanged, Sub() If Not filling Then Fill()
        AddHandler doneButton.Click, Sub() MarkDone()
        AddHandler printButton.Click, Sub() PrintPlan()
        AddHandler grid.CurrentCellDirtyStateChanged, Sub() If grid.IsCurrentCellDirty Then grid.CommitEdit(DataGridViewDataErrorContexts.Commit)
        AddHandler grid.SelectionChanged, Sub() ShowHistory()
        ' Teise arvuti märked jõuavad NAS-i sünkroonimisega: vaate uuel avamisel loetakse uuesti.
        AddHandler VisibleChanged, Sub() If Visible Then Reload()
    End Sub

    ''' <summary>Põhiakna sees nagu Mõõdumeister.</summary>
    Public Sub UseEmbedded()
        WindowState = FormWindowState.Normal
        TopLevel = False
        FormBorderStyle = FormBorderStyle.None
        Dock = DockStyle.Fill
        MinimumSize = Size.Empty
        For Each strip In Controls.OfType(Of StatusStrip)().ToList()
            strip.Visible = False
        Next
    End Sub

    Private Shared Function Caption(value As String) As Label
        Return New Label With {.Text = value, .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    End Function

    Private Sub AddColumn(name As String, header As String, weight As Single)
        grid.Columns.Add(New DataGridViewTextBoxColumn With {.Name = name, .HeaderText = header, .FillWeight = weight, .ReadOnly = True})
    End Sub

    Private Sub Reload()
        Dim problems As New List(Of String)
        Try
            tasks = MaintenancePlan.LoadTasks(folder, problems)
            records = MaintenancePlan.LoadRecords(folder)
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            problems.Add(ex.Message)
        End Try
        filling = True
        Dim chosen = TryCast(machineBox.SelectedItem, String)
        machineBox.Items.Clear()
        For Each machine In tasks.Select(Function(t) t.Machine).Distinct(StringComparer.OrdinalIgnoreCase)
            machineBox.Items.Add(machine)
        Next
        If machineBox.Items.Count > 0 Then machineBox.SelectedIndex = Math.Max(0, If(chosen Is Nothing, 0, machineBox.Items.IndexOf(chosen)))
        filling = False
        Fill()
        If problems.Count > 0 Then history.Text = String.Join(Environment.NewLine, problems.Take(3))
    End Sub

    Private Function MachineTasks() As List(Of MaintenanceTask)
        Dim machine = TryCast(machineBox.SelectedItem, String)
        Return tasks.Where(Function(t) String.Equals(t.Machine, machine, StringComparison.OrdinalIgnoreCase)).
            OrderBy(Function(t) MaintenancePlan.IntervalOrder(t.Interval)).ToList()
    End Function

    Private Shared Function NeedsWork(state As MaintenanceState) As Boolean
        Return state = MaintenanceState.Due OrElse state = MaintenanceState.Late OrElse state = MaintenanceState.NeverDone
    End Function

    Private Sub Fill()
        filling = True
        grid.Rows.Clear()
        Dim due = 0
        Dim late = 0
        Dim never = 0
        Dim onlyDue = String.Equals(TryCast(filterBox.SelectedItem, String), ShowDue, StringComparison.Ordinal)
        For Each task In MachineTasks()
            Dim last = MaintenancePlan.LastDone(task, records)
            Dim state = MaintenancePlan.StateOf(task, last, Date.Today)
            If state = MaintenanceState.Due Then due += 1
            If state = MaintenanceState.Late Then late += 1
            If state = MaintenanceState.NeverDone Then never += 1
            If onlyDue AndAlso Not NeedsWork(state) Then Continue For
            Dim index = grid.Rows.Add(False, task.Interval, task.Work, task.Who,
                If(last Is Nothing, "", last.DoneAt.ToString("dd.MM.yyyy HH:mm")), If(last Is Nothing, "", last.DoneBy), MaintenancePlan.StateText(state))
            Dim row = grid.Rows(index)
            row.Tag = task
            row.Cells("Seis").Style.ForeColor = StateColor(state)
            row.Cells("Seis").Style.SelectionForeColor = StateColor(state)
            row.Cells("Töö").ToolTipText = task.Reference
        Next
        summary.Text = "Teha: " & due.ToString() & "   Hilinenud: " & late.ToString() & "   Pole märgitud: " & never.ToString()
        filling = False
        ShowHistory()
    End Sub

    Private Shared Function StateColor(state As MaintenanceState) As Color
        Select Case state
            Case MaintenanceState.Done : Return AppTheme.SuccessText
            Case MaintenanceState.Due : Return AppTheme.WarningText
            Case MaintenanceState.Late : Return AppTheme.ErrorText
            Case Else : Return AppTheme.MutedText
        End Select
    End Function

    Private Sub ShowHistory()
        If filling Then Return
        Dim task = TryCast(grid.CurrentRow?.Tag, MaintenanceTask)
        If task Is Nothing Then history.Text = "" : Return
        Dim done = records.Where(Function(r) r.Id = task.Id AndAlso String.Equals(r.Machine, task.Machine, StringComparison.OrdinalIgnoreCase)).
            OrderByDescending(Function(r) r.DoneAt).Take(4).ToList()
        history.Text = task.Reference & If(done.Count = 0, " · seda tööd pole veel märgitud", " · varasemad: " &
            String.Join("; ", done.Select(Function(r) r.DoneAt.ToString("dd.MM.yyyy") & " " & r.DoneBy & If(r.Note = "", "", " (" & r.Note & ")"))))
    End Sub

    Private Sub MarkDone()
        grid.EndEdit()
        Dim chosen = grid.Rows.Cast(Of DataGridViewRow)().Where(Function(r) CBool(r.Cells("Valik").Value)).Select(Function(r) TryCast(r.Tag, MaintenanceTask)).Where(Function(t) t IsNot Nothing).ToList()
        If chosen.Count = 0 Then
            UiMessage.Show(Me, "Tee enne linnuke nende tööde ette, mis said tehtud.", "Hooldus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim person = personBox.Text.Trim()
        If person = "" Then
            UiMessage.Show(Me, "Kirjuta tegija nimi.", "Hooldus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            personBox.Focus()
            Return
        End If
        Dim question = "Märgin tehtuks " & chosen.Count.ToString() & " tööd (" & TryCast(machineBox.SelectedItem, String) & "), tegija " & person & "."
        If UiMessage.Show(Me, question, "Hooldus", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
        Dim at = Date.Now
        Try
            MaintenancePlan.AddRecords(folder, chosen.Select(Function(t) New MaintenanceRecord With {.DoneAt = at, .Machine = t.Machine, .Id = t.Id, .Work = t.Work, .DoneBy = person, .Note = noteBox.Text.Trim()}))
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Diagnostics.Warn("Hooldus", "Märget ei saanud salvestada: " & ex.Message)
            UiMessage.Show(Me, "Märget ei saanud salvestada: " & ex.Message, "Hooldus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End Try
        Diagnostics.EventInfo("Hooldus", question)
        noteBox.Clear()
        Reload()
    End Sub

    ' Väljaprint: valitud seadme kõik nähtavad tööd koos tühja allkirja lahtriga (A4 rõhtpaigutus).
    Private Sub PrintPlan()
        Dim machine = TryCast(machineBox.SelectedItem, String)
        Dim rows = grid.Rows.Cast(Of DataGridViewRow)().Select(Function(r) New String() {
            CStr(r.Cells("Intervall").Value), CStr(r.Cells("Töö").Value), CStr(r.Cells("Kes").Value),
            CStr(r.Cells("Viimati").Value), CStr(r.Cells("Tegija").Value), ""}).ToList()
        If rows.Count = 0 Then Return
        Dim headers = {"Intervall", "Töö", "Kes teeb", "Viimati tehtud", "Tegija", "Tehtud (kuupäev, allkiri)"}
        Dim weights = {0.1F, 0.42F, 0.09F, 0.12F, 0.11F, 0.16F}
        Dim nextRow = 0
        Using document As New PrintDocument With {.DocumentName = "Hooldusplaan " & machine}
            document.DefaultPageSettings.Landscape = True
            document.DefaultPageSettings.Margins = New Margins(40, 40, 40, 40)
            AddHandler document.BeginPrint, Sub() nextRow = 0
            AddHandler document.PrintPage,
                Sub(sender, e)
                    Dim g = e.Graphics
                    Using titleFont As New Font("Segoe UI", 14, FontStyle.Bold), head As New Font("Segoe UI", 9, FontStyle.Bold), body As New Font("Segoe UI", 9), line As New Pen(Color.Black, 0.6F)
                        Dim area = e.MarginBounds
                        Dim y As Single = area.Top
                        g.DrawString("Hooldusplaan: " & machine & "   (" & Date.Today.ToString("dd.MM.yyyy") & ")", titleFont, Brushes.Black, area.Left, y)
                        y += titleFont.GetHeight(g) + 8
                        Dim draw = Function(cells As String(), font As Font, atY As Single) As Single
                                       Dim height As Single = 22
                                       For i = 0 To cells.Length - 1
                                           height = Math.Max(height, g.MeasureString(cells(i), font, CInt(area.Width * weights(i)) - 6).Height + 6)
                                       Next
                                       Dim x As Single = area.Left
                                       For i = 0 To cells.Length - 1
                                           Dim width = area.Width * weights(i)
                                           g.DrawRectangle(line, x, atY, width, height)
                                           g.DrawString(cells(i), font, Brushes.Black, New RectangleF(x + 3, atY + 3, width - 6, height - 4))
                                           x += width
                                       Next
                                       Return height
                                   End Function
                        y += draw(headers, head, y)
                        Dim first = nextRow
                        While nextRow < rows.Count
                            Dim height As Single = 22
                            For i = 0 To weights.Length - 1
                                height = Math.Max(height, g.MeasureString(rows(nextRow)(i), body, CInt(area.Width * weights(i)) - 6).Height + 6)
                            Next
                            If y + height > area.Bottom AndAlso nextRow > first Then Exit While
                            y += draw(rows(nextRow), body, y)
                            nextRow += 1
                        End While
                    End Using
                    e.HasMorePages = nextRow < rows.Count
                End Sub
            Try
                Using dialog As New PrintDialog With {.Document = document, .UseEXDialog = True, .AllowSomePages = False}
                    If dialog.ShowDialog(Me) = DialogResult.OK Then document.Print()
                End Using
            Catch ex As Exception When TypeOf ex Is InvalidPrinterException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
                UiMessage.Show(Me, "Printimine ebaõnnestus: " & ex.Message, "Hooldus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Using
    End Sub
End Class
