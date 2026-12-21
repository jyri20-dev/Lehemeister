Imports System.Globalization
Imports System.Text.RegularExpressions

' Detaili materjali tuvastus joonise tekstist (Jüri 27.10): korrastaja paneb detailid paksuse kaustade kõrval ka materjali kaustadesse
' (Roostevaba, Corten, Must S355, Hardox, Alumiinium jne). Materjal tuleb detaili infotekstist (MATERIAL=…, MATERJAL=…) või tekstist, mis
' sisaldab tuntud margi (1.4301, AISI 316L, S355J2, Corten, Hardox 450, AW5754 …). Midagi ei oleta: tundmatu materjaliga detail jääb
' materjalita ja salvestatakse nagu varem (paksuse kausta otse sihtkausta all).
' Puhas tekstiloogika (ei sõltu netDxf-ist), et seda saaks kontrollida eraldi.
Public NotInheritable Class PartMaterial
    ' Tuvastatud materjali pere = materjali kausta nimi; Grade = täpsem mark (nt "1.4301", "S355J2"), kui see tekstist selgus.
    Public Structure MaterialMatch
        Public Family As String
        Public Grade As String
    End Structure

    ' Materjali päritolu (andmefail, tabel): märgi väli ("label") või kogu joonise tekst ("drawing").
    Public Const OriginLabel As String = "label"
    Public Const OriginDrawing As String = "drawing"

    ' Materjali perekondade kaustanimed (Calculaator seob need materjalirühmadega).
    Public Const Stainless As String = "Roostevaba"
    Public Const Corten As String = "Corten"
    Public Const Hardox As String = "Hardox"
    Public Const Armox As String = "Armox"
    Public Const Domex As String = "Domex"
    Public Const Aluminium As String = "Alumiinium"
    Public Const Copper As String = "Vask"
    Public Const Brass As String = "Messing"
    Public Const BlackSteelPrefix As String = "Must "
    Public Const BlackSteel As String = "Must teras"

    Private Const O As RegexOptions = RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant
    ' Sõna piir, mis ei loe alakriipsu sõna osaks (MATERIAL_S355).
    Private Const Lb As String = "(?<![\p{L}\p{Nd}\p{M}])"
    Private Const Rb As String = "(?![\p{L}\p{Nd}\p{M}])"

    ' Selgelt märgitud materjal: MATERIAL=…, MATERJAL: …, MAT.=…, Материал=… (väärtus rea lõpuni, ; või | -ni).
    Private Shared ReadOnly KeyPattern As New Regex(Lb & "(?:MATERIAL|MATERJAL|MATERIAAL|MATERIALE|WERKSTOFF|MAT|МАТЕРИАЛ)\.?[ \t]*[:=][ \t]*([^\r\n;|]*)", O)

    ' Margi väli: GRADE=corten, KVALITEET=S355, MARK=1.4301 (väärtus rea lõpuni).
    Private Shared ReadOnly GradeKeyPattern As New Regex(Lb & "(?:GRADE|KVALITEET|QUALITY|MARKA|MARK|STEEL[ -]?GRADE|SORT|МАРКА)\.?[ \t]*[:=][ \t]*([^\r\n;|]*)", O)
    Private Shared ReadOnly CortenPattern As New Regex(Lb & "(?:COR[- ]?TEN(?:[ -]?[AB])?|KORTEN|S[ -]?(?:235|355)J[0-2]G?[1-4]?W(?:P)?|WEATHERING[ -]?STEEL)" & Rb, O)
    Private Shared ReadOnly StainlessEn As New Regex(Lb & "(1[.,]4\d{3})" & Rb, O)
    Private Shared ReadOnly StainlessAisi As New Regex(Lb & "(?:AISI|SUS|SS|AUS)[ -]?((?:2|3|4)\d\d[A-Z]{0,2}\d?)" & Rb, O)
    Private Shared ReadOnly StainlessX As New Regex(Lb & "(X\d{1,2}CR[A-Z]*\d+(?:[- ]\d+)*)", O)
    Private Shared ReadOnly StainlessWord As New Regex(Lb & "(?:ROOSTEVABA|RST|INOX|STAINLESS|NIROSTA|EDELSTAHL|V[24]A|НЕРЖ\p{L}*|RVS)" & Rb, O)
    Private Shared ReadOnly HardoxPattern As New Regex(Lb & "HARDOX[ -]?(\d{3})?", O)
    Private Shared ReadOnly ArmoxPattern As New Regex(Lb & "ARMOX[ -]?(\d{3})?", O)
    Private Shared ReadOnly DomexPattern As New Regex(Lb & "DOMEX[ -]?(\d{3})?", O)
    Private Shared ReadOnly AluGrade As New Regex(Lb & "(?:EN[ -]?)?(AW[ -]?\d{4}[A-Z0-9]*|AL[ -]?MG\d(?:[.,]\d)?(?:MN)?|ALMGSI\d?)", O)
    Private Shared ReadOnly AluWord As New Regex(Lb & "(?:ALUMIINIUM|ALUMINIUM|ALUMINUM|ALU|АЛЮМИН\p{L}*)" & Rb, O)
    Private Shared ReadOnly CopperPattern As New Regex(Lb & "(?:VASK|COPPER|CU[ -]?ETP|CU[ -]?OF|CW00[48]A|CW021A)" & Rb, O)
    Private Shared ReadOnly BrassPattern As New Regex(Lb & "(?:MESSING|BRASS|CW50\d[A-Z]|CW612N|CUZN\d+)" & Rb, O)
    Private Shared ReadOnly BlackGrade As New Regex(Lb & "(S[ -]?(?:235|275|355|420|460)(?:J[0R2]G?[1-4]?|K2G?[1-4]?|NL|ML|MC|N|M|L)?(?:\+[A-Z0-9]+)?)" & Rb, O)
    Private Shared ReadOnly BlackWord As New Regex(Lb & "(?:MUST[ -]?TERAS|MUSTTERAS|BLACK[ -]?STEEL|MILD[ -]?STEEL|CARBON[ -]?STEEL)" & Rb, O)

    ' Tuntud materjal tekstist (üks pere). Nothing = tekstis tuntud materjali ei ole; Ambiguous = tekstis on mitu erinevat perekonda.
    Public Shared Function Classify(text As String, ByRef ambiguous As Boolean) As MaterialMatch?
        ambiguous = False
        If String.IsNullOrWhiteSpace(text) Then Return Nothing
        Dim found As New List(Of MaterialMatch)
        For Each item In FindAll(text)
            If Not found.Any(Function(x) String.Equals(x.Family, item.Family, StringComparison.OrdinalIgnoreCase)) Then found.Add(item)
        Next
        If found.Count = 0 Then Return Nothing
        If found.Count > 1 Then
            ambiguous = True
            Return Nothing
        End If
        Return found(0)
    End Function

    Public Shared Function Classify(text As String) As MaterialMatch?
        Dim ambiguous As Boolean
        Return Classify(text, ambiguous)
    End Function

    Private Shared Function FindAll(text As String) As List(Of MaterialMatch)
        Dim result As New List(Of MaterialMatch)
        Dim plain = text.Replace("_", " ")
        ' Corten enne musta terast ja roostevaba: S355J2W on Corten, mitte tavaline S355.
        Dim cortenHit = CortenPattern.Match(plain)
        If cortenHit.Success Then
            Dim code = cortenHit.Value.Trim().ToUpperInvariant().Replace(" ", "")
            result.Add(New MaterialMatch With {.Family = Corten, .Grade = If(code.StartsWith("S", StringComparison.Ordinal), code, Nothing)})
        End If
        Dim stainlessHit = StainlessEn.Match(plain)
        If stainlessHit.Success Then
            result.Add(New MaterialMatch With {.Family = Stainless, .Grade = stainlessHit.Groups(1).Value.Replace(","c, "."c)})
        Else
            Dim aisi = StainlessAisi.Match(plain)
            If aisi.Success Then
                result.Add(New MaterialMatch With {.Family = Stainless, .Grade = "AISI " & aisi.Groups(1).Value.ToUpperInvariant()})
            Else
                Dim x = StainlessX.Match(plain)
                If x.Success Then
                    result.Add(New MaterialMatch With {.Family = Stainless, .Grade = x.Groups(1).Value.ToUpperInvariant()})
                ElseIf StainlessWord.IsMatch(plain) Then
                    result.Add(New MaterialMatch With {.Family = Stainless, .Grade = Nothing})
                End If
            End If
        End If
        AddNumbered(result, HardoxPattern.Match(plain), Hardox)
        AddNumbered(result, ArmoxPattern.Match(plain), Armox)
        AddNumbered(result, DomexPattern.Match(plain), Domex)
        Dim aluHit = AluGrade.Match(plain)
        If aluHit.Success Then
            result.Add(New MaterialMatch With {.Family = Aluminium, .Grade = aluHit.Groups(1).Value.ToUpperInvariant().Replace(" ", "").Replace("-", "")})
        ElseIf AluWord.IsMatch(plain) Then
            result.Add(New MaterialMatch With {.Family = Aluminium, .Grade = Nothing})
        End If
        If BrassPattern.IsMatch(plain) Then
            result.Add(New MaterialMatch With {.Family = Brass, .Grade = Nothing})
        ElseIf CopperPattern.IsMatch(plain) Then
            result.Add(New MaterialMatch With {.Family = Copper, .Grade = Nothing})
        End If
        ' Must teras: S235 / S275 / S355 / S420 / S460 (igaüks oma kausta). Corteni mark (S355J2W) kuulub Cortenile, mitte siia.
        Dim blackHit = BlackGrade.Match(plain)
        If blackHit.Success AndAlso Not (cortenHit.Success AndAlso blackHit.Index >= cortenHit.Index AndAlso blackHit.Index < cortenHit.Index + cortenHit.Length) Then
            Dim code = blackHit.Groups(1).Value.ToUpperInvariant().Replace(" ", "").Replace("-", "")
            result.Add(New MaterialMatch With {.Family = BlackSteelPrefix & code.Substring(0, 4), .Grade = code})
        ElseIf BlackWord.IsMatch(plain) Then
            result.Add(New MaterialMatch With {.Family = BlackSteel, .Grade = Nothing})
        End If
        Return result
    End Function

    Private Shared Sub AddNumbered(result As List(Of MaterialMatch), m As Match, family As String)
        If Not m.Success Then Return
        Dim number = m.Groups(1).Value
        result.Add(New MaterialMatch With {.Family = family, .Grade = If(number = "", Nothing, family.ToUpperInvariant() & " " & number)})
    End Sub

    ' Detaili infotekst. Päris siltides on kujud "MATERIAL=ms" + "GRADE=corten" (MATERIAL = materjali liik: ms = must teras, ss = roostevaba, al = alumiinium;
    ' GRADE = mark) ning "MATERIAL=S355". Esmalt loetakse need väljad, muidu otsitakse tuntud mark kogu tekstist.
    ' ambiguous = infotekstis on mitu erinevat materjali või liik ja mark on vastuolus (ei oletata, materjal jääb määramata).
    Public Shared Function FromLabel(text As String, ByRef ambiguous As Boolean) As MaterialMatch?
        ambiguous = False
        If String.IsNullOrWhiteSpace(text) Then Return Nothing
        Dim plain = text.Replace("_", " ")
        Dim materials = FieldValues(KeyPattern, plain)
        Dim grades = FieldValues(GradeKeyPattern, plain)
        If materials.Count = 0 AndAlso grades.Count = 0 Then Return Classify(text, ambiguous)
        If materials.Count > 1 OrElse grades.Count > 1 Then
            ambiguous = True
            Return Nothing
        End If
        Return Resolve(If(materials.Count = 1, materials(0), ""), If(grades.Count = 1, grades(0), ""), ambiguous)
    End Function

    Private Shared Function FieldValues(pattern As Regex, text As String) As List(Of String)
        Dim result As New List(Of String)
        For Each m As Match In pattern.Matches(text)
            Dim value = m.Groups(1).Value.Trim()
            If value <> "" AndAlso Not result.Any(Function(x) String.Equals(x, value, StringComparison.OrdinalIgnoreCase)) Then result.Add(value)
        Next
        Return result
    End Function

    Private Shared Function Resolve(materialValue As String, gradeValue As String, ByRef ambiguous As Boolean) As MaterialMatch?
        Dim mixed As Boolean
        Dim byGrade = If(gradeValue = "", Nothing, Classify(gradeValue, mixed))
        If mixed Then
            ambiguous = True
            Return Nothing
        End If
        Dim byMaterial = If(materialValue = "", Nothing, Classify(materialValue, mixed))
        If mixed Then
            ambiguous = True
            Return Nothing
        End If
        Dim typeFamily = If(materialValue = "", Nothing, KindOf(materialValue))
        If byGrade.HasValue Then
            ' Liik ja mark ei tohi olla vastuolus (MATERIAL=ss + GRADE=S355).
            Dim kind = If(byMaterial.HasValue, byMaterial.Value.Family, typeFamily)
            If kind IsNot Nothing AndAlso MetalClass(kind) <> MetalClass(byGrade.Value.Family) Then
                ambiguous = True
                Return Nothing
            End If
            Return byGrade
        End If
        If byMaterial.HasValue Then
            If gradeValue <> "" AndAlso byMaterial.Value.Grade Is Nothing Then Return New MaterialMatch With {.Family = byMaterial.Value.Family, .Grade = Clip(gradeValue)}
            Return byMaterial
        End If
        If typeFamily IsNot Nothing Then
            If typeFamily = BlackSteel AndAlso gradeValue <> "" Then Return New MaterialMatch With {.Family = SafeFolder(BlackSteelPrefix & Clip(gradeValue)), .Grade = Clip(gradeValue)}
            Return New MaterialMatch With {.Family = typeFamily, .Grade = If(gradeValue = "", Nothing, Clip(gradeValue))}
        End If
        Dim custom = CustomFamily(If(materialValue <> "", materialValue, gradeValue))
        If custom = "" Then Return Nothing
        Return New MaterialMatch With {.Family = custom, .Grade = If(materialValue <> "" AndAlso gradeValue <> "", Clip(gradeValue), Nothing)}
    End Function

    Private Shared Function Clip(value As String) As String
        Dim v = Regex.Replace(value.Trim(), "\s+", " ")
        Return If(v.Length > 24, v.Substring(0, 24).Trim(), v)
    End Function

    ' MATERIAL-välja liigikood (ms = must teras, ss = roostevaba, al = alumiinium, cu = vask); Nothing = tundmatu liik.
    Private Shared Function KindOf(value As String) As String
        Select Case Regex.Replace(value.Trim().ToUpperInvariant(), "[^\p{L}\p{Nd}]", "")
            Case "MS", "ST", "STEEL", "MILDSTEEL", "CARBONSTEEL", "BLACKSTEEL", "TERAS", "MUST", "MUSTTERAS", "BLACK", "CS"
                Return BlackSteel
            Case "SS", "SST", "SUS", "INOX", "STAINLESS", "STAINLESSSTEEL", "ROOSTEVABA", "ROOSTEVABATERAS", "RST"
                Return Stainless
            Case "AL", "ALU", "ALUM", "ALUMIINIUM", "ALUMINIUM", "ALUMINUM"
                Return Aluminium
            Case "CU", "COPPER", "VASK"
                Return Copper
            Case "BRASS", "MESSING"
                Return Brass
        End Select
        Return Nothing
    End Function

    ' Materjali liik pere järgi: terasest perekonnad (Corten, Hardox, Must S355 …) on kõik "steel".
    Private Shared Function MetalClass(family As String) As String
        Select Case family
            Case Stainless : Return "stainless"
            Case Aluminium : Return "aluminium"
            Case Copper : Return "copper"
            Case Brass : Return "brass"
        End Select
        Return "steel"
    End Function

    ' Tundmatu, kuid selgelt märgitud materjal (MATERIAL=Duplex): kausta nimi puhastatud väärtus; Windowsi keelatud märgid välja,
    ' paksuse kaustaga (5mm) ja „Paksuseta“ kaustaga kokku langevad nimed saavad eesliite „Materjal “.
    Public Shared Function CustomFamily(value As String) As String
        Dim clean = Regex.Replace(If(value, ""), "[<>:""/\\|?*\x00-\x1F]", " ")
        clean = Regex.Replace(clean, "\s+", " ").Trim().Trim("."c, " "c)
        If clean.Length > 24 Then clean = clean.Substring(0, 24).Trim()
        If clean = "" Then Return ""
        Return SafeFolder(clean)
    End Function

    ' Materjali kaust ei tohi olla Windowsi seadme nimi ega paksuse kausta kujuga ("5mm", "Paksuseta").
    Public Shared Function SafeFolder(name As String) As String
        If Regex.IsMatch(name, "^\s*\d+(?:[.,]\d+)?\s*mm\s*$", O) OrElse String.Equals(name.Trim(), Drawing.NoThicknessFolder, StringComparison.OrdinalIgnoreCase) _
            OrElse Regex.IsMatch(name, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", O) Then Return "Materjal " & name
        Return name
    End Function

    ' Materjalide kokkuvõte hoiatuseks: "Roostevaba 3, Must S355 2".
    Public Shared Function Summary(parts As IEnumerable(Of Part)) As String
        Return String.Join(", ", parts.Where(Function(p) p.Material IsNot Nothing).GroupBy(Function(p) p.Material, StringComparer.OrdinalIgnoreCase) _
            .OrderBy(Function(g) g.Key, StringComparer.OrdinalIgnoreCase).Select(Function(g) g.Key & " " & g.Count().ToString(CultureInfo.InvariantCulture)))
    End Function
End Class
