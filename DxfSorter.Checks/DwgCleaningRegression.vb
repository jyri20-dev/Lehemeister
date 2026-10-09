Imports System.IO
Imports System.Text
Imports ACadSharp
Imports ACadSharp.Entities
Imports ACadSharp.IO
Imports DxfSorter

Friend Module DwgCleaningRegression
    Public Sub Run()
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim folder = Path.Combine(Path.GetTempPath(), "DwgCleaner-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim source = Path.Combine(folder, "model.dwg"), output = Path.Combine(folder, "clean.dxf")
            Dim document As New CadDocument
            document.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Millimeters
            document.Entities.Add(New Line With {.StartPoint = New CSMath.XYZ(1, 2, 0), .EndPoint = New CSMath.XYZ(11, 12, 0)})
            document.Entities.Add(New TextEntity With {.Value = "Поз. 2", .InsertPoint = CSMath.XYZ.Zero, .Height = 2})
            Dim block As New ACadSharp.Tables.BlockRecord("Detail")
            block.Entities.Add(New Circle With {.Center = New CSMath.XYZ(10, 20, 0), .Radius = 5})
            block.Entities.Add(New TextEntity With {.Value = "Inside block", .Height = 2})
            document.Entities.Add(New Insert(block) With {.InsertPoint = New CSMath.XYZ(100, 200, 0), .XScale = -1, .YScale = 2, .Rotation = 0.3})
            DwgWriter.Write(source, document)
            Dim before = File.ReadAllBytes(source)
            Dim plan = DrawingCleaner.Analyze(source, New CleaningOptions())
            plan.Export(output)
            Dim actual = netDxf.DxfDocument.Load(output)
            If plan.OriginalCount <> 3 OrElse plan.KeptCount <> 2 OrElse plan.Removed("Tekst") <> 1 OrElse actual Is Nothing Then Throw New InvalidDataException("DWG top-level puhastuse arvud ei klapi.")
            Dim insert = actual.Entities.Inserts.Single()
            If insert.Block.Entities.Count <> 1 OrElse insert.Block.Entities.OfType(Of netDxf.Entities.Circle)().Single().Radius <> 5 OrElse insert.Position.X <> 100 OrElse insert.Scale.X <> -1 OrElse insert.Scale.Y <> 2 OrElse Math.Abs(insert.Rotation - 0.3 * 180 / Math.PI) > 0.00001 Then Throw New InvalidDataException("Plokisisu puhastus peab säilitama geomeetria, peegelduse ja paigutuse.")
            If actual.Entities.Lines.Single().EndPoint.X <> 11 OrElse actual.DrawingVariables.InsUnits <> netDxf.Units.DrawingUnits.Millimeters OrElse Not before.SequenceEqual(File.ReadAllBytes(source)) Then Throw New InvalidDataException("DWG geomeetria, ühikud ja algfail peavad säilima.")
            Dim unchanged = DrawingCleaner.Analyze(source, New CleaningOptions With {.RemoveText = False, .RemoveDimensions = False, .RemoveDuplicates = False})
            If unchanged.RemovedCount <> 0 OrElse unchanged.CreatePreviewDocument().Entities.Inserts.Single().Block.Entities.Count <> 2 Then Throw New InvalidDataException("Märkimata teksti eemaldamise valik peab ka plokis teksti säilitama.")

            ' Produce the exact legacy DIMSTYLE condition rejected by the reader's setter.
            ' Reflection is only used to construct this regression fixture, never at runtime.
            Dim badStyle As New ACadSharp.Tables.DimensionStyle("ZeroText")
            GetType(ACadSharp.Tables.DimensionStyle).GetField("_textHeight", Reflection.BindingFlags.NonPublic Or Reflection.BindingFlags.Instance).SetValue(badStyle, 0.0)
            document.DimensionStyles.Add(badStyle)
            Dim zero = Path.Combine(folder, "zero-height.dwg")
            DwgWriter.Write(zero, document)
            Dim restored = DrawingCleaner.Analyze(zero, New CleaningOptions())
            If restored.KeptCount <> 2 OrElse Not restored.Warnings.Any(Function(note) note.Contains("DIMSTYLE")) Then Throw New InvalidDataException("Nullkõrgusega mõõdustiili lugemine peab taastuma ainult mõõtude eemaldamisel.")
            Try
                DrawingCleaner.Analyze(zero, New CleaningOptions With {.RemoveDimensions = False})
                Throw New Exception("Keelatud taastamine ei tohi mõõdustiili vaikimisi ära kaotada.")
            Catch ex As InvalidDataException
            End Try

            document.Entities.Add(New Face3D With {.FirstCorner = CSMath.XYZ.Zero, .SecondCorner = new CSMath.XYZ(10, 0, 0), .ThirdCorner = new CSMath.XYZ(10, 10, 5), .FourthCorner = new CSMath.XYZ(0, 10, 5)})
            Dim solid = Path.Combine(folder, "3d.dwg")
            DwgWriter.Write(solid, document)
            Try
                DrawingCleaner.Analyze(solid, New CleaningOptions())
                Throw New Exception("3D-keha ei tohi vaikimisi muuta tasapinnaliseks lõikejooniseks.")
            Catch ex As NotSupportedException
                If Not ex.Message.Contains("3DFACE") Then Throw
            End Try
            Console.WriteLine("PASS: DWG puhastaja, plokisisu, täpne geomeetria/ühikud, valikute austamine, DIMSTYLE nullkõrgus ja 3D-keeldumine.")
        Finally
            Directory.Delete(folder, True)
        End Try
    End Sub
End Module
