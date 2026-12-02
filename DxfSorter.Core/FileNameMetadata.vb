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

    Private Shared ReadOnly PiecePattern As New Regex("[^ _\-]+", RegexOptions.CultureInvariant)
    Private Shared ReadOnly PositionToken As New Regex("^(?:POSITSIOON|POSITION|POZYCJA|POZ|POS|ПОЗ)\.?\s*[:=]?\s*(\d+[A-Za-z]?)$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly ThicknessToken As New Regex("^(?:(?:S|T|С)\s*[:=]?\s*(\d+(?:[.,]\d+)?)|(\d+(?:[.,]\d+)?)\s*MM)$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly QuantityToken As New Regex("^(\d+)\s*(?:TK|TÜKKI|PCS|PC|ST|STK|ШТ|KPL)\.?$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
    Private Shared ReadOnly Suffixes As String() = {"_ettevalmistatud", "_import", "_pilt", "_pdf", "_puhas"}

    Private Sub New(stem As String, name As String, position As String, thickness As String, quantity As Integer?)
        Me.Stem = stem : Me.Name = name : Me.Position = position : Me.Thickness = thickness : Me.Quantity = quantity
    End Sub

    Public Shared Function Parse(path As String) As FileNameMetadata
        Dim stem = If(path Is Nothing, "", IO.Path.GetFileNameWithoutExtension(path))
        While True
            Dim suffix = Suffixes.FirstOrDefault(Function(value) stem.EndsWith(value, StringComparison.OrdinalIgnoreCase))
            If suffix Is Nothing Then Exit While
            stem = stem.Substring(0, stem.Length - suffix.Length)
        End While
        Dim position As String = Nothing, thickness As String = Nothing, quantity As Integer? = Nothing
        Dim pieces = PiecePattern.Matches(stem)
        Dim kept As New List(Of String)
        Dim firstToken = -1
        ' Esimene tükk on nimi. Mitmesõnaline tunnus võib sisaldada tühikut (nt "pos. 7", "4 mm", "3 tk").
        For index = 0 To pieces.Count - 1
            Dim piece = pieces(index)
            If index > 0 Then
                Dim consumed = 0
                If index + 1 < pieces.Count Then
                    Dim following = pieces(index + 1)
                    Dim gap = stem.Substring(piece.Index + piece.Length, following.Index - piece.Index - piece.Length)
                    If gap.All(Function(c) c = " "c) AndAlso TryReadToken(piece.Value & " " & following.Value, position, thickness, quantity) Then consumed = 2
                End If
                If consumed = 0 AndAlso TryReadToken(piece.Value, position, thickness, quantity) Then consumed = 1
                If consumed > 0 Then
                    If firstToken < 0 Then firstToken = piece.Index
                    index += consumed - 1
                    Continue For
                End If
            End If
            kept.Add(piece.Value)
        Next
        ' Nimi kuni esimese tunnuseni algses kirjapildis (nt "090926-1" jääb sidekriipsuga).
        Dim name = If(firstToken > 0, stem.Substring(0, firstToken).Trim(" "c, "_"c, "-"c, "."c), String.Join("_", kept))
        If name = "" Then name = stem
        Return New FileNameMetadata(stem, name, position, thickness, quantity)
    End Function

    Private Shared Function TryReadToken(token As String, ByRef position As String, ByRef thickness As String, ByRef quantity As Integer?) As Boolean
        If position Is Nothing Then
            Dim match = PositionToken.Match(token)
            If match.Success Then
                position = match.Groups(1).Value
                Return True
            End If
        End If
        If quantity Is Nothing Then
            Dim match = QuantityToken.Match(token)
            Dim value As Integer
            If match.Success AndAlso Integer.TryParse(match.Groups(1).Value, NumberStyles.Integer, CultureInfo.InvariantCulture, value) AndAlso value > 0 Then
                quantity = value
                Return True
            End If
        End If
        If thickness Is Nothing Then
            Dim match = ThicknessToken.Match(token)
            If match.Success Then
                Dim raw = If(match.Groups(1).Success, match.Groups(1).Value, match.Groups(2).Value).Replace(","c, "."c)
                Dim value As Decimal
                If Decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, value) AndAlso value > 0 AndAlso value <= 500 Then
                    thickness = value.ToString("0.############################", CultureInfo.InvariantCulture)
                    Return True
                End If
            End If
        End If
        Return False
    End Function
End Class
