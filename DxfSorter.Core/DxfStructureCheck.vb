Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

' Katkise DXF-i eelkontroll enne iga lugejat: netDxf DxfDocument.Load ei lõpe mõnel failil, mis on lõigatud
' kood/väärtus paari piirilt väljaspool ENTITIES-sektsiooni (CLASSES, TABLES, BLOCKS, OBJECTS). Kontroll on lineaarne
' ja kiire: iga SECTION peab saama ENDSEC-i, ENTITIES peab olemas olema ja grupikood peab olema täisarv. Faili lõpu
' 0/EOF puudumine ei ole viga (netDxf loeb sellise faili korralikult) ja EOF-ile järgnevaid ridu ei loeta.
' Asendab lugejate senise paaritu reaarvu keelu (kavand §11.1).
Public NotInheritable Class DxfStructureCheck
    Public Const IncompleteText As String = "Fail on poolik (tõenäoliselt katkenud kopeerimine)"

    Private Sub New()
    End Sub

    ''' <summary>Kontrollib faili struktuuri; viga = InvalidDataException eestikeelse põhjusega. Binaarset DXF-i ei kontrollita
    ''' (selle loeb BinaryDxf, mis annab kärbitud failile oma teate).</summary>
    Public Shared Sub Verify(bytes As Byte())
        If BinaryDxf.IsBinary(bytes) Then Return
        Dim lines = AsciiLines(bytes)
        UsableLineCount(lines, TrimmedCount(lines))
    End Sub

    ''' <summary>Loeb faili nagu eraldaja (CAD-is avatud fail jääb loetavaks, lukus fail annab "Sulge joonis …") ja kontrollib struktuuri.
    ''' Puhastaja, parandaja ja ettevalmistus kutsuvad seda enne netDxf-i laadimist (Drawing.ReadInputBytes on Core'i sisemine).</summary>
    Public Shared Sub VerifyFile(path As String)
        Verify(Drawing.ReadInputBytes(path))
    End Sub

    ''' <summary>Kontrollib ja loeb netDxf-iga. Kasuta iga sisendfaili jaoks DxfDocument.Load-i asemel.</summary>
    Public Shared Function Load(bytes As Byte()) As netDxf.DxfDocument
        Verify(bytes)
        Using stream As New MemoryStream(bytes, False)
            Return netDxf.DxfDocument.Load(stream)
        End Using
    End Function

    ''' <summary>Loeb faili nagu eraldaja (CAD-is avatud fail jääb loetavaks, lukus fail annab "Sulge joonis …"), kontrollib ja loeb netDxf-iga.</summary>
    Public Shared Function Load(path As String) As netDxf.DxfDocument
        Return Load(Drawing.ReadInputBytes(path))
    End Function

    Friend Shared Function Utf8BomLength(bytes As Byte()) As Integer
        Return If(bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF, 3, 0)
    End Function

    ' Struktuurisõnad on ASCII; Latin1 loeb iga baidi üheks märgiks.
    Friend Shared Function AsciiLines(bytes As Byte()) As String()
        Dim skip = Utf8BomLength(bytes)
        Return SplitLines(Encoding.Latin1.GetString(bytes, skip, bytes.Length - skip))
    End Function

    ''' <summary>Ridadeks: kui failis on LF, eemaldatakse CR; ainult-CR failis on CR reavahetus.</summary>
    Friend Shared Function SplitLines(text As String) As String()
        Return If(text.Contains(vbLf), text.Replace(vbCr, ""), text.Replace(vbCr, vbLf)).Split(ChrW(10))
    End Function

    ''' <summary>Ridade arv ilma lõpu tühjade, Ctrl-Z ja NUL ridadeta.</summary>
    Friend Shared Function TrimmedCount(lines As String()) As Integer
        Dim count = lines.Length
        While count > 0 AndAlso lines(count - 1).Trim().Trim(ChrW(26), ChrW(0)) = "" : count -= 1 : End While
        Return count
    End Function

    ''' <summary>Ridade arv, mida lugeda: kuni 0/EOF paarini (kaasa arvatud) või viimase täieliku paarini. Viskab, kui grupikood ei ole
    ''' täisarv, sektsioon jääb lõpetamata või ENTITIES puudub. Esimese rea alguse BOM (U+FEFF) ei ole viga.</summary>
    Public Shared Function UsableLineCount(lines As String(), count As Integer) As Integer
        Dim open As String = Nothing, inSection = False, expectName = False, hasEntities = False
        Dim index = 0
        While index + 1 < count
            ' UTF-8-na dekodeeritud faili (AutoCAD 2007+) esimene rida algab BOM-iga, kui failis on see olemas: .NET-i Trim
            ' U+FEFF-i ei eemalda ja see ei ole grupikoodi osa (senine paaritu reaarvu keeld lasi sellise faili läbi).
            Dim code = If(index = 0, lines(0).TrimStart(ChrW(&HFEFF)), lines(index)).Trim(), value = lines(index + 1).Trim(), number As Integer
            ' Nihkunud paar (nt tühi rida keskel või binaarne fail) ei ole poolik fail: teade nimetab rea.
            If Not Integer.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, number) Then Throw New InvalidDataException($"Vigane DXF: rida {index + 1} ei ole grupikood ('{Shorten(lines(index))}'). Fail on vigane või binaarne.")
            If expectName Then
                expectName = False
                If code = "2" Then
                    open = value
                    If value = "ENTITIES" Then hasEntities = True
                End If
            End If
            If code = "0" Then
                Select Case value
                    Case "SECTION"
                        If inSection Then Throw Incomplete(open)
                        inSection = True : expectName = True : open = Nothing
                    Case "ENDSEC"
                        If Not inSection Then Throw New InvalidDataException("Vigane DXF: ENDSEC ilma SECTION-ita (rida " & (index + 2).ToString(CultureInfo.InvariantCulture) & ").")
                        inSection = False
                    Case "EOF"
                        If inSection Then Throw Incomplete(open)
                        index += 2
                        Exit While
                End Select
            End If
            index += 2
        End While
        If inSection Then Throw Incomplete(open)
        If Not hasEntities Then Throw New InvalidDataException("DXF-is puudub ENTITIES sektsioon.")
        Return index
    End Function

    Private Shared Function Incomplete(section As String) As InvalidDataException
        Return New InvalidDataException(IncompleteText & ": sektsioon " & If(section, "?") & " ei lõpe (puudub ENDSEC). Küsi joonis uuesti.")
    End Function

    ' Vigase rea lühend veateate jaoks: kontrollmärgid asendatakse ja pikkus piiratakse.
    Private Shared Function Shorten(line As String) As String
        Dim text = Regex.Replace(line.Trim(), "[\x00-\x1F]", "?")
        Return If(text.Length > 30, text.Substring(0, 30) & "…", text)
    End Function
End Class
