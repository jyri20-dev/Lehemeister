Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.Windows.Forms
Imports CADability.Actions

' 1.27.3: täpne sisestus joonistuskäsu ajal. Pilves pärisaknas proovitud: CADability oma sisestusväljadel sai käsu ajal trükkida ainult
' punkti koordinaate (ja käsk ei lõppenud pärast seda), pikkust ega nurka trükkida ei saanud – täpse mõõduga joont, ristkülikut ega
' ringi ei olnud võimalik joonistada. Siin on oma sisestusrida: käsu ajal trükitud arv läheb sinna (hiir on lõuendi kohal) ja Enter
' annab käsule täpse punkti või pikkuse.
'   100       kaugus eelmisest punktist hiire suunas (ringil raadius)
'   100<45    kaugus ja nurk (kraadides, X-teljest vastupäeva)
'   50 30     ΔX ja ΔY eelmisest punktist (esimese punkti korral X ja Y)
'   =50 30    X ja Y joonise nullpunktist
' Koma ja punkt on mõlemad kümnendkoha eraldajad; arvude vahel on tühik või semikoolon.
Partial Friend NotInheritable Class CadWorkspace

    Private ReadOnly exactPanel As New Panel With {.Dock = DockStyle.Top, .Height = 70, .Padding = New Padding(8, 4, 8, 4)}
    Private ReadOnly exactBox As New TextBox With {.Dock = DockStyle.Top, .Font = New Font("Segoe UI", 10.5F), .AccessibleName = "Täpne sisestus"}
    Private ReadOnly exactHint As New Label With {.Dock = DockStyle.Fill, .Font = New Font("Segoe UI", 8.25F), .Padding = New Padding(0, 3, 0, 0),
        .Text = "Käsu ajal: 100 = kaugus hiire suunas · 100<45 = kaugus ja nurk · 50 30 = ΔX ΔY · =50 30 = X Y. Enter kinnitab."}
    Private Const CharMessage As Integer = &H102
    Private exactTitle As Label

    Private Sub BuildExactInput()
        exactHint.Text = DxfSorter.UiText.Translate(exactHint.Text)
        exactPanel.Controls.Add(exactHint)
        exactPanel.Controls.Add(exactBox)
    End Sub

    ' Käsu ajal trükitud arv läheb täpse sisestuse reale, kui hiir on lõuendi kohal (sisestusrida ei pea enne klõpsama).
    Private Function ExactTakesChar(m As Message) As Boolean
        If cad Is Nothing OrElse Not Visible OrElse Not draftStyle OrElse exactBox.Focused Then Return False
        Try
            Dim typed = ChrW(CInt(m.WParam.ToInt64() And &HFFFFL))
            If "0123456789-=.,".IndexOf(typed) < 0 Then Return False
            If TryCast(cad.CadFrame.ActiveAction, ConstructAction) Is Nothing Then Return False
            Dim canvas = TryCast(cad.CadCanvas, Control)
            If canvas Is Nothing OrElse Not canvas.ClientRectangle.Contains(canvas.PointToClient(Cursor.Position)) Then Return False
            Dim target = Control.FromChildHandle(m.HWnd)
            If target Is Nothing OrElse Not (target Is Me OrElse Contains(target)) Then Return False
            exactBox.Focus()
            exactBox.Text = typed
            exactBox.SelectionStart = exactBox.TextLength
            Return True
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return False
        End Try
    End Function

    Private Shared Function ExactNumbers(text As String, ByRef values As List(Of Double)) As Boolean
        values = New List(Of Double)
        For Each part In text.Split(New Char() {" "c, ";"c}, StringSplitOptions.RemoveEmptyEntries)
            Dim value As Double
            If Not Double.TryParse(part.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Return False
            values.Add(value)
        Next
        Return values.Count > 0
    End Function

    Private Sub ExactMessage(text As String)
        runningStatus = Nothing
        statusLabel.Text = DxfSorter.UiText.Translate(text)
    End Sub

    Private Sub ApplyExact()
        Dim text = exactBox.Text.Trim()
        If text = "" OrElse cad Is Nothing Then Return
        Try
            Dim running = TryCast(cad.CadFrame.ActiveAction, ConstructAction)
            If running Is Nothing Then
                ExactMessage("Täpne sisestus töötab joonistuskäsu ajal: vali enne käsk (näiteks Joon) ja klõpsa alguspunkt.")
                Return
            End If
            Dim inputs = running.GetInputObjects()
            Dim current As ConstructAction.InputObject = Nothing
            Dim basePoint As CADability.GeoPoint? = Nothing
            For Each entry In inputs
                If entry.Fixed Then
                    Dim done = TryCast(entry, ConstructAction.GeoPointInput)
                    If done IsNot Nothing Then basePoint = done.Point
                ElseIf Not entry.Optional AndAlso Not entry.ReadOnly Then
                    current = entry
                    Exit For
                End If
            Next
            If current Is Nothing Then
                ExactMessage("Käsk ei oota praegu punkti ega pikkust.")
                Return
            End If
            If TypeOf current Is ConstructAction.MultiPointInput Then
                ExactMessage("Murdjoone punktid pane hiirega. Täpsete mõõtudega kontuuri jaoks kasuta käsku Joon: iga joon jätkub eelmise otsast ja pikkuse saab trükkida.")
                Return
            End If
            Dim absolute = text.StartsWith("=", StringComparison.Ordinal)
            If absolute Then text = text.Substring(1).Trim()
            Dim polar = text.Split("<"c)
            Dim values As List(Of Double) = Nothing, angles As List(Of Double) = Nothing
            If polar.Length > 2 OrElse Not ExactNumbers(polar(0), values) OrElse (polar.Length = 2 AndAlso (Not ExactNumbers(polar(1), angles) OrElse angles.Count <> 1 OrElse values.Count <> 1)) Then
                ExactMessage("Täpne sisestus: ei saanud aru. Näited: 100 · 100<45 · 50 30 · =50 30")
                Return
            End If
            Dim asLength = TryCast(current, ConstructAction.LengthInput)
            Dim asPoint = TryCast(current, ConstructAction.GeoPointInput)
            If asLength IsNot Nothing Then
                If values.Count <> 1 OrElse polar.Length = 2 OrElse values(0) <= 0 Then
                    ExactMessage("See samm ootab ühte arvu (pikkus või raadius), näiteks 25.")
                    Return
                End If
                asLength.ForceValue(values(0))
            ElseIf asPoint IsNot Nothing Then
                Dim spot As CADability.GeoPoint
                If values.Count >= 2 AndAlso polar.Length = 1 Then
                    If absolute OrElse Not basePoint.HasValue Then
                        spot = New CADability.GeoPoint(values(0), values(1), 0)
                    Else
                        spot = New CADability.GeoPoint(basePoint.Value.x + values(0), basePoint.Value.y + values(1), basePoint.Value.z)
                    End If
                ElseIf Not basePoint.HasValue Then
                    ExactMessage("Esimese punkti jaoks sisesta X ja Y, näiteks 0 0.")
                    Return
                Else
                    Dim distance = values(0), dx As Double, dy As Double
                    If polar.Length = 2 Then
                        dx = Math.Cos(angles(0) * Math.PI / 180.0)
                        dy = Math.Sin(angles(0) * Math.PI / 180.0)
                    Else
                        ' Suund on eelmisest punktist hiire poole.
                        Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
                        Dim canvas = TryCast(cad.CadCanvas, Control)
                        Dim mouse = view.Projection.DrawingPlanePoint(canvas.PointToClient(Cursor.Position))
                        dx = mouse.x - basePoint.Value.x
                        dy = mouse.y - basePoint.Value.y
                        Dim reach = Math.Sqrt(dx * dx + dy * dy)
                        If reach < 0.000000001 Then
                            ExactMessage("Vii hiir eelmisest punktist sinna poole, kuhu joon peab minema, ja vajuta siis Enter.")
                            Return
                        End If
                        dx /= reach
                        dy /= reach
                    End If
                    spot = New CADability.GeoPoint(basePoint.Value.x + distance * dx, basePoint.Value.y + distance * dy, basePoint.Value.z)
                End If
                asPoint.ForceValue(spot)
            Else
                ExactMessage("Selle sammu väärtus sisesta vasakul paneelil käsu väljale.")
                Return
            End If
            exactBox.Clear()
            ' ForceValue paneb väärtuse paika, OnEnter kinnitab selle: käsk läheb järgmise sammu juurde või saab objekt valmis
            ' (sama, mida teeb hiireklõps).
            running.OnEnter()
            lastStructureCount = -1
            lastStateCheck = Date.MinValue
            cad.CadCanvas.Focus()
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: täpne sisestus", ex.Message)
            ExactMessage("Täpne sisestus: seda väärtust ei saanud käsule anda.")
        End Try
    End Sub

    ' ---------- käsk Joon jätkub eelmise joone otsast ----------

    ' Kontuuri joonistamine: pärast joone valmimist algab järgmine joon eelmise lõpp-punktist (nagu joonestusprogrammides tavaks),
    ' nii et iga külje jaoks piisab pikkuse ja nurga trükkimisest või ühest klõpsust. Esc või nupp Vali lõpetab ahela; nupp Joon alustab
    ' uut joont uuest kohast. Valik "Jätka joont eelmise otsast" vasakul paneelil lülitab selle välja.
    Private chainEnd As CADability.GeoPoint?
    Private continueCheck As CheckBox
    Private continueLines As Boolean = True

    Private Sub NoteLineEnd(item As CADability.GeoObject.IGeoObject)
        Dim made = TryCast(item, CADability.GeoObject.Line)
        If made Is Nothing OrElse auxMode OrElse cad Is Nothing Then Return
        Dim maker = TryCast(cad.CadFrame.ActiveAction, ConstructAction)
        If maker IsNot Nothing AndAlso maker.GetID() = "Constr.Line.TwoPoints" Then chainEnd = made.EndPoint
    End Sub

    Private Sub ContinueLineLater(action As CADability.Actions.Action)
        If Not continueLines OrElse Not chainEnd.HasValue OrElse auxMode OrElse Not IsHandleCreated Then Return
        Dim fresh = TryCast(action, ConstructAction)
        If fresh Is Nothing OrElse fresh.GetID() <> "Constr.Line.TwoPoints" Then Return
        BeginInvoke(New System.Action(Sub()
                                          Try
                                              If cad Is Nothing OrElse cad.CadFrame.ActiveAction IsNot fresh OrElse Not chainEnd.HasValue Then Return
                                              Dim inputs = fresh.GetInputObjects()
                                              If inputs.Count = 0 Then Return
                                              Dim first = TryCast(inputs(0), ConstructAction.GeoPointInput)
                                              If first Is Nothing OrElse first.Fixed Then Return
                                              first.ForceValue(chainEnd.Value)
                                              fresh.OnEnter()
                                          Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                                              Diagnostics.EventInfo("Joonestus: joone jätkamine", ex.Message)
                                          End Try
                                      End Sub))
    End Sub
End Class
