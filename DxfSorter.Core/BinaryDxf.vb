Imports System.Globalization
Imports System.IO
Imports System.Text

' Binaarne DXF ("AutoCAD Binary DXF") teisendatakse sõna-sõnalt ASCII DXF-iks: iga grupikood ja väärtus
' säilib, tekstibaidid jäävad samaks (R2007+ UTF-8, vanemad failid $DWGCODEPAGE koodilehes), seega
' edasine lugemine on sama mis tavalise ASCII DXF-i korral. Teisendus ei kasuta CAD-teeki ega kaota midagi.
Friend NotInheritable Class BinaryDxf
    Private Shared ReadOnly Sentinel As Byte() = Encoding.ASCII.GetBytes("AutoCAD Binary DXF" & vbCrLf).Concat({CByte(26), CByte(0)}).ToArray()

    Private Enum ValueKind
        Text
        Float
        Int16Value
        Int32Value
        Int64Value
        Bool
        Binary
    End Enum

    Friend Shared Function IsBinary(bytes As Byte()) As Boolean
        If bytes.Length < Sentinel.Length Then Return False
        For i = 0 To 17
            If bytes(i) <> Sentinel(i) Then Return False
        Next
        Return True
    End Function

    ' Grupikoodi väärtuse tüüp AutoCADi DXF-i viite järgi.
    Private Shared Function KindOf(code As Integer) As ValueKind
        Select Case code
            Case 310 To 319, 1004 : Return ValueKind.Binary
            Case 0 To 9, 100 To 102, 105, 300 To 309, 320 To 369, 390 To 399, 410 To 419, 430 To 439, 470 To 481, 999, 1000 To 1009 : Return ValueKind.Text
            Case 10 To 59, 110 To 149, 210 To 239, 460 To 469, 1010 To 1059 : Return ValueKind.Float
            Case 60 To 79, 170 To 179, 270 To 289, 370 To 389, 400 To 409, 1060 To 1070 : Return ValueKind.Int16Value
            Case 90 To 99, 420 To 429, 440 To 459, 1071 : Return ValueKind.Int32Value
            Case 160 To 169 : Return ValueKind.Int64Value
            Case 290 To 299 : Return ValueKind.Bool
            Case Else : Return ValueKind.Text
        End Select
    End Function

    Friend Shared Function ToAscii(bytes As Byte()) As Byte()
        Dim position = Sentinel.Length
        ' R13 ja uuemas on grupikood 2 baiti, R12 ja vanemas 1 bait (255 ja siis 2 baiti).
        If position + 2 > bytes.Length Then Throw Truncated()
        Dim wideCodes = HasWideCodes(bytes, position)
        Dim output As New MemoryStream(bytes.Length * 2)
        Dim crlf = New Byte() {13, 10}
        Dim finished = False
        While position < bytes.Length AndAlso Not finished
            Dim code As Integer
            If wideCodes Then
                If position + 2 > bytes.Length Then Throw Truncated()
                code = bytes(position) Or (CInt(bytes(position + 1)) << 8) : position += 2
            Else
                code = bytes(position) : position += 1
                If code = 255 Then
                    If position + 2 > bytes.Length Then Throw Truncated()
                    code = bytes(position) Or (CInt(bytes(position + 1)) << 8) : position += 2
                End If
            End If
            Dim line = Encoding.ASCII.GetBytes(code.ToString(CultureInfo.InvariantCulture).PadLeft(3))
            output.Write(line, 0, line.Length) : output.Write(crlf, 0, 2)
            Select Case KindOf(code)
                Case ValueKind.Text
                    Dim terminator = Array.IndexOf(bytes, CByte(0), position)
                    If terminator < 0 Then Throw Truncated()
                    output.Write(bytes, position, terminator - position)
                    If code = 0 AndAlso terminator - position = 3 AndAlso bytes(position) = &H45 AndAlso bytes(position + 1) = &H4F AndAlso bytes(position + 2) = &H46 Then finished = True
                    position = terminator + 1
                Case ValueKind.Float
                    Need(bytes, position, 8)
                    WriteText(output, FormatReal(BitConverter.ToDouble(bytes, position))) : position += 8
                Case ValueKind.Int16Value
                    Need(bytes, position, 2)
                    WriteText(output, BitConverter.ToInt16(bytes, position).ToString(CultureInfo.InvariantCulture)) : position += 2
                Case ValueKind.Int32Value
                    Need(bytes, position, 4)
                    WriteText(output, BitConverter.ToInt32(bytes, position).ToString(CultureInfo.InvariantCulture)) : position += 4
                Case ValueKind.Int64Value
                    Need(bytes, position, 8)
                    WriteText(output, BitConverter.ToInt64(bytes, position).ToString(CultureInfo.InvariantCulture)) : position += 8
                Case ValueKind.Bool
                    Need(bytes, position, 1)
                    WriteText(output, If(bytes(position) = 0, "0", "1")) : position += 1
                Case ValueKind.Binary
                    Need(bytes, position, 1)
                    Dim length = CInt(bytes(position)) : position += 1
                    Need(bytes, position, length)
                    WriteText(output, Convert.ToHexString(bytes, position, length)) : position += length
            End Select
            output.Write(crlf, 0, 2)
        End While
        If Not finished Then Throw Truncated()
        Return output.ToArray()
    End Function

    ' Esimene rühm on tavaliselt 0 "SECTION" (R13+: 00 00 'S', R12: 00 'S'). Kui fail algab millegi muuga (nt kommentaariga 999),
    ' vaadatakse $ACADVER järel olevat rühma 1 (01 00 "AC10xx" või 01 "AC10xx").
    Private Shared Function HasWideCodes(bytes As Byte(), start As Integer) As Boolean
        If bytes(start) = 0 Then Return bytes(start + 1) = 0
        Dim marker = Encoding.ASCII.GetBytes("$ACADVER")
        Dim limit = Math.Min(bytes.Length, 4096) - marker.Length - 3
        For i = start To limit
            Dim found = True
            For k = 0 To marker.Length - 1
                If bytes(i + k) <> marker(k) Then found = False : Exit For
            Next
            If found Then Return bytes(i + marker.Length + 2) = 0
        Next
        Throw New InvalidDataException("Binaarne DXF on vigane: algus ei ole tuntav grupikood. Salvesta joonis CAD-programmis uuesti DXF-ina.")
    End Function

    Private Shared Sub Need(bytes As Byte(), position As Integer, count As Integer)
        If position + count > bytes.Length Then Throw Truncated()
    End Sub

    Private Shared Sub WriteText(output As MemoryStream, text As String)
        Dim data = Encoding.ASCII.GetBytes(text)
        output.Write(data, 0, data.Length)
    End Sub

    ' Reaalarv ilma astendmärketa ("1E-05"), kuid täpsust kaotamata.
    Private Shared Function FormatReal(value As Double) As String
        If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then Return "0"
        Dim text = value.ToString("R", CultureInfo.InvariantCulture)
        If text.IndexOf("E"c) < 0 Then Return text
        text = value.ToString("F20", CultureInfo.InvariantCulture)
        If text.Contains(".") Then text = text.TrimEnd("0"c)
        Return If(text.EndsWith("."), text & "0", text)
    End Function

    Private Shared Function Truncated() As InvalidDataException
        Return New InvalidDataException("Binaarne DXF on vigane või kärbitud (fail lõpeb enne EOF-märki). Salvesta joonis CAD-programmis uuesti DXF-ina.")
    End Function
End Class
