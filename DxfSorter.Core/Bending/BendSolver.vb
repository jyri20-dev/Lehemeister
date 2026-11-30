Namespace Bending

    ' Tundmatu ääre lahendamine kogupikkusest: tabelis on ühe ääre pikkuseks "x" ja kasutaja annab painutatud detaili kogupikkuse
    ' (välisgabariit mõõdetuna piki x-äärt). Otsitakse x, mille korral painutatud ristlõike ulatus selles suunas võrdub kogupikkusega.
    ' Ristlõige tuleb samast BendGeometry.BuildProfile-ist, mida näitab 3D-vaade (siseraadius seadistuse järgi).
    Public Module BendSolver
        Public Const UnknownMark As String = "x"

        Public Function IsUnknown(text As String) As Boolean
            Return String.Equals(If(text, "").Trim(), UnknownMark, StringComparison.OrdinalIgnoreCase)
        End Function

        ' "Sirgelt" mõõdetud kaldäär: joonisel on antud ääre projektsioon naaberääre suunas (nt astme horisontaalne samm), mitte kaldääre
        ' enda pikkus. Välismõõtude murdjoonel (teravate nurkadeni) on tegelik pikkus = projektsioon / cos(nurk naaberäärega).
        Public Const MaxProjectionAngle As Double = 85

        Public Function FromProjection(projected As Double, bendAngle As Double) As Double
            If Not (projected > 0) Then Throw New FormatException("Sirgelt mõõt peab olema nullist suurem.")
            If Not (bendAngle >= 1 AndAlso bendAngle <= MaxProjectionAngle) Then Throw New FormatException("Sirgelt mõõtu saab kasutada, kui äär on naaberääre suhtes kuni " & MaxProjectionAngle.ToString("0") & "° all (praegu " & bendAngle.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & "°). Sisesta ääre tegelik pikkus.")
            Return Math.Round(projected / Math.Cos(bendAngle * Math.PI / 180), 3)
        End Function

        ' Painutatud detaili välisgabariit piki äärt flangeIndex (mm).
        Public Function Extent(result As FlatResult, flangeIndex As Integer) As Double
            Dim profile = BendGeometry.BuildProfile(result)
            Dim segment = profile.SegmentFlange.IndexOf(flangeIndex)
            If segment < 0 Then Throw New ArgumentException("Äär " & (flangeIndex + 1).ToString() & " puudub.")
            Dim dx = profile.FaceA(segment + 1).X - profile.FaceA(segment).X, dy = profile.FaceA(segment + 1).Y - profile.FaceA(segment).Y
            Dim length = Math.Sqrt(dx * dx + dy * dy)
            If length < 0.000000001 Then Throw New ArgumentException("Ääre suunda ei saa määrata.")
            dx /= length : dy /= length
            Dim low = Double.MaxValue, high = Double.MinValue
            For Each point In profile.FaceA.Concat(profile.FaceB)
                Dim along = point.X * dx + point.Y * dy
                low = Math.Min(low, along) : high = Math.Max(high, along)
            Next
            Return high - low
        End Function

        ' Tagastab ääre unknownIndex pikkuse sisestatud mõõdu liigis (välis- või sisemõõt, nagu teised read). flanges(unknownIndex).Length
        ' väärtust ei kasutata. Viskab FormatException-i selge tekstiga, kui lahendit ei ole.
        Public Function Solve(flanges As IList(Of BendFlange), unknownIndex As Integer, totalLength As Double, mode As DimensionMode, setup As BendSetup, Optional verified As VerifiedBends = Nothing) As Double
            If flanges Is Nothing OrElse unknownIndex < 0 OrElse unknownIndex >= flanges.Count Then Throw New ArgumentException("Tundmatu äär puudub.")
            If Not (totalLength > 0) Then Throw New FormatException("Sisesta kogupikkus (detaili välisgabariit piki x-äärt), et x välja arvutada.")
            Dim measure = Function(candidate As Double) As Double
                              Dim trial = flanges.Select(Function(f, i) New BendFlange With {.Length = If(i = unknownIndex, candidate, f.Length), .BendAngle = f.BendAngle, .Up = f.Up}).ToList()
                              Return Extent(BendCalculator.Calculate(trial, mode, setup, verified), unknownIndex)
                          End Function
            ' Väikseim mõeldav äär: nii lühike, et sirget osa peaaegu ei jää (BuildProfile hoiab sirge osa ≥ 0,01 mm).
            Dim low = 0.01, high = Math.Max(totalLength * 2, 10)
            Dim smallest = measure(low)
            If smallest > totalLength + 0.005 Then Throw New FormatException("Kogupikkus " & totalLength.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & " mm on väiksem kui ülejäänud detail selles suunas (" & smallest.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & " mm). Kontrolli mõõte või seda, millisel real x on.")
            If measure(high) < totalLength Then Throw New FormatException("Kogupikkust ei saa selle ääre pikendamisega saavutada: x-äär ei ulatu detaili servani selles suunas.")
            ' Ulatus on x-i suhtes mittekahanev: poolitamine.
            For iteration = 1 To 60
                Dim middle = (low + high) / 2
                If measure(middle) < totalLength Then low = middle Else high = middle
                If high - low < 0.0005 Then Exit For
            Next
            Dim solved = Math.Round((low + high) / 2, 2)
            If Math.Abs(measure(solved) - totalLength) > 0.02 Then Throw New FormatException("x-i ei saa määrata: selle ääre pikkus ei mõjuta kogupikkust (detaili serv selles suunas on mõne teise ääre küljes).")
            Return solved
        End Function
    End Module
End Namespace
