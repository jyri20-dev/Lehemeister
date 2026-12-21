Imports System.IO
Imports System.Text

' 1.13.47 (kasutaja 21.12.2026: "kasutajad saaksid keelt valida programmis eesti, inglise ja vene"): kasutajaliidese tõlked.
' Programmi tekstid jäävad koodis eesti keelde; Windowsi aknad ja veebileht vahetavad nähtava teksti tõlkefaili järgi
' (Localization/tolked.csv: eesti;inglise;vene;liik). Puuduv tõlge jääb eesti keelde. Eesti keeles ei muudeta midagi.
' 1.13.48: mitmerealine tekst tõlgitakse rida-realt (teateaknad, kohtspikrid). Liik "osa" asendab tekstiosa keset lauset
' (nt arvu järel " detaili tuvastus jäi segaseks"), liik "algus" kasutab pikimat sobivat algust. Semikoolon teksti sees: \;
' 1.13.49: "osa" sobib ainult sõna piiril (võti kärbitakse, ümbritsevad tühikud jäävad tekstist), pikemad osad enne lühemaid;
' täpsed vasted sõnastikust (kiire ka pikkade logide ja aruannete korral).
Public NotInheritable Class UiText
    Private Sub New()
    End Sub

    Public Const ResourceName As String = "UiText.tolked.csv"
    Public Shared ReadOnly Codes As String() = {"et", "en", "ru"}
    Public Shared ReadOnly Names As String() = {"Eesti", "English", "Русский"}

    Private Shared current As String = "et"
    Private Shared ReadOnly table As New Lazy(Of List(Of (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean)))(AddressOf Load)
    Private Shared ReadOnly exact As New Lazy(Of Dictionary(Of String, (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean)))(AddressOf IndexExact)
    Private Shared ReadOnly parts As New Lazy(Of List(Of (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean)))(
        Function() table.Value.Where(Function(row) row.Part).OrderByDescending(Function(row) row.Et.Length).ToList())

    ''' <summary>Valitud keel: "et", "en" või "ru". Tundmatu kood = eesti.</summary>
    Public Shared Property Language As String
        Get
            Return current
        End Get
        Set(value As String)
            Dim code = If(value, "").Trim().ToLowerInvariant()
            current = If(Codes.Contains(code), code, "et")
        End Set
    End Property

    ''' <summary>Tõlge valitud keelde rida-realt: täpne vaste (algus- ja lõputühikud jäävad), pikim teksti algus (liik "algus")
    ''' ja tekstiosad keset lauset (liik "osa").</summary>
    Public Shared Function Translate(text As String) As String
        If current = "et" OrElse String.IsNullOrEmpty(text) Then Return text
        If text.IndexOf(ChrW(10)) < 0 Then Return TranslateLine(text)
        Dim lines = text.Split(ChrW(10))
        For i = 0 To lines.Length - 1
            Dim line = lines(i)
            If line.EndsWith(ChrW(13)) Then
                lines(i) = TranslateLine(line.Substring(0, line.Length - 1)) & ChrW(13)
            Else
                lines(i) = TranslateLine(line)
            End If
        Next
        Return String.Join(ChrW(10), lines)
    End Function

    Private Shared Function TranslateLine(text As String) As String
        Dim core = text.Trim()
        If core = "" Then Return text
        Dim lead = text.Substring(0, text.Length - text.TrimStart().Length)
        Dim tail = text.Substring(text.TrimEnd().Length)
        Dim found As (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean) = Nothing
        If exact.Value.TryGetValue(core, found) Then Return lead & Pick(found) & tail
        Dim result = core
        Dim best = -1
        Dim bestRow As (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean) = Nothing
        For Each row In table.Value
            If Not row.Prefix OrElse row.Et.Length <= best OrElse Not core.StartsWith(row.Et, StringComparison.Ordinal) Then Continue For
            ' Algus ainult sõna piiril: "Rida 3" jah, "Ridade" ei.
            If core.Length > row.Et.Length Then
                Dim nextChar = core(row.Et.Length)
                Dim keyEnd = row.Et(row.Et.Length - 1)
                If Char.IsLetter(nextChar) AndAlso Char.IsLetter(keyEnd) Then Continue For
            End If
            best = row.Et.Length
            bestRow = row
        Next
        If best > 0 Then result = Pick(bestRow) & core.Substring(best)
        For Each row In parts.Value
            If result.Contains(row.Et) Then result = ReplacePart(result, row.Et, Pick(row))
        Next
        Return If(result = core, text, lead & result & tail)
    End Function

    ''' <summary>Asendab tekstiosa ainult sõna piiril ("kogus" jah, "koguse" ei).</summary>
    Private Shared Function ReplacePart(text As String, key As String, value As String) As String
        Dim builder As New StringBuilder()
        Dim start = 0
        Dim index = text.IndexOf(key, StringComparison.Ordinal)
        While index >= 0
            Dim before = If(index > 0, text(index - 1), " "c)
            Dim afterIndex = index + key.Length
            Dim after = If(afterIndex < text.Length, text(afterIndex), " "c)
            Dim cutBefore = Char.IsLetterOrDigit(key(0)) AndAlso Char.IsLetter(before)
            Dim cutAfter = Char.IsLetterOrDigit(key(key.Length - 1)) AndAlso Char.IsLetter(after)
            If cutBefore OrElse cutAfter Then
                index = text.IndexOf(key, index + 1, StringComparison.Ordinal)
                Continue While
            End If
            builder.Append(text, start, index - start).Append(value)
            start = afterIndex
            index = text.IndexOf(key, start, StringComparison.Ordinal)
        End While
        If start = 0 Then Return text
        builder.Append(text, start, text.Length - start)
        Return builder.ToString()
    End Function

    Private Shared Function IndexExact() As Dictionary(Of String, (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean))
        Dim result As New Dictionary(Of String, (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean))(StringComparer.Ordinal)
        For Each row In table.Value
            If Not row.Prefix AndAlso Not row.Part AndAlso Not result.ContainsKey(row.Et) Then result(row.Et) = row
        Next
        Return result
    End Function

    ''' <summary>Valitud keele sõnastik veebilehe jaoks (eesti → tõlge); "algus"-read eraldi.</summary>
    Public Shared Function Pairs(language As String, prefixes As Boolean) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Dim code = If(language, "").Trim().ToLowerInvariant()
        If code <> "en" AndAlso code <> "ru" Then Return result
        For Each row In table.Value
            If row.Part OrElse row.Prefix <> prefixes Then Continue For
            Dim value = If(code = "en", row.En, row.Ru)
            If value <> "" AndAlso Not result.ContainsKey(row.Et) Then result(row.Et) = value
        Next
        Return result
    End Function

    Public Shared ReadOnly Property Count As Integer
        Get
            Return table.Value.Count
        End Get
    End Property

    Private Shared Function Pick(row As (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean)) As String
        Dim value = If(current = "en", row.En, row.Ru)
        Return If(value = "", row.Et, value)
    End Function

    Private Shared Function Load() As List(Of (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean))
        Dim result As New List(Of (Et As String, En As String, Ru As String, Prefix As Boolean, Part As Boolean))
        Using stream = GetType(UiText).Assembly.GetManifestResourceStream(ResourceName)
            If stream Is Nothing Then Return result
            Using reader As New StreamReader(stream, Encoding.UTF8)
                Dim line = reader.ReadLine()
                While line IsNot Nothing
                    If line.Trim() <> "" AndAlso Not line.StartsWith("#") AndAlso Not line.StartsWith("eesti;", StringComparison.Ordinal) Then
                        Dim f = Fields(line)
                        If f.Count >= 3 AndAlso f(0).Trim() <> "" Then
                            Dim kind = If(f.Count > 3, f(3).Trim(), "")
                            If kind = "osa" Then
                                ' Tekstiosa sobib sõna piiril; tekstis olevad tühikud jäävad alles.
                                result.Add((f(0).Trim(), f(1).Trim(), f(2).Trim(), False, True))
                            Else
                                result.Add((f(0).Trim(), f(1).Trim(), f(2).Trim(), kind = "algus", False))
                            End If
                        End If
                    End If
                    line = reader.ReadLine()
                End While
            End Using
        End Using
        Return result
    End Function

    ''' <summary>Rea väljad semikoolonite järgi; "\;" on semikoolon teksti sees.</summary>
    Private Shared Function Fields(line As String) As List(Of String)
        Dim result As New List(Of String)
        Dim field As New StringBuilder()
        Dim i = 0
        While i < line.Length
            Dim c = line(i)
            If c = "\"c AndAlso i + 1 < line.Length AndAlso line(i + 1) = ";"c Then
                field.Append(";"c)
                i += 2
                Continue While
            End If
            If c = ";"c Then
                result.Add(field.ToString())
                field.Clear()
            Else
                field.Append(c)
            End If
            i += 1
        End While
        result.Add(field.ToString())
        Return result
    End Function
End Class
