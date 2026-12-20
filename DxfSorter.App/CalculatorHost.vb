Imports System.Diagnostics
Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' Kalkulaator Lehemeistri akna sees nagu teised vaated (kasutaja 19.12.2026: "See calculaator võiks avaneda Lehemeistri lehel ühte
''' moodi nagu teised"). Calculaator on eraldi programm (WPF); selle peaaken tõstetakse siia paneeli (Win32 SetParent), raam ja
''' tiitliriba võetakse ära ning aken täidab paneeli. Kood ega andmed ei segune: kalkulaator töötab edasi oma protsessis.
''' Turvalisus: kui akent ei saa siia tõsta, jääb kalkulaator eraldi aknasse; Lehemeistri sulgemisel antakse aken tagasi
''' (kalkulaator jääb lahti koos pooleli tööga). Dialoogid (litsents, küsimused) jäävad eraldi akendeks: siia tõstetakse ainult
''' muudetava suurusega peaaken.
''' </summary>
Friend NotInheritable Class CalculatorHost
    Inherits Panel

    Private Const StyleIndex As Integer = -16
    Private Const Child As Long = &H40000000L
    Private Const Popup As Long = &H80000000L
    Private Const Caption As Long = &HC00000L
    Private Const ThickFrame As Long = &H40000L
    Private Const MinimizeBox As Long = &H20000L
    Private Const MaximizeBox As Long = &H10000L
    Private Const SystemMenu As Long = &H80000L
    Private Const ShowRestore As Integer = 9
    Private Const ShowMaximized As Integer = 3
    Private Const FrameChanged As UInteger = &H20UI
    Private Const NoZOrder As UInteger = &H4UI
    Private Const NoActivate As UInteger = &H10UI

    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function SetParent(window As IntPtr, newParent As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="GetWindowLongPtrW")>
    Private Shared Function GetWindowLongPtr(window As IntPtr, index As Integer) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="SetWindowLongPtrW")>
    Private Shared Function SetWindowLongPtr(window As IntPtr, index As Integer, value As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SetWindowPos(window As IntPtr, insertAfter As IntPtr, x As Integer, y As Integer, width As Integer, height As Integer, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsWindow(window As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function ShowWindow(window As IntPtr, command As Integer) As Boolean
    End Function

    ' 1.13.32: akna algne asukoht ja suurus jäetakse meelde, et Release saaks need taastada (varem alati 80,80 ja 1280×800).
    <StructLayout(LayoutKind.Sequential)>
    Private Structure WindowRect
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <DllImport("user32.dll")>
    Private Shared Function GetWindowRect(window As IntPtr, ByRef area As WindowRect) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function IsZoomed(window As IntPtr) As Boolean
    End Function

    Private ReadOnly message As New Label With {.AutoSize = True, .Tag = "muted", .Text = "Kalkulaator käivitub…"}
    Private ReadOnly watch As New Timer With {.Interval = 1000}
    Private hosted As Process
    Private window As IntPtr
    Private originalStyle As Long
    Private originalBounds As Rectangle
    Private originalMaximized As Boolean

    ''' <summary>Kalkulaator sulgus või selle aken kadus: põhiaken läheb teise vaatesse.</summary>
    Public Event Closed As EventHandler

    Public Sub New()
        Dock = DockStyle.Fill
        Controls.Add(message)
        AddHandler Resize, Sub(sender, e) Fit()
        AddHandler watch.Tick, Sub(sender, e) Check()
    End Sub

    ''' <summary>Kas kalkulaatori aken on praegu selle paneeli sees.</summary>
    Public ReadOnly Property Attached As Boolean
        Get
            Return window <> IntPtr.Zero AndAlso IsWindow(window)
        End Get
    End Property

    ''' <summary>
    ''' Ootab kalkulaatori peaakent (kuni minut; litsentsi- ja küsimuseaknad jäävad eraldi) ja tõstab selle paneeli.
    ''' False: akent ei saadud siia tõsta ja kalkulaator jääb eraldi aknasse.
    ''' </summary>
    Public Async Function AttachAsync(process As Process) As Task(Of Boolean)
        If Attached AndAlso hosted IsNot Nothing AndAlso hosted.Id = process.Id Then Return True
        Release()
        hosted = process
        message.Text = "Kalkulaator käivitub…"
        For attempt = 1 To 120
            If IsDisposed Then Return False
            Try
                process.Refresh()
                If process.HasExited Then Return False
                Dim candidate = process.MainWindowHandle
                If candidate <> IntPtr.Zero AndAlso (GetWindowLongPtr(candidate, StyleIndex).ToInt64() And ThickFrame) <> 0 Then
                    Return Take(candidate)
                End If
            Catch ex As InvalidOperationException
                Return False
            Catch ex As System.ComponentModel.Win32Exception
                Return False
            End Try
            Await Task.Delay(500)
        Next
        Return False
    End Function

    Private Function Take(candidate As IntPtr) As Boolean
        Dim style = GetWindowLongPtr(candidate, StyleIndex).ToInt64()
        Dim maximized = IsZoomed(candidate)
        ShowWindow(candidate, ShowRestore)
        Dim area As New WindowRect()
        Dim measured = GetWindowRect(candidate, area)
        If SetParent(candidate, Handle) = IntPtr.Zero Then
            If maximized Then ShowWindow(candidate, ShowMaximized)
            Return False
        End If
        originalMaximized = maximized
        originalBounds = If(measured AndAlso area.Right - area.Left >= 200 AndAlso area.Bottom - area.Top >= 150,
            New Rectangle(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top), Rectangle.Empty)
        originalStyle = style
        window = candidate
        SetWindowLongPtr(candidate, StyleIndex, New IntPtr((style And Not (Caption Or ThickFrame Or MinimizeBox Or MaximizeBox Or SystemMenu Or Popup)) Or Child))
        message.Visible = False
        Fit(True)
        watch.Start()
        Return True
    End Function

    Private Sub Fit(Optional frame As Boolean = False)
        If window = IntPtr.Zero OrElse Not IsWindow(window) Then Return
        SetWindowPos(window, IntPtr.Zero, 0, 0, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), NoZOrder Or NoActivate Or If(frame, FrameChanged, 0UI))
    End Sub

    ' Kalkulaator suleti (oma menüüst või Alt+F4): anna põhiaknale teada.
    Private Sub Check()
        Dim gone = window = IntPtr.Zero OrElse Not IsWindow(window)
        If Not gone AndAlso hosted IsNot Nothing Then
            Try
                gone = hosted.HasExited
            Catch ex As InvalidOperationException
                gone = True
            Catch ex As System.ComponentModel.Win32Exception
                gone = True
            End Try
        End If
        If Not gone Then Return
        watch.Stop()
        window = IntPtr.Zero
        message.Text = "Kalkulaator on suletud."
        message.Visible = True
        RaiseEvent Closed(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Annab akna tagasi: kalkulaator saab oma raami ja jääb eraldi aknana lahti (Lehemeistri sulgemisel).</summary>
    Public Sub Release()
        watch.Stop()
        If window <> IntPtr.Zero AndAlso IsWindow(window) Then
            SetParent(window, IntPtr.Zero)
            SetWindowLongPtr(window, StyleIndex, New IntPtr(originalStyle))
            ' Algne koht ja suurus; kui neid ei saadud mõõta või see koht ei ole enam ühelgi ekraanil, siis vaikimisi koht.
            Dim place = originalBounds
            If place.Width <= 0 OrElse Not Screen.AllScreens.Any(Function(display) display.WorkingArea.IntersectsWith(place)) Then place = New Rectangle(80, 80, 1280, 800)
            SetWindowPos(window, IntPtr.Zero, place.X, place.Y, place.Width, place.Height, NoZOrder Or FrameChanged)
            If originalMaximized Then ShowWindow(window, ShowMaximized)
        End If
        window = IntPtr.Zero
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            Release()
            watch.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
