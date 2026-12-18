Imports UglyToad.PdfPig
Imports UglyToad.PdfPig.Graphics
Imports UglyToad.PdfPig.Graphics.Operations.MarkedContent
Imports UglyToad.PdfPig.Tokens

' PDF-i kihid (optional content, OCG): CAD-i eksport (nt ODA PDF Export, Onshape) paneb iga kihi joonised märgistatud sisu
' (BDC /OC /OCn … EMC) sisse. PdfPig annab teed (page.Paths) joonistamise järjekorras, ilma kihita: kiht leitakse sisuvoo
' operaatoritest – iga joonistav operaator (S, f, B, b, n …) on üks tee samas järjekorras.
Public Class PdfLayeredPath
    Public Property Layer As String = ""
    Public Property Path As PdfPath
End Class

Public Module PdfLayers
    Private ReadOnly Painting As New HashSet(Of String)(StringComparer.Ordinal) From {"S", "s", "f", "F", "f*", "B", "B*", "b", "b*", "n"}

    ''' <summary>Lehe teed koos kihi nimega (tühi = kihita). Nothing, kui teede arv ei klapi joonistavate operaatoritega
    ''' (siis kihte ei saa usaldusväärselt siduda).</summary>
    Public Function Read(document As PdfDocument, page As Content.Page) As List(Of PdfLayeredPath)
        Dim names = LayerNames(document, page)
        Dim stack As New Stack(Of String)
        Dim tags As New List(Of String)
        For Each op In page.Operations
            Select Case op.Operator
                Case "BDC"
                    Dim marked = TryCast(op, BeginMarkedContentWithProperties)
                    Dim key = If(marked?.PropertyDictionaryName?.Data, "")
                    Dim name As String = Nothing
                    If marked IsNot Nothing AndAlso marked.Name?.Data = "OC" AndAlso names.TryGetValue(key, name) Then
                        stack.Push(name)
                    Else
                        stack.Push(If(stack.Count > 0, stack.Peek(), ""))
                    End If
                Case "BMC"
                    stack.Push(If(stack.Count > 0, stack.Peek(), ""))
                Case "EMC"
                    If stack.Count > 0 Then stack.Pop()
                Case Else
                    If Painting.Contains(op.Operator) Then tags.Add(If(stack.Count > 0, stack.Peek(), ""))
            End Select
        Next
        Dim paths = page.Paths
        If tags.Count <> paths.Count Then Return Nothing
        Dim result As New List(Of PdfLayeredPath)
        For i = 0 To paths.Count - 1
            result.Add(New PdfLayeredPath With {.Layer = tags(i), .Path = paths(i)})
        Next
        Return result
    End Function

    ''' <summary>Lehe ressursside /Properties nimed (OC0 → kihi nimi).</summary>
    Public Function LayerNames(document As PdfDocument, page As Content.Page) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Try
            ' Ressursid võivad olla päritud lehtede puu ülemisest sõlmest (/Parent).
            Dim node = page.Dictionary
            Dim resources As IToken = Nothing
            Dim depth = 0
            While node IsNot Nothing AndAlso resources Is Nothing AndAlso depth < 16
                resources = Resolve(document, Lookup(node, "Resources"))
                node = TryCast(Resolve(document, Lookup(node, "Parent")), DictionaryToken)
                depth += 1
            End While
            Dim properties = TryCast(Resolve(document, Lookup(TryCast(resources, DictionaryToken), "Properties")), DictionaryToken)
            If properties Is Nothing Then Return result
            For Each pair In properties.Data
                Dim group = TryCast(Resolve(document, pair.Value), DictionaryToken)
                Dim name = Resolve(document, Lookup(group, "Name"))
                Dim text = If(TryCast(name, StringToken)?.Data, TryCast(name, HexToken)?.Data)
                If text IsNot Nothing Then result(pair.Key) = text.Trim()
            Next
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidCastException
        End Try
        Return result
    End Function

    Private Function Lookup(dictionary As DictionaryToken, key As String) As IToken
        If dictionary Is Nothing Then Return Nothing
        Dim value As IToken = Nothing
        If dictionary.Data.TryGetValue(key, value) Then Return value
        Return Nothing
    End Function

    Private Function Resolve(document As PdfDocument, token As IToken) As IToken
        Dim guard = 0
        While TypeOf token Is IndirectReferenceToken AndAlso guard < 8
            token = document.Structure.GetObject(DirectCast(token, IndirectReferenceToken).Data)?.Data
            guard += 1
        End While
        Return token
    End Function
End Module
