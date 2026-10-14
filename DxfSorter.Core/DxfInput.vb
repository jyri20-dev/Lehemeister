Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Public Partial Class Drawing
    Private Shared ReadOnly CodePageHeader As New Regex("\$DWGCODEPAGE[ \t]*(?:\r\n|\n|\r)[ \t]*3[ \t]*(?:\r\n|\n|\r)([^\r\n]*)", RegexOptions.CultureInvariant)

    ' DXF-i baidid tekstiks. R2007+ (AC1021) on UTF-8, vanemad failid on $DWGCODEPAGE koodilehes
    ' (puudumisel Windows-1252). BOM jäetakse välja. Vigase UTF-8 korral loetakse tekst
    ' päise koodilehega (vaikimisi Windows-1252) ja lisatakse hoiatus; cadBytes saab siis
    ' UTF-8 koopia, et netDxf loeks sama teksti.
    Private Function DecodeText(bytes As Byte(), isUnicode As Boolean, ByRef cadBytes As Byte()) As String
        Dim skip = If(bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF, 3, 0)
        Dim header = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 262144))
        Dim headerEnd = header.IndexOf("ENDSEC", StringComparison.Ordinal)
        If headerEnd >= 0 Then header = header.Substring(0, headerEnd)
        ' Väärtuse rida võib olla tühi; reavahetus on CRLF, LF või CR.
        Dim page = CodePageHeader.Match(header)
        Dim pageName = If(page.Success, page.Groups(1).Value.Trim(), "")
        Dim ansi As Encoding = If(pageName <> "", FindCodePage(pageName), Nothing)
        ' UTF-8 loetakse rangelt R2007+, UTF-8 BOM-iga ja $DWGCODEPAGE = UTF-8 failidel; vigased baidid ei muutu vaikselt U+FFFD märkideks.
        If isUnicode OrElse skip > 0 OrElse (ansi IsNot Nothing AndAlso ansi.CodePage = 65001) Then
            Try
                Dim decoded = New UTF8Encoding(False, True).GetString(bytes, skip, bytes.Length - skip)
                cadBytes = NetDxfSource(bytes, 65001)
                Return decoded
            Catch ex As DecoderFallbackException
                Dim fallback = If(ansi IsNot Nothing AndAlso ansi.CodePage <> 65001, ansi, Encoding.GetEncoding(1252))
                Warnings.Add($"Joonis on UTF-8 kodeeringus, kuid sisaldab vigaseid UTF-8 baite. Tekst loetakse koodilehena {fallback.CodePage}; kontrolli täpitähti ja nimesid.")
                Dim text = fallback.GetString(bytes, skip, bytes.Length - skip)
                cadBytes = NetDxfSource(New UTF8Encoding(False).GetBytes(text), 65001)
                Return text
            End Try
        End If
        If pageName <> "" AndAlso ansi Is Nothing AndAlso Array.Exists(bytes, Function(b) b >= &H80) Then Warnings.Add($"Tundmatu koodileht '{pageName}' ($DWGCODEPAGE). Tekst loetakse Windows-1252 kodeeringus; täpitähed ja muu mitte-ladina tekst võivad olla valed.")
        Dim encoding1252 = If(ansi, Encoding.GetEncoding(1252))
        cadBytes = NetDxfSource(bytes, encoding1252.CodePage)
        Return encoding1252.GetString(bytes, skip, bytes.Length - skip)
    End Function

    ' netDxf loeb R2000–R2006 faili teksti $DWGCODEPAGE nime "ANSI_<number>" järgi (number = Windowsi koodileht, 8859_n on samuti
    ' lubatud), kuid ei tunne nimesid DOS866, BIG5, GB2312, KSC5601, JOHAB, MACINTOSH, UTF-8 jt: laadimine annab Nothing ja eksport
    ' ebaõnnestub. Päisesse kirjutatakse seetõttu tegelik koodileht kujul ANSI_<number>; baidid jäävad samaks. R2007+ on netDxf-ile alati UTF-8.
    Private Shared Function NetDxfSource(bytes As Byte(), codePage As Integer) As Byte()
        Dim head = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 262144))
        Dim version = Regex.Match(head.Substring(0, Math.Min(head.Length, 4096)), "AC(\d{4})")
        If version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021 Then Return bytes
        Dim headerEnd = head.IndexOf("ENDSEC", StringComparison.Ordinal)
        If headerEnd >= 0 Then head = head.Substring(0, headerEnd)
        Dim page = CodePageHeader.Match(head)
        If Not page.Success Then Return bytes
        Dim value = Encoding.ASCII.GetBytes("ANSI_" & codePage.ToString(CultureInfo.InvariantCulture))
        Dim current = page.Groups(1)
        If current.Value = Encoding.ASCII.GetString(value) Then Return bytes
        Dim result(bytes.Length - current.Length + value.Length - 1) As Byte
        Buffer.BlockCopy(bytes, 0, result, 0, current.Index)
        Buffer.BlockCopy(value, 0, result, current.Index, value.Length)
        Buffer.BlockCopy(bytes, current.Index + current.Length, result, current.Index + value.Length, bytes.Length - current.Index - current.Length)
        Return result
    End Function

    ' Peaakna siltide otsing (HasDetailLabels) loeb faili netDxf-iga: see saab sama päise nagu eraldaja eksport (NetDxfSource), et
    ' iga koodileht, mida eraldaja loeb (DOS866, BIG5, MACINTOSH jt), jõuaks eraldajasse. Binaarne fail ja tundmatu koodileht jäävad muutmata.
    Friend Shared Function NetDxfInput(bytes As Byte()) As Byte()
        If BinaryDxf.IsBinary(bytes) Then Return bytes
        Dim header = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 262144))
        Dim headerEnd = header.IndexOf("ENDSEC", StringComparison.Ordinal)
        If headerEnd >= 0 Then header = header.Substring(0, headerEnd)
        Dim page = CodePageHeader.Match(header)
        Dim pageEncoding = If(page.Success, FindCodePage(page.Groups(1).Value.Trim()), Nothing)
        Return If(pageEncoding Is Nothing, bytes, NetDxfSource(bytes, pageEncoding.CodePage))
    End Function

    ' Vigase rea lühend veateate jaoks: kontrollmärgid asendatakse ja pikkus piiratakse.
    Private Shared Function Shorten(line As String) As String
        Dim text = Regex.Replace(line.Trim(), "[\x00-\x1F]", "?")
        Return If(text.Length > 30, text.Substring(0, 30) & "…", text)
    End Function

    ' Binaarne DXF muudetakse ASCII DXF-iks; ASCII DXF jääb muutmata. DWG-d eraldaja ise ei loe: peaaken teisendab selle
    ' enne eraldajat GitHubi olemasoleva teega (NativeDwgConversion, ACadSharp 3.8.0), teist DWG-lugejat ei tehta.
    Private Function ConvertToAsciiDxf(path As String, bytes As Byte()) As Byte()
        If BinaryDxf.IsBinary(bytes) Then Return BinaryDxf.ToAscii(bytes)
        If IsDwg(bytes) Then Throw New InvalidDataException("Fail on DWG-joonis (päis " & Encoding.ASCII.GetString(bytes, 0, 6) & "). Ava see peaaknas nupuga 'Ava CAD-fail…': DWG teisendatakse enne detailide eraldamist DXF-iks.")
        Return bytes
    End Function

    ' DWG päis on "AC" + 4 numbrit (AC1018) või vanem "AC1.50", "AC2.10"; MicroStationi DWG "MC0.0". DXF algab alati grupikoodiga.
    Public Shared Function IsDwg(bytes As Byte()) As Boolean
        If bytes Is Nothing OrElse bytes.Length < 6 OrElse BinaryDxf.IsBinary(bytes) Then Return False
        Dim digit = Function(b As Byte) b >= &H30 AndAlso b <= &H39
        If bytes(0) = &H41 AndAlso bytes(1) = &H43 AndAlso digit(bytes(2)) AndAlso (digit(bytes(3)) OrElse bytes(3) = &H2E) Then Return True
        Return bytes(0) = &H4D AndAlso bytes(1) = &H43 AndAlso bytes(2) = &H30 AndAlso bytes(3) = &H2E
    End Function

    ' Faili sisu järgi (mitte laiendi järgi): kas fail on DWG. Peaaken suunab sellise faili DWG-teele ka siis, kui laiend on .dxf.
    Public Shared Function IsDwgFile(path As String) As Boolean
        Try
            Using input As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Dim head(5) As Byte
                Dim read = input.Read(head, 0, head.Length)
                Return read = head.Length AndAlso IsDwg(head)
            End Using
        Catch ex As IOException
            ' Lukus või puuduv fail ei ole tuvastatav DWG: lugeja (ReadInputBytes) annab seejärel arusaadava teate ("Sulge joonis …").
            Return False
        End Try
    End Function

    ' $DWGCODEPAGE väärtusele (ANSI_1251, DOS866, BIG5, 8859_5 jt) vastav kodeering või Nothing, kui koodilehte ei tunta.
    Private Shared Function FindCodePage(name As String) As Encoding
        Dim number = CodePageNumber(name)
        If number = 0 Then Return Nothing
        Try
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            ' Koodileht peab olema ASCII-ühilduv (UTF-16, EBCDIC jms ei sobi DXF-i jaoks).
            Dim result = Encoding.GetEncoding(number)
            Dim probe = result.GetBytes("0")
            Return If(probe.Length = 1 AndAlso probe(0) = &H30, result, Nothing)
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return Nothing
        End Try
    End Function

    ' AutoCADi $DWGCODEPAGE nimele vastav Windowsi koodilehe number; 0 = nime ei tunta. Suur- ja väiketähed ning
    ' eraldajad (_ - . tühik) ei loe: ANSI_1251, ansi-1251, CP1251 ja Windows-1251 on sama koodileht.
    '   ANSI_874 932 936 949 950 1250-1258 1361, DOS437 720 737 775 850 852 855 857 860-866 869 874 932 936 949 950,
    '   8859_1..9 11 13 15 (ISO8859-n), ASCII, BIG5, GB2312, KSC5601, JOHAB, MACINTOSH, SJIS, KOI8R, KOI8U, UTF-8.
    Public Shared Function CodePageNumber(name As String) As Integer
        If name Is Nothing Then Return 0
        Dim key = Regex.Replace(name.Trim().ToUpperInvariant(), "[\s_.\-]", "")
        Dim m = Regex.Match(key, "^(?:ANSI|DOS|CP|WINDOWS|WIN|IBM|OEM)(\d{3,5})$", RegexOptions.CultureInvariant)
        If m.Success Then Return Integer.Parse(m.Groups(1).Value, CultureInfo.InvariantCulture)
        m = Regex.Match(key, "^(?:ISO)?8859(\d{1,2})$", RegexOptions.CultureInvariant)
        If m.Success Then
            Dim part = Integer.Parse(m.Groups(1).Value, CultureInfo.InvariantCulture)
            Select Case part
                Case 1 To 9 : Return 28590 + part
                Case 11 : Return 874
                Case 13 : Return 28603
                Case 15 : Return 28605
                Case Else : Return 0
            End Select
        End If
        Select Case key
            Case "ASCII", "USASCII" : Return 1252
            Case "BIG5" : Return 950
            Case "GB2312", "GBK" : Return 936
            Case "KSC5601", "KSC56011987", "UHC", "EUCKR" : Return 949
            Case "JOHAB" : Return 1361
            Case "MACINTOSH", "MACROMAN", "MAC" : Return 10000
            Case "SJIS", "SHIFTJIS" : Return 932
            Case "KOI8R" : Return 20866
            Case "KOI8U" : Return 21866
            Case "UTF8" : Return 65001
        End Select
        Return 0
    End Function
End Class
