Imports System.Globalization

Namespace Bending

    Public Enum DimensionMode
        Outer
        Inner
    End Enum

    ' Kust painde mahaarvamine tuli (eelistuse järjekorras).
    Public Enum BendSource
        VerifiedPart
        VerifiedRecords
        TableExact
        TableNearTool
        TableInterpolated
        Formula
        ' Muu nurk kui 90°: arvutatud 90° tabelirea raadiusest ja k-tegurist.
        GeometricModel
        ' Muu nurk kui 90°: mudel, mille k-tegur on täpsustatud operaatorite 90° kinnitustega.
        VerifiedCorrected
        WorkshopProfile
        ' Xpert 150 pingi enda 90° tabel (PressTable); BySofti tabelist eespool, kinnitustest tagapool.
        PressTable
    End Enum

    ' Üks äär ja sellele järgnev paine. Paindenurk on kõrvalekalle sirgest (90 = täisnurk, nagu joonistel "UP 90°"); viimase ääre painet ei kasutata.
    Public Class BendFlange
        Public Property Length As Double
        Public Property BendAngle As Double = 90
        Public Property Up As Boolean = True
    End Class

    Public Class BendSetup
        Public Property Material As BendMaterial
        Public Property Thickness As Double
        Public Property Die As DieTool
        Public Property Punch As PunchTool
        Public Property Angle As Double = 90
        ' Painutuspink (PressBrakeMachine.MachineNames); "" = valimata. Kinnitused, millel on pink, kehtivad ainult sellele pingile.
        Public Property Machine As String = ""
        Public Property Inventory As ToolInventory
    End Class

    Public Class BendValue
        Public Property Deduction As Double
        Public Property Source As BendSource
        Public Property Detail As String = ""
        Public Property BendAngle As Double = 90
        ' Tabel, millest väärtus võeti (Nothing: interpoleeritud, valem või kinnitus).
        Public Property TableSet As BendTableSet
    End Class

    Public Class FlatResult
        Public Property FlatLength As Double
        Public Property Value As BendValue
        ' Bystronicu tabeli või valemi väärtus võrdluseks, kui kasutati kinnitust.
        Public Property TableValue As BendValue
        Public Property OuterSegments As Double()
        Public Property BendLines As Double()
        Public Property Warnings As New List(Of String)
        Public Property VerifiedMatch As VerifiedRecord
        ' Painde kaupa (1.8.0): kasutatud väärtus, tabeli/valemi väärtus võrdluseks, nurk (° sirgest), suund ja kuvamise siseraadius.
        Public Property Bends As BendValue() = Array.Empty(Of BendValue)()
        Public Property TableValues As BendValue() = Array.Empty(Of BendValue)()
        Public Property Angles As Double() = Array.Empty(Of Double)()
        Public Property Ups As Boolean() = Array.Empty(Of Boolean)()
        Public Property SpringBackAngles As Double() = Array.Empty(Of Double)()
        Public Property BendRadii As Double() = Array.Empty(Of Double)()
        Public Property InnerRadius As Double
        Public Property KFactor As Double
        Public Property Thickness As Double
        ' Hinnanguline painutusjõud t/m (õhkpainutus); NaN, kui tõmbetugevus puudub.
        Public Property TonsPerMetre As Double = Double.NaN

        Public ReadOnly Property BendCount As Integer
            Get
                Return If(OuterSegments Is Nothing, 0, OuterSegments.Length - 1)
            End Get
        End Property

        Public Function RadiusAt(index As Integer) As Double
            Return If(index >= 0 AndAlso index < BendRadii.Length, BendRadii(index), InnerRadius)
        End Function

        Friend Function SetbackAt(index As Integer) As Double
            Return (Math.Max(RadiusAt(index), 0.05) + Thickness) * Math.Tan(Angles(index) * Math.PI / 360)
        End Function
    End Class

    ' Painde kontroll: pinnalaotus = välismõõtude summa − Σ mahaarvamine (Bystronicu DeltaX). Eelistus: operaatori kinnitatud sama detail →
    ' kinnitatud tulemuste mediaan (sama materjal, paksus, matriits, tempel) → Bystronicu tabel täpselt → tabel lähima tööriista raadiusega →
    ' paksuse järgi interpoleeritud → valem (DIN 6935, ri ≈ V/6). Ekstrapoleerimist ei tehta; iga mitte-täpse väärtusega tuleb hoiatus.
    Public Module BendCalculator

        Public Function SourceText(source As BendSource) As String
            Select Case source
                Case BendSource.VerifiedPart : Return "operaatori kinnitus (sama detail)"
                Case BendSource.VerifiedRecords : Return "operaatorite kinnitused"
                Case BendSource.TableExact : Return "Bystronicu tabel"
                Case BendSource.TableNearTool : Return "Bystronicu tabel (lähim tööriist)"
                Case BendSource.TableInterpolated : Return "Bystronicu tabel (interpoleeritud)"
                Case BendSource.GeometricModel : Return "arvutatud 90° tabelireast"
                Case BendSource.VerifiedCorrected : Return "arvutatud kinnituste järgi"
                Case BendSource.WorkshopProfile : Return "töökojas mõõdetud U-profiil"
                Case BendSource.PressTable : Return "Pingi paindetabel"
                Case Else : Return "valem"
            End Select
        End Function

        ' Arv tekstist (koma või punkt kümnendkohana).
        Public Function ParseNumber(text As String) As Double
            Dim value As Double
            If Not Double.TryParse(If(text, "").Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Throw New FormatException("'" & text & "' ei ole arv.")
            Return value
        End Function

        ' Äärte mõõdud tekstist: "50 100 50", "50+100+50", "50;100;50"; koma on kümnendkoht.
        Public Function ParseSegments(text As String) As List(Of Double)
            Dim result As New List(Of Double)
            For Each piece In If(text, "").Split(New Char() {" "c, "+"c, ";"c, "/"c, "|"c, ControlChars.Tab, "x"c, "X"c, "*"c}, StringSplitOptions.RemoveEmptyEntries)
                Dim value As Double
                If Not Double.TryParse(piece.Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Throw New FormatException("Mõõt '" & piece & "' ei ole arv.")
                result.Add(value)
            Next
            Return result
        End Function

        Public Function Validate(segments As IList(Of Double), setup As BendSetup) As String
            If setup Is Nothing OrElse setup.Material Is Nothing Then Return "Vali materjal."
            If Not (setup.Thickness > 0) OrElse setup.Thickness > 50 Then Return "Paksus peab olema 0…50 mm."
            If setup.Die Is Nothing Then Return "Vali matriits."
            If setup.Punch Is Nothing Then Return "Vali tempel."
            If segments Is Nothing OrElse segments.Count < 2 Then Return "Sisesta vähemalt kaks äärt (üks paine), nt 50 100 50."
            If segments.Any(Function(s) Not (s > 0) OrElse Not Double.IsFinite(s)) Then Return "Iga äär peab olema positiivne arv."
            Return Nothing
        End Function

        ' Sisemõõdud välismõõtudeks (90°): otsaäär + t, vahepealne äär + 2t.
        Public Function ToOuter(segments As IList(Of Double), mode As DimensionMode, thickness As Double) As Double()
            Dim result = segments.ToArray()
            If mode = DimensionMode.Inner Then
                For i = 0 To result.Length - 1
                    Dim ends = If(i = 0 OrElse i = result.Length - 1, 1, 2)
                    result(i) += ends * thickness
                Next
            End If
            Return result
        End Function

        ' Materjalipere tegurid Bystronicu tabelite sobitusest (27.11.2026 analüüs): loomulik siseraadius ri ≈ c·V ja k-tegur.
        Public Sub FamilyFactors(materialName As String, ByRef radiusOverV As Double, ByRef kFactor As Double)
            Dim name = If(materialName, "").ToUpperInvariant()
            If name = "BY STEEL" Then
                radiusOverV = 0.14 : kFactor = 0.4
            ElseIf name.StartsWith("1.4") Then
                radiusOverV = 0.18 : kFactor = 0.35
            ElseIf name.StartsWith("AW") OrElse name.Contains("ALU") Then
                radiusOverV = 0.13 : kFactor = 0.38
            ElseIf name.StartsWith("S355") Then
                radiusOverV = 0.16 : kFactor = 0.41
            ElseIf name.StartsWith("S235") Then
                ' Sobitatud S235/S235JR tabelite 90° ridadele (37 rida): keskmine |viga| 0,54 → 0,35 mm painde kohta.
                radiusOverV = 0.11 : kFactor = 0.33
            ElseIf name.StartsWith("HARDOX") Then
                radiusOverV = 0.08 : kFactor = 0.48
            ElseIf name.StartsWith("WELDOX") OrElse name.StartsWith("ALFORM") OrElse name.StartsWith("DOMEX") Then
                radiusOverV = 0.16 : kFactor = 0.46
            Else
                radiusOverV = 0.17 : kFactor = 0.41
            End If
        End Sub

        ' Siseraadius õhkpainutusel: loomulik raadius c·V, aga mitte väiksem kui templi raadius.
        Public Function NaturalRadius(materialName As String, dieWidth As Double, punchRadius As Double) As Double
            Dim c As Double, k As Double
            FamilyFactors(materialName, c, k)
            Return Math.Max(c * dieWidth, punchRadius)
        End Function

        Private Function ExactNativeTable(setup As BendSetup) As BendTableSet
            If Not setup.Material.HasNativeSpringBack OrElse Not String.Equals(setup.Machine, PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Dim matches = setup.Material.Tables.Where(Function(entry) BystronicData.Same(entry.Thickness, setup.Thickness, 0.001) AndAlso
                BystronicData.Same(entry.DieWidth, setup.Die.OpeningWidth, 0.001) AndAlso BystronicData.Same(entry.DieRadius, setup.Die.OpeningRadius, 0.001) AndAlso
                BystronicData.Same(entry.PunchRadius, setup.Punch.Radius, 0.001)).Take(2).ToList()
            Return If(matches.Count = 1, matches(0), Nothing)
        End Function

        Private Function ExactNativeRow(table As BendTableSet, bendAngle As Double) As BendTableEntry
            If table Is Nothing Then Return Nothing
            Dim rows = table.Entries.Where(Function(entry) Math.Abs(entry.Angle - (180 - bendAngle)) < 0.01).Take(2).ToList()
            Return If(rows.Count = 1, rows(0), Nothing)
        End Function

        Private Function GeometryRadius(setup As BendSetup, table As BendTableSet, entry As BendTableEntry) As Double
            Dim punch = setup.Punch.Radius
            Dim fallback = NaturalRadius(setup.Material.Name, setup.Die.OpeningWidth, punch)
            If entry Is Nothing OrElse Not (entry.MValue > 0) Then Return fallback
            Dim convention = If(entry.Angle < 89.99, AcuteConvention(table), 1)
            If convention <= 0 Then Return fallback
            ' DeltaX + MValue on kahe välise mõõdu summa paindetsoonis. Teravnurga puutujamõõt kasutab tegurit 1.
            Dim turn = Radians(180 - entry.Angle)
            Dim factor = If(convention = 2, 1.0, Math.Tan(turn / 2))
            Dim radius = (entry.DeltaX + entry.MValue) / (2 * factor) - setup.Thickness
            Dim neutral = entry.MValue / turn - radius
            If Not Double.IsFinite(radius) OrElse radius < 0 OrElse radius < punch - 0.05 OrElse
                Not Double.IsFinite(neutral) OrElse neutral < -0.01 OrElse neutral > setup.Thickness + 0.01 Then Return fallback
            Return Math.Max(radius, punch)
        End Function

        Friend Function ToolRadius(setup As BendSetup, bendAngle As Double) As Double
            Dim exact = ExactNativeTable(setup)
            Return GeometryRadius(setup, exact, ExactNativeRow(exact, bendAngle))
        End Function

        ' Xpert 150 arvutab laotuse ise DIN 6935 järgi, kui tema tabelis sobivat rida pole: siseraadius r = max(templi raadius, 0,2725·V),
        ' k = 0,65 + 0,5·log10(r/t) (≤ 1), mahaarvamine 2(r + t)·tan(φ/2) − φ(r + k·t/2). Leitud pingi programmide tagapiiraja X-ist
        ' (90° mahaarvamine = 2·(äär − X)): 9 kombinatsiooni 12-st täpselt, ülejäänud ≤ 0,1 mm; KL-detail S355MC 1,5 V10 + P07R-175 (r3):
        ' pingi laotus 140,02, valem 140,01 (enne Lehemeister 140,54). Kehtib, kui Lehemeisteril pole pingi rida ja BySofti tabelis on teine
        ' templi raadius või tabel puudub. Alumiinium jääb välja: pingis on alumiiniumile oma read, mis seda valemit ei järgi.
        Public Const Xpert150DinRadiusOverV As Double = 0.2725

        ''' <summary>{siseraadius, k (ModelDeduction-i kujul, DIN k / 2)} või Nothing, kui pink kasutab oma tabelit.</summary>
        Public Function Xpert150Din(setup As BendSetup, base As BendValue) As Double()
            If Not PressBrakeMachine.IsXpert150(setup.Machine) OrElse setup.Material Is Nothing OrElse setup.Die Is Nothing OrElse setup.Punch Is Nothing Then Return Nothing
            Dim name = If(setup.Material.Name, "").ToUpperInvariant()
            If name.StartsWith("AW") OrElse name.Contains("ALU") Then Return Nothing
            If base IsNot Nothing Then
                If base.Source <> BendSource.TableNearTool OrElse base.TableSet Is Nothing Then Return Nothing
                If BystronicData.Same(base.TableSet.PunchRadius, setup.Punch.Radius, 0.001) Then Return Nothing
            End If
            Dim t = setup.Thickness
            Dim r = Math.Max(setup.Punch.Radius, Xpert150DinRadiusOverV * setup.Die.OpeningWidth)
            If Not (t > 0) OrElse Not (r > 0) Then Return Nothing
            Dim k = Math.Min(1.0, 0.65 + 0.5 * Math.Log10(r / t))
            Return {r, k / 2}
        End Function

        ' Valem, kui tabelit ei ole: BD = 2(ri + t)·tan(β/2) − β·(ri + k·t), ri = max(c·V, templi raadius), c ja k materjalipere järgi.
        Public Function FormulaDeduction(materialName As String, thickness As Double, dieWidth As Double, punchRadius As Double, Optional bendAngle As Double = 90) As Double
            Dim c As Double, k As Double
            FamilyFactors(materialName, c, k)
            Return ModelDeduction(bendAngle, Math.Max(c * dieWidth, punchRadius), k, thickness)
        End Function

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ' Bystronicu tabelist; Nothing, kui sobivat tabelit ega interpolatsiooni ei ole. Pingil Xpert 150 on pingi enda 90° rida
        ' (sama materjal, t, V, matriitsi ja templi raadius) BySofti reast eespool; BySofti täpne tabel jääb teiste nurkade jaoks alles.
        Public Function TableDeduction(setup As BendSetup, warnings As List(Of String)) As BendValue
            Dim bySoftWarnings As New List(Of String)
            Dim bySoft = If(PressBrakeMachine.UsesBySoft(setup.Machine), BySoftTableDeduction(setup, bySoftWarnings), Nothing)
            Dim press = PressTable.Find(setup.Machine, setup.Material.Name, setup.Thickness, setup.Die.OpeningWidth, setup.Die.OpeningRadius, setup.Punch.Radius)
            If press Is Nothing Then
                warnings.AddRange(bySoftWarnings)
                Return bySoft
            End If
            Dim sameKey = bySoft IsNot Nothing AndAlso bySoft.Source = BendSource.TableExact
            Dim detail = If(String.IsNullOrWhiteSpace(setup.Machine), PressBrakeMachine.Xpert320Name, setup.Machine) & " · " & setup.Material.Name & " " & press.ToString() & If(sameKey, " (BySoft " & Fmt(bySoft.Deduction) & ")", "")
            Return New BendValue With {.Deduction = press.Deduction, .Source = BendSource.PressTable, .Detail = detail, .TableSet = If(sameKey, bySoft.TableSet, Nothing)}
        End Function

        ' Mida tabel annaks ilma käsitsi lisatud reata: 90° juures BySofti tabel, muul nurgal sama tööriista nurgarida.
        Private Function CustomRowWarning(setup As BendSetup, press As PressTable.Row, beta As Double, straight As Boolean, angleSet As BendTableSet) As String
            Dim reference As Double = Double.NaN
            If straight Then
                If PressBrakeMachine.UsesBySoft(setup.Machine) Then
                    Dim ignore As New List(Of String)
                    Dim bySoft = BySoftTableDeduction(setup, ignore)
                    If bySoft IsNot Nothing Then reference = bySoft.Deduction
                End If
            ElseIf angleSet IsNot Nothing Then
                Dim value = angleSet.DeltaXAt(180 - beta)
                If value.HasValue Then reference = value.Value
            End If
            Dim text = "Mahaarvamine " & Fmt(press.Deduction) & " mm tuleb käsitsi lisatud pingi tabeli reast (" &
                If(String.IsNullOrWhiteSpace(setup.Machine), PressBrakeMachine.Xpert320Name, setup.Machine) & " · " &
                setup.Material.Name & " " & press.ToString() & " · " & Fmt(beta) & "°)"
            If Double.IsFinite(reference) Then text &= "; tabel annaks " & Fmt(reference) & " mm"
            Return text & ". Vale rea saab Painutuse seadetes eemaldada (Taasta algsed read)."
        End Function

        Private Function BySoftTableDeduction(setup As BendSetup, warnings As List(Of String)) As BendValue
            Dim material = setup.Material, t = setup.Thickness, v = setup.Die.OpeningWidth, rd = setup.Die.OpeningRadius, rp = setup.Punch.Radius, angle = 90.0
            Dim withAngle = material.Tables.Where(Function(x) x.DeltaXAt(angle).HasValue).ToList()
            Dim sameV = withAngle.Where(Function(x) BystronicData.Same(x.DieWidth, v)).ToList()
            Dim exactT = sameV.Where(Function(x) BystronicData.Same(x.Thickness, t, 0.001)).ToList()
            ' 1. Täpne: t, V, matriitsi raadius ja templi raadius.
            Dim exact = exactT.FirstOrDefault(Function(x) BystronicData.Same(x.DieRadius, rd) AndAlso BystronicData.Same(x.PunchRadius, rp))
            If exact IsNot Nothing Then Return New BendValue With {.Deduction = exact.DeltaXAt(angle).Value, .Source = BendSource.TableExact, .Detail = material.Name & " " & exact.ToString(), .TableSet = exact}
            ' 1b. Sama t, V ja templi raadius; lähima matriitsi õlaraadiuse tabel on hinnang.
            Dim samePunch = exactT.Where(Function(x) BystronicData.Same(x.PunchRadius, rp)).OrderBy(Function(x) Math.Abs(x.DieRadius - rd)).FirstOrDefault()
            If samePunch IsNot Nothing Then
                Dim radiusDetail = "matriitsi õlaraadius tabelis r" & Fmt(samePunch.DieRadius) & ", valitud r" & Fmt(rd)
                warnings.Add("Pinnalaotus kasutab lähima tööriista tabelit: " & radiusDetail & ".")
                Return New BendValue With {.Deduction = samePunch.DeltaXAt(angle).Value, .Source = BendSource.TableNearTool,
                    .Detail = material.Name & " " & samePunch.ToString() & " (" & radiusDetail & ")", .TableSet = samePunch}
            End If
            ' 2. Sama t ja V, lähim templi raadius.
            If exactT.Count > 0 Then
                Dim near = exactT.OrderBy(Function(x) Math.Abs(x.PunchRadius - rp)).ThenBy(Function(x) Math.Abs(x.DieRadius - rd)).First()
                Dim parts As New List(Of String)
                If Not BystronicData.Same(near.PunchRadius, rp) Then parts.Add("templi raadius tabelis r" & Fmt(near.PunchRadius) & " (valitud r" & Fmt(rp) & ")")
                If Not BystronicData.Same(near.DieRadius, rd) Then parts.Add("matriitsi raadius tabelis r" & Fmt(near.DieRadius) & " (valitud r" & Fmt(rd) & ")")
                warnings.Add("Tabelis puudub täpne tööriist: " & String.Join(", ", parts) & ".")
                ' Pingiproov (Xpert 320, S355 6–8 mm, P12R05 vs P07 R3): suurem templi raadius andis 2,1–3,4 mm painde kohta suurema
                ' mahaarvamise, mida lähima templi tabel ei näe.
                If rp > near.PunchRadius + 0.01 AndAlso t >= 4 Then warnings.Add("Templi raadius r" & Fmt(rp) & " on tabeli omast suurem ja leht on paks: pingis võib mahaarvamine olla mitu mm painde kohta suurem (Xpert 320 proov: P12R05 6–8 mm +2…3,4 mm). Kontrolli proovipainutusega ja lisa kinnitus.")
                Return New BendValue With {.Deduction = near.DeltaXAt(angle).Value, .Source = BendSource.TableNearTool, .Detail = material.Name & " " & near.ToString(), .TableSet = near}
            End If
            ' 3. Sama V, interpoleeritud paksuse järgi (sama templi raadius, kui on; muidu lähim).
            Dim candidates = sameV.Where(Function(x) BystronicData.Same(x.PunchRadius, rp)).ToList()
            If candidates.Count = 0 AndAlso sameV.Count > 0 Then
                Dim nearestRp = sameV.OrderBy(Function(x) Math.Abs(x.PunchRadius - rp)).First().PunchRadius
                candidates = sameV.Where(Function(x) BystronicData.Same(x.PunchRadius, nearestRp)).ToList()
            End If
            Dim below = candidates.Where(Function(x) x.Thickness < t).OrderByDescending(Function(x) x.Thickness).ThenBy(Function(x) Math.Abs(x.DieRadius - rd)).FirstOrDefault()
            Dim above = candidates.Where(Function(x) x.Thickness > t).OrderBy(Function(x) x.Thickness).ThenBy(Function(x) Math.Abs(x.DieRadius - rd)).FirstOrDefault()
            If below IsNot Nothing AndAlso above IsNot Nothing Then
                Dim f = (t - below.Thickness) / (above.Thickness - below.Thickness)
                Dim value = below.DeltaXAt(angle).Value + f * (above.DeltaXAt(angle).Value - below.DeltaXAt(angle).Value)
                warnings.Add("Paksusele " & Fmt(t) & " mm ei ole tabelit; interpoleeritud " & Fmt(below.Thickness) & "↔" & Fmt(above.Thickness) & " mm (V" & Fmt(v) & "). Kontrolli proovipainutusega.")
                If Not BystronicData.Same(below.PunchRadius, rp) Then warnings.Add("Templi raadius tabelis r" & Fmt(below.PunchRadius) & " (valitud r" & Fmt(rp) & ").")
                ' 1.13.32: ainult hoiatused, väärtus ei muutu. Lai paksusevahe ja eri matriitsiraadiusega read teevad sirgjoonelise
                ' interpoleerimise ebakindlaks.
                If above.Thickness > 2 * below.Thickness Then warnings.Add("Interpoleerimise paksusevahe on lai: " & Fmt(below.Thickness) & " ja " & Fmt(above.Thickness) & " mm (ülemine üle kahe korra alumisest). Mahaarvamine ei muutu paksusega sirgjooneliselt: väärtus on ebakindel.")
                If Not BystronicData.Same(below.DieRadius, above.DieRadius) Then warnings.Add("Interpoleeritud tabeliridadel on eri matriitsiraadius: " & Fmt(below.Thickness) & " mm real r" & Fmt(below.DieRadius) & ", " & Fmt(above.Thickness) & " mm real r" & Fmt(above.DieRadius) & ". Read ei ole sama tööriista kohta: väärtus on ebakindel.")
                Return New BendValue With {.Deduction = value, .Source = BendSource.TableInterpolated, .Detail = material.Name & " " & below.ToString() & " ↔ " & above.ToString()}
            End If
            Return Nothing
        End Function


        Private Function Radians(degrees As Double) As Double
            Return degrees * Math.PI / 180
        End Function

        ' Sisemõõdud välismõõtudeks suvalise paindenurgaga β: iga painde juures lisandub t·tan(β/2) (90° korral t).
        Public Function ToOuter(segments As IList(Of Double), mode As DimensionMode, thickness As Double, angles As IList(Of Double)) As Double()
            Dim result = segments.ToArray()
            If mode = DimensionMode.Inner Then
                For i = 0 To result.Length - 1
                    If i > 0 Then result(i) += thickness * Math.Tan(Radians(Math.Abs(angles(i - 1))) / 2)
                    If i < result.Length - 1 Then result(i) += thickness * Math.Tan(Radians(Math.Abs(angles(i))) / 2)
                Next
            End If
            Return result
        End Function

        ' Mahaarvamine paindenurgale β (° sirgest): BD = 2(ri + t)·tan(β/2) − β·(ri + k·t).
        Public Function ModelDeduction(bendAngle As Double, innerRadius As Double, kFactor As Double, thickness As Double) As Double
            Dim phi = Radians(bendAngle)
            Return 2 * (innerRadius + thickness) * Math.Tan(phi / 2) - phi * (innerRadius + kFactor * thickness)
        End Function

        Public Function Validate(flanges As IList(Of BendFlange), setup As BendSetup) As String
            If flanges Is Nothing Then Return "Sisesta vähemalt kaks äärt."
            Dim problem = Validate(flanges.Select(Function(f) f.Length).ToList(), setup)
            If problem IsNot Nothing Then Return problem
            For i = 0 To flanges.Count - 2
                If Not (flanges(i).BendAngle >= 1 AndAlso flanges(i).BendAngle <= 179) Then Return "Paine " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": nurk peab olema 1…179° (kõrvalekalle sirgest, 90 = täisnurk)."
            Next
            Return Nothing
        End Function

        ' Ettevõtte pink: Bystronic Xpert 320 × 4100 (320 t, tööpikkus 4100 mm).
        Public Const MachineTons As Double = PressBrakeMachine.TonnageTons
        Public Const MachineLengthMm As Double = PressBrakeMachine.WorkingLength
        Public Const ForceFactor As Double = 1.6 / 9.81

        Public Class MachineVerdict
            ' CanBend indicates that no checked limit was exceeded; IsComplete indicates whether all machine limits could be checked.
            Public Property CanBend As Boolean = True
            Public Property IsComplete As Boolean = True
            ' Vajalik jõud selle painde pikkusega (t); NaN, kui materjali tõmbetugevus puudub.
            Public Property RequiredTons As Double = Double.NaN
            Public Property Summary As String = ""
            Public ReadOnly Property Problems As New List(Of String)
            Public ReadOnly Property Notes As New List(Of String)
        End Class

        ''' <summary>1.13.52: matriitsi keeld, mis ei sõltu paindest: lehe paksus väljaspool Bystronicu andmete vahemikku või
        ''' matriits on teise pingi tööriist (nt Xpert 150 pöördmatriits unibend_2). Tühi = keeldu ei ole.</summary>
        Public Function DieRefusals(setup As BendSetup) As List(Of String)
            Dim list As New List(Of String)
            If setup Is Nothing OrElse setup.Die Is Nothing Then Return list
            Dim die = setup.Die
            Dim name = die.Name.Trim()
            If (die.MaxSheetThickness > 0 AndAlso setup.Thickness > die.MaxSheetThickness + 0.001) OrElse (die.MinSheetThickness > 0 AndAlso setup.Thickness < die.MinSheetThickness - 0.001) Then
                Dim range = If(die.MinSheetThickness > 0, Fmt(die.MinSheetThickness) & "…" & Fmt(die.MaxSheetThickness), "kuni " & Fmt(die.MaxSheetThickness))
                If Not (die.MaxSheetThickness > 0) Then range = "alates " & Fmt(die.MinSheetThickness)
                list.Add("Bystronicu andmed ei luba: matriits " & name & " on lehele " & range & " mm, valitud paksus " & Fmt(setup.Thickness) & " mm. Vali teine matriits.")
            End If
            If die.PressOnly <> "" AndAlso Not String.IsNullOrWhiteSpace(setup.Machine) AndAlso Not String.Equals(die.PressOnly, setup.Machine.Trim(), StringComparison.OrdinalIgnoreCase) Then
                list.Add("Matriits " & name & " on ainult pingil " & die.PressOnly & ", valitud pink on " & setup.Machine.Trim() & ". Vali pink " & die.PressOnly & " või teine matriits.")
            End If
            Return list
        End Function

        ' Kontrollib valitud pingi jõudu ja avaldatud tööpikkust ning tööriistade piiranguid.
        Public Function CheckMachine(result As FlatResult, setup As BendSetup, bendLengthMm As Double, Optional workingSpanMm As Double = Double.NaN) As MachineVerdict
            Dim verdict As New MachineVerdict
            Dim maxTons = PressBrakeMachine.ForceLimit(setup.Machine)
            Dim maxLength = BendRules.Active.EffectiveLengthLimit(setup.Machine)
            Dim span = If(Double.IsNaN(workingSpanMm), bendLengthMm, workingSpanMm)
            If Not maxLength.HasValue Then
                verdict.IsComplete = False
                verdict.Notes.Add("Valitud pingi tööpikkus on seadistamata. Painde pikkust ei kontrollitud.")
            ElseIf span > maxLength.Value Then
                verdict.CanBend = False
                verdict.Problems.Add("Painde pikkus " & Fmt(span) & " mm on suurem kui pingi tööpikkus " & Fmt(maxLength.Value) & " mm (" & Fmt(span - maxLength.Value) & " mm üle).")
            End If
            If Double.IsNaN(maxTons) Then
                verdict.IsComplete = False
                verdict.Notes.Add("Valitud pingi jõupiir puudub.")
            End If
            If Double.IsNaN(result.TonsPerMetre) Then
                verdict.IsComplete = False
                verdict.Notes.Add("Jõudu ei saa hinnata: materjali tõmbetugevus puudub.")
            Else
                verdict.RequiredTons = result.TonsPerMetre * bendLengthMm / 1000
                If verdict.RequiredTons > maxTons Then
                    verdict.CanBend = False
                    Dim neededV = ForceFactor * setup.Material.TensileStrength * setup.Thickness * setup.Thickness * bendLengthMm / 1000 / maxTons
                    verdict.Problems.Add("Jõust jääb puudu: vaja ≈ " & verdict.RequiredTons.ToString("0", CultureInfo.CurrentCulture) & " t, pingil on " & Fmt(maxTons) & " t (puudu ≈ " & (verdict.RequiredTons - maxTons).ToString("0", CultureInfo.CurrentCulture) & " t). Selle pikkusega on vaja matriitsi V ≥ " & Math.Ceiling(neededV).ToString("0", CultureInfo.CurrentCulture) & " mm; praeguse matriitsiga saab painutada kuni " & (maxTons / result.TonsPerMetre * 1000).ToString("0", CultureInfo.CurrentCulture) & " mm pikkust.")
                ElseIf verdict.RequiredTons > 0.8 * maxTons Then
                    verdict.IsComplete = False
                    verdict.Notes.Add("Jõud on pingi piiri lähedal (" & (verdict.RequiredTons / maxTons * 100).ToString("0", CultureInfo.CurrentCulture) & " % " & Fmt(maxTons) & " tonnist).")
                End If
                Dim toolLimit = Math.Min(If(setup.Die.MaxLoad > 0, setup.Die.MaxLoad, Double.MaxValue), If(setup.Punch.MaxLoad > 0, setup.Punch.MaxLoad, Double.MaxValue))
                ' Bystronicu tööriistaandmete MaxLoad (t/m) on keeld (kasutaja otsus 30.11.2026): punane märk.
                If toolLimit < Double.MaxValue AndAlso result.TonsPerMetre > toolLimit Then
                    verdict.CanBend = False
                    Dim weakest = If(setup.Punch.MaxLoad > 0 AndAlso setup.Punch.MaxLoad <= toolLimit, "tempel " & setup.Punch.Name.Trim(), "matriits " & setup.Die.Name.Trim())
                    verdict.Problems.Add("Bystronicu andmed ei luba: vaja ≈ " & result.TonsPerMetre.ToString("0", CultureInfo.CurrentCulture) & " t/m, " & weakest & " lubab " & toolLimit.ToString("0", CultureInfo.CurrentCulture) & " t/m. Vali laiem matriits või tugevam tööriist.")
                ElseIf result.Angles.Length > 0 AndAlso result.Angles.Max() > 0 Then
                    ' Kataloogi nurgast sõltuv matriitsi koormus: hoiatus, mitte keeld (vt DieCatalogueLoad).
                    Dim catalogue = DieCatalogueLoad.CatalogueLoadNote(setup.Die, 180 - result.Angles.Max(), result.TonsPerMetre)
                    If catalogue <> "" Then
                        verdict.IsComplete = False
                        verdict.Notes.Add(catalogue)
                    End If
                End If
            End If
            If result.Angles.Any(Function(angle) angle > 0) Then
                For Each missing In {If(setup.Die.MaxLoad > 0, Nothing, "matriits " & setup.Die.Name.Trim()),
                                     If(setup.Punch.MaxLoad > 0, Nothing, "tempel " & setup.Punch.Name.Trim())}
                    If missing Is Nothing Then Continue For
                    verdict.IsComplete = False
                    verdict.Notes.Add("Lubatud koormus teadmata · " & missing & ".")
                Next
            End If
            ' Tööriista väikseim lubatud sisenurk Bystronicu andmetes.
            If result.Angles.Length > 0 Then
                Dim sharpest = 180 - result.Angles.Max()
                If setup.Die.MinBendAngle > 0 AndAlso sharpest < setup.Die.MinBendAngle - 0.01 Then
                    verdict.CanBend = False
                    verdict.Problems.Add("Bystronicu andmed ei luba: matriits " & setup.Die.Name.Trim() & " lubab painet kuni " & Fmt(180 - setup.Die.MinBendAngle) & "°, profiilis on " & Fmt(result.Angles.Max()) & "°.")
                End If
                If setup.Punch.MinBendAngle > 0 AndAlso sharpest < setup.Punch.MinBendAngle - 0.01 Then
                    verdict.CanBend = False
                    verdict.Problems.Add("Bystronicu andmed ei luba: tempel " & setup.Punch.Name.Trim() & " lubab painet kuni " & Fmt(180 - setup.Punch.MinBendAngle) & "°, profiilis on " & Fmt(result.Angles.Max()) & "°.")
                End If
            End If
            For Each refusal In DieRefusals(setup)
                verdict.CanBend = False
                verdict.Problems.Add(refusal)
            Next
            ' Painutajate reeglid (painutus_reeglid.csv, BendRules.Active): keelatud paar on keeld, ülejäänu märkus.
            For Each finding In BendRules.Active.Check(setup, result, span, checkGeneralLength:=False)
                If finding.Blocking Then
                    verdict.CanBend = False
                    verdict.Problems.Add(finding.Text)
                Else
                    If finding.Rule Is Nothing OrElse finding.Rule.Kind <> BendRuleKind.FlatCorrection Then verdict.IsComplete = False
                    verdict.Notes.Add(finding.Text)
                End If
            Next
            If setup.Inventory IsNot Nothing AndAlso result.Angles.Any(Function(angle) angle > 0) Then
                For Each fit In {setup.Inventory.Assess(setup.Machine, "matriits", setup.Die.Name, span),
                                 setup.Inventory.Assess(setup.Machine, "tempel", setup.Punch.Name, span)}
                    If fit.Problem IsNot Nothing Then
                        verdict.CanBend = False
                        verdict.Problems.Add(fit.Problem)
                    ElseIf fit.Note IsNot Nothing Then
                        ' Loendist puuduv tööriist (pikkus teadmata) on ainult märkus; puudujääk kinnitamata loendis jätab kontrolli osaliseks.
                        If fit.StockLength > 0 Then verdict.IsComplete = False
                        verdict.Notes.Add(fit.Note)
                    End If
                Next
            End If
            Dim heading = If(Not verdict.CanBend, "EI SAA PAINUTADA: ", If(verdict.IsComplete, "Pink jõuab: ", "Pingi kontroll osaline: "))
            Dim forceText = If(Double.IsNaN(verdict.RequiredTons), "jõud teadmata", "jõud ≈ " & verdict.RequiredTons.ToString("0.#", CultureInfo.CurrentCulture) & " t / " & Fmt(maxTons) & " t")
            Dim lengthText = "pikkus " & Fmt(span) & If(maxLength.HasValue, " / " & Fmt(maxLength.GetValueOrDefault()) & " mm", " mm (tööpikkus teadmata)")
            verdict.Summary = heading & forceText & ", " & lengthText
            Return verdict
        End Function

        ' Vana kuju: kõik painded 90° üles.
        Public Function Calculate(segments As IList(Of Double), mode As DimensionMode, setup As BendSetup, Optional verified As VerifiedBends = Nothing) As FlatResult
            Dim problem = Validate(segments, setup)
            If problem IsNot Nothing Then Throw New ArgumentException(problem)
            Return Calculate(segments.Select(Function(s) New BendFlange With {.Length = s}).ToList(), mode, setup, verified)
        End Function

        Public Const ConfirmedGapLimit As Double = 0.3

        Private Function ConfirmedGapWarning(setup As BendSetup, verified As VerifiedBends, base As BendValue, bends As BendValue(), angles As Double()) As String
            If verified Is Nothing OrElse base Is Nothing Then Return Nothing
            Dim confirmed = verified.DerivedDeduction(setup)
            If confirmed Is Nothing Then Return Nothing
            Dim gap = base.Deduction - confirmed.Deduction
            If Math.Abs(gap) <= ConfirmedGapLimit Then Return Nothing
            Dim usesTable = Enumerable.Range(0, bends.Length).Where(Function(i) Math.Abs(angles(i) - 90) < 0.001 AndAlso
                bends(i).Source <> BendSource.VerifiedRecords AndAlso bends(i).Source <> BendSource.VerifiedPart AndAlso
                bends(i).Source <> BendSource.VerifiedCorrected AndAlso bends(i).Source <> BendSource.WorkshopProfile).Select(Function(i) (i + 1).ToString(CultureInfo.InvariantCulture)).ToList()
            Return "Selle seadistuse tabeliväärtus erineb kinnitatud mõõdust " & If(gap > 0, "+", "") & gap.ToString("0.00", CultureInfo.CurrentCulture) & " mm painde kohta (" &
                SourceText(base.Source) & " " & Fmt(base.Deduction) & ", kinnitatud " & Fmt(confirmed.Deduction) & ", " & confirmed.Detail & ")" &
                If(usesTable.Count > 0, "; paine " & String.Join(", ", usesTable) & " kasutab tabeliväärtust.", "; arvutus kasutab kinnitatud mõõtu, ära usalda tabeli arvu (nt joonise PL).")
        End Function

        ' k-tegur tabeli reast: k = ((2(ri + t)·Tn − DeltaX)/φ − ri)/t. Tn = tan(φ/2); puutujani mõõdetud tabelis (S355MC teravnurga read) Tn = 1.
        Private Function RowK(entry As BendTableEntry, innerRadius As Double, thickness As Double, tangentAcute As Boolean) As Double
            Dim phi = Radians(180 - entry.Angle)
            Dim tn = If(tangentAcute AndAlso entry.Angle < 89.99, 1.0, Math.Tan(phi / 2))
            Return ((2 * (innerRadius + thickness) * tn - entry.DeltaX) / phi - innerRadius) / thickness
        End Function

        ' Tabeli teravnurga read (sisenurk < 90°): 1 = virtuaalse teravnurgani (DeltaX kasvab teravama nurga poole), 2 = puutujani
        ' (DeltaX kahaneb; ettevõtte S355MC tabelid), 0 = ridu ei ole, −1 = segamini (ei kasutata).
        Public Function AcuteConvention(tableSet As BendTableSet) As Integer
            Dim rows = tableSet.Entries.Where(Function(e) e.Angle <= 90.01).OrderByDescending(Function(e) e.Angle).ToList()
            If rows.Count < 2 OrElse Math.Abs(rows(0).Angle - 90) > 0.01 Then Return 0
            Dim rising = True, falling = True
            For i = 1 To rows.Count - 1
                If Not (rows(i).DeltaX > rows(i - 1).DeltaX) Then rising = False
                If Not (rows(i).DeltaX < rows(i - 1).DeltaX) Then falling = False
            Next
            Return If(rising, 1, If(falling, 2, -1))
        End Function

        ' k-tegur paindenurgale β tabeli ridadest: täpne rida või kahe naaberrea k lineaarselt (täpsem kui DeltaX-i interpoleerimine).
        ' Tagastab NaN, kui tabelist seda nurka ei saa (siis kasutatakse 90° rea k-d).
        Private Function TableK(tableSet As BendTableSet, bendAngle As Double, innerRadius As Double, thickness As Double, label As String, warnings As List(Of String), ByRef exactRow As Boolean) As Double
            exactRow = False
            Dim included = 180 - bendAngle
            Dim acute = included < 89.99
            Dim convention = If(acute, AcuteConvention(tableSet), 1)
            If acute AndAlso convention <= 0 Then
                If convention < 0 Then warnings.Add(label & ": tabeli teravnurga read ei ole järjekindlad; arvutatud 90° reast.")
                Return Double.NaN
            End If
            Dim tangent = convention = 2
            Dim rows = tableSet.Entries.Where(Function(e) If(acute, e.Angle <= 90.01, e.Angle >= 89.99) AndAlso e.Angle > 0.5 AndAlso e.Angle < 179.5).OrderBy(Function(e) e.Angle).ToList()
            If rows.Count = 0 Then Return Double.NaN
            If tangent Then warnings.Add(label & ": selle tabeli teravnurga read on mõõdetud puutujani (mitte teravnurgani); väärtus on ümber arvutatud. Kontrolli proovipainutusega.")
            Dim same = rows.FirstOrDefault(Function(e) Math.Abs(e.Angle - included) < 0.01)
            If same IsNot Nothing Then
                exactRow = Not tangent
                Return RowK(same, innerRadius, thickness, tangent)
            End If
            Dim below = rows.LastOrDefault(Function(e) e.Angle < included), above = rows.FirstOrDefault(Function(e) e.Angle > included)
            If below IsNot Nothing AndAlso above IsNot Nothing Then
                Dim f = (included - below.Angle) / (above.Angle - below.Angle)
                Return RowK(below, innerRadius, thickness, tangent) + f * (RowK(above, innerRadius, thickness, tangent) - RowK(below, innerRadius, thickness, tangent))
            End If
            Dim nearest = If(below, above)
            warnings.Add(label & ": nurk " & Fmt(bendAngle) & "° on väljaspool tabeli ridu (lähim rida " & Fmt(180 - nearest.Angle) & "°). Kontrolli proovipainutusega.")
            Return RowK(nearest, innerRadius, thickness, tangent)
        End Function

        Public Function Calculate(flanges As IList(Of BendFlange), mode As DimensionMode, setup As BendSetup, Optional verified As VerifiedBends = Nothing,
                                  Optional allowPartMatch As Boolean = True) As FlatResult
            Dim problem = Validate(flanges, setup)
            If problem IsNot Nothing Then Throw New ArgumentException(problem)
            Dim t = setup.Thickness, v = setup.Die.OpeningWidth, rp = setup.Punch.Radius
            Dim n = flanges.Count - 1
            Dim angles = Enumerable.Range(0, n).Select(Function(i) flanges(i).BendAngle).ToArray()
            Dim result As New FlatResult With {
                .OuterSegments = ToOuter(flanges.Select(Function(f) f.Length).ToList(), mode, t, angles), .Angles = angles,
                .Ups = Enumerable.Range(0, n).Select(Function(i) flanges(i).Up).ToArray(), .Thickness = t}
            Dim exact = ExactNativeTable(setup)
            Dim nativeRows = angles.Select(Function(angle) ExactNativeRow(exact, angle)).ToArray()
            result.BendRadii = nativeRows.Select(Function(entry) GeometryRadius(setup, exact, entry)).ToArray()
            result.InnerRadius = result.BendRadii(0)
            If exact IsNot Nothing Then
                result.SpringBackAngles = nativeRows.Select(Function(entry) If(entry IsNot Nothing AndAlso entry.SpringBack > 0 AndAlso
                    entry.SpringBack < entry.Angle, entry.SpringBack, Double.NaN)).ToArray()
            End If
            Dim sumOuter = result.OuterSegments.Sum()
            Dim familyC As Double, familyK As Double
            FamilyFactors(setup.Material.Name, familyC, familyK)
            Dim ri = Math.Max(familyC * v, rp)
            ' 90° alus: Bystronicu tabel või valem.
            Dim tableWarnings As New List(Of String)
            Dim base = TableDeduction(setup, tableWarnings)
            Dim tableSet As BendTableSet = Nothing, tableRadius = ri, k90 As Double
            Dim din = Xpert150Din(setup, base)
            If din IsNot Nothing Then
                ' Pingil endal rida pole: pink arvutab DIN 6935 järgi, Lehemeister sama valemiga (ka muud nurgad samast raadiusest ja k-st).
                tableWarnings.Clear()
                ri = din(0) : tableRadius = ri : k90 = din(1)
                base = New BendValue With {.Deduction = ModelDeduction(90, ri, k90, t), .Source = BendSource.PressTable,
                    .Detail = PressBrakeMachine.Xpert150Name & " pingi arvutus DIN 6935 (tabelis rida pole): ri " & Fmt(ri) & " = max(templi r, " &
                        Xpert150DinRadiusOverV.ToString("0.####", CultureInfo.CurrentCulture) & "·V), k " & (2 * k90).ToString("0.000", CultureInfo.CurrentCulture)}
            ElseIf base Is Nothing Then
                Dim thicknesses = setup.Material.Tables.Where(Function(x) BystronicData.Same(x.DieWidth, v)).Select(Function(x) x.Thickness).Distinct().OrderBy(Function(x) x).ToList()
                base = New BendValue With {.Deduction = ModelDeduction(90, ri, familyK, t), .Source = BendSource.Formula, .Detail = "ri " & Fmt(ri) & ", k " & familyK.ToString("0.00", CultureInfo.CurrentCulture)}
                If Not PressBrakeMachine.UsesBySoft(setup.Machine) Then
                    tableWarnings.Add("Valitud pingi paindetabelis puudub sobiv rida. Pinnalaotus on arvutuslik hinnang.")
                ElseIf setup.Material.Tables.Count = 0 Then
                    base.Detail = "BySofti üldkõver, " & base.Detail
                    tableWarnings.Add(setup.Material.Name & " on BySofti üldkõver ilma tabelita: arvutatud valemiga, mis kordab BySofti programme (90° juures tüüpiline vahe 0,15 mm, suurim umbes 1–2 mm paksul lehel).")
                Else
                tableWarnings.Add("Bystronicu tabelis puudub " & setup.Material.Name & " " & Fmt(t) & " mm V" & Fmt(v) & If(thicknesses.Count > 0, " (selle V-ga paksused: " & String.Join(", ", thicknesses.Select(AddressOf Fmt)) & " mm; väljaspool tabelit ei ekstrapoleerita)", "") & "; arvutatud valemiga. Kontrolli proovipainutusega.")
                End If
                k90 = familyK
            Else
                tableSet = base.TableSet
                If tableSet IsNot Nothing Then tableRadius = Math.Max(familyC * v, tableSet.PunchRadius)
                ' Valitud templi raadius erineb tabeli omast ja on loomulikust raadiusest suurem: siseraadius järgib templit, mahaarvamine
                ' arvutatakse tabeli k-ga ümber. Ühe reaga (masina genereeritud) tabelitel seda ei tehta: need ei järgi seda reeglit.
                Dim adjustPunch = tableSet IsNot Nothing AndAlso tableSet.Entries.Count >= 4 AndAlso Math.Abs(ri - tableRadius) > 0.01
                If tableSet IsNot Nothing AndAlso Not adjustPunch Then ri = tableRadius
                If tableSet Is Nothing Then tableRadius = ri
                k90 = ((2 * (tableRadius + t) - base.Deduction) * 2 / Math.PI - tableRadius) / t
                If adjustPunch Then
                    Dim adjusted = ModelDeduction(90, ri, k90, t)
                    tableWarnings.Add("Mahaarvamine on templi raadiuse järgi ümber arvutatud: tabel " & Fmt(base.Deduction) & " → " & Fmt(adjusted) & " mm (siseraadius " & Fmt(tableRadius) & " → " & Fmt(ri) & " mm).")
                    base = New BendValue With {.Deduction = adjusted, .Source = base.Source, .Detail = base.Detail, .TableSet = tableSet}
                End If
            End If
            result.KFactor = k90
            ' Tabel, millel 90° rida puudub (nt ainult rullimise nurgad), kõlbab siiski teiste nurkade jaoks.
            Dim angleSet = tableSet
            If angleSet Is Nothing AndAlso din Is Nothing AndAlso PressBrakeMachine.UsesBySoft(setup.Machine) Then angleSet = setup.Material.Tables.Where(Function(x) BystronicData.Same(x.Thickness, t, 0.001) AndAlso BystronicData.Same(x.DieWidth, v) AndAlso BystronicData.Same(x.PunchRadius, rp)).OrderBy(Function(x) Math.Abs(x.DieRadius - setup.Die.OpeningRadius)).FirstOrDefault()
            Dim angleSetNearTool = tableSet Is Nothing AndAlso angleSet IsNot Nothing AndAlso Not BystronicData.Same(angleSet.DieRadius, setup.Die.OpeningRadius)
            ' Sama nurga mõõtmised on eelistatud. Puuduval nurgal saab 90° mõõtmist kasutada k-teguri kaudu.
            Dim derived = If(verified Is Nothing, Nothing, verified.DerivedDeduction(setup))
            Dim kVerified = If(derived Is Nothing, Double.NaN, ((2 * (ri + t) - derived.Deduction) * 2 / Math.PI - ri) / t)
            Dim kVerifiedUsable = kVerified >= 0.2 AndAlso kVerified <= 0.6
            Dim measuredByAngle As New Dictionary(Of Double, BendValue) From {{90, derived}}
            Dim tableValues(n - 1) As BendValue, bends(n - 1) As BendValue
            Dim angleWarnings As New List(Of String)
            Dim hasCustomSetting = False
            For i = 0 To n - 1
                Dim beta = angles(i)
                Dim straight = Math.Abs(beta - 90) < 0.001
                Dim tableValue As BendValue
                Dim press = PressTable.Find(setup.Machine, setup.Material.Name, t, v, setup.Die.OpeningRadius, rp, beta)
                If straight Then
                    tableValue = New BendValue With {.Deduction = base.Deduction, .Source = base.Source, .Detail = base.Detail, .TableSet = tableSet}
                ElseIf press IsNot Nothing Then
                    tableValue = New BendValue With {.Deduction = press.Deduction, .Source = BendSource.PressTable,
                        .Detail = If(String.IsNullOrWhiteSpace(setup.Machine), PressBrakeMachine.Xpert320Name, setup.Machine) & " · " & press.ToString() & " · " & Fmt(beta) & "°"}
                Else
                    Dim label = "Paine " & (i + 1).ToString(CultureInfo.InvariantCulture)
                    Dim exactRow = False
                    Dim k = If(angleSet Is Nothing, Double.NaN, TableK(angleSet, beta, tableRadius, t, label, angleWarnings, exactRow))
                    If angleSetNearTool AndAlso Not Double.IsNaN(k) Then
                        angleWarnings.Add("Täpne tööriist puudub nurgatabelis: matriitsi õlaraadius tabelis r" & Fmt(angleSet.DieRadius) & " mm (valitud r" & Fmt(setup.Die.OpeningRadius) & " mm).")
                    End If
                    If Double.IsNaN(k) Then
                        tableValue = New BendValue With {.Deduction = ModelDeduction(beta, ri, k90, t), .Source = If(base.Source = BendSource.Formula, BendSource.Formula, BendSource.GeometricModel), .Detail = "ri " & Fmt(ri) & ", k " & k90.ToString("0.00", CultureInfo.CurrentCulture) & " (" & base.Detail & ")"}
                    ElseIf exactRow AndAlso Math.Abs(ri - tableRadius) <= 0.01 Then
                        ' Pingi tabelis on ainult 90° read: muu nurga rida on BySofti tabelist.
                        Dim angleSource = If(tableSet IsNot Nothing AndAlso base.Source <> BendSource.PressTable, base.Source, If(angleSetNearTool, BendSource.TableNearTool, BendSource.TableExact))
                        tableValue = New BendValue With {.Deduction = angleSet.DeltaXAt(180 - beta).Value, .Source = angleSource, .Detail = setup.Material.Name & " " & angleSet.ToString() & ", " & Fmt(beta) & "° rida", .TableSet = angleSet}
                    Else
                        tableValue = New BendValue With {.Deduction = ModelDeduction(beta, ri, k, t), .Source = BendSource.GeometricModel, .Detail = setup.Material.Name & " " & angleSet.ToString() & ", " & Fmt(beta) & "° tabeli ridade vahelt (k " & k.ToString("0.00", CultureInfo.CurrentCulture) & ")", .TableSet = angleSet}
                    End If
                End If
                tableValue.BendAngle = beta
                tableValues(i) = tableValue
                Dim chosen = tableValue
                Dim custom = press IsNot Nothing AndAlso press.IsCustom
                hasCustomSetting = hasCustomSetting OrElse custom
                ' Käsitsi lisatud pingi tabeli rida käib kõigest muust (ka kinnitatud mõõtudest) üle. Hoiatus käib alati kaasa,
                ' et vigane rida ei jääks märkamatult pinnalaotust muutma (kasutaja juhtum 08.12.2026).
                If custom Then angleWarnings.Add(CustomRowWarning(setup, press, beta, straight, angleSet))
                If Not custom AndAlso verified IsNot Nothing Then
                    Dim measured As BendValue = Nothing
                    Dim angleKey = If(straight, 90.0, beta)
                    If Not measuredByAngle.TryGetValue(angleKey, measured) Then
                        measured = verified.DerivedDeduction(setup, angleKey)
                        measuredByAngle.Add(angleKey, measured)
                    End If
                    If measured IsNot Nothing Then
                        chosen = New BendValue With {.Deduction = measured.Deduction, .Source = BendSource.VerifiedRecords, .Detail = measured.Detail, .BendAngle = beta}
                        If measured.Detail.Contains("vahemik") AndAlso verified.Spread(setup, angleKey) > 0.3 Then
                            angleWarnings.Add(Fmt(beta) & "° kinnitatud tulemused erinevad üle 0,3 mm painde kohta. " & measured.Detail & ".")
                        End If
                    ElseIf derived IsNot Nothing AndAlso kVerifiedUsable Then
                        ' Kinnituse ja tabeli vahe 90° juures kantakse k-teguri kaudu teisele nurgale.
                        Dim kHere = ((2 * (ri + t) * Math.Tan(Radians(beta) / 2) - tableValue.Deduction) / Radians(beta) - ri) / t
                        chosen = New BendValue With {.Deduction = ModelDeduction(beta, ri, kHere + (kVerified - k90), t), .Source = BendSource.VerifiedCorrected, .Detail = derived.Detail, .BendAngle = beta}
                    ElseIf derived IsNot Nothing Then
                        angleWarnings.Add("90° kinnitust ei saanud teisele nurgale üle kanda (k-tegur " & kVerified.ToString("0.00", CultureInfo.CurrentCulture) & "). Mudel kasutab selle nurga tabeliväärtust.")
                    End If
                End If
                bends(i) = chosen
            Next
            ' Sama detail kinnitatud: pinnalaotus kinnitusest, mahaarvamine jagatakse painete vahel tabeli väärtuste suhtes.
            If allowPartMatch AndAlso verified IsNot Nothing Then
                Dim signedAngles = angles.Select(Function(angle, i) If(result.Ups(i), angle, -angle)).ToArray()
                Dim match = verified.FindPart(setup, result.OuterSegments, signedAngles)
                If match IsNot Nothing Then
                    result.VerifiedMatch = match
                    Dim total = match.OuterSegments().Sum() - match.FlatLength
                    Dim estimatedTotal = bends.Sum(Function(x) x.Deduction)
                    Dim detail = match.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) & If(String.IsNullOrWhiteSpace(match.Who), "", " (" & match.Who & ")")
                    For i = 0 To n - 1
                        bends(i) = New BendValue With {.Deduction = If(estimatedTotal > 0, bends(i).Deduction * total / estimatedTotal, total / n), .Source = BendSource.VerifiedPart, .Detail = detail, .BendAngle = angles(i)}
                    Next
                End If
            End If
            If result.VerifiedMatch Is Nothing AndAlso derived Is Nothing AndAlso Not hasCustomSetting Then
                Dim calibration = BendRules.Active.SymmetricU90Deduction(setup, result)
                If calibration IsNot Nothing Then
                    Dim detail = If(String.IsNullOrWhiteSpace(calibration.Note), "Kaks 90° painet", calibration.Note)
                    For i = 0 To n - 1
                        bends(i) = New BendValue With {.Deduction = calibration.Value1, .Source = BendSource.WorkshopProfile, .Detail = detail, .BendAngle = angles(i)}
                    Next
                End If
            End If
            Dim usesVerified = bends.Any(Function(b) b.Source = BendSource.VerifiedPart OrElse b.Source = BendSource.VerifiedRecords OrElse b.Source = BendSource.VerifiedCorrected OrElse b.Source = BendSource.WorkshopProfile)
            If usesVerified Then
                Dim worst = Enumerable.Range(0, n).OrderByDescending(Function(i) Math.Abs(bends(i).Deduction - tableValues(i).Deduction)).First()
                If Math.Abs(bends(worst).Deduction - tableValues(worst).Deduction) > 0.3 Then result.Warnings.Add("Kinnitus erineb tabelist " & Fmt(bends(worst).Deduction - tableValues(worst).Deduction) & " mm painde kohta (" & SourceText(tableValues(worst).Source) & " " & Fmt(tableValues(worst).Deduction) & ").")
            ElseIf (base.Source <> BendSource.Formula OrElse bends.Any(Function(b) b.Source = BendSource.Formula)) AndAlso
                Not bends.All(Function(b) b.Source = BendSource.PressTable) Then
                ' Kõik painded pingi tabelist (nt Xpert 320 mõõdetud 38° rida): 90° BySofti alusrea hoiatused ei puuduta tulemust.
                result.Warnings.AddRange(tableWarnings)
            End If
            result.Warnings.AddRange(angleWarnings.Distinct())
            ' Joonestajale: selle seadistuse (materjal, t, tööriistad, pink) 90° tabeliväärtus (BySoft, pingi tabel või valem) erineb
            ' kinnitatud mõõdust (kinnitatud.csv mediaan) üle 0,3 mm painde kohta → üks hoiatus seadistuse kohta, et joonestaja teaks, millist
            ' arvu mitte usaldada (nt joonise PL, mis on tehtud BySofti tabeliga). Asendab üldise „Kinnitus erineb tabelist“ hoiatuse.
            Dim tableWarning = ConfirmedGapWarning(setup, verified, base, bends, angles)
            If tableWarning IsNot Nothing Then
                result.Warnings.RemoveAll(Function(w) w.StartsWith("Kinnitus erineb tabelist", StringComparison.Ordinal))
                If Not result.Warnings.Contains(tableWarning) Then result.Warnings.Add(tableWarning)
            End If
            result.Bends = bends : result.TableValues = tableValues
            result.Value = bends(0) : result.TableValue = tableValues(0)
            result.FlatLength = sumOuter - bends.Sum(Function(b) b.Deduction)
            ' Painde joon on painde tsooni keskel: x_i = Σ välismõõdud (0…i) − Σ BD (0…i−1) − BD_i/2.
            Dim lines(n - 1) As Double
            Dim running = 0.0, deducted = 0.0
            For i = 0 To n - 1
                running += result.OuterSegments(i)
                lines(i) = running - deducted - bends(i).Deduction / 2
                deducted += bends(i).Deduction
            Next
            result.BendLines = lines
            ' Praktilised kontrollid. Lühim äär matriitsil: V / (2·cos(β/2)) (90° → 0,71·V).
            For i = 0 To result.OuterSegments.Length - 1
                Dim setbacks = If(i > 0, result.SetbackAt(i - 1), 0) + If(i < n, result.SetbackAt(i), 0)
                Dim sharpest = Math.Max(If(i > 0, angles(i - 1), 0), If(i < n, angles(i), 0))
                Dim minFlange = v / (2 * Math.Cos(Radians(Math.Min(sharpest, 170)) / 2))
                If result.OuterSegments(i) - setbacks <= 0 Then
                    result.Warnings.Add("Äär " & (i + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(result.OuterSegments(i)) & " mm) on lühem kui painderaadiused (" & Fmt(setbacks) & " mm): sellist profiili ei saa nende tööriistadega painutada.")
                ElseIf result.OuterSegments(i) < minFlange Then
                    result.Warnings.Add("Äär " & (i + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(result.OuterSegments(i)) & " mm välismõõt) võib olla matriitsi V" & Fmt(v) & " jaoks liiga lühike (soovitus ≥ " & Fmt(minFlange) & " mm).")
                End If
            Next
            If v < 5 * t OrElse v > 14 * t Then result.Warnings.Add("Matriits V" & Fmt(v) & " on paksusele " & Fmt(t) & " mm ebatavaline (tavaliselt V ≈ 6…12 × t).")
            If angles.Any(Function(a) a > 150) Then result.Warnings.Add("Üle 150° painde korral kasvab mõõt virtuaalse teravnurgani väga kiiresti; kontrolli, kuidas joonisel mõõt on antud.")
            ' Tööriista väikseim lubatud sisenurk.
            Dim sharpestIncluded = 180 - angles.Max()
            If setup.Die.MinBendAngle > 0 AndAlso sharpestIncluded < setup.Die.MinBendAngle - 0.01 Then result.Warnings.Add("Matriits " & setup.Die.Name & " lubab sisenurka alates " & Fmt(setup.Die.MinBendAngle) & "° (paine kuni " & Fmt(180 - setup.Die.MinBendAngle) & "°); profiilis on teravam paine.")
            If setup.Punch.MinBendAngle > 0 AndAlso sharpestIncluded < setup.Punch.MinBendAngle - 0.01 Then result.Warnings.Add("Tempel " & setup.Punch.Name & " lubab sisenurka alates " & Fmt(setup.Punch.MinBendAngle) & "° (paine kuni " & Fmt(180 - setup.Punch.MinBendAngle) & "°); profiilis on teravam paine.")
            ' Painutusjõud nagu BySoft (PressForce ettevõtte programmides): F [t/m] = 0,1631·Rm·t²/V (= 1,6·Rm·t²/V kN/m), nurgast sõltumata.
            If setup.Material.TensileStrength > 0 Then result.TonsPerMetre = ForceFactor * setup.Material.TensileStrength * t * t / v
            Return result
        End Function
    End Module
End Namespace
