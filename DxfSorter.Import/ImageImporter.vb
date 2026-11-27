Imports System.IO

' Pildifail → vektorjoonis. PNG ja PGM loetakse siin; JPG/BMP/GIF/TIFF jaoks seab Windowsi programm PixelReader-i (System.Drawing).
Public Module ImageImporter
    Public ReadOnly Property RasterExtensions As String() = {".png", ".pgm", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"}

    ' Lugeja vormingutele, mida GrayImage ise ei loe (seatakse programmis). Tagastab Nothing, kui ei oska.
    Public Property PixelReader As Func(Of String, GrayImage)

    Public Function IsRaster(file As String) As Boolean
        Return RasterExtensions.Contains(Path.GetExtension(file).ToLowerInvariant())
    End Function

    Public Function Load(file As String) As GrayImage
        Select Case Path.GetExtension(file).ToLowerInvariant()
            Case ".png" : Return GrayImage.ReadPng(file)
            Case ".pgm" : Return GrayImage.ReadPgm(file)
        End Select
        If PixelReader IsNot Nothing Then
            Dim image = PixelReader(file)
            If image IsNot Nothing Then Return image
        End If
        Throw New NotSupportedException("Pildivormingut " & Path.GetExtension(file) & " ei saa lugeda. Salvesta pilt PNG-na.")
    End Function

    Public Function Import(image As GrayImage, options As RasterOptions) As VectorDrawing
        Dim result = RasterVectorizer.Vectorize(image, options)
        Dim drawing = VectorDrawing.FromRaster(result)
        drawing.Notes.Insert(0, String.Format(Globalization.CultureInfo.InvariantCulture, "Pilt {0}×{1}, lävi {2}, {3:0.000} mm/piksel.", image.Width, image.Height, result.Threshold, result.MillimetresPerPixel))
        Return drawing
    End Function

    Public Function Import(file As String, options As RasterOptions) As VectorDrawing
        Return Import(Load(file), options)
    End Function

    ' Mõõtkava pildi DPI järgi (kui pildis on), muidu Nothing.
    Public Function MillimetresPerPixelFromDpi(image As GrayImage) As Double?
        If image.Dpi > 0 Then Return 25.4 / image.Dpi
        Return Nothing
    End Function
End Module
