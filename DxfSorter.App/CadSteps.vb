Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Drafting

' 1.37.0 (Jüri 25.12.2026: "täiuslik joonestus 1/1 TruTopsiga ... kasuta joonista seal et näed kuidas käib, mitte ära oleta"):
' Joonestuse 2D käsk sammudena. Käsk on Iterator-funktsioon (CadWorkspace.Kasud*.vb): iga Yield on üks küsimus käsureal ("Vali
' sirge", "Sisesta läbimõõt …") ja vastus tuleb hiirega lõuendilt või klaviatuurilt käsureale. Sammud, nende järjekord ja see, et käsk
' algab pärast tulemust otsast peale, on samad mis tema 2D CAD-is; seal käidi kõik käsud 25.12.2026 päriselt läbi.

''' <summary>Joonise element, mida käsud muudavad: joon, kaar või ring; murdjoone ja teekonna iga osa eraldi (Index).</summary>
Friend Structure Piece
    Public Item As IGeoObject
    Public Index As Integer
    ''' <summary>Nothing: objekt, mille kuju käsud ei muuda (tekst, splain, ellips, mõõt); nihutada ja kustutada saab.</summary>
    Public Curve As DraftCurve
    Public Guide As Boolean
    ''' <summary>Lõikekontuur, paindejoon või märkus (DraftLayers).</summary>
    Public Kind As Integer

    Public ReadOnly Property Found As Boolean
        Get
            Return Item IsNot Nothing
        End Get
    End Property

    Public Function Same(other As Piece) As Boolean
        Return Item Is other.Item AndAlso Index = other.Index
    End Function
End Structure

''' <summary>Mida samm vastuseks sai.</summary>
Friend Enum StepAnswer
    Nothing_
    Spot
    Value
    Item
    Corner
    Several
    Frame
    Words
    Blank
End Enum

