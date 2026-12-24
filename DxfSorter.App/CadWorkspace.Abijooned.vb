Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.Forms

' 1.26.0 (kasutaja 24.12.2026: "lisaks võiks olla abijoonte lisamine" ning tema 2D CAD-i järgi "saaks kõik sama moodi"):
' 2D joonise abijooned, mõõtmine ja käsu kordamine.
'
' Abijoon on konstrueerimise abi, mitte joonise osa: lõpmatu (siin 20 m kummalegi poole) oranž punktiirjoon või abiring omal kihil
' "Abijooned". Nende lõikepunktidesse saab haarata, nende järgi saab kärpida ja pikendada, aga DXF-i ega STEP-i neid ei salvestata,
' "Kõik nähtavale" neid ei arvesta ja 3D vaates on need peidus. Abijoone teeb sama CADability joonistuskäsk mis päris joone, ainult
' "abijoone režiimis": mudelisse lisamise hetkel (Model.AddingGeoObjectEvent) pannakse objekt abijoonte kihile ja sirge venitatakse pikaks.
Partial Friend NotInheritable Class CadWorkspace
    Friend Const AuxLayerName As String = "Abijooned"
    ' Abijoone pikkus kummalegi poole keskpunktist (mm). Lõpmatut sirget CADability mudelis ei ole.
    Private Const AuxReach As Double = 20000.0
    Private Shared ReadOnly AuxColour As Color = Color.FromArgb(255, 140, 0)
    Private auxMode As Boolean
    Private auxShown As Boolean = True
    Private auxToggle As ToolStripButton
    Private repeatToggle As ToolStripButton
    Private measureResult As String

    Private Function AuxLayer(create As Boolean) As CADability.Attribute.Layer
        Dim project = cad?.CadFrame.Project
        If project Is Nothing OrElse project.LayerList Is Nothing Then Return Nothing
        Return If(create, project.LayerList.CreateOrFind(AuxLayerName), project.LayerList.Find(AuxLayerName))
    End Function

    Friend Shared Function IsAuxObject(item As CADability.GeoObject.IGeoObject) As Boolean
        Return item IsNot Nothing AndAlso item.Layer IsNot Nothing AndAlso String.Equals(item.Layer.Name, AuxLayerName, StringComparison.Ordinal)
    End Function

    Private Function AuxObjects() As List(Of CADability.GeoObject.IGeoObject)
        Dim result As New List(Of CADability.GeoObject.IGeoObject)
        Dim model = cad?.CadFrame.Project?.GetActiveModel()
        If model Is Nothing Then Return result
        For index = 0 To model.Count - 1
            If IsAuxObject(model(index)) Then result.Add(model(index))
        Next
        Return result
    End Function

    ''' <summary>Teeb äsja joonistatud objektist abijoone: abijoonte kiht, oranž punktiir; sirge venitatakse läbi oma keskpunkti pikaks.</summary>
    Private Sub MakeAux(item As CADability.GeoObject.IGeoObject)
        Dim project = cad.CadFrame.Project
        item.Layer = AuxLayer(True)
        Dim withPattern = TryCast(item, CADability.Attribute.ILinePattern)
        If withPattern IsNot Nothing Then withPattern.LinePattern = project.LinePatternList.CreateOrFind("Abijoon", 1.0, 2.0)
        Dim withColour = TryCast(item, CADability.Attribute.IColorDef)
        If withColour IsNot Nothing Then withColour.ColorDef = project.ColorList.CreateOrFind("Abijoon", AuxColour)
        ' 1.27.1: abijoonte kiht tekib esimese abijoonega; vaates tuleb see kohe nähtavaks teha (muidu ilmus esimene abijoon alles
        ' pärast järgmist abijoone käsku).
        ApplyAuxVisibility()
        Dim straight = TryCast(item, CADability.GeoObject.Line)
        If straight Is Nothing Then Return
        Dim direction = straight.EndPoint - straight.StartPoint
        If direction.Length < 0.000001 Then Return
        direction.Norm()
        Dim middle = straight.StartPoint + 0.5 * (straight.EndPoint - straight.StartPoint)
        straight.SetTwoPoints(middle - AuxReach * direction, middle + AuxReach * direction)
    End Sub

    ' Abijoone nupp: sama CADability joonistuskäsk, aga tulemus läheb abijooneks (vt StyleNewObject).
    Private Sub RunAuxCommand(menuId As String, caption As String)
        RunFlatCommand(menuId, caption, True)
        ShowAuxLines(True)
    End Sub

    Private Sub StartAuxAxis(horizontal As Boolean)
        If Not EnsureStarted() Then Return
        Try
            auxMode = True
            ShowAuxLines(True)
            cad.CadFrame.SetAction(New AuxAxisAction(horizontal, AuxReach, AddressOf MakeAux))
            cad.CadCanvas.Focus()
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate(If(horizontal, "Horisontaalne abijoon", "Vertikaalne abijoon")) & " — " &
                DxfSorter.UiText.Translate("klõpsa punkti, mida abijoon läbib (või trüki X ja Y, näiteks =50 30, ja vajuta Enter); Esc lõpetab."))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            auxMode = False
            Diagnostics.ShowError(Me, "Joonestus 2D: abijoon", ex)
        End Try
    End Sub

    ''' <summary>Abijooned nähtavale või peitu selles vaates. 3D vaates on need alati peidus.</summary>
    Private Sub ShowAuxLines(visible As Boolean)
        auxShown = visible
        ApplyAuxVisibility()
    End Sub

    Private Sub ApplyAuxVisibility()
        If auxToggle IsNot Nothing AndAlso auxToggle.Checked <> auxShown Then auxToggle.Checked = auxShown
        If cad Is Nothing Then Return
        Try
            Dim layer = AuxLayer(False)
            Dim view = TryCast(cad.CadFrame.ActiveView, CADability.ModelView)
            If layer Is Nothing OrElse view Is Nothing Then Return
            Dim wanted = draftStyle AndAlso auxShown
            If view.IsLayerVisible(layer) <> wanted Then
                view.SetLayerVisibility(layer, wanted)
                view.Invalidate()
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus 2D: abijoonte nähtavus", ex.Message)
        End Try
    End Sub

    Private Sub DeleteAuxLines()
        If Not EnsureStarted() Then Return
        Dim found = AuxObjects()
        If found.Count = 0 Then
            UiMessage.Show(Me, "Joonisel ei ole abijooni.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Dim project = cad.CadFrame.Project
            ' Üks tagasivõtmise samm kõigi abijoonte kohta.
            Using frame = project.Undo.UndoFrame
                project.GetActiveModel().Remove(New CADability.GeoObject.GeoObjectList(found.ToArray()))
            End Using
            statusLabel.Text = DxfSorter.UiText.Translate("Abijooned kustutatud:") & " " & found.Count.ToString(Globalization.CultureInfo.CurrentCulture)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: abijoonte kustutamine", ex)
        End Try
    End Sub

    ' "Kõik nähtavale" (ka CADability enda nupp ja faili avamine) arvestab ainult joonist: 40 m pikkused abijooned viiksid vaate kaugele.
    Private Function DrawingExtent(model As CADability.Model, projection As CADability.Projection) As CADability.BoundingRect
        Dim extent As CADability.BoundingRect
        Dim found = False
        Dim onlyAux = False
        For index = 0 To model.Count - 1
            If IsAuxObject(model(index)) Then
                onlyAux = True
                Continue For
            End If
            Dim part = model(index).GetExtent(projection, CADability.GeoObject.ExtentPrecision.Raw)
            If part.IsEmpty() Then Continue For
            If found Then extent.MinMax(part) Else extent = part
            found = True
        Next
        ' Ainult abijooned (või tühi mudel): vaade jääb nullpunkti ümber, mitte 40 m laiuseks.
        If Not found Then extent = If(onlyAux, New CADability.BoundingRect(-150, -100, 150, 100), New CADability.BoundingRect(-50, -50, 50, 50))
        If extent.Width = 0 AndAlso extent.Height = 0 Then extent.Inflate(50)
        Return extent
    End Function

    ''' <summary>Eksporditav projekt: sama mudel ilma abijoonteta (kloonid ajutises projektis). Kui abijooni ei ole, projekt ise.</summary>
    Private Function ProjectForExport(ByRef leftOut As Integer) As CADability.Project
        leftOut = 0
        Dim project = cad.CadFrame.Project
        Dim model = project.GetActiveModel()
        Dim kept As New List(Of CADability.GeoObject.IGeoObject)
        For index = 0 To model.Count - 1
            If IsAuxObject(model(index)) Then leftOut += 1 Else kept.Add(model(index))
        Next
        If leftOut = 0 Then Return project
        Dim copy = CADability.Project.CreateSimpleProject()
        Dim target = copy.GetActiveModel()
        For Each item In kept
            target.Add(item.Clone())
        Next
        Return copy
    End Function

    ' ---------- käsu kordamine ----------

    ' CADability seade "korda joonistuskäsku": pärast joone lõpetamist algab sama käsk uuesti, kuni Esc. Seade on CADability oma
    ' (jääb kasutaja profiili meelde) ja kehtib ka 3D vaates.
    Private Shared Function RepeatSetting() As Boolean
        Try
            Return CADability.Settings.GetBoolValue(CADability.Settings.GlobalSettings.GetValue("Action.RepeatConstruct"))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Return False
        End Try
    End Function

    Private Sub ToggleRepeat()
        Try
            CADability.Settings.GlobalSettings.SetValue("Action.RepeatConstruct", Not RepeatSetting())
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: käsu kordamine", ex)
        End Try
        If repeatToggle IsNot Nothing Then repeatToggle.Checked = RepeatSetting()
    End Sub

    ' ---------- mõõtmine (ei lisa joonisele midagi) ----------

    Private Shared Function Mm(value As Double) As String
        Return value.ToString("0.###", Globalization.CultureInfo.CurrentCulture)
    End Function

    Private Sub StartMeasure()
        If Not EnsureStarted() Then Return
        Try
            auxMode = False
            measureResult = Nothing
            cad.CadFrame.SetAction(New MeasureAction(Sub(first, last) measureResult = DistanceText(first, last)))
            cad.CadCanvas.Focus()
            ShowCommandStatus(DxfSorter.UiText.Translate("Käsk:") & " " & DxfSorter.UiText.Translate("Mõõda kaugust") & " — " &
                DxfSorter.UiText.Translate("klõpsa kaks punkti; joonisele ei lisata midagi. Esc katkestab."))
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: mõõtmine", ex)
        End Try
    End Sub

    Private Shared Function DistanceText(first As CADability.GeoPoint, last As CADability.GeoPoint) As String
        Dim dx = last.x - first.x, dy = last.y - first.y
        Dim angle = Math.Atan2(dy, dx) * 180 / Math.PI
        If angle < 0 Then angle += 360
        Return DxfSorter.UiText.Translate("Kaugus") & " " & Mm(Math.Sqrt(dx * dx + dy * dy + (last.z - first.z) * (last.z - first.z))) & " mm · ΔX " & Mm(Math.Abs(dx)) & " · ΔY " & Mm(Math.Abs(dy)) &
            " · " & DxfSorter.UiText.Translate("nurk") & " " & angle.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°"
    End Function

    ''' <summary>Valitud objektide mõõdud käsureale: joone pikkus ja nurk, ringi raadius ja läbimõõt, kaare raadius ja pikkus;
    ''' mitme objekti korral pikkus kokku (lõikepikkus). Kahe sirge korral ka nurk nende vahel.</summary>
    Private Sub MeasureSelection()
        If Not EnsureStarted() Then Return
        Dim picked = SelectedObjects()
        If picked.Count = 0 Then
            UiMessage.Show(Me, "Vali enne objekt või objektid, mida mõõta (klõps objektil või raam ümber).", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Dim curves = picked.OfType(Of CADability.GeoObject.ICurve)().ToList()
            If curves.Count = 0 Then
                statusLabel.Text = DxfSorter.UiText.Translate("Valitud objektidel ei ole pikkust (tekst, mõõt või pind).")
                Return
            End If
            Dim parts As New List(Of String)
            If curves.Count = 1 Then
                parts.Add(SingleMeasure(curves(0)))
            Else
                ' Abijoonel pikkust ei ole (lõpmatu sirge): pikkus kokku loetakse ainult joonise objektidest.
                Dim drawn = curves.Where(Function(curve) Not IsAuxObject(TryCast(curve, CADability.GeoObject.IGeoObject))).ToList()
                If drawn.Count > 0 Then
                    parts.Add(drawn.Count.ToString(Globalization.CultureInfo.CurrentCulture) & " " & DxfSorter.UiText.Translate("objekti") & " · " &
                              DxfSorter.UiText.Translate("pikkus kokku") & " " & Mm(drawn.Sum(Function(curve) curve.Length)) & " mm")
                End If
                Dim straights = curves.OfType(Of CADability.GeoObject.Line)().ToList()
                If curves.Count = 2 AndAlso straights.Count = 2 Then
                    Dim a = straights(0).EndPoint - straights(0).StartPoint, b = straights(1).EndPoint - straights(1).StartPoint
                    If a.Length > 0.000001 AndAlso b.Length > 0.000001 Then
                        Dim cosine = Math.Max(-1.0, Math.Min(1.0, (a.x * b.x + a.y * b.y + a.z * b.z) / (a.Length * b.Length)))
                        Dim between = Math.Acos(cosine) * 180 / Math.PI
                        parts.Add(DxfSorter.UiText.Translate("nurk sirgete vahel") & " " & between.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "° (" &
                                  (180 - between).ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°)")
                    End If
                End If
                If parts.Count = 0 Then parts.Add(DxfSorter.UiText.Translate("Valitud on ainult abijooned: pikkust ei ole (lõpmatud sirged)."))
            End If
            statusLabel.Text = String.Join(" · ", parts)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 2D: objekti mõõtmine", ex)
        End Try
    End Sub

    Private Shared Function SingleMeasure(curve As CADability.GeoObject.ICurve) As String
        Dim straight = TryCast(curve, CADability.GeoObject.Line)
        If straight IsNot Nothing Then
            If IsAuxObject(straight) Then Return DxfSorter.UiText.Translate("Abijoon: pikkust ei ole (lõpmatu sirge).")
            Return DxfSorter.UiText.Translate("Joon") & ": " & DistanceText(straight.StartPoint, straight.EndPoint)
        End If
        Dim shape = TryCast(curve, CADability.GeoObject.Ellipse)
        If shape IsNot Nothing AndAlso shape.IsCircle Then
            Dim text = DxfSorter.UiText.Translate(If(shape.IsArc, "Kaar", "Ringjoon")) & ": R " & Mm(shape.Radius) & " mm · Ø " & Mm(shape.Radius * 2) & " mm · " &
                DxfSorter.UiText.Translate("pikkus") & " " & Mm(curve.Length) & " mm"
            If shape.IsArc Then text &= " · " & DxfSorter.UiText.Translate("nurk") & " " & Math.Abs(shape.SweepParameter * 180 / Math.PI).ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°"
            Return text
        End If
        Return DxfSorter.UiText.Translate("Pikkus") & " " & Mm(curve.Length) & " mm"
    End Function
End Class

''' <summary>Horisontaalne või vertikaalne abijoon läbi ühe punkti (1.26.0). Pärast klõpsu algab sama käsk uuesti (mitu abijoont
''' järjest), Esc lõpetab. Joon saab abijoone välimuse kohe (eelvaade on oranž punktiir).</summary>
Friend NotInheritable Class AuxAxisAction
    Inherits CADability.Actions.ConstructAction

    Private ReadOnly horizontal As Boolean
    Private ReadOnly reach As Double
    Private ReadOnly prepare As Action(Of CADability.GeoObject.IGeoObject)
    Private segment As CADability.GeoObject.Line
    Private placed As Boolean

    Public Sub New(horizontal As Boolean, reach As Double, prepare As Action(Of CADability.GeoObject.IGeoObject))
        Me.horizontal = horizontal
        Me.reach = reach
        Me.prepare = prepare
    End Sub

    ' Kordamiseks teeb CADability uue käsu eelmisest (ActionStack.RemoveActiveAction otsib sellise konstruktori).
    Public Sub New(previous As AuxAxisAction)
        horizontal = previous.horizontal
        reach = previous.reach
        prepare = previous.prepare
    End Sub

    Public Overrides Function GetID() As String
        Return If(horizontal, "Lehemeister.Aux.Horizontal", "Lehemeister.Aux.Vertical")
    End Function

    Private Sub SetThrough(p As CADability.GeoPoint)
        If horizontal Then
            segment.SetTwoPoints(New CADability.GeoPoint(p.x - reach, p.y, p.z), New CADability.GeoPoint(p.x + reach, p.y, p.z))
        Else
            segment.SetTwoPoints(New CADability.GeoPoint(p.x, p.y - reach, p.z), New CADability.GeoPoint(p.x, p.y + reach, p.z))
        End If
        ShowActiveObject = True
    End Sub

    Public Overrides Sub OnSetAction()
        segment = CADability.GeoObject.Line.Construct()
        segment.SetTwoPoints(New CADability.GeoPoint(-1, 0, 0), New CADability.GeoPoint(1, 0, 0))
        ' Vaikeomadused peavad olema enne lisamist olemas (CADability loeb lõpetamisel objekti värvi ja joonetüübi nime).
        Frame.Project.SetDefaults(segment)
        prepare(segment)
        ActiveObject = segment
        ShowActiveObject = False
        TitleId = "Constr.Line.TwoPoints"
        Dim through As New GeoPointInput("Line.StartPoint")
        AddHandler through.SetGeoPointEvent, AddressOf SetThrough
        SetInput(through)
        MyBase.OnSetAction()
    End Sub

    ' Abijoone kiht, värv ja joonetüüp ei tohi jääda järgmiste joonte "viimaseks stiiliks".
    Protected Overrides Sub KeepAsLastStyle(go As CADability.GeoObject.IGeoObject)
    End Sub

    Public Overrides Sub OnDone()
        placed = True
        MyBase.OnDone()
    End Sub

    ' Ainult pärast paigutatud joont: Esc ei tohi käsku uuesti käivitada.
    Public Overrides Function AutoRepeat() As Boolean
        Return placed
    End Function
End Class

''' <summary>Kauguse mõõtmine kahe punkti vahel (1.26.0): näitab abiks joont, joonisele ei lisa midagi; tulemus läheb käsureale.</summary>
Friend NotInheritable Class MeasureAction
    Inherits CADability.Actions.ConstructAction

    Private ReadOnly report As Action(Of CADability.GeoPoint, CADability.GeoPoint)
    Private segment As CADability.GeoObject.Line
    Private firstInput As GeoPointInput
    Private lastInput As GeoPointInput

    Public Sub New(report As Action(Of CADability.GeoPoint, CADability.GeoPoint))
        Me.report = report
    End Sub

    Public Overrides Function GetID() As String
        Return "Lehemeister.Measure.Distance"
    End Function

    Private Sub SetFirst(p As CADability.GeoPoint)
        segment.StartPoint = p
        If Not lastInput.Fixed Then segment.EndPoint = p
    End Sub

    Private Sub SetLast(p As CADability.GeoPoint)
        segment.EndPoint = p
        If firstInput.Fixed Then ShowActiveObject = True
    End Sub

    Public Overrides Sub OnSetAction()
        segment = CADability.GeoObject.Line.Construct()
        segment.StartPoint = CADability.GeoPoint.Origin
        segment.EndPoint = CADability.GeoPoint.Origin
        Frame.Project.SetDefaults(segment)
        ActiveObject = segment
        ShowActiveObject = False
        TitleId = "Constr.Line.TwoPoints"
        firstInput = New GeoPointInput("Line.StartPoint")
        firstInput.DefinesBasePoint = True
        AddHandler firstInput.SetGeoPointEvent, AddressOf SetFirst
        lastInput = New GeoPointInput("Line.EndPoint")
        AddHandler lastInput.SetGeoPointEvent, AddressOf SetLast
        SetInput(firstInput, lastInput)
        MyBase.OnSetAction()
    End Sub

    Public Overrides Sub OnDone()
        report(segment.StartPoint, segment.EndPoint)
        ' Abijoont mudelisse ei lisata: ConstructAction lisab ainult nähtava aktiivse objekti.
        ShowActiveObject = False
        MyBase.OnDone()
    End Sub
End Class
