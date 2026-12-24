Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

' 1.25.0 (kasutaja 23.12.2026, pilt oma 2D CAD-i aknast: "2D võiks olla nagu mul see on mis pildi andsin"): Joonestuse 2D vaade.
' Sama CADability mudel mis 3D vaates, aga paigutus on nagu tavalises 2D joonestusprogrammis: must lõuend punaste telgedega,
' üleval joonistusnupud (punkt, joon, horisontaal- ja vertikaaljoon, ristkülik, ring, kaar, tekst, nurgad), vasakul abijoonte ja
' ringide tulp, paremal paneel "Muuda" (nihuta, pööra, skaleeri, peegelda, värv, joonetüüp, raadius, läbimõõt), all haaramine,
' suum ja mõõdud ning kõige all käsurida ("Käsk?"). Ikoonid on CADability enda nupupildid (MIT, ButtonImages), käsud tema MenuId-d.
Partial Friend NotInheritable Class CadWorkspace
    Private draftStyle As Boolean
    Private hookedView As CADability.ModelView
    Private fillingLineTypes As Boolean
    Private lastStateCheck As Date
    Private Const FlatPrompt As String = "Käsk?"
    Private iconsAssigned As Boolean

    Private Shared Sub CollectIcons(items As CADability.UserInterface.MenuWithHandler(), found As Dictionary(Of String, Integer))
        If items Is Nothing Then Return
        For Each item In items
            If item Is Nothing Then Continue For
            If item.ID IsNot Nothing AndAlso item.ImageIndex >= 0 AndAlso Not found.ContainsKey(item.ID) Then found(item.ID) = item.ImageIndex
            CollectIcons(item.SubMenus, found)
        Next
    End Sub

    ' CADability nupupilt 16 × 15; tumedas vaates tehakse mustad jooned heledaks, punane jääb.
    Private Shared Function IconFor(source As Image) As Image
        If Not AppTheme.Dark Then Return source
        Dim result As New Bitmap(source)
        For y = 0 To result.Height - 1
            For x = 0 To result.Width - 1
                Dim pixel = result.GetPixel(x, y)
                If pixel.A > 0 AndAlso pixel.R < 70 AndAlso pixel.G < 70 AndAlso pixel.B < 70 Then result.SetPixel(x, y, Color.FromArgb(pixel.A, 232, 236, 240))
            Next
        Next
        Return result
    End Function

    Private iconIndex As Dictionary(Of String, Integer)

    Private Function PickIcon(menuId As String, spare As Integer, Optional aux As Boolean = False) As Image
        If iconIndex Is Nothing Then
            iconIndex = New Dictionary(Of String, Integer)(StringComparer.Ordinal)
            Try
                CollectIcons(CADability.UserInterface.MenuResource.LoadMenuDefinition("SDI Menu", True, cad.CadFrame), iconIndex)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.EventInfo("Joonestus 2D: nupupiltide loend", ex.Message)
            End Try
        End If
        If spare = AxisIconHorizontal OrElse spare = AxisIconVertical Then Return IconFor(AxisIcon(spare = AxisIconHorizontal))
        If spare <= AuxIconHorizontal AndAlso spare >= RepeatIcon Then Return IconFor(OwnIcon(spare))
        Dim images = ButtonImages.ButtonImageList.Images
        Dim index = spare
        If menuId IsNot Nothing AndAlso iconIndex.ContainsKey("MenuId." & menuId) Then index = iconIndex("MenuId." & menuId)
        If index < 0 OrElse index >= images.Count Then Return Nothing
        Return IconFor(If(aux, AuxTint(images(index)), images(index)))
    End Function

    Private Const AxisIconHorizontal As Integer = -11
    Private Const AxisIconVertical As Integer = -12
    ' Oma joonistatud nupupildid (1.26.0): abijooned, mõõtmine, käsu kordamine.
    Private Const AuxIconHorizontal As Integer = -21
    Private Const AuxIconVertical As Integer = -22
    Private Const AuxIconShow As Integer = -23
    Private Const AuxIconDelete As Integer = -24
    Private Const MeasureIconDistance As Integer = -25
    Private Const MeasureIconObject As Integer = -26
    Private Const RepeatIcon As Integer = -27

    ' Abijoone nupupilt: sama pilt mis joonistuskäsul, aga punane (joonistatav joon) on oranž nagu abijooned lõuendil.
    Private Shared Function AuxTint(source As Image) As Image
        Dim result As New Bitmap(source)
        For y = 0 To result.Height - 1
            For x = 0 To result.Width - 1
                Dim pixel = result.GetPixel(x, y)
                If pixel.A > 0 AndAlso pixel.R > 150 AndAlso pixel.G < 90 AndAlso pixel.B < 90 Then result.SetPixel(x, y, Color.FromArgb(pixel.A, AuxColour))
            Next
        Next
        Return result
    End Function

    Private Shared Function OwnIcon(kind As Integer) As Image
        Dim picture As New Bitmap(16, 15)
        Using g = Graphics.FromImage(picture), orange As New Pen(AuxColour), black As New Pen(Color.Black), red As New Pen(Color.FromArgb(255, 0, 0))
            orange.DashStyle = Drawing2D.DashStyle.Dot
            Select Case kind
                Case AuxIconHorizontal
                    g.DrawLine(orange, 0, 7, 15, 7)
                    g.DrawRectangle(black, 6, 5, 4, 4)
                Case AuxIconVertical
                    g.DrawLine(orange, 8, 0, 8, 14)
                    g.DrawRectangle(black, 6, 5, 4, 4)
                Case AuxIconShow
                    g.DrawLine(orange, 0, 4, 15, 4)
                    g.DrawLine(orange, 4, 0, 4, 14)
                    g.DrawEllipse(black, 7, 7, 7, 5)
                    g.FillRectangle(Brushes.Black, 10, 9, 2, 2)
                Case AuxIconDelete
                    g.DrawLine(orange, 0, 4, 15, 4)
                    g.DrawLine(orange, 4, 0, 4, 14)
                    g.DrawLine(red, 8, 7, 14, 13) : g.DrawLine(red, 14, 7, 8, 13)
                    g.DrawLine(red, 9, 7, 15, 13) : g.DrawLine(red, 13, 7, 7, 13)
                Case MeasureIconDistance
                    g.DrawLine(black, 1, 3, 1, 11) : g.DrawLine(black, 14, 3, 14, 11)
                    g.DrawLine(red, 2, 7, 13, 7)
                    g.DrawLine(red, 2, 7, 4, 5) : g.DrawLine(red, 2, 7, 4, 9)
                    g.DrawLine(red, 13, 7, 11, 5) : g.DrawLine(red, 13, 7, 11, 9)
                Case MeasureIconObject
                    g.DrawEllipse(black, 1, 1, 10, 10)
                    g.DrawLine(red, 6, 6, 14, 13)
                    g.DrawLine(red, 14, 13, 11, 13) : g.DrawLine(red, 14, 13, 14, 10)
                Case Else
                    ' Käsu kordamine: ringnool.
                    g.DrawArc(black, 2, 2, 11, 10, 30, 290)
                    g.DrawLine(black, 12, 1, 12, 5) : g.DrawLine(black, 12, 5, 8, 5)
            End Select
        End Using
        Return picture
    End Function

    ' Horisontaal- ja vertikaaljoone nupupilt (CADabilitys sellist käsku ei ole): punane joon mustade otsaristidega, 16 × 15.
    Private Shared Function AxisIcon(horizontal As Boolean) As Image
        Dim picture As New Bitmap(16, 15)
        Using g = Graphics.FromImage(picture), red As New Pen(Color.FromArgb(255, 0, 0)), black As New Pen(Color.Black)
            If horizontal Then
                g.DrawLine(red, 2, 7, 13, 7)
                g.DrawLine(black, 2, 5, 2, 9) : g.DrawLine(black, 13, 5, 13, 9)
            Else
                g.DrawLine(red, 8, 2, 8, 12)
                g.DrawLine(black, 6, 2, 10, 2) : g.DrawLine(black, 6, 12, 10, 12)
            End If
        End Using
        Return picture
    End Function

    ' Käsud, mis töötavad valitud objektidega: ilma valikuta ei teeks CADability midagi ega ütleks ka, miks.
    Private Shared ReadOnly selectionCommands As String() = {"Object.Move", "Object.Rotate", "Object.Scale", "Object.Reflect", "Object.Delete", "Copy.Matrix", "Copy.Circular"}

    Private Sub RunFlatCommand(menuId As String, caption As String, Optional aux As Boolean = False)
        If selectionCommands.Contains(menuId) AndAlso Not NeedSelection(SelectedObjects().Count) Then Return
        chainEnd = Nothing
        RunCommand(menuId, aux)
        If cad Is Nothing Then Return
        ' Kohe tehtav käsk (suum, tagasivõtmine, lüliti) ei jäta käsku pooleli: käsurida jääb ootele.
        Dim running = cad.CadFrame.ActiveAction
        If running Is Nothing OrElse TypeOf running Is CADability.Actions.SelectObjectsAction Then
            runningStatus = Nothing
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
        Else
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate(caption) & " — " &
                DxfSorter.UiText.Translate(If(draftStyle, "klõpsa punkt või trüki täpne mõõt (100 · 100<45 · 50 30) ja vajuta Enter; Esc lõpetab.", "väärtused küsib käsk lõuendi paremas ülanurgas; Esc lõpetab.")))
        End If
    End Sub

    ' Käsurea tekst käsu ajal. Korduv käsk (abijoon järjest, "korda joonistuskäsku") lõpeb ja algab iga objekti järel uuesti:
    ' lõpp paneb käsureale "Käsk?", uus algus toob sama teksti tagasi (FlatActionStarted).
    Private runningStatus As String

    Private Sub ShowCommandStatus(text As String)
        runningStatus = text
        statusLabel.Text = text
    End Sub

    Private Sub FlatActionStarted(action As CADability.Actions.Action)
        If draftStyle AndAlso runningStatus IsNot Nothing AndAlso TypeOf action Is CADability.Actions.ConstructAction Then statusLabel.Text = runningStatus
        ContinueLineLater(action)
    End Sub

    Private Sub StartAxisLine(horizontal As Boolean)
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            cad.CadFrame.SetAction(New AxisLineAction(horizontal))
            cad.CadCanvas.Focus()
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate(If(horizontal, "Horisontaaljoon", "Vertikaaljoon")) & " — " &
                DxfSorter.UiText.Translate(If(draftStyle, "klõpsa punkt või trüki täpne mõõt (100 · 100<45 · 50 30) ja vajuta Enter; Esc lõpetab.", "väärtused küsib käsk lõuendi paremas ülanurgas; Esc lõpetab.")))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: telgjoon", ex)
        End Try
    End Sub

    ' Ülal valitud joonetüüp ja värv lähevad uuele objektile siis, kui see mudelisse lisatakse joonistuskäsu ajal (CADability enda
    ' vaikestiil paneks muidu alati pidevjoone). Kopeerimisel, nihutamisel ja tagasivõtmisel jäävad objekti enda omadused.
    Private chosenPattern As CADability.Attribute.LinePattern
    Private chosenColour As CADability.Attribute.ColorDef
    Private hookedModel As CADability.Model

    Private Sub HookModel()
        Dim model = cad.CadFrame.Project?.GetActiveModel()
        If model Is hookedModel Then Return
        If hookedModel IsNot Nothing Then
            RemoveHandler hookedModel.AddingGeoObjectEvent, AddressOf StyleNewObject
            RemoveHandler hookedModel.CalculateExtentForZoomTotalEvent, AddressOf DrawingExtent
        End If
        hookedModel = model
        chosenPattern = Nothing
        chosenColour = Nothing
        If model IsNot Nothing Then
            AddHandler model.AddingGeoObjectEvent, AddressOf StyleNewObject
            ' 1.26.0: "Kõik nähtavale" ei arvesta abijooni (CadWorkspace.Abijooned.vb).
            AddHandler model.CalculateExtentForZoomTotalEvent, AddressOf DrawingExtent
        End If
        drawingPen = Nothing
        If model IsNot Nothing Then UseDrawingPen()
    End Sub

    Private Sub StyleNewObject(item As CADability.GeoObject.IGeoObject, ByRef cancel As Boolean)
        NoteLineEnd(item)
        If Not draftStyle OrElse (Not auxMode AndAlso chosenPattern Is Nothing AndAlso chosenColour Is Nothing) Then Return
        Try
            Dim running = TryCast(cad.CadFrame.ActiveAction, CADability.Actions.ConstructAction)
            If running Is Nothing Then Return
            Dim id = If(running.GetID(), "")
            If Not (id.StartsWith("Constr.", StringComparison.Ordinal) OrElse id.StartsWith("Lehemeister.", StringComparison.Ordinal)) Then Return
            If auxMode Then
                ' 1.26.0: abijoone nupust käivitatud käsk – tulemus on abijoon (kiht, oranž punktiir, sirge venitatud pikaks).
                MakeAux(item)
                Return
            End If
            Dim withPattern = TryCast(item, CADability.Attribute.ILinePattern)
            If chosenPattern IsNot Nothing AndAlso withPattern IsNot Nothing Then withPattern.LinePattern = chosenPattern
            Dim withColour = TryCast(item, CADability.Attribute.IColorDef)
            If chosenColour IsNot Nothing AndAlso withColour IsNot Nothing Then withColour.ColorDef = chosenColour
            Dim withWidth = TryCast(item, CADability.Attribute.ILineWidth)
            If drawingPen IsNot Nothing AndAlso withWidth IsNot Nothing Then withWidth.LineWidth = drawingPen
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 2D: uue objekti stiil", ex.Message)
        End Try
    End Sub

    Private Sub FlatActionEnded(action As CADability.Actions.Action)
        If Not draftStyle OrElse TypeOf action Is CADability.Actions.SelectObjectsAction Then Return
        ' 1.26.0: mõõtmise tulemus jääb käsureale, kuni algab järgmine käsk.
        If TypeOf action Is MeasureAction AndAlso measureResult IsNot Nothing Then
            statusLabel.Text = measureResult
        Else
            statusLabel.Text = DxfSorter.UiText.Translate(FlatPrompt)
        End If
    End Sub

    ' ---------- joonetüüp ja värv ----------

    Private Sub FillLineTypes()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.LinePatternList
        If list Is Nothing Then Return
        fillingLineTypes = True
        Try
            lineTypeBox.Items.Clear()
            For index = 0 To list.Count - 1
                lineTypeBox.Items.Add(LineTypeName(list(index)))
            Next
            Dim current = list.Current
            For index = 0 To list.Count - 1
                If list(index) Is current Then lineTypeBox.SelectedIndex = index
            Next
            If lineTypeCaption IsNot Nothing Then lineTypeCaption.Text = If(lineTypeBox.SelectedItem Is Nothing, "", CStr(lineTypeBox.SelectedItem))
        Finally
            fillingLineTypes = False
        End Try
    End Sub

    ' CADability vaikimisi joonetüüpide nimed eesti keeles; muud nimed (nt avatud DXF-ist) jäävad nii, nagu on.
    Private Shared Function LineTypeName(pattern As CADability.Attribute.LinePattern) As String
        Select Case If(pattern.Name, "").Trim().ToLowerInvariant()
            Case "solid", "continuous" : Return DxfSorter.UiText.Translate("Pidevjoon")
            Case "dashed" : Return DxfSorter.UiText.Translate("Kriipsjoon")
            Case "dash dotted", "dashdotted", "dash-dotted" : Return DxfSorter.UiText.Translate("Kriipspunktjoon")
            Case "dotted" : Return DxfSorter.UiText.Translate("Punktjoon")
            Case "abijoon" : Return DxfSorter.UiText.Translate("Abijoon (punktiir)")
        End Select
        Return pattern.Name
    End Function

    Private Sub ChooseLineType()
        If fillingLineTypes OrElse cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.LinePatternList
        Dim index = lineTypeBox.SelectedIndex
        If list Is Nothing OrElse index < 0 OrElse index >= list.Count Then Return
        list.Current = list(index)
        chosenPattern = list(index)
        If lineTypeCaption IsNot Nothing Then lineTypeCaption.Text = CStr(lineTypeBox.SelectedItem)
        cad.CadCanvas.Focus()
    End Sub

    Private Function SelectedObjects() As List(Of CADability.GeoObject.IGeoObject)
        Dim result As New List(Of CADability.GeoObject.IGeoObject)
        If cad Is Nothing Then Return result
        Dim picked = cad.CadFrame.SelectedObjects
        If picked Is Nothing Then Return result
        For index = 0 To picked.Count - 1
            result.Add(picked(index))
        Next
        Return result
    End Function

    Private Function NeedSelection(picked As Integer) As Boolean
        If picked > 0 Then Return True
        UiMessage.Show(Me, "Vali enne objektid, mida muuta (klõps objektil või raam ümber).", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return False
    End Function

    Private Sub ApplyLineTypeToSelection()
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim wanted = cad.CadFrame.Project.LinePatternList?.Current
        Dim targets = SelectedObjects().OfType(Of CADability.Attribute.ILinePattern)().ToList()
        If Not NeedSelection(targets.Count) Then Return
        Try
            For Each target In targets
                target.LinePattern = wanted
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: joonetüübi muutmine", ex)
        End Try
    End Sub

    Private Sub ShowCurrentColour()
        If colourSwatch Is Nothing OrElse cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim current = cad.CadFrame.Project.ColorList?.Current
        If current Is Nothing Then Return
        ' Mustal lõuendil joonistab CADability musta joone valgena (taustaga sama värv pööratakse ümber) – värviruut näitab seda, mida ekraanil näeb.
        Dim seen = current.Color
        If draftStyle AndAlso darkCanvas AndAlso seen.R = 0 AndAlso seen.G = 0 AndAlso seen.B = 0 Then seen = Color.White
        If Not draftStyle OrElse Not darkCanvas Then
            If seen.R = 255 AndAlso seen.G = 255 AndAlso seen.B = 255 Then seen = Color.Black
        End If
        colourSwatch.BackColor = seen
    End Sub

    Private Sub ChooseColour(forSelection As Boolean)
        If cad Is Nothing OrElse cad.CadFrame.Project Is Nothing Then Return
        Dim list = cad.CadFrame.Project.ColorList
        If list Is Nothing Then Return
        Dim targets = If(forSelection, SelectedObjects().OfType(Of CADability.Attribute.IColorDef)().ToList(), Nothing)
        If forSelection AndAlso Not NeedSelection(targets.Count) Then Return
        Using dialog As New ColorDialog With {.FullOpen = False, .Color = If(list.Current Is Nothing, Color.Black, list.Current.Color)}
            If dialog.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Try
                Dim picked = dialog.Color
                Dim name = "RGB " & picked.R.ToString(Globalization.CultureInfo.InvariantCulture) & " " & picked.G.ToString(Globalization.CultureInfo.InvariantCulture) & " " &
                    picked.B.ToString(Globalization.CultureInfo.InvariantCulture)
                Dim chosen = If(list.FindColor(picked), list.CreateOrFind(name, picked))
                If forSelection Then
                    For Each target In targets
                        target.ColorDef = chosen
                    Next
                Else
                    list.Current = chosen
                    chosenColour = chosen
                    ShowCurrentColour()
                End If
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Diagnostics.ShowError(Me, "Joonestus 2D: värvi muutmine", ex)
            End Try
        End Using
    End Sub

    ' ---------- ringi läbimõõt ja ümarduse raadius ----------

    Private Sub ChangeRadius(circles As Boolean)
        ' Ainult ringjoone kaared ja täisringid: ellipsil ja ellipsi kaarel ei ole üht raadiust (CADability annaks vea).
        Dim targets = SelectedObjects().OfType(Of CADability.GeoObject.Ellipse)().Where(Function(shape) shape.IsCircle AndAlso shape.IsArc <> circles).ToList()
        If targets.Count = 0 Then
            UiMessage.Show(Me, If(circles, "Vali enne ring või ringid, mille läbimõõtu muuta.", "Vali enne kaar või kaared (ümardused), mille raadiust muuta."), "Joonestus",
                           MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim present = If(circles, targets(0).Radius * 2, targets(0).Radius)
        Dim answer = UiMessage.AskText(If(circles, "Uus läbimõõt (mm):", "Uus raadius (mm):"), "Joonestus", present.ToString("0.###", Globalization.CultureInfo.CurrentCulture))
        If String.IsNullOrWhiteSpace(answer) Then Return
        Dim value As Double
        If Not Double.TryParse(answer.Trim().Replace(","c, "."c), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, value) OrElse value <= 0 Then
            UiMessage.Show(Me, "See ei ole positiivne arv: " & answer, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            For Each shape In targets
                shape.Radius = If(circles, value / 2, value)
            Next
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: raadiuse muutmine", ex)
        End Try
    End Sub
End Class

''' <summary>Horisontaal- või vertikaaljoon (1.25.0): alguspunkt ja lõpp-punkt; lõpp-punktist võetakse ainult see koordinaat, mis jääb
''' joone sihti. Pikkuse saab ka sisestada. Sisendite nimed on CADability joonekäsu omad.</summary>
Friend NotInheritable Class AxisLineAction
    Inherits CADability.Actions.ConstructAction

    Private ReadOnly horizontal As Boolean
    Private segment As CADability.GeoObject.Line
    Private startInput As GeoPointInput
    Private endInput As GeoPointInput

    Public Sub New(horizontal As Boolean)
        Me.horizontal = horizontal
    End Sub

    Public Overrides Function GetID() As String
        Return If(horizontal, "Lehemeister.Line.Horizontal", "Lehemeister.Line.Vertical")
    End Function

    Private Sub SetStart(p As CADability.GeoPoint)
        segment.StartPoint = p
        If Not endInput.Fixed Then segment.EndPoint = p Else ShowActiveObject = True
    End Sub

    Private Sub SetEnd(p As CADability.GeoPoint)
        Dim first = segment.StartPoint
        segment.EndPoint = If(horizontal, New CADability.GeoPoint(p.x, first.y, first.z), New CADability.GeoPoint(first.x, p.y, first.z))
        If startInput.Fixed Then ShowActiveObject = True
    End Sub

    Private Function SetLength(value As Double) As Boolean
        If value <= 0 Then Return False
        Dim first = segment.StartPoint, last = segment.EndPoint
        Dim direction = If(If(horizontal, last.x - first.x, last.y - first.y) < 0, -1.0, 1.0)
        segment.EndPoint = If(horizontal, New CADability.GeoPoint(first.x + direction * value, first.y, first.z), New CADability.GeoPoint(first.x, first.y + direction * value, first.z))
        Return True
    End Function

    Public Overrides Sub OnSetAction()
        segment = CADability.GeoObject.Line.Construct()
        segment.StartPoint = CADability.GeoPoint.Origin
        segment.EndPoint = CADability.GeoPoint.Origin
        ActiveObject = segment
        ShowActiveObject = False
        TitleId = "Constr.Line.TwoPoints"
        startInput = New GeoPointInput("Line.StartPoint")
        startInput.DefinesBasePoint = True
        AddHandler startInput.SetGeoPointEvent, AddressOf SetStart
        endInput = New GeoPointInput("Line.EndPoint")
        AddHandler endInput.SetGeoPointEvent, AddressOf SetEnd
        AddHandler endInput.GetGeoPointEvent, Function() segment.EndPoint
        Dim lengthInput As New LengthInput("Line.Length")
        lengthInput.Optional = True
        AddHandler lengthInput.SetLengthEvent, AddressOf SetLength
        AddHandler lengthInput.GetLengthEvent, Function() segment.Length
        SetInput(startInput, endInput, lengthInput)
        ShowAttributes = True
        MyBase.OnSetAction()
    End Sub
End Class
