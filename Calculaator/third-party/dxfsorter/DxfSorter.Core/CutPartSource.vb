Imports System.IO

' Lõikedetaili algfail (DXF või DWG) netDxf-dokumendina tagasikaardistuse ja kihtide jaoks (E3a). DWG teisendatakse olemasoleva
' NativeDwgConversion.TryConvertForExtraction-iga (sama ACadSharp 3.8.0 nagu DrawingPrep teegis), varuks puhastaja DwgCleaningInput.
' Uut DWG-lugejat ei ole (AGENTS.md). Loetamatu algfail ei peata eksporti: Document = Nothing, kontuurid lähendatakse (põhjus SOURCE).
Public NotInheritable Class CutPartSource
    Private Sub New(path As String, document As netDxf.DxfDocument, problem As String, sha256 As String, format As String)
        Me.Path = path : Me.Document = document : Me.Problem = problem : Me.Sha256 = sha256 : Me.Format = format
    End Sub

    Public ReadOnly Property Path As String
    ' Nothing, kui algfaili ei saanud lugeda (põhjus Problem-is).
    Public ReadOnly Property Document As netDxf.DxfDocument
    Public ReadOnly Property Problem As String
    ' Algfaili SHA256 (väiketähed); Nothing, kui faili ei saanud lugeda.
    Public ReadOnly Property Sha256 As String
    ' "dxf", "dxf-binary" või "dwg" (sisu järgi, mitte laiendi järgi).
    Public ReadOnly Property Format As String

    Public Shared Function Load(path As String) As CutPartSource
        Dim bytes As Byte()
        Try
            bytes = Drawing.ReadInputBytes(path)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return New CutPartSource(path, Nothing, ex.Message, Nothing, If(IO.Path.GetExtension(path).Equals(".dwg", StringComparison.OrdinalIgnoreCase), "dwg", "dxf"))
        End Try
        Dim hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()
        If Drawing.IsDwg(bytes) Then Return LoadDwg(path, bytes, hash)
        Dim format = If(BinaryDxf.IsBinary(bytes), "dxf-binary", "dxf")
        Try
            Dim document = DxfStructureCheck.Load(Drawing.NetDxfInput(bytes))
            Return New CutPartSource(path, document, If(document Is Nothing, "CAD-teek ei lugenud algfaili", Nothing), hash, format)
        Catch ex As Exception
            Return New CutPartSource(path, Nothing, ex.Message, hash, format)
        End Try
    End Function

    Private Shared Function LoadDwg(path As String, bytes As Byte(), hash As String) As CutPartSource
        Dim folder = PreparedFolders.NewFolder()
        Try
            Dim converted = IO.Path.Combine(folder, "algfail.dxf")
            Dim reason As String = Nothing, skipped As String = Nothing
            If NativeDwgConversion.TryConvertForExtraction(path, converted, reason, skipped) Then
                Return New CutPartSource(path, DxfStructureCheck.Load(converted), Nothing, hash, "dwg")
            End If
            ' Varutee: puhastaja DWG-lugeja (loeb ka R14/2000 DWG-d). Vaikevalikutega eemaldab see mõõdud ja tekstid, mida lõikedetailis ei
            ' kasutata; ainult siis loetakse lõdvalt AutoCADi mõõdustiili viga "TextHeight must be greater than zero" (sage kliendijoonistel).
            Try
                Dim cleaned = DwgCleaningInput.Read(bytes, New CleaningOptions())
                Return New CutPartSource(path, DxfStructureCheck.Load(cleaned.Data), Nothing, hash, "dwg")
            Catch ex As Exception
                Return New CutPartSource(path, Nothing, reason & "; " & ex.Message, hash, "dwg")
            End Try
        Catch ex As Exception
            Return New CutPartSource(path, Nothing, ex.Message, hash, "dwg")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        End Try
    End Function
End Class
