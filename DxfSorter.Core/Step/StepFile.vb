Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace StepImport

    ' STEP-faili süntaksi viga (ISO 10303-21).
    Public Class StepFormatException
        Inherits Exception
        Public Sub New(message As String)
            MyBase.New(message)
        End Sub
    End Class

    Public Enum StepKind
        Null        ' $
        Derived     ' *
        Number
        Text        ' 'string'
        Enumeration ' .T.
        Reference   ' #12
        List        ' ( ... )
        Typed       ' LENGTH_MEASURE(1.0)
    End Enum

    ' Üks argument: arv, tekst, viide, loend jne.
    Public Class StepValue
        Public Property Kind As StepKind
        Public Property Text As String = ""
        Public Property Number As Double
        Public Property RefId As Integer
        Public Property Items As List(Of StepValue)

        Public ReadOnly Property IsRef As Boolean
            Get
                Return Kind = StepKind.Reference
            End Get
        End Property

        ' .T. / .F. (muu väärtus = vaikimisi).
        Public Function AsBool(Optional fallback As Boolean = True) As Boolean
            If Kind <> StepKind.Enumeration Then Return fallback
            If Text = "T" Then Return True
            If Text = "F" Then Return False
            Return fallback
        End Function

        ' Arv; tüübitud väärtuse (LENGTH_MEASURE(25.4)) korral selle sisu.
        Public Function AsNumber(Optional fallback As Double = 0) As Double
            If Kind = StepKind.Number Then Return Number
            If Kind = StepKind.Typed AndAlso Items IsNot Nothing AndAlso Items.Count > 0 Then Return Items(0).AsNumber(fallback)
            Return fallback
        End Function
    End Class

    ' Lihtkirje osa: NIMI(argumendid). Liitkirjes (#n=(A(...)B(...))) on neid mitu.
    Public Class StepPart
        Public Property Name As String = ""
        Public Property Args As New List(Of StepValue)
    End Class

    Public Class StepEntity
        Public Property Id As Integer
        Public Property Parts As New List(Of StepPart)

        Public ReadOnly Property Name As String
            Get
                Return If(Parts.Count > 0, Parts(0).Name, "")
            End Get
        End Property

        Public ReadOnly Property Args As List(Of StepValue)
            Get
                Return Parts(0).Args
            End Get
        End Property

        Public ReadOnly Property IsComplex As Boolean
            Get
                Return Parts.Count > 1
            End Get
        End Property

        ' Liitkirje osa nime järgi (Nothing, kui puudub).
        Public Function Part(partName As String) As StepPart
            Return Parts.FirstOrDefault(Function(p) p.Name = partName)
        End Function
    End Class

    ' Tolerantne ISO 10303-21 tekstilugeja: kommentaarid, mitmerealised kirjed, liitkirjed, '' stringides, pesastatud loendid, $, *, .ENUM.
    Public Class StepFile
        Public ReadOnly Property Entities As New Dictionary(Of Integer, StepEntity)
        Public ReadOnly Property Header As New List(Of StepPart)
        ' Kirjed, mida ei õnnestunud lugeda (fail loetakse edasi).
        Public ReadOnly Property Problems As New List(Of String)

        Public Shared Function Load(fileName As String) As StepFile
            ' STEP on ASCII; Latin-1 ei viska vigase baidi peale.
            Return Parse(File.ReadAllText(fileName, Encoding.Latin1))
        End Function

        Public Shared Function Parse(content As String) As StepFile
            If content Is Nothing OrElse content.IndexOf("ISO-10303-21", StringComparison.OrdinalIgnoreCase) < 0 Then Throw New StepFormatException("Fail ei ole STEP-fail (puudub ISO-10303-21 päis).")
            Dim result As New StepFile
            Dim inData = False, seenData = False
            For Each record In SplitRecords(content)
                Dim head = record.TrimStart()
                If head.Length = 0 Then Continue For
                Dim upper = If(head.Length > 24, head.Substring(0, 24), head).ToUpperInvariant().Replace(" ", "")
                If upper.StartsWith("ISO-10303-21") OrElse upper.StartsWith("END-ISO-10303-21") OrElse upper = "HEADER" Then Continue For
                If upper = "ENDSEC" Then inData = False : Continue For
                If upper = "DATA" OrElse upper.StartsWith("DATA(") Then inData = True : seenData = True : Continue For
                Try
                    Dim reader As New Reader(record)
                    If inData Then
                        Dim entity = reader.ReadEntity()
                        result.Entities(entity.Id) = entity
                    Else
                        result.Header.Add(reader.ReadPart())
                    End If
                Catch ex As StepFormatException
                    result.Problems.Add(ex.Message & " Kirje: " & If(head.Length > 60, head.Substring(0, 60) & "...", head))
                End Try
            Next
            If Not seenData Then Throw New StepFormatException("STEP-failis puudub DATA-osa.")
            Return result
        End Function

        ' Kirjed lõpevad semikooloniga väljaspool stringe; /* kommentaarid */ jäetakse välja.
        Private Shared Iterator Function SplitRecords(content As String) As IEnumerable(Of String)
            Dim sb As New StringBuilder
            Dim i = 0, n = content.Length
            While i < n
                Dim c = content(i)
                If c = "'"c Then
                    Dim start = i
                    i += 1
                    While i < n
                        If content(i) = "'"c Then
                            If i + 1 < n AndAlso content(i + 1) = "'"c Then i += 2 : Continue While
                            Exit While
                        End If
                        i += 1
                    End While
                    sb.Append(content, start, Math.Min(i, n - 1) - start + 1)
                    i += 1
                ElseIf c = "/"c AndAlso i + 1 < n AndAlso content(i + 1) = "*"c Then
                    Dim close = content.IndexOf("*/", i + 2, StringComparison.Ordinal)
                    i = If(close < 0, n, close + 2)
                ElseIf c = ";"c Then
                    Yield sb.ToString()
                    sb.Clear()
                    i += 1
                Else
                    sb.Append(If(c = ControlChars.Cr OrElse c = ControlChars.Lf OrElse c = ControlChars.Tab, " "c, c))
                    i += 1
                End If
            End While
        End Function

        Public Function Find(id As Integer) As StepEntity
            Dim entity As StepEntity = Nothing
            Entities.TryGetValue(id, entity)
            Return entity
        End Function

        Public Function Find(value As StepValue) As StepEntity
            Return If(value IsNot Nothing AndAlso value.IsRef, Find(value.RefId), Nothing)
        End Function

        ' Kõik kirjed, mille (liht- või liit-)osa kannab seda nime.
        Public Function OfType(entityName As String) As IEnumerable(Of StepEntity)
            Return Entities.Values.Where(Function(e) e.Parts.Any(Function(p) p.Name = entityName))
        End Function

        ' Pikkusühiku tegur millimeetriteks (1 = mm; 25,4 = toll; 1000 = meeter). Ühikuta fail = mm.
        Public Function LengthScale() As Double
            Dim units As New List(Of StepEntity)
            For Each context In OfType("GLOBAL_UNIT_ASSIGNED_CONTEXT")
                Dim p = context.Part("GLOBAL_UNIT_ASSIGNED_CONTEXT")
                Dim list = p.Args.FirstOrDefault(Function(a) a.Kind = StepKind.List)
                If list IsNot Nothing Then units.AddRange(list.Items.Select(Function(x) Find(x)).Where(Function(x) x IsNot Nothing))
            Next
            If units.Count = 0 Then units.AddRange(OfType("LENGTH_UNIT"))
            For Each unit In units.Where(Function(u) u.Part("LENGTH_UNIT") IsNot Nothing)
                Dim scale = UnitScale(unit, 0)
                If scale > 0 Then Return scale
            Next
            Return 1
        End Function

        ' Nurgaühiku tegur radiaanideks (1 = radiaan; kraadide korral π/180).
        Public Function AngleScale() As Double
            For Each context In OfType("GLOBAL_UNIT_ASSIGNED_CONTEXT")
                Dim list = context.Part("GLOBAL_UNIT_ASSIGNED_CONTEXT").Args.FirstOrDefault(Function(a) a.Kind = StepKind.List)
                If list Is Nothing Then Continue For
                For Each unit In list.Items.Select(Function(x) Find(x)).Where(Function(x) x IsNot Nothing AndAlso x.Part("PLANE_ANGLE_UNIT") IsNot Nothing)
                    Dim conversion = unit.Part("CONVERSION_BASED_UNIT")
                    If conversion Is Nothing Then Return 1
                    Dim measure = Find(conversion.Args.LastOrDefault(Function(a) a.IsRef))
                    Dim factor = If(measure IsNot Nothing AndAlso measure.Args.Count > 0, measure.Args(0).AsNumber(0), 0)
                    Return If(factor > 0, factor, Math.PI / 180)
                Next
            Next
            Return 1
        End Function

        Private Function UnitScale(unit As StepEntity, depth As Integer) As Double
            If unit Is Nothing OrElse depth > 4 Then Return 0
            Dim si = unit.Part("SI_UNIT")
            If si IsNot Nothing Then
                Dim prefix = If(si.Args.Count >= 2 AndAlso si.Args(si.Args.Count - 2).Kind = StepKind.Enumeration, si.Args(si.Args.Count - 2).Text, "")
                Select Case prefix
                    Case "MILLI" : Return 1
                    Case "CENTI" : Return 10
                    Case "DECI" : Return 100
                    Case "MICRO" : Return 0.001
                    Case "KILO" : Return 1000000
                    Case Else : Return 1000
                End Select
            End If
            Dim conversion = unit.Part("CONVERSION_BASED_UNIT")
            If conversion IsNot Nothing Then
                ' CONVERSION_BASED_UNIT('INCH', #mõõt) → LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(25.4), #ühik)
                Dim measure = Find(conversion.Args.LastOrDefault(Function(a) a.IsRef))
                If measure IsNot Nothing AndAlso measure.Args.Count >= 2 Then
                    Dim inner = UnitScale(Find(measure.Args(1)), depth + 1)
                    Dim factor = measure.Args(0).AsNumber(0)
                    If inner > 0 AndAlso factor > 0 Then Return factor * inner
                End If
                Dim unitName = If(conversion.Args.Count > 0, conversion.Args(0).Text.ToUpperInvariant(), "")
                If unitName.Contains("INCH") Then Return 25.4
                If unitName.Contains("FOOT") Then Return 304.8
            End If
            Return 0
        End Function

        ' Ühe kirje rekursiivne lugeja.
        Private NotInheritable Class Reader
            Private ReadOnly s As String
            Private pos As Integer

            Public Sub New(record As String)
                s = record
            End Sub

            Private Sub SkipSpace()
                While pos < s.Length AndAlso Char.IsWhiteSpace(s(pos))
                    pos += 1
                End While
            End Sub

            Private Function Peek() As Char
                SkipSpace()
                Return If(pos < s.Length, s(pos), ChrW(0))
            End Function

            Private Sub Expect(c As Char)
                If Peek() <> c Then Throw New StepFormatException("Oodati '" & c & "' kohal " & pos.ToString(CultureInfo.InvariantCulture) & ".")
                pos += 1
            End Sub

            Private Function ReadName() As String
                SkipSpace()
                Dim start = pos
                While pos < s.Length AndAlso (Char.IsLetterOrDigit(s(pos)) OrElse s(pos) = "_"c OrElse s(pos) = "-"c OrElse s(pos) = "!"c)
                    pos += 1
                End While
                If pos = start Then Throw New StepFormatException("Oodati kirje nime kohal " & pos.ToString(CultureInfo.InvariantCulture) & ".")
                Return s.Substring(start, pos - start).ToUpperInvariant()
            End Function

            Public Function ReadPart() As StepPart
                Dim part As New StepPart With {.Name = ReadName()}
                Expect("("c)
                part.Args = ReadItems()
                Return part
            End Function

            Public Function ReadEntity() As StepEntity
                Expect("#"c)
                Dim entity As New StepEntity With {.Id = ReadInteger()}
                Expect("="c)
                If Peek() = "("c Then
                    pos += 1
                    While Peek() <> ")"c
                        If pos >= s.Length Then Throw New StepFormatException("Liitkirje on lõpetamata.")
                        entity.Parts.Add(ReadPart())
                    End While
                    If entity.Parts.Count = 0 Then Throw New StepFormatException("Tühi liitkirje.")
                Else
                    entity.Parts.Add(ReadPart())
                End If
                Return entity
            End Function

            Private Function ReadInteger() As Integer
                SkipSpace()
                Dim start = pos
                While pos < s.Length AndAlso Char.IsDigit(s(pos))
                    pos += 1
                End While
                Dim value As Integer
                If Not Integer.TryParse(s.AsSpan(start, pos - start), NumberStyles.None, CultureInfo.InvariantCulture, value) Then Throw New StepFormatException("Vigane kirje number.")
                Return value
            End Function

            ' Loend pärast avavat sulgu kuni sulgeva suluni.
            Private Function ReadItems() As List(Of StepValue)
                Dim items As New List(Of StepValue)
                If Peek() = ")"c Then pos += 1 : Return items
                Do
                    items.Add(ReadValue())
                    Dim c = Peek()
                    pos += 1
                    If c = ")"c Then Return items
                    If c <> ","c Then Throw New StepFormatException("Oodati ',' või ')' kohal " & (pos - 1).ToString(CultureInfo.InvariantCulture) & ".")
                Loop
            End Function

            Private Function ReadValue() As StepValue
                Dim c = Peek()
                Select Case c
                    Case "$"c
                        pos += 1
                        Return New StepValue With {.Kind = StepKind.Null}
                    Case "*"c
                        pos += 1
                        Return New StepValue With {.Kind = StepKind.Derived}
                    Case "#"c
                        pos += 1
                        Return New StepValue With {.Kind = StepKind.Reference, .RefId = ReadInteger()}
                    Case "("c
                        pos += 1
                        Return New StepValue With {.Kind = StepKind.List, .Items = ReadItems()}
                    Case "'"c
                        Return New StepValue With {.Kind = StepKind.Text, .Text = ReadString()}
                    Case "."c
                        If pos + 1 < s.Length AndAlso Char.IsLetter(s(pos + 1)) Then
                            Dim close = s.IndexOf("."c, pos + 1)
                            If close < 0 Then Throw New StepFormatException("Loend-väärtus on lõpetamata.")
                            Dim text = s.Substring(pos + 1, close - pos - 1).ToUpperInvariant()
                            pos = close + 1
                            Return New StepValue With {.Kind = StepKind.Enumeration, .Text = text}
                        End If
                        Return ReadNumber()
                    Case """"c
                        ' Binaarväärtus "0A3F": hoitakse tekstina.
                        Dim close = s.IndexOf(""""c, pos + 1)
                        If close < 0 Then Throw New StepFormatException("Binaarväärtus on lõpetamata.")
                        Dim text = s.Substring(pos + 1, close - pos - 1)
                        pos = close + 1
                        Return New StepValue With {.Kind = StepKind.Text, .Text = text}
                End Select
                If Char.IsDigit(c) OrElse c = "-"c OrElse c = "+"c Then Return ReadNumber()
                If Char.IsLetter(c) Then
                    Dim typed As New StepValue With {.Kind = StepKind.Typed, .Text = ReadName()}
                    Expect("("c)
                    typed.Items = ReadItems()
                    Return typed
                End If
                Throw New StepFormatException("Ootamatu märk '" & c & "' kohal " & pos.ToString(CultureInfo.InvariantCulture) & ".")
            End Function

            Private Function ReadNumber() As StepValue
                SkipSpace()
                Dim start = pos
                While pos < s.Length AndAlso (Char.IsDigit(s(pos)) OrElse s(pos) = "."c OrElse s(pos) = "-"c OrElse s(pos) = "+"c OrElse s(pos) = "E"c OrElse s(pos) = "e"c)
                    pos += 1
                End While
                Dim value As Double
                If Not Double.TryParse(s.AsSpan(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then Throw New StepFormatException("Vigane arv '" & s.Substring(start, pos - start) & "'.")
                Return New StepValue With {.Kind = StepKind.Number, .Number = value}
            End Function

            ' 'tekst' ('' = ülakoma; \X2\hhhh\X0\ ja \X\hh dekodeeritakse).
            Private Function ReadString() As String
                Dim sb As New StringBuilder
                pos += 1
                While True
                    If pos >= s.Length Then Throw New StepFormatException("String on lõpetamata.")
                    Dim c = s(pos)
                    If c = "'"c Then
                        If pos + 1 < s.Length AndAlso s(pos + 1) = "'"c Then
                            sb.Append("'"c)
                            pos += 2
                            Continue While
                        End If
                        pos += 1
                        Exit While
                    End If
                    If c = "\"c AndAlso String.CompareOrdinal(s, pos, "\X2\", 0, 4) = 0 Then
                        Dim close = s.IndexOf("\X0\", pos + 4, StringComparison.Ordinal)
                        If close > 0 Then
                            Dim hex = s.Substring(pos + 4, close - pos - 4)
                            For k = 0 To hex.Length - 4 Step 4
                                Dim code As Integer
                                If Integer.TryParse(hex.AsSpan(k, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, code) Then sb.Append(ChrW(code))
                            Next
                            pos = close + 4
                            Continue While
                        End If
                    ElseIf c = "\"c AndAlso String.CompareOrdinal(s, pos, "\X\", 0, 3) = 0 AndAlso pos + 4 < s.Length Then
                        Dim code As Integer
                        If Integer.TryParse(s.AsSpan(pos + 3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, code) Then
                            sb.Append(ChrW(code))
                            pos += 5
                            Continue While
                        End If
                    End If
                    sb.Append(c)
                    pos += 1
                End While
                Return sb.ToString()
            End Function
        End Class
    End Class
End Namespace
