Imports System.Runtime.InteropServices
Imports System.Windows.Forms

' 1.13.95 (kasutaja 22.12.2026: "kui ma hiirega selle peale lähen ja rullikut liigutan, et see ei muudaks tööriistu ära, vaid muudab alles
' siis, kui konkreetselt peale klikata"). Rullik ei muuda suletud valikuloendi ega arvuvälja väärtust üheski aknas: väärtus muutub ainult
' klõpsates ja valides või kirjutades. Rullik kerib selle asemel paneeli; avatud nimekirjas töötab rullik edasi.
Friend NotInheritable Class WheelGuard
    Implements IMessageFilter

    Private Const WmMouseWheel As Integer = &H20A

    <DllImport("user32.dll", CharSet:=CharSet.Auto)>
    Private Shared Function SendMessage(window As IntPtr, message As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
    End Function

    Public Function PreFilterMessage(ByRef m As Message) As Boolean Implements IMessageFilter.PreFilterMessage
        If m.Msg <> WmMouseWheel Then Return False
        Dim field = ValueField(Control.FromChildHandle(m.HWnd))
        If field Is Nothing Then Return False
        Dim panel = field.Parent
        While panel IsNot Nothing
            Dim scrolling = TryCast(panel, ScrollableControl)
            If scrolling IsNot Nothing AndAlso scrolling.AutoScroll AndAlso scrolling.VerticalScroll.Visible Then
                SendMessage(scrolling.Handle, m.Msg, m.WParam, m.LParam)
                Exit While
            End If
            panel = panel.Parent
        End While
        Return True
    End Function

    ' Suletud valikuloend või arvuväli, mille väärtust rullik muidu muudaks; muidu Nothing.
    Private Shared Function ValueField(target As Control) As Control
        While target IsNot Nothing
            Dim combo = TryCast(target, ComboBox)
            If combo IsNot Nothing Then Return If(combo.DroppedDown, Nothing, combo)
            If TypeOf target Is UpDownBase Then Return target
            target = target.Parent
        End While
        Return Nothing
    End Function
End Class
