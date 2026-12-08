Imports System.IO
Imports DxfSorter.Bending

' Materjal joonise tekstist (sünteetilised tekstid ja PDF): tähis → Bystronicu materjal, mitu materjali, tabelita materjal, puuduv paksus, sama nimega PDF.
Friend Module DrawingMaterialRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Joonise materjal: " & message)
    End Sub

    Public Sub Run()
        Dim data = BystronicData.LoadEmbedded()
        For Each pair In {("S355J2+N", "S355MC"), ("S355MC", "S355MC"), ("S235JRC", "S235JR"), ("AISI 304", "1.4301"), ("1.4307", "1.4301"),
                          ("AISI316L", "1.4401"), ("1.4404", "1.4401"), ("EN AW-5754", "AW5754"), ("DX51D+Z275", "DX51D"), ("Hardox 450", "Hardox 400-450")}
            Dim name = DrawingMaterial.TableName(pair.Item1)
            Expect(name = pair.Item2 AndAlso data.Material(name) IsNot Nothing, pair.Item1 & " → " & name)
        Next
        Expect(DrawingMaterial.TableName("EN AW-5083") Is Nothing, "tabelita alumiinium")

        Dim steel = DrawingMaterial.Recognize("Materjal: S355J2  Paksus 3 mm  Mass 1,2 kg", data, 3)
        Expect(steel IsNot Nothing AndAlso steel.Name = "S355MC" AndAlso steel.Token = "S355J2", "S355J2 t3")
        Dim stainless = DrawingMaterial.Recognize("MATERIAL AISI 304 2B; AISI304", data, 2)
        Expect(stainless IsNot Nothing AndAlso stainless.Name = "1.4301", "AISI 304 kaks kirjapilti")
        Dim mixed = DrawingMaterial.Recognize("Pos 1 S355MC, pos 2 AISI 304", data, 3)
        Expect(mixed IsNot Nothing AndAlso mixed.Name = "" AndAlso mixed.Note.Contains("mitu materjali"), "mitu materjali")
        Dim aluminium = DrawingMaterial.Recognize("EN AW-5083 H111", data, 4)
        Expect(aluminium IsNot Nothing AndAlso aluminium.Name = "" AndAlso aluminium.Note.Contains("ei ole painutustabelit"), "tabelita materjal")
        Dim noThickness = DrawingMaterial.Recognize("S235JR", data, 2)
        Expect(noThickness IsNot Nothing AndAlso noThickness.Name = "" AndAlso noThickness.Note.Contains("paksust"), "S235JR t2 tabelis puudub")
        Expect(DrawingMaterial.Recognize("Mõõdud mm, üldtolerants ISO 2768-m", data, 3) Is Nothing, "materjalita tekst")

        Dim folder = Path.Combine(Path.GetTempPath(), "Material-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim stepFile = Path.Combine(folder, "detail-1.step")
            File.WriteAllText(stepFile, "")
            Expect(DrawingMaterial.CompanionPdf(stepFile) Is Nothing, "PDF-ita STEP")
            Dim pdf = Path.Combine(folder, "DETAIL-1.pdf")
            GeometrySourceRegression.WriteTextPdf(pdf, "Materjal: AISI 304 (2B)")
            Expect(String.Equals(DrawingMaterial.CompanionPdf(stepFile), pdf, StringComparison.OrdinalIgnoreCase), "sama nimega PDF")
            Expect(DrawingMaterial.CompanionPdf(pdf) = pdf, "PDF ise")
            Dim text = DxfSorter.Import.PdfImporter.PlainText(pdf)
            Dim fromPdf = DrawingMaterial.Recognize(text, data, 2)
            Expect(fromPdf IsNot Nothing AndAlso fromPdf.Name = "1.4301", "PDF-i tekst: " & text)
        Finally
            Directory.Delete(folder, True)
        End Try
        Console.WriteLine("PASS: joonise materjal — S355/S235/AISI/1.44xx/AW/DX/Hardox tähised, mitu materjali, tabelita materjal ja puuduv paksus jätavad valiku samaks, sama nimega PDF-i tekst.")
    End Sub
End Module
