Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions

' Detaili andmed failinimest, kui joonisel endal silte pole (sildita režiim): nt "090926-1_pos1_s4_1tk_P.dwg" annab
' nime "090926-1", positsiooni 1, paksuse 4 ja koguse 1. Tunnused on märgid "_", "-", " " või "." vahel:
'   pos7 / poz7 / pos.7 / position 7    -> positsioon
'   s4 / s=4 / t4 / 4mm / 2.5mm / 2,5mm -> paksus (mm)
'   3tk / 3 tk / 3pcs / 3шт / 3st       -> kogus
' Nimi on ülejäänud tüvi ilma nende tunnusteta; tühja jäägi korral terve tüvi. Ettevalmistuse liide "_ettevalmistatud" ja impordi
' liited "_import", "_pilt", "_pdf" jäetakse nimest välja.
Public NotInheritable Class FileNameMetadata
    Public ReadOnly Property Stem As String
    Public ReadOnly Property Name As String
    ' Nothing = failinimes ei ole
    Public ReadOnly Property Position As String
    Public ReadOnly Property Thickness As String
    Public ReadOnly Property Quantity As Integer?

    Private Shared ReadOnly Separator As New Regex("[ _\-]+", RegexOptions.CultureInvariant)
    Private Shared ReadOnly PositionToken As New Regex("^(?:POSITSIOON|POSITION|POZYCJA|POZ|POS|ПОЗ)\.?\s*[:=]?\s*(\d+[A-Za-z]?)$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly ThicknessToken As New Regex("^(?:(?:S|T|С)\s*[:=]?\s*(\d+(?:[.,]\d+)?)|(\d+(?:[.,]\d+)?)\s*MM)$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly QuantityToken As New Regex("^(\d+)\s*(?:TK|TÜKKI|PCS|PC|ST|STK|ШТ|KPL)\.?$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly Suffixes As String() = {"_ettevalmistatud", "_import", "_pilt", "_pdf", "_puhas"}

    Private Sub New(stem As String, name As String, position As String, thickness As String, quantity As Integer?)
        Me.Stem = stem : Me.Name = name : Me.Position = position : Me.Thickness = thickness : Me.Quantity = quantity
    End Sub

    Public Shared Function Parse(path As String) As FileNameMetadata
        Dim stem = If(path Is Nothing, "", IO.Path.GetFileNameWithoutExtension(path))
        For Each suffix In Suffixes
            While stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                stem = stem.Substring(0, stem.Length - suffix.Length)
            End While
        Next
        Dim position As String = Nothing, thickness As String = Nothing, quantity As Integer? = Nothing
        Dim kept As New List(Of String)
        ' Tunnuseid otsitakse ainult tükkidest, mis ei ole esimene (esimene tükk on nimi, nt "s4" nimelist joonist ei loeta paksuseks).
        Dim pieces = Separator.Split(stem).Where(Function(piece) piece <> "").ToList()
        For index = 0 To pieces.Count - 1
            Dim piece = pieces(index)
            Dim match As Match
            If index > 0 Then
                match = PositionToken.Match(piece)
                If match.Success AndAlso position Is Nothing Then
                    position = match.Groups(1).Value : Continue For
                End If
                match = QuantityToken.Match(piece)
                If match.Success AndAlso quantity Is Nothing Then
                    Dim value As Integer
                    If Integer.TryParse(match.Groups(1).Value, NumberStyles.Integer, CultureInfo.InvariantCulture, value) AndAlso value > 0 Then
                        quantity = value : Continue For
                    End If
                End If
                match = ThicknessToken.Match(piece)
                If match.Success AndAlso thickness Is Nothing Then
                    Dim raw = If(match.Groups(1).Success, match.Groups(1).Value, match.Groups(2).Value).Replace(","c, "."c)
                    Dim value As Decimal
                    If Decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, value) AndAlso value > 0 AndAlso value <= 500 Then
                        thickness = value.ToString("0.############################", CultureInfo.InvariantCulture) : Continue For
                    End If
                End If
            End If
            kept.Add(piece)
        Next
        ' Nimi: tükid kuni esimese tunnuseni algses kirjapildis (nt "090926-1" jääb sidekriipsuga), muidu kõik alles jäänud tükid.
        Dim name As String
        Dim firstToken = FirstTokenIndex(stem)
        If firstToken > 0 Then
            name = stem.Substring(0, firstToken).Trim(" "c, "_"c, "-"c, "."c)
        Else
            name = String.Join("_", kept)
        End If
        If name = "" Then name = stem
        Return New FileNameMetadata(stem, name, position, thickness, quantity)
    End Function

    ' Esimese tunnuse (pos/s/tk) alguskoht tüves; -1, kui tunnuseid pole.
    Private Shared Function FirstTokenIndex(stem As String) As Integer
        Dim offset = 0
        Dim first = True
        For Each piece In Separator.Split(stem)
            Dim at = stem.IndexOf(piece, offset, StringComparison.Ordinal)
            If piece <> "" AndAlso Not first AndAlso (PositionToken.IsMatch(piece) OrElse QuantityToken.IsMatch(piece) OrElse ThicknessToken.IsMatch(piece)) Then Return at
            If piece <> "" Then first = False
            offset = at + piece.Length
        Next
        Return -1
    End Function
End Class
