Imports System.Collections.Concurrent
Imports System.IO
Imports System.Security.Cryptography

' 1.42.0 (kasutaja 25.12.2026: "võiks suuta eraldi erinevaid cad jooniseid ka lugeda Geo Jne."): joonisevormingud, mis teisendatakse enne
' lugemist DXF-iks – TruTopsi GEO (GeoDrawing), IGES (IgesDrawing), SVG (SvgDrawing) ja plotteri HPGL (PlotDrawing). Iga tööriist kasutab sama teed: puhastaja loeb baidid otse
' (ToDxfBytes), muu saab AsDxf-ist sama nimega DXF-i ajutises kaustas. Algfaili ei muudeta; OriginalOf ütleb, millest DXF tehti, et
' kõrval olev sama nimega PDF, kaust ja nimi tuleksid algfaili järgi.
Public NotInheritable Class ForeignDrawing
    Private Sub New()
    End Sub

    Public Shared ReadOnly Extensions As String() = {".geo", ".igs", ".iges", ".svg", ".plt", ".hpgl"}
    ''' <summary>Failivaliku muster; sama loend mis Extensions.</summary>
    Public Const Pattern As String = "*.geo;*.igs;*.iges;*.svg;*.plt;*.hpgl"
    Private Shared ReadOnly originals As New ConcurrentDictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private Shared ReadOnly notes As New ConcurrentDictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

    Public Shared Function Needs(fileName As String) As Boolean
        Return Extensions.Contains(Path.GetExtension(If(fileName, "")), StringComparer.OrdinalIgnoreCase)
    End Function

    ''' <summary>Faili sisu DXF-ina (ASCII, mm). summary = mida leiti ja mis jäi välja; Nothing ja muutmata baidid, kui fail teisendust ei vaja.</summary>
    Public Shared Function ToDxfBytes(fileName As String, data As Byte(), ByRef summary As String) As Byte()
        Try
            If GeoDrawing.IsGeo(fileName) Then Return GeoDrawing.ToDxfBytes(data, summary)
            If IgesDrawing.IsIges(fileName) Then Return IgesDrawing.ToDxfBytes(data, summary)
            If SvgDrawing.IsSvg(fileName) Then Return Saved(SvgDrawing.ToDocument(data, summary))
            If PlotDrawing.IsPlot(fileName) Then Return Saved(PlotDrawing.ToDocument(data, summary))
            Return data
        Catch ex As Exception When TypeOf ex Is OverflowException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is KeyNotFoundException OrElse TypeOf ex Is NullReferenceException
            ' Vigane fail on kasutaja jaoks loetamatu joonis, mitte programmi viga; partiis jätkavad teised failid.
            Throw New InvalidDataException("Fail on vigane, seda ei saanud lugeda (" & Path.GetExtension(fileName).TrimStart("."c).ToUpperInvariant() & ").", ex)
        End Try
    End Function

    Private Shared Function Saved(document As netDxf.DxfDocument) As Byte()
        Using output As New MemoryStream()
            document.Save(output)
            Return output.ToArray()
        End Using
    End Function

    ''' <summary>Teisendab faili sama nimega DXF-iks ajutisse kausta ja tagastab selle tee; muu fail jääb samaks.</summary>
    Public Shared Function AsDxf(fileName As String, Optional ByRef summary As String = Nothing) As String
        If Not Needs(fileName) Then Return fileName
        Dim source = Path.GetFullPath(fileName)
        Dim data = Drawing.ReadInputBytes(source)
        Dim converted = ToDxfBytes(source, data, summary)
        ClearOld()
        ' Sama nimega failid eri kaustadest ei tohi üksteist üle kirjutada; sama sisuga fail läheb alati samasse kohta.
        Dim mark = Convert.ToHexString(SHA256.HashData(Text.Encoding.UTF8.GetBytes(source.ToUpperInvariant() & "|" & Convert.ToHexString(SHA256.HashData(data))))).Substring(0, 16)
        Dim folder = Path.Combine(Path.GetTempPath(), "Lehemeister", "teisendatud", mark)
        Directory.CreateDirectory(folder)
        Dim target = Path.Combine(folder, Path.GetFileNameWithoutExtension(source) & ".dxf")
        File.WriteAllBytes(target, converted)
        originals(target) = source
        If String.IsNullOrEmpty(summary) Then notes.TryRemove(target, Nothing) Else notes(target) = summary
        Return target
    End Function

    ''' <summary>Mida teisendamisel öeldi (lugemata elemendid, "KONTROLLI mõõtu"); tühi, kui fail ei ole teisendatud.</summary>
    Public Shared Function NoteOf(fileName As String) As String
        Dim note As String = Nothing
        Return If(Not String.IsNullOrEmpty(fileName) AndAlso notes.TryGetValue(fileName, note), note, "")
    End Function

    ''' <summary>Kas teates on midagi, mida kasutaja peab üle vaatama.</summary>
    Public Shared Function IsWarning(note As String) As Boolean
        Return note IsNot Nothing AndAlso (note.Contains("lugemata", StringComparison.Ordinal) OrElse note.Contains("vigaseid", StringComparison.Ordinal) OrElse note.Contains("KONTROLLI", StringComparison.Ordinal))
    End Function

    Private Shared cleared As Boolean

    ' Üks kord käivituse kohta: üle nädala vanad teisendused kustutatakse (need on ainult ajutised koopiad).
    Private Shared Sub ClearOld()
        If cleared Then Return
        cleared = True
        Try
            Dim home = Path.Combine(Path.GetTempPath(), "Lehemeister", "teisendatud")
            If Not Directory.Exists(home) Then Return
            For Each folder In Directory.GetDirectories(home)
                If Directory.GetLastWriteTimeUtc(folder) < Date.UtcNow.AddDays(-7) Then Directory.Delete(folder, True)
            Next
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>Algfail, millest see DXF tehti; muul failil tee ise.</summary>
    Public Shared Function OriginalOf(fileName As String) As String
        If String.IsNullOrEmpty(fileName) Then Return fileName
        Dim source As String = Nothing
        Return If(originals.TryGetValue(fileName, source), source, fileName)
    End Function
End Class
