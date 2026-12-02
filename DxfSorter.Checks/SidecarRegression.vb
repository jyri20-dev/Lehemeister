Imports System.IO
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities
Imports System.Globalization

' Andmefail "<väljund>.dxf.json" (PartSidecar) eraldaja väljundile: skeem, päritolud, räsid, programmi versioon ja commit.
' Kirjutatud failid kontrollib CI lisaks ezdxf-iga (verify_sidecars.py). (Lõikedetaili osa eemaldati 1.6.0-s koos DrawingPrep-iga.)
Module SidecarRegression
    Private output As String
    Private temp As String
    Private ReadOnly failures As New List(Of String)

    Public Sub Run()
        temp = Path.Combine(Path.GetTempPath(), "DxfSorter-sidecar-" & Guid.NewGuid().ToString("N"))
        output = Path.Combine(temp, "out")
        Directory.CreateDirectory(output)
        failures.Clear()
        Try
            Check("Andmefail: programmi versioon ja commit", AddressOf ToolIdentityChecks)
            Check("Andmefail: eraldaja väljund (kogus, paksus, Paksuseta, algfail)", AddressOf SorterSidecars)
            Check("Andmefail: eraldaja positsioonitabel (position_label ja table_header päritolud)", AddressOf SorterPositionTable)
            Check("Andmefail: eraldaja väljund koos infotekstiga (removed.label_text = false)", AddressOf SorterWithLabels)
            Check("Andmefail: parandatud väljade päritolu ja sildita teisenduse algfail", AddressOf SorterOperatorOrigins)
            Check("Andmefail: olemasolev andmefail annab ainult sellele detailile salvestusvea", AddressOf SorterSidecarCollision)
        Finally
            Try
                Directory.Delete(temp, True)
            Catch ex As IOException
            End Try
        End Try
        If failures.Count > 0 Then Throw New Exception("Andmefaili kontrollid ebaõnnestusid (" & failures.Count.ToString(CultureInfo.InvariantCulture) & "):" & Environment.NewLine & String.Join(Environment.NewLine, failures))
        Console.WriteLine("PASS: andmefailid: versioon ja commit, eraldaja väljund, positsioonitabel, infotekstiga eksport, olemasoleva andmefaili salvestusviga.")
    End Sub

    Private Sub Check(name As String, action As Action)
        Try
            action()
        Catch ex As Exception
            failures.Add(name & ": " & ex.Message)
        End Try
    End Sub

    Private Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    Private Function Read(dxfPath As String) As JsonElement
        Dim sidecar = DxfSorter.PartSidecar.PathFor(dxfPath)
        Require(File.Exists(sidecar), "andmefail puudub: " & sidecar)
        Using document = JsonDocument.Parse(File.ReadAllText(sidecar))
            Return document.RootElement.Clone()
        End Using
    End Function

    Private Function Field(element As JsonElement, ParamArray path As String()) As String
        Dim current = element
        For Each name In path
            current = current.GetProperty(name)
        Next
        Return If(current.ValueKind = JsonValueKind.Null, Nothing, If(current.ValueKind = JsonValueKind.String, current.GetString(), current.GetRawText()))
    End Function

    Private Sub ToolIdentityChecks()
        Require(Not String.IsNullOrWhiteSpace(DxfSorter.ToolIdentity.Version) AndAlso Not DxfSorter.ToolIdentity.Version.Contains("+"c), "versioon ilma commit'ita, sai " & DxfSorter.ToolIdentity.Version)
        Dim commit = DxfSorter.ToolIdentity.Commit
        Require(commit Is Nothing OrElse Regex.IsMatch(commit, "^[0-9a-f]{40}$"), "commit on 40 märki või null, sai " & commit)
        ' GitHub Actions ehitab git-i kloonist: commit peab olema just see, mida kontrollitakse.
        Dim expected = Environment.GetEnvironmentVariable("GITHUB_SHA")
        If Not String.IsNullOrEmpty(expected) Then Require(String.Equals(commit, expected, StringComparison.OrdinalIgnoreCase), "commit " & commit & " peab olema GITHUB_SHA " & expected)
    End Sub

    Private Function SorterDrawing(name As String) As String
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        For Each item In {(0.0, "PART_NAME=A1\PQUANTITY=3\PTHICKNESS=6"), (200.0, "PART_NAME=B2\PQUANTITY=1")}
            Dim x = item.Item1
            document.Entities.Add(New Line(New Vector3(x, 0, 0), New Vector3(x + 100, 0, 0)))
            document.Entities.Add(New Line(New Vector3(x + 100, 0, 0), New Vector3(x + 100, 50, 0)))
            document.Entities.Add(New Line(New Vector3(x + 100, 50, 0), New Vector3(x, 50, 0)))
            document.Entities.Add(New Line(New Vector3(x, 50, 0), New Vector3(x, 0, 0)))
            document.Entities.Add(New MText(item.Item2, New Vector3(x + 10, 30, 0), 3))
        Next
        Dim drawingFile = Path.Combine(temp, name & ".dxf")
        document.Save(drawingFile)
        Return drawingFile
    End Function

    Private Sub SorterSidecars()
        Dim source = SorterDrawing("sorter")
        Dim drawing As New DxfSorter.Drawing(source)
        Require(drawing.SourceFile = source AndAlso drawing.Parts.Count = 2 AndAlso drawing.Parts.All(Function(p) p.IsReady), "kaks valmis detaili")
        ' Peaaken annab algfaili, kui ta teisendas joonise (nt DWG): andmefail nimetab selle.
        Dim original = Path.Combine(temp, "algne.dwg")
        File.WriteAllBytes(original, System.Text.Encoding.ASCII.GetBytes("AC1018" & New String(ChrW(0), 64)))
        drawing.OriginalFile = original
        Dim files = drawing.Export(Path.Combine(output, "sorter"), "")
        Require(files.Count = 2, "kaks faili")
        Dim a1 = Read(files.Single(Function(f) Path.GetFileName(f) = "A1_3TK.dxf"))
        Require(Field(a1, "tool", "mode") = "sorter" AndAlso Field(a1, "part", "name") = "A1" AndAlso Field(a1, "part", "quantity", "value") = "3" AndAlso Field(a1, "part", "quantity", "origin") = "label" AndAlso Field(a1, "part", "thickness_mm", "value") = "6" AndAlso Field(a1, "part", "thickness_mm", "origin") = "label", "A1: kogus 3 ja paksus 6 sildilt: " & a1.GetProperty("part").GetRawText())
        Require(Field(a1, "source", "file_name") = "algne.dwg" AndAlso Field(a1, "source", "format") = "dwg" AndAlso Field(a1, "source", "sha256") = DxfSorter.PartSidecar.Sha256Hex(File.ReadAllBytes(original)), "algfail on peaakna antud fail: " & a1.GetProperty("source").GetRawText())
        Require(Field(a1, "scale", "factor_origin") = "not_scaled" AndAlso Field(a1, "scale", "factor") Is Nothing AndAlso Field(a1, "scale", "operator_override") Is Nothing AndAlso Field(a1, "removed", "label_text") = "true" AndAlso Field(a1, "output", "insunits") = "4", "eraldaja ei skaleeri, mõõtkava käsitsi null, silt eemaldatud, mm")
        Require(a1.GetProperty("geometry").GetProperty("bbox_mm")(0).GetDouble() = 100 AndAlso Field(a1, "geometry", "entities") = "4", "A1 mõõdud 100 × 50, 4 objekti")
        Dim b2 = Read(files.Single(Function(f) f.Contains(Path.DirectorySeparatorChar & DxfSorter.Drawing.NoThicknessFolder & Path.DirectorySeparatorChar)))
        Require(Field(b2, "part", "thickness_mm", "value") Is Nothing AndAlso Field(b2, "part", "thickness_mm", "origin") Is Nothing AndAlso Field(b2, "part", "quantity", "value") = "1", "B2: paksus teadmata (Paksuseta)")
    End Sub

    ' Positsioonitabel (kavand §11.2, päritolud): lahter 1 "Pos 1 - 3TK S=6" (paksus oma sildil; samale veerule jääv päis S=8 ei loe),
    ' lahter 2 "Pos 2 - 2TK" ilma paksuseta (paksus tuleb veerupäisest S=10). Tabeli püstjooned on päisega samal kihil (HeaderVerticals).
    Private Function PositionTableDrawing(name As String) As String
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim frameLayer As New Tables.Layer("FRAME"), cutLayer As New Tables.Layer("CUT"), infoLayer As New Tables.Layer("INFO"), tableLayer As New Tables.Layer("TABLE")
        For Each cell In {(0.0, "Pos 1 - 3TK S=6", "S=8"), (150.0, "Pos 2 - 2TK", "S=10")}
            Dim x = cell.Item1
            document.Entities.Add(New Polyline2D({New Polyline2DVertex(x, 0), New Polyline2DVertex(x + 100, 0), New Polyline2DVertex(x + 100, 80), New Polyline2DVertex(x, 80)}, True) With {.Layer = frameLayer})
            ' Viisnurk (mitte ristkülik), et lahtri raam jääks ainsaks tabeliraamiks.
            document.Entities.Add(New Polyline2D({New Polyline2DVertex(x + 20, 20), New Polyline2DVertex(x + 50, 20), New Polyline2DVertex(x + 50, 40), New Polyline2DVertex(x + 35, 50), New Polyline2DVertex(x + 20, 50)}, True) With {.Layer = cutLayer})
            document.Entities.Add(New Circle(New Vector3(x + 30, 30, 0), 4) With {.Layer = cutLayer})
            document.Entities.Add(New Text(cell.Item2, New Vector3(x + 10, 70, 0), 2.5) With {.Layer = infoLayer})
            document.Entities.Add(New Text(cell.Item3, New Vector3(x + 10, 100, 0), 2.5) With {.Layer = tableLayer})
            document.Entities.Add(New Line(New Vector3(x - 10, -50, 0), New Vector3(x - 10, 200, 0)) With {.Layer = tableLayer})
            document.Entities.Add(New Line(New Vector3(x + 110, -50, 0), New Vector3(x + 110, 200, 0)) With {.Layer = tableLayer})
        Next
        Dim drawingFile = Path.Combine(temp, name & ".dxf")
        document.Save(drawingFile)
        Return drawingFile
    End Function

    Private Sub SorterPositionTable()
        Dim drawing As New DxfSorter.Drawing(PositionTableDrawing("position-table"))
        Require(drawing.Parts.Count = 2 AndAlso drawing.Parts.All(Function(p) p.IsReady), "kaks valmis positsiooni, sai " & String.Join("; ", drawing.Parts.Select(Function(p) p.Name & " " & p.Status)))
        Dim files = drawing.Export(Path.Combine(output, "sidecar-position"), "")
        Require(files.Count = 2, "kaks faili")
        Dim own = files.Single(Function(f) Path.GetFileName(f) = "1_3TK.dxf")
        Dim header = files.Single(Function(f) Path.GetFileName(f) = "2_2TK.dxf")
        Require(Path.GetFileName(Path.GetDirectoryName(own)) = "6mm" AndAlso Path.GetFileName(Path.GetDirectoryName(header)) = "10mm", "paksuskaustad 6mm ja 10mm")
        Dim a = Read(own)
        Require(Field(a, "tool", "mode") = "sorter" AndAlso Field(a, "part", "name") = "1" AndAlso Field(a, "part", "quantity", "value") = "3" AndAlso Field(a, "part", "quantity", "origin") = "position_label", "positsioon 1: kogus 3 positsioonisildilt: " & a.GetProperty("part").GetRawText())
        Require(Field(a, "part", "thickness_mm", "value") = "6" AndAlso Field(a, "part", "thickness_mm", "origin") = "position_label", "positsioon 1: paksus 6 oma sildilt (veerupäis S=8 ei loe): " & a.GetProperty("part").GetRawText())
        Dim b = Read(header)
        Require(Field(b, "part", "name") = "2" AndAlso Field(b, "part", "quantity", "value") = "2" AndAlso Field(b, "part", "quantity", "origin") = "position_label", "positsioon 2: kogus 2 positsioonisildilt: " & b.GetProperty("part").GetRawText())
        Require(Field(b, "part", "thickness_mm", "value") = "10" AndAlso Field(b, "part", "thickness_mm", "origin") = "table_header", "positsioon 2: paksus 10 veerupäisest: " & b.GetProperty("part").GetRawText())
        For Each document In {a, b}
            Require(Field(document, "removed", "label_text") = "true" AndAlso Field(document, "scale", "factor_origin") = "not_scaled" AndAlso Field(document, "geometry", "entities") = "2", "silt eemaldatud, ei skaleeri, 2 objekti: " & document.GetProperty("removed").GetRawText())
        Next
    End Sub

    Private Sub SorterOperatorOrigins()
        Dim position As New DxfSorter.Drawing(PositionTableDrawing("origins-position"))
        Dim first = position.Parts.Single(Function(p) p.Name = "1")
        Dim second = position.Parts.Single(Function(p) p.Name = "2")
        Require(position.ConfirmPart(first, first.Name, 4, first.Thickness).Success, "positsiooni kogust saab muuta")
        Require(position.ConfirmPart(second, second.Name, second.Quantity, "12").Success, "veerupäise paksust saab muuta")
        Dim files = position.Export(Path.Combine(output, "operator-position"), "")
        Dim a = Read(files.Single(Function(f) Path.GetFileName(f) = "1_4TK.dxf"))
        Dim b = Read(files.Single(Function(f) Path.GetFileName(f) = "2_2TK.dxf"))
        Require(Field(a, "part", "quantity", "origin") = "operator" AndAlso Field(a, "part", "thickness_mm", "origin") = "position_label",
            "muudetud kogus on operaatorilt, muutmata paksus sildilt")
        Require(Field(b, "part", "quantity", "origin") = "position_label" AndAlso Field(b, "part", "thickness_mm", "origin") = "operator",
            "kogus on sildilt, muudetud paksus operaatorilt")

        Dim input = Path.Combine(temp, "generated.dxf")
        Dim document As New DxfDocument()
        document.Entities.Add(New Circle(New Vector3(30, 30, 0), 10))
        document.Save(input)
        Dim original = Path.Combine(temp, "detail 3 mm 2 tk.pdf")
        File.WriteAllText(original, "%PDF-1.4")
        Dim imported = DxfSorter.Drawing.FromSource(input, original)
        Dim part = imported.Parts.Single()
        Require(part.Name = "detail" AndAlso part.Quantity = 2 AndAlso part.Thickness = "3", "sildita teisendus kasutab algfaili nime andmeid")
        Require(imported.ConfirmPart(part, part.Name, 2, "4").Success, "sildita detaili kinnitus")
        Dim exported = Read(imported.Export(Path.Combine(output, "operator-imported"), "", includeLabels:=True).Single())
        Require(Field(exported, "source", "file_name") = Path.GetFileName(original), "andmefail viitab algfailile")
        Require(Field(exported, "part", "quantity", "origin") = "file_name" AndAlso Field(exported, "part", "thickness_mm", "origin") = "operator",
            "muutmata kogus pärineb failinimest, muudetud paksus operaatorilt")
        Require(Field(exported, "operator", "confirmed") = "true" AndAlso Field(exported, "removed", "label_text") = "true",
            "sildita detaili kinnitus ei luba olematut silti väljundisse")
    End Sub

    ' Eraldaja väljund infotekstiga (Export includeLabels): silt jääb faili, seega removed.label_text = false; geometry.entities loeb ainult
    ' geomeetriat (4), failis on silt lisaks (5; CI-s kontrollib sama verify_sidecars.py ezdxf-iga).
    Private Sub SorterWithLabels()
        Dim drawing As New DxfSorter.Drawing(SorterDrawing("labels"))
        Dim files = drawing.Export(Path.Combine(output, "sidecar-labels"), "", includeLabels:=True)
        Require(files.Count = 2, "kaks faili")
        For Each exported In files
            Dim data = Read(exported)
            Require(Field(data, "removed", "label_text") = "false" AndAlso Field(data, "geometry", "entities") = "4", Path.GetFileName(exported) & ": silt on failis (label_text = false), 4 geomeetriaobjekti: " & data.GetProperty("removed").GetRawText())
            Dim reopened = DxfDocument.Load(exported)
            Require(reopened IsNot Nothing AndAlso reopened.Entities.All.Count() = 5, Path.GetFileName(exported) & ": failis 4 geomeetriaobjekti ja silt")
        Next
    End Sub

    Private Sub SorterSidecarCollision()
        Dim drawing As New DxfSorter.Drawing(SorterDrawing("collision"))
        Dim folder = Path.Combine(temp, "collision-out")
        Dim blocked = Path.Combine(folder, "6mm", "A1_3TK.dxf")
        Directory.CreateDirectory(Path.GetDirectoryName(blocked))
        File.WriteAllText(DxfSorter.PartSidecar.PathFor(blocked), "{}")
        Dim files = drawing.Export(folder, "")
        Dim a1 = drawing.Parts.Single(Function(p) p.Name = "A1")
        Require(Not File.Exists(blocked) AndAlso a1.Status.StartsWith("Salvestamine ebaõnnestus", StringComparison.Ordinal), "A1 ei salvestu, sai " & a1.Status)
        Require(File.ReadAllText(DxfSorter.PartSidecar.PathFor(blocked)) = "{}", "olemasolev andmefail jääb puutumata")
        Require(files.Count = 1 AndAlso File.Exists(DxfSorter.PartSidecar.PathFor(files(0))), "B2 salvestub koos andmefailiga")
    End Sub
End Module
