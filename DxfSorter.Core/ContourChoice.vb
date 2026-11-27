Imports System.Globalization

Public Enum ShapeKind
    Line = 0
    Arc = 1
    Circle = 2
    Polyline = 3
End Enum

Public Structure ShapeVertex
    Public X As Double
    Public Y As Double
    ' LWPOLYLINE-i kõverus (tan(nurk / 4)) sellest tipust järgmiseni; 0 = sirge.
    Public Bulge As Double
End Structure

' Joonise objekt kuvamiseks (maailmakoordinaadid, nurgad kraadides vastupäeva).
' LINE: (X1; Y1) - (X2; Y2). ARC: keskpunkt, Radius, StartAngle -> EndAngle vastupäeva. CIRCLE: keskpunkt ja Radius.
' POLYLINE: Vertices (Closed = suletud).
Public Class DrawingShape
    Public Property Kind As ShapeKind
    Public Property Layer As String
    Public Property X1 As Double
    Public Property Y1 As Double
    Public Property X2 As Double
    Public Property Y2 As Double
    Public Property CenterX As Double
    Public Property CenterY As Double
    Public Property Radius As Double
    Public Property StartAngle As Double
    Public Property EndAngle As Double
    Public Property Vertices As IReadOnlyList(Of ShapeVertex) = New List(Of ShapeVertex)
    Public Property Closed As Boolean
End Class

' Drawing.ChooseContourAt tulemus: Success = detail seoti valitud kontuuriga; muidu Message selgitab, miks mitte (detail jääb muutmata).
Public Class ContourChoiceResult
    Public ReadOnly Property Success As Boolean
    Public ReadOnly Property Message As String
    Friend Sub New(success As Boolean, message As String)
        Me.Success = success : Me.Message = message
    End Sub
End Class

