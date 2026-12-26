Imports System.Drawing
Imports System.Windows.Forms

' 1.27.3: haaramise ulatus ekraani eralduse järgi. CADability haarab joone otsa ainult siis, kui hiir on sellest kuni 5 piksli kaugusel
' (arv on CADability koodis kindel: ModelView.AdjustPoint). 4K-ekraanil 150 % suurendusega on 5 pikslit alla millimeetri – pilves
' pärisaknas proovitud: 8 piksli kauguselt joone otsa ei haaratud ja kinnist kontuuri ei saanud joonistada. Siin otsitakse sama
' CADability haaramisega punkti suuremast ulatusest (SnapAt, CadWorkspace.Margid.vb) ja kui see leitakse, antakse joonistuskäsule hiire
' asukohaks täpselt see punkt. Hiire kursor ise ei liigu; haaramise valikud (vasakul paneelil) kehtivad nagu enne.
Partial Friend NotInheritable Class CadWorkspace
    Implements IMessageFilter

    Private Const MouseMoveMessage As Integer = &H200
    Private Const LeftDownMessage As Integer = &H201
    Private Const LeftUpMessage As Integer = &H202
    Private Const KeyDownMessage As Integer = &H100
    Private Const KeyUpMessage As Integer = &H101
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
            If ClosePopup() Then Return True
            Dim current = cad.CadFrame.ActiveAction
            If current Is Nothing OrElse TypeOf current Is CADability.Actions.SelectObjectsAction Then
                If exactBox.TextLength = 0 Then
                    If draftStyle OrElse scenePicked.Count = 0 Then Return False
                    PickNothing()
                    Return True
                End If
                exactBox.Clear()
                Return True
            End If
            ' 1.37.0: Esc võtab järjest ära sisestatud teksti, pooleli raami või kogutud valiku ja siis käsu.
            If exactBox.TextLength > 0 AndAlso LineInput() Then
                exactBox.Clear()
                Return True
            End If
            Dim steps = TryCast(current, StepAction)
            If steps IsNot Nothing AndAlso steps.StepBack() Then Return True
            StopCommand()
            lastStateCheck = Date.MinValue
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return False
        End Try
    End Function

    Private Shared Function MessagePlace(m As Message) As Point
        Dim raw = m.LParam.ToInt64()
        Dim x = CInt(raw And &HFFFFL), y = CInt((raw >> 16) And &HFFFFL)
        If x > 32767 Then x -= 65536
        If y > 32767 Then y -= 65536
        Return New Point(x, y)
    End Function

    ' 1.37.0: suumimine hiirega nagu tema 2D CAD-is (kasutusjuhend 16.4 ja 16.6): paremklõps suurendab, klõpsatud koht läheb keskele;
    ' keskmise nupu klõps vähendab; parem nupp all üles ja alla liigutades suumib sujuvalt. Rullik suumib ja keskmine nupp all nihutab
    ' nagu enne.
    Private Const RightDownMessage As Integer = &H204
    Private Const RightUpMessage As Integer = &H205
    Private Const MiddleDownMessage As Integer = &H207
    Private Const MiddleUpMessage As Integer = &H208
    Private gestureStart As Point?
    Private gestureLast As Integer
    Private gestureMoved As Boolean
    Private middleStart As Point?

    Private Function ZoomGesture(ByRef m As Message) As Boolean
        If cad Is Nothing OrElse Not draftStyle Then Return False
        If m.Msg <> RightDownMessage AndAlso m.Msg <> RightUpMessage AndAlso m.Msg <> MiddleDownMessage AndAlso m.Msg <> MiddleUpMessage AndAlso
            Not (m.Msg = MouseMoveMessage AndAlso gestureStart.HasValue) Then Return False
        Try
            Dim canvas = TryCast(cad.CadCanvas, Control)
            If canvas Is Nothing OrElse Not canvas.IsHandleCreated OrElse m.HWnd <> canvas.Handle Then Return False
            Dim at = MessagePlace(m)
            Dim slack = 4 * Math.Max(1.0, DeviceDpi / 96.0)
            Select Case m.Msg
                Case RightDownMessage
                    gestureStart = at
                    gestureLast = at.Y
                    gestureMoved = False
                    canvas.Focus()
                    Return True
                Case MouseMoveMessage
                    If (m.WParam.ToInt64() And &H2L) = 0 Then
                        gestureStart = Nothing
                        Return False
                    End If
                    If Not gestureMoved AndAlso Math.Abs(at.Y - gestureStart.Value.Y) < slack Then Return True
                    gestureMoved = True
                    ZoomAt(gestureStart.Value, Math.Exp((at.Y - gestureLast) * 0.006 / Math.Max(1.0, DeviceDpi / 96.0)), False)
                    gestureLast = at.Y
                    Return True
                Case RightUpMessage
                    If gestureStart.HasValue AndAlso Not gestureMoved Then ZoomAt(at, 0.5, True)
                    gestureStart = Nothing
                    Return True
                Case MiddleDownMessage
                    middleStart = at
                Case MiddleUpMessage
                    If middleStart.HasValue AndAlso Math.Abs(at.X - middleStart.Value.X) < slack AndAlso Math.Abs(at.Y - middleStart.Value.Y) < slack Then
                        Dim place = at
                        BeginInvoke(New System.Action(Sub() ZoomAt(place, 2, True)))
                    End If
                    middleStart = Nothing
            End Select
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            gestureStart = Nothing
        End Try
        Return False
    End Function

    Public Function PreFilterMessage(ByRef m As Message) As Boolean Implements IMessageFilter.PreFilterMessage
        ' Trimmimisel vahetab Shift lõikamise ja pikendamise: eelvaade muutub kohe, ka siis, kui hiir paigal on.
        If (m.Msg = KeyDownMessage AndAlso (m.LParam.ToInt64() And &H40000000L) = 0 OrElse m.Msg = KeyUpMessage) AndAlso m.WParam.ToInt64() = 16 AndAlso
            RunningSteps()?.Current IsNot Nothing AndAlso RunningSteps().Current.WantsFence Then BeginInvoke(New System.Action(AddressOf RefreshMarks))
        If m.Msg = KeyDownMessage Then
            decimalKey = m.WParam.ToInt64() = &H6EL
            ' Paneeli väljal tühistab esimene Esc sisestuse (väli ise), alles järgmine lõpetab käsu.
            Return m.WParam.ToInt64() = 27 AndAlso PanelTyping() Is Nothing AndAlso EscapeStopsCommand(m.HWnd)
        End If
        If m.Msg = CharMessage Then Return ExactTakesChar(m)
        ' 1.43.0: klõps lõuendil kinnitab enne paneeli pooleli välja (muidu käib klõps detaili kohta, mida kohe enam ei ole).
        If m.Msg = LeftDownMessage AndAlso cad IsNot Nothing AndAlso PanelTyping() IsNot Nothing Then
            Dim surface = TryCast(cad.CadCanvas, Control)
            If surface IsNot Nothing AndAlso surface.IsHandleCreated AndAlso m.HWnd = surface.Handle Then CommitPanel()
        End If
        If ZoomGesture(m) OrElse SpaceGesture(m) OrElse ScenePointer(m) Then Return True
        If m.Msg <> MouseMoveMessage AndAlso m.Msg <> LeftDownMessage AndAlso m.Msg <> LeftUpMessage Then Return False
        If cad Is Nothing OrElse Not draftStyle Then Return False
        Try
            Dim canvas = TryCast(cad.CadCanvas, Control)
            If canvas Is Nothing OrElse Not canvas.IsHandleCreated OrElse m.HWnd <> canvas.Handle Then Return False
            Dim current = cad.CadFrame.ActiveAction
            ' 1.37.0: oma käsud (StepAction) haaravad ise.
            If TypeOf current Is StepAction Then Return False
            Dim running = TryCast(current, CADability.Actions.ConstructAction)
            If running Is Nothing Then
                If m.Msg = MouseMoveMessage Then ShowPlace(PlaceAt(MessagePlace(m)))
                ClearMarks()
                Return False
            End If
            Dim id = If(current.GetID(), "")
            Dim wanted = False
            For Each prefix In MagnetCommands
                If id.StartsWith(prefix, StringComparison.Ordinal) Then
                    wanted = True
                    Exit For
                End If
            Next
            If Not wanted Then
                ClearMarks()
                Return False
            End If
            ' Keskmise nupuga nihutamise ajal ei haarata midagi.
            If (m.WParam.ToInt64() And &H10L) <> 0 Then Return False
            Dim found = SnapAt(MessagePlace(m))
            ShowMark(found)
            If Not found.Found Then Return False
            ShowPlace(Dp(found.Spot))
            Dim spot = cad.CadFrame.ActiveView.Projection.ProjectF(found.Spot)
            Dim px = CInt(Math.Round(spot.X)), py = CInt(Math.Round(spot.Y))
            ' 1.36.0: kui haaratakse punkti, ei tohi CADability seda enam joonel oleva kohaga asendada (ja vastupidi).
            Dim before = cad.CadFrame.SnapMode
            Dim online = CADability.GeoObject.SnapPointFinder.SnapModes.SnapToObjectPoint
            Dim only = If(found.Kind = SnapKind.Online, before And (online Or CADability.GeoObject.SnapPointFinder.SnapModes.AdjustOrtho), before And Not online)
            Try
                If only <> before Then cad.CadFrame.SnapMode = only
                ' Tavaline sõnumifilter ei saa sõnumit muuta (Windows Forms lubab seda ainult oma sisemistele filtritele), seepärast
                ' saadetakse lõuendile sama sõnum uue asukohaga otse ja algne jäetakse vahele.
                SendMessage(m.HWnd, m.Msg, m.WParam, New IntPtr(((CLng(py) And &HFFFFL) << 16) Or (CLng(px) And &HFFFFL)))
            Finally
                If only <> before Then cad.CadFrame.SnapMode = before
            End Try
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
        End Try
        Return False
    End Function
End Class
