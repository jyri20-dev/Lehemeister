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
        Dim chosen = If(String.Equals(SelectedMachine(), PressBrakeMachine.Xpert320Name, StringComparison.OrdinalIgnoreCase),
            If(xpert320Data, defaultBendData), defaultBendData)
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

    Private Sub ImportXpert320Package()
        Using dialog As New OpenFileDialog With {.Title = "Impordi Xpert 320 BySofti andmebaas", .Filter = "BySofti ZIP (*.zip)|*.zip"}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Cursor = Cursors.WaitCursor
                Dim data = BySoftPackage.Install(dialog.FileName, userFolder)
                xpert320Data = BystronicData.LoadDefault(userFolder, data)
                xpert320Contours = BySoftPackage.LoadToolContours(Xpert320PackagePath)
                machineBox.SelectedItem = PressBrakeMachine.Xpert320Name
                ApplyMachineData()
                RecalculateNow()
                MessageBox.Show(Me, "Xpert 320 andmebaas on kasutusel.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Xpert 320 andmebaasi import", ex, dialog.FileName)
            Finally
                Cursor = Cursors.Default
            End Try
        End Using
    End Sub

    Private Sub ExportXpert320Package()
        If Not File.Exists(Xpert320PackagePath) Then
            MessageBox.Show(Me, "Vali esmalt Seaded → Impordi Xpert 320 BySofti ZIP…", Text, MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New SaveFileDialog With {.Title = "Ekspordi Xpert 320 BySofti andmebaas", .Filter = "BySofti ZIP (*.zip)|*.zip",
            .FileName = "Xpert320-eksport.zip", .AddExtension = True}
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Cursor = Cursors.WaitCursor
                Dim profile = PressSettings.Active.Find(PressBrakeMachine.Xpert320Name)
                Dim updated = BySoftPackage.Export(Xpert320PackagePath, dialog.FileName, profile.Table)
                MessageBox.Show(Me, "BySofti ZIP salvestatud. Uuendatud paindetabeli ridu " & updated.ToString() & ".", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information)
            Catch ex As Exception
                Diagnostics.ShowError(Me, "Xpert 320 andmebaasi eksport", ex, dialog.FileName)
            Finally
                Cursor = Cursors.Default
            End Try
        End Using
    End Sub
End Class
