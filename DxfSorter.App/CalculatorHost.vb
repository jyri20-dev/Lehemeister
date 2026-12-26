Imports System.ComponentModel
Imports System.Runtime.InteropServices
Imports System.Windows.Forms
Imports System.Windows.Forms.Integration
Imports System.Windows.Interop
Imports FinestSteelCalculator.App.Wpf

''' <summary>Lehemeistri samal STA-lõimel töötav WPF-tööala ja selle dialoogide omanik.</summary>
Friend NotInheritable Class CalculatorHost
    Inherits Panel

    Private Const StyleIndex As Integer = -16
    Private Const ChildStyle As Long = &H40000000L
    Private Const PopupStyle As Long = &H80000000L
    Private Const WindowChrome As Long = &HCF0000L
    Private Const ResizeFlags As UInteger = &H34UI ' NoZOrder, NoActivate, FrameChanged

    Private workspace As MainWindow
    Private workspaceHandle As IntPtr

    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function SetParent(window As IntPtr, newParent As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll")>
    Private Shared Function GetParent(window As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="GetWindowLongPtrW")>
    Private Shared Function GetWindowLongPtr(window As IntPtr, index As Integer) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="SetWindowLongPtrW")>
    Private Shared Function SetWindowLongPtr(window As IntPtr, index As Integer, value As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll", SetLastError:=True)>
    Private Shared Function SetWindowPos(window As IntPtr, insertAfter As IntPtr, x As Integer, y As Integer, width As Integer, height As Integer, flags As UInteger) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Shared Function SetFocus(window As IntPtr) As IntPtr
    End Function

    Public Sub New()
        Dock = DockStyle.Fill
        AddHandler Resize, Sub(sender, e) Fit()
    End Sub

    Public Sub Attach(view As MainWindow)
        If workspace Is view Then Return
        view.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual
        Dim handle As IntPtr = New WindowInteropHelper(view).EnsureHandle()
        Dim parentHandle As IntPtr = Me.Handle
        Dim originalStyle = GetWindowLongPtr(handle, StyleIndex).ToInt64()
        Dim style = (originalStyle And Not (WindowChrome Or PopupStyle)) Or ChildStyle
        SetWindowLongPtr(handle, StyleIndex, New IntPtr(style))
        SetParent(handle, parentHandle)
        If GetParent(handle) <> parentHandle Then
            Dim failure = Marshal.GetLastWin32Error()
            SetWindowLongPtr(handle, StyleIndex, New IntPtr(originalStyle))
            Throw New System.ComponentModel.Win32Exception(failure, "Kalkulaatori vaadet ei saanud põhiaknasse paigutada.")
        End If

        ElementHost.EnableModelessKeyboardInterop(view)
        view.Show()
        If GetParent(handle) <> parentHandle Then
            view.Hide()
            Throw New InvalidOperationException("Kalkulaatori vaade ei jäänud põhiakna sisse.")
        End If
        workspace = view
        workspaceHandle = handle
        Fit()
    End Sub

    ' Klahvid on kalkulaatori omad: ilma selleta läheks väljal vajutatud Enter Lehemeistri päise nupule, millel on fookus, Tab viiks
    ' kalkulaatorist välja ja täht vajutaks sama tähega nuppu.
    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return True
    End Function

    Protected Overrides Function IsInputChar(charCode As Char) As Boolean
        Return True
    End Function

    ''' <summary>Vaate avamisel ja aknasse tagasi tulles läheb fookus kalkulaatorisse, mitte päise nupule.</summary>
    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        If workspaceHandle <> IntPtr.Zero AndAlso Visible Then SetFocus(workspaceHandle)
    End Sub

    Private Sub Fit()
        If workspaceHandle <> IntPtr.Zero Then
            SetWindowPos(workspaceHandle, IntPtr.Zero, 0, 0, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height), ResizeFlags)
        End If
    End Sub
End Class
