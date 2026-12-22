Imports System.ComponentModel
Imports System.Diagnostics
Imports System.Drawing
Imports System.Windows.Forms

Friend NotInheritable Class WorkspaceHelpForm
    Inherits Form

    Friend Const FeedbackAddress As String = "jyri.vahter@hotmail.com"

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = AppTheme.ProductName & " · Help"
        FormBorderStyle = FormBorderStyle.FixedDialog
        StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False
        MaximizeBox = False
        MinimizeBox = False

        Dim layout As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .Dock = DockStyle.Fill, .ColumnCount = 1, .Padding = New Padding(20, 16, 20, 12)}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.Controls.Add(AppTheme.Header(AppTheme.ProductName & " · Abi", "Programmi autor on " & AppTheme.AuthorName & "."))
        AddSection(layout, "Eralda detailid", "Ava joonis, kontrolli detailide andmeid ja salvesta need eraldi DXF-failidena.")
        AddSection(layout, "Jooniste puhastaja", "Vali eemaldatavad objektid ja kihid. Vaata tulemust ning salvesta puhastatud koopia.")
        AddSection(layout, "Mõõdumeister", "Lisa joonisele puuduvad mõõdud: ava PDF, DXF või DWG, tõmba kast ümber vaate, kontrolli pakutud mõõdud ja salvesta.")
        AddSection(layout, "Painutus", "Ava joonis või sisesta mõõdud. Vali pink ja tööriistad, kontrolli painet ning salvesta pinnalaotus.")
        ' Kasutaja soov 15.12.2026: Abi all on näha, millal painutuse andmebaasi muudeti; nupp näitab, mis oli enne ja mis on nüüd.
        AddSection(layout, "Painutuse andmebaas", DxfSorter.Bending.DatabaseHistory.Summary())
        layout.Controls.Add(AppTheme.Separator())
        AddSection(layout, "Tagasiside ja muudatusettepanekud",
                   FeedbackAddress & Environment.NewLine & "Nupp avab mustandi sinu meiliprogrammis.")

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Anchor = AnchorStyles.Right}
        Dim updateButton As New Button With {.Text = "Kontrolli uuendusi", .AutoSize = True, .DialogResult = DialogResult.Retry}
        Dim historyButton As New Button With {.Text = "Andmebaasi muudatused…", .AutoSize = True}
        Dim feedbackButton As New Button With {.Text = "Saada soovitus…", .AutoSize = True, .Tag = "primary"}
        Dim closeButton As New Button With {.Text = "Sulge", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        AddHandler feedbackButton.Click, Sub() OpenFeedbackDraft()
        AddHandler historyButton.Click, Sub() ShowDatabaseHistory()
        actions.Controls.AddRange({updateButton, historyButton, feedbackButton, closeButton})
        layout.Controls.Add(actions)
        Controls.Add(layout)
        AutoSize = True
        AutoSizeMode = AutoSizeMode.GrowAndShrink
        CancelButton = closeButton
        AppTheme.Apply(Me, showStatus:=False)
    End Sub

    Private Shared Sub AddSection(layout As TableLayoutPanel, title As String, description As String)
        layout.Controls.Add(New Label With {.Text = title, .AutoSize = True, .Font = New Font("Segoe UI", 11, FontStyle.Bold),
            .Margin = New Padding(3, 5, 3, 1)})
        layout.Controls.Add(New Label With {.Text = description, .AutoSize = True, .MaximumSize = New Size(510, 0),
            .Margin = New Padding(3, 0, 3, 9), .Tag = "muted"})
    End Sub

    Private Sub ShowDatabaseHistory()
        Using dialog As New DatabaseHistoryForm()
            dialog.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenFeedbackDraft()
        Dim address = "mailto:" & FeedbackAddress & "?subject=" & Uri.EscapeDataString(AppTheme.ProductName & " – muudatusettepanek")
        Try
            Process.Start(New ProcessStartInfo(address) With {.UseShellExecute = True})
        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse TypeOf ex Is InvalidOperationException
            UiMessage.Show(Me, "Meiliprogrammi ei õnnestunud avada. Saada oma ettepanek aadressile " & FeedbackAddress & ".",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub
End Class
