Imports System.IO
Imports netDxf
Imports netDxf.Entities
Imports netDxf.Tables

''' <summary>
''' Lisatud mõõdud DXF-i (1.13.80): joonis nagu vaatajas, mõõdud päris DIMENSION-objektidena kihil "Mõõdud". Puhastaja ja laseri
''' ettevalmistus tunnevad selle kihi ja objektid mõõtudena ära, seega ei lähe need lõikesse. Algfaili ei kirjutata üle.
''' </summary>
Public NotInheritable Class DimensionDxf
    Private Sub New()
    End Sub

    Public Const LayerName As String = "Mõõdud"

    Public Shared Sub Save(plan As CleaningPlan, items As IEnumerable(Of AddedDimension), factor As Double, textHeight As Double, output As String)
        If String.Equals(Path.GetFullPath(plan.SourcePath), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei kirjutata üle. Vali teine failinimi.")
        Dim document = plan.CreatePreviewDocument()
        document.Entities.ActiveLayout = "Model"
        Dim layer As New Layer(LayerName) With {.Color = AciColor.Blue}
        Dim style As New DimensionStyle("Lehemeister") With {.TextHeight = textHeight, .ArrowSize = textHeight, .ExtLineExtend = textHeight * 0.5, .ExtLineOffset = textHeight * 0.3,
            .TextOffset = textHeight * 0.35, .LengthPrecision = 1, .AngularPrecision = 1, .DecimalSeparator = ","c, .DimScaleLinear = factor}
        For Each item In items.Where(Function(i) i.Chosen)
            Dim entity As Dimension
            Select Case item.Kind
                Case DimensionKind.Linear
                    Dim angle = Math.Atan2(item.LY2 - item.LY1, item.LX2 - item.LX1) * 180 / Math.PI
                    Dim linear As New LinearDimension(New Vector2(item.X1, item.Y1), New Vector2(item.X2, item.Y2), 0, angle, style)
                    linear.SetDimensionLinePosition(New Vector2((item.LX1 + item.LX2) / 2, (item.LY1 + item.LY2) / 2))
                    entity = linear
                Case DimensionKind.Diameter
                    entity = New DiametricDimension(New Vector2(item.CX, item.CY), New Vector2(item.LX1, item.LY1), style)
                Case DimensionKind.Radius
                    entity = New RadialDimension(New Vector2(item.CX, item.CY), New Vector2(item.LX1, item.LY1), style)
                Case Else
                    entity = New Angular3PointDimension(New Vector2(item.CX, item.CY), New Vector2(item.CX + item.R * Math.Cos(item.A0), item.CY + item.R * Math.Sin(item.A0)),
                        New Vector2(item.CX + item.R * Math.Cos(item.A1), item.CY + item.R * Math.Sin(item.A1)), item.R, style)
            End Select
            entity.UserText = item.Text
            entity.Layer = layer
            document.Entities.Add(entity)
        Next
        document.BuildDimensionBlocks = True
        Using buffer As New MemoryStream
            If Not document.Save(buffer) Then Throw New IOException("DXF-i ei saanud kirjutada.")
            File.WriteAllBytes(output, Drawing.NormalizeTableOwners(buffer.ToArray()))
        End Using
    End Sub
End Class
