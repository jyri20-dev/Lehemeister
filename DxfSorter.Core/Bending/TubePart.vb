Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    Public Enum TubeShape
        Round
        Box
    End Enum

    Public Enum TubeEndKind
        ''' <summary>Ots täisnurga all.</summary>
        Straight
        ''' <summary>Tasapinnaline kaldlõige (geering).</summary>
        Miter
        ''' <summary>Sadul: ots istub vastu teist ümartoru.</summary>
        Saddle
    End Enum

    ''' <summary>Toru ots. Turn on suund ümber toru telje kraadides: 0 = +Y, 90 = +Z (üles).</summary>
    Public Class TubeEnd
        Public Property Kind As TubeEndKind = TubeEndKind.Straight
        ''' <summary>Kaldlõige: nurk otse lõike suhtes (45 = geering). Lühem külg on Turn-suunas.</summary>
        Public Property Angle As Double
        Public Property Turn As Double = 90
        ''' <summary>Sadul: teise toru välisläbimõõt, nurk telgede vahel (90 = risti; teine toru kaldub Turn-suunas) ja telje nihe kõrvale.</summary>
        Public Property MateDiameter As Double
        Public Property MateAngle As Double = 90
        Public Property MateOffset As Double

        Public Function Copy() As TubeEnd
            Return DirectCast(MemberwiseClone(), TubeEnd)
        End Function
    End Class

    Public Enum TubeHoleKind
        Round
        Slot
        Square
    End Enum

    ''' <summary>Ava toru seinas: puuritud sirgelt suunas Turn (ümber telje, kraadides), risti toru teljega.</summary>
    Public Class TubeHole
        Public Property Kind As TubeHoleKind
        ''' <summary>Ava keskkoht toru algusest (pikim serv).</summary>
        Public Property X As Double
        Public Property Turn As Double = 90
        ''' <summary>Nihe toru teljest kõrvale (nelikanttorul seina keskjoonest).</summary>
        Public Property Offset As Double
        ''' <summary>Mõõt piki toru; ümaral aval läbimõõt.</summary>
        Public Property Length As Double
        ''' <summary>Mõõt risti toruga (pikkava laius, nelinurkse ava kõrgus).</summary>
        Public Property Width As Double
        ''' <summary>Läbi mõlema seina.</summary>
        Public Property Through As Boolean

        Public Function Copy() As TubeHole
            Return DirectCast(MemberwiseClone(), TubeHole)
        End Function
    End Class

    ''' <summary>
    ''' 1.43.0 (Jüri 25.12.2026: "oleks ka toru joonistamis võimalus see on küll 3d oma"): toru kirjeldus – ristlõige, pikkus, otste lõiked ja
    ''' avad. Kõik muu (STEP-tahkis, välispinna laotus, mass) arvutatakse siit (TubeSolid, TubeSpread). Telg on X, algus x = 0; pikkus on
    ''' üldpikkus pikima serva järgi. Kujundust, mis ei ole teostatav (ava ulatub otsa või teise avasse, sadula vastastoru on kitsam kui
    ''' toru), ei parandata: Problem ütleb, mis on valesti.
    ''' </summary>
    Public Class TubePart
        Public Property Shape As TubeShape
        ''' <summary>Laius Y-suunas; ümartorul välisläbimõõt.</summary>
        Public Property Width As Double
        ''' <summary>Kõrgus Z-suunas; ümartorul sama mis Width.</summary>
        Public Property Height As Double
        Public Property Thickness As Double
        ''' <summary>Nelikanttoru välisnurga raadius.</summary>
        Public Property Corner As Double
        Public Property Length As Double
        Public Property StartCut As New TubeEnd
        Public Property EndCut As New TubeEnd
        Public Property Holes As New List(Of TubeHole)

        ''' <summary>Vähim vahe ava ja otsa või teise ava vahel.</summary>
        Public Const LeastBridge As Double = 0.5
        ''' <summary>Vähim nurgaraadius (pressitud terava nurgaga toru).</summary>
        Public Const LeastCorner As Double = 0.1

        Public Shared Function Round(diameter As Double, thickness As Double, length As Double) As TubePart
            Return New TubePart With {.Shape = TubeShape.Round, .Width = diameter, .Height = diameter, .Thickness = thickness, .Length = length}
        End Function

        Public Shared Function Box(width As Double, height As Double, thickness As Double, length As Double, Optional corner As Double = Double.NaN) As TubePart
            Return New TubePart With {.Shape = TubeShape.Box, .Width = width, .Height = height, .Thickness = thickness, .Length = length,
                                      .Corner = If(Double.IsNaN(corner), UsualCorner(thickness), corner)}
        End Function

        ''' <summary>Külmvormitud nelikanttoru tavaline välisnurga raadius (EN 10219-2: 2t kuni 6 mm, 2,5t kuni 10 mm, siis 3t).</summary>
        Public Shared Function UsualCorner(thickness As Double) As Double
            Return thickness * If(thickness <= 6, 2, If(thickness <= 10, 2.5, 3))
        End Function

        Public Function Copy() As TubePart
            Dim result = DirectCast(MemberwiseClone(), TubePart)
            result.StartCut = StartCut.Copy() : result.EndCut = EndCut.Copy()
            result.Holes = New List(Of TubeHole)(Holes.Select(Function(hole) hole.Copy()))
            Return result
        End Function

        Public ReadOnly Property Name As String
            Get
                Dim f = Function(value As Double) value.ToString("0.##", CultureInfo.CurrentCulture)
                Return If(Shape = TubeShape.Round, "⌀" & f(Width), f(Width) & "×" & f(Height)) & "×" & f(Thickness)
            End Get
        End Property

        ''' <summary>Miks seda toru teha ei saa; tühi = korras.</summary>
        Public Function Problem() As String
            For Each value In {Width, Height, Thickness, Length}
                If Not (value > 0) OrElse Double.IsInfinity(value) Then Return "Toru mõõdud peavad olema nullist suuremad."
            Next
            If 2 * Thickness >= Math.Min(Width, Height) - 0.01 Then Return "Sein on toru jaoks liiga paks."
            If Shape = TubeShape.Box Then
                If Corner < LeastCorner Then Return "Välisnurga raadius peab olema vähemalt 0,1 mm."
                If 2 * Corner > Math.Min(Width, Height) - 0.1 Then Return "Välisnurga raadius on toru jaoks liiga suur."
            End If
            For Each side In {StartCut, EndCut}
                If side.Kind = TubeEndKind.Miter AndAlso Not (Math.Abs(side.Angle) <= 80) Then Return "Kaldlõike nurk peab olema kuni 80°."
                If side.Kind = TubeEndKind.Saddle Then
                    If Not (side.MateDiameter > 0) Then Return "Sadula jaoks on vaja teise toru läbimõõtu."
                    If Not (side.MateAngle >= 20 AndAlso side.MateAngle <= 160) Then Return "Sadula nurk peab olema 20°…160°."
                    If TubeSection.Reach(Me, side.Turn + 90) + Math.Abs(side.MateOffset) > side.MateDiameter / 2 + 0.0000001 Then Return "Teine toru on sadula jaoks liiga peenike: see peab olema vähemalt sama lai kui see toru."
                End If
            Next
            Dim section = New TubeSection(Me)
            Dim shortest = section.ShortestLength()
            If shortest < 1 Then Return "Otste lõiked saavad toru lühemal küljel kokku: tee toru pikemaks või nurk väiksemaks."
            For index = 0 To Holes.Count - 1
                Dim trouble = section.HoleProblem(index)
                If trouble <> "" Then Return "Toru ava " & (index + 1).ToString(CultureInfo.CurrentCulture) & ": " & trouble
            Next
            Return ""
        End Function

        ' ---- salvestamine tekstina (mudeli küljes ja kontrollides) ----

        Public Function ToText() As String
            Dim n = Function(value As Double) value.ToString("R", CultureInfo.InvariantCulture)
            Dim e = Function(side As TubeEnd) String.Join(" ", CInt(side.Kind), n(side.Angle), n(side.Turn), n(side.MateDiameter), n(side.MateAngle), n(side.MateOffset))
            Dim rows As New List(Of String) From {"toru 1 " & String.Join(" ", CInt(Shape), n(Width), n(Height), n(Thickness), n(Corner), n(Length)), e(StartCut), e(EndCut)}
            rows.AddRange(Holes.Select(Function(hole) String.Join(" ", CInt(hole.Kind), n(hole.X), n(hole.Turn), n(hole.Offset), n(hole.Length), n(hole.Width), If(hole.Through, "1", "0"))))
            Return String.Join("|", rows)
        End Function

        ''' <summary>Nothing, kui tekst ei ole toru kirjeldus.</summary>
        Public Shared Function FromText(text As String) As TubePart
            If String.IsNullOrEmpty(text) OrElse Not text.StartsWith("toru 1 ", StringComparison.Ordinal) Then Return Nothing
            Try
                Dim rows = text.Split("|"c).Select(Function(row) row.Split(" "c)).ToList()
                Dim n = Function(value As String) Double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)
                Dim e = Function(row As String()) New TubeEnd With {.Kind = CType(Integer.Parse(row(0), CultureInfo.InvariantCulture), TubeEndKind), .Angle = n(row(1)), .Turn = n(row(2)), .MateDiameter = n(row(3)), .MateAngle = n(row(4)), .MateOffset = n(row(5))}
                Dim result As New TubePart With {.Shape = CType(Integer.Parse(rows(0)(2), CultureInfo.InvariantCulture), TubeShape), .Width = n(rows(0)(3)), .Height = n(rows(0)(4)), .Thickness = n(rows(0)(5)),
                                                 .Corner = n(rows(0)(6)), .Length = n(rows(0)(7)), .StartCut = e(rows(1)), .EndCut = e(rows(2))}
                For Each row In rows.Skip(3)
                    result.Holes.Add(New TubeHole With {.Kind = CType(Integer.Parse(row(0), CultureInfo.InvariantCulture), TubeHoleKind), .X = n(row(1)), .Turn = n(row(2)), .Offset = n(row(3)), .Length = n(row(4)), .Width = n(row(5)), .Through = row(6) = "1"})
                Next
                Return result
            Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is OverflowException
                Return Nothing
            End Try
        End Function
    End Class
End Namespace
