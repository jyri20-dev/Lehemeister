Imports System.IO

Friend Module EngineLocatorRegression
    Public Sub Run()
        Dim temporary = Path.Combine(Path.GetTempPath(), "CadEngineLocator-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temporary)
        Try
            Dim checkout = Path.Combine(temporary, "checkout")
            Dim debug = Path.Combine(checkout, "DxfSorter.App", "bin", "Debug", "net8.0-windows")
            Directory.CreateDirectory(debug)
            WriteFile(Path.Combine(checkout, "DxfSorter.sln"))
            WriteFile(Path.Combine(checkout, "DxfSorter.App", "DxfSorter.App.vbproj"))
            InstallFixture(checkout)
            ' Visual Studio debug output does not have a portable runtime yet.
            WriteFile(Path.Combine(debug, "CadTools", "cad_worker.py"))
            AssertRoot(checkout, DxfSorter.CadEngineLocator.Resolve(debug, "CadTools/cad_worker.py"))
            AssertRoot(checkout, DxfSorter.CadEngineLocator.Resolve(debug, "StepTools/step_splitter.py"))
            InstallFixture(debug)
            AssertRoot(debug, DxfSorter.CadEngineLocator.Resolve(debug, "CadTools/cad_worker.py"))
            Dim external = Path.Combine(temporary, "explicit-package")
            InstallFixture(external)
            AssertRoot(external, DxfSorter.CadEngineLocator.Resolve(debug, "CadTools/cad_worker.py", external))

            ' A bare parent folder with engine files is not the owning checkout.
            Dim unrelated = Path.Combine(external, "unrelated-app")
            Directory.CreateDirectory(unrelated)
            Try
                DxfSorter.CadEngineLocator.Resolve(unrelated, "CadTools/cad_worker.py")
                Throw New Exception("Seosetu ülemkausta mootorit ei tohi valida.")
            Catch ex As InvalidOperationException
                If Not ex.Message.Contains(unrelated) OrElse Not ex.Message.Contains("Setup-CadEngine.cmd") OrElse Not ex.Message.Contains("python.exe") Then Throw New Exception("Puuduva mootori veateade peab näitama kontrollitud kausta ja seadistusjuhist.")
            End Try

            File.Delete(Path.Combine(debug, "StepTools", "runtime", "python.exe"))
            File.Delete(Path.Combine(checkout, "StepTools", "runtime", "python.exe"))
            ' FreeCAD uses its own runtime; scripts still resolve independently.
            Dim script = DxfSorter.CadEngineLocator.ResolveScript(debug, "CadTools/unfold_macro.py")
            If script <> Path.Combine(debug, "CadTools", "unfold_macro.py") Then Throw New Exception("FreeCAD-i skript peab leitama ka ilma Pythoni mootorita.")
            Try
                DxfSorter.CadEngineLocator.ResolveScript(debug, "../outside.py")
                Throw New Exception("Mootori skript ei tohi paketist väljuda.")
            Catch ex As ArgumentException
            End Try
            Console.WriteLine("PASS: mootor leitakse paketist, Visual Studio lähtekaustast või määratud paketist; juhuslikke Python-eid ei kasutata.")
        Finally
            Directory.Delete(temporary, True)
        End Try
    End Sub

    Private Sub AssertRoot(expected As String, engine As DxfSorter.CadEngineLocation)
        If engine.PackageRoot <> expected OrElse Not File.Exists(engine.Worker) OrElse Not File.Exists(engine.Python) Then Throw New Exception("Mootori asukoht ei klapi: " & engine.PackageRoot)
    End Sub

    Private Sub InstallFixture(root As String)
        For Each relative In {"StepTools/runtime/python.exe", "StepTools/step_splitter.py", "CadTools/cad_worker.py", "CadTools/unfold_macro.py"}
            WriteFile(Path.Combine(root, relative.Replace("/"c, Path.DirectorySeparatorChar)))
        Next
    End Sub

    Private Sub WriteFile(filename As String)
        Directory.CreateDirectory(Path.GetDirectoryName(filename))
        File.WriteAllText(filename, "fixture")
    End Sub
End Module
