Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.Windows.Forms
Imports CADability.Actions

' 1.27.3: täpne sisestus joonistuskäsu ajal; 1.37.0: käsurea sisestusrida (CadWorkspace.Kasurida.vb). Käsu ajal trükitud märk läheb
' sinna ka siis, kui kursor on lõuendil, ja Enter annab väärtuse käsule. Kujud on kirjas failis DraftInput.vb (100 · 1250/2 · 10,20.5 ·
' 50 30 · 100<45). CADability enda käskudele (viirutus vms) antakse punkt või pikkus samal kujul mis enne.
Partial Friend NotInheritable Class CadWorkspace

    Private ReadOnly exactBox As New TextBox With {.Dock = DockStyle.Fill, .Font = New Font("Segoe UI", 9.5F), .AccessibleName = "Täpne sisestus", .BorderStyle = BorderStyle.FixedSingle}
    Private Const CharMessage As Integer = &H102

    Private Sub BuildExactInput()
        flatTips.SetToolTip(exactBox, DxfSorter.UiText.Translate("Arv või tehe: 100 · 1250/2. Punkt: 10,20.5 (X,Y) · 50 30 (ΔX ΔY) · 100<45 (kaugus ja nurk). Ristkülik: 150 300 või 150x300. Enter või klõps kinnitab."))
    End Sub

    ' Numbriklahvistiku koma annab eesti klaviatuuril koma; käsureal eraldab koma X-i ja Y-t, kümnendkoht on punkt. Seepärast on selle
    ' klahvi märk siin alati punkt.
    Private decimalKey As Boolean

    ' Käsurida on alati 2D joonisel; 3D mudelis oma käskude ajal (tuuma enda käskudele annab väärtuse Enter samalt realt).
    Private Function LineInput() As Boolean
        Return draftStyle OrElse RunningSteps() IsNot Nothing OrElse TryCast(cad?.CadFrame.ActiveAction, ConstructAction) IsNot Nothing
    End Function

    ' Käsu ajal trükitud märk läheb sisestusreale, ka siis, kui kursor on lõuendil (reale ei pea enne klõpsama).
    Private Function ExactTakesChar(m As Message) As Boolean
        If cad Is Nothing OrElse Not Visible OrElse Not LineInput() Then Return False
        Try
            Dim typed = ChrW(CInt(m.WParam.ToInt64() And &HFFFFL))
            If decimalKey AndAlso (typed = ","c OrElse typed = "."c) Then typed = "."c
            Dim direct = exactBox.Focused
            If direct AndAlso Not (decimalKey AndAlso typed = "."c) Then Return False
            Dim steps = RunningSteps()
            Dim running = steps IsNot Nothing OrElse TryCast(cad.CadFrame.ActiveAction, ConstructAction) IsNot Nothing
            If Not running Then Return False
            Dim words = steps?.Current IsNot Nothing AndAlso steps.Current.WantsWords
            If Char.IsControl(typed) OrElse (Not words AndAlso "0123456789-+=.,(<*/ ".IndexOf(typed) < 0 AndAlso Not (exactBox.TextLength > 0 AndAlso ")xX;".IndexOf(typed) >= 0) AndAlso
                                                          Not (Char.IsLetter(typed) AndAlso (exactBox.TextLength > 0 OrElse "RrØøDd".IndexOf(typed) >= 0))) Then Return False
            If typed = " "c AndAlso exactBox.TextLength = 0 Then Return False
            ' R10 või 20 mm: täht läheb reale ja Enter ütleb, et siin on vaja arvu. Enne kadus täht vaikselt ja R10 tähendas läbimõõtu 10.
            Dim target = Control.FromChildHandle(m.HWnd)
            If target Is Nothing OrElse Not (target Is Me OrElse Contains(target)) Then Return False
            If Not direct AndAlso (TypeOf target Is TextBoxBase OrElse TypeOf target Is ComboBox OrElse TypeOf target Is UpDownBase OrElse TypeOf target.Parent Is UpDownBase) Then Return False
            If Not direct Then
                exactBox.Focus()
                exactBox.SelectionStart = exactBox.TextLength
            End If
            exactBox.SelectedText = typed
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
        If cad Is Nothing Then Return
        Dim steps = RunningSteps()
        If steps IsNot Nothing Then
            ClosePopup()
            Dim typed = exactBox.Text
            Remember(typed.Trim())
            Try
                ' Sammu vastus tühjendab rea ise (AdvanceSteps); vigane sisestus jääb parandamiseks alles.
                steps.Submit(typed)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus: käsurida", ex)
            End Try
            Return
        End If
        Dim text = exactBox.Text.Trim()
        If text = "" Then Return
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
                ExactMessage("Selle sammu väärtus sisesta lõuendi paremas ülanurgas käsu väljale.")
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
        ' 2D-s jätkab oma käsk valiku "Jätka" järgi; 3D-s jätkub joon alati eelmise otsast.
        If (draftStyle AndAlso Not continueLines) OrElse Not chainEnd.HasValue OrElse auxMode OrElse Not IsHandleCreated Then Return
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