''' <summary>Üks küsimus käsureal: mida oodatakse, mida seni näidatakse ja mis vastuseks tuli.</summary>
Friend NotInheritable Class CadStep
    Public Property Prompt As String = ""

    ' ---------- mida samm vastu võtab ----------
    ''' <summary>Punkt: klõps (haarab) või X,Y käsureal.</summary>
    Public Property WantsSpot As Boolean
    ''' <summary>Klõps ei haara (näiteks poole näitamine).</summary>
    Public Property FreeSpot As Boolean
    ''' <summary>Üks arv.</summary>
    Public Property WantsValue As Boolean
    ''' <summary>Mitu arvu tühikuga (10 20 30).</summary>
    Public Property WantsSeveral As Boolean
    ''' <summary>Üks element.</summary>
    Public Property WantsItem As Boolean
    ''' <summary>Elemendi klõps haarab punkte (sälgu keskkoht).</summary>
    Public Property SnapsOnItem As Boolean
    ''' <summary>Nurk: kahe elemendi ühine ots või esimene element.</summary>
    Public Property WantsCorner As Boolean
    ''' <summary>Elementide kogum: klõps, raam kahe klõpsuga, Ctrl kogub, nupp Kõik.</summary>
    Public Property WantsSet As Boolean
    ''' <summary>Raam valib otspunkte (venitamine).</summary>
    Public Property PointFrame As Boolean
    ''' <summary>Raam ise on vastus (suum aknaga).</summary>
    Public Property OnlyFrame As Boolean
    ''' <summary>Element tähendab kogu kontuuri, kuhu ta kuulub.</summary>
    Public Property WholeContour As Boolean
    Public Property WantsWords As Boolean
    ''' <summary>Tühi Enter või OK on vastus.</summary>
    Public Property WantsBlank As Boolean
    ''' <summary>Koopiate arvu väli käsurea lõpus.</summary>
    Public Property ShowCopies As Boolean
    ''' <summary>1.39.0: klõps tühjas kohas alustab lõikejoont (või lohista); vastus on Frame ja Route.</summary>
    Public Property WantsFence As Boolean
    ''' <summary>Punkt või element: otsa, keskpunkti või lõikepunkti juures haarab punkti, mujal valib elemendi.</summary>
    Public Property SpotAtTips As Boolean
    ''' <summary>Kutsutakse iga hiireliigutusega enne, kui hiire alt elementi otsitakse.</summary>
    Public Property Following As Action(Of DPoint)
    ''' <summary>Mis punkte SpotAtTips lisaks haarab (X/Y-mõõt: ringi veerandpunktid, joone keskkoht).</summary>
    Public Property MoreTips As CadWorkspace.SnapKind()
    ''' <summary>Kui kaugelt (pikslit) elementi hiire alla loetakse.</summary>
    Public Property Grip As Double = 10
    ''' <summary>Hiire all olevat elementi ei värvita (käsk näitab ise, mis muutub).</summary>
    Public Property Quiet As Boolean
    ''' <summary>Kehtiv väärtus juhise ees (nt paralleeli kaugus, mis jääb alles); ei tõlgita.</summary>
    Public Property Lead As String = ""
    ''' <summary>Väärtused hiire kõrval. Nothing: joonistamisel eelvaate suurus.</summary>
    Public Property Reading As Func(Of CadWorkspace.StepAction, IList(Of String))
    ''' <summary>Osad, mis klõpsates kaovad.</summary>
    Public Property Fading As Func(Of CadWorkspace.StepAction, IEnumerable(Of DraftCurve))
    ''' <summary>Objekt, mis klõpsates joonisele tuleb, valmis kujul (mõõt).</summary>
    Public Property Shape As Func(Of CadWorkspace.StepAction, IGeoObject)

    ''' <summary>Eelmine punkt: kaugus ja nurk loetakse sellest, Orto hoiab sihti.</summary>
    Public Property Base As DPoint?
    Public Property Accept As Func(Of Piece, Boolean)
    Public Property Refusal As String
    Public Property Preview As Func(Of DPoint, IEnumerable(Of DraftCurve))
    Public Property CornerPreview As Func(Of Piece, DPoint, Piece, DPoint, CornerResult)
    ''' <summary>Juba valitud elemendid (näidatakse helesiniselt).</summary>
    Public Property Chosen As List(Of DraftCurve)
    ''' <summary>Samm mäletab objekti, mida Chosen ei näita (tekst): pärast tagasivõtmist algab käsk otsast.</summary>
    Public Property Holds As Boolean

    ' ---------- vastus ----------
    Public Property Gave As StepAnswer
    Public Property Spot As DPoint
    Public Property Number As Double
    Public Property Numbers As New List(Of Double)
    Public Property Words As String = ""
    Public Property Hit As Piece
    Public Property Other As Piece
    Public Property OtherSpot As DPoint
    Public Property Hits As New List(Of Piece)
    Public Property FrameA As DPoint
    Public Property FrameB As DPoint
    ''' <summary>Lõikejoon: kaks punkti või hiirega tõmmatud tee.</summary>
    Public Property Route As List(Of DPoint)

    Public Function InFrame(p As DPoint) As Boolean
        Return p.X >= Math.Min(FrameA.X, FrameB.X) AndAlso p.X <= Math.Max(FrameA.X, FrameB.X) AndAlso
            p.Y >= Math.Min(FrameA.Y, FrameB.Y) AndAlso p.Y <= Math.Max(FrameA.Y, FrameB.Y)
    End Function
