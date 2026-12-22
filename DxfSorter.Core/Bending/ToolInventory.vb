Imports System.Globalization
Imports System.IO

Namespace Bending
    Public Class ToolSpan
        Public Property Tool As String
        Public Property StockLength As Double
        Public Property Pieces As Double() = Array.Empty(Of Double)()
        Public Property Problem As String
        Public Property Note As String

        Public Function Label() As String
            If Pieces.Length > 0 Then
                Dim groups = Pieces.GroupBy(Function(length) length).Select(Function(group) If(group.Count() = 1, "", group.Count().ToString() & " × ") & ToolInventory.Mm(group.Key))
                Return Tool & " · " & String.Join(" + ", groups) & " mm"
            End If
            Return Tool & If(StockLength > 0, " · loendis " & ToolInventory.Mm(StockLength) & " mm", " · pikkus teadmata")
        End Function
    End Class

    ''' <summary>Füüsiline tööriistavaru, sõltumatu BySofti geomeetria- ja mahaarvamistabelitest.</summary>
    Public NotInheritable Class ToolInventory
        Public Const FileName As String = "tooriistade_pikkused.csv"
        Private Const Header As String = "pink;liik;tooriist;terved_mm;loigatud_kokku_mm;piir;viide"
        Private Shared ReadOnly embedded As New Lazy(Of ToolInventory)(Function() LoadDefault(Nothing))
        Private ReadOnly rows As New Dictionary(Of String, Stock)(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Property InvalidRows As New List(Of String)

        Private Class Stock
            Public Pieces As Double()
            Public SectionTotal As Double
            Public VerifiedLimit As Boolean
            Public EdgeAtRightAngle As Double
        End Class

        Public Shared ReadOnly Property BuiltIn As ToolInventory
            Get
                Return embedded.Value
            End Get
        End Property

        Public Shared Function LoadDefault(folder As String) As ToolInventory
            Dim inventory As New ToolInventory
            Using stream = GetType(ToolInventory).Assembly.GetManifestResourceStream("BendRules." & FileName)
                Using reader As New StreamReader(stream)
                    inventory.Read(reader)
                End Using
            End Using
            If Not String.IsNullOrEmpty(folder) Then
                Dim path = System.IO.Path.Combine(folder, FileName)
                If File.Exists(path) Then
                    Try
                        Using reader = File.OpenText(path)
                            inventory.Read(reader)
                        End Using
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                        inventory.InvalidRows.Add(ex.Message)
                    End Try
                End If
            End If
            Return inventory
        End Function

        Public Sub WriteTemplate(target As String)
            If File.Exists(target) Then Return
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            Using source = GetType(ToolInventory).Assembly.GetManifestResourceStream("BendRules." & FileName)
                Using output As New FileStream(target, FileMode.CreateNew)
                    source.CopyTo(output)
                End Using
            End Using
        End Sub

        Private Sub Read(reader As TextReader)
            Dim line = reader.ReadLine()
            Dim index = 0
            While line IsNot Nothing
                index += 1
                Dim value = line.Trim()
                If value.Length > 0 AndAlso value(0) <> "#"c AndAlso Not value.StartsWith(Header, StringComparison.OrdinalIgnoreCase) Then
                    Try
                        Add(value.Split(";"c).Select(Function(field) field.Trim()).ToArray())
                    Catch ex As FormatException
                        InvalidRows.Add(FileName & " rida " & index.ToString(CultureInfo.InvariantCulture) & " · " & ex.Message)
                    End Try
                End If
                line = reader.ReadLine()
            End While
        End Sub

        Private Sub Add(fields As String())
            If fields.Length < 6 OrElse fields(0) = "" OrElse fields(2) = "" OrElse (fields(1) <> "matriits" AndAlso fields(1) <> "tempel") OrElse
                (fields(5) <> "J" AndAlso fields(5) <> "E") Then Throw New FormatException("Tööriista varu kirje on vigane.")
            Dim pieces As New List(Of Double)
            For Each item In fields(3).Split("+"c, StringSplitOptions.RemoveEmptyEntries)
                Dim count = 1
                Dim group = item.Split("*"c)
                If group.Length > 2 OrElse (group.Length = 2 AndAlso Not Integer.TryParse(group(1), NumberStyles.None, CultureInfo.InvariantCulture, count)) OrElse
                    count < 1 OrElse pieces.Count + count > 100 Then Throw New FormatException("Segmentide kogus on vigane.")
                Dim length = Number(group(0))
                If length < 1 Then Throw New FormatException("Segmendi pikkus peab olema vähemalt 1 mm.")
                pieces.AddRange(Enumerable.Repeat(length, count))
            Next
            Dim sections = Number(If(fields(4) = "", "0", fields(4)))
            If pieces.Sum() + sections > 20000 Then Throw New FormatException("Kogupikkus ületab 20 000 mm.")
            Dim edge = If(fields.Length > 7 AndAlso fields(7) <> "", Number(fields(7)), 0)
            rows(Key(fields(0), fields(1), fields(2))) = New Stock With {.Pieces = pieces.ToArray(), .SectionTotal = sections,
                .VerifiedLimit = fields(5) = "J", .EdgeAtRightAngle = edge}
        End Sub

        Private Shared Function Number(text As String) As Double
            Dim result As Double
            If Not Double.TryParse(text.Replace(",", "."), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, result) OrElse
                Not Double.IsFinite(result) OrElse result < 0 OrElse result > 20000 OrElse Math.Abs(result * 10 - Math.Round(result * 10)) > 0.00001 Then
                Throw New FormatException("Pikkus peab olema millimeetrites, täpsusega kuni 0,1 mm.")
            End If
            Return result
        End Function

        Private Shared Function Key(machine As String, kind As String, tool As String) As String
            Return machine.Trim() & "|" & kind & "|" & tool.Trim()
        End Function

        Friend Shared Function Mm(length As Double) As String
            Return length.ToString("0.#", CultureInfo.CurrentCulture)
        End Function

        Public Function RightAngleEdge(machine As String, die As String) As Double
            Dim entry As Stock = Nothing
            Return If(rows.TryGetValue(Key(If(machine, ""), "matriits", die), entry), entry.EdgeAtRightAngle, 0)
        End Function

        Public Function Assess(machine As String, kind As String, tool As String, span As Double) As ToolSpan
            Dim label = If(kind = "tempel", "Tempel ", "Matriits ") & tool.Trim()
            Dim result As New ToolSpan With {.Tool = label}
            Dim entry As Stock = Nothing
            If Not rows.TryGetValue(Key(If(machine, ""), kind, tool), entry) Then
                result.Note = label & " · pikkus valitud pingil kinnitamata."
                Return result
            End If
            result.StockLength = entry.Pieces.Sum() + entry.SectionTotal
            If Not Double.IsFinite(span) OrElse span <= 0 Then Return result
            Dim prefix = label & " · vaja " & Mm(span) & " mm"
            If entry.VerifiedLimit AndAlso span > result.StockLength + 0.00001 Then
                result.Problem = prefix & ", laos kokku " & Mm(result.StockLength) & " mm (puudu " & Mm(span - result.StockLength) & " mm)."
                result.Pieces = entry.Pieces
                Return result
            End If
            result.Pieces = Cover(entry.Pieces, span)
            ' 1.13.87 (kasutaja 22.12.2026: "tekitab segadust"; kui tööriista ei ole nii palju kui vaja, siis viga): kui loendis on pikkust
            ' piisavalt, märkust ei tule. Kinnitamata loendi puudujääk ei ole keeld, vaid küsimus operaatorile.
            If Not entry.VerifiedLimit AndAlso span > result.StockLength + 0.00001 Then
                result.Note = prefix & ", kinnitamata loendis on " & Mm(result.StockLength) & " mm. Küsi operaatorilt üle."
            End If
            Return result
        End Function

        ' Väikseim kattev komplekt täispikkusega segmentidest, iga füüsiline tükk kõige rohkem üks kord.
        Private Shared Function Cover(pieces As Double(), span As Double) As Double()
            Dim limit = CInt(Math.Round(pieces.Sum() * 10))
            Dim need = CInt(Math.Ceiling(span * 10 - 0.00001))
            If need > limit Then Return Array.Empty(Of Double)()
            Dim previous(limit) As Integer, pieceIndex(limit) As Integer
            Array.Fill(previous, -1)
            previous(0) = 0
            Dim endPoint = 0
            For index = 0 To pieces.Length - 1
                Dim length = CInt(Math.Round(pieces(index) * 10))
                For point = endPoint To 0 Step -1
                    If previous(point) < 0 OrElse previous(point + length) >= 0 Then Continue For
                    previous(point + length) = point
                    pieceIndex(point + length) = index
                Next
                endPoint += length
            Next
            For point = need To limit
                If previous(point) < 0 Then Continue For
                Dim choice As New List(Of Double)
                Dim at = point
                While at > 0
                    choice.Add(pieces(pieceIndex(at)))
                    at = previous(at)
                End While
                Return choice.OrderByDescending(Function(value) value).ToArray()
            Next
            Return Array.Empty(Of Double)()
        End Function
    End Class
End Namespace
