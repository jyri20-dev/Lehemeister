Imports System.Globalization

Namespace Bending

    ' Painutuse 2D-simulatsioon (ristlõikes): kokkupõrke kontroll ja painutusjärjekorra otsing.
    '
    ' LIHTSUSTAVAD EELDUSED (kõik, mida mudel EI arvesta, on siin kirjas):
    '  1. Arvutus on 2D ristlõikes: detail on kogu laiuses sama profiiliga, tööriist kogu pikkuses sama kontuuriga. Sarvi, väljalõikeid,
    '     tööriista segmentide vahesid, detaili laiust (4100 mm tööpikkus) ja jõudu siin ei kontrollita.
    '  2. Teljestik: nullpunkt paindejoonel matriitsi ülapinnal, +Y üles, +X tagapiirde poole, −X operaatori poole.
    '  3. Õhkpainutus: mõlemad ääred tõusevad sümmeetriliselt (kumbki pool paindenurgast), poolitaja on vertikaalne. Äärte alapind puutub
    '     matriitsi õla ümardust (raadius OpeningRadius, keskpunkt x = ±(V/2 + r·tan((90° − α/2)/2)), y = −r); sellest tuleb painde sügavus.
    '     Templi tipp on painde sisepinna põhjas. Matriitsi nurk α = OpeningAngle, puudumisel 30°. Üle 160° painde korral sügavust enam ei
    '     suurendata (valem läheb lõpmatusse); V põhja puudutamist ei kontrollita (painde tsoon on kontrollist väljas).
    '  4. Painde tsoon kasutab kogu painutuse vältel selle painde lõppraadiust (tegelikult raadius muutub protsessi käigus);
    '     tagasivetrumist arvestab valitud pingi tabelirida või eeldatav ülepainutus. Ristlõige tuleb BendGeometry.BuildProfile-ist
    '     (tehtud painded lõppnurgas, tegemata painded sirged, käesolev paine jooksva nurgaga).
    '  5. Alla-paine tehakse ümberpööratud detailiga (peegeldus), nii et tempel on alati painde sees. Detaili võib hoida kummagi otsaga
    '     tagapiirde poole (Turned). Ümberpööramist ja otste vahetamist loetakse eraldi liigutustena; liigutuse enda (detaili tõstmine,
    '     sisestamine, väljavõtmine) ruumi ei kontrollita — kontrollitakse asendeid painutuse ajal (0° … lõppnurk + ülepainutus, samm ≤ 3°).
    '  6. Kokkupõrge = detaili ristlõike külg lõikab tööriista külge rohkem kui ContactTolerance võrra (puudutus ja ühel joonel lebamine ei
    '     ole kokkupõrge). Lubatud kontakt: käesoleva painde tsooni ei kontrollita üldse; paindega külgnevaid kahte äärt ei kontrollita
    '     matriitsi ja laua vastu (nad toetuvad matriitsi õlgadele); templi tipu ümarduse ümber (raadius + 0,5 mm) lõikumisi ei loeta.
    '  7. Ülemine tala ja laud on ristkülikud (PressBrakeMachine.RamWidth/TableWidth — eeldatavad mõõdud, mitte tehase joonis). Tala alumine
    '     serv = templi ülaserv − 28 mm (saba on kinnituse sees). Kõrgendusega matriits (Height > kontuuri kõrgus) saab matriitsi laiuse
    '     kõrgenduse. Y-käiku (180…545 mm) ei kontrollita: konstandid on PressBrakeMachine-is.
    '  8. Tagapiire: kaugus = detaili tagumise (+X) äärmise punkti kaugus paindejoonest enne painutust (sirgel detailil = pinnalaotuse
    '     kaugus paindejoonest servani; juba painutatud äärega = selle välismõõt). Peab olema GaugeMin…GaugeMax. Tagapiirde sõrmede
    '     kõrgust ja kuju ei modelleerita.
    '  9. Vähim äär: mõlemal pool painet peab matriitsile toetuv sirge osa (välismõõt paindest kuni järgmise tehtud painde või servani)
    '     olema ≥ V / (2·cos(β/2)).
    ' 10. Järjekorra hind: ümberpööramiste + otste vahetuste arv (esimene asend on tasuta); võrdsete seas eelistatakse välimisi paindeid
    '     ja lühemaid ääri varem. Otsing on täpne (Dijkstra üle olekute: tehtud painete hulk × pööratus × ots), kuni MaxBends paindeni.
    Public Enum SimElement
        None
        Punch
        Die
        Ram
        Table
    End Enum

    Public Enum SimFailureKind
        None
        Collision
        FlangeTooShort
        GaugeOutOfRange
    End Enum

    ' Ühe sammu kontroll: paine BendIndex, kui painded DoneMask on juba tehtud.
    Public Class SimStepCheck
        Public Property BendIndex As Integer
        Public Property Turned As Boolean
        Public Property Flipped As Boolean
        Public Property Ok As Boolean
        Public Property Kind As SimFailureKind
        ' Kokkupõrke korral: millega ja mis nurgani jõuti (° sirgest).
        Public Property Element As SimElement
        Public Property Angle As Double
        Public Property GaugeDistance As Double
        Public Property SweepAngle As Double
        Public Property UsesTableSpringBack As Boolean
        ' Eestikeelne põhjus operaatorile; "" kui korras.
        Public Property Text As String = ""
        Public Property CrossWall As Integer = -1
        ' Täpsustus operaatorile: mis põrkab, millega, kus, kuidas detail on pingis (üks rida = üks fakt).
        Public Property Details As New List(Of String)
        ' Esimene kokkupuutepunkt masina teljestikus (NaN = puudub).
        Public Property ContactX As Double = Double.NaN
        Public Property ContactY As Double = Double.NaN
    End Class

    Public Class SimStep
        Public Property BendIndex As Integer
        ' Asend selle painde ajal: Flipped = detail on ümber pööratud (alla-paine); Turned = ääred 0…BendIndex on tagapiirde pool.
        Public Property Flipped As Boolean
        Public Property Turned As Boolean
        ' Kas enne seda sammu tuleb detail ümber pöörata / otsad vahetada (esimesel sammul alati False).
        Public Property FlipNeeded As Boolean
        Public Property TurnNeeded As Boolean
        Public Property GaugeDistance As Double
        Public Property Angle As Double
        Public Property SweepAngle As Double
        Public Property UsesTableSpringBack As Boolean
    End Class

    Public Class SimFailure
        ' True: vähemalt ühe otsaga takistab seda painet ainult oletuslik pingimõõt (tagapiirde ulatus üle GaugeMax või tala/laua laius).
        Public Property Assumed As Boolean
        Public Property BendIndex As Integer
        Public Property Turned As Boolean
        Public Property Kind As SimFailureKind
        Public Property Element As SimElement
        Public Property Angle As Double
        Public Property Text As String = ""
        Public Property CrossWall As Integer = -1
        Public Property Flipped As Boolean
        Public Property GaugeDistance As Double
        Public Property Details As New List(Of String)
        Public Property ContactX As Double = Double.NaN
        Public Property ContactY As Double = Double.NaN

        ' Pealkiri + täpsustuse read; näidatakse simulatsiooni vaates.
        Public ReadOnly Property Report As String
            Get
                Return String.Join(Environment.NewLine, {Text}.Concat(Details.Select(Function(line) "• " & line)))
            End Get
        End Property
    End Class

    ' Karbi ristuv sein simulatsiooni kaadris: kuju masina ristlõike tasandis, ots (−1 / +1 paindejoone otsas) ja kõrgus.
    Public Class SimCrossWall
        Public Property Shape As SimPoint()
        Public Property Side As Integer
        Public Property Height As Double
        Public Property Thickness As Double
        Public Property Name As String = ""
        Public Property Colliding As Boolean
    End Class

    Public Class SimulationResult
        Friend Property PossibleWithAssumptions As Boolean?
        Public Property Feasible As Boolean
        ' Painete järjekord (FlatResult-i painde numbrid); teostamatu korral parim osaline järjekord.
        Public Property Order As Integer() = Array.Empty(Of Integer)()
        Public Property Steps As New List(Of SimStep)
        ' Teostamatu korral: iga tegemata jäänud painde põhjus.
        Public Property Failures As New List(Of SimFailure)
        Public Property Flips As Integer
        Public Property Turns As Integer
        ' Eestikeelne kokkuvõte operaatorile.
        Public Property Message As String = ""
    End Class

    ' Üks kaader joonistamiseks: suletud murdjooned masina teljestikus.
    Public Class SimulationFrame
        Public Property Part As SimPoint()
        ' Ristlõike lõikude painde numbrid (−1 = sirge äär) ja detaili asend: PartOutline voldib nende järgi tegeliku kontuuri.
        Public Property SegmentBend As List(Of Integer)
        Public Property Flipped As Boolean
        Public Property Turned As Boolean
        Public Property CrossWall As SimPoint()
        Public Property Punch As SimPoint()
        Public Property Die As SimPoint()
        Public Property Ram As SimPoint()
        Public Property Table As SimPoint()
        Public Property DieAdapter As SimPoint()
        Public Property BackGauge As SimPoint()
        Public Property GaugeAxis As Double?
        Public Property BendIndex As Integer
        Public Property Angle As Double
        Public Property GaugeDistance As Double
        Public Property Collision As Boolean
        Public Property CollisionElement As SimElement
        Public Property CollisionText As String = ""
        Public Property FailureKind As SimFailureKind
        ' Kokkupuutepunkt (masina teljestikus) ja karbi seinad mõlemas paindejoone otsas.
        Public Property ContactPoint As SimPoint?
        Public Property CrossWalls As New List(Of SimCrossWall)
        Public Property Thickness As Double
        ' Kokkupõrke kaadri täpsustus (SimFailure.Details).
        Public Property Details As New List(Of String)
    End Class

    Partial Public Module BendSimulation
        Public Const OverbendDegrees As Double = 3
        ' Varu templi nurgast (°), kuni milleni ülepainutust simuleeritakse.
        Public Const ToolAngleMargin As Double = 3
        Public Const MaxStepDegrees As Double = 3
        Public Const MaxBends As Integer = 10
        ' Väiksem läbitung kui see (mm) on puudutus, mitte kokkupõrge.
        Public Const ContactTolerance As Double = 0.02
        Private Const MaxPoseHalfAngle As Double = 80

        Private Class Pose
            Public AX As Double()
            Public AY As Double()
            Public BX As Double()
            Public BY As Double()
            Public SegmentBend As List(Of Integer)
            Public SegmentFlange As List(Of Integer)
            Public TipY As Double
        End Class

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.#", CultureInfo.InvariantCulture).Replace("."c, ","c)
        End Function

        ' Kas plaan jäi pooleli AINULT oletuslike pingimõõtude taha: tagapiirde ulatus üle GaugeMax (600 mm on oletus) või kokkupõrge
        ' tala/lauaga (laius 100 mm on oletus). Sellist tulemust ei tohi näidata kindla keeluna, kuni mõõdud on pingilt mõõtmata.
        Public Function RestsOnAssumptions(plan As SimulationResult) As Boolean
            If plan Is Nothing OrElse plan.Feasible OrElse plan.Failures.Count = 0 Then Return False
            Return If(plan.PossibleWithAssumptions, plan.Failures.All(Function(f) f.Assumed))
        End Function

        Private Function OnlyAssumed(check As SimStepCheck, tools As BendToolSet) As Boolean
            If check Is Nothing OrElse check.Ok Then Return False
            If check.Kind = SimFailureKind.GaugeOutOfRange Then Return tools.Machine IsNot Nothing OrElse check.GaugeDistance > PressBrakeMachine.GaugeMax
            ' Templi kontuur ei vasta templi raadiusele (andmeviga): templiga kokkupõrge ei ole kindel keeld.
            Return check.Kind = SimFailureKind.Collision AndAlso (check.Element = SimElement.Ram OrElse check.Element = SimElement.Table OrElse
                (check.Element = SimElement.Punch AndAlso Not tools.PunchContourMatches))
        End Function

        Public Function ElementText(element As SimElement) As String
            Select Case element
                Case SimElement.Punch : Return "templiga"
                Case SimElement.Die : Return "matriitsiga"
                Case SimElement.Ram : Return "ülemise talaga (templi kinnitus)"
                Case SimElement.Table : Return "lauaga (alumine tala)"
                Case Else : Return ""
            End Select
        End Function

        Private Function IsDone(mask As Integer, bend As Integer) As Boolean
            Return ((mask >> bend) And 1) = 1
        End Function

        ' Painde kaare keskpunkti kõrgus: ääre alapind (kaldega h) puutub matriitsi õla ümardust.
        Private Function ShoulderCentreX(width As Double, radius As Double, openingAngle As Double) As Double
            Return width / 2 + radius * Math.Tan((180 - openingAngle) * Math.PI / 720)
        End Function

        Public Function MinimumSupportedFlange(openingWidth As Double, shoulderRadius As Double, openingAngle As Double, bendAngle As Double) As Double
            Dim h = Math.Clamp(bendAngle, 0, 179) * Math.PI / 360
            Dim radius = If(Double.IsFinite(shoulderRadius), Math.Max(0, shoulderRadius), 0)
            Dim angle = If(openingAngle > 0 AndAlso openingAngle < 180, openingAngle, 30)
            ' Kaugus virtuaalsest nurgast õla puutepunktini mööda ääre alapinda.
            Return Math.Max(openingWidth / 2, ShoulderCentreX(openingWidth, radius, angle) - radius * Math.Sin(h)) /
                Math.Max(Math.Cos(h), 0.2)
        End Function

        Private Function ArcCentreY(tools As BendToolSet, outerRadius As Double, halfAngle As Double) As Double
            Dim h = Math.Min(halfAngle, MaxPoseHalfAngle * Math.PI / 180)
            Dim rd = tools.OpeningRadius
            Dim shoulderX = ShoulderCentreX(tools.OpeningWidth, rd, tools.OpeningAngle)
            Return (outerRadius + rd - Math.Sin(h) * shoulderX - rd * Math.Cos(h)) / Math.Cos(h)
        End Function

        ' Detaili asend: painded maskis lõppnurgas, paine bend nurgaga angle (° sirgest), ülejäänud sirged.
        Private Function Place(result As FlatResult, tools As BendToolSet, mask As Integer, bend As Integer, angle As Double, turned As Boolean) As Pose
            Dim n = result.BendCount
            Dim current = New Double(n - 1) {}
            For j = 0 To n - 1
                current(j) = If(j = bend, angle, If(IsDone(mask, j), result.Angles(j), 0))
            Next
            Dim profile = BendGeometry.BuildProfile(result, current)
            Dim count = profile.FaceA.Count
            Dim flipped = Not result.Ups(bend)
            Dim mirror = If(flipped, -1.0, 1.0)
            Dim placed As New Pose With {.AX = New Double(count - 1) {}, .AY = New Double(count - 1) {}, .BX = New Double(count - 1) {}, .BY = New Double(count - 1) {},
                .SegmentBend = profile.SegmentBend, .SegmentFlange = profile.SegmentFlange}
            Dim first = profile.SegmentBend.IndexOf(bend), final = profile.SegmentBend.LastIndexOf(bend)
            ' Alumine (matriitsi poolne) pind: üles-paindel pind A, ümberpööratud detailil pind B.
            Dim lower = If(flipped, profile.FaceB, profile.FaceA)
            Dim headX = lower(first).X - lower(first - 1).X, headY = (lower(first).Y - lower(first - 1).Y) * mirror
            Dim half = angle * Math.PI / 360
            Dim rotation = -half - Math.Atan2(headY, headX)
            Dim c = Math.Cos(rotation), s = Math.Sin(rotation)
            Dim startX = c * lower(first).X - s * lower(first).Y * mirror, startY = s * lower(first).X + c * lower(first).Y * mirror
            Dim endX = c * lower(final + 1).X - s * lower(final + 1).Y * mirror
            Dim ri = Math.Max(result.RadiusAt(bend), 0.05), outer = ri + result.Thickness
            Dim centreY = ArcCentreY(tools, outer, half)
            Dim dx = -(startX + endX) / 2, dy = centreY - outer * Math.Cos(half) - startY
            Dim side = If(turned, -1.0, 1.0)
            For i = 0 To count - 1
                Dim a = profile.FaceA(i), b = profile.FaceB(i)
                placed.AX(i) = (c * a.X - s * a.Y * mirror + dx) * side : placed.AY(i) = s * a.X + c * a.Y * mirror + dy
                placed.BX(i) = (c * b.X - s * b.Y * mirror + dx) * side : placed.BY(i) = s * b.X + c * b.Y * mirror + dy
            Next
            placed.TipY = centreY - ri
            Return placed
        End Function

        ' Lõik (ax,ay)-(bx,by) tööriista lõikude vastu; offsetY liidetakse tööriista Y-le (tempel ja tala liiguvad).
        ' tipRadius > 0: lõikumisi ringis keskpunktiga (0, offsetY + tipRadius − 0,5) ei loeta (templi tipu kontakt).
        Private Function Hits(ax As Double, ay As Double, bx As Double, by As Double, tool As SegmentSet, offsetY As Double, tipRadius As Double) As Boolean
            Dim px = 0.0, py = 0.0
            Return HitsAt(ax, ay, bx, by, tool, offsetY, tipRadius, px, py)
        End Function

        ' Nagu Hits, lisaks lõikepunkt masina teljestikus.
        Private Function HitsAt(ax As Double, ay As Double, bx As Double, by As Double, tool As SegmentSet, offsetY As Double, tipRadius As Double,
                                ByRef hitX As Double, ByRef hitY As Double) As Boolean
            Dim y1 = ay - offsetY, y2 = by - offsetY
            Dim tol = ContactTolerance
            Dim minX = Math.Min(ax, bx), maxX = Math.Max(ax, bx), minY = Math.Min(y1, y2), maxY = Math.Max(y1, y2)
            If maxX < tool.MinX OrElse minX > tool.MaxX OrElse maxY < tool.MinY OrElse minY > tool.MaxY Then Return False
            Dim ux = bx - ax, uy = y2 - y1
            Dim length = Math.Sqrt(ux * ux + uy * uy)
            If length < 0.000000001 Then Return False
            For i = 0 To tool.X1.Length - 1
                Dim cx = tool.X1(i), cy = tool.Y1(i), ex = tool.X2(i), ey = tool.Y2(i)
                If Math.Max(cx, ex) < minX OrElse Math.Min(cx, ex) > maxX OrElse Math.Max(cy, ey) < minY OrElse Math.Min(cy, ey) > maxY Then Continue For
                ' Tööriista lõigu otste kaugus detaili lõigu sirgest.
                Dim d1 = (ux * (cy - y1) - uy * (cx - ax)) / length, d2 = (ux * (ey - y1) - uy * (ex - ax)) / length
                If Not ((d1 > tol AndAlso d2 < -tol) OrElse (d1 < -tol AndAlso d2 > tol)) Then Continue For
                Dim vx = ex - cx, vy = ey - cy
                Dim toolLength = Math.Sqrt(vx * vx + vy * vy)
                If toolLength < 0.000000001 Then Continue For
                Dim d3 = (vx * (y1 - cy) - vy * (ax - cx)) / toolLength, d4 = (vx * (y2 - cy) - vy * (bx - cx)) / toolLength
                If Not ((d3 > tol AndAlso d4 < -tol) OrElse (d3 < -tol AndAlso d4 > tol)) Then Continue For
                Dim f = d1 / (d1 - d2)
                If tipRadius > 0 Then
                    Dim px = cx + vx * f, py = cy + vy * f - (tipRadius - 0.5)
                    If px * px + py * py <= tipRadius * tipRadius Then Continue For
                End If
                hitX = cx + vx * f : hitY = cy + vy * f + offsetY
                Return True
            Next
            Return False
        End Function

        ' Asendi kokkupõrge: esimene element järjekorras tempel, matriits, tala, laud; None, kui vaba.
        Private Function Collide(placed As Pose, tools As BendToolSet, bend As Integer, flangeCount As Integer) As SimElement
            Dim x = 0.0, y = 0.0, flange = -1
            Return CollideAt(placed, tools, bend, flangeCount, x, y, flange)
        End Function

        ' Nagu Collide, lisaks kokkupuutepunkt ja detaili osa, mis tööriista puudutas: äär ≥ 0, painde b kaar = −2 − b, −1 = teadmata.
        Private Function CollideAt(placed As Pose, tools As BendToolSet, bend As Integer, flangeCount As Integer,
                                   ByRef hitX As Double, ByRef hitY As Double, ByRef hitFlange As Integer) As SimElement
            Dim count = placed.AX.Length
            Dim tip = Math.Max(tools.PunchRadius, 0.5) + 0.5
            For pass = 0 To 4
                Dim element = If(pass = 4, SimElement.Table, CType(pass + 1, SimElement))
                Dim tool = If(pass = 0, tools.PunchSegments, If(pass = 1, tools.DieSegments, If(pass = 2, tools.RamSegments, If(pass = 3, tools.TableSegments, tools.AdapterSegments))))
                If tool Is Nothing Then Continue For
                Dim moving = pass = 0 OrElse pass = 2
                Dim offsetY = If(moving, placed.TipY, 0.0)
                Dim tipRadius = If(pass = 0, tip, 0.0)
                ' Otsakatted (ääre 0 ja viimase ääre servad).
                For capIndex = 0 To 1
                    Dim k = If(capIndex = 0, 0, count - 1)
                    Dim flange = If(capIndex = 0, 0, flangeCount - 1)
                    If Not moving AndAlso (flange = bend OrElse flange = bend + 1) Then Continue For
                    If HitsAt(placed.AX(k), placed.AY(k), placed.BX(k), placed.BY(k), tool, offsetY, tipRadius, hitX, hitY) Then
                        hitFlange = flange
                        Return element
                    End If
                Next
                For k = 0 To count - 2
                    If placed.SegmentBend(k) = bend Then Continue For
                    Dim flange = placed.SegmentFlange(k)
                    If Not moving AndAlso (flange = bend OrElse flange = bend + 1) Then Continue For
                    If HitsAt(placed.AX(k), placed.AY(k), placed.AX(k + 1), placed.AY(k + 1), tool, offsetY, tipRadius, hitX, hitY) OrElse
                       HitsAt(placed.BX(k), placed.BY(k), placed.BX(k + 1), placed.BY(k + 1), tool, offsetY, tipRadius, hitX, hitY) Then
                        hitFlange = If(placed.SegmentBend(k) >= 0, -2 - placed.SegmentBend(k), flange)
                        Return element
                    End If
                Next
            Next
            Return SimElement.None
        End Function

        ' Lõppnurk koos ülepainutusega (° sirgest).
        ' Ülepainutus ei lähe teravamaks, kui tempel lubab (MinBendAngle = templi nurk): 85° templiga 90° painet tehes toetub leht templi
        ' küljele juba enne 3° ülepainutust ja see ei ole kokkupõrge. Varu ToolAngleMargin hoiab puutekontakti kontrollist väljas.
        Private Function TableSpringBack(result As FlatResult, bend As Integer) As Double
            If result.SpringBackAngles Is Nothing OrElse bend >= result.SpringBackAngles.Length Then Return Double.NaN
            Return result.SpringBackAngles(bend)
        End Function

        Private Function SweepTarget(result As FlatResult, bend As Integer, tools As BendToolSet) As Double
            Dim correction = TableSpringBack(result, bend)
            Dim target = Math.Max(result.Angles(bend), Math.Min(result.Angles(bend) + If(Double.IsFinite(correction), correction, OverbendDegrees), 178))
            Dim punchAngle = If(tools Is Nothing OrElse tools.Punch Is Nothing, Double.NaN, tools.Punch.MinBendAngle)
            If Not Double.IsNaN(punchAngle) AndAlso punchAngle > 0 Then target = Math.Max(result.Angles(bend), Math.Min(target, 180 - punchAngle - ToolAngleMargin))
            Return target
        End Function

         Private Function DoneMask(result As FlatResult, doneBends As IEnumerable(Of Integer)) As Integer
            Dim mask = 0
            If doneBends Is Nothing Then Return mask
            For Each b In doneBends
                If b < 0 OrElse b >= result.BendCount Then Throw New ArgumentException("Painde number " & b.ToString(CultureInfo.InvariantCulture) & " puudub.")
                mask = mask Or (1 << b)
            Next
            Return mask
        End Function

        Private Sub Validate(result As FlatResult, tools As BendToolSet)
            If result Is Nothing Then Throw New ArgumentNullException(NameOf(result))
            If tools Is Nothing Then Throw New ArgumentNullException(NameOf(tools))
            If result.BendCount > 0 AndAlso (result.Angles Is Nothing OrElse result.Angles.Length < result.BendCount OrElse result.Ups Is Nothing OrElse result.Ups.Length < result.BendCount) Then Throw New ArgumentException("Painete nurgad või suunad puuduvad.")
        End Sub

        ' Ühe sammu kontroll: painded doneBends on tehtud, tehakse paine bendIndex; turned = ääred 0…bendIndex tagapiirde pool.
        ' Järjekord: vähim äär → tagapiire → kokkupõrge (0° … lõppnurk + ülepainutus, samm ≤ MaxStepDegrees).
        Public Function CheckStep(result As FlatResult, tools As BendToolSet, doneBends As IEnumerable(Of Integer), bendIndex As Integer, turned As Boolean) As SimStepCheck
            Validate(result, tools)
            If bendIndex < 0 OrElse bendIndex >= result.BendCount Then Throw New ArgumentException("Painde number " & bendIndex.ToString(CultureInfo.InvariantCulture) & " puudub.")
            Return CheckStepMask(result, tools, DoneMask(result, doneBends) And Not (1 << bendIndex), bendIndex, turned)
        End Function

        Private Function CheckStepMask(result As FlatResult, tools As BendToolSet, mask As Integer, bend As Integer, turned As Boolean,
                                       Optional names As Func(Of Integer, String) = Nothing, Optional bendName As Func(Of Integer, String) = Nothing) As SimStepCheck
            Dim n = result.BendCount
            If names Is Nothing Then names = Function(k) "äär " & (k + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(result.OuterSegments(k)) & " mm)"
            If bendName Is Nothing Then bendName = Function(b) "P" & (b + 1).ToString(CultureInfo.InvariantCulture)
            Dim label = "Paine " & (bend + 1).ToString(CultureInfo.InvariantCulture)
            Dim check As New SimStepCheck With {.BendIndex = bend, .Turned = turned, .Flipped = Not result.Ups(bend), .Angle = result.Angles(bend)}

            ' Vähim äär mõlemal pool: välismõõt paindest kuni järgmise tehtud painde või servani.
            Dim required = MinimumSupportedFlange(tools.OpeningWidth, tools.OpeningRadius, tools.OpeningAngle, result.Angles(bend))
            Dim left = 0.0, right = 0.0
            For j = bend To 0 Step -1
                left += result.OuterSegments(j)
                If j > 0 AndAlso IsDone(mask, j - 1) Then Exit For
            Next
            For j = bend + 1 To n
                right += result.OuterSegments(j)
                If j < n AndAlso IsDone(mask, j) Then Exit For
            Next
            Dim shortest = Math.Min(left, right)
            If shortest < required Then
                check.Kind = SimFailureKind.FlangeTooShort
                check.Text = label & ": äär on liiga lühike — matriitsile toetub " & Fmt(shortest) & " mm, V" & Fmt(tools.OpeningWidth) & " ja " & Fmt(result.Angles(bend)) & "° jaoks on vaja vähemalt " & Fmt(required) & " mm."
                check.Details.Add("Lühem pool: " & If(left <= right, names(bend), names(bend + 1)) & " — matriitsi õlale ei jää toetust, äär kukub V-avasse.")
                check.Details.Add("Lahendus: väiksem V (kitsam matriits) või pikem äär; " & tools.Die.Name.Trim() & " V" & Fmt(tools.OpeningWidth) & " vajab vähemalt " & Fmt(required) & " mm.")
                Return check
            End If

            ' Tagapiire: detaili tagumine äärmine punkt enne painutust.
            Dim flat = Place(result, tools, mask, bend, 0, turned)
            check.GaugeDistance = Math.Max(flat.AX.Max(), flat.BX.Max())
            Dim nativeGauge = tools.Machine IsNot Nothing AndAlso tools.Machine.BackStops.Count > 0
            Dim canReach = If(nativeGauge, tools.Machine.GaugeAt(check.GaugeDistance).HasValue,
                check.GaugeDistance >= PressBrakeMachine.GaugeMin AndAlso check.GaugeDistance <= PressBrakeMachine.GaugeMax)
            If Not canReach Then
                check.Kind = SimFailureKind.GaugeOutOfRange
                check.Text = label & ": tagapiire ei ulatu — kaugus paindejoonest " & Fmt(check.GaugeDistance) & " mm" &
                    If(nativeGauge, ", masinafailis puudub sobiv X-asend.", ", lubatud " & Fmt(PressBrakeMachine.GaugeMin) & "…" & Fmt(PressBrakeMachine.GaugeMax) & " mm.")
                check.Details.AddRange(InsertionLines(n, bend, turned, Not result.Ups(bend), check.GaugeDistance, names))
                check.Details.Add("Lahendus: proovi detaili teist otsa tagapiirde vastu või teist painutusjärjekorda.")
                Return check
            End If

            Dim target = SweepTarget(result, bend, tools)
            check.SweepAngle = target
            check.UsesTableSpringBack = Double.IsFinite(TableSpringBack(result, bend))
            Dim steps = Math.Max(1, CInt(Math.Ceiling(target / MaxStepDegrees)))
            For k = 0 To steps
                Dim angle = target * k / steps
                Dim placed = If(k = 0, flat, Place(result, tools, mask, bend, angle, turned))
                Dim hitX = Double.NaN, hitY = Double.NaN, hitPiece = -1
                Dim element = CollideAt(placed, tools, bend, n + 1, hitX, hitY, hitPiece)
                If element <> SimElement.None Then
                    check.Kind = SimFailureKind.Collision : check.Element = element : check.Angle = angle
                    check.ContactX = hitX : check.ContactY = hitY
                    Dim piece = If(hitPiece >= 0, names(hitPiece), If(hitPiece <= -2, bendName(-2 - hitPiece) & " kaar", "detail"))
                    check.Text = label & ": " & piece & " põrkab " & ElementText(element) & If(angle < 0.01, " juba enne painutust.", " " & Fmt(angle) & "° juures (vaja " & Fmt(result.Angles(bend)) & "°).")
                    If element = SimElement.Punch AndAlso Not tools.PunchContourMatches Then
                        check.Text &= " Templi kontuur andmetes on r" & Fmt(tools.PunchContourRadius) & " tipuga, tempel ise r" & Fmt(tools.PunchRadius) &
                            ": kontuur on vale, templiga kokkupõrget ei saa kontrollida."
                    End If
                    check.Details.Add("Mis põrkab: " & piece & ".")
                    check.Details.Add("Millega: " & ElementLongName(element, tools) & ".")
                    check.Details.Add("Millal: " & If(angle < 0.01, "kohe detaili sisestamisel (0°)", Fmt(angle) & "° juures") & ", sihtnurk " & Fmt(result.Angles(bend)) & "°" &
                        If(target > result.Angles(bend) + 0.01, " (ülepainutusega " & Fmt(target) & "°)", "") & ".")
                    If Double.IsFinite(hitX) Then
                        check.Details.Add("Kus: " & Fmt(Math.Abs(hitX)) & " mm paindejoonest " & If(hitX >= 0, "tagapiirde", "operaatori") & " pool, " &
                            Fmt(hitY) & " mm matriitsi pinnast" & If(element = SimElement.Ram OrElse element = SimElement.Punch, " (" & Fmt(hitY - placed.TipY) & " mm templi tipust)", "") & ".")
                    End If
                    check.Details.AddRange(InsertionLines(n, bend, turned, Not result.Ups(bend), check.GaugeDistance, names))
                    Dim doneList = Enumerable.Range(0, n).Where(Function(j) IsDone(mask, j)).Select(bendName).ToList()
                    check.Details.Add("Enne tehtud: " & If(doneList.Count = 0, "mitte midagi (esimene paine)", String.Join(", ", doneList)) & ".")
                    check.Details.Add("Lahendus: " & Remedy(element, tools, hitY - placed.TipY))
                    Return check
                End If
            Next
            check.Ok = True
            Return check
        End Function

        Public Function ElementLongName(element As SimElement, tools As BendToolSet) As String
            Select Case element
                Case SimElement.Punch
                    Return "tempel " & tools.Punch.Name.Trim() & " (kõrgus " & Fmt(PunchHeight(tools)) & " mm)"
                Case SimElement.Die
                    Return "matriits " & tools.Die.Name.Trim() & " (V" & Fmt(tools.OpeningWidth) & ")"
                Case SimElement.Ram
                    Return "ülemine tala / templi kinnitus (tempel " & tools.Punch.Name.Trim() & " ulatub tipust " & Fmt(PunchHeight(tools)) & " mm kõrgusele)"
                Case SimElement.Table
                    Return "laud / alumine tala (matriitsi all)"
                Case Else
                    Return ElementText(element)
            End Select
        End Function

        Private Function PunchHeight(tools As BendToolSet) As Double
            Return Math.Max(tools.Punch.MaxY, If(Double.IsFinite(tools.Punch.Height), tools.Punch.Height, 0))
        End Function

        Private Function Remedy(element As SimElement, tools As BendToolSet, heightAboveTip As Double) As String
            Select Case element
                Case SimElement.Punch
                    Return "kitsam või luigekaela tempel, teine painutusjärjekord või detaili teine ots tagapiirde vastu."
                Case SimElement.Die
                    Return "kitsam matriits (väiksem V) või kõrgem matriits, et äär mahuks matriitsi kõrvale."
                Case SimElement.Ram
                    Return "kõrgem tempel" & If(Double.IsFinite(heightAboveTip) AndAlso heightAboveTip > 0, " (kõrgus üle " & Fmt(Math.Ceiling(heightAboveTip + 1)) & " mm)", "") &
                        " või teine painutusjärjekord."
                Case SimElement.Table
                    Return "kõrgem matriits või matriitsi adapter, et äär mahuks laua kohale."
                Case Else
                    Return "teine painutusjärjekord."
            End Select
        End Function

        ' Plaani sammu kirjeldus operaatorile: kuidas detail on pingis.
        Public Function StepLines(result As FlatResult, stepInfo As SimStep) As List(Of String)
            Return InsertionLines(result.BendCount, stepInfo.BendIndex, stepInfo.Turned, stepInfo.Flipped, stepInfo.GaugeDistance,
                Function(k) "äär " & (k + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(result.OuterSegments(k)) & " mm)")
        End Function

        ' Kuidas detail on pingis: kumb pool on tagapiirde vastu, kas detail on ümber pööratud, tagapiirde kaugus.
        Friend Function InsertionLines(bendCount As Integer, bend As Integer, turned As Boolean, flipped As Boolean, gauge As Double,
                                       names As Func(Of Integer, String)) As List(Of String)
            Dim operatorSide = If(turned, Enumerable.Range(bend + 1, bendCount - bend), Enumerable.Range(0, bend + 1)).ToList()
            Dim gaugeSide = If(turned, Enumerable.Range(0, bend + 1), Enumerable.Range(bend + 1, bendCount - bend)).ToList()
            Dim describe = Function(items As List(Of Integer)) If(items.Count <= 3, String.Join(", ", items.Select(names)),
                names(items(0)) & " … " & names(items(items.Count - 1)))
            Return New List(Of String) From {
                "Sisestus: tagapiirde vastu " & describe(gaugeSide) & "; operaatori poole " & describe(operatorSide) & ".",
                "Asend: " & If(flipped, "detail ümber pööratud (paine alla, tempel painde sees)", "detail tavaasendis (paine üles)") &
                    ", tagapiire " & Fmt(gauge) & " mm paindejoonest."}
        End Function

        ' Parim kokkupõrgeteta järjekord: vähim ümberpööramiste + otste vahetuste arv, siis välimised painded ja lühemad ääred enne.
        Public Function FindOrder(result As FlatResult, tools As BendToolSet) As SimulationResult
            Return Search(result, tools, Nothing)
        End Function

        ' Etteantud järjekorra kontroll (otsad valitakse vähima vahetuste arvuga). Teostamatu korral: Order = läbitav algus,
        ' Failures(0) = esimene ebaõnnestunud paine (paine, nurk, element).
        Public Function CheckOrder(result As FlatResult, tools As BendToolSet, order As IList(Of Integer)) As SimulationResult
            Validate(result, tools)
            CheckPermutation(result, order)
            Return Search(result, tools, order)
        End Function

        Private Sub CheckPermutation(result As FlatResult, order As IList(Of Integer))
            If order Is Nothing OrElse order.Count <> result.BendCount OrElse order.Distinct().Count() <> order.Count OrElse order.Any(Function(b) b < 0 OrElse b >= result.BendCount) Then
                Throw New ArgumentException("Järjekord peab sisaldama iga painet täpselt ühe korra.")
            End If
        End Sub

        Private Function PopCount(mask As Integer) As Integer
            Dim count = 0
            While mask <> 0
                count += mask And 1
                mask >>= 1
            End While
            Return count
        End Function

        Private Function Search(result As FlatResult, tools As BendToolSet, fixedOrder As IList(Of Integer)) As SimulationResult
            Validate(result, tools)
            Dim n = result.BendCount
            Dim outcome As New SimulationResult
            If n = 0 Then
                outcome.Feasible = True : outcome.Message = "Painutusi ei ole."
                Return outcome
            End If
            If n > MaxBends Then
                outcome.Message = "Järjekorra otsing toetab kuni " & MaxBends.ToString(CultureInfo.InvariantCulture) & " painet (detailil on " & n.ToString(CultureInfo.InvariantCulture) & ")."
                Return outcome
            End If

            ' Eelistus: välimised painded (sügavus servast) ja lühema äärega painded enne.
            Dim byPreference = Enumerable.Range(0, n).OrderBy(Function(j) Math.Min(j, n - 1 - j)).ThenBy(Function(j) Math.Min(result.OuterSegments(j), result.OuterSegments(j + 1))).ThenBy(Function(j) j).ToList()
            Dim rank = New Integer(n - 1) {}
            For position = 0 To n - 1
                rank(byPreference(position)) = position
            Next
            Dim full = (1 << n) - 1
            Const MoveCost As Long = 100000

            Dim cache As New Dictionary(Of Integer, SimStepCheck)
            Dim evaluate = Function(mask As Integer, bend As Integer, turned As Boolean) As SimStepCheck
                               Dim key = (mask * n + bend) * 2 + If(turned, 1, 0)
                               Dim found As SimStepCheck = Nothing
                               If Not cache.TryGetValue(key, found) Then
                                   found = CheckStepMask(result, tools, mask, bend, turned)
                                   cache(key) = found
                               End If
                               Return found
                           End Function
            ' Eelistuse hind: mitu eelistatumat painet jääb selle sammuga vahele.
            Dim skipped = Function(mask As Integer, bend As Integer) As Long
                              Dim count = 0L
                              For j = 0 To n - 1
                                  If j <> bend AndAlso Not IsDone(mask, j) AndAlso rank(j) < rank(bend) Then count += 1
                              Next
                              Return count
                          End Function

            ' Olek = (tehtud painete mask, viimase sammu ots); pööratus tuleneb viimasest paindest, seepärast on viimane paine oleku osas.
            ' Oleku number: (mask·n + viimane paine)·2 + ots. Laisk Dijkstra: sammu kontrollitakse alles siis, kui ta on järjekorras odavaim.
            Dim stateCount = (full + 1) * n * 2
            Dim settled = New Boolean(stateCount - 1) {}
            Dim previous = New Integer(stateCount - 1) {}
            Dim cost = New Long(stateCount - 1) {}
            Dim settledOrder As New List(Of Integer)
            Dim queue As New PriorityQueue(Of (Origin As Integer, Bend As Integer, Turned As Boolean, Cost As Long), (Cost As Long, Sequence As Long))
            Dim sequence = 0L
            Dim push = Sub(fromState As Integer, mask As Integer, lastBend As Integer, lastTurned As Boolean, baseCost As Long)
                           For Each candidate In byPreference
                               If IsDone(mask, candidate) Then Continue For
                               If fixedOrder IsNot Nothing AndAlso candidate <> fixedOrder(PopCount(mask)) Then Continue For
                               For choice = 0 To 1
                                   ' Esimesena sama ots mis eelmisel sammul (algul: tagapiirde pool kõrgema numbriga ääred).
                                   Dim turned = If(choice = 0, lastTurned, Not lastTurned)
                                   Dim moves = 0L
                                   If fromState >= 0 Then
                                       If result.Ups(candidate) <> result.Ups(lastBend) Then moves += 1
                                       If turned <> lastTurned Then moves += 1
                                   End If
                                   Dim total = baseCost + moves * MoveCost + skipped(mask, candidate)
                                   sequence += 1
                                   queue.Enqueue((fromState, candidate, turned, total), (total, sequence))
                               Next
                           Next
                       End Sub
            push(-1, 0, 0, False, 0)
            Dim goal = -1
            While queue.Count > 0
                Dim edge = queue.Dequeue()
                Dim fromMask = If(edge.Origin < 0, 0, edge.Origin \ 2 \ n)
                Dim mask = fromMask Or (1 << edge.Bend)
                Dim state = (mask * n + edge.Bend) * 2 + If(edge.Turned, 1, 0)
                If settled(state) Then Continue While
                If Not evaluate(fromMask, edge.Bend, edge.Turned).Ok Then Continue While
                settled(state) = True : previous(state) = edge.Origin : cost(state) = edge.Cost
                settledOrder.Add(state)
                If mask = full Then
                    goal = state
                    Exit While
                End If
                push(state, mask, edge.Bend, edge.Turned, edge.Cost)
            End While

            ' Teostamatu: kõige kaugemale jõudnud olek (enim paindeid, siis väikseim hind, siis varem leitud).
            Dim best = goal
            If best < 0 Then
                Dim bestCount = 0
                For Each state In settledOrder
                    Dim count = PopCount(state \ 2 \ n)
                    If count > bestCount OrElse (count = bestCount AndAlso best >= 0 AndAlso cost(state) < cost(best)) Then
                        best = state : bestCount = count
                    End If
                Next
            End If

            Dim chain As New List(Of Integer)
            Dim walk = best
            While walk >= 0
                chain.Add(walk)
                walk = previous(walk)
            End While
            chain.Reverse()
            Dim madeMask = 0
            For Each state In chain
                Dim bend = (state \ 2) Mod n, turned = (state And 1) = 1
                Dim check = evaluate(madeMask, bend, turned)
                Dim stepInfo As New SimStep With {.BendIndex = bend, .Flipped = Not result.Ups(bend), .Turned = turned, .GaugeDistance = check.GaugeDistance, .Angle = result.Angles(bend),
                    .SweepAngle = check.SweepAngle, .UsesTableSpringBack = check.UsesTableSpringBack}
                If outcome.Steps.Count > 0 Then
                    Dim last = outcome.Steps(outcome.Steps.Count - 1)
                    stepInfo.FlipNeeded = last.Flipped <> stepInfo.Flipped
                    stepInfo.TurnNeeded = last.Turned <> stepInfo.Turned
                    If stepInfo.FlipNeeded Then outcome.Flips += 1
                    If stepInfo.TurnNeeded Then outcome.Turns += 1
                End If
                outcome.Steps.Add(stepInfo)
                madeMask = madeMask Or (1 << bend)
            Next
            outcome.Order = outcome.Steps.Select(Function(s) s.BendIndex).ToArray()
            Dim orderText = String.Join(" → ", outcome.Order.Select(Function(b) (b + 1).ToString(CultureInfo.InvariantCulture)))
            If goal >= 0 Then
                outcome.Feasible = True
                outcome.Message = "Painutusjärjekord: " & orderText & " (ümberpööramisi " & outcome.Flips.ToString(CultureInfo.InvariantCulture) & ", otste vahetusi " & outcome.Turns.ToString(CultureInfo.InvariantCulture) & ")."
                Return outcome
            End If

            ' Põhjused: iga tegemata painde kohta (etteantud järjekorras ainult järgmine), eelistades sama otsa.
            Dim lastTurn = outcome.Steps.Count > 0 AndAlso outcome.Steps(outcome.Steps.Count - 1).Turned
            Dim remaining = If(fixedOrder Is Nothing, Enumerable.Range(0, n).Where(Function(j) Not IsDone(madeMask, j)).ToList(), New List(Of Integer) From {fixedOrder(outcome.Steps.Count)})
            For Each bend In remaining
                Dim same = evaluate(madeMask, bend, lastTurn), other = evaluate(madeMask, bend, Not lastTurn)
                ' Samm võib üksi olla tehtav, kuid viia ummikusse: siis näidatakse seda eraldi.
                Dim failure As New SimFailure With {.BendIndex = bend}
                If same.Ok OrElse other.Ok Then
                    failure.Kind = SimFailureKind.None
                    failure.Turned = If(same.Ok, same.Turned, other.Turned)
                    failure.Text = "Paine " & (bend + 1).ToString(CultureInfo.InvariantCulture) & ": selle sammu saab teha, kuid pärast seda ei saa ülejäänud paindeid enam teha."
                Else
                    ' Kui mõlemat pidi on kokkupõrge, näidatakse seda otsa, millega jõutakse kaugemale.
                    Dim shown = same, hidden = other
                    If same.Kind = SimFailureKind.Collision AndAlso other.Kind = SimFailureKind.Collision AndAlso other.Angle > same.Angle Then
                        shown = other : hidden = same
                    End If
                    failure.Kind = shown.Kind
                    failure.Element = shown.Element
                    failure.Angle = shown.Angle
                    failure.Turned = shown.Turned
                    failure.Flipped = shown.Flipped
                    failure.GaugeDistance = shown.GaugeDistance
                    failure.ContactX = shown.ContactX : failure.ContactY = shown.ContactY
                    failure.Text = shown.Text
                    failure.Details.AddRange(shown.Details)
                    If hidden.Kind <> shown.Kind OrElse hidden.Element <> shown.Element Then failure.Text &= " Teise otsaga ees: " & hidden.Text
                    failure.Details.Add("Teise otsaga tagapiirde vastu: " & If(hidden.Text = shown.Text,
                        "sama takistus.", hidden.Text))
                    failure.Assumed = OnlyAssumed(same, tools) OrElse OnlyAssumed(other, tools)
                End If
                outcome.Failures.Add(failure)
            Next
            ' Ainult kaugeima leitud alguse takistused ei ütle, kas mõni teine järjekord sõltub oletusest.
            ' Kontrolli kogu ruumi uuesti, lubades ainult oletuslikud takistused. Kasuta varem arvutatud samme.
            Dim reachable(full) As Boolean
            reachable(0) = True
            For mask = 0 To full - 1
                If Not reachable(mask) Then Continue For
                Dim candidates = If(fixedOrder Is Nothing, byPreference, New List(Of Integer) From {fixedOrder(PopCount(mask))})
                For Each bend In candidates
                    If IsDone(mask, bend) Then Continue For
                    Dim nextMask = mask Or (1 << bend)
                    If reachable(nextMask) Then Continue For
                    For Each turned In {False, True}
                        Dim stepCheck = evaluate(mask, bend, turned)
                        If Not stepCheck.Ok AndAlso Not OnlyAssumed(stepCheck, tools) Then Continue For
                        reachable(nextMask) = True
                        Exit For
                    Next
                Next
                If reachable(full) Then Exit For
            Next
            outcome.PossibleWithAssumptions = reachable(full)
            outcome.Message = If(outcome.Order.Length = 0, "Nende tööriistadega ei saa ühtegi painet teha.", "Kokkupõrgeteta järjekorda ei leitud. Kaugeim leitud algus: " & orderText & ".") &
                " " & String.Join(" ", outcome.Failures.Select(Function(f) f.Text))
            Return outcome
        End Function

        ' Kaader joonistamiseks: järjekorra samm stepIndex (0-põhine), fraction 0…1 = käesoleva painde nurk 0 … lõppnurk (ilma ülepainutuseta).
        ' turned = ääred 0…paine on tagapiirde pool (SimStep.Turned). stepIndex ≥ sammude arv → viimane samm lõppnurgas.
        Public Function Frame(result As FlatResult, tools As BendToolSet, order As IList(Of Integer), stepIndex As Integer, fraction As Double, Optional turned As Boolean = False) As SimulationFrame
            Validate(result, tools)
            CheckPermutation(result, order)
            If order.Count = 0 Then Throw New ArgumentException("Detailil ei ole paindeid.")
            If stepIndex >= order.Count Then
                stepIndex = order.Count - 1 : fraction = 1
            End If
            stepIndex = Math.Max(stepIndex, 0)
            fraction = If(Double.IsNaN(fraction), 0, Math.Min(Math.Max(fraction, 0), 1))
            Dim mask = 0
            For k = 0 To stepIndex - 1
                mask = mask Or (1 << order(k))
            Next
            Dim bend = order(stepIndex)
            Return MakeFrame(result, tools, mask, bend, result.Angles(bend) * fraction, turned)
        End Function

        ' Takistuse kaader näitab sama otsa ja nurka (ka ülepainutusel), kus kontroll takistuse leidis.
        Public Function FrameAtFailure(result As FlatResult, tools As BendToolSet, plan As SimulationResult, failure As SimFailure,
                                       Optional fraction As Double = 1) As SimulationFrame
            Validate(result, tools)
            If plan Is Nothing Then Throw New ArgumentNullException(NameOf(plan))
            If failure Is Nothing Then Throw New ArgumentNullException(NameOf(failure))
            If failure.BendIndex < 0 OrElse failure.BendIndex >= result.BendCount Then Throw New ArgumentOutOfRangeException(NameOf(failure))
            Dim progress = If(Double.IsNaN(fraction), 1, Math.Clamp(fraction, 0, 1))
            Dim angle = If(failure.Kind = SimFailureKind.Collision, failure.Angle * progress, 0)
            Dim frame = MakeFrame(result, tools, DoneMask(result, plan.Order), failure.BendIndex, angle, failure.Turned)
            frame.FailureKind = failure.Kind
            frame.CollisionText = failure.Text
            frame.Details.AddRange(failure.Details)
            Return frame
        End Function

        Private Function MakeFrame(result As FlatResult, tools As BendToolSet, mask As Integer, bend As Integer, angle As Double, turned As Boolean) As SimulationFrame
            Dim placed = Place(result, tools, mask, bend, angle, turned)
            Dim count = placed.AX.Length
            Dim part = New SimPoint(2 * count) {}
            For i = 0 To count - 1
                part(i) = New SimPoint(placed.AX(i), placed.AY(i))
                part(2 * count - 1 - i) = New SimPoint(placed.BX(i), placed.BY(i))
            Next
            part(2 * count) = part(0)
            Dim flat = If(angle < 0.0001, placed, Place(result, tools, mask, bend, 0, turned))
            Dim view As New SimulationFrame With {
                .Part = part, .Die = tools.Die.Points, .Table = tools.Table, .DieAdapter = tools.DieAdapter,
                .Punch = tools.Punch.Points.Select(Function(p) New SimPoint(p.X, p.Y + placed.TipY)).ToArray(),
                .Ram = tools.Ram.Select(Function(p) New SimPoint(p.X, p.Y + placed.TipY)).ToArray(),
                .BendIndex = bend, .Angle = angle, .GaugeDistance = Math.Max(flat.AX.Max(), flat.BX.Max()),
                .SegmentBend = placed.SegmentBend, .Flipped = Not result.Ups(bend), .Turned = turned}
            If tools.Machine IsNot Nothing Then
                Dim finger = tools.Machine.GaugeAt(view.GaugeDistance)
                If finger.HasValue Then
                    Dim position = finger.Value
                    view.GaugeAxis = position.X
                    view.BackGauge = position.StopModel.Contour.Select(Function(p) New SimPoint(p.X + position.X, p.Y - position.ContactY)).ToArray()
                End If
            End If
            view.Thickness = result.Thickness
            Dim hitX = Double.NaN, hitY = Double.NaN, hitPiece = -1
            Dim element = CollideAt(placed, tools, bend, result.BendCount + 1, hitX, hitY, hitPiece)
            If element <> SimElement.None Then
                view.Collision = True : view.CollisionElement = element
                If Double.IsFinite(hitX) Then view.ContactPoint = New SimPoint(hitX, hitY)
                view.CollisionText = "Paine " & (bend + 1).ToString(CultureInfo.InvariantCulture) & ": detail põrkab " & ElementText(element) & " " & Fmt(angle) & "° juures."
            End If
            Return view
        End Function

        ' Kaader leitud plaani järgi (ots võetakse plaani sammust).
        Public Function Frame(result As FlatResult, tools As BendToolSet, plan As SimulationResult, stepIndex As Integer, fraction As Double) As SimulationFrame
            If plan Is Nothing OrElse plan.Steps.Count = 0 Then Throw New ArgumentException("Plaanis ei ole samme.")
            Validate(result, tools)
            Dim index = Math.Clamp(stepIndex, 0, plan.Steps.Count - 1)
            Dim stepInfo = plan.Steps(index)
            Dim progress = If(stepIndex >= plan.Steps.Count, 1, If(Double.IsNaN(fraction), 0, Math.Clamp(fraction, 0, 1)))
            Return MakeFrame(result, tools, DoneMask(result, plan.Order.Take(index)), stepInfo.BendIndex, result.Angles(stepInfo.BendIndex) * progress, stepInfo.Turned)
        End Function
    End Module
End Namespace
