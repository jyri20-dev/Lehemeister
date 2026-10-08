Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports System.Drawing

Module Program
    <STAThread>
    Public Sub Main()
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        Application.Run(New MainForm())
    End Sub
End Module

Public Class MainForm
    Inherits Form
    Private ReadOnly source As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly destination As New TextBox With {.Dock = DockStyle.Fill, .ReadOnly = True}
    Private ReadOnly prefix As New TextBox With {.Text = "EM2746_", .Dock = DockStyle.Fill}
    Private ReadOnly labels As New CheckBox With {.Text = "Lisa DXF-faili ka detaili infotekst", .AutoSize = True}
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .ReadOnly = True, .AutoGenerateColumns = False, .AllowUserToAddRows = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly status As New TextBox With {.Multiline = True, .ReadOnly = True, .Dock = DockStyle.Fill, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly save As New Button With {.Text = "Salvesta detailid", .AutoSize = True, .Enabled = False}
    Private ReadOnly open As New Button With {.Text = "Vali DXF…", .AutoSize = True}
    Private current As DxfSorter.Drawing
    Public Sub New()
        Text = "DXF detailide sorteerija" : Size = New Size(1050, 720) : MinimumSize = New Size(750, 500)
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 7, .Padding = New Padding(12)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 140))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        For i = 0 To 3 : layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 38)) : Next
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 45))
        layout.RowStyles.Add(New RowStyle(SizeType.Absolute, 100))
        layout.Controls.Add(New Label With {.Text = "Algne joonis", .AutoSize = True}, 0, 0)
        layout.Controls.Add(source, 1, 0) : layout.Controls.Add(open, 2, 0)
        Dim browse As New Button With {.Text = "Vali kaust…", .AutoSize = True}
        layout.Controls.Add(New Label With {.Text = "Salvestuskaust", .AutoSize = True}, 0, 1)
        layout.Controls.Add(destination, 1, 1) : layout.Controls.Add(browse, 2, 1)
        layout.Controls.Add(New Label With {.Text = "Nime eesliide", .AutoSize = True}, 0, 2)
        layout.Controls.Add(prefix, 1, 2)
        layout.Controls.Add(labels, 1, 3)
        layout.Controls.Add(grid, 0, 4) : layout.SetColumnSpan(grid, 3)
        layout.Controls.Add(save, 1, 5)
        layout.Controls.Add(status, 0, 6) : layout.SetColumnSpan(status, 3)
        For Each column In New String() {"Name", "Quantity", "Thickness", "EntityCount", "Status"}
            Dim titles = New Dictionary(Of String, String) From {{"Name", "Detail"}, {"Quantity", "Kogus (TK)"}, {"Thickness", "Paksus (mm)"}, {"EntityCount", "Objekte"}, {"Status", "Kontroll"}}
            grid.Columns.Add(New DataGridViewTextBoxColumn With {.DataPropertyName = column, .HeaderText = titles(column)})
        Next
        Controls.Add(layout)
        AddHandler open.Click, AddressOf LoadDrawing
        AddHandler browse.Click, Sub()
                                     Using dialog As New FolderBrowserDialog With {.Description = "Vali kaust, kuhu luua paksuse järgi alamkaustad", .UseDescriptionForTitle = True}
                                         If dialog.ShowDialog() = DialogResult.OK Then destination.Text = dialog.SelectedPath
                                     End Using
                                 End Sub
        AddHandler save.Click, AddressOf SaveDrawing
    End Sub
    Private Async Sub LoadDrawing(sender As Object, e As EventArgs)
        Using dialog As New OpenFileDialog With {.Filter = "DXF joonis (*.dxf)|*.dxf"}
            If dialog.ShowDialog() <> DialogResult.OK Then Return
            source.Text = dialog.FileName : save.Enabled = False : open.Enabled = False
            status.Text = "Loen joonist ja seon kontuure…" : grid.DataSource = Nothing : current = Nothing
            Try
                current = Await Task.Run(Function() New DxfSorter.Drawing(dialog.FileName))
                grid.DataSource = current.Parts
                Dim ready = current.Parts.Where(Function(p) p.Status = "Valmis").Count()
                status.Text = $"Leitud {current.Parts.Count} detaili; salvestamiseks valmis {ready}." & Environment.NewLine & String.Join(Environment.NewLine, current.Warnings)
                save.Enabled = ready > 0
            Catch ex As Exception
                status.Text = ex.Message
            Finally
                open.Enabled = True
            End Try
        End Using
    End Sub
    Private Async Sub SaveDrawing(sender As Object, e As EventArgs)
        If current Is Nothing Then Return
        If destination.Text = "" Then
            MessageBox.Show("Vali kõigepealt salvestuskaust.") : Return
        End If
        Dim skipped = current.Parts.Where(Function(p) p.Status <> "Valmis").Count()
        If skipped > 0 AndAlso MessageBox.Show($"{skipped} detaili jääb vea tõttu salvestamata. Kas salvestada ülejäänud?", "Kontrolli detaile", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
        Dim folder = destination.Text, namePrefix = prefix.Text, include = labels.Checked
        save.Enabled = False : open.Enabled = False
        Try
            Dim files = Await Task.Run(Function() current.Export(folder, namePrefix, include))
            status.Text = $"Salvestatud {files.Count} DXF-faili kausta {folder}." & Environment.NewLine & $"Salvestamata detaile: {skipped}." & Environment.NewLine & String.Join(Environment.NewLine, current.Warnings)
        Catch ex As Exception
            status.Text = "Salvestamine ebaõnnestus: " & ex.Message
        Finally
            save.Enabled = True : open.Enabled = True
        End Try
    End Sub
End Class