End Class

Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>
    ''' Jooksev käsk CADability tegevusena: hiir ja käsurida annavad sammule vastuse, käsk läheb järgmise sammu juurde. Joonisele paneb
    ''' tulemuse käsk ise; siin on ainult küsimine, haaramine ja eelvaate andmed (joonistab PaintMarks).
    ''' </summary>
    Friend NotInheritable Class StepAction
        Inherits CADability.Actions.Action

        Private ReadOnly owner As CadWorkspace
        Private ReadOnly steps As IEnumerator(Of CadStep)
        ''' <summary>Käsu algus (pärast tagasivõtmist alustatakse käsku vajadusel otsast).</summary>
        Public ReadOnly Property Plan As Func(Of IEnumerable(Of CadStep))

        Public ReadOnly Property Title As String
        Public Property Current As CadStep
        ''' <summary>Käsk teise käsu peal (suum): kui see lõpeb, jätkab alumine.</summary>
        Public Property OnTop As Boolean
        ''' <summary>Koht, mille käsk saaks klõpsates (haaratud), ja hiire tegelik koht.</summary>
        Public Property Pointer As DPoint
        Public Property RawPointer As DPoint
        Public Property Snap As SnapResult
        Public Property Hover As Piece
        Public Property HoverOther As Piece
        Public Property HoverVertex As DPoint
        Public Property HoverSet As List(Of Piece)
        Public Property FrameStart As DPoint?
        ''' <summary>Pooleli lõikejoon (WantsFence): tõmmatud tee või joon esimesest klõpsust hiireni.</summary>
        Public ReadOnly Property Fence As List(Of DPoint)
            Get
                If Current Is Nothing OrElse Not Current.WantsFence Then Return Nothing
                If dragged IsNot Nothing AndAlso dragged.Count > 1 Then Return dragged
                If FrameStart.HasValue Then Return New List(Of DPoint) From {FrameStart.Value, RawPointer}
                Return Nothing
            End Get
        End Property
        Private dragged As List(Of DPoint)
        Private pressedAt As System.Drawing.Point
        ' Esc lohistamise ajal: nupu lahtilaskmine ei ole enam klõps.
        Private dropped As Boolean
        Private clickedAt As System.Drawing.Point
        Private clickedWhen As Date
        Public ReadOnly Property Marked As New List(Of Piece)
        Private place As System.Drawing.Point
        Private busy As Boolean

        ''' <summary>Käsk arvutab parajasti eelmise vastuse tulemust.</summary>
        Public ReadOnly Property IsBusy As Boolean
            Get
                Return busy
            End Get
        End Property

        Public Sub New(owner As CadWorkspace, title As String, plan As Func(Of IEnumerable(Of CadStep)))
            Me.owner = owner
            Me.Title = title
            Me.Plan = plan
            steps = plan().GetEnumerator()
        End Sub

        Public Overrides Function GetID() As String
            Return "Lehemeister.Kask"
        End Function

        ''' <summary>Järgmine küsimus. False: käsk sai läbi.</summary>
        Public Function Advance() As Boolean
            FrameStart = Nothing
            dragged = Nothing
            Marked.Clear()
            Hover = Nothing
            HoverOther = Nothing
            HoverSet = Nothing
            busy = True
            Try
                If Not steps.MoveNext() Then
                    Current = Nothing
                    Return False
                End If
            Finally
                busy = False
            End Try
            Current = steps.Current
            Follow(place)
            Return True
        End Function

        Private Sub Give(answer As StepAnswer)
            Current.Gave = answer
            owner.AdvanceSteps(Me)
        End Sub

        Private Function Allowed(candidate As Piece) As Boolean
            Return candidate.Found AndAlso (Current.Accept Is Nothing OrElse Current.Accept(candidate))
        End Function

        ''' <summary>Hiir liikus: haaratav punkt, hiire all olev element või nurk.</summary>
        Public Sub Follow(at As System.Drawing.Point)
            place = at
            If Current Is Nothing OrElse busy Then Return
            Dim ask = Current
            RawPointer = owner.PlaceAt(at)
            Pointer = RawPointer
            Snap = Nothing
            Hover = Nothing
            HoverOther = Nothing
            HoverSet = Nothing
            If FrameStart.HasValue Then Return
            ask.Following?.Invoke(RawPointer)
            Dim snapping = (ask.WantsSpot AndAlso Not ask.FreeSpot) OrElse ask.SnapsOnItem
            If snapping Then
                Dim found = owner.FindSnap(RawPointer, ask.Base)
                If found.Found Then
                    Snap = found
                    Pointer = Dp(found.Spot)
                Else
                    Pointer = owner.Straightened(RawPointer, ask.Base)
                End If
            End If
            If ask.WantsCorner Then
                Dim first As Piece = Nothing, second As Piece = Nothing
                Dim vertex As DPoint
                If owner.CornerNear(RawPointer, AddressOf Allowed, first, second, vertex) Then
                    Hover = first
                    HoverOther = second
                    HoverVertex = vertex
                    Return
                End If
            End If
            If ask.SpotAtTips AndAlso Snap.Found AndAlso Snap.Element.Found AndAlso (Snap.Kind = SnapKind.EndPoint OrElse Snap.Kind = SnapKind.Core OrElse Snap.Kind = SnapKind.Crossing OrElse
                Snap.Kind = SnapKind.Foot OrElse Snap.Kind = SnapKind.Touching OrElse (ask.MoreTips IsNot Nothing AndAlso ask.MoreTips.Contains(Snap.Kind))) Then Return
            If ask.WantsItem OrElse ask.WantsCorner OrElse (ask.WantsSet AndAlso Not ask.PointFrame AndAlso Not ask.OnlyFrame) Then
                Hover = owner.PieceNear(If(ask.SnapsOnItem, Pointer, RawPointer), owner.PixelsToMm(ask.Grip), AddressOf Allowed)
                If ask.SpotAtTips AndAlso Hover.Found Then Snap = Nothing
                If Not Hover.Found AndAlso ask.WantsSet Then
                    Hover = owner.OtherObjectNear(Me, at)
                    If Not Allowed(Hover) Then Hover = Nothing
                End If
                If Hover.Found AndAlso ask.WholeContour Then HoverSet = owner.ContourOf(Hover)
            End If
        End Sub

        ''' <summary>Elemendid, mis hiire all esile tõstetakse.</summary>
        Public Function Highlighted() As IEnumerable(Of Piece)
            Dim result As New List(Of Piece)(Marked)
            If Current IsNot Nothing AndAlso Current.Quiet Then Return result
            If HoverSet IsNot Nothing Then
                result.AddRange(HoverSet)
            ElseIf Hover.Found Then
                result.Add(Hover)
            End If
            If HoverOther.Found Then result.Add(HoverOther)
            Return result
        End Function

        ''' <summary>Eelvaade: mis klõpsates joonisele tuleks.</summary>
        Public Function Ghost() As IEnumerable(Of DraftCurve)
            If Current Is Nothing OrElse (FrameStart.HasValue AndAlso Not Current.WantsFence) Then Return Array.Empty(Of DraftCurve)()
            Try
                If Current.CornerPreview IsNot Nothing Then
                    Dim outcome As CornerResult = Nothing
                    If Hover.Found AndAlso HoverOther.Found Then
                        outcome = Current.CornerPreview(Hover, PickOn(Hover, HoverVertex), HoverOther, PickOn(HoverOther, HoverVertex))
                    ElseIf Hover.Found AndAlso Current.WantsItem Then
                        outcome = Current.CornerPreview(Hover, RawPointer, Nothing, Nothing)
                    End If
                    If outcome Is Nothing OrElse outcome.Problem <> "" Then Return Array.Empty(Of DraftCurve)()
                    Return outcome.Added
                End If
                If Current.Preview Is Nothing Then Return Array.Empty(Of DraftCurve)()
                Return Current.Preview(Pointer).Where(Function(curve) curve IsNot Nothing).ToList()
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Return Array.Empty(Of DraftCurve)()
            End Try
        End Function

        ''' <summary>Osad, mis klõpsates kaovad; valmis kujul objekt; väärtused hiire kõrval. Viga ei tohi lõuendi joonistamist katkestada.</summary>
        Public Function FadingParts() As IEnumerable(Of DraftCurve)
            If Current?.Fading Is Nothing Then Return Array.Empty(Of DraftCurve)()
            Try
                Return Current.Fading(Me).ToList()
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Return Array.Empty(Of DraftCurve)()
            End Try
        End Function

        Public Function ShapeNow() As IGeoObject
            If Current?.Shape Is Nothing Then Return Nothing
            Try
                Return Current.Shape(Me)
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Return Nothing
            End Try
        End Function

        Public Function ReadingNow(ghost As IEnumerable(Of DraftCurve)) As IList(Of String)
            If Current Is Nothing Then Return Nothing
            Try
                If Current.Reading IsNot Nothing Then Return Current.Reading(Me)
                If FrameStart.HasValue OrElse Current.WantsFence OrElse Current.CornerPreview IsNot Nothing Then Return Nothing
                Return owner.SizeOfGhost(ghost.ToList())
            Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
                Return Nothing
            End Try
        End Function

        ''' <summary>Mis lõuendil praegu käsu juures näha on. Tühi: muutub iga hiireliigutusega (eelvaade või raam).</summary>
        Public Function Look() As String
            If Current Is Nothing Then Return "-"
            If FrameStart.HasValue OrElse Current.Preview IsNot Nothing OrElse Current.CornerPreview IsNot Nothing OrElse Current.Reading IsNot Nothing OrElse
                Current.Shape IsNot Nothing OrElse Current.Fading IsNot Nothing Then Return ""
            Dim text = New System.Text.StringBuilder("+")
            For Each found In Highlighted()
                text.Append(Runtime.CompilerServices.RuntimeHelpers.GetHashCode(found.Item)).Append(":"c).Append(found.Index).Append(" "c)
            Next
            If Snap.Found Then text.Append(CInt(Snap.Kind)).Append("@"c).Append(Snap.Spot.x.ToString("R")).Append(","c).Append(Snap.Spot.y.ToString("R"))
            If HoverOther.Found Then text.Append(" n").Append(HoverVertex.ToString())
            Return text.ToString()
        End Function

        ' Klõpsu asemel koht elemendil nurgast eemal (nurka klõpsates on kumbki pool selge).
        Private Shared Function PickOn(found As Piece, vertex As DPoint) As DPoint
            If found.Curve.IsCircle Then Return found.Curve.At(0.25)
            Dim fromStart = found.Curve.A.DistanceTo(vertex) <= found.Curve.B.DistanceTo(vertex)
            Return found.Curve.At(If(fromStart, 0.4, 0.6))
        End Function

        Public Sub Click(at As System.Drawing.Point)
            If Current Is Nothing OrElse busy Then Return
            Follow(at)
            Dim ask = Current
            If ask.WantsSet Then
                ClickSet(ask)
                Return
            End If
            If ask.WantsFence AndAlso (FrameStart.HasValue OrElse Not Hover.Found) Then
                If FrameStart.HasValue Then
                    GiveFence(New List(Of DPoint) From {FrameStart.Value, RawPointer})
                Else
                    FrameStart = RawPointer
                    owner.StepShown(Me)
                End If
                Return
            End If
            If ask.WantsCorner AndAlso Hover.Found AndAlso HoverOther.Found Then
                ask.Hit = Hover
                ask.Spot = PickOn(Hover, HoverVertex)
                ask.Other = HoverOther
                ask.OtherSpot = PickOn(HoverOther, HoverVertex)
                Give(StepAnswer.Corner)
                Return
            End If
            If (ask.WantsItem OrElse ask.WantsCorner) AndAlso Hover.Found Then
                ask.Hit = Hover
                ask.Spot = If(ask.SnapsOnItem, Pointer, RawPointer)
                Give(StepAnswer.Item)
                Return
            End If
            If ask.WantsSpot Then
                ask.Spot = Pointer
                Give(StepAnswer.Spot)
                Return
            End If
            If ask.WantsItem OrElse ask.WantsCorner Then
                owner.Say(If(ask.Refusal, "Siin ei ole elementi, mida see käsk vajab."))
            ElseIf ask.WantsValue OrElse ask.WantsWords Then
                owner.Say(If(ask.WantsWords, "Kirjuta tekst käsureale ja vajuta Enter.", "Sisesta arv käsureale ja vajuta Enter."))
            End If
        End Sub

        ''' <summary>Lõikejoon on valmis.</summary>
        Public Sub GiveFence(route As List(Of DPoint))
            Current.Route = route
            FrameStart = Nothing
            dragged = Nothing
            Give(StepAnswer.Frame)
        End Sub

        Private Sub ClickSet(ask As CadStep)
            ' Ctrl lisab ja teine klõps võtab ära; Shift ainult lisab (tema 2D CAD-i kasutusjuhend 17.2).
            Dim held = System.Windows.Forms.Control.ModifierKeys
            Dim gathers = (held And (System.Windows.Forms.Keys.Control Or System.Windows.Forms.Keys.Shift)) <> 0
            Dim onlyAdds = (held And System.Windows.Forms.Keys.Shift) <> 0
            If FrameStart.HasValue Then
                ask.FrameA = FrameStart.Value
                ask.FrameB = RawPointer
                FrameStart = Nothing
                If ask.PointFrame OrElse ask.OnlyFrame Then
                    Give(StepAnswer.Frame)
                    Return
                End If
                Dim caught = owner.PiecesInFrame(AddressOf ask.InFrame, AddressOf Allowed)
                If caught.Count = 0 Then
                    owner.Say("Raami sisse ei jäänud ühtegi tervet elementi.")
                    owner.StepShown(Me)
                    Return
                End If
                If gathers Then
                    For Each found In caught
                        If Not Marked.Any(Function(known) known.Same(found)) Then Marked.Add(found)
                    Next
                    owner.StepShown(Me)
                    Return
                End If
                Finish(ask, caught)
                Return
            End If
            If Hover.Found Then
                Dim picked = If(HoverSet, New List(Of Piece) From {Hover})
                If gathers Then
                    For Each found In picked
                        Dim known = Marked.FindIndex(Function(other) other.Same(found))
                        If known < 0 Then Marked.Add(found) Else If Not onlyAdds Then Marked.RemoveAt(known)
                    Next
                    owner.StepShown(Me)
                    Return
                End If
                Finish(ask, picked)
                Return
            End If
            FrameStart = RawPointer
            owner.StepShown(Me)
        End Sub

        Private Sub Finish(ask As CadStep, picked As IEnumerable(Of Piece))
            ask.Hits.Clear()
            Dim taken As New HashSet(Of (IGeoObject, Integer))
            For Each found In Marked.Concat(picked)
                If taken.Add((found.Item, found.Index)) Then ask.Hits.Add(found)
            Next
            Give(StepAnswer.Several)
        End Sub

        ''' <summary>Nupp Kõik.</summary>
        Public Sub TakeAll()
            If Current Is Nothing OrElse Not Current.WantsSet OrElse Current.PointFrame OrElse Current.OnlyFrame Then Return
            Dim everything = owner.PiecesInFrame(Function(p) True, AddressOf Allowed)
            If everything.Count = 0 Then
                owner.Say("Joonisel ei ole ühtegi sobivat elementi.")
                Return
            End If
            Marked.Clear()
            Finish(Current, everything)
        End Sub

        Public ReadOnly Property CanTakeAll As Boolean
            Get
                Return Current IsNot Nothing AndAlso Current.WantsSet AndAlso Not Current.PointFrame AndAlso Not Current.OnlyFrame
            End Get
        End Property

        Public ReadOnly Property CanConfirm As Boolean
            Get
                Return Current IsNot Nothing AndAlso (Current.WantsBlank OrElse Marked.Count > 0)
            End Get
        End Property

        ''' <summary>Käsurealt tulnud tekst (Enter või OK). True, kui samm sai vastuse või vajalik teade on näidatud ja rea võib tühjendada.</summary>
        Public Function Submit(text As String) As Boolean
            If Current Is Nothing OrElse busy Then Return True
            Dim ask = Current
            If ask.WantsWords Then
                If text = "" AndAlso Not ask.WantsBlank Then Return True
                ask.Words = text
                Give(If(text = "", StepAnswer.Blank, StepAnswer.Words))
                Return True
            End If
            text = text.Trim()
            If text = "" Then
                If Marked.Count > 0 Then
                    Finish(ask, New List(Of Piece))
                ElseIf ask.WantsBlank Then
                    Give(StepAnswer.Blank)
                End If
                Return True
            End If
            Dim pointWanted = ask.WantsSpot AndAlso Not ask.FreeSpot OrElse ask.SnapsOnItem
            Dim read = DraftInput.Parse(text, pointWanted AndAlso Not ask.WantsSeveral OrElse (pointWanted AndAlso text.Contains(","c)))
            Select Case read.Kind
                Case DraftInputKind.Number
                    If ask.WantsValue OrElse ask.WantsSeveral Then
                        ask.Number = read.Values(0)
                        ask.Numbers = read.Values
                        Give(StepAnswer.Value)
                        Return True
                    End If
                    If pointWanted AndAlso ask.Base.HasValue Then
                        ' Ainult arv punkti küsides: kaugus eelmisest punktist hiire suunas.
                        Dim along = Pointer - ask.Base.Value
                        If along.Size < 0.000000001 Then
                            owner.Say("Vii hiir sinna poole, kuhu joon peab minema, ja vajuta siis Enter.")
                            Return False
                        End If
                        Return SpotGiven(ask, ask.Base.Value + read.Values(0) * along.Unit())
                    End If
                    owner.Say(If(pointWanted, "Siin on vaja punkti: klõpsa või sisesta X,Y (näiteks 10,20.5).", "See samm ootab klõpsu joonisel, mitte arvu."))
                Case DraftInputKind.Numbers
                    If ask.WantsSeveral Then
                        ask.Number = read.Values(0)
                        ask.Numbers = read.Values
                        Give(StepAnswer.Value)
                        Return True
                    End If
                    owner.Say("Siin on vaja ühte arvu.")
                Case DraftInputKind.Absolute, DraftInputKind.Relative, DraftInputKind.Polar
                    If Not pointWanted Then
                        owner.Say(If(ask.WantsValue OrElse ask.WantsSeveral, "Siin on vaja arvu, mitte punkti.", "See samm ootab klõpsu joonisel, mitte arvu."))
                        Return False
                    End If
                    Dim from = If(ask.Base, New DPoint(0, 0))
                    Dim p = New DPoint(read.Values(0), read.Values(1))
                    If read.Kind = DraftInputKind.Relative Then p = from + p
                    If read.Kind = DraftInputKind.Polar Then p = from + DPoint.Polar(read.Values(1) * Math.PI / 180.0, read.Values(0))
                    Return SpotGiven(ask, p)
                Case Else
                    owner.Say("Ei saanud aru. Arv: 100 või 1250/2 · punkt: 10,20.5 · kaugus ja nurk: 100<45")
            End Select
            Return False
        End Function

        Private Function SpotGiven(ask As CadStep, p As DPoint) As Boolean
            ask.Spot = p
            If Not ask.SnapsOnItem Then
                Give(StepAnswer.Spot)
                Return True
            End If
            ask.Hit = owner.PieceNear(p, 0.01, AddressOf Allowed)
            If Not ask.Hit.Found Then
                owner.Say(If(ask.Refusal, "Siin ei ole elementi, mida see käsk vajab."))
                Return False
            End If
            Give(StepAnswer.Item)
            Return True
        End Function

        ''' <summary>Joonis muutus käsu ajal (tagasivõtmine). True: käsk saab samalt sammult jätkata; False: ta mäletab punkti või elementi, mida
        ''' enam ei pruugi olla, ja peab algama otsast.</summary>
        Public Function StillValid() As Boolean
            If Current Is Nothing Then Return False
            FrameStart = Nothing
            Marked.Clear()
            If Current.Holds OrElse Current.Base.HasValue OrElse (Current.Chosen IsNot Nothing AndAlso Current.Chosen.Count > 0) Then Return False
            Follow(place)
            Return True
        End Function

        ''' <summary>Esc: kõigepealt katkeb pooleli raam või kogutud valik, siis käsk.</summary>
        Public Function StepBack() As Boolean
            If dragged IsNot Nothing AndAlso dragged.Count > 1 Then
                dragged = Nothing
                dropped = True
            ElseIf FrameStart.HasValue Then
                FrameStart = Nothing
            ElseIf Marked.Count > 0 Then
                Marked.Clear()
            Else
                Return False
            End If
            owner.StepShown(Me)
            Return True
        End Function

        Public Overrides Sub OnMouseMove(e As CADability.Substitutes.MouseEventArgs, vw As IView)
            Follow(e.Location)
            If dragged IsNot Nothing Then
                If e.Button <> CADability.Substitutes.MouseButtons.Left Then
                    dragged = Nothing
                ElseIf dragged.Count > 1 OrElse Math.Abs(e.Location.X - pressedAt.X) + Math.Abs(e.Location.Y - pressedAt.Y) > 8 Then
                    If dragged(dragged.Count - 1).DistanceTo(RawPointer) > owner.PixelsToMm(3) Then dragged.Add(RawPointer)
                End If
            End If
            owner.PointerMoved(Me)
        End Sub

        Public Overrides Sub OnMouseDown(e As CADability.Substitutes.MouseEventArgs, vw As IView)
            If e.Button <> CADability.Substitutes.MouseButtons.Left OrElse Current Is Nothing OrElse Not Current.WantsFence OrElse FrameStart.HasValue Then Return
            pressedAt = e.Location
            dropped = False
            dragged = New List(Of DPoint) From {owner.PlaceAt(e.Location)}
        End Sub

        Public Overrides Sub OnMouseUp(e As CADability.Substitutes.MouseEventArgs, vw As IView)
            If e.Button <> CADability.Substitutes.MouseButtons.Left Then Return
            If dragged IsNot Nothing AndAlso dragged.Count > 1 AndAlso Current IsNot Nothing AndAlso Not busy Then
                Follow(e.Location)
                dragged.Add(RawPointer)
                GiveFence(dragged)
                Return
            End If
            dragged = Nothing
            If dropped Then
                dropped = False
                Return
            End If
            ' Topeltklõpsu teine pool ei pane mõõtu kohe joone peale: mõõdu koht ootab eraldi klõpsu.
            Dim again = (Date.UtcNow - clickedWhen).TotalMilliseconds < System.Windows.Forms.SystemInformation.DoubleClickTime AndAlso
                Math.Abs(e.Location.X - clickedAt.X) + Math.Abs(e.Location.Y - clickedAt.Y) < 8
            clickedAt = e.Location
            clickedWhen = Date.UtcNow
            If again AndAlso Current IsNot Nothing AndAlso Current.FreeSpot AndAlso Current.Shape IsNot Nothing Then Return
            Click(e.Location)
        End Sub

        Public Overrides Function OnEscape() As Boolean
            If Not StepBack() Then owner.StopCommand()
            Return True
        End Function
    End Class
End Class
