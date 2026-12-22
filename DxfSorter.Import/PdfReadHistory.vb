Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports DxfSorter.Bending

''' <summary>Võrdluseks säilitatakse ainult esimese õnnestunud avamise mõõtude kokkuvõte. Faili sisu ja nime ei salvestata.</summary>
Public NotInheritable Class PdfReadHistory
    Private ReadOnly recordPath As String

    Public Sub New(folder As String, pdf As String)
        Using input = New FileStream(pdf, FileMode.Open, FileAccess.Read, FileShare.Read)
            Dim fingerprint = Convert.ToHexString(SHA256.HashData(input))
            ' Vasak/parem võivad olla sama PDF-i sisuga, kuid paindesuund on erinev.
            recordPath = Path.Combine(folder, fingerprint & "-" & PdfPartReader.FileHand(pdf) & ".txt")
        End Using
    End Sub

    Public Function Previous() As String
        If Not File.Exists(recordPath) Then Return ""
        Using input As New FileStream(recordPath, FileMode.Open, FileAccess.Read, FileShare.Read)
            If input.Length > 16384 Then Throw New InvalidDataException("PDF-i võrdluskirje on liiga pikk.")
            Using reader As New StreamReader(input)
                Return reader.ReadToEnd()
            End Using
        End Using
    End Function

    ''' <summary>Salvestab esimese eduka tulemuse. Hilisem tulemus läheb alati võrdlusse.</summary>
    Public Function Remember(blank As FlatBlank, marks As IEnumerable(Of DrawingBendMark), thickness As Double) As String
        Dim inv = CultureInfo.InvariantCulture
        Dim bends = marks.Select(Function(mark) mark.Angle.ToString("0.#", inv) & "° " & If(mark.Up, "üles", "alla") &
                                     " / " & mark.Length.ToString("0.#", inv) & " mm").ToList()
        Dim result = $"t {thickness.ToString("0.#", inv)} mm · {blank.Length.ToString("0.#", inv)} × {blank.Width.ToString("0.#", inv)} mm · " &
            $"{blank.Holes.Count} ümarava · {blank.Cutouts.Count} muud ava · {bends.Count} painet" &
            If(bends.Count = 0, "", " · " & String.Join("; ", bends))
        Dim saved = Previous()
        If saved = "" Then
            Directory.CreateDirectory(Path.GetDirectoryName(recordPath))
            Dim draft = recordPath & "." & Guid.NewGuid().ToString("N") & ".tmp"
            Try
                File.WriteAllText(draft, result)
                Try
                    File.Move(draft, recordPath)
                Catch ex As IOException When File.Exists(recordPath)
                    ' Teine käivitus jõudis sama faili enne avada.
                End Try
                saved = Previous()
            Finally
                File.Delete(draft)
            End Try
        End If
        If String.Equals(saved, result, StringComparison.Ordinal) Then Return ""
        Return "Selle PDF-i avamistulemus erineb varem salvestatust. Kontrolli originaaljoonist enne eksporti." &
            Environment.NewLine & "Varem " & saved & Environment.NewLine & "Nüüd " & result
    End Function
End Class