' Segaste detailide käsitsi valik (JC): joonise kuvamise andmed ja kontuuri valik klõpsuga. PART_NAME- ja sildita režiimis.
Public Partial Class Drawing
    Private displayGeometry As List(Of Entity)
    Private unsupportedObjects As List(Of UnsupportedObject)
    Private contourGroups As List(Of List(Of Entity))
    Private contourBoxes As List(Of Box)
    Private contourLinker As LabelLinker
    Private contourCorners As PointGrid
    Private shapeCache As List(Of DrawingShape)
    Private extentCache As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)?

    ' Detailid, mille tuvastus jäi segaseks ja mille kontuuri peab operaator valima (Part.NeedsContourChoice).
    Public ReadOnly Property ChoiceParts As IReadOnlyList(Of Part)
        Get
            Return Parts.Where(Function(p) p.NeedsContourChoice).ToList()
        End Get
    End Property

    ' Kas joonises saab kontuuri käsitsi valida (PART_NAME-režiim; tabelirežiimis ei).
    Public ReadOnly Property SupportsContourChoice As Boolean
        Get
            Return contourLinker IsNot Nothing
        End Get
    End Property

    ' Kõik joonise lõikegeomeetria objektid (ilma peidetud kihtide ja duplikaatideta) kuvamiseks.
    Public Function Shapes() As IReadOnlyList(Of DrawingShape)
        If shapeCache Is Nothing Then shapeCache = If(displayGeometry, New List(Of Entity)).Select(AddressOf ToShape).ToList()
        Return shapeCache
    End Function

    ' Detaili salvestatavad objektid.
    Public Function PartShapes(part As Part) As IReadOnlyList(Of DrawingShape)
        If part Is Nothing Then Return New List(Of DrawingShape)
        Return part.Geometry.Select(AddressOf ToShape).ToList()
    End Function

    ' Joonise ja siltide ühine piirkast (MinX, MinY, MaxX, MaxY); tühja joonise korral kõik 0.
    Public ReadOnly Property Extent As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
        Get
            If extentCache.HasValue Then Return extentCache.Value
            Dim box As New Box
            For Each e In If(displayGeometry, New List(Of Entity))
                Dim b = e.Bounds()
                If b.MinX <= b.MaxX AndAlso Double.IsFinite(b.MinX) AndAlso Double.IsFinite(b.MaxX) AndAlso Double.IsFinite(b.MinY) AndAlso Double.IsFinite(b.MaxY) Then box.Add(b)
            Next
            For Each p In Parts
                If Double.IsFinite(p.LabelX) AndAlso Double.IsFinite(p.LabelY) Then box.Add(New Point(p.LabelX, p.LabelY))
            Next
            extentCache = If(box.MinX > box.MaxX, (0.0, 0.0, 0.0, 0.0), (box.MinX, box.MinY, box.MaxX, box.MaxY))
            Return extentCache.Value
        End Get
    End Property

    ' Kontuur (koos aukudega), mille ChooseContourAt punktis (x; y) valiks: tühi, kui punktis suletud kontuuri pole. Hõljutamise esiletõstmiseks.
    Public Function ContourShapesAt(x As Double, y As Double) As IReadOnlyList(Of DrawingShape)
        If contourLinker Is Nothing OrElse Not Double.IsFinite(x) OrElse Not Double.IsFinite(y) Then Return New List(Of DrawingShape)
        Dim contours = contourLinker.ContoursAt(New Point(x, y))
        If contours.Count = 0 Then Return New List(Of DrawingShape)
        ' Hõljutamisel ei arvutata väga suure lehe sisu (sadu kontuure): näidatakse ainult kontuuri ennast.
        Dim members = If(contourLinker.Members(contours(0), 300, Parts.Select(Function(q) New Point(q.LabelX, q.LabelY)).ToList()), New List(Of Integer) From {contours(0)})
        Return members.SelectMany(Function(g) contourLinker.GroupEntities(g)).Select(AddressOf ToShape).ToList()
    End Function

    ' Seob detaili väikseima suletud kontuuriga, mis punkti (x; y) sisaldab, koos kontuuri aukudega (teise sildiga detaili geomeetriat ei võeta).
    ' Edu korral on staatus Part.ManualStatus ("Valmis (käsitsi valitud)") ja lisatakse hoiatus. Ebaõnnestumisel jääb detail muutmata
    ' ja tulemuse Message nimetab põhjuse (nt punktis pole kontuuri, kontuur kattub teise detailiga).
    Public Function ChooseContourAt(part As Part, x As Double, y As Double) As ContourChoiceResult
        If part Is Nothing OrElse Not Parts.Contains(part) Then Return New ContourChoiceResult(False, "Detaili ei leitud sellest joonisest.")
        If contourLinker Is Nothing Then Return New ContourChoiceResult(False, "Kontuuri käsitsi valik ei ole selles joonises (tabelirežiim) toetatud.")
        If Not (part.NeedsContourChoice OrElse part.ContourChosenManually OrElse part.Status = Part.ReadyStatus OrElse part.IsUnlabelled) Then Return New ContourChoiceResult(False, "Detaili olek ei luba kontuuri valida: " & part.Status)
        If Not Double.IsFinite(x) OrElse Not Double.IsFinite(y) Then Return New ContourChoiceResult(False, "Punkti koordinaat on vigane.")
        ' Käsitsi valitud detail peab täitma samad nimereeglid mis automaatselt tuvastatud (J4): keelatud märgid asendatakse, liiga pikk või
        ' reserveeritud nimi keeldub (detail jääb segaseks ja operaator saab ta vahele jätta).
        Dim fixedName = CleanName(part.Name)
        Dim nameProblem = Drawing.NameProblem(fixedName)
        If nameProblem IsNot Nothing Then Return New ContourChoiceResult(False, "Nimi ei sobi: " & nameProblem & ". Muuda nimi CAD-is ja ava joonis uuesti või jäta detail vahele.")
        Dim contours = contourLinker.ContoursAt(New Point(x, y))
        If contours.Count = 0 Then Return New ContourChoiceResult(False, "Selles punktis ei ole suletud kontuuri. Klõpsa detaili sisse.")
        Dim chosen = contours(0)
        ' Teiste detailide sildid: saar augu sees, mille materjalis on võõras silt, ei kuulu sellele detailile; sildita saar (keermeauk) kuulub.
        Dim labels = Parts.Select(Function(q) New Point(q.LabelX, q.LabelY)).ToList()
        Dim ownIndex = Parts.IndexOf(part)
        Dim foreignLabels = labels.Where(Function(l, i) i <> ownIndex).ToList()
        Dim memberGroups = contourLinker.Members(chosen, 20000, foreignLabels)
        If memberGroups Is Nothing Then Return New ContourChoiceResult(False, "Valitud kontuuri sees on üle 20000 objekti (leht või raam?). Klõpsa detaili sisse.")
        Dim members = memberGroups.OrderBy(Function(g) g).SelectMany(Function(g) contourLinker.GroupEntities(g)).ToList()
        Dim memberSet As New HashSet(Of Entity)(members)
        Dim other = Parts.FirstOrDefault(Function(o) o IsNot part AndAlso o.IsReady AndAlso o.Geometry.Any(Function(e) memberSet.Contains(e)))
        If other IsNot Nothing Then Return New ContourChoiceResult(False, "Valitud kontuur kattub detailiga " & other.Name & ". Klõpsa selle detaili sisse, mille silt see on.")
        Dim foreignLabel = contourLinker.HasOtherLabel(chosen, memberGroups, labels, ownIndex)
        If foreignLabel >= 0 Then Return New ContourChoiceResult(False, "Valitud kontuuri materjalis on detaili " & Parts(foreignLabel).Name & " silt. Klõpsa detaili sisse, mitte raami või teise detaili peale.")
        Dim box = contourBoxes(chosen)
        Dim inside = If(unsupportedObjects, New List(Of UnsupportedObject)).Where(Function(u) u.Touches(box)).ToList()
        If inside.Count > 0 Then Return New ContourChoiceResult(False, "Valitud kontuuri kastis on toetamata objekt: " & Describe(inside))
        part.Geometry = members
        part.Bounds = New Box With {.MinX = box.MinX, .MinY = box.MinY, .MaxX = box.MaxX, .MaxY = box.MaxY}
        ResolveDuplicates(part)
        If fixedName <> part.Name Then
            Warnings.Add("Nimi muudetud: '" & ShortText(part.Name) & "' -> '" & ShortText(fixedName) & "' (Windowsi failinimes keelatud märgid).")
            part.OriginalName = part.Name : part.Name = fixedName
        End If
        part.Status = Part.ManualStatus : part.NeedsContourChoice = False : part.ContourChosenManually = True : part.Note = Nothing
        Warnings.RemoveAll(Function(w) w.StartsWith(part.Name & ": kontuur valiti käsitsi", StringComparison.Ordinal) OrElse w.StartsWith(part.Name & ": silt asub augus", StringComparison.Ordinal))
        Dim text = part.Name & ": kontuur valiti käsitsi (" & part.Geometry.Count.ToString(CultureInfo.InvariantCulture) & " objekti). Kontrolli seda enne lõikamist."
        Warnings.Add(text)
        Warnings.RemoveAll(Function(w) w.StartsWith("Paksus puudub detailil " & part.Name & ":", StringComparison.Ordinal))
        If part.Thickness Is Nothing Then Warnings.Add("Paksus puudub detailil " & part.Name & ": salvestatakse kausta '" & NoThicknessFolder & "'.")
        Return New ContourChoiceResult(True, text)
    End Function

    Private Shared Function ToShape(e As Entity) As DrawingShape
        Dim shape As New DrawingShape With {.Layer = e.Layer}
        Select Case e.Kind
            Case "LINE"
                Dim v = e.Ends()
                shape.Kind = ShapeKind.Line : shape.X1 = v(0).X : shape.Y1 = v(0).Y : shape.X2 = v(1).X : shape.Y2 = v(1).Y
            Case "ARC"
                shape.Kind = ShapeKind.Arc : shape.CenterX = e.Number(10) : shape.CenterY = e.Number(20) : shape.Radius = e.Number(40)
                shape.StartAngle = e.Number(50) : shape.EndAngle = e.Number(51)
            Case "CIRCLE"
                shape.Kind = ShapeKind.Circle : shape.CenterX = e.Number(10) : shape.CenterY = e.Number(20) : shape.Radius = e.Number(40)
            Case Else
                shape.Kind = ShapeKind.Polyline : shape.Closed = (CInt(e.Number(70)) And 1) = 1
                shape.Vertices = e.CadVertices().Select(Function(v) New ShapeVertex With {.X = v.Position.X, .Y = v.Position.Y, .Bulge = v.Bulge}).ToList()
        End Select
        Return shape
    End Function
End Class
