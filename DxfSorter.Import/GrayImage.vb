Imports System.IO
Imports System.IO.Compression

' Halltoonpilt (0 = must, 255 = valge), rida-realt ülevalt alla. Pildi laadimine: Windowsis System.Drawing (App), siin PNG ja PGM lugejad
' (kontrollid ja PDF-i sees olevad Flate-pildid) ilma väliste teekideta.
Public Class GrayImage
    Public ReadOnly Property Width As Integer
    Public ReadOnly Property Height As Integer
    Public ReadOnly Property Pixels As Byte()
    ' Pildi metaandmete DPI (0 = teadmata); ainult mõõtkava eeltäiteks, mitte tõeks.
    Public Property Dpi As Double

    Public Sub New(width As Integer, height As Integer, pixels As Byte())
        If width <= 0 OrElse height <= 0 OrElse pixels Is Nothing OrElse pixels.Length <> width * height Then Throw New ArgumentException("Pildi mõõtmed ja piksliandmed ei klapi.")
        Me.Width = width : Me.Height = height : Me.Pixels = pixels
    End Sub

    Public Function Pixel(x As Integer, y As Integer) As Byte
        Return Pixels(y * Width + x)
    End Function

    ' Vähendab pilti täisarvulise teguriga (keskmistades), et suur foto ei oleks aeglane; tegur 1 = sama pilt.
    Public Function Downscale(factor As Integer) As GrayImage
        If factor <= 1 Then Return Me
        Dim w = Math.Max(1, Width \ factor), h = Math.Max(1, Height \ factor)
        Dim result(w * h - 1) As Byte
        For y = 0 To h - 1
            For x = 0 To w - 1
                Dim sum = 0, count = 0
                For dy = 0 To factor - 1
                    Dim sy = y * factor + dy
                    If sy >= Height Then Exit For
                    For dx = 0 To factor - 1
                        Dim sx = x * factor + dx
                        If sx >= Width Then Exit For
                        sum += Pixels(sy * Width + sx) : count += 1
                    Next
                Next
                result(y * w + x) = CByte(If(count = 0, 255, sum \ count))
            Next
        Next
        Return New GrayImage(w, h, result) With {.Dpi = Dpi / factor}
    End Function

    ' Suurim külg kuni limit pikslit: tagastab vähendusteguri (1 = ei vähenda).
    Public Function DownscaleFactor(limit As Integer) As Integer
        Dim factor = 1
        While Math.Max(Width, Height) \ factor > limit
            factor += 1
        End While
        Return factor
    End Function

    ' PGM (P5 binaarne või P2 tekst) — lihtne vorming kontrollideks.
    Public Shared Function ReadPgm(path As String) As GrayImage
        Dim bytes = File.ReadAllBytes(path)
        Dim position = 0
        Dim tokens As New List(Of String)
        While tokens.Count < 4
            While position < bytes.Length AndAlso (bytes(position) = 32 OrElse bytes(position) = 10 OrElse bytes(position) = 13 OrElse bytes(position) = 9) : position += 1 : End While
            If position < bytes.Length AndAlso bytes(position) = 35 Then
                While position < bytes.Length AndAlso bytes(position) <> 10 : position += 1 : End While
                Continue While
            End If
            Dim start = position
            While position < bytes.Length AndAlso Not (bytes(position) = 32 OrElse bytes(position) = 10 OrElse bytes(position) = 13 OrElse bytes(position) = 9) : position += 1 : End While
            If position = start Then Throw New InvalidDataException("PGM päis on poolik.")
            tokens.Add(System.Text.Encoding.ASCII.GetString(bytes, start, position - start))
        End While
        position += 1
        Dim width = Integer.Parse(tokens(1)), height = Integer.Parse(tokens(2)), maximum = Integer.Parse(tokens(3))
        Dim pixels(width * height - 1) As Byte
        If tokens(0) = "P5" Then
            If maximum > 255 Then Throw New InvalidDataException("16-bitist PGM-i ei toetata.")
            Array.Copy(bytes, position, pixels, 0, pixels.Length)
        ElseIf tokens(0) = "P2" Then
            Dim text = System.Text.Encoding.ASCII.GetString(bytes, position, bytes.Length - position)
            Dim values = text.Split({" "c, ChrW(10), ChrW(13), ChrW(9)}, StringSplitOptions.RemoveEmptyEntries)
            For i = 0 To pixels.Length - 1 : pixels(i) = CByte(Integer.Parse(values(i)) * 255 \ maximum) : Next
        Else
            Throw New InvalidDataException("Toetatud on PGM P5/P2.")
        End If
        Return New GrayImage(width, height, pixels)
    End Function

    Public Sub WritePgm(path As String)
        Using stream = File.Create(path)
            Dim header = System.Text.Encoding.ASCII.GetBytes("P5" & vbLf & Width & " " & Height & vbLf & "255" & vbLf)
            stream.Write(header, 0, header.Length)
            stream.Write(Pixels, 0, Pixels.Length)
        End Using
    End Sub

    ' PNG (8-bitine hall, RGB, RGBA, hall+alfa, paletiga; ilma põimimiseta) halltooniks. Alfa segatakse valgele taustale.
    Public Shared Function ReadPng(path As String) As GrayImage
        Return ReadPng(File.ReadAllBytes(path))
    End Function

    Public Shared Function ReadPng(data As Byte()) As GrayImage
        If data.Length < 8 OrElse data(0) <> &H89 OrElse data(1) <> &H50 OrElse data(2) <> &H4E OrElse data(3) <> &H47 Then Throw New InvalidDataException("Ei ole PNG-fail.")
        Dim position = 8
        Dim width = 0, height = 0, depth = 0, colorType = 0, interlace = 0
        Dim palette As Byte() = Nothing, transparency As Byte() = Nothing
        Dim dpi = 0.0
        Dim idat As New MemoryStream
        While position + 8 <= data.Length
            Dim length = (CInt(data(position)) << 24) Or (CInt(data(position + 1)) << 16) Or (CInt(data(position + 2)) << 8) Or data(position + 3)
            Dim kind = System.Text.Encoding.ASCII.GetString(data, position + 4, 4)
            Dim body = position + 8
            If length < 0 OrElse length > data.Length - body - 4 Then Throw New InvalidDataException("PNG andmeplokk on poolik.")
            Select Case kind
                Case "IHDR"
                    If length <> 13 Then Throw New InvalidDataException("PNG päis on vigane.")
                    width = (CInt(data(body)) << 24) Or (CInt(data(body + 1)) << 16) Or (CInt(data(body + 2)) << 8) Or data(body + 3)
                    height = (CInt(data(body + 4)) << 24) Or (CInt(data(body + 5)) << 16) Or (CInt(data(body + 6)) << 8) Or data(body + 7)
                    depth = data(body + 8) : colorType = data(body + 9) : interlace = data(body + 12)
                Case "PLTE"
                    palette = New Byte(length - 1) {}
                    Array.Copy(data, body, palette, 0, length)
                Case "tRNS"
                    transparency = New Byte(length - 1) {}
                    Array.Copy(data, body, transparency, 0, length)
                Case "pHYs"
                    If length <> 9 Then Throw New InvalidDataException("PNG eraldusvõime andmed on vigased.")
                    Dim ppu = (CLng(data(body)) << 24) Or (CLng(data(body + 1)) << 16) Or (CLng(data(body + 2)) << 8) Or data(body + 3)
                    If data(body + 8) = 1 AndAlso ppu > 0 Then dpi = ppu * 0.0254
                Case "IDAT"
                    idat.Write(data, body, length)
                Case "IEND"
                    Exit While
            End Select
            position = body + length + 4
        End While
        If width <= 0 OrElse height <= 0 Then Throw New InvalidDataException("PNG päis puudub.")
        If depth <> 8 OrElse interlace <> 0 Then Throw New InvalidDataException("Toetatud on 8-bitine põimimata PNG; salvesta pilt 8-bitisena (või JPG/BMP).")
        Dim channels As Integer
        Select Case colorType
            Case 0 : channels = 1
            Case 2 : channels = 3
            Case 3 : channels = 1
            Case 4 : channels = 2
            Case 6 : channels = 4
            Case Else : Throw New InvalidDataException("Tundmatu PNG värvitüüp " & colorType)
        End Select
        If transparency IsNot Nothing Then
            Select Case colorType
                Case 0
                    If transparency.Length <> 2 Then Throw New InvalidDataException("PNG halltooni läbipaistvus on vigane.")
                Case 2
                    If transparency.Length <> 6 Then Throw New InvalidDataException("PNG RGB läbipaistvus on vigane.")
                Case 3
                    If palette Is Nothing OrElse transparency.Length > palette.Length \ 3 Then Throw New InvalidDataException("PNG paleti läbipaistvus on vigane.")
            End Select
        End If
        Dim stride = width * channels
        Dim raw As Byte()
        idat.Position = 2 ' zlib päis
        Using inflate As New DeflateStream(idat, CompressionMode.Decompress)
            Using output As New MemoryStream
                inflate.CopyTo(output)
                raw = output.ToArray()
            End Using
        End Using
        If raw.Length < (stride + 1) * height Then Throw New InvalidDataException("PNG pildiandmed on poolikud.")
        Dim pixels(width * height - 1) As Byte
        Dim previous(stride - 1) As Byte, current(stride - 1) As Byte
        For y = 0 To height - 1
            Dim offset = y * (stride + 1)
            Dim filter = raw(offset)
            For i = 0 To stride - 1
                Dim value = CInt(raw(offset + 1 + i))
                Dim left = If(i >= channels, CInt(current(i - channels)), 0)
                Dim up = CInt(previous(i))
                Dim upLeft = If(i >= channels, CInt(previous(i - channels)), 0)
                Select Case filter
                    Case 1 : value += left
                    Case 2 : value += up
                    Case 3 : value += (left + up) \ 2
                    Case 4
                        Dim p = left + up - upLeft
                        Dim pa = Math.Abs(p - left), pb = Math.Abs(p - up), pc = Math.Abs(p - upLeft)
                        value += If(pa <= pb AndAlso pa <= pc, left, If(pb <= pc, up, upLeft))
                End Select
                current(i) = CByte(value And 255)
            Next
            For x = 0 To width - 1
                Dim gray As Integer
                Select Case colorType
                    Case 0
                        gray = current(x)
                        If transparency IsNot Nothing AndAlso transparency(0) = 0 AndAlso transparency(1) = current(x) Then gray = 255
                    Case 2
                        Dim r = current(x * 3), g = current(x * 3 + 1), b = current(x * 3 + 2)
                        gray = (299 * r + 587 * g + 114 * b) \ 1000
                        If transparency IsNot Nothing AndAlso transparency(0) = 0 AndAlso transparency(2) = 0 AndAlso transparency(4) = 0 AndAlso
                            transparency(1) = r AndAlso transparency(3) = g AndAlso transparency(5) = b Then gray = 255
                    Case 3
                        Dim sample = CInt(current(x))
                        Dim index = sample * 3
                        If palette Is Nothing OrElse index + 2 >= palette.Length Then Throw New InvalidDataException("PNG paletis puudub piksli värv.")
                        gray = (299 * palette(index) + 587 * palette(index + 1) + 114 * palette(index + 2)) \ 1000
                        If transparency IsNot Nothing AndAlso sample < transparency.Length Then
                            Dim a = CInt(transparency(sample))
                            gray = (gray * a + 255 * (255 - a)) \ 255
                        End If
                    Case 4
                        Dim a = current(x * 2 + 1)
                        gray = (CInt(current(x * 2)) * a + 255 * (255 - a)) \ 255
                    Case Else
                        Dim a = current(x * 4 + 3)
                        Dim g = (299 * current(x * 4) + 587 * current(x * 4 + 1) + 114 * current(x * 4 + 2)) \ 1000
                        gray = (g * a + 255 * (255 - a)) \ 255
                End Select
                pixels(y * width + x) = CByte(Math.Clamp(gray, 0, 255))
            Next
            Dim swap = previous : previous = current : current = swap
        Next
        Return New GrayImage(width, height, pixels) With {.Dpi = dpi}
    End Function
End Class
