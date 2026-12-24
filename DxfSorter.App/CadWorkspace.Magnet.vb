Imports System.Drawing
Imports System.Windows.Forms

' 1.27.3: haaramise ulatus ekraani eralduse järgi. CADability haarab joone otsa ainult siis, kui hiir on sellest kuni 5 piksli kaugusel
' (arv on CADability koodis kindel: ModelView.AdjustPoint). 4K-ekraanil 150 % suurendusega on 5 pikslit alla millimeetri – pilves
' pärisaknas proovitud: 8 piksli kauguselt joone otsa ei haaratud ja kinnist kontuuri ei saanud joonistada. Siin otsitakse sama
' CADability haaramisega punkti suuremast ulatusest (8 pikslit × ekraani suurendus) ja kui see leitakse, antakse joonistuskäsule hiire
' asukohaks täpselt see punkt. Hiire kursor ise ei liigu; haaramise valikud (vasakul paneelil) kehtivad nagu enne.
Partial Friend NotInheritable Class CadWorkspace
    Implements IMessageFilter

    Private Const MouseMoveMessage As Integer = &H200
    Private Const LeftDownMessage As Integer = &H201
    Private Const LeftUpMessage As Integer = &H202
    Private Const KeyDownMessage As Integer = &H100
    ' Käsud, mis küsivad punkte. Kärpimine, pikendamine, faas ja ümardus valivad jooni – neil hiire asukohta ei muudeta.
    Private Shared ReadOnly MagnetCommands As String() = {"Constr.Line", "Constr.Rect", "Constr.Circle", "Constr.Arc", "Constr.Polyline", "Constr.Ellipse",
        "Constr.Polygon", "Constr.Point", "Lehemeister.", "MoveObjects", "RotateObjects", "ReflectObjects", "ScaleObjects", "CopyMatrixObjects", "CopyCircularObjects"}

    <Runtime.InteropServices.DllImport("user32.dll", CharSet:=Runtime.InteropServices.CharSet.Auto)>
    Private Shared Function SendMessage(window As IntPtr, message As Integer, wide As IntPtr, packed As IntPtr) As IntPtr
    End Function

    ' Esc lõpetab käimasoleva käsu. CADability-s eemaldab Esc käsu, aga kui käsu kordamine on sees, algab sama käsk kohe uuesti –
    ' pilves pärisaknas proovitud: pärast Esc-i oli joone käsk ikka peal. Käsu ajal on kursor alati käsu sisestusväljal (et arvu
    ' saaks kohe trükkida) ja Esc läks sellele väljale; nüüd lõpetab Esc käsu sõltumata sellest, kus kursor on.
    Private Function EscapeStopsCommand(window As IntPtr) As Boolean
        If cad Is Nothing OrElse Not Visible Then Return False
        Try
            Dim target = Control.FromChildHandle(window)
            If target Is Nothing OrElse Not (target Is Me OrElse Contains(target)) Then Return False
            Dim current = cad.CadFrame.ActiveAction
            If current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction Then Return False
            StopCommand()
            lastStateCheck = Date.MinValue
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return False
        End Try
    End Function

    Public Function PreFilterMessage(ByRef m As Message) As Boolean Implements IMessageFilter.PreFilterMessage
        If m.Msg = KeyDownMessage Then Return m.WParam.ToInt64() = 27 AndAlso EscapeStopsCommand(m.HWnd)
        If m.Msg = CharMessage Then Return ExactTakesChar(m)
        If m.Msg <> MouseMoveMessage AndAlso m.Msg <> LeftDownMessage AndAlso m.Msg <> LeftUpMessage Then Return False
        If cad Is Nothing OrElse Not draftStyle Then Return False
        Try
            Dim canvas = TryCast(cad.CadCanvas, Control)
            If canvas Is Nothing OrElse Not canvas.IsHandleCreated OrElse m.HWnd <> canvas.Handle Then Return False
            Dim running = TryCast(cad.CadFrame.ActiveAction, CADability.Actions.ConstructAction)
            If running Is Nothing Then Return False
            Dim id = If(running.GetID(), "")
            Dim wanted = False
            For Each prefix In MagnetCommands
                If id.StartsWith(prefix, StringComparison.Ordinal) Then
                    wanted = True
                    Exit For
                End If
            Next
            If Not wanted Then Return False
            Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
            If view Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return False
            Dim raw = m.LParam.ToInt64()
            Dim x = CInt(raw And &HFFFFL), y = CInt((raw >> 16) And &HFFFFL)
            If x > 32767 Then x -= 65536
            If y > 32767 Then y -= 65536
            Dim reach = CInt(Math.Round(8 * Math.Max(1.0, DeviceDpi / 96.0)))
            Dim finder As New CADability.GeoObject.SnapPointFinder()
            finder.FilterList = cad.CadFrame.Project.FilterList
            finder.Init(New Point(x, y), view.Projection, cad.CadFrame.SnapMode, reach)
            view.ProjectedModel.AdjustPoint(finder)
            Select Case finder.DidSnap
                Case CADability.GeoObject.SnapPointFinder.DidSnapModes.DidSnapToObjectSnapPoint, CADability.GeoObject.SnapPointFinder.DidSnapModes.DidSnapToObjectCenter,
                     CADability.GeoObject.SnapPointFinder.DidSnapModes.DidSnapToIntersectionPoint, CADability.GeoObject.SnapPointFinder.DidSnapModes.DidSnapToObjectPoint
                    Dim spot = view.Projection.ProjectF(finder.SnapPoint)
                    Dim px = CInt(Math.Round(spot.X)), py = CInt(Math.Round(spot.Y))
                    If (px <> x OrElse py <> y) AndAlso Math.Abs(px - x) <= reach + 2 AndAlso Math.Abs(py - y) <= reach + 2 Then
                        ' Tavaline sõnumifilter ei saa sõnumit muuta (Windows Forms lubab seda ainult oma sisemistele filtritele), seepärast
                        ' saadetakse lõuendile sama sõnum uue asukohaga otse ja algne jäetakse vahele.
                        SendMessage(m.HWnd, m.Msg, m.WParam, New IntPtr(((CLng(py) And &HFFFFL) << 16) Or (CLng(px) And &HFFFFL)))
                        Return True
                    End If
            End Select
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
        Return False
    End Function
End Class
