Imports System.Drawing
Imports System.Windows.Forms

''' <summary>Teate liik: värv ja märk (✓ ! ✕ i) on igas vaates samad.</summary>
Friend Enum ToastKind
    Success
    Warning
    Failure
    Info
End Enum

''' <summary>
''' 1.13.76 (kasutaja 22.12.2026: "analüüsi kõik vaated, et oleks silmaga näha"; valikud: tulemuse teade, olekuvärvid, suurem tekst):
''' tulemuse teade põhiakna paremas alanurgas. Enne oli salvestuse/ekspordi/saatmise tulemus kas aken, mida pidi "OK"-ga
''' sulgema (Painutus), või väike rida olekuribal (Eralda detailid), mis jäi märkamata. Teade kaob ise (õnnestumine 6 s,
''' hoiatus 10 s, viga 14 s; hiir peal = ootab), sellel võib olla nupp (nt "Ava kaust"). Sama akna uus teade asendab vana.
''' </summary>
Friend NotInheritable Class UiToast
    Inherits Panel

    Private Const ToastName As String = "LehemeistriTeade"
    Private ReadOnly accent As Color
    Private ReadOnly hideTimer As New Timer()
    Private ReadOnly lifetime As Integer

    ' 1.44.1: mõõdud on 96 DPI pikslites; suurema skaleeringuga ekraanil lõikas teade muidu nupu alt ära.
    Private Sub New(text As String, kind As ToastKind, actionText As String, action As Action, dpi As Integer)
        Dim px = Function(value As Integer) CInt(value * Math.Max(96, dpi) / 96.0)
        Name = ToastName
        accent = AccentOf(kind)
        lifetime = If(kind = ToastKind.Failure, 14000, If(kind = ToastKind.Warning, 10000, 6000))
        BackColor = If(AppTheme.Dark, Color.FromArgb(31, 39, 50), Color.White)
        ForeColor = If(AppTheme.Dark, Color.FromArgb(228, 236, 244), AppTheme.Ink)
        Padding = New Padding(px(18), px(12), px(10), px(12))
        AccessibleRole = AccessibleRole.Alert
        AccessibleName = text
        DoubleBuffered = True
        Dim layout As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 2, .BackColor = Color.Transparent, .AutoSize = True}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim mark As New Label With {.Text = MarkOf(kind), .AutoSize = False, .Size = New Size(px(30), px(30)), .TextAlign = ContentAlignment.MiddleCenter,
            .Font = New Font("Segoe UI", 12, FontStyle.Bold), .ForeColor = BackColor, .BackColor = accent, .Margin = New Padding(0, 2, 10, 0)}
        AddHandler mark.Paint, Sub(sender, e)
                                   ' Ümmargune märk: nurgad akna taustaga üle.
                                   e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                                   Using path As New Drawing2D.GraphicsPath()
                                       path.AddRectangle(New Rectangle(-1, -1, mark.Width + 2, mark.Height + 2))
                                       path.AddEllipse(0, 0, mark.Width - 1, mark.Height - 1)
                                       Using back As New SolidBrush(BackColor)
                                           e.Graphics.FillPath(back, path)
                                       End Using
                                   End Using
                               End Sub
        Dim message As New Label With {.Text = text, .AutoSize = True, .MaximumSize = New Size(px(400), 0), .Font = New Font("Segoe UI", 10.5F),
            .ForeColor = ForeColor, .Margin = New Padding(0, 6, 6, 0), .UseMnemonic = False}
        Dim closeLabel As New Label With {.Text = "×", .AutoSize = True, .Font = New Font("Segoe UI", 14), .ForeColor = AppTheme.MutedText,
            .Cursor = Cursors.Hand, .Margin = New Padding(4, 0, 0, 0), .AccessibleName = "Sulge teade", .AccessibleRole = AccessibleRole.PushButton}
        AddHandler closeLabel.Click, Sub() Close()
        layout.Controls.Add(mark, 0, 0)
        layout.SetRowSpan(mark, 2)
        layout.Controls.Add(message, 1, 0)
        layout.Controls.Add(closeLabel, 2, 0)
        If Not String.IsNullOrEmpty(actionText) AndAlso action IsNot Nothing Then
            Dim button As New Button With {.Text = DxfSorter.UiText.Translate(actionText), .AutoSize = True, .FlatStyle = FlatStyle.Flat,
                .ForeColor = accent, .BackColor = BackColor, .Margin = New Padding(0, 8, 0, 0), .Cursor = Cursors.Hand}
            button.FlatAppearance.BorderColor = accent
            AddHandler button.Click, Sub()
                                         Close()
                                         action()
                                     End Sub
            layout.Controls.Add(button, 1, 1)
        End If
        Controls.Add(layout)
        Dim preferred = layout.GetPreferredSize(New Size(px(520), 0))
        Size = New Size(Math.Min(px(560), preferred.Width + Padding.Horizontal), preferred.Height + Padding.Vertical + px(6))
        hideTimer.Interval = lifetime
        AddHandler hideTimer.Tick, Sub() Close()
        ' Hiir teate peal: teade ei kao lugemise ajal.
        For Each part As Control In New Control() {Me, layout, message, mark}
            AddHandler part.MouseEnter, Sub() hideTimer.Stop()
            AddHandler part.MouseLeave, Sub() If Not IsDisposed AndAlso Not ClientRectangle.Contains(PointToClient(Cursor.Position)) Then hideTimer.Start()
        Next
    End Sub

    ''' <summary>Näita teadet selle akna (ka Painutuse vaate puhul põhiakna) paremas alanurgas.</summary>
    Friend Shared Sub Notify(owner As Control, text As String, Optional kind As ToastKind = ToastKind.Success,
                           Optional actionText As String = Nothing, Optional action As Action = Nothing)
        If owner Is Nothing OrElse owner.IsDisposed OrElse String.IsNullOrWhiteSpace(text) Then Return
        If owner.InvokeRequired Then
            owner.BeginInvoke(Sub() Notify(owner, text, kind, actionText, action))
            Return
        End If
        Dim host = TryCast(owner.TopLevelControl, Form)
        If host Is Nothing Then host = owner.FindForm()
        If host Is Nothing OrElse host.IsDisposed Then Return
        For Each old In host.Controls.Find(ToastName, False)
            old.Dispose()
        Next
        Dim toast As New UiToast(If(text.Length > 400, text.Substring(0, 397) & "…", text), kind, actionText, action, host.DeviceDpi)
        host.Controls.Add(toast)
        toast.Place()
        toast.Anchor = AnchorStyles.Bottom Or AnchorStyles.Right
        toast.BringToFront()
        toast.hideTimer.Start()
    End Sub

    ''' <summary>Näita kausta Windows Exploreris (teate nupp "Ava kaust").</summary>
    Friend Shared Sub NotifyFolder(owner As Control, text As String, folder As String, Optional kind As ToastKind = ToastKind.Success)
        If String.IsNullOrEmpty(folder) OrElse Not IO.Directory.Exists(folder) Then
            Notify(owner, text, kind)
            Return
        End If
        Notify(owner, text, kind, "Ava kaust", Sub()
                                                Try
                                                    Process.Start(New ProcessStartInfo("explorer.exe", """" & folder & """") With {.UseShellExecute = True})
                                                Catch ex As System.ComponentModel.Win32Exception
                                                    Diagnostics.Record("Kausta avamine", ex)
                                                End Try
                                            End Sub)
    End Sub

    Private Sub Place()
        Dim host = Parent
        If host Is Nothing Then Return
        Dim bottomSpace = host.Controls.OfType(Of StatusStrip)().Where(Function(s) s.Visible).Sum(Function(s) s.Height)
        Location = New Point(Math.Max(8, host.ClientSize.Width - Width - 18), Math.Max(8, host.ClientSize.Height - Height - bottomSpace - 14))
    End Sub

    Private Sub Close()
        hideTimer.Stop()
        If Not IsDisposed Then Dispose()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Using bar As New SolidBrush(accent)
            e.Graphics.FillRectangle(bar, 0, 0, 6, Height)
        End Using
        Using edge As New Pen(Color.FromArgb(120, accent))
            e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1)
        End Using
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then hideTimer.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    Private Shared Function AccentOf(kind As ToastKind) As Color
        Select Case kind
            Case ToastKind.Failure : Return AppTheme.ErrorText
            Case ToastKind.Warning : Return AppTheme.WarningText
            Case ToastKind.Info : Return AppTheme.InfoText
            Case Else : Return AppTheme.SuccessText
        End Select
    End Function

    Private Shared Function MarkOf(kind As ToastKind) As String
        Select Case kind
            Case ToastKind.Failure : Return "✕"
            Case ToastKind.Warning : Return "!"
            Case ToastKind.Info : Return "i"
            Case Else : Return "✓"
        End Select
    End Function
End Class

''' <summary>1.13.76: tabelite olekulahtrid ühte moodi (nagu Laserile): korras roheline, kontrollida kollane, viga punane taust.</summary>
Friend NotInheritable Class StatusCell
    Private Sub New()
    End Sub

    Friend Shared ReadOnly GoodBack As Color = Color.FromArgb(214, 240, 218)
    Friend Shared ReadOnly CheckBack As Color = Color.FromArgb(255, 236, 200)
    Friend Shared ReadOnly BadBack As Color = Color.FromArgb(250, 214, 214)

    Friend Shared Sub Apply(style As DataGridViewCellStyle, kind As ToastKind)
        style.BackColor = If(kind = ToastKind.Success, GoodBack, If(kind = ToastKind.Warning, CheckBack, BadBack))
        style.ForeColor = AppTheme.Ink
        style.SelectionBackColor = If(kind = ToastKind.Success, Color.FromArgb(150, 210, 165), If(kind = ToastKind.Warning, Color.FromArgb(240, 200, 130), Color.FromArgb(235, 160, 160)))
        style.SelectionForeColor = AppTheme.Ink
    End Sub
End Class
