Imports System.Globalization
Imports System.Text
Imports System.Text.RegularExpressions
Imports netDxf

Namespace Bending

    ''' <summary>Joonise tekstist (PDF-i nurgatempel ja märkused, DXF-i tekstid) loetud andmed: paksus, lahtilaotuse mõõt,
    ''' materjali tähis, paindenurgad ja -raadiused, avade läbimõõdud, mõõtkava. Tekstist loetu on joonise enda märge,
    ''' mitte arvutus: programm näitab need kasutajale ja täidab nendega lahtrid, kontrollimine jääb kasutajale.</summary>
    Public Class DrawingFacts
        ' Lehtmetalli tükiloend: "PL, 5 x 500 x 120" → paksus 5, lahtilaotus 500 × 120.
        Private Shared ReadOnly PlateRow As New Regex("\bPL[\s,.]*(?<t>\d+(?:[.,]\d+)?)\s*[x×X]\s*(?<a>\d+(?:[.,]\d+)?)\s*[x×X]\s*(?<b>\d+(?:[.,]\d+)?)",
                                                     RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        ' Tükiloendi rida "PL8 767x464.7" (paksus eraldi, siis laotuse mõõt; ORFER-i joonised, 15.12.2026).
        Private Shared ReadOnly PlateSizeRow As New Regex("\bPL\s*(?<t>\d+(?:[.,]\d+)?)\s+(?<a>\d+(?:[.,]\d+)?)\s*[x×X]\s*(?<b>\d+(?:[.,]\d+)?)",
                                                     RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        ' Inventori nurgatempli lahter "Plate 1-467x467" (paksus, siis tooriku mõõt – see ei pruugi olla laotuse mõõt, kasutaja 18.12.2026).
        Private Shared ReadOnly StockRow As New Regex("\bPlate\s+(?<t>\d+(?:[.,]\d+)?)\s*-\s*\d+(?:[.,]\d+)?\s*[x×X]\s*\d+", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        ' 1.13.44: Inventori tükiloendi rida (Andritz): "SHEET EN10029 | 3 A | S235JR EN10025-2 | 480 114.27" → paksus 3 (A = tolerantsiklass),
        ' lahtilaotus 480 × 114,27 (veerud Length ja Width).
        Private Shared ReadOnly SheetRow As New Regex("\bSHEET\s+[^|\r\n]{0,30}\|\s*(?<t>\d+(?:[.,]\d+)?)\s*[A-D]?\s*\|[^|\r\n]{0,60}\|\s*(?<a>\d+(?:[.,]\d+)?)\s+(?<b>\d+(?:[.,]\d+)?)",
                                                     RegexOptions.CultureInvariant)
        ' Paksuse märge t=8 või (Soome/Rootsi materjaliridadel) s= 8.
        Private Shared ReadOnly ThicknessNote As New Regex("\b[ts]\s*=\s*(?<t>\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Private Shared ReadOnly RadiusNote As New Regex("\bR\s?(?<r>\d+(?:[.,]\d+)?)\b", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Private Shared ReadOnly AngleNote As New Regex("(?<a>\d{1,3}(?:[.,]\d+)?)\s*°", RegexOptions.CultureInvariant)
        Private Shared ReadOnly ThruHole As New Regex("(?<d>\d+(?:[.,]\d+)?)\s*(?:THRU|THROUGH)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Private Shared ReadOnly MarkedHole As New Regex("(?:[⌀Ø]|%%[cC])\s?(?<d>\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Private Shared ReadOnly ScaleNote As New Regex("\b1\s*:\s*(?<s>\d+(?:[.,]\d+)?)\b", RegexOptions.CultureInvariant)

        ''' <summary>Lehe paksus mm; NaN, kui joonisel ei olnud.</summary>
        Public Property Thickness As Double = Double.NaN
        ''' <summary>Lahtilaotuse pikkus ja laius mm (tükiloendi reast); NaN, kui ei olnud.</summary>
        Public Property FlatLength As Double = Double.NaN
        Public Property FlatWidth As Double = Double.NaN
        ''' <summary>Materjali tähis joonisel (nt S355J2+N); "" kui ei olnud.</summary>
        Public Property MaterialToken As String = ""
        ''' <summary>Joonise mõõtkava nimetaja (1:3 → 3); NaN, kui ei olnud.</summary>
        Public Property DrawingScale As Double = Double.NaN
        ''' <summary>Joonisel märgitud paindraadiused (R12, R10), suuruse järjekorras.</summary>
        Public ReadOnly Property Radii As New List(Of Double)
        ''' <summary>Joonisel märgitud nurgad kraadides, nii nagu joonisel kirjas (91°, 173°).</summary>
        Public ReadOnly Property Angles As New List(Of Double)
        ''' <summary>Avade läbimõõdud mm ("2 x 11 THRU ALL", "⌀11").</summary>
        Public ReadOnly Property HoleDiameters As New List(Of Double)
        ''' <summary>True: joonisel on sõna DOWN või UP (painde suund).</summary>
        Public Property HasDirectionWords As Boolean
        ''' <summary>True: joonisel on märge lahtilaotuse kohta (FLAT PATTERN).</summary>
        Public Property MentionsFlatPattern As Boolean

        Public ReadOnly Property Any As Boolean
            Get
                Return Double.IsFinite(Thickness) OrElse Double.IsFinite(FlatLength) OrElse MaterialToken <> "" OrElse
                    Radii.Count > 0 OrElse Angles.Count > 0 OrElse HoleDiameters.Count > 0
            End Get
        End Property

        ''' <summary>Joonise andmed ühel real, kasutajale näitamiseks.</summary>
        Public Function Describe() As String
            Dim parts As New List(Of String)
            If Double.IsFinite(Thickness) Then parts.Add("paksus " & Fmt(Thickness) & " mm")
            If Double.IsFinite(FlatLength) AndAlso Double.IsFinite(FlatWidth) Then parts.Add("lahtilaotus " & Fmt(FlatLength) & " × " & Fmt(FlatWidth) & " mm")
            If MaterialToken <> "" Then parts.Add("materjal " & MaterialToken)
            If Radii.Count > 0 Then parts.Add("raadiused R" & String.Join(", R", Radii.Select(AddressOf Fmt)))
            If Angles.Count > 0 Then parts.Add("nurgad " & String.Join("°, ", Angles.Select(AddressOf Fmt)) & "°")
            If HoleDiameters.Count > 0 Then parts.Add("avad ⌀" & String.Join(", ⌀", HoleDiameters.Select(AddressOf Fmt)))
            If Double.IsFinite(DrawingScale) Then parts.Add("mõõtkava 1:" & Fmt(DrawingScale))
            If parts.Count = 0 Then Return "Joonise tekstist andmeid ei leitud."
            Return "Joonise tekstist: " & String.Join(" · ", parts) & "."
        End Function

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        Private Shared Function Number(text As String) As Double
            Dim parsed As Double
            If Double.TryParse(text.Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, parsed) Then Return parsed
            Return Double.NaN
        End Function

        ''' <summary>Joonise enda tekstid ühe stringina: TEXT, MTEXT, mõõtude väärtused ja juhtjoonte sildid.
        ''' Sellest saab lugeda paksuse, materjali ja nurgad ka siis, kui joonise kõrval PDF-i ei ole.</summary>
        Public Shared Function TextFromDocument(document As DxfDocument) As String
            If document Is Nothing Then Return ""
            Dim parts As New StringBuilder()
            For Each item In document.Entities.Texts
                parts.AppendLine(item.Value)
            Next
            For Each item In document.Entities.MTexts
                parts.AppendLine(item.PlainText())
            Next
            For Each item In document.Entities.Dimensions
                ' Mõõdul on kas kasutaja tekst või mõõdetud väärtus; väärtus on joonise ühikutes, mõõtkava ei arvestata.
                If Not String.IsNullOrWhiteSpace(item.UserText) Then
                    parts.AppendLine(item.UserText)
                Else
                    parts.AppendLine(item.Measurement.ToString("0.##", CultureInfo.InvariantCulture))
                End If
            Next
            For Each item In document.Entities.Leaders
                Dim asText = TryCast(item.Annotation, Entities.Text)
                If asText IsNot Nothing Then parts.AppendLine(asText.Value)
                Dim asMText = TryCast(item.Annotation, Entities.MText)
                If asMText IsNot Nothing Then parts.AppendLine(asMText.PlainText())
            Next
            ' CAD-i joonislehel (nt SolidWorksi DWG) on vaated plokkidena: märge t=8 ja tükiloend on ploki sees.
            For Each item In document.Entities.Inserts
                AppendBlockTexts(item, parts, 0)
            Next
            Return parts.ToString()
        End Function

        Private Shared Sub AppendBlockTexts(insert As Entities.Insert, parts As StringBuilder, depth As Integer)
            If insert Is Nothing OrElse depth > 8 Then Return
            For Each entity In insert.Explode()
                Dim asText = TryCast(entity, Entities.Text)
                If asText IsNot Nothing Then parts.AppendLine(asText.Value) : Continue For
                Dim asMText = TryCast(entity, Entities.MText)
                If asMText IsNot Nothing Then parts.AppendLine(asMText.PlainText()) : Continue For
                Dim nested = TryCast(entity, Entities.Insert)
                If nested IsNot Nothing Then AppendBlockTexts(nested, parts, depth + 1)
            Next
            ' Ploki atribuudid (tükiloendi lahtrid on sageli atribuudid).
            For Each attribute In insert.Attributes
                Dim value = Convert.ToString(attribute.Value, CultureInfo.InvariantCulture)
                If Not String.IsNullOrWhiteSpace(value) Then parts.AppendLine(value)
            Next
        End Sub

        ''' <summary>Loeb joonise andmed tekstist. Tekst võib olla PDF-i sõnad, DXF-i tekstid või mõlemad koos.</summary>
        Public Shared Function FromText(text As String) As DrawingFacts
            Dim facts As New DrawingFacts
            If String.IsNullOrWhiteSpace(text) Then Return facts
            Dim plate = PlateRow.Match(text)
            If Not plate.Success Then plate = PlateSizeRow.Match(text)
            If Not plate.Success Then plate = SheetRow.Match(text)
            If plate.Success Then
                Dim t = Number(plate.Groups("t").Value), a = Number(plate.Groups("a").Value), b = Number(plate.Groups("b").Value)
                If t > 0 AndAlso t <= 50 Then facts.Thickness = t
                ' Tükiloendis on pikem mõõt ees, aga kindluse mõttes võetakse suurem pikkuseks.
                If a > 0 AndAlso b > 0 Then
                    facts.FlatLength = Math.Max(a, b)
                    facts.FlatWidth = Math.Min(a, b)
                End If
            End If
            Dim stock = StockRow.Match(text)
            If stock.Success AndAlso Not Double.IsFinite(facts.Thickness) Then
                Dim t = Number(stock.Groups("t").Value)
                If t > 0 AndAlso t <= 50 Then facts.Thickness = t
            End If
            Dim note = ThicknessNote.Match(text)
            If note.Success Then
                Dim t = Number(note.Groups("t").Value)
                ' Joonise märge t=8 on paksuse kohta kindlam kui tükiloendi rida.
                If t > 0 AndAlso t <= 50 Then facts.Thickness = t
            End If
            For Each m As Match In RadiusNote.Matches(text)
                Dim r = Number(m.Groups("r").Value)
                ' Ainult painderaadiuse suurusjärk; suuremad numbrid on tavaliselt revisjonid või viited.
                If r >= 0.2 AndAlso r <= 200 AndAlso Not facts.Radii.Any(Function(x) Math.Abs(x - r) < 0.01) Then facts.Radii.Add(r)
            Next
            For Each m As Match In AngleNote.Matches(text)
                Dim a = Number(m.Groups("a").Value)
                If a >= 1 AndAlso a <= 179 AndAlso Not facts.Angles.Any(Function(x) Math.Abs(x - a) < 0.01) Then facts.Angles.Add(a)
            Next
            For Each pattern In New Regex() {ThruHole, MarkedHole}
                For Each m As Match In pattern.Matches(text)
                    Dim d = Number(m.Groups("d").Value)
                    If d >= 0.5 AndAlso d <= 500 AndAlso Not facts.HoleDiameters.Any(Function(x) Math.Abs(x - d) < 0.01) Then facts.HoleDiameters.Add(d)
                Next
            Next
            Dim scale = ScaleNote.Match(text)
            If scale.Success Then
                Dim s = Number(scale.Groups("s").Value)
                If s >= 1 AndAlso s <= 1000 Then facts.DrawingScale = s
            End If
            facts.MaterialToken = DrawingMaterial.Tokens(text).FirstOrDefault()
            If facts.MaterialToken Is Nothing Then facts.MaterialToken = ""
            facts.HasDirectionWords = Regex.IsMatch(text, "\b(DOWN|UP)\b", RegexOptions.IgnoreCase)
            facts.MentionsFlatPattern = Regex.IsMatch(text, "FLAT\s*PATTERN", RegexOptions.IgnoreCase)
            facts.Radii.Sort()
            facts.Angles.Sort()
            facts.HoleDiameters.Sort()
            Return facts
        End Function
    End Class
End Namespace
