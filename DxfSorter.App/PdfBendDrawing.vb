Imports System.IO
Imports DxfSorter.Bending
Imports DxfSorter.Import
Imports DxfSorter.StepImport

Friend Enum PdfBendView
    Automatic
    FoldedSide
    FlatLayout
End Enum

Friend Class PdfBendDrawing
    Public Property SideProfiles As List(Of DetectedProfile)
    Public Property ProfileLayout As FlatDxfProfile
    Public Property FlatLayout As FlatPattern

    Public Shared Function Analyze(drawing As VectorDrawing, view As PdfBendView) As PdfBendDrawing
        Dim document = drawing.ToDxf(includeHidden:=False)
        Dim marked = document.Layers.Contains(FlatPatternExport.BendLayer)
        If marked AndAlso view <> PdfBendView.FoldedSide Then
            Try
                Return New PdfBendDrawing With {.ProfileLayout = FlatDxfProfile.FromDrawing(document)}
            Catch ex As InvalidDataException
                ' Keerukama kujuga laotuse puhul kasutatakse allpool algset kontuuri.
            End Try
        End If
        If view = PdfBendView.FoldedSide OrElse (view = PdfBendView.Automatic AndAlso Not marked) Then
            Dim profiles = BendProfileDetector.DetectDrawing(document, requireClosedEnds:=view = PdfBendView.Automatic)
            If view = PdfBendView.Automatic Then profiles = profiles.Where(Function(profile) profile.Certain).ToList()
            If profiles.Count > 0 Then Return New PdfBendDrawing With {.SideProfiles = profiles}
            If view = PdfBendView.FoldedSide Then
                Throw New InvalidDataException("Valitud PDF-i alast ei leitud paaris paindekaarte. Piiritle külgvaade koos sise- ja väliskaartega.")
            End If
            Throw New InvalidDataException("Vaate liik jäi ebaselgeks. Piiritle vajalik detail või vali vaate liik käsitsi.")
        End If
        Return New PdfBendDrawing With {.FlatLayout = BendDrawingLayout.FromDrawing(document)}
    End Function
End Class
