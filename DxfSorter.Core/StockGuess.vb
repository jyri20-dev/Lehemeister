Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text.RegularExpressions

' 1.44.0: lehe paksus avatud joonise tekstist (t=3, PL 3, plaat 300x150x3, paksus 3) või failinimest (…_s3_…, 3mm). Ainult siis, kui vastus on
' ühene: mitu erinevat paksust või vastuolu failinime ja teksti vahel jätab paksuse kasutaja valida.
Public NotInheritable Class StockGuess
    ' „300x150x40“ üksi võib olla painutatud detaili gabariit: paksuseks loetakse kolmas arv ainult siis, kui tekst räägib plaadist või paksusest.
    Private Shared ReadOnly Speaks As New Regex("(?i)\b[st]\s*=|\bPL|plaat|plate|plåt|blech|levy|\bleht|sheet|paksus|thick|vahvuus|tjocklek|dicke|st[äa]rke", RegexOptions.CultureInvariant)

    Private Shared ReadOnly Millimetres As New Regex("(?i)(?<![\d.,])(\d+(?:[.,]\d+)?)\s*mm(?![a-zõäöü])", RegexOptions.CultureInvariant)
    Private Shared ReadOnly Hole As New Regex("(?i)(?<![a-zõäöü])(ava|auk|hole|bore|reikä)(?![a-zõäöü])|[øØ⌀]", RegexOptions.CultureInvariant)
    ' „_s3_“, „ t=3“: tähis on omaette sõna ja nimes on enne seda midagi muud kui ühekohaline positsioon.
    Private Shared ReadOnly Tagged As New Regex("(?i)[ _][st]\s*=?\s*\d+(?:[.,]\d+)?(?=$|[ _\-])|[st]\s*=\s*\d", RegexOptions.CultureInvariant)

    ''' <summary>Paksus mm; 0: ei leitud või ei ole ühene.</summary>
    Public ReadOnly Property Thickness As Double
    ''' <summary>Paksus tuli ainult failinimest.</summary>
    Public ReadOnly Property FromName As Boolean

    Private Sub New(thickness As Double, fromName As Boolean)
        Me.Thickness = thickness
        Me.FromName = fromName
    End Sub

    Public Shared Function Find(fileName As String, texts As IEnumerable(Of String)) As StockGuess
        Dim fits = Function(value As Double) value >= 0.3 AndAlso value <= 40
        Dim written = texts.Where(Function(text) Not String.IsNullOrWhiteSpace(text) AndAlso Speaks.IsMatch(text)).Select(Function(text) Laser.LaserPrep.ThicknessFrom(text)).
            Where(Function(value) value.HasValue AndAlso fits(value.Value)).Select(Function(value) value.Value).Distinct().Take(2).ToList()
        Dim named As Double
        If Not Double.TryParse(FileNameMetadata.Parse(fileName).Thickness, NumberStyles.Number, CultureInfo.InvariantCulture, named) OrElse Not fits(named) Then named = 0
        ' Mitu mm-arvu nimes („ava 12mm plaat 3mm“) või lühike tähis numbri kõrval („A-S1“) ei ütle paksust.
        Dim stem = IO.Path.GetFileNameWithoutExtension(If(fileName, ""))
        If Millimetres.Matches(stem).Select(Function(found) found.Groups(1).Value.Replace(","c, "."c)).Distinct().Count() > 1 OrElse Hole.IsMatch(stem) Then named = 0
        If named > 0 AndAlso Millimetres.Matches(stem).Count = 0 AndAlso Not Tagged.IsMatch(stem) Then named = 0
        If written.Count > 1 Then Return New StockGuess(0, False)
        If written.Count = 0 Then Return New StockGuess(named, named > 0)
        If named > 0 AndAlso Math.Abs(named - written(0)) > 0.001 Then Return New StockGuess(0, False)
        Return New StockGuess(written(0), False)
    End Function
End Class
