Imports System.Globalization
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

''' <summary>
''' 1.21.0 (kasutaja 23.12.2026: puhastamata DWG ja käsitsi puhastatud DXF õppimiseks): Tekla Structuresi detailijoonis.
''' Mudeliruumis on ainult plokid, mille nimi ütleb objekti liigi ja vaate: „Part-… - 1177“, „Bolt-… - 1177“,
''' „StraightDimension-… - 1177“, „Mark-…“, „SectionMark-…“ jne. Käsitsi puhastatud tulemus on ühe (suurima) vaate
''' lõikekontuur lihtsate joonte, kaarte ja ringidena:
''' – mõõdud, märked, lõikemärgid ja teised vaated on väljas;
''' – detaili plokist jäävad pidevjooned, peitjooned (muu joonetüüp) on väljas;
''' – poldi plokist jääb ava (ring või hulknurk), ava teljerist on väljas;
''' – ümar nurk on Teklas „lühike lõik + kaar + lühike lõik“: lõigud liidetakse kaareks (täiskaar nurgast nurgani);
''' – servast servani sisejoon (nt faasi serv) ei ole lõikekontuur ja on väljas.
''' Prepare muudab dokumenti (põhivaate plokid lahti) enne puhastaja loendust ja tagastab eemaldatavad objektid.
''' </summary>
Friend NotInheritable Class TeklaSheet
    Private Sub New()
    End Sub

    Private Shared ReadOnly NamePattern As New Regex("^(?<kind>[A-Za-z_]+)-\d+-\d+(?: - (?<view>\d+))?$", RegexOptions.CultureInvariant)
    Private Const Join As Double = 0.02

    Private NotInheritable Class Piece
        Public Entity As EntityObject
        Public Bolt As Boolean
        Public Hidden As Boolean
    End Class

    Private Shared Function Fmt(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    Private Shared Function KindOf(insert As Insert, ByRef view As String) As String
        view = ""
        Dim name = If(insert.Block?.Name, "")
        Dim match = NamePattern.Match(name)
        If Not match.Success Then Return Nothing
        view = match.Groups("view").Value
        Return match.Groups("kind").Value
    End Function

    ''' <summary>Nothing = ei ole Tekla detailijoonis (dokumenti ei muudetud). Muidu eemaldatavad objektid; märkus lisatakse notes-i.</summary>
    Friend Shared Function Prepare(document As DxfDocument, notes As List(Of String)) As HashSet(Of EntityObject)
        Dim all = document.Entities.All.ToList()
        Dim inserts = all.OfType(Of Insert)().ToList()
        If inserts.Count = 0 Then Return Nothing
        Dim tagged As New List(Of (Insert As Insert, Kind As String, View As String))
        For Each insert In inserts
            Dim view As String = Nothing
            Dim kind = KindOf(insert, view)
            If kind IsNot Nothing Then tagged.Add((insert, kind, view))
        Next
        ' Tekla joonis: vähemalt üks detaili plokk vaatega ja valdav osa mudeliruumist on Tekla nimega plokid.
        If Not tagged.Any(Function(t) t.Kind = "Part" AndAlso t.View <> "") OrElse tagged.Count < 0.8 * all.Count Then Return Nothing

        ' Põhivaade: vaade, mille detaili plokkide ümbris on suurim.
        Dim bestView As String = Nothing
        Dim bestArea = -1.0, bestWidth = 0.0, bestHeight = 0.0
        For Each group In tagged.Where(Function(t) t.Kind = "Part" AndAlso t.View <> "").GroupBy(Function(t) t.View)
            Dim minX = Double.MaxValue, minY = Double.MaxValue, maxX = Double.MinValue, maxY = Double.MinValue
            For Each item In group
                For Each piece In Flatten(item.Insert, 0)
                    Extend(piece, minX, minY, maxX, maxY)
                Next
            Next
            If minX > maxX Then Continue For
            Dim area = (maxX - minX) * (maxY - minY)
            If area > bestArea * 1.0001 Then
                bestArea = area : bestView = group.Key : bestWidth = maxX - minX : bestHeight = maxY - minY
            End If
        Next
        If bestView Is Nothing Then Return Nothing

        Dim remove As New HashSet(Of EntityObject)
        Dim otherViews = tagged.Where(Function(t) t.View <> "" AndAlso t.View <> bestView AndAlso (t.Kind = "Part" OrElse t.Kind = "Bolt")).Select(Function(t) t.View).Distinct().Count()
        Dim annotations = 0
        Dim pieces As New List(Of Piece)
        Dim skipped = 0
        Dim continuous = document.Linetypes.FirstOrDefault(Function(l) l.Name.Equals("Continuous", StringComparison.OrdinalIgnoreCase))
        For Each item In tagged
            Dim main = item.View = bestView AndAlso (item.Kind = "Part" OrElse item.Kind = "Bolt")
            If Not main Then
                remove.Add(item.Insert)
                If item.Kind <> "Part" AndAlso item.Kind <> "Bolt" Then annotations += 1
                Continue For
            End If
            Dim exploded = Flatten(item.Insert, 0)
            If Not document.Entities.Remove(item.Insert) Then
                ' Plokki ei saanud lahti võtta (seotud objekt): jääb nii, nagu on.
                Continue For
            End If
            For Each entity In exploded
                If Not (TypeOf entity Is Line OrElse TypeOf entity Is Arc OrElse TypeOf entity Is Circle) Then
                    skipped += 1
                    Continue For
                End If
                Dim hidden = IsHidden(entity, item.Insert)
                Dim arc = TryCast(entity, Arc)
                If arc IsNot Nothing AndAlso arc.Normal.Z < 0 Then
                    ' Peegeldatud kaar (normaal −Z) tavaliseks: sama kaar maailma teljestikus.
                    entity = New Arc(New Vector3(arc.Center.X, arc.Center.Y, 0), arc.Radius, 180 - arc.EndAngle, 180 - arc.StartAngle)
                End If
                entity.Layer = item.Insert.Layer
                If Not hidden Then
                    If continuous IsNot Nothing Then entity.Linetype = continuous
                    entity.Color = AciColor.ByLayer
                    entity.Lineweight = Lineweight.ByLayer
                End If
                document.Entities.Add(entity)
                pieces.Add(New Piece With {.Entity = entity, .Bolt = item.Kind = "Bolt", .Hidden = hidden})
            Next
        Next

        Dim hiddenCount = 0, crosses = 0, chords = 0, dividers = 0, zeroLength = 0
        For Each piece In pieces.Where(Function(p) p.Hidden)
            remove.Add(piece.Entity)
            hiddenCount += 1
        Next
        ' Nullpikkusega joon (Tekla paneb selle pikiava kaare tippu) ei ole kontuur ja segaks ahelate leidmist.
        For Each piece In pieces.Where(Function(p) Not p.Hidden AndAlso TypeOf p.Entity Is Line)
            Dim line = DirectCast(piece.Entity, Line)
            If Math.Abs(line.EndPoint.X - line.StartPoint.X) < 0.0005 AndAlso Math.Abs(line.EndPoint.Y - line.StartPoint.Y) < 0.0005 Then
                remove.Add(line)
                zeroLength += 1
            End If
        Next
        ' Poldi ava: ring või suletud hulknurk jääb, lahtised jooned (teljerist) välja.
        Dim boltLines = pieces.Where(Function(p) p.Bolt AndAlso Not p.Hidden AndAlso TypeOf p.Entity Is Line AndAlso Not remove.Contains(p.Entity)).Select(Function(p) DirectCast(p.Entity, Line)).ToList()
        For Each line In OpenLines(boltLines)
            remove.Add(line)
            crosses += 1
        Next
        For Each piece In pieces.Where(Function(p) p.Bolt AndAlso Not p.Hidden AndAlso TypeOf p.Entity Is Arc)
            remove.Add(piece.Entity)
            crosses += 1
        Next

        ' Detail: ümarnurga lühikesed lõigud kaare osaks, siis servast servani sisejooned välja.
        Dim partLines = pieces.Where(Function(p) Not p.Bolt AndAlso Not p.Hidden AndAlso TypeOf p.Entity Is Line AndAlso Not remove.Contains(p.Entity)).Select(Function(p) DirectCast(p.Entity, Line)).ToList()
        Dim partArcs = pieces.Where(Function(p) Not p.Bolt AndAlso Not p.Hidden AndAlso TypeOf p.Entity Is Arc).Select(Function(p) DirectCast(p.Entity, Arc)).ToList()
        ' Sama joon või kaar kaks korda (Tekla joonistab esi- ja tagaserva kohakuti): teine välja enne nurkade liitmist.
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        For Each line In partLines.ToList()
            If Not seen.Add(LineKey(line)) Then
                remove.Add(line)
                partLines.Remove(line)
            End If
        Next
        For Each arc In partArcs.ToList()
            If Not seen.Add(String.Format(CultureInfo.InvariantCulture, "A{0:0.00};{1:0.00};{2:0.00};{3:0.0};{4:0.0}", arc.Center.X, arc.Center.Y, arc.Radius, Turn(arc.StartAngle), Turn(arc.EndAngle))) Then
                remove.Add(arc)
                partArcs.Remove(arc)
            End If
        Next
        For Each arc In partArcs
            Dim absorbed = True
            While absorbed
                absorbed = False
                For Each line In partLines
                    If remove.Contains(line) Then Continue For
                    If TryAbsorb(arc, line) Then
                        remove.Add(line)
                        chords += 1
                        absorbed = True
                        Exit For
                    End If
                Next
            End While
        Next
        Dim keptLines = partLines.Where(Function(l) Not remove.Contains(l)).ToList()
        For Each line In keptLines.ToList()
            If EndIsTee(line, line.StartPoint, keptLines, partArcs) AndAlso EndIsTee(line, line.EndPoint, keptLines, partArcs) Then
                remove.Add(line)
                keptLines.Remove(line)
                dividers += 1
            End If
        Next

        Dim keptCount = pieces.Where(Function(p) Not remove.Contains(p.Entity)).Count()
        Dim lineCount = pieces.Where(Function(p) Not remove.Contains(p.Entity) AndAlso TypeOf p.Entity Is Line).Count()
        Dim arcCount = pieces.Where(Function(p) Not remove.Contains(p.Entity) AndAlso TypeOf p.Entity Is Arc).Count()
        Dim circleCount = keptCount - lineCount - arcCount
        Dim text = "Tekla detailijoonis: alles jäi põhivaate lõikekontuur " & Fmt(bestWidth) & " × " & Fmt(bestHeight) & " mm (" &
            lineCount.ToString(CultureInfo.InvariantCulture) & " joont, " & arcCount.ToString(CultureInfo.InvariantCulture) & " kaart, " &
            circleCount.ToString(CultureInfo.InvariantCulture) & " ringi). Eemaldati: mõõdud ja märked (" & annotations.ToString(CultureInfo.InvariantCulture) & " plokki)"
        If otherViews > 0 Then text &= ", teised vaated (" & otherViews.ToString(CultureInfo.InvariantCulture) & ")"
        If hiddenCount > 0 Then text &= ", peitjooned (" & hiddenCount.ToString(CultureInfo.InvariantCulture) & ")"
        If crosses > 0 Then text &= ", avade teljeristid (" & crosses.ToString(CultureInfo.InvariantCulture) & " joont)"
        text &= "."
        If chords > 0 Then text &= " Ümarnurkade lühikesed lõigud liideti kaarteks (" & chords.ToString(CultureInfo.InvariantCulture) & ")."
        If zeroLength > 0 Then text &= " Nullpikkusega jooni eemaldati " & zeroLength.ToString(CultureInfo.InvariantCulture) & "."
        notes.Add(text)
        If dividers > 0 Then
            notes.Add("Tekla detailijoonis: eemaldati " & dividers.ToString(CultureInfo.InvariantCulture) &
                      " sisejoont, mis lähevad servast servani ega ole lõikekontuur (nt faasi serv). Kui see oli paindejoon, vaata algset joonist.")
        End If
        If skipped > 0 Then notes.Add("Tekla detailijoonis: põhivaate plokkides oli " & skipped.ToString(CultureInfo.InvariantCulture) & " muud objekti (mitte joon, kaar ega ring): jäeti välja. KONTROLLI eelvaadet.")
        Dim open = OpenEnds(keptLines, partArcs)
        If open > 0 Then notes.Add("Tekla detailijoonis: KONTROLLI, kontuuris on " & open.ToString(CultureInfo.InvariantCulture) & " lahtist otsa.")
        Return remove
    End Function

    ''' <summary>Ploki sisu maailma teljestikus; sisemised plokid ja polüjooned võetakse lahti.</summary>
    Private Shared Function Flatten(insert As Insert, depth As Integer) As List(Of EntityObject)
        Dim result As New List(Of EntityObject)
        Dim parts As List(Of EntityObject)
        Try
            parts = insert.Explode()
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is NotSupportedException
            Return result
        End Try
        For Each entity In parts
            If TypeOf entity Is Insert Then
                If depth < 4 Then result.AddRange(Flatten(DirectCast(entity, Insert), depth + 1))
            ElseIf TypeOf entity Is Polyline2D Then
                result.AddRange(DirectCast(entity, Polyline2D).Explode())
            Else
                result.Add(entity)
            End If
        Next
        Return result
    End Function

    Private Shared Sub Extend(entity As EntityObject, ByRef minX As Double, ByRef minY As Double, ByRef maxX As Double, ByRef maxY As Double)
        Dim points As New List(Of Vector2)
        If TypeOf entity Is Line Then
            Dim line = DirectCast(entity, Line)
            points.Add(New Vector2(line.StartPoint.X, line.StartPoint.Y))
            points.Add(New Vector2(line.EndPoint.X, line.EndPoint.Y))
        ElseIf TypeOf entity Is Circle Then
            Dim circle = DirectCast(entity, Circle)
            points.Add(New Vector2(circle.Center.X - circle.Radius, circle.Center.Y - circle.Radius))
            points.Add(New Vector2(circle.Center.X + circle.Radius, circle.Center.Y + circle.Radius))
        ElseIf TypeOf entity Is Arc Then
            Dim arc = DirectCast(entity, Arc)
            points.Add(New Vector2(arc.Center.X - arc.Radius, arc.Center.Y - arc.Radius))
            points.Add(New Vector2(arc.Center.X + arc.Radius, arc.Center.Y + arc.Radius))
        End If
        For Each point In points
            minX = Math.Min(minX, point.X) : maxX = Math.Max(maxX, point.X)
            minY = Math.Min(minY, point.Y) : maxY = Math.Max(maxY, point.Y)
        Next
    End Sub

    ''' <summary>Peitjoon: joonetüüp ei ole pidev (objekti enda, ploki või kihi oma).</summary>
    Private Shared Function IsHidden(entity As EntityObject, owner As Insert) As Boolean
        Dim name = If(entity.Linetype?.Name, "")
        If name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase) Then name = If(owner.Linetype?.Name, "")
        If name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) Then name = If(If(entity.Layer, owner.Layer)?.Linetype?.Name, "")
        Return Not (name = "" OrElse name.Equals("Continuous", StringComparison.OrdinalIgnoreCase) OrElse name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) OrElse
                    name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Shared Function Turn(angle As Double) As Double
        Dim value = angle Mod 360
        Return If(value < 0, value + 360, value)
    End Function

    Private Shared Function LineKey(line As Line) As String
        Dim a = String.Format(CultureInfo.InvariantCulture, "{0:0.00};{1:0.00}", line.StartPoint.X, line.StartPoint.Y)
        Dim b = String.Format(CultureInfo.InvariantCulture, "{0:0.00};{1:0.00}", line.EndPoint.X, line.EndPoint.Y)
        Return If(String.CompareOrdinal(a, b) <= 0, "L" & a & "|" & b, "L" & b & "|" & a)
    End Function

    Private Shared Function PointKey(x As Double, y As Double) As String
        Return String.Format(CultureInfo.InvariantCulture, "{0:0.00};{1:0.00}", Math.Round(x / Join) * Join, Math.Round(y / Join) * Join)
    End Function

    ''' <summary>Jooned, mis ei kuulu suletud ahelasse (iga tipp kahe joone ots): poldi ava teljerist.</summary>
    Private Shared Function OpenLines(lines As List(Of Line)) As List(Of Line)
        Dim degree As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        For Each line In lines
            For Each key In {PointKey(line.StartPoint.X, line.StartPoint.Y), PointKey(line.EndPoint.X, line.EndPoint.Y)}
                Dim count = 0
                degree.TryGetValue(key, count)
                degree(key) = count + 1
            Next
        Next
        ' Ahel on suletud, kui kõigi selle tippude aste on 2: lahtise otsaga ühendatud jooned on kõik lahtised.
        Dim open As New HashSet(Of Line)
        Dim changed = True
        Dim openPoints As New HashSet(Of String)(degree.Where(Function(d) d.Value <> 2).Select(Function(d) d.Key), StringComparer.Ordinal)
        While changed
            changed = False
            For Each line In lines
                If open.Contains(line) Then Continue For
                Dim a = PointKey(line.StartPoint.X, line.StartPoint.Y), b = PointKey(line.EndPoint.X, line.EndPoint.Y)
                If openPoints.Contains(a) OrElse openPoints.Contains(b) Then
                    open.Add(line)
                    changed = openPoints.Add(a) Or openPoints.Add(b) Or changed
                    changed = True
                End If
            Next
        End While
        Return lines.Where(Function(l) open.Contains(l)).ToList()
    End Function

    Private Shared Function ArcPoint(arc As Arc, angle As Double) As Vector2
        Return New Vector2(arc.Center.X + arc.Radius * Math.Cos(angle * Math.PI / 180), arc.Center.Y + arc.Radius * Math.Sin(angle * Math.PI / 180))
    End Function

    Private Shared Function Near(a As Vector2, x As Double, y As Double) As Boolean
        Return Math.Abs(a.X - x) <= Join AndAlso Math.Abs(a.Y - y) <= Join
    End Function

    ''' <summary>Lühike lõik, mille mõlemad otsad on kaare ringjoonel ja üks ots kaare otsas: kaar pikeneb lõigu teise otsani.</summary>
    Private Shared Function TryAbsorb(arc As Arc, line As Line) As Boolean
        Dim r = arc.Radius
        Dim tolerance = 0.02 + 0.01 * r
        Dim length = Math.Sqrt((line.EndPoint.X - line.StartPoint.X) ^ 2 + (line.EndPoint.Y - line.StartPoint.Y) ^ 2)
        If length > 0.6 * r OrElse length < 0.000001 Then Return False
        Dim onCircle = Function(p As Vector3) Math.Abs(Math.Sqrt((p.X - arc.Center.X) ^ 2 + (p.Y - arc.Center.Y) ^ 2) - r) <= tolerance
        If Not onCircle(line.StartPoint) OrElse Not onCircle(line.EndPoint) Then Return False
        Dim first = ArcPoint(arc, arc.StartAngle), last = ArcPoint(arc, arc.EndAngle)
        For Each pair In {(Touch:=line.StartPoint, Far:=line.EndPoint), (Touch:=line.EndPoint, Far:=line.StartPoint)}
            Dim farAngle = Turn(Math.Atan2(pair.Far.Y - arc.Center.Y, pair.Far.X - arc.Center.X) * 180 / Math.PI)
            If Near(first, pair.Touch.X, pair.Touch.Y) Then
                ' Kaare algus: lõigu teine ots on enne algust (päripäeva), kuni 45°.
                Dim back = Turn(arc.StartAngle - farAngle)
                If back > 0 AndAlso back < 45 Then
                    arc.StartAngle = farAngle
                    Return True
                End If
            End If
            If Near(last, pair.Touch.X, pair.Touch.Y) Then
                Dim ahead = Turn(farAngle - arc.EndAngle)
                If ahead > 0 AndAlso ahead < 45 Then
                    arc.EndAngle = farAngle
                    Return True
                End If
            End If
        Next
        Return False
    End Function

    ''' <summary>Joone ots on T-ühendus: lõpeb teise joone või kaare keskel või kahe samal sirgel jätkuva joone ühenduskohas.</summary>
    Private Shared Function EndIsTee(line As Line, point As Vector3, lines As List(Of Line), arcs As List(Of Arc)) As Boolean
        Dim dx = line.EndPoint.X - line.StartPoint.X, dy = line.EndPoint.Y - line.StartPoint.Y
        Dim length = Math.Sqrt(dx * dx + dy * dy)
        If length < 0.000001 Then Return False
        Dim through As New List(Of Vector2)
        For Each other In lines
            If other Is line Then Continue For
            Dim ox = other.EndPoint.X - other.StartPoint.X, oy = other.EndPoint.Y - other.StartPoint.Y
            Dim otherLength = Math.Sqrt(ox * ox + oy * oy)
            If otherLength < 0.000001 Then Continue For
            Dim along = ((point.X - other.StartPoint.X) * ox + (point.Y - other.StartPoint.Y) * oy) / otherLength
            Dim across = Math.Abs((point.X - other.StartPoint.X) * oy - (point.Y - other.StartPoint.Y) * ox) / otherLength
            If across > Join Then Continue For
            ' Sama sirge peal olev joon ei ole ristuv serv.
            If Math.Abs(dx * oy - dy * ox) / (length * otherLength) < 0.02 Then Continue For
            If along > 0.05 AndAlso along < otherLength - 0.05 Then Return True
            If Math.Abs(along) <= 0.05 Then through.Add(New Vector2(ox / otherLength, oy / otherLength))
            If Math.Abs(along - otherLength) <= 0.05 Then through.Add(New Vector2(-ox / otherLength, -oy / otherLength))
        Next
        ' Kaks joont lähevad sellest punktist vastassuundades: serv jätkub otse läbi.
        For i = 0 To through.Count - 2
            For j = i + 1 To through.Count - 1
                If through(i).X * through(j).X + through(i).Y * through(j).Y < -0.999 Then Return True
            Next
        Next
        For Each arc In arcs
            Dim distance = Math.Sqrt((point.X - arc.Center.X) ^ 2 + (point.Y - arc.Center.Y) ^ 2)
            If Math.Abs(distance - arc.Radius) > Join Then Continue For
            Dim angle = Turn(Math.Atan2(point.Y - arc.Center.Y, point.X - arc.Center.X) * 180 / Math.PI)
            Dim sweep = Turn(arc.EndAngle - arc.StartAngle)
            Dim offset = Turn(angle - arc.StartAngle)
            Dim margin = 0.05 / arc.Radius * 180 / Math.PI
            If offset > margin AndAlso offset < sweep - margin Then Return True
        Next
        Return False
    End Function

    Private Shared Function OpenEnds(lines As List(Of Line), arcs As List(Of Arc)) As Integer
        Dim degree As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
        Dim add = Sub(x As Double, y As Double)
                      Dim key = PointKey(x, y)
                      Dim count = 0
                      degree.TryGetValue(key, count)
                      degree(key) = count + 1
                  End Sub
        For Each line In lines
            add(line.StartPoint.X, line.StartPoint.Y)
            add(line.EndPoint.X, line.EndPoint.Y)
        Next
        For Each arc In arcs
            Dim first = ArcPoint(arc, arc.StartAngle), last = ArcPoint(arc, arc.EndAngle)
            add(first.X, first.Y)
            add(last.X, last.Y)
        Next
        Return degree.Values.Where(Function(count) count = 1).Count()
    End Function
End Class
