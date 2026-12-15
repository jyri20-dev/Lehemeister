Imports System.Diagnostics
Imports System.IO
Imports netDxf.Entities

' Jooniste puhastaja partii (kasutaja 15.12.2026: kuni 20 joonist korraga peab saama puhastada): iga DXF/DWG kaustas läbib
' sama DrawingCleaner.Analyze + Export mis EXE ja veeb (vaikevalikud), väljund avatakse uuesti ja DXF-il võrreldakse
' lõikegeomeetriat (sirged, kaared, ringid, polüjooned, splainid, ellipsid, plokid): kaduda tohivad ainult duplikaadid.
' Kasutus: --clean-folder <joonised> <väljundkaust>. Kliendijooniseid repo'sse ei panda; kaust on kasutaja arvutis.
Module CleaningBatch
    Sub Run(folder As String, output As String)
        Dim inputs = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).
            Where(Function(f) {".dxf", ".dwg"}.Contains(Path.GetExtension(f).ToLowerInvariant())).
            OrderBy(Function(f) f, StringComparer.OrdinalIgnoreCase).ToList()
        Directory.CreateDirectory(output)
        Dim ok = 0, failed = 0, suspicious = 0
        Dim total = Stopwatch.StartNew()
        For Each file In inputs
            Dim name = Path.GetRelativePath(folder, file)
            Dim watch = Stopwatch.StartNew()
            Try
                Dim plan = DxfSorter.DrawingCleaner.Analyze(file, New DxfSorter.CleaningOptions())
                Dim target = Path.Combine(output, Path.GetFileNameWithoutExtension(file) & "_" & Path.GetExtension(file).TrimStart("."c) & "_puhas.dxf")
                If IO.File.Exists(target) Then IO.File.Delete(target)
                Dim problem As String = Nothing
                If plan.KeptCount = 0 Then
                    problem = "kõik eemaldataks"
                Else
                    plan.Export(target)
                    Dim legacy = DxfSorter.Bending.BendDxf.ReadVersion(IO.File.ReadAllBytes(file)) = "" OrElse DxfSorter.Bending.BendDxf.IsLegacy(DxfSorter.Bending.BendDxf.ReadVersion(IO.File.ReadAllBytes(file)))
                    ' Eelvaade nagu EXE "Vaata kontuure" ja veeb; DXF-i geomeetria võrdluseks loetakse kirjutatud fail.
                    If plan.CreatePreviewDocument() Is Nothing Then problem = "eelvaadet ei saanud avada"
                    Dim reopened = If(legacy, Nothing, DxfSorter.DxfStructureCheck.Load(target))
                    If problem Is Nothing AndAlso Not legacy AndAlso Path.GetExtension(file).Equals(".dxf", StringComparison.OrdinalIgnoreCase) Then
                        Dim source = DxfSorter.DxfStructureCheck.Load(file)
                        If source IsNot Nothing Then
                            source.Entities.ActiveLayout = "Model" : reopened.Entities.ActiveLayout = "Model"
                            Dim before = Geometry(source.Entities.All), after = Geometry(reopened.Entities.All)
                            If after <> before - plan.Removed("Duplikaadid") - plan.Removed("Kiht") Then problem = $"lõikegeomeetria {before} → {after} (duplikaate {plan.Removed("Duplikaadid")})"
                        End If
                    End If
                End If
                watch.Stop()
                If problem Is Nothing Then
                    ok += 1
                    Console.WriteLine($"OK      {watch.ElapsedMilliseconds,6} ms  {plan.OriginalCount,6} → {plan.KeptCount,6}  {name}")
                Else
                    suspicious += 1
                    Console.WriteLine($"KAHTLANE {watch.ElapsedMilliseconds,5} ms  {name}: {problem}")
                End If
            Catch ex As Exception
                failed += 1
                Console.WriteLine($"VIGA    {watch.ElapsedMilliseconds,6} ms  {name}: {ex.GetType().Name}: {ex.Message}")
            End Try
        Next
        Console.WriteLine($"Kokku {inputs.Count} joonist: OK {ok}, kahtlane {suspicious}, viga {failed}; aeg {total.Elapsed.TotalSeconds:0.0} s.")
    End Sub

    Private Function Geometry(entities As IEnumerable(Of EntityObject)) As Integer
        Return entities.Count(Function(e) TypeOf e Is Line OrElse TypeOf e Is Arc OrElse TypeOf e Is Circle OrElse TypeOf e Is Polyline2D OrElse
                                         TypeOf e Is Polyline3D OrElse TypeOf e Is Spline OrElse TypeOf e Is Ellipse OrElse TypeOf e Is Insert)
    End Function
End Module
