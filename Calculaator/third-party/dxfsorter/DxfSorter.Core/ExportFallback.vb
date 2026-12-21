Imports System.Globalization
Imports System.IO

Public Partial Class Drawing
    ' Objekte, mida algdokumendist ei leitud ja mis ehitati tekstist uuesti (hoiatus ekspordi lõpus).
    Private simplifiedCopies As Integer

    ' Algdokument netDxf-ina (objektide täpseks kopeerimiseks). Nothing, kui netDxf ei suuda faili lugeda (nt SPLINE ilma
    ' kontrollpunktideta): siis kirjutatakse detaili objektid tekstist uuesti (värvid ja joonetüübid võivad kaduda) ja
    ' eksport ei peatu arusaamatu veaga. Joonise ühikud loetakse päisest.
    Private Function LoadSourceDocument(ByRef fallbackUnits As netDxf.Units.DrawingUnits?) As netDxf.DxfDocument
        ' Esmalt terve lähtefail, siis kitsendatud (CadSource.vb: ainult eksporditavad objektitüübid), lõpuks joonise andmetest ehitamine.
        Dim document = TryLoadNetDxf(sourceBytes)
        If document Is Nothing Then document = TryLoadNetDxf(NarrowCadSource(sourceBytes))
        If document IsNot Nothing Then Return document
        fallbackUnits = HeaderUnits()
        AddExportWarning("Joonise CAD-struktuuri ei saanud täielikult lugeda (nt SPLINE ilma kontrollpunktideta): detailid salvestati ainult joonte, kaarte, ringide ja polüjoonte andmetega. Kihtide värvid ja joonetüübid võivad kaduda, kontrolli salvestatud faile.")
        Return Nothing
    End Function

    ' Joonise ühikud päise $INSUNITS järgi; Nothing, kui päises pole või väärtus ei ole tuntud.
    Private Function HeaderUnits() As netDxf.Units.DrawingUnits?
        For i = 0 To Math.Min(pairs.Count, firstEntity) - 2
            If pairs(i).Code = 9 AndAlso pairs(i).Value.Trim() = "$INSUNITS" AndAlso pairs(i + 1).Code = 70 Then
                Dim code As Integer
                If Integer.TryParse(pairs(i + 1).Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, code) AndAlso [Enum].IsDefined(GetType(netDxf.Units.DrawingUnits), code) Then Return CType(code, netDxf.Units.DrawingUnits)
                Return Nothing
            End If
        Next
        Return Nothing
    End Function

    ' Sama hoiatus ei kordu, kui eksporti tehakse mitu korda (nt koos infoteksti ja ilma).
    Private Sub AddExportWarning(text As String)
        If Not Warnings.Contains(text) Then Warnings.Add(text)
    End Sub

    Private Sub ReportSimplifiedCopies()
        If simplifiedCopies > 0 Then AddExportWarning("Salvestamisel ei leitud algdokumendist " & simplifiedCopies.ToString(CultureInfo.InvariantCulture) & " objekti: need kirjutati joonise andmetest uuesti (värv ja joonetüüp võivad kaduda).")
        simplifiedCopies = 0
    End Sub
End Class
