Imports System.Drawing
Imports System.Net.Http
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Konto taotlus (kasutaja soov 15.12.2026): nimi ja e-post; administraator saab teate ja kinnitab.</summary>
Friend Class NasRegisterForm
    Inherits Form
    Private ReadOnly nameBox As New TextBox With {.Width = 280}
    Private ReadOnly emailBox As New TextBox With {.Width = 280}
    Private ReadOnly message As New Label With {.AutoSize = True, .MaximumSize = New Size(420, 0), .ForeColor = Color.FromArgb(153, 35, 44)}
    Private ReadOnly sendButton As New Button With {.Text = "Saada taotlus", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly dismissButton As New Button With {.Text = "Loobu", .AutoSize = True}

    Public Property RequestedName As String = ""
    Public Property Result As String = ""

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Lehemeister – taotle kontot"
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False : MinimizeBox = False
        StartPosition = FormStartPosition.CenterParent
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 2, .Padding = New Padding(18), .Dock = DockStyle.Fill}
        Dim intro As New Label With {.Text = "Sisesta oma nimi ja e-post. Administraator saab teate ja kinnitab konto; seejärel logid sisse oma e-posti ja nimega (Windowsi programmis ja veebis).",
            .AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 10)}
        layout.Controls.Add(intro, 0, 0) : layout.SetColumnSpan(intro, 2)
        layout.Controls.Add(New Label With {.Text = "Nimi", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 1)
        layout.Controls.Add(nameBox, 1, 1)
        layout.Controls.Add(New Label With {.Text = "E-post", .AutoSize = True, .Anchor = AnchorStyles.Left}, 0, 2)
        layout.Controls.Add(emailBox, 1, 2)
        layout.Controls.Add(message, 0, 3) : layout.SetColumnSpan(message, 2)
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 10, 0, 0)}
        buttons.Controls.Add(sendButton) : buttons.Controls.Add(dismissButton)
        layout.Controls.Add(buttons, 0, 4) : layout.SetColumnSpan(buttons, 2)
        Controls.Add(layout)
        AcceptButton = sendButton
        CancelButton = dismissButton
        nameBox.PlaceholderText = "ees- ja perekonnanimi"
        AppTheme.Apply(Me)
        AddHandler sendButton.Click, Async Sub() Await SendAsync()
        AddHandler dismissButton.Click, Sub() DialogResult = DialogResult.Cancel
    End Sub

    Private Async Function SendAsync() As Task
        Dim person = nameBox.Text.Trim()
        Dim email = emailBox.Text.Trim()
        If person.Length < 2 Then message.Text = "Sisesta oma nimi." : Return
        If Not email.Contains("@"c) Then message.Text = "Sisesta e-posti aadress." : Return
        sendButton.Enabled = False
        message.Text = ""
        Try
            Dim already = Await NasAccount.RegisterAsync(person, email)
            RequestedName = person
            Result = If(already, "Sinu taotlus juba ootab administraatori kinnitust.",
                        "Taotlus saadetud. Kui administraator on konto kinnitanud, logi sisse e-posti ja nimega " & person & ".")
            DialogResult = DialogResult.OK
        Catch ex As NasAccount.NasException
            message.Text = ex.Message
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "NAS ei vasta (" & NasAccount.Address & "). Kontrolli võrku."
        Finally
            sendButton.Enabled = True
        End Try
    End Function
End Class

''' <summary>Administraator: kinnitust ootavad konto taotlused (Kinnita / Keeldu).</summary>
Friend Class NasRequestsForm
    Inherits Form
    Private ReadOnly grid As New DataGridView With {.Dock = DockStyle.Fill, .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
        .ReadOnly = True, .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = False, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill}
    Private ReadOnly message As New Label With {.AutoSize = True, .MaximumSize = New Size(700, 0), .Margin = New Padding(8, 7, 0, 0)}
    Private ReadOnly approveButton As New Button With {.Text = "Kinnita", .AutoSize = True, .Tag = "primary"}
    Private ReadOnly rejectButton As New Button With {.Text = "Keeldu", .AutoSize = True}
    Private ReadOnly closeButton As New Button With {.Text = "Sulge", .AutoSize = True}
    Private rows As New List(Of NasAccount.AccountRequest)

    Public Sub New()
        AppTheme.Initialize(Me)
        Text = "Ootavad kinnitust"
        Size = New Size(760, 420) : MinimumSize = New Size(560, 300)
        StartPosition = FormStartPosition.CenterParent
        grid.Columns.Add("Nimi", "Nimi")
        grid.Columns.Add("Epost", "E-post")
        grid.Columns.Add("Millal", "Millal")
        grid.Columns.Add("Kust", "Kust")
        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .AutoSize = True, .Padding = New Padding(12, 8, 12, 10)}
        bar.Controls.Add(approveButton) : bar.Controls.Add(rejectButton) : bar.Controls.Add(closeButton) : bar.Controls.Add(message)
        Controls.Add(grid)
        Controls.Add(bar)
        CancelButton = closeButton
        AppTheme.Apply(Me)
        AddHandler Shown, Async Sub() Await LoadAsync()
        AddHandler approveButton.Click, Async Sub() Await DecideAsync(True)
        AddHandler rejectButton.Click, Async Sub() Await DecideAsync(False)
        AddHandler closeButton.Click, Sub() Close()
    End Sub

    Private Async Function LoadAsync() As Task
        Try
            rows = Await NasAccount.RequestsAsync()
            grid.Rows.Clear()
            For Each request In rows
                grid.Rows.Add(request.Name, request.Email, request.Created.ToString("dd.MM.yyyy HH:mm"), If(request.Source = "windows", "Windows", "veeb"))
            Next
            If rows.Count = 0 AndAlso message.Text = "" Then message.Text = "Ootavaid taotlusi ei ole."
            approveButton.Enabled = rows.Count > 0
            rejectButton.Enabled = rows.Count > 0
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = "NAS-ist ei saanud laadida: " & ex.Message
        End Try
    End Function

    Private Async Function DecideAsync(approve As Boolean) As Task
        If grid.CurrentRow Is Nothing OrElse grid.CurrentRow.Index >= rows.Count Then Return
        Dim request = rows(grid.CurrentRow.Index)
        approveButton.Enabled = False : rejectButton.Enabled = False
        Try
            Await NasAccount.DecideRequestAsync(request.Id, approve)
            message.Text = If(approve, request.Name & ": konto kinnitati. Ta logib sisse e-posti " & request.Email & " ja nimega " & request.Name & ".", request.Name & ": taotlus lükati tagasi.")
        Catch ex As Exception When TypeOf ex Is NasAccount.NasException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TaskCanceledException
            message.Text = ex.Message
        End Try
        Await LoadAsync()
    End Function
End Class
