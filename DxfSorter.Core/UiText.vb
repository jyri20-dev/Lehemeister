Imports System.IO
Imports System.Text

' 1.13.47 (kasutaja 21.12.2026: "kasutajad saaksid keelt valida programmis eesti, inglise ja vene"): kasutajaliidese tõlked.
' Programmi tekstid jäävad koodis eesti keelde; Windowsi aknad ja veebileht vahetavad nähtava teksti tõlkefaili järgi
' (Localization/tolked.csv: eesti;inglise;vene;liik). Puuduv tõlge jääb eesti keelde. Eesti keeles ei muudeta midagi.
Public NotInheritable Class UiText
    Private Sub New()
    End Sub

    Public Const ResourceName As String = "UiText.tolked.csv"
    Public Shared ReadOnly Codes As String() = {"et", "en", "ru"}
    Public Shared ReadOnly Names As String() = {"Eesti", "English", "Русский"}

    Private Shared current As String = "et"
    Private Shared ReadOnly table As New Lazy(Of List(Of (Et As String, En As String, Ru As String, Prefix As Boolean)))(AddressOf Load)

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

    ''' <summary>Tõlge valitud keelde: täpne vaste (algus- ja lõputühikud jäävad) või teksti algus (liik "algus").</summary>
    Public Shared Function Translate(text As String) As String
        If current = "et" OrElse String.IsNullOrEmpty(text) Then Return text
        Dim core = text.Trim()
        If core = "" Then Return text
        Dim lead = text.Substring(0, text.Length - text.TrimStart().Length)
        Dim tail = text.Substring(text.TrimEnd().Length)
        For Each row In table.Value
            If Not row.Prefix AndAlso String.Equals(row.Et, core, StringComparison.Ordinal) Then Return lead & Pick(row) & tail
        Next
        For Each row In table.Value
            If Not row.Prefix OrElse Not core.StartsWith(row.Et, StringComparison.Ordinal) Then Continue For
            ' Algus ainult sõna piiril: "Rida 3" jah, "Ridade" ei.
            If core.Length > row.Et.Length Then
                Dim nextChar = core(row.Et.Length)
                Dim keyEnd = row.Et(row.Et.Length - 1)
                If Char.IsLetter(nextChar) AndAlso Char.IsLetter(keyEnd) Then Continue For
            End If
            Return lead & Pick(row) & core.Substring(row.Et.Length) & tail
        Next
        Return text
    End Function

    ''' <summary>Valitud keele sõnastik veebilehe jaoks (eesti → tõlge); "algus"-read eraldi.</summary>
    Public Shared Function Pairs(language As String, prefixes As Boolean) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Dim code = If(language, "").Trim().ToLowerInvariant()
        If code <> "en" AndAlso code <> "ru" Then Return result
        For Each row In table.Value
            If row.Prefix <> prefixes Then Continue For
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

    Private Shared Function Pick(row As (Et As String, En As String, Ru As String, Prefix As Boolean)) As String
        Dim value = If(current = "en", row.En, row.Ru)
        Return If(value = "", row.Et, value)
    End Function

    Private Shared Function Load() As List(Of (Et As String, En As String, Ru As String, Prefix As Boolean))
        Dim result As New List(Of (Et As String, En As String, Ru As String, Prefix As Boolean))
        Using stream = GetType(UiText).Assembly.GetManifestResourceStream(ResourceName)
            If stream Is Nothing Then Return result
            Using reader As New StreamReader(stream, Encoding.UTF8)
                Dim line = reader.ReadLine()
                While line IsNot Nothing
                    If line.Trim() <> "" AndAlso Not line.StartsWith("#") AndAlso Not line.StartsWith("eesti;", StringComparison.Ordinal) Then
                        Dim f = line.Split(";"c)
                        If f.Length >= 3 AndAlso f(0).Trim() <> "" Then
                            result.Add((f(0).Trim(), f(1).Trim(), f(2).Trim(), f.Length > 3 AndAlso f(3).Trim() = "algus"))
                        End If
                    End If
                    line = reader.ReadLine()
                End While
            End Using
        End Using
        Return result
    End Function
End Class
