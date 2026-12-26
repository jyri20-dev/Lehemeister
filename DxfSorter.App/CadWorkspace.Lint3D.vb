Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0: 3D mudeli lint. Esimene sakk on lehtdetail (tema igapäevane töö), üldised kehad on sakil Kehad.
Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>3D käsk sammudega; nupp on esile tõstetud, kuni käsk käib.</summary>
    Private Sub Step3(caption As String, tip As String, icon As String, plan As Func(Of IEnumerable(Of CadStep)), Optional large As Boolean = False, Optional iconOnly As Boolean = False)
        Act(caption, tip, icon, Sub()
                                    PickNothing()
                                    StartSteps(caption, plan)
                                End Sub, large, iconOnly, sticky:=True)
    End Sub

    Private Sub BuildSheetTab()
        ribbon.AddTab("Leht", "3d", home:=True)
        SelectGroup()
        ribbon.AddGroup("Leht")
        Step3("Uus leht", "Uus leht: sisesta pikkus ja laius või klõpsa põrandal kahte nurka. Materjal ja paksus on paremal paneelil.", "sheetnew", Function() StepsPlate(), True)
        Act("Leht joonisest", "Tee 2D joonise kontuurist leht. Paindejooned oma kihil (Bend Lines Up / Down) volditakse kohe kokku.", "sheetdraw", Sub() SheetFromDrawing(), True)
        Act("Peegelpilt", "Detaili peegelpilt: vasak pool paremaks ja vastupidi, painded jäävad samale poole. Ctrl+Z toob tagasi.", "mirror", Sub() MirrorSheet())
        ribbon.AddGroup("Seinad")
        Step3("Sein", "Sein lehe servale: klõpsa serva (või lohista sellest) ja anna kõrgus hiirega või arvuga; miinus = alla.", "wall", Function() StepsWall(), True)
        Step3("Tõmba serva", "Muuda lehe või seina suurust: klõpsa serva (või lohista seda) ja anna nihe.", "pulledge", Function() StepsPull(), True)
        Step3("Äärepaine", "Kinnine äärepaine (180°, kokku pressitud): klõpsa serva; arv muudab ääre laiust, miinus = alla.", "hem", Function() StepsHem())
        Step3("Ümarda nurk", "Lehe või seina nurga ümardus: arv muudab raadiust, Enter = kõik välisnurgad.", "fillet", Function() StepsCorner(False))
        Step3("Faasi nurk", "Lehe või seina nurga faas: arv muudab suurust, Enter = kõik välisnurgad.", "chamfer", Function() StepsCorner(True))
        ribbon.AddGroup("Avad")
        Step3("Ring-ava", "Ring-ava seina pinnale: klõpsa keskpunkti või sisesta X,Y seina nurgast; arv muudab läbimõõtu.", "holeround", Function() StepsHole(SheetPart.HoleKind.Round), True)
        Step3("Nelinurkne ava", "Nelinurkne ava seina pinnale: klõpsa keskpunkti või sisesta X,Y; kaks arvu muudavad suurust.", "holerect", Function() StepsHole(SheetPart.HoleKind.Square), True)
        Step3("Pikkava", "Pikkava seina pinnale: klõpsa keskpunkti või sisesta X,Y; kaks arvu (pikkus laius) muudavad suurust.", "slot", Function() StepsHole(SheetPart.HoleKind.Slot))
        Step3("Avade rida", "Korda ava reas või võrgus: klõpsa ava, siis arv ja samm piki ning soovi korral risti.", "holegrid", Function() StepsGrid3D())
        Step3("Avad ringil", "Korda ava ringil: klõpsa ava, siis ringi keskpunkti; arv muudab avade arvu.", "holering", Function() StepsRing3D())
        Step3("Nihuta ava", "Ava uude kohta: klõpsa ava ja uut keskpunkti või sisesta X,Y. Ava saab ka lihtsalt lohistada.", "move", Function() StepsMoveHole())
        Step3("Kustuta sein või ava", "Klõpsa seina, painet või ava serva: see kaob koos sellega, mis selle küljes on.", "erase", Function() StepsErase3D())
        ribbon.AddGroup("Laotus")
        Act("Laota lahti", "Laota detail samas vaates lahti või voldi tagasi kokku.", "unfold", Sub() ToggleSpread(), True, isChecked:=Function() Sheets().Any(Function(one) one.Body.Spread IsNot Nothing))
        Act("Laotus joonisele", "Ava lahtilaotus 2D joonisena: lõikekontuur ja paindejooned oma kihil.", "flatdraw", Sub() FlatToDrawing(), True)
        ribbon.AddGroup("Mõõt")
        Step3("Mõõda", "Hiire all oleva serva pikkus, seina suurus või painde nurk; kaks klõpsu annavad nende vahe.", "measure", Function() StepsMeasure3D(), True)
        ribbon.AddGroup("Painutus")
        Act("Edasi Painutusse", "Ava see Painutuses: 2D joonis läheb DXF-ina (paindejoonte kihid jäävad painetena), keha STEP-ina.", "tobending", Sub() SendToBending(), True)
        ViewColumn3D()
    End Sub

    Private Sub ViewColumn3D()
        ribbon.AddGroup("Vaade")
        Act("Algvaade", "Ruumiline vaade, kogu detail aknas.", "viewiso", Sub() SeeHome(), iconOnly:=True)
        Act("Kogu detail aknasse", "Mahuta kogu detail vaatesse.", "zoomfit", Sub()
                                                                                       FitScene()
                                                                                       RefreshMarks()
                                                                                   End Sub, iconOnly:=True)
        Act("Otsevaade pinnale", "Vaata valitud pinda otse; kui midagi ei ole valitud, siis pealt.", "viewplan", Sub() SeePlan(), iconOnly:=True)
        Act("Pealt", "Vaade pealt.", "viewtop", Sub() SeeFrom(-GeoVector.ZAxis, GeoVector.YAxis), iconOnly:=True)
        Act("Eest", "Vaade eest.", "viewfront", Sub() SeeFrom(GeoVector.YAxis, GeoVector.ZAxis), iconOnly:=True)
        Act("Paremalt", "Vaade paremalt.", "viewright", Sub() SeeFrom(-GeoVector.XAxis, GeoVector.ZAxis), iconOnly:=True)
        Act("Alt", "Vaade alt.", "viewbottom", Sub() SeeFrom(GeoVector.ZAxis, GeoVector.YAxis), iconOnly:=True)
        Act("Tagant", "Vaade tagant.", "viewback", Sub() SeeFrom(-GeoVector.YAxis, GeoVector.ZAxis), iconOnly:=True)
        Act("Vasakult", "Vaade vasakult.", "viewleft", Sub() SeeFrom(GeoVector.XAxis, GeoVector.ZAxis), iconOnly:=True)
    End Sub

    ' ---------- leht ja üldine keha ----------

    ''' <summary>Tahke keha samast kirjeldusest (salvestamisel koos teiste kehadega ja üldiste kehakäskude jaoks).</summary>
    Private Function SolidOf(part As SheetPart) As Solid
        Dim source = TempFile("keha-" & Guid.NewGuid().ToString("N") & ".step")
        Try
            part.Fold(source)
            Dim model = Project.ReadFromFile(source, "stp")?.GetActiveModel()
            If model Is Nothing Then Return Nothing
            For index = 0 To model.Count - 1
                Dim found = TryCast(model(index), Solid)
                If found Is Nothing Then Continue For
                model.Remove(found)
                Return found
            Next
            Return Nothing
        Finally
            Try
                File.Delete(source)
            Catch ex As IOException
            End Try
        End Try
    End Function

    ''' <summary>Lehtdetail tavaliseks kehaks: siis saab kasutada saki Kehad käske, seinu ja avasid enam eraldi muuta ei saa.</summary>
    Private Sub SheetsToSolids()
        Dim found = Sheets(), pipes = Tubes()
        If found.Count + pipes.Count = 0 Then
            UiMessage.Show(Me, "Mudelis ei ole lehtdetaili ega toru.", "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            Cursor = Cursors.WaitCursor
            StopCommand()
            PickNothing()
            Dim made = found.Select(Function(one) (one.Item, Body:=SolidOf(one.Body.Part))).Concat(pipes.Select(Function(one) (one.Item, Body:=SolidOf(one.Body.Tube)))).Where(Function(one) one.Body IsNot Nothing).ToList()
            AsOneStep(Sub()
                          For Each one In made
                              cad.CadFrame.Project.SetDefaults(one.Body)
                              DrawingModel.Remove(one.Item)
                              DrawingModel.Add(one.Body)
                          Next
                      End Sub)
            FillSheetPanel()
            RefreshMarks()
            Dim lost = LostNote(found.Select(Function(one) one.Body).FirstOrDefault(Function(one) one.Folded.Skipped > 0))
            If lost <> "" Then UiMessage.Show(Me, lost, "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 3D: leht kehaks", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ''' <summary>Ühe paksusega keha tagasi lehtdetailiks.</summary>
    Private Sub SolidToSheet()
        Dim bodies = SceneItems().OfType(Of Solid)().ToList()
        If bodies.Count <> 1 Then
            UiMessage.Show(Me, If(bodies.Count = 0, "Mudelis ei ole tavalist keha.", "Mudelis on mitu keha: jäta alles üks."), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim source = TempFile("leheks.step")
        Try
            Cursor = Cursors.WaitCursor
            StopCommand()
            Dim lone = Project.CreateSimpleProject()
            lone.GetActiveModel().Add(bodies(0).Clone())
            If Not lone.Export(source, "stp") Then Throw New IOException("STEP-i eksport ei õnnestunud.")
            Dim part = SheetPart.FromStep(source)
            Dim body = MakeSheet(part)
            AsOneStep(Sub()
                          DrawingModel.Remove(bodies(0))
                          DrawingModel.Add(body)
                      End Sub)
            sheetThickness = part.Thickness
            KeepStock()
            FillSheetPanel()
            RefreshMarks()
        Catch ex As StepImport.SheetMetalException
            UiMessage.Show(Me, DxfSorter.UiText.Translate("Kehast ei saa lehtdetaili teha:") & " " & DxfSorter.UiText.Translate(ex.Message), "Joonestus", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.ShowError(Me, "Joonestus 3D: keha leheks", ex)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ''' <summary>Mudel STEP-failina: ühest lehtdetailist kirjutatakse fail otse kirjeldusest, muidu läheb kogu mudel (lehtdetailid kehadena).</summary>
    Private Sub WriteStep(target As String, ByRef leftOut As Integer)
        Dim items = SceneItems(), found = Sheets(), pipes = Tubes()
        ' Ainult torud: fail kirjutatakse otse kirjeldusest ja avaneb hiljem jälle muudetavana.
        If pipes.Count > 0 AndAlso pipes.Count = items.Count Then
            TubeSolid.WriteAll(pipes.Select(Function(one) one.Body.Tube), target, openedName)
            Return
        End If
        If found.Count = 1 AndAlso items.Count = 1 Then
            found(0).Body.Part.Fold(target, If(openedName = "", "leht", openedName))
            Return
        End If
        If Not ProjectForExport(leftOut, solids:=True).Export(target, "stp") Then Throw New IOException("STEP-i eksport ei õnnestunud.")
        StepImport.StepTidy.DropRepeatedBodies(target)
    End Sub
End Class
