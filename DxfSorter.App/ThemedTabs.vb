Imports System.Drawing
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

''' <summary>Vahekaardid tumedas vaates (1.44.0): süsteemi TabControl joonistab kaardiriba ja raami alati heledana. Heledas vaates on see tavaline TabControl.</summary>
Friend NotInheritable Class ThemedTabs
    Inherits TabControl

    Public Sub New()
        Padding = New Point(14, 5)
        If AppTheme.Dark Then SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
    End Sub

    <DllImport("user32.dll")>
    Private Shared Function SendMessage(window As IntPtr, message As Integer, first As IntPtr, second As IntPtr) As IntPtr
    End Function

    Private sentFont As IntPtr

    ' Enda joonistatud kaardiriba ei saa süsteemilt teada meie kirja: ilma selleta on kaardid liiga kitsad ja tekst ei mahu.
    Private Sub SendFont()
        If Not AppTheme.Dark OrElse Not IsHandleCreated Then Return
        Dim old = sentFont
        sentFont = Font.ToHfont()
        SendMessage(Handle, &H30, sentFont, New IntPtr(1)) ' WM_SETFONT
        SendMessage(Handle, &H1D, IntPtr.Zero, IntPtr.Zero) ' WM_FONTCHANGE
        If old <> IntPtr.Zero Then DeleteObject(old)
        UpdateStyles()
    End Sub

    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(item As IntPtr) As Boolean
    End Function

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        SendFont()
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        SendFont()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        MyBase.Dispose(disposing)
        If sentFont <> IntPtr.Zero Then DeleteObject(sentFont)
        sentFont = IntPtr.Zero
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim strip = If(Parent Is Nothing, Color.FromArgb(22, 28, 36), Parent.BackColor)
        e.Graphics.Clear(strip)
        For index = 0 To TabCount - 1
            Dim room = GetTabRect(index), chosen = index = SelectedIndex
            Using back As New SolidBrush(If(chosen, Color.FromArgb(44, 54, 66), strip))
                e.Graphics.FillRectangle(back, room)
            End Using
            If chosen Then
                Using accent As New SolidBrush(Color.FromArgb(0, 142, 170))
                    e.Graphics.FillRectangle(accent, room.Left, room.Bottom - 3, room.Width, 3)
                End Using
            End If
            TextRenderer.DrawText(e.Graphics, TabPages(index).Text, Font, room, If(chosen, Color.White, AppTheme.MutedText), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
            If chosen AndAlso Focused AndAlso ShowFocusCues Then ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(room, -3, -3), Color.White, strip)
        Next
    End Sub
End Class
