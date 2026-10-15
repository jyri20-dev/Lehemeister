Imports System.IO
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities
Imports DxfSorter.Checks.CutPartChecks

' E3a: andmefail "<väljund>.dxf.json" (PartSidecar, docs/cut-part.md §4) lõikedetailile ja eraldaja väljundile: skeem, päritolud, räsid,
' operaatori otsused, programmi versioon ja commit. Kirjutatud failid kontrollib CI lisaks ezdxf-iga (verify_sidecars.py).
Module SidecarRegression
    Private output As String
    Private temp As String

    Public Sub Run(fixtures As String, outputFolder As String, workFolder As String)
        output = outputFolder
        temp = workFolder
        Check("Andmefail: programmi versioon ja commit", AddressOf ToolIdentityChecks)
        Check("Andmefail: lõikedetail 1:6 (mõõtkava mõõtudest, raam, kinnitus)", Sub() PartFromDimensions(fixtures))
        Check("Andmefail: lõikedetail käsitsi mõõtkavaga ja DWG-st", Sub() PartOperatorScaleDwg(fixtures))
        Check("Andmefail: lõikedetail valitud vaatega", Sub() PartChosenView(fixtures))
        Check("Andmefail: lähendus (SPLINE) on märgitud", AddressOf PartApproximation)
        Check("Andmefail: kinnitamata või kinnituse tühistanud rida ei ekspordita, kinnitatud rida kirjutab kinnituse", Sub() PartUnconfirmedRefused(fixtures))
        Check("Andmefail: eraldaja väljund (kogus, paksus, Paksuseta, algfail)", AddressOf SorterSidecars)
        Check("Andmefail: eraldaja positsioonitabel (position_label ja table_header päritolud)", AddressOf SorterPositionTable)
        Check("Andmefail: eraldaja väljund koos infotekstiga (removed.label_text = false)", AddressOf SorterWithLabels)
        Check("Andmefail: olemasolev andmefail annab ainult sellele detailile salvestusvea", AddressOf SorterSidecarCollision)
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

    ' Operaator kinnitab rea (TrySetReviewed): andmefail väidab kinnitust ainult kinnitatud reale (kavand §11.2).
    Private Function Confirmed(row As DxfSorter.CutPartRow) As DxfSorter.CutPartRow
        Dim reason As String = Nothing
        If Not row.Reviewed Then Require(row.TrySetReviewed(True, reason), row.Name & ": kinnitus " & reason)
        Return row
    End Function

    Private Function Export(row As DxfSorter.CutPartRow, folderName As String) As List(Of DxfSorter.CutPartFile)
        Require(row.Reviewed, row.Name & ": kinnitamata rida ei ekspordita")
        Dim folder = Path.Combine(output, folderName)
        Dim targets = DxfSorter.CutPartExport.FileNames(Path.GetFileNameWithoutExtension(row.SourcePath), row.Result.PartCount).Select(Function(n) Path.Combine(folder, n)).ToList()
        Return DxfSorter.CutPartExport.Export(row.ToRequest(targets))
    End Function

    Private Function RowFor(path As String) As DxfSorter.CutPartRow
        Dim row As New DxfSorter.CutPartRow(path)
        row.Assign(DxfSorter.DrawingPrepAnalysis.Analyze(path))
        Return row
    End Function

    Private Sub ToolIdentityChecks()
        Require(Not String.IsNullOrWhiteSpace(DxfSorter.ToolIdentity.Version) AndAlso Not DxfSorter.ToolIdentity.Version.Contains("+"c), "versioon ilma commit'ita, sai " & DxfSorter.ToolIdentity.Version)
        Dim commit = DxfSorter.ToolIdentity.Commit
        Require(commit Is Nothing OrElse Regex.IsMatch(commit, "^[0-9a-f]{40}$"), "commit on 40 märki või null, sai " & commit)
        ' GitHub Actions ehitab git-i kloonist: commit peab olema just see, mida kontrollitakse.
        Dim expected = Environment.GetEnvironmentVariable("GITHUB_SHA")
        If Not String.IsNullOrEmpty(expected) Then Require(String.Equals(commit, expected, StringComparison.OrdinalIgnoreCase), "commit " & commit & " peab olema GITHUB_SHA " & expected)
    End Sub

    Private Sub PartFromDimensions(fixtures As String)
        Dim source = Path.Combine(fixtures, "scale6.dxf")
        Dim info = Export(Confirmed(RowFor(source)), "sidecar-scale6").Single()
        Dim data = Read(info.Path)
        Require(Field(data, "schema_version") = "1" AndAlso Field(data, "tool", "mode") = "part" AndAlso Field(data, "tool", "name") = "DXF korrastaja" AndAlso Field(data, "tool", "version") = DxfSorter.ToolIdentity.Version AndAlso Field(data, "tool", "commit") = DxfSorter.ToolIdentity.Commit, "tool plokk: " & data.GetProperty("tool").GetRawText())
        Require(Field(data, "source", "file_name") = "scale6.dxf" AndAlso Field(data, "source", "format") = "dxf" AndAlso Field(data, "source", "sha256") = DxfSorter.PartSidecar.Sha256Hex(File.ReadAllBytes(source)), "source plokk: " & data.GetProperty("source").GetRawText())
        Require(Field(data, "output", "file_name") = "scale6_detail.dxf" AndAlso Field(data, "output", "sha256") = DxfSorter.PartSidecar.Sha256Hex(File.ReadAllBytes(info.Path)) AndAlso Field(data, "output", "insunits") = "4", "output plokk: " & data.GetProperty("output").GetRawText())
        Require(Field(data, "part", "name") = "scale6" AndAlso Field(data, "part", "quantity", "value") Is Nothing AndAlso Field(data, "part", "quantity", "origin") Is Nothing AndAlso Field(data, "part", "thickness_mm", "value") Is Nothing AndAlso Field(data, "part", "material") Is Nothing, "part plokk: kogus, paksus ja materjal teadmata (null)")
        Require(Field(data, "scale", "state") = "Ok" AndAlso Field(data, "scale", "factor") = "6" AndAlso Field(data, "scale", "factor_origin") = "dimensions" AndAlso CInt(Field(data, "scale", "evidence_count")) >= 1 AndAlso Field(data, "scale", "operator_override") = "false", "scale plokk: " & data.GetProperty("scale").GetRawText())
        Dim geometry = data.GetProperty("geometry")
        Require(Field(geometry, "outer") = "1" AndAlso Field(geometry, "holes") = "1" AndAlso geometry.GetProperty("bbox_mm")(0).GetDouble() = 100 AndAlso geometry.GetProperty("bbox_mm")(1).GetDouble() = 50, "geometry: 1 välisäär, 1 auk, 100 × 50")
        Require(Near(geometry.GetProperty("area_mm2").GetDouble(), 5000 - Math.PI * 25, 0.000001) AndAlso Field(geometry, "segments", "lines") = "4" AndAlso Field(geometry, "segments", "circles") = "1" AndAlso Field(geometry, "approximation") Is Nothing, "geometry: pindala, lõigud, lähendust pole")
        Require(Field(data, "removed", "sheet_frame") = "true" AndAlso Field(data, "removed", "title_blocks") = "1" AndAlso Field(data, "operator", "confirmed") = "true" AndAlso Field(data, "operator", "view_chosen") = "false", "removed/operator: " & data.GetProperty("removed").GetRawText() & data.GetProperty("operator").GetRawText())
    End Sub

    Private Sub PartOperatorScaleDwg(fixtures As String)
        Dim row = RowFor(Path.Combine(fixtures, "scale6.dwg"))
        row.SetScaleText("5")
        Dim data = Read(Export(Confirmed(row), "sidecar-operator").Single().Path)
        Require(Field(data, "source", "format") = "dwg" AndAlso Field(data, "source", "file_name") = "scale6.dwg", "DWG algfail")
        Require(Field(data, "scale", "factor") = "5" AndAlso Field(data, "scale", "factor_origin") = "operator" AndAlso Field(data, "scale", "operator_override") = "true" AndAlso Field(data, "operator", "scale_entered") = "true", "käsitsi mõõtkava: " & data.GetProperty("scale").GetRawText())
        Require(Near(data.GetProperty("geometry").GetProperty("bbox_mm")(0).GetDouble(), 500 / 6, 0.000001), "laius 100/6 × 5")
    End Sub

    Private Sub PartChosenView(fixtures As String)
        Dim row = RowFor(Path.Combine(fixtures, "three-views.dwg"))
        row.ChooseView(1)
        Dim data = Read(Export(Confirmed(row), "sidecar-view").Single().Path)
        Require(Field(data, "operator", "view_chosen") = "true" AndAlso Field(data, "removed", "other_views") = "2", "vaade valitud, 2 vaadet välja: " & data.GetProperty("removed").GetRawText())
    End Sub

    Private Sub PartApproximation()
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        document.Entities.Add(New Line(New Vector3(0, 0, 0), New Vector3(40, 0, 0)))
        document.Entities.Add(New Line(New Vector3(40, 0, 0), New Vector3(40, 20, 0)))
        document.Entities.Add(New Line(New Vector3(0, 20, 0), New Vector3(0, 0, 0)))
        document.Entities.Add(New Spline(New List(Of Vector3) From {New Vector3(40, 20, 0), New Vector3(30, 30, 0), New Vector3(10, 10, 0), New Vector3(0, 20, 0)}, Nothing, 3, False))
        Dim drawingFile = Path.Combine(temp, "sidecar-spline.dxf")
        document.Save(drawingFile)
        Dim row = RowFor(drawingFile)
        row.SetScaleText("2")
        Dim approximation = Read(Export(Confirmed(row), "sidecar-spline").Single().Path).GetProperty("geometry").GetProperty("approximation")
        Require(approximation.ValueKind = JsonValueKind.Object AndAlso approximation.GetProperty("edges").GetInt32() > 0 AndAlso approximation.GetProperty("kinds")(0).GetString() = "SPLINE" AndAlso Near(approximation.GetProperty("chord_tolerance_mm").GetDouble(), 0.04, 0.000000001), "approximation: " & approximation.GetRawText())
    End Sub

    ' Andmefail väidab operaatori kinnitust ainult kinnitatud reale: kinnitamata ja kinnituse tühistanud (mõõtkava muutus) rida ei ekspordita
    ' (Export keeldub enne mis tahes faili või kausta loomist), kinnitatud rida kirjutab kinnituse päringust. Kirjutatakse ajutisse kausta.
    Private Sub PartUnconfirmedRefused(fixtures As String)
        Dim row = RowFor(Path.Combine(fixtures, "scale6.dxf"))
        Dim targets = {Path.Combine(temp, "unconfirmed-out", "scale6_detail.dxf")}
        Require(row.CanExport AndAlso Not row.Reviewed, "värske rida on eksporditav, kuid kinnitamata")
        RequireRefused(row.ToRequest(targets), "kinnitamata rida")
        Dim reason As String = Nothing
        Require(row.TrySetReviewed(True, reason), "kinnitus " & reason)
        row.SetScaleText("5")
        Require(Not row.Reviewed, "mõõtkava muutmine tühistab kinnituse")
        RequireRefused(row.ToRequest(targets), "kinnituse tühistanud rida")
        Require(row.TrySetReviewed(True, reason), "uus kinnitus " & reason)
        Dim request = row.ToRequest(targets)
        Require(request.Confirmed, "kinnitatud rida kannab kinnituse päringusse")
        Dim data = Read(DxfSorter.CutPartExport.Export(request).Single().Path)
        Require(Field(data, "operator", "confirmed") = "true" AndAlso Field(data, "operator", "scale_entered") = "true", "kinnitatud rida: operator plokk " & data.GetProperty("operator").GetRawText())
    End Sub

    Private Sub RequireRefused(request As DxfSorter.CutPartRequest, what As String)
        Require(Not request.Confirmed, what & ": päring peab olema kinnitamata")
        Dim target = request.Targets(0)
        Try
            DxfSorter.CutPartExport.Export(request)
            Throw New Exception(what & ": kinnitamata päring peab andma InvalidOperationException-i")
        Catch ex As InvalidOperationException When ex.Message.StartsWith("Kinnitamata", StringComparison.Ordinal)
        End Try
        Require(Not File.Exists(target) AndAlso Not File.Exists(DxfSorter.PartSidecar.PathFor(target)) AndAlso Not Directory.Exists(Path.GetDirectoryName(target)), what & ": keeldumisel ei teki faile ega kaustu")
    End Sub

    ' Kaks detaili sildiga (MTEXT): A1 paksusega 6, B2 paksuseta.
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
