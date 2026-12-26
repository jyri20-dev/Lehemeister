Imports System.IO
Imports System.Text.RegularExpressions

Namespace Bending

    Public Class DrawingMaterialMatch
        ' Bystronicu materjali nimi (BystronicData.Material) või "" kui valida ei saa.
        Public Property Name As String = ""
        ' Joonisel leitud tähis (nt S355J2, AISI304).
        Public Property Token As String = ""
        ' Selgitus kasutajale, kui materjali ei valitud (mitu materjali, tabelis puudub).
        Public Property Note As String = ""
    End Class

    ' Materjal joonise tekstist (PDF-i nurgatempel): töökoja PDF-ide võrdluses andis joonise materjal operaatori PL-i, vaikimisi S355MC mitte
    ' (roostevabal kuni ~0,9 mm painde kohta vahet). Tähis → Bystronicu tabeli materjal; tundmatu või mitu eri materjali → ei valita.
    Public Module DrawingMaterial
        Private ReadOnly Pattern As New Regex("\b(S355\w*|S235\w*|S275\w*|DC0\d|DD1\d|DX5\dD\w*|St\s?(?:37|44|52)|1\.4\d{3}|AISI\s?3\d\d\w*|EN\s?AW[- ]?\d{4}\w*|AW[- ]?\d{4}\w*|AlMg\d\w*|Hardox\s?\d{3}|Weldox\s?\d{3}|Strenx\s?\d{3}\w*)\b",
                                              RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

        ' Ainult sõna „alumiinium“ ilma sulamita (nt profiilijoonis 3MM ALUMINIUM, kasutaja otsus 11.12.2026: materjal loetakse PDF-ist):
        ' Lehemeisteri alumiiniumi tabel on AW5754 (väikesel pingil ALU35). Kasutatakse ainult siis, kui täpsemat tähist ei ole.
        Private ReadOnly GenericAluminium As New Regex("\b(ALUMINIUM|ALUMINUM|ALUMIINIUM|ALUMIINI)\b", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

        ''' <summary>Tähisele vastav tabeli materjal või Nothing (tähis on tuntud, aga tabelit ei ole).</summary>
        ''' <summary>Joonise tekstis leiduvad materjali tähised, järjekorras nagu tekstis.</summary>
        Public Function Tokens(text As String) As List(Of String)
            If String.IsNullOrWhiteSpace(text) Then Return New List(Of String)
            Return Pattern.Matches(text).Select(Function(m) m.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        End Function

        Public Function TableName(token As String) As String
            Dim t = token.ToUpperInvariant().Replace(" ", "").Replace("-", "")
            If t.StartsWith("S355", StringComparison.Ordinal) Then Return "S355MC"
            If t.StartsWith("S235", StringComparison.Ordinal) OrElse t.StartsWith("S275", StringComparison.Ordinal) Then Return "S235JR"
            ' Vana DIN-i tähis, TruTopsi materjalinimedes (St37-80 = St37, paksus 8,0): St37 = S235, St44 = S275, St52 = S355.
            If t = "ST37" OrElse t = "ST44" Then Return "S235JR"
            If t = "ST52" Then Return "S355MC"
            If t.StartsWith("DC0", StringComparison.Ordinal) Then Return "DC01"
            If t.StartsWith("DD1", StringComparison.Ordinal) Then Return "DD11"
            If t.StartsWith("DX5", StringComparison.Ordinal) Then Return "DX51D"
            If t = "1.4301" OrElse t = "1.4307" OrElse t = "1.4306" OrElse t.StartsWith("AISI304", StringComparison.Ordinal) Then Return "1.4301"
            If t = "1.4401" OrElse t = "1.4404" OrElse t = "1.4571" OrElse t.StartsWith("AISI316", StringComparison.Ordinal) Then Return "1.4401"
            If t.Contains("5754") OrElse t.StartsWith("ALMG3", StringComparison.Ordinal) Then Return "AW5754"
            If t = "HARDOX400" OrElse t = "HARDOX450" Then Return "Hardox 400-450"
            If t = "HARDOX500" Then Return "Hardox 500"
            If t = "WELDOX700" Then Return "Weldox 700"
            If t = "WELDOX900" Then Return "Weldox 900"
            Return Nothing
        End Function

        ''' <summary>
        ''' Joonise tekstist materjal, millel on Bystronicu tabelis see paksus. Kõik leitud tähised peavad viima samale materjalile.
        ''' Nothing: tekstis materjali tähist ei ole.
        ''' </summary>
        Public Function Recognize(text As String, data As BystronicData, thickness As Double) As DrawingMaterialMatch
            If String.IsNullOrWhiteSpace(text) OrElse data Is Nothing Then Return Nothing
            Dim tokens = Pattern.Matches(text).Select(Function(m) m.Value.ToUpperInvariant().Replace(" ", "")).Distinct().ToList()
            If tokens.Count = 0 Then
                Dim generic = GenericAluminium.Match(text)
                If Not generic.Success Then Return Nothing
                Dim aluminium = data.Material("AW5754")
                If aluminium Is Nothing Then Return New DrawingMaterialMatch With {.Token = generic.Value, .Note = "Joonisel on alumiinium, aga painutustabelis AW5754 puudub; materjal jäi samaks."}
                If Double.IsFinite(thickness) AndAlso thickness > 0 AndAlso Not aluminium.Thicknesses().Any(Function(x) Math.Abs(x - thickness) < 0.01) Then
                    Return New DrawingMaterialMatch With {.Token = generic.Value, .Note = "Joonisel on alumiinium, aga AW5754 tabelis ei ole paksust " & thickness.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & " mm; materjal jäi samaks."}
                End If
                Return New DrawingMaterialMatch With {.Name = aluminium.Name, .Token = generic.Value.ToUpperInvariant() & " (sulam märkimata)"}
            End If
            Dim names = tokens.Select(Function(t) (Token:=t, Name:=TableName(t))).ToList()
            Dim known = names.Where(Function(n) n.Name IsNot Nothing).Select(Function(n) n.Name).Distinct().ToList()
            Dim shown = String.Join(", ", tokens)
            If known.Count > 1 Then Return New DrawingMaterialMatch With {.Token = shown, .Note = "Joonisel on mitu materjali (" & shown & "); materjal jäi samaks."}
            If known.Count = 0 Then Return New DrawingMaterialMatch With {.Token = shown, .Note = "Joonise materjali " & shown & " jaoks ei ole painutustabelit; materjal jäi samaks."}
            Dim material = data.Material(known(0))
            Dim token = names.First(Function(n) n.Name = known(0)).Token
            If material Is Nothing Then Return New DrawingMaterialMatch With {.Token = token, .Note = "Joonise materjali " & token & " (" & known(0) & ") ei ole painutustabelis; materjal jäi samaks."}
            If Double.IsFinite(thickness) AndAlso thickness > 0 AndAlso Not material.Thicknesses().Any(Function(x) Math.Abs(x - thickness) < 0.01) Then
                Return New DrawingMaterialMatch With {.Token = token, .Note = "Joonise materjalil " & token & " (" & material.Name & ") ei ole tabelis paksust " & thickness.ToString("0.##", Globalization.CultureInfo.CurrentCulture) & " mm; materjal jäi samaks."}
            End If
            Return New DrawingMaterialMatch With {.Name = material.Name, .Token = token}
        End Function

        ''' <summary>Sama nimega PDF samas kaustas (STEP-i, DXF-i või DWG-i kõrval) või Nothing.</summary>
        Public Function CompanionPdf(fileName As String) As String
            If String.IsNullOrEmpty(fileName) Then Return Nothing
            If Path.GetExtension(fileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then Return fileName
            ' GEO ja IGES loetakse ajutisest DXF-ist: PDF on algfaili kõrval.
            fileName = ForeignDrawing.OriginalOf(fileName)
            Dim folder = Path.GetDirectoryName(fileName)
            If String.IsNullOrEmpty(folder) OrElse Not Directory.Exists(folder) Then Return Nothing
            Dim name = Path.GetFileNameWithoutExtension(fileName)
            Try
                Return Directory.EnumerateFiles(folder, "*.pdf").FirstOrDefault(Function(f) String.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Return Nothing
            End Try
        End Function
    End Module
End Namespace
