Imports System.IO
Imports DxfSorter.Laser
Imports netDxf
Imports netDxf.Entities

''' <summary>Laserite laua mõõdud (LaserTable, kasutaja reeglid 19.12.2026): fiiber 1500 × 3000, gaas 2500 × 6000, detail võib olla
''' kumba pidi. Laserile analüüs lisab fiibrile mittemahtuvale detailile märkuse ja saadab kummalegi lauale mittemahtuva kontrolli.</summary>
Friend Module LaserTableRegression
    Private Sub Expect(condition As Boolean, message As String)
        If Not condition Then Throw New Exception("Laseri laud: " & message)
    End Sub

    Private Function Plate(root As String, name As String, width As Double, height As Double) As LaserPart
        Dim document As New DxfDocument()
        document.Entities.Add(New Polyline2D({New Polyline2DVertex(0, 0), New Polyline2DVertex(width, 0), New Polyline2DVertex(width, height), New Polyline2DVertex(0, height)}, True))
        Dim file = Path.Combine(root, name)
        document.Save(file)
        Dim result = LaserPrep.Analyze(file)
        Expect(result.Parts.Count = 1, name & ": oodati üht detaili, leiti " & result.Parts.Count)
        Return result.Parts(0)
    End Function

    Public Sub Run()
        Expect(LaserTable.FitsFiber(3000, 1500) AndAlso LaserTable.FitsFiber(1500, 3000), "täpselt laua suurune detail mahub fiibrile kumba pidi")
        Expect(Not LaserTable.FitsFiber(3000.5, 1500) AndAlso Not LaserTable.FitsFiber(1600, 1600), "suurem detail ei mahu fiibrile")
        Expect(LaserTable.FitsGas(6000, 2500) AndAlso LaserTable.FitsGas(2500, 6000) AndAlso Not LaserTable.FitsGas(6001, 2500) AndAlso Not LaserTable.FitsGas(2600, 2600), "gaasi laud 2500 x 6000")
        Expect(LaserTable.TableSizeNote(1000, 500) = "", "mahtuv detail ei saa märkust")
        Expect(LaserTable.TableSizeNote(2000, 4000).Contains("ainult gaasilaser"), "fiibrile mittemahtuv detail: ainult gaasilaser")
        Expect(LaserTable.TableSizeNote(3000, 7000).Contains("ühelegi lauale"), "kummalegi lauale mittemahtuv detail")

        Dim root = Directory.CreateTempSubdirectory("lehemeister-laud-test-").FullName
        Try
            Dim small = Plate(root, "vaike.dxf", 1000, 500)
            Expect(Not small.Notes.Any(Function(n) n.Contains("lauale")), "1000 x 500 ei saa laua märkust: " & String.Join(" / ", small.Notes))
            Dim gasOnly = Plate(root, "gaas.dxf", 2000, 4000)
            Expect(gasOnly.Notes.Any(Function(n) n.Contains("ainult gaasilaser")), "2000 x 4000 saab gaasilaseri märkuse: " & String.Join(" / ", gasOnly.Notes))
            Dim tooBig = Plate(root, "suur.dxf", 3000, 7000)
            Expect(tooBig.Status = LaserStatus.Check AndAlso tooBig.Notes.Any(Function(n) n.Contains("ühelegi lauale")), "3000 x 7000 läheb kontrolli: " & String.Join(" / ", tooBig.Notes))
            Console.WriteLine("PASS: laseri laud — fiiber 1500 x 3000 ja gaas 2500 x 6000 kumba pidi; 2000 x 4000 saab märkuse 'ainult gaasilaser', 3000 x 7000 läheb kontrolli, 1000 x 500 märkuseta")
        Finally
            Try
                Directory.Delete(root, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub
End Module
