Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0 (Jüri 25.12.2026, pilt väljade paneelist lõuendi nurgas: "see ei meeldi mulle ... see, kus mõõdud panen, peaks olema nagu
' sellel TruTopsil all, määran mõõdud või kui raadius"): käsurida lõuendi all. Kolm rida nagu tema 2D CAD-is:
'   1. juhis, mida käsk praegu ootab                         [Kõik] [OK]
'   2. sisestus: arv, tehe, X,Y või tekst; noolega eelmised  [Lõpp]
'   3. hiire koht X, Y ja mõõtmise tulemus
' Trükkida saab kohe: kursorit ei pea enne reale klõpsama. Enter = OK, Esc = Lõpp.
Partial Friend NotInheritable Class CadWorkspace

    Private ReadOnly commandPanel As New Panel With {.Dock = DockStyle.Bottom, .Height = 84}
    Private ReadOnly allButton As New Button With {.Text = "Kõik", .FlatStyle = FlatStyle.Flat, .TabStop = False, .Enabled = False}
    Private ReadOnly okButton As New Button With {.Text = "OK", .FlatStyle = FlatStyle.Flat, .TabStop = False, .Enabled = False}
    Private ReadOnly endButton As New Button With {.Text = "Lõpp", .FlatStyle = FlatStyle.Flat, .TabStop = False, .Enabled = False}
    Private ReadOnly calcButton As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly historyButton As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False}
    Private ReadOnly coordLabel As New Label With {.Tag = "live", .AutoSize = False, .TextAlign = ContentAlignment.MiddleLeft, .Text = "X:            Y:            mm"}
    Private ReadOnly resultLabel As New Label With {.Tag = "live", .AutoSize = False, .TextAlign = ContentAlignment.MiddleLeft, .AutoEllipsis = True}
    Private ReadOnly copiesLabel As New Label With {.AutoSize = False, .TextAlign = ContentAlignment.MiddleRight, .Text = "Koopiaid:", .Visible = False}
    Private ReadOnly copiesBox As New NumericUpDown With {.Minimum = 1, .Maximum = 500, .Value = 1, .Visible = False, .TabStop = False}
    Private ReadOnly typedBefore As New List(Of String)
    Private historyIndex As Integer = -1
    Private stepNote As String = ""

    Private Sub BuildCommandPanel()
        statusLabel.Dock = DockStyle.None
        exactBox.Dock = DockStyle.None
        For Each button In {allButton, okButton, endButton, calcButton, historyButton}
            button.Text = DxfSorter.UiText.Translate(button.Text)
            button.Tag = "cad-toggle"
            commandPanel.Controls.Add(button)
        Next
        copiesLabel.Text = DxfSorter.UiText.Translate(copiesLabel.Text)
        commandPanel.Controls.Add(statusLabel)
        commandPanel.Controls.Add(exactBox)
        commandPanel.Controls.Add(coordLabel)
        commandPanel.Controls.Add(resultLabel)
        commandPanel.Controls.Add(copiesLabel)
        commandPanel.Controls.Add(copiesBox)
        flatTips.SetToolTip(allButton, DxfSorter.UiText.Translate("Rakenda käsk joonise kõigile sobivatele elementidele (Ctrl+Enter)."))
        flatTips.SetToolTip(okButton, DxfSorter.UiText.Translate("Kinnita sisestus või valitud elemendid (Enter)."))
        flatTips.SetToolTip(endButton, DxfSorter.UiText.Translate("Lõpeta käsk (Esc)."))
        flatTips.SetToolTip(calcButton, DxfSorter.UiText.Translate("Arvuti: tehte võib ka otse reale trükkida, näiteks 1250/2 või (30+5)*2."))
        flatTips.SetToolTip(historyButton, DxfSorter.UiText.Translate("Varem sisestatud väärtused (nool üles ja alla)."))
        AddHandler allButton.Click, Sub()
                                        RunningSteps()?.TakeAll()
                                        FocusCanvas()
                                    End Sub
        AddHandler okButton.Click, Sub()
                                       ApplyExact()
                                       FocusCanvas()
                                   End Sub
        AddHandler endButton.Click, Sub() StopCommand()
        AddHandler calcButton.Click, Sub() ShowCalculator()
        AddHandler historyButton.Click, Sub() ShowTyped()
        ' Kolmnurk joonistatakse ise: kõigis kirjades seda märki ei ole.
        AddHandler historyButton.Paint, Sub(sender, e)
                                            Dim half = historyButton.Width / 6.0F, x = historyButton.Width / 2.0F, y = historyButton.Height / 2.0F
                                            e.Graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
                                            Using brush As New SolidBrush(historyButton.ForeColor)
                                                e.Graphics.FillPolygon(brush, New PointF() {New PointF(x - half, y - half / 2), New PointF(x + half, y - half / 2), New PointF(x, y + half / 2)})
                                            End Using
                                        End Sub
        AddHandler commandPanel.Resize, Sub() PlaceCommandPanel()
        AddHandler exactBox.TextChanged, Sub()
                                             ShowButtons()
                                             RunningSteps()?.TypedChanged(exactBox.Text)
                                         End Sub
    End Sub

    Private Sub FocusCanvas()
        If cad IsNot Nothing Then cad.CadCanvas.Focus()
    End Sub

    Private Function RunningSteps() As StepAction
        Return TryCast(cad?.CadFrame.ActiveAction, StepAction)
    End Function

    ' Kõik kõrgused ja laiused ekraani eralduse järgi (kutsub ApplySizes).
    Private Sub StyleCommandPanel(strip As Color, ink As Color, paper As Color)
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim wanted = CInt(84 * ratio)
        If commandPanel.Height <> wanted Then commandPanel.Height = wanted
        commandPanel.BackColor = strip
        For Each button In {allButton, okButton, endButton, calcButton, historyButton}
            ' Programmi üldine nupukujundus teeb nupud kõrgeks ja laia äärega; siin on read madalad.
            button.MinimumSize = Size.Empty
            button.Padding = Padding.Empty
            button.Font = promptFont
            button.BackColor = paper
            button.ForeColor = ink
            button.FlatAppearance.BorderColor = If(AppTheme.Dark, Color.FromArgb(70, 84, 100), Color.FromArgb(178, 188, 202))
        Next
        For Each label In {statusLabel, coordLabel, resultLabel, copiesLabel}
            label.BackColor = strip
            label.ForeColor = ink
        Next
        resultLabel.ForeColor = If(AppTheme.Dark, Color.FromArgb(130, 190, 255), Color.FromArgb(16, 92, 190))
        If CStr(calcButton.Tag) <> ToolLook() Then
            calcButton.Tag = ToolLook()
            Dim old = calcButton.Image
            calcButton.Image = CadIcons.Render("calc", CInt(18 * ratio), AppTheme.Dark)
            old?.Dispose()
        End If
        PlaceCommandPanel()
    End Sub

    Private Sub PlaceCommandPanel()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Double) CInt(value * ratio)
        Dim wide = commandPanel.ClientSize.Width
        Dim row = px(26), gap = px(4), buttonWide = px(76)
        Dim right = wide - gap
        okButton.SetBounds(right - buttonWide, px(3), buttonWide, row)
        allButton.SetBounds(right - 2 * buttonWide - gap, px(3), buttonWide, row)
        endButton.SetBounds(right - buttonWide, px(31), buttonWide, row)
        statusLabel.SetBounds(0, px(3), Math.Max(10, right - 2 * buttonWide - 3 * gap), row)
        calcButton.SetBounds(gap, px(31), px(28), row)
        Dim inputRight = right - buttonWide - gap
        If copiesBox.Visible Then
            copiesBox.SetBounds(inputRight - px(60), px(32), px(60), row)
            copiesLabel.SetBounds(inputRight - px(134), px(31), px(72), row)
            inputRight -= px(138)
        End If
        historyButton.SetBounds(inputRight - px(24), px(31), px(24), row)
        exactBox.SetBounds(gap + px(32), px(32), Math.Max(20, inputRight - px(28) - gap - px(32)), row)
        coordLabel.SetBounds(px(4), px(59), px(250), px(22))
        resultLabel.SetBounds(px(258), px(59), Math.Max(10, wide - px(262)), px(22))
    End Sub

    ' ---------- käsu käik ----------

    ''' <summary>
    ''' Lõpetab kõik pooleli käsud. CADability paneb uue käsu vana peale (vana jätkab pärast uue lõppu); siin on korraga ainult üks käsk.
    ''' </summary>
    Private Sub EndCommands()
        For round = 1 To 20
            Dim running = cad.CadFrame.ActiveAction
            If running Is Nothing OrElse TypeOf running Is CADability.Actions.SelectObjectsAction Then Return
            cad.CadFrame.RemoveActiveAction()
            If cad.CadFrame.ActiveAction Is running Then Return
        Next
    End Sub

    ''' <summary>Pärast tagasivõtmist käsu ajal: käsk jääb samale sammule või algab otsast, kui ta mäletab juba kadunud punkti või elementi.</summary>
    Private Sub ResumeSteps(action As StepAction)
        lastStructureCount = -1
        ' Enne käsku valitud elemendid on pärast tagasivõtmist teised objektid.
        startSelection = New List(Of Piece)
        If action.OnTop Then
            ' Suum käsu peal: see lõpeb ja kontrollitakse käsku, mis selle all ootab.
            cad.CadFrame.RemoveActiveAction()
            Dim below = RunningSteps()
            If below Is Nothing Then StopCommand() Else ResumeSteps(below)
            Return
        End If
        If action.StillValid() Then StepShown(action) Else StartSteps(action.Title, action.Plan)
    End Sub

    ''' <summary>Alustab käsku: esimene küsimus ilmub käsureale. Pooleli käsk lõpeb; onTop: pooleli käsk jätkab pärast (suum).</summary>
    Private Sub StartSteps(title As String, plan As Func(Of IEnumerable(Of CadStep)), Optional onTop As Boolean = False)
        If Not EnsureStarted() Then Return
        onTop = onTop AndAlso RunningSteps() IsNot Nothing
        If Not onTop Then EndCommands()
        Try
            auxMode = False
            runningStatus = Nothing
            chainEnd = Nothing
            stepNote = ""
            If Not onTop Then
                startSelection = SelectedPieces()
                If startSelection.Count > 0 Then cad.CadFrame.SelectedObjects = New GeoObjectList()
            End If
            exactBox.Clear()
            resultLabel.Text = ""
            Dim action As New StepAction(Me, title, plan) With {.OnTop = onTop}
            cad.CadFrame.SetAction(action)
            FocusCanvas()
            AdvanceSteps(action)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: käsk " & title, ex)
            StopCommand()
        End Try
    End Sub

    ' Enne käsu alustamist valitud elemendid: muutmise käsk kasutab neid kohe (tema 2D CAD-is valitakse elemendid käsu ajal; see töötab ka).
    Private startSelection As New List(Of Piece)

    Private Function SelectedPieces() As List(Of Piece)
        Dim result As New List(Of Piece)
        For Each item In SelectedObjects()
            result.AddRange(PiecesOf(item))
        Next
        Return result
    End Function

    Friend Sub AdvanceSteps(action As StepAction)
        Try
            exactBox.Clear()
            If Not action.Advance() Then
                Dim left = stepNote
                StopCommand()
                If left <> "" Then statusLabel.Text = left
                Return
            End If
            If exactBoxNext IsNot Nothing Then
                exactBox.Text = exactBoxNext
                exactBoxNext = Nothing
                exactBox.Focus()
                exactBox.SelectAll()
            End If
            StepShown(action)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus: käsk " & action.Title, ex)
            StopCommand()
        End Try
    End Sub

    ''' <summary>Klõps joonisel kinnitab trükitud väärtuse nagu Enter.</summary>
    Friend Sub SubmitTyped()
        Refused = False
        If exactBox.TextLength > 0 Then ApplyExact()
    End Sub

    ''' <summary>Viimane klõpsuga kinnitatud arv ei sobinud: klõps ise siis midagi ei tee.</summary>
    Friend Property Refused As Boolean

    Friend Sub DropTyped()
        exactBox.Clear()
    End Sub

    ''' <summary>Teade järgmise juhise ette (näiteks miks tulemust ei tulnud).</summary>
    Friend Sub Say(text As String)
        stepNote = DxfSorter.UiText.Translate(text)
        Refused = True
        Dim action = RunningSteps()
        ' Käsu enda sees (järgmine küsimus alles tuleb) jääb teade ootama: see näidatakse järgmise juhise ees.
        If action IsNot Nothing AndAlso action.IsBusy Then Return
        If action IsNot Nothing AndAlso action.Current IsNot Nothing Then StepShown(action) Else statusLabel.Text = stepNote
    End Sub

    ''' <summary>Tulemus kolmandale reale (mõõtmine, mitu elementi muudeti).</summary>
    Private Sub Report(text As String)
        distanceShown = False
        resultLabel.Text = text
    End Sub

    Friend Sub StepShown(action As StepAction)
        Dim ask = action.Current
        If ask Is Nothing Then Return
        Dim text = If(ask.Lead = "", "", ask.Lead & " – ") & DxfSorter.UiText.Translate(ask.Prompt)
        If action.FrameStart.HasValue Then text = DxfSorter.UiText.Translate(If(ask.WantsFence, "Klõpsa lõikejoone lõppu.", "Klõpsa raami vastasnurka."))
        If action.Marked.Count > 0 Then
            text = DxfSorter.UiText.Translate("Valitud elemente:") & " " & action.Marked.Count.ToString(Globalization.CultureInfo.CurrentCulture) & ". " &
                DxfSorter.UiText.Translate("Enter või OK rakendab, Ctrl+klõps lisab või võtab ära.")
        End If
        statusLabel.Text = DxfSorter.UiText.Translate(action.Title) & ": " & If(stepNote = "", "", stepNote & " ") & text
        stepNote = ""
        If copiesBox.Visible <> ask.ShowCopies Then
            copiesBox.Visible = ask.ShowCopies
            copiesLabel.Visible = ask.ShowCopies
            PlaceCommandPanel()
        End If
        ShowButtons()
        ShowPointer(action)
        paintedLook = ""
        RefreshMarks()
    End Sub

    Friend Sub PointerMoved(action As StepAction)
        ShowPointer(action)
        ' Lõuend joonistatakse uuesti ainult siis, kui midagi muutus: eelvaade, raam, haaratud punkt või esile tõstetud element.
        Dim look = action.Look()
        If look <> "" AndAlso look = paintedLook Then Return
        paintedLook = look
        RefreshMarks()
    End Sub

    Private paintedLook As String = ""

    ' Kas kolmandal real on eelmise punkti kaugus (kaob sammuga) või käsu tulemus (jääb).
    Private distanceShown As Boolean

    Private Sub ShowPointer(action As StepAction)
        ShowPlace(action.Pointer)
        If action.Current Is Nothing OrElse Not action.Current.Base.HasValue Then
            If distanceShown Then resultLabel.Text = ""
            distanceShown = False
            Return
        End If
        distanceShown = True
        Dim d = action.Pointer - action.Current.Base.Value
        Dim angle = d.Angle * 180 / Math.PI
        If angle < 0 Then angle += 360
        resultLabel.Text = "ΔX " & Mm(d.X) & "   ΔY " & Mm(d.Y) & "   " & DxfSorter.UiText.Translate("pikkus") & " " & Mm(d.Size) & "   " & DxfSorter.UiText.Translate("nurk") & " " &
            angle.ToString("0.##", Globalization.CultureInfo.InvariantCulture) & "°"
    End Sub

    Private Sub ShowPlace(p As DPoint)
        Dim culture = Globalization.CultureInfo.InvariantCulture
        coordLabel.Text = "X:  " & p.X.ToString("0.000", culture) & "      Y:  " & p.Y.ToString("0.000", culture) & "      mm"
    End Sub

    Private Sub ShowButtons()
        Dim action = RunningSteps()
        Dim running = action IsNot Nothing AndAlso action.Current IsNot Nothing
        Dim other = Not running AndAlso cad IsNot Nothing AndAlso cad.CadFrame.ActiveAction IsNot Nothing AndAlso Not TypeOf cad.CadFrame.ActiveAction Is CADability.Actions.SelectObjectsAction
        Dim wantedAll = running AndAlso action.CanTakeAll
        Dim wantedOk = (running AndAlso (action.CanConfirm OrElse exactBox.TextLength > 0)) OrElse (other AndAlso exactBox.TextLength > 0)
        If allButton.Enabled <> wantedAll Then allButton.Enabled = wantedAll
        If okButton.Enabled <> wantedOk Then okButton.Enabled = wantedOk
        If endButton.Enabled <> (running OrElse other) Then endButton.Enabled = running OrElse other
        ShowToolStates()
    End Sub

    ' ---------- sisestatud väärtused ja arvuti ----------

    Private Sub Remember(text As String)
        If text = "" Then Return
        typedBefore.Remove(text)
        typedBefore.Insert(0, text)
        If typedBefore.Count > 30 Then typedBefore.RemoveAt(30)
        historyIndex = -1
    End Sub

    Private Sub WalkTyped(older As Boolean)
        If typedBefore.Count = 0 Then Return
        historyIndex = Math.Max(-1, Math.Min(typedBefore.Count - 1, historyIndex + If(older, 1, -1)))
        exactBox.Text = If(historyIndex < 0, "", typedBefore(historyIndex))
        exactBox.SelectionStart = exactBox.TextLength
    End Sub

    ' Hüpikosa (varasemad väärtused või arvuti) käsurea kohal; teine vajutus samal nupul või Esc paneb selle kinni.
    Private popup As Panel
    Private popupOwner As Button

    Private Function ClosePopup() As Boolean
        If popup Is Nothing Then Return False
        Dim old = popup
        popup = Nothing
        popupOwner = Nothing
        Controls.Remove(old)
        old.Dispose()
        Return True
    End Function

    Private Function OpenPopup(owner As Button, size As Size, alignRight As Boolean) As Panel
        Dim again = popupOwner Is owner
        ClosePopup()
        If again Then Return Nothing
        Dim corner = PointToClient(owner.PointToScreen(System.Drawing.Point.Empty))
        popup = New Panel With {.Size = size, .BorderStyle = BorderStyle.FixedSingle, .BackColor = commandPanel.BackColor}
        ' Juhise rida jääb nähtavale: hüpikosa on terve käsurea paneeli kohal.
        Dim top = PointToClient(commandPanel.PointToScreen(System.Drawing.Point.Empty)).Y
        popup.Location = New System.Drawing.Point(Math.Max(0, If(alignRight, corner.X + owner.Width - size.Width, corner.X)), Math.Max(0, top - size.Height))
        popupOwner = owner
        Controls.Add(popup)
        popup.BringToFront()
        Return popup
    End Function

    Private Sub FocusInput()
        exactBox.Focus()
        exactBox.SelectionStart = exactBox.TextLength
    End Sub

    Private Sub ShowTyped()
        If typedBefore.Count = 0 Then
            Report(DxfSorter.UiText.Translate("Veel ei ole midagi sisestatud"))
            Return
        End If
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim window = OpenPopup(historyButton, New Size(CInt(220 * ratio), CInt(Math.Min(10, typedBefore.Count) * 24 * ratio) + 4), True)
        If window Is Nothing Then Return
        Dim list As New ListBox With {.Dock = DockStyle.Fill, .BorderStyle = BorderStyle.None, .Font = promptFont, .IntegralHeight = False, .BackColor = calcButton.BackColor, .ForeColor = calcButton.ForeColor}
        list.Items.AddRange(typedBefore.Cast(Of Object)().ToArray())
        AddHandler list.Click, Sub()
                                   If list.SelectedItem Is Nothing Then Return
                                   exactBox.Text = CStr(list.SelectedItem)
                                   BeginInvoke(New System.Action(Sub()
                                                                     ClosePopup()
                                                                     FocusInput()
                                                                 End Sub))
                               End Sub
        window.Controls.Add(list)
    End Sub

    ' Nupud numbrite ja tehtemärkidega sisestusrea kohal; "=" arvutab rea väärtuse valmis.
    Private Sub ShowCalculator()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim window = OpenPopup(calcButton, New Size(CInt(212 * ratio), CInt(142 * ratio)), False)
        If window Is Nothing Then Return
        Dim signs = {"7", "8", "9", "/", "(", "4", "5", "6", "*", ")", "1", "2", "3", "-", ",", "0", ".", "<-", "+", "="}
        For index = 0 To signs.Length - 1
            Dim sign = signs(index)
            Dim key As New Button With {.Text = sign, .FlatStyle = FlatStyle.Flat, .Font = promptFont, .TabStop = False, .BackColor = calcButton.BackColor, .ForeColor = calcButton.ForeColor, .UseMnemonic = False}
            key.FlatAppearance.BorderColor = calcButton.FlatAppearance.BorderColor
            key.SetBounds(CInt((2 + (index Mod 5) * 41.5) * ratio), CInt((2 + (index \ 5) * 34.5) * ratio), CInt(40 * ratio), CInt(33 * ratio))
            AddHandler key.Click, Sub()
                                      Select Case sign
                                          Case "<-"
                                              If exactBox.TextLength > 0 Then exactBox.Text = exactBox.Text.Substring(0, exactBox.TextLength - 1)
                                          Case "="
                                              Dim value As Double
                                              If DraftInput.Evaluate(exactBox.Text, value) Then
                                                  exactBox.Text = Math.Round(value, 6).ToString(Globalization.CultureInfo.InvariantCulture)
                                              Else
                                                  Report(DxfSorter.UiText.Translate("Tehet ei saanud arvutada."))
                                              End If
                                          Case Else
                                              exactBox.AppendText(sign)
                                      End Select
                                      FocusInput()
                                  End Sub
            window.Controls.Add(key)
        Next
    End Sub

    ' ---------- sammude tegemine (käskude jaoks) ----------

    Private Shared Function Ghosts(ParamArray curves As DraftCurve()) As IEnumerable(Of DraftCurve)
        Return curves
    End Function

    Private Shared Function AskSpot(prompt As String, Optional base As DPoint? = Nothing, Optional preview As Func(Of DPoint, IEnumerable(Of DraftCurve)) = Nothing) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsSpot = True, .Base = base, .Preview = preview}
    End Function

    Private Shared Function AskSpotOrValue(prompt As String, Optional base As DPoint? = Nothing, Optional preview As Func(Of DPoint, IEnumerable(Of DraftCurve)) = Nothing, Optional placeFor As Func(Of Double, DPoint, DPoint) = Nothing,
                                           Optional pointFirst As Boolean = False) As CadStep
        ' Arvu samm: 12,5 on arv. Ainult seal, kus peaasi on punkt (pointFirst), tähendab koma X,Y.
        Return New CadStep With {.Prompt = prompt, .WantsSpot = True, .WantsValue = True, .Base = base, .Preview = preview, .PlaceFor = placeFor, .NumberFirst = Not pointFirst}
    End Function

    ' Trükitud arv kohana: kaugus punktist hiire suunas, nurk punktist, pikkus antud suunas.
    Private Shared Function AtDistance(c As DPoint, Optional share As Double = 1) As Func(Of Double, DPoint, DPoint)
        Return Function(value, mouse) c + (value * share) * If(mouse.DistanceTo(c) < 0.0000001, New DPoint(1, 0), (mouse - c).Unit())
    End Function

    Private Shared Function AtAngle(c As DPoint) As Func(Of Double, DPoint, DPoint)
        Return Function(value, mouse) c + DPoint.Polar(value * Math.PI / 180, Math.Max(1.0, mouse.DistanceTo(c)))
    End Function

    Private Shared Function AtLength(from As DPoint, u As DPoint) As Func(Of Double, DPoint, DPoint)
        Return Function(value, mouse) from + value * u
    End Function

    Private Shared Function AskValue(prompt As String, Optional blank As Boolean = False) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsValue = True, .WantsBlank = blank}
    End Function

    Private Shared Function AskItem(prompt As String, accept As Func(Of Piece, Boolean), Optional refusal As String = Nothing) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsItem = True, .Accept = accept, .Refusal = refusal}
    End Function

    Private Shared Function AskSet(prompt As String, accept As Func(Of Piece, Boolean)) As CadStep
        Return New CadStep With {.Prompt = prompt, .WantsSet = True, .Accept = accept}
    End Function

    Private Shared Function IsStraight(found As Piece) As Boolean
        Return found.Curve IsNot Nothing AndAlso Not found.Curve.IsArc
    End Function

    Private Shared Function IsRound(found As Piece) As Boolean
        Return found.Curve IsNot Nothing AndAlso found.Curve.IsArc
    End Function

    Private Shared Function IsDrawn(found As Piece) As Boolean
        Return Not found.Guide
    End Function

    Private Shared Function IsDrawnCurve(found As Piece) As Boolean
        Return found.Curve IsNot Nothing AndAlso Not found.Guide
    End Function

    Private Shared Function IsCurve(found As Piece) As Boolean
        Return found.Curve IsNot Nothing
    End Function
End Class
