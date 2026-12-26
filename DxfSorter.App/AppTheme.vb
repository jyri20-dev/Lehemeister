Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Friend Module AppTheme
    Friend Const ProductName As String = "Lehemeister"
    Friend Const AuthorName As String = "Jüri Vahter"
    ''' <summary>1.19.0 (kasutaja 23.12.2026: "alati uuenda ka siin, mis versioonini on jõutud ja kuupäev"): praegune versioon ja selle
    ''' kuupäev Help-akna jaoks, kujul versioon|kuupäev. UUENDA IGA VERSIOONIGA koos vbproj-i Version-iga. Kui siinne versioon ei
    ''' ole programmi oma, näitab Help ainult versiooni (vana kuupäeva ei näidata).</summary>
    Friend Const VersionStamp As String = "1.44.2|26.12.2026"
    ''' <summary>Esimene versioon (kasutaja 23.12.2026: "algus on esimene versioon 0.1, jaanuar").</summary>
    Friend Const FirstVersionText As String = "0.1 – jaanuar 2026"

    ''' <summary>"1.19.0 (23.12.2026)"; ilma kuupäevata, kui VersionStamp on uuendamata.</summary>
    Friend Function CurrentVersionText() As String
        Dim version = GetType(AppTheme).Assembly.GetName().Version.ToString(3)
        Dim parts = VersionStamp.Split("|"c)
        Return version & If(parts.Length = 2 AndAlso parts(0) = version, " (" & parts(1) & ")", "")
    End Function
    Private ReadOnly DrawingIcon As Icon = LoadIcon()
    Private ReadOnly BrandMark As Bitmap = DrawingIcon?.ToBitmap()
    ' Tume vaade (kasutaja 19.12.2026: "tee ka tume vaade lehemeistrile juurde"). Valik on failis teema.txt ("tume" / "hele") ja
    ' loetakse käivitamisel; vahetus olekuriba nupust nõuab taaskäivitust, sest värvid määratakse akende loomisel.
    ' Joonise- ja 3D-vaated jäävad ka tumedas vaates valgeks: joonis on tehtud valgele taustale.
    Private ReadOnly ThemeFile As String = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DxfSorter", "teema.txt")
    Friend ReadOnly Dark As Boolean = ReadDark()
    ''' <summary>Tume tekst heledale pinnale (valged joonisevaated, värvilised tabelilahtrid) mõlemas vaates.</summary>
    Friend ReadOnly Ink As Color = Color.FromArgb(19, 38, 57)
    Private ReadOnly Background As Color = If(Dark, Color.FromArgb(21, 27, 35), Color.FromArgb(234, 240, 246))
    Private ReadOnly Surface As Color = If(Dark, Color.FromArgb(31, 39, 50), Color.White)
    Private ReadOnly Input As Color = If(Dark, Color.FromArgb(43, 53, 67), Color.FromArgb(243, 247, 251))
    Private ReadOnly Border As Color = If(Dark, Color.FromArgb(64, 78, 96), Color.FromArgb(207, 220, 233))
    Private ReadOnly TextColor As Color = If(Dark, Color.FromArgb(228, 236, 244), Ink)
    Private ReadOnly Muted As Color = If(Dark, Color.FromArgb(156, 172, 190), Color.FromArgb(70, 91, 111))
    Private ReadOnly Accent As Color = If(Dark, Color.FromArgb(0, 122, 148), Color.FromArgb(0, 98, 120))
    Private ReadOnly AccentHover As Color = If(Dark, Color.FromArgb(0, 142, 170), Color.FromArgb(0, 78, 98))
    Private ReadOnly Navy As Color = If(Dark, Color.FromArgb(12, 18, 26), Color.FromArgb(18, 38, 59))
    Private ReadOnly NavyHover As Color = If(Dark, Color.FromArgb(38, 52, 70), Color.FromArgb(43, 66, 89))
    Private ReadOnly HeaderText As Color = Color.FromArgb(229, 239, 248)
    Private ReadOnly Selection As Color = If(Dark, Color.FromArgb(0, 84, 104), Color.FromArgb(216, 238, 241))
    Private ReadOnly AlternateRow As Color = If(Dark, Color.FromArgb(36, 45, 57), Color.FromArgb(248, 250, 253))
    ' 1.13.32: tähendusega värvid teema taustal olevale tekstile (viga, hoiatus, korras, vihje, hall) ja otsingu tabamuse rida.
    ' Mõlemas vaates loetavad (kontrast teema taustadega vähemalt 4,5:1). Kasuta neid kõva Color.Firebrick / Color.FromArgb(...) asemel;
    ' pöördu alati kujul AppTheme.ErrorText (moodul on kogu nimeruumis nähtav).
    Friend ReadOnly ErrorText As Color = If(Dark, Color.FromArgb(255, 138, 128), Color.FromArgb(178, 34, 34))
    Friend ReadOnly WarningText As Color = If(Dark, Color.FromArgb(255, 196, 100), Color.FromArgb(140, 76, 0))
    Friend ReadOnly SuccessText As Color = If(Dark, Color.FromArgb(110, 220, 150), Color.FromArgb(0, 104, 56))
    Friend ReadOnly InfoText As Color = If(Dark, Color.FromArgb(130, 185, 255), Color.FromArgb(0, 70, 160))
    Friend ReadOnly MutedText As Color = Muted
    Friend ReadOnly HighlightBack As Color = If(Dark, Color.FromArgb(96, 74, 0), Color.FromArgb(255, 244, 196))
    Friend ReadOnly HighlightText As Color = If(Dark, Color.FromArgb(255, 244, 214), Ink)
    ' 1.13.78 (kasutaja 22.12.2026: "erinevad inimesed kurdavad, nupud jne ei mahu ekraanile ära ning jäävad poolikult"): väike ekraan
    ' või suur Windowsi skaleering (nt sülearvuti 150%). Ekraani tööala loogilistes pikslites (96 DPI järgi); kui see on alla 800 kõrge
    ' või alla 1300 lai, on vaade kompaktne: põhikiri 11 → 10 pt, suuremad kirjad samas suhtes väiksemad, nupud ja tabeliread madalamad.
    Friend ReadOnly LogicalScreenRoom As Size = MeasureScreenRoom()
    Friend ReadOnly CompactScreen As Boolean = LogicalScreenRoom.Height < 800 OrElse LogicalScreenRoom.Width < 1300
    Private ReadOnly compactFonts As New HashSet(Of Font)
    Private ReadOnly clippedReported As New HashSet(Of String)(StringComparer.Ordinal)

    Private Function MeasureScreenRoom() As Size
        Dim primary = Screen.PrimaryScreen
        If primary Is Nothing Then Return New Size(1920, 1040)
        Dim area = primary.WorkingArea
        Dim dpi As Single = 96
        Try
            Using desktop = Graphics.FromHwnd(IntPtr.Zero)
                dpi = Math.Max(96.0F, desktop.DpiX)
            End Using
        Catch ex As Exception When TypeOf ex Is ExternalException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is OutOfMemoryException
            dpi = 96
        End Try
        Return New Size(CInt(area.Width * 96 / dpi), CInt(area.Height * 96 / dpi))
    End Function

    <DllImport("dwmapi.dll")>
    Private Function DwmSetWindowAttribute(window As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
    End Function

    Private Function ReadDark() As Boolean
        Try
            Return IO.File.Exists(ThemeFile) AndAlso IO.File.ReadAllText(ThemeFile).Trim().Equals("tume", StringComparison.OrdinalIgnoreCase)
        Catch ex As IO.IOException
            Return False
        Catch ex As UnauthorizedAccessException
            Return False
        End Try
    End Function

    Private Function IsLight(color As Color) As Boolean
        Return color.A > 0 AndAlso (color.R * 299 + color.G * 587 + color.B * 114) \ 1000 > 160
    End Function

    ' Menüüde ja olekuriba värvid tumedas vaates (vaikimisi joonistab Windows need heledana).
    Private NotInheritable Class DarkColors
        Inherits ProfessionalColorTable

        Public Overrides ReadOnly Property ToolStripDropDownBackground As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property MenuBorder As Color
            Get
                Return Border
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemBorder As Color
            Get
                Return Accent
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelected As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelectedGradientBegin As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelectedGradientEnd As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemPressedGradientBegin As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemPressedGradientEnd As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property MenuStripGradientBegin As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property MenuStripGradientEnd As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ToolStripGradientBegin As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ToolStripGradientMiddle As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property ToolStripGradientEnd As Color
            Get
                Return Surface
            End Get
        End Property
        Public Overrides ReadOnly Property StatusStripGradientBegin As Color
            Get
                Return Background
            End Get
        End Property
        Public Overrides ReadOnly Property StatusStripGradientEnd As Color
            Get
                Return Background
            End Get
        End Property
        Public Overrides ReadOnly Property SeparatorDark As Color
            Get
                Return Border
            End Get
        End Property
        Public Overrides ReadOnly Property SeparatorLight As Color
            Get
                Return Border
            End Get
        End Property
        Public Overrides ReadOnly Property ButtonSelectedGradientBegin As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property ButtonSelectedGradientEnd As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property ButtonSelectedBorder As Color
            Get
                Return Accent
            End Get
        End Property
        Public Overrides ReadOnly Property ButtonPressedGradientBegin As Color
            Get
                Return Input
            End Get
        End Property
        Public Overrides ReadOnly Property ButtonPressedGradientEnd As Color
            Get
                Return Input
            End Get
        End Property
    End Class

    Private NotInheritable Class DarkRenderer
        Inherits ToolStripProfessionalRenderer

        Public Sub New()
            MyBase.New(New DarkColors())
        End Sub

        Protected Overrides Sub OnRenderItemText(e As ToolStripItemTextRenderEventArgs)
            e.TextColor = If(e.Item.Enabled, TextColor, Muted)
            MyBase.OnRenderItemText(e)
        End Sub

        Protected Overrides Sub OnRenderArrow(e As ToolStripArrowRenderEventArgs)
            e.ArrowColor = TextColor
            MyBase.OnRenderArrow(e)
        End Sub
    End Class

    ' Tume tiitliriba (Windows 10 2004+ ja 11); vanemas Windowsis jääb riba heledaks.
    Private Sub DarkTitleBar(form As Form)
        Try
            Dim enabled = 1
            DwmSetWindowAttribute(form.Handle, 20, enabled, 4)
        Catch ex As DllNotFoundException
        Catch ex As EntryPointNotFoundException
        End Try
    End Sub

    Friend Sub ToggleTheme(form As Form)
        Try
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(ThemeFile))
            IO.File.WriteAllText(ThemeFile, If(Dark, "hele", "tume"))
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            UiMessage.Show(form, "Vaate valikut ei saanud salvestada: " & ex.Message, ProductName, MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End Try
        If UiMessage.Show(form, If(Dark, "Hele", "Tume") & " vaade hakkab kehtima pärast programmi taaskäivitamist." & Environment.NewLine & Environment.NewLine &
                           "Taaskäivitan kohe? Salvestamata töö (avatud joonis, sisestatud mõõdud) läheb kaotsi.", ProductName,
                           MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            Application.Restart()
        Catch ex As Exception When TypeOf ex Is NotSupportedException OrElse TypeOf ex Is InvalidOperationException
            UiMessage.Show(form, "Sulge programm ja ava see uuesti, siis on uus vaade peal.", ProductName, MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub

    Private Function LoadIcon() As Icon
        Using stream = GetType(MainForm).Assembly.GetManifestResourceStream("Lehemeister.ico")
            If stream Is Nothing Then Return Nothing
            Using resourceIcon As New Icon(stream, 64, 64)
                Return DirectCast(resourceIcon.Clone(), Icon)
            End Using
        End Using
    End Function

    Public Function WorkspaceBrand() As Control
        Dim panel As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False,
            .Margin = New Padding(0, 0, 24, 0), .Anchor = AnchorStyles.Left}
        If BrandMark IsNot Nothing Then
            panel.Controls.Add(New PictureBox With {.Image = BrandMark, .Size = If(CompactScreen, New Size(38, 38), New Size(46, 46)), .SizeMode = PictureBoxSizeMode.Zoom,
                .Margin = New Padding(0, 0, 9, 0), .Anchor = AnchorStyles.Left})
        End If
        panel.Controls.Add(New Label With {.Text = ProductName, .AutoSize = True, .Font = New Font("Segoe UI", 19, FontStyle.Bold),
            .Margin = Padding.Empty, .Anchor = AnchorStyles.Left})
        Return panel
    End Function

    Public Function Header(title As String, subtitle As String) As Control
        Dim panel As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .RowCount = 2, .ColumnCount = 1, .Margin = New Padding(0, 0, 0, If(CompactScreen, 6, 12))}
        panel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        panel.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        panel.Controls.Add(New Label With {.Text = title, .Dock = DockStyle.Fill, .AutoSize = True, .Font = New Font("Segoe UI", 23, FontStyle.Bold)}, 0, 0)
        panel.Controls.Add(New Label With {.Text = subtitle, .Dock = DockStyle.Fill, .AutoSize = True, .Tag = "muted"}, 0, 1)
        Return panel
    End Function

    Public Sub Initialize(form As Form)
        form.SuspendLayout()
        form.AutoScaleMode = AutoScaleMode.Dpi
        form.AutoScaleDimensions = New SizeF(96, 96)
        form.Font = New Font("Segoe UI", If(CompactScreen, 10, 11))
    End Sub

    Public Sub Apply(form As Form, Optional showStatus As Boolean = True)
        form.BackColor = Background
        form.ForeColor = TextColor
        If Dark Then
            If Not TypeOf ToolStripManager.Renderer Is DarkRenderer Then ToolStripManager.Renderer = New DarkRenderer()
            If form.IsHandleCreated Then DarkTitleBar(form)
            AddHandler form.HandleCreated, Sub() DarkTitleBar(form)
        End If
        If DrawingIcon IsNot Nothing Then form.Icon = DirectCast(DrawingIcon.Clone(), Icon)
        For Each control As Control In form.Controls
            Style(control)
        Next
        If showStatus Then AddStatusStrip(form)
        ' 1.13.47: tekstid valitud keelde (eesti keeles ei muuda midagi).
        UiTranslate.Attach(form)
        form.ResumeLayout(True)
        AddHandler form.Shown, Sub()
                                   Dim area = Screen.FromControl(form).WorkingArea
                                   Dim limit As New Size(Math.Max(480, area.Width - 40), Math.Max(400, area.Height - 40))
                                   form.MinimumSize = New Size(Math.Min(form.MinimumSize.Width, limit.Width), Math.Min(form.MinimumSize.Height, limit.Height))
                                   ' 1.13.78: fikseeritud suurusega dialoog kasvab, kui sisu (suurem kiri või skaleering) sinna ei mahu.
                                   If form.TopLevel AndAlso (form.FormBorderStyle = FormBorderStyle.FixedDialog OrElse form.FormBorderStyle = FormBorderStyle.FixedSingle) Then GrowToContent(form, limit)
                                   If form.WindowState = FormWindowState.Normal AndAlso (form.Width > limit.Width OrElse form.Height > limit.Height) Then
                                       form.Size = New Size(Math.Min(form.Width, limit.Width), Math.Min(form.Height, limit.Height))
                                       form.Location = New Point(area.Left + (area.Width - form.Width) \ 2, area.Top + (area.Height - form.Height) \ 2)
                                   End If
                               End Sub
        WatchClipping(form)
    End Sub

    ''' <summary>Suurendab dialoogi nii, et täitev sisu mahub ära (ainult kasvab, ekraani piires).</summary>
    Private Sub GrowToContent(form As Form, limit As Size)
        Dim docked = 0
        For Each child As Control In form.Controls
            If child.Visible AndAlso (child.Dock = DockStyle.Top OrElse child.Dock = DockStyle.Bottom) Then docked += child.Height
        Next
        Dim need = form.ClientSize
        For Each child As Control In form.Controls
            If Not child.Visible OrElse child.Dock <> DockStyle.Fill Then Continue For
            Dim room = form.ClientSize.Width - form.Padding.Horizontal - child.Margin.Horizontal
            Dim wanted = child.GetPreferredSize(New Size(Math.Max(1, room), 0))
            need = New Size(Math.Max(need.Width, wanted.Width + form.Padding.Horizontal + child.Margin.Horizontal),
                            Math.Max(need.Height, wanted.Height + form.Padding.Vertical + child.Margin.Vertical + docked))
        Next
        If need = form.ClientSize Then Return
        Dim frame = form.Size - form.ClientSize
        Dim grown As New Size(Math.Min(need.Width + frame.Width, limit.Width), Math.Min(need.Height + frame.Height, limit.Height))
        If grown.Width <= form.Width AndAlso grown.Height <= form.Height Then Return
        Dim center As New Point(form.Left + form.Width \ 2, form.Top + form.Height \ 2)
        form.Size = New Size(Math.Max(form.Width, grown.Width), Math.Max(form.Height, grown.Height))
        form.Location = New Point(center.X - form.Width \ 2, center.Y - form.Height \ 2)
        Diagnostics.EventInfo("Paigutus", form.GetType().Name & " / " & form.Text & ": dialoog suurendati sisu järgi " & form.ClientSize.ToString())
    End Sub

    ' 1.13.78: nupp või valik, mis jääb akna või ekraani servast poolikult välja ja pole kerimisalas, läheb logisse reaga
    ' "Paigutuse hoiatus" koos akna suuruse, DPI ja ekraani tööalaga. Päevalogiga jõuab see Haldus → Vead alla, nii on näha,
    ' millises vaates ja millise ekraaniga midagi ei mahu. Iga nupp üks kord käivituse kohta (kokku kuni 30).
    Private Sub WatchClipping(form As Form)
        Dim delay As New System.Windows.Forms.Timer With {.Interval = 2500}
        AddHandler delay.Tick, Sub()
                                   delay.Stop()
                                   If form.IsDisposed OrElse Not form.Visible OrElse form.WindowState = FormWindowState.Minimized OrElse form.ClientSize.Width < 100 OrElse form.ClientSize.Height < 100 Then Return
                                   Try
                                       FindClipped(form, form)
                                   Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
                                       Diagnostics.EventInfo("Paigutuse kontroll", ex.Message)
                                   End Try
                               End Sub
        Dim again As EventHandler = Sub(sender, e)
                                        If clippedReported.Count >= 30 OrElse form.IsDisposed Then Return
                                        delay.Stop()
                                        delay.Start()
                                    End Sub
        AddHandler form.Shown, again
        AddHandler form.Resize, again
        AddHandler form.VisibleChanged, again
        AddHandler form.Disposed, Sub() delay.Dispose()
    End Sub

    Private Sub FindClipped(form As Form, parent As Control)
        For Each control As Control In parent.Controls
            If Not control.Visible OrElse TypeOf control Is DataGridView Then Continue For
            ' Kerimisalas (nt Painutuse vasak veerg) võib nupp ajutiselt serva taga olla – selle saab kerides kätte.
            Dim scroller = TryCast(control, ScrollableControl)
            If scroller IsNot Nothing AndAlso scroller.AutoScroll Then Continue For
            If TypeOf control Is ButtonBase OrElse TypeOf control Is ComboBox Then CheckClipped(form, control)
            If control.HasChildren Then FindClipped(form, control)
        Next
    End Sub

    Private Sub CheckClipped(form As Form, control As Control)
        If control.Width <= 0 OrElse control.Height <= 0 OrElse clippedReported.Count >= 30 Then Return
        Dim full = control.RectangleToScreen(control.ClientRectangle)
        Dim seen = full
        Dim ancestor = control.Parent
        While ancestor IsNot Nothing
            seen.Intersect(ancestor.RectangleToScreen(ancestor.ClientRectangle))
            ancestor = ancestor.Parent
        End While
        Dim screenArea = Screen.FromRectangle(full).WorkingArea
        seen.Intersect(screenArea)
        Dim fullArea = CLng(full.Width) * full.Height
        Dim seenArea = If(seen.Width <= 0 OrElse seen.Height <= 0, 0L, CLng(seen.Width) * seen.Height)
        If seenArea * 100 >= fullArea * 95 Then Return
        Dim owner = control.FindForm()
        Dim place As New List(Of String)
        Dim holder = control.Parent
        While holder IsNot Nothing AndAlso place.Count < 3 AndAlso Not TypeOf holder Is Form
            place.Add(If(holder.Name <> "", holder.Name, holder.GetType().Name))
            holder = holder.Parent
        End While
        Dim key = If(owner Is Nothing, "", owner.GetType().Name) & "|" & String.Join("/", place) & "|" & control.Name & "|" & control.Text
        If Not clippedReported.Add(key) Then Return
        Dim percent = CInt(Math.Round(100.0 * seenArea / Math.Max(1L, fullArea)))
        Diagnostics.EventInfo("Paigutuse hoiatus", "Ei mahu ära: " & ChrW(34) & control.Text & ChrW(34) & " (" & control.GetType().Name & ", vaade " &
            If(owner Is Nothing, "?", owner.GetType().Name) & ", " & String.Join(" < ", place) & "), nähtav " & percent.ToString() & "%; aken " &
            form.GetType().Name & " " & form.ClientSize.Width.ToString() & "x" & form.ClientSize.Height.ToString() & " " & form.WindowState.ToString() &
            "; DPI " & form.DeviceDpi.ToString() & "; ekraani tööala " & screenArea.Width.ToString() & "x" & screenArea.Height.ToString() &
            "; loogiliselt " & LogicalScreenRoom.Width.ToString() & "x" & LogicalScreenRoom.Height.ToString() & "; kompaktne " & If(CompactScreen, "jah", "ei"),
            eventKind:="layout_warning")
    End Sub

    ''' <summary>Kompaktses vaates eraldi määratud suurem kiri (pealkirjad, otsus) samas suhtes väiksemaks: 11 pt → 10 pt.</summary>
    Private Sub CompactFont(control As Control)
        Dim parent = control.Parent
        If parent Is Nothing Then Return
        Dim own = control.Font
        If ReferenceEquals(own, parent.Font) OrElse compactFonts.Contains(own) OrElse own.SizeInPoints <= 10.5F Then Return
        Dim smaller As New Font(own.FontFamily, own.SizeInPoints * 10.0F / 11.0F, own.Style, GraphicsUnit.Point)
        compactFonts.Add(smaller)
        control.Font = smaller
    End Sub

    Private Sub AddStatusStrip(form As Form)
        ' 1.13.76: olekuriba tekst 9 → 10 pt (kasutaja: suurem ja selgem tekst).
        Dim status As New StatusStrip With {.Dock = DockStyle.Bottom, .SizingGrip = False, .BackColor = Background, .ForeColor = TextColor, .Font = New Font("Segoe UI", If(CompactScreen, 9, 10)), .ShowItemToolTips = True}
        If Dark Then status.Renderer = New DarkRenderer()
        Dim author As New ToolStripStatusLabel("Autor: " & AuthorName) With {.ForeColor = Muted, .Margin = New Padding(16, 0, 12, 0)}
        Dim notice As New ToolStripStatusLabel("Probleemide teated ilmuvad siia") With {.Name = "DiagnosticNotice", .Spring = True, .TextAlign = ContentAlignment.MiddleLeft, .ForeColor = Muted}
        Dim report As New ToolStripButton("Arendusraport (7 päeva)")
        Dim logs As New ToolStripButton("Logid")
        Dim theme As New ToolStripButton(If(Dark, "Hele vaade", "Tume vaade")) With {.ToolTipText = "Vaheta hele ja tume vaade (kehtib pärast taaskäivitamist)"}
        AddHandler theme.Click, Sub() ToggleTheme(form)
        status.Items.AddRange(New ToolStripItem() {author, notice, theme, report, logs})
        form.Controls.Add(status)
        Dim trace As New ActivityTrace(form, notice)
        AddHandler logs.Click, Sub() Diagnostics.OpenFolder(form)
        AddHandler notice.Click, Sub() Diagnostics.OpenFolder(form)
        AddHandler report.Click, Async Sub()
                                     report.Enabled = False
                                     Try
                                         Await Diagnostics.ExportReportAsync(form)
                                     Finally
                                         If Not form.IsDisposed Then report.Enabled = True
                                     End Try
                                 End Sub
    End Sub

    ''' <summary>1.13.32: lühike kinnitus akna olekuribale (sama väli, kuhu tulevad probleemide teated), nt salvestamise järel.
    ''' Kirjutab eelmise teate üle; järgmine viga või hoiatus kirjutab omakorda selle üle.</summary>
    Public Sub StatusMessage(form As Form, message As String)
        If form Is Nothing OrElse form.IsDisposed OrElse String.IsNullOrEmpty(message) Then Return
        For Each strip In form.Controls.OfType(Of StatusStrip)()
            For Each item In strip.Items.Find("DiagnosticNotice", False)
                Dim label = TryCast(item, ToolStripStatusLabel)
                If label Is Nothing Then Continue For
                label.Text = If(message.Length > 150, message.Substring(0, 147) & "…", message)
                label.ToolTipText = message
                label.ForeColor = SuccessText
                label.IsLink = False
                label.AccessibleName = message
                label.Tag = Nothing
            Next
        Next
        ' 1.13.76: olekuriba rida jäi märkamata – sama tekst ka teatena akna nurgas.
        UiToast.Notify(form, message)
    End Sub

    ' Päise aktiivse vaate nupp: sama kujundus mis "primary" nupul, aga vahetatav pärast teema rakendamist.
    Public Sub Highlight(button As Button, active As Boolean)
        Dim navigation = CStr(button.Tag) = "workspace-tab"
        button.FlatAppearance.BorderSize = If(active, 0, 1)
        button.FlatAppearance.BorderColor = If(navigation, NavyHover, Border)
        button.FlatAppearance.MouseOverBackColor = If(active, AccentHover, If(navigation, NavyHover, Input))
        button.BackColor = If(active, Accent, If(navigation, Navy, Surface))
        button.ForeColor = If(active, Color.White, If(navigation, HeaderText, TextColor))
        ' 1.13.53: kustutav nupp (Tag "danger", nt Painutuse Puhasta) punase tekstiga ja punaka hõljumisega.
        If CStr(button.Tag) = "danger" AndAlso Not active Then
            button.ForeColor = ErrorText
            button.FlatAppearance.MouseOverBackColor = If(Dark, Color.FromArgb(70, 36, 36), Color.FromArgb(253, 236, 236))
        End If
    End Sub

    <DllImport("uxtheme.dll", CharSet:=CharSet.Unicode)>
    Private Function SetWindowTheme(window As IntPtr, appName As String, idList As String) As Integer
    End Function

    ' Tume vaade: kerimisribad tumedaks (süsteemi enda tume ribakujundus; kus seda ei ole, jääb senine riba). 1.44.0.
    Private Sub DarkBars(control As Control)
        If TypeOf control Is Form OrElse Not (TypeOf control Is ScrollableControl OrElse TypeOf control Is ListView OrElse TypeOf control Is TreeView OrElse TypeOf control Is ListBox OrElse
                TypeOf control Is TextBoxBase OrElse TypeOf control Is ScrollBar) Then Return
        Dim paint As EventHandler = Sub() SetWindowTheme(control.Handle, "DarkMode_Explorer", Nothing)
        If control.IsHandleCreated Then paint(control, EventArgs.Empty)
        AddHandler control.HandleCreated, paint
    End Sub

    ' Tume vaade: süsteem joonistab keelatud nupu teksti tumehallina, tumedal nupul ei olnud seda lugeda (1.44.0).
    Private Sub PaintOffText(sender As Object, e As PaintEventArgs)
        Dim button = DirectCast(sender, Button)
        If button.Enabled OrElse button.Text = "" OrElse button.Image IsNot Nothing Then Return
        Dim room = Rectangle.Inflate(button.ClientRectangle, -2, -2)
        Using back As New SolidBrush(button.BackColor)
            e.Graphics.FillRectangle(back, room)
        End Using
        Dim flags = TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.HidePrefix
        Select Case button.TextAlign
            Case ContentAlignment.TopLeft, ContentAlignment.MiddleLeft, ContentAlignment.BottomLeft : flags = flags Or TextFormatFlags.Left
            Case ContentAlignment.TopRight, ContentAlignment.MiddleRight, ContentAlignment.BottomRight : flags = flags Or TextFormatFlags.Right
            Case Else : flags = flags Or TextFormatFlags.HorizontalCenter
        End Select
        Dim inner As New Rectangle(button.Padding.Left, button.Padding.Top, button.ClientSize.Width - button.Padding.Horizontal, button.ClientSize.Height - button.Padding.Vertical)
        Dim ink = Color.FromArgb((3 * Muted.R + button.BackColor.R) \ 4, (3 * Muted.G + button.BackColor.G) \ 4, (3 * Muted.B + button.BackColor.B) \ 4)
        TextRenderer.DrawText(e.Graphics, button.Text, button.Font, inner, ink, flags)
    End Sub

    ' Õhuke eraldusjoon (nt päise all); värv tuleb teemast.
    Public Function Separator(Optional edge As DockStyle = DockStyle.Top) As Control
        Return New Panel With {.Dock = edge, .Height = 1, .BackColor = Border, .Tag = "separator"}
    End Function

    Public Sub CheckButtonLayout(root As Control)
        For Each control As Control In root.Controls
            If TypeOf control Is Button AndAlso control.Visible Then
                Dim required = control.GetPreferredSize(Size.Empty)
                If control.Width + 1 < required.Width OrElse control.Height + 1 < required.Height Then Throw New InvalidOperationException("Nupu tekst ei mahu: " & control.Text)
            End If
            CheckButtonLayout(control)
        Next
    End Sub

    Private Sub Style(control As Control)
        If CStr(control.Tag) = "separator" Then
            control.BackColor = Border
            Return
        End If
        Dim role = CStr(control.Tag)
        If CompactScreen Then CompactFont(control)
        control.BackColor = If(role = "workspace-header", Navy, If(role = "card", Surface, If(control.Parent IsNot Nothing, control.Parent.BackColor, Background)))
        control.ForeColor = If(control.BackColor = Navy, HeaderText, If(role = "muted", Muted, TextColor))
        If Dark Then
            ' Joonisevaated (…Canvas) jäävad valgeks; heledal pinnal olev tekst on tume.
            If control.GetType().Name.EndsWith("Canvas", StringComparison.Ordinal) Then control.BackColor = Color.White
            If IsLight(control.BackColor) Then control.ForeColor = If(role = "muted", Color.FromArgb(70, 91, 111), Ink)
        End If
        If Dark Then DarkBars(control)
        If TypeOf control Is Button Then
            Dim button = DirectCast(control, Button)
            button.FlatStyle = FlatStyle.Flat
            Highlight(button, role = "primary" AndAlso button.Enabled)
            If role = "primary" Then AddHandler button.EnabledChanged, Sub() Highlight(button, button.Enabled)
            button.Padding = If(role = "compact", New Padding(8, 1, 8, 1), If(CompactScreen, New Padding(10, 2, 10, 2), New Padding(12, 3, 12, 3)))
            ' 1.13.78: kompaktses vaates madalamad nupud (38 → 33, väike 31 → 28).
            button.MinimumSize = New Size(button.MinimumSize.Width, Math.Max(button.MinimumSize.Height, If(role = "compact", If(CompactScreen, 28, 31), If(CompactScreen, 33, 38))))
            button.Cursor = Cursors.Hand
            button.UseVisualStyleBackColor = False
            If Dark Then AddHandler button.Paint, AddressOf PaintOffText
            ' Fookuse tähis klaviatuuriga liikumiseks: sinine (põhinupul tume) raam, kui nupp on fookuses.
            AddHandler button.Enter, Sub()
                                         button.FlatAppearance.BorderColor = If(role = "workspace-tab", Color.FromArgb(132, 213, 230), Accent)
                                         button.FlatAppearance.BorderSize = 2
                                     End Sub
            AddHandler button.Leave, Sub()
                                         button.FlatAppearance.BorderColor = If(role = "workspace-tab", NavyHover, Border)
                                         button.FlatAppearance.BorderSize = If(button.BackColor = Accent, 0, 1)
                                     End Sub
        ElseIf TypeOf control Is TextBox Then
            Dim box = DirectCast(control, TextBox)
            box.BorderStyle = BorderStyle.FixedSingle
            box.BackColor = Input
            box.ForeColor = TextColor
        ElseIf TypeOf control Is MenuStrip Then
            control.BackColor = Surface
            control.ForeColor = TextColor
            control.Padding = New Padding(8, 3, 8, 3)
        ElseIf Dark AndAlso TypeOf control Is ToolStrip Then
            control.BackColor = Surface
            control.ForeColor = TextColor
        ElseIf Dark AndAlso TypeOf control Is ComboBox Then
            Dim combo = DirectCast(control, ComboBox)
            combo.FlatStyle = FlatStyle.Flat
            combo.BackColor = Input
            combo.ForeColor = TextColor
        ElseIf Dark AndAlso TypeOf control Is NumericUpDown Then
            control.BackColor = Input
            control.ForeColor = TextColor
        ElseIf Dark AndAlso (TypeOf control Is ListView OrElse TypeOf control Is ListBox OrElse TypeOf control Is RichTextBox) Then
            control.BackColor = Surface
            control.ForeColor = TextColor
        ElseIf Dark AndAlso TypeOf control Is TabPage Then
            DirectCast(control, TabPage).UseVisualStyleBackColor = False
            control.BackColor = Background
            control.ForeColor = TextColor
        ElseIf Dark AndAlso TypeOf control Is LinkLabel Then
            DirectCast(control, LinkLabel).LinkColor = Color.FromArgb(120, 200, 220)
        ElseIf TypeOf control Is DataGridView Then
            Dim grid = DirectCast(control, DataGridView)
            grid.BackgroundColor = Surface
            grid.BorderStyle = BorderStyle.None
            grid.GridColor = Border
            grid.EnableHeadersVisualStyles = False
            grid.ColumnHeadersDefaultCellStyle.BackColor = Input
            grid.ColumnHeadersDefaultCellStyle.ForeColor = TextColor
            grid.ColumnHeadersDefaultCellStyle.Font = New Font("Segoe UI", If(CompactScreen, 10, 11), FontStyle.Bold)
            grid.ColumnHeadersHeight = If(CompactScreen, 36, 42)
            grid.DefaultCellStyle.BackColor = Surface
            grid.DefaultCellStyle.ForeColor = TextColor
            grid.DefaultCellStyle.SelectionBackColor = Selection
            grid.DefaultCellStyle.SelectionForeColor = TextColor
            grid.AlternatingRowsDefaultCellStyle.BackColor = AlternateRow
            grid.RowTemplate.Height = If(CompactScreen, 28, 32)
            grid.RowHeadersVisible = False
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect
            grid.MultiSelect = False
        ElseIf TypeOf control Is TreeView Then
            Dim tree = DirectCast(control, TreeView)
            tree.BackColor = Surface
            tree.ForeColor = TextColor
            tree.BorderStyle = BorderStyle.None
            tree.LineColor = Muted
            tree.ItemHeight = 30
        ElseIf TypeOf control Is CheckedListBox Then
            Dim list = DirectCast(control, CheckedListBox)
            list.BackColor = Surface
            list.ForeColor = TextColor
            list.BorderStyle = BorderStyle.FixedSingle
        End If
        For Each child As Control In control.Controls
            Style(child)
        Next
    End Sub
End Module
