Imports System.IO
Imports System.Windows.Forms
Imports DxfSorter.Bending

Partial Friend Class BendCheckForm
    Private defaultBendData As BystronicData
    Private xpert320Data As BystronicData
    Private xpert320Contours As BendTools

    Private ReadOnly Property Xpert320PackagePath As String
        Get
            Return Path.Combine(userFolder, BySoftPackage.FileName)
        End Get
    End Property

    Private Sub LoadInstalledXpert320()
        If Not File.Exists(Xpert320PackagePath) Then Return
        Try
            xpert320Data = BystronicData.LoadDefault(userFolder, BySoftPackage.Load(Xpert320PackagePath))
            xpert320Contours = BySoftPackage.LoadToolContours(Xpert320PackagePath)
        Catch ex As Exception
            Diagnostics.Warn("Xpert 320 andmebaas", ex.Message, Xpert320PackagePath)
        End Try
    End Sub

    Private Sub ApplyMachineData()
        ' 1.13.43: robotpingil (Robot Painutus) samad materjalid, aga TRUMPFi tööriistad (RobotPress).
        Dim chosen = If(String.Equals(SelectedMachine(), PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase),
            If(xpert320Data, defaultBendData), If(PressBrakeMachine.IsRobot(SelectedMachine()), RobotPress.Data(defaultBendData), defaultBendData))
        If chosen Is Nothing OrElse chosen Is bystronic Then Return
        Dim previousMaterial = SelectedMaterial()?.Name
        Dim previousThickness = Thickness()
        bystronic = chosen
        toolContours = If(chosen Is xpert320Data, xpert320Contours, Nothing)
        filling = True
        Try
            materialBox.Items.Clear()
            For Each material In chosen.Materials
                materialBox.Items.Add(material)
            Next
            materialBox.SelectedItem = If(chosen.Material(previousMaterial), If(chosen.Material("S355MC"), chosen.Materials.FirstOrDefault()))
        Finally
            filling = False
        End Try
        MaterialChanged()
        If stepModel Is Nothing AndAlso Double.IsFinite(previousThickness) Then thicknessBox.Text = Fmt(previousThickness)
        If verified IsNot Nothing Then UpdateDataSources()
    End Sub

    Private Sub ImportXpert320Package(Optional fromFolder As Boolean = False)
        Dim source As String
        If fromFolder Then
            Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali BySofti andmebaasi peakaust"), .UseDescriptionForTitle = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                source = dialog.SelectedPath
            End Using
        Else
            Using dialog As New OpenFileDialog With {.Title = UiMessage.DialogTitle("Impordi Xpert 320 BySofti andmebaas"), .Filter = UiMessage.DialogFilter("BySofti ZIP (*.zip)|*.zip")}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                source = dialog.FileName
            End Using
        End If
        Try
            Cursor = Cursors.WaitCursor
            Dim data = If(fromFolder, BySoftPackage.InstallFolder(source, userFolder), BySoftPackage.Install(source, userFolder))
            xpert320Data = BystronicData.LoadDefault(userFolder, data)
            xpert320Contours = BySoftPackage.LoadToolContours(Xpert320PackagePath)
            machineBox.SelectedItem = PressBrakeMachine.Xpert320Name
            ApplyMachineData()
            RecalculateNow()
            UiMessage.Show(Me, "Xpert 320 andmebaas on kasutusel.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Xpert 320 andmebaasi import", ex, source)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    Private Sub ExportXpert320Package(Optional toFolder As Boolean = False)
        If Not File.Exists(Xpert320PackagePath) Then
            UiMessage.Show(Me, "Impordi esmalt Seadete menüüst Xpert 320 BySofti kaust või ZIP.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim destination As String
        If toFolder Then
            Using dialog As New FolderBrowserDialog With {.Description = UiMessage.DialogTitle("Vali, kuhu luua Xpert 320 ekspordikaust"), .UseDescriptionForTitle = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                destination = Path.Combine(dialog.SelectedPath, "Xpert320-eksport")
                Dim number = 2
                While Directory.Exists(destination) OrElse File.Exists(destination)
                    destination = Path.Combine(dialog.SelectedPath, "Xpert320-eksport-" & number.ToString())
                    number += 1
                End While
            End Using
        Else
            Using dialog As New SaveFileDialog With {.Title = UiMessage.DialogTitle("Ekspordi Xpert 320 BySofti andmebaas"), .Filter = UiMessage.DialogFilter("BySofti ZIP (*.zip)|*.zip"),
                .FileName = "Xpert320-eksport.zip", .AddExtension = True}
                If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
                destination = dialog.FileName
            End Using
        End If
        Try
            Cursor = Cursors.WaitCursor
            Dim profile = PressSettings.Active.Find(PressBrakeMachine.Xpert320Name)
            Dim updated = If(toFolder, BySoftPackage.ExportFolder(Xpert320PackagePath, destination, profile.Table),
                BySoftPackage.Export(Xpert320PackagePath, destination, profile.Table))
            UiToast.NotifyFolder(Me, "BySofti andmebaas salvestatud: " & Path.GetFileName(destination) & Environment.NewLine &
                "Uuendatud paindetabeli ridu " & updated.ToString() & ".", If(toFolder, destination, Path.GetDirectoryName(destination)))
        Catch ex As Exception
            Diagnostics.ShowError(Me, "Xpert 320 andmebaasi eksport", ex, destination)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub
End Class
