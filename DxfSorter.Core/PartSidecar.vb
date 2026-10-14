Imports System.IO
Imports System.Reflection
Imports System.Text
Imports System.Text.Encodings.Web
Imports System.Text.Json
Imports System.Text.RegularExpressions

' Programmi nimi, versioon ja git commit andmefaili "tool" plokki. Versioon ja commit tulevad käivitava programmi (DxfSorter.App)
' InformationalVersion-ist "1.5.0+<commit>", mille .NET SDK koostamisel git-ist lisab; ilma git-ita koostatud programmil on commit null.
Public NotInheritable Class ToolIdentity
    Public Shared Property Name As String = "DXF korrastaja"
    Public Shared Property Version As String
    Public Shared Property Commit As String

    Shared Sub New()
        Dim entry = Assembly.GetEntryAssembly()
        Dim informational = If(entry?.GetCustomAttribute(Of AssemblyInformationalVersionAttribute)()?.InformationalVersion, GetType(ToolIdentity).Assembly.GetCustomAttribute(Of AssemblyInformationalVersionAttribute)()?.InformationalVersion)
        informational = If(informational, "")
        Dim plus = informational.IndexOf("+"c)
        Version = If(plus >= 0, informational.Substring(0, plus), informational)
        Dim sha = If(plus >= 0, informational.Substring(plus + 1), "")
        Commit = If(Regex.IsMatch(sha, "^[0-9a-f]{40}$"), sha, Nothing)
    End Sub

    Private Sub New()
    End Sub
End Class

' Andmefail "<väljund>.dxf.json" (kavand §11.2 „Andmefail“, skeem docs/cut-part.md §4) iga lõikedetaili ja iga eraldaja väljundi kõrval.
' Ainult jälgitavuseks: Calculaator seda ei loe (kasutaja otsus 13.10), hiljem kasutab Nest. Teadmata väärtus on null; kogusel, paksusel ja
' mõõtkaval on päritolu. Fail luuakse uuena (CreateNew) ja poolik fail kustutatakse.
Public NotInheritable Class PartSidecar
    Public Const SchemaVersion As Integer = 1
    Private Shared ReadOnly Options As New JsonSerializerOptions With {.WriteIndented = True, .Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Private Sub New()
    End Sub

    Public Shared Function PathFor(dxfPath As String) As String
        Return dxfPath & ".json"
    End Function

    Public Shared Function Sha256Hex(bytes As Byte()) As String
        Return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()
    End Function

    ''' <summary>Faili SHA256 (väiketähed); Nothing, kui faili ei saa lugeda.</summary>
    Public Shared Function FileSha256(path As String) As String
        Try
            Return Sha256Hex(Drawing.ReadInputBytes(path))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return Nothing
        End Try
    End Function

    Public Shared Function Tool(mode As String) As Dictionary(Of String, Object)
        Return New Dictionary(Of String, Object) From {{"name", ToolIdentity.Name}, {"version", ToolIdentity.Version}, {"commit", ToolIdentity.Commit}, {"mode", mode}}
    End Function

    Public Shared Function Source(path As String, sha256 As String, format As String) As Dictionary(Of String, Object)
        Return New Dictionary(Of String, Object) From {{"file_name", If(path Is Nothing, Nothing, IO.Path.GetFileName(path))}, {"format", format}, {"sha256", sha256}}
    End Function

    Public Shared Function Output(path As String, sha256 As String, insUnits As Integer?) As Dictionary(Of String, Object)
        Return New Dictionary(Of String, Object) From {{"file_name", IO.Path.GetFileName(path)}, {"sha256", sha256}, {"insunits", insUnits}}
    End Function

    Public Shared Function Valued(value As Object, origin As String) As Dictionary(Of String, Object)
        Return New Dictionary(Of String, Object) From {{"value", value}, {"origin", If(value Is Nothing, Nothing, origin)}}
    End Function

    Public Shared Function Round(value As Double) As Double
        Return Math.Round(value, 6, MidpointRounding.AwayFromZero)
    End Function

    ''' <summary>Kirjutab "&lt;dxfPath&gt;.json" (UTF-8 ilma BOM-ita). Olemasolevat faili üle ei kirjutata.</summary>
    Public Shared Sub Write(dxfPath As String, data As IDictionary(Of String, Object))
        Dim target = PathFor(dxfPath)
        Dim bytes = New UTF8Encoding(False).GetBytes(JsonSerializer.Serialize(data, Options))
        Dim created = False
        Try
            Using stream As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created = True
                stream.Write(bytes, 0, bytes.Length)
            End Using
        Catch
            If created Then
                Try
                    File.Delete(target)
                Catch ex As IOException
                Catch ex As UnauthorizedAccessException
                End Try
            End If
            Throw
        End Try
    End Sub
End Class
