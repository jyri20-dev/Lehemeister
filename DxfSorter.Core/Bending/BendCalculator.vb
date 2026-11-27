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
    End Enum

    Public Class BendSetup
        Public Property Material As BendMaterial
        Public Property Thickness As Double
        Public Property Die As DieTool
        Public Property Punch As PunchTool
        Public Property Angle As Double = 90
    End Class

    Public Class BendValue
        Public Property Deduction As Double
        Public Property Source As BendSource
        Public Property Detail As String = ""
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

        Public ReadOnly Property BendCount As Integer
            Get
                Return If(OuterSegments Is Nothing, 0, OuterSegments.Length - 1)
            End Get
        End Property
    End Class

    ' Painde kontroll: pinnalaotus = välismõõtude summa − Σ mahaarvamine (Bystronicu DeltaX). Eelistus: operaatori kinnitatud sama detail →
    ' kinnitatud tulemuste mediaan (sama materjal, paksus, matriits, tempel) → Bystronicu tabel täpselt → tabel lähima tööriista raadiusega →
    ' paksuse järgi interpoleeritud → valem (DIN 6935, ri ≈ V/6). Ekstrapoleerimist ei tehta; iga mitte-täpse väärtusega tuleb hoiatus.
    Public Module BendCalculator
        Public Const FormulaKFactor As Double = 0.44
        Public Const FormulaRadiusOverV As Double = 1.0 / 6.0

        Public Function SourceText(source As BendSource) As String
            Select Case source
                Case BendSource.VerifiedPart : Return "operaatori kinnitus (sama detail)"
                Case BendSource.VerifiedRecords : Return "operaatorite kinnitused"
                Case BendSource.TableExact : Return "Bystronicu tabel"
                Case BendSource.TableNearTool : Return "Bystronicu tabel (lähim tööriist)"
                Case BendSource.TableInterpolated : Return "Bystronicu tabel (interpoleeritud)"
                Case Else : Return "valem (DIN 6935)"
            End Select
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
            If Math.Abs(setup.Angle - 90) > 0.001 Then Return "Praegu on toetatud ainult 90° painded."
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

        ' DIN 6935 (90°): BD = 2(ri + t) − π/2·(ri + k·t).
        Public Function FormulaDeduction(thickness As Double, dieWidth As Double, Optional angle As Double = 90) As Double
            Dim ri = FormulaRadiusOverV * dieWidth
            Dim phi = (180 - angle) * Math.PI / 180
            Return 2 * (ri + thickness) * Math.Tan(phi / 2) - phi * (ri + FormulaKFactor * thickness)
        End Function

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ' Bystronicu tabelist; Nothing, kui sobivat tabelit ega interpolatsiooni ei ole.
        Public Function TableDeduction(setup As BendSetup, warnings As List(Of String)) As BendValue
            Dim material = setup.Material, t = setup.Thickness, v = setup.Die.OpeningWidth, rd = setup.Die.OpeningRadius, rp = setup.Punch.Radius, angle = setup.Angle
            Dim withAngle = material.Tables.Where(Function(x) x.DeltaXAt(angle).HasValue).ToList()
            Dim sameV = withAngle.Where(Function(x) BystronicData.Same(x.DieWidth, v)).ToList()
            Dim exactT = sameV.Where(Function(x) BystronicData.Same(x.Thickness, t, 0.001)).ToList()
            ' 1. Täpne: t, V, matriitsi raadius ja templi raadius.
            Dim exact = exactT.FirstOrDefault(Function(x) BystronicData.Same(x.DieRadius, rd) AndAlso BystronicData.Same(x.PunchRadius, rp))
            If exact IsNot Nothing Then Return New BendValue With {.Deduction = exact.DeltaXAt(angle).Value, .Source = BendSource.TableExact, .Detail = material.Name & " " & exact.ToString()}
            ' 1b. Sama t, V ja templi raadius, matriitsi raadius erineb (nt tabel r1, matriits r0,5): mõju pinnalaotusele on väike, hoiatust ei anta.
            Dim samePunch = exactT.Where(Function(x) BystronicData.Same(x.PunchRadius, rp)).OrderBy(Function(x) Math.Abs(x.DieRadius - rd)).FirstOrDefault()
            If samePunch IsNot Nothing Then Return New BendValue With {.Deduction = samePunch.DeltaXAt(angle).Value, .Source = BendSource.TableExact, .Detail = material.Name & " " & samePunch.ToString() & " (matriitsi raadius tabelis r" & Fmt(samePunch.DieRadius) & ")"}
            ' 2. Sama t ja V, lähim templi raadius.
            If exactT.Count > 0 Then
                Dim near = exactT.OrderBy(Function(x) Math.Abs(x.PunchRadius - rp)).ThenBy(Function(x) Math.Abs(x.DieRadius - rd)).First()
                Dim parts As New List(Of String)
                If Not BystronicData.Same(near.PunchRadius, rp) Then parts.Add("templi raadius tabelis r" & Fmt(near.PunchRadius) & " (valitud r" & Fmt(rp) & ")")
                If Not BystronicData.Same(near.DieRadius, rd) Then parts.Add("matriitsi raadius tabelis r" & Fmt(near.DieRadius) & " (valitud r" & Fmt(rd) & ")")
                warnings.Add("Tabelis puudub täpne tööriist: " & String.Join(", ", parts) & ".")
                Return New BendValue With {.Deduction = near.DeltaXAt(angle).Value, .Source = BendSource.TableNearTool, .Detail = material.Name & " " & near.ToString()}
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
                Return New BendValue With {.Deduction = value, .Source = BendSource.TableInterpolated, .Detail = material.Name & " " & below.ToString() & " ↔ " & above.ToString()}
            End If
            Return Nothing
        End Function

        Public Function Calculate(segments As IList(Of Double), mode As DimensionMode, setup As BendSetup, Optional verified As VerifiedBends = Nothing) As FlatResult
            Dim problem = Validate(segments, setup)
            If problem IsNot Nothing Then Throw New ArgumentException(problem)
            Dim result As New FlatResult With {.OuterSegments = ToOuter(segments, mode, setup.Thickness)}
            Dim n = result.BendCount
            Dim sumOuter = result.OuterSegments.Sum()
            ' Bystronicu tabel või valem (alati arvutatakse, võrdluseks).
            Dim tableWarnings As New List(Of String)
            Dim table = TableDeduction(setup, tableWarnings)
            If table Is Nothing Then
                Dim thicknesses = setup.Material.Tables.Where(Function(x) BystronicData.Same(x.DieWidth, setup.Die.OpeningWidth)).Select(Function(x) x.Thickness).Distinct().OrderBy(Function(x) x).ToList()
                table = New BendValue With {.Deduction = FormulaDeduction(setup.Thickness, setup.Die.OpeningWidth, setup.Angle), .Source = BendSource.Formula, .Detail = "ri ≈ V/6, k = " & FormulaKFactor.ToString(CultureInfo.CurrentCulture)}
                tableWarnings.Add("Bystronicu tabelis puudub " & setup.Material.Name & " " & Fmt(setup.Thickness) & " mm V" & Fmt(setup.Die.OpeningWidth) & If(thicknesses.Count > 0, " (selle V-ga paksused: " & String.Join(", ", thicknesses.Select(AddressOf Fmt)) & " mm; väljaspool tabelit ei ekstrapoleerita)", "") & "; arvutatud valemiga. Kontrolli proovipainutusega.")
            End If
            result.TableValue = table
            ' Operaatori kinnitused eelistatud.
            Dim chosen = table
            If verified IsNot Nothing Then
                Dim match = verified.FindPart(setup, result.OuterSegments)
                If match IsNot Nothing Then
                    result.VerifiedMatch = match
                    chosen = New BendValue With {.Deduction = (sumOuter - match.FlatLength) / n, .Source = BendSource.VerifiedPart, .Detail = match.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) & If(String.IsNullOrWhiteSpace(match.Who), "", " (" & match.Who & ")")}
                Else
                    Dim derived = verified.DerivedDeduction(setup)
                    If derived IsNot Nothing Then
                        chosen = derived
                        If derived.Detail.Contains("vahemik") AndAlso verified.Spread(setup) > 0.3 Then result.Warnings.Add("Kinnitatud tulemused erinevad üle 0,3 mm painde kohta: " & derived.Detail & ".")
                    End If
                End If
            End If
            If chosen.Source = BendSource.VerifiedPart OrElse chosen.Source = BendSource.VerifiedRecords Then
                If Math.Abs(chosen.Deduction - table.Deduction) > 0.3 Then result.Warnings.Add("Kinnitus erineb tabelist " & Fmt(chosen.Deduction - table.Deduction) & " mm painde kohta (" & SourceText(table.Source) & " " & Fmt(table.Deduction) & ").")
            Else
                result.Warnings.AddRange(tableWarnings)
            End If
            result.Value = chosen
            result.FlatLength = If(result.VerifiedMatch IsNot Nothing, result.VerifiedMatch.FlatLength, sumOuter - n * chosen.Deduction)
            ' Painde joon on painde tsooni keskel: x_i = Σ välismõõdud (0…i) − i·BD − BD/2.
            Dim lines(n - 1) As Double
            Dim running = 0.0
            For i = 0 To n - 1
                running += result.OuterSegments(i)
                lines(i) = running - i * chosen.Deduction - chosen.Deduction / 2
            Next
            result.BendLines = lines
            ' Praktilised kontrollid.
            Dim v = setup.Die.OpeningWidth
            Dim minFlange = 0.7 * v
            For i = 0 To result.OuterSegments.Length - 1
                If result.OuterSegments(i) < minFlange Then result.Warnings.Add("Äär " & (i + 1).ToString(CultureInfo.InvariantCulture) & " (" & Fmt(result.OuterSegments(i)) & " mm välismõõt) võib olla matriitsi V" & Fmt(v) & " jaoks liiga lühike (soovitus ≥ " & Fmt(minFlange) & " mm).")
            Next
            If v < 5 * setup.Thickness OrElse v > 14 * setup.Thickness Then result.Warnings.Add("Matriits V" & Fmt(v) & " on paksusele " & Fmt(setup.Thickness) & " mm ebatavaline (tavaliselt V ≈ 6…12 × t).")
            Return result
        End Function
    End Module
End Namespace
