Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.Runtime.InteropServices

' JPG/BMP/GIF/TIFF → halltoonpilt System.Drawing-iga (Windows). Läbipaistvus segatakse valgele. DPI 72/96 on vaikeväärtus, mitte mõõt.
Friend Module BitmapReader
    Public Function Read(path As String) As DxfSorter.Import.GrayImage
        Using bitmap As New Bitmap(path)
            Dim w = bitmap.Width, h = bitmap.Height
            Dim data = bitmap.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb)
            Dim pixels(w * h - 1) As Byte
            Try
                Dim buffer(data.Stride * h - 1) As Byte
                Marshal.Copy(data.Scan0, buffer, 0, buffer.Length)
                For y = 0 To h - 1
                    Dim row = y * data.Stride
                    For x = 0 To w - 1
                        Dim i = row + x * 4
                        Dim b = CInt(buffer(i)), g = CInt(buffer(i + 1)), r = CInt(buffer(i + 2)), a = CInt(buffer(i + 3))
                        Dim gray = (299 * r + 587 * g + 114 * b) \ 1000
                        pixels(y * w + x) = CByte(Math.Clamp((gray * a + 255 * (255 - a)) \ 255, 0, 255))
                    Next
                Next
            Finally
                bitmap.UnlockBits(data)
            End Try
            Dim dpi = CDbl(bitmap.HorizontalResolution)
            If Math.Abs(dpi - 96) < 0.5 OrElse Math.Abs(dpi - 72) < 0.5 Then dpi = 0
            Return New DxfSorter.Import.GrayImage(w, h, pixels) With {.Dpi = dpi}
        End Using
    End Function
End Module
