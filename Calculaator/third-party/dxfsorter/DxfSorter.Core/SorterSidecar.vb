Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

' Eraldaja väljundi andmefail "<detail>.dxf.json" (kavand §11.2 „Andmefail“, docs/cut-part.md §4): režiim "sorter", kogus ja paksus
' päritoluga (silt, positsioonisilt, veerupäis), mõõtkava ei analüüsita (eraldaja ei skaleeri). Kirjutatakse Export-is pärast faili
' taasavamise kontrolli; andmefaili viga annab sellele detailile salvestusvea nagu DXF-i enda viga.
Partial Public Class Drawing
    ' Fail, millest joonis loeti (konstruktor).
    Public Property SourceFile As String
    ' Kasutaja valitud algfail, kui peaaken teisendas või valmistas joonise ette (DWG, PDF, STEP, CAD-ettevalmistus); muidu Nothing.
    Public Property OriginalFile As String

    ' Algfaili plokk arvutatakse üks kord (iga detaili jaoks faili uuesti lugemine aeglustaks suurt eksporti).
    Private sourceSidecar As Dictionary(Of String, Object)

    Private Shared ReadOnly InsUnitsPattern As New Regex("\$INSUNITS\s*\r?\n\s*70\s*\r?\n\s*(-?\d+)", RegexOptions.CultureInvariant)

    Private Sub WriteSidecar(p As Part, dxfPath As String, includeLabels As Boolean)
        Dim bytes = File.ReadAllBytes(dxfPath)
        Dim units = InsUnitsPattern.Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 65536)))
        Dim insUnits As Integer? = If(units.Success, Integer.Parse(units.Groups(1).Value, CultureInfo.InvariantCulture), CType(Nothing, Integer?))
        Dim source = If(OriginalFile, SourceFile)
        Dim labelText = EntityText(p.Label)
        Dim fromLabel = labelText.Contains("PART_NAME", StringComparison.OrdinalIgnoreCase)
        Dim thicknessOrigin As String = Nothing
        If p.Thickness IsNot Nothing Then
            Dim own As String = Nothing
            thicknessOrigin = If(fromLabel, "label", If(TryParseThickness(labelText, own) AndAlso own IsNot Nothing, "position_label", "table_header"))
        End If
        Dim thickness As Double, thicknessValue As Object = Nothing
        If p.Thickness IsNot Nothing AndAlso Double.TryParse(p.Thickness.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, thickness) Then thicknessValue = thickness
        Dim box As Object = Nothing
        If insUnits = 4 AndAlso p.Bounds IsNot Nothing AndAlso p.Bounds.MaxX >= p.Bounds.MinX Then box = {PartSidecar.Round(p.Bounds.MaxX - p.Bounds.MinX), PartSidecar.Round(p.Bounds.MaxY - p.Bounds.MinY)}
        If sourceSidecar Is Nothing Then sourceSidecar = SourceBlock(source)
        Dim data As New Dictionary(Of String, Object) From {
            {"schema_version", PartSidecar.SchemaVersion},
            {"tool", PartSidecar.Tool("sorter")},
            {"source", sourceSidecar},
            {"output", PartSidecar.Output(dxfPath, PartSidecar.Sha256Hex(bytes), insUnits)},
            {"part", New Dictionary(Of String, Object) From {{"name", p.Name}, {"quantity", PartSidecar.Valued(p.Quantity, If(fromLabel, "label", "position_label"))}, {"thickness_mm", PartSidecar.Valued(thicknessValue, thicknessOrigin)}, {"material", MaterialBlock(p)}}},
            {"scale", New Dictionary(Of String, Object) From {{"state", Nothing}, {"factor", Nothing}, {"factor_origin", "not_scaled"}, {"evidence_count", Nothing}, {"operator_override", Nothing}}},
            {"geometry", New Dictionary(Of String, Object) From {
                {"outer", Nothing}, {"holes", Nothing}, {"bbox_mm", box}, {"area_mm2", Nothing}, {"entities", p.EntityCount}, {"segments", Nothing},
                {"bend_lines", Nothing}, {"annotation_entities", Nothing}, {"approximation", Nothing}, {"source_origin", Nothing}}},
            {"removed", New Dictionary(Of String, Object) From {{"sheet_frame", Nothing}, {"title_blocks", Nothing}, {"other_views", Nothing}, {"unclassified_entities", Nothing}, {"label_text", Not includeLabels}}},
            {"operator", New Dictionary(Of String, Object) From {{"confirmed", Nothing}, {"view_chosen", Nothing}, {"scale_entered", Nothing}, {"contour_chosen_manually", p.ContourChosenManually}}}}
        PartSidecar.Write(dxfPath, data)
    End Sub

    ' Materjal (docs/cut-part.md §4): null = teadmata; muidu {value = materjali kaust, origin = label | drawing, grade = täpsem mark või null}.
    Private Shared Function MaterialBlock(p As Part) As Object
        If p.Material Is Nothing Then Return Nothing
        Return New Dictionary(Of String, Object) From {{"value", p.Material}, {"origin", p.MaterialOrigin}, {"grade", p.MaterialGrade}}
    End Function

    ' Algfaili nimi, vorming (sisu järgi: DWG, binaarne DXF; muidu laiendi järgi) ja SHA256 salvestamise hetkel; loetamatu fail: null.
    Private Shared Function SourceBlock(path As String) As Dictionary(Of String, Object)
        If path Is Nothing Then Return PartSidecar.Source(Nothing, Nothing, Nothing)
        Dim original As Byte() = Nothing
        Try
            original = ReadInputBytes(path)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
        End Try
        Dim format As String
        If original IsNot Nothing AndAlso IsDwg(original) Then
            format = "dwg"
        ElseIf original IsNot Nothing AndAlso BinaryDxf.IsBinary(original) Then
            format = "dxf-binary"
        Else
            Select Case IO.Path.GetExtension(path).ToLowerInvariant()
                Case ".dxf" : format = "dxf"
                Case ".dwg" : format = "dwg"
                Case ".pdf" : format = "pdf"
                Case ".step", ".stp" : format = "step"
                Case ".iges", ".igs" : format = "iges"
                Case Else : format = Nothing
            End Select
        End If
        Return PartSidecar.Source(path, If(original Is Nothing, Nothing, PartSidecar.Sha256Hex(original)), format)
    End Function
End Class
