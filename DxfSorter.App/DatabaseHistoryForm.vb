Imports System.Drawing
Imports System.Windows.Forms
Imports DxfSorter.Bending

''' <summary>Painutuse andmebaasi muudatuste ajalugu (Abi → "Andmebaasi muudatused…", kasutaja soov 15.12.2026): millal pingi tabeleid
''' muudeti, mis mahaarvamine oli programmis enne ja mis on nüüd. Andmed: DatabaseHistory (Bending/Press/andmebaasi_muudatused.csv).
''' Veebis sama tabel abitekstide all (AndmebaasiMuudatused.razor).</summary>
Friend NotInheritable Class DatabaseHistoryForm
    Inherits Form

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = AppTheme.ProductName & " · Painutuse andmebaasi muudatused"
        StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False
        MinimizeBox = False
        ClientSize = New Size(1180, 560)
        MinimumSize = New Size(720, 320)

        Dim list As New ListView With {.Dock = DockStyle.Fill, .View = View.Details, .FullRowSelect = True, .GridLines = True,
            .MultiSelect = False, .HeaderStyle = ColumnHeaderStyle.Nonclickable}
        list.Columns.Add("Kuupäev", 100)
        list.Columns.Add("Versioon", 85)
        list.Columns.Add("Pink", 90)
        list.Columns.Add("Materjal, paksus, tööriistad", 330)
        list.Columns.Add("Enne", 70)
        list.Columns.Add("Nüüd", 70)
        list.Columns.Add("Vahe", 70)
        list.Columns.Add("Muudatus", 100)
        list.Columns.Add("Alus", 620)
        For Each item In DatabaseHistory.Load()
            list.Items.Add(New ListViewItem(New String() {item.DateText, If(item.Version = "", "–", item.Version), item.Machine, item.KeyText,
                item.BeforeText, item.AfterText, item.DifferenceText, item.Kind, item.Basis}))
        Next

        Dim summary As New Label With {.Dock = DockStyle.Top, .AutoSize = False, .Height = 44, .Padding = New Padding(12, 11, 12, 0),
            .Text = DatabaseHistory.Summary() & " Enne ja nüüd on mahaarvamine ühe painde kohta millimeetrites."}
        Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        Dim bottom As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .AutoSize = True, .FlowDirection = FlowDirection.RightToLeft,
            .Padding = New Padding(12, 8, 12, 10)}
        bottom.Controls.Add(closeButton)
        ' Täitev loend lisatakse esimesena: ülemine ja alumine riba dokitakse enne seda.
        Controls.Add(list)
        Controls.Add(summary)
        Controls.Add(bottom)
        CancelButton = closeButton
        AppTheme.Apply(Me, showStatus:=False)
    End Sub
End Class
