Imports netDxf
Imports netDxf.Entities

' Algjoonise mudeliruumi geomeetria lõikedetaili jaoks (E3a): iga nähtav objekt koos kehtiva kihiga. INSERT võetakse lahti
' (netDxf Insert.Explode, pesastus kuni 16 taset); ploki kihil "0" olev objekt saab INSERT-i kihi nagu DrawingPrep teegis.
' Peidetud (välja lülitatud või külmutatud kihi) objektid jäävad välja, sest teek ei võta neid kontuuridesse.
Friend NotInheritable Class SourceItem
    ' Mudeliruumi objekt (pesastatud INSERT-i puhul välimine INSERT).
    Public Owner As EntityObject
    ' Geomeetria maailmakoordinaatides (INSERT-i puhul lahti võetud koopia).
    Public Entity As EntityObject
    Public Layer As String
    ' Failijärjekord (võrdsete vastete korral eelistatakse varasemat).
    Public Index As Integer
End Class

Friend Module SourceGeometry
    Public Const MaxBlockDepth As Integer = 16

    Public Function Collect(document As DxfDocument, problems As List(Of String)) As List(Of SourceItem)
        Dim items As New List(Of SourceItem)
        document.Entities.ActiveLayout = "Model"
        For Each entity In document.Entities.All.ToList()
            Add(items, entity, entity, Nothing, 0, problems)
        Next
        Return items
    End Function

    Private Sub Add(items As List(Of SourceItem), owner As EntityObject, entity As EntityObject, inherited As String, depth As Integer, problems As List(Of String))
        If entity Is Nothing OrElse Not entity.IsVisible Then Return
        Dim layer = entity.Layer
        Dim name = If(layer Is Nothing, "0", layer.Name)
        If inherited IsNot Nothing AndAlso name.Equals("0", StringComparison.OrdinalIgnoreCase) Then name = inherited
        If layer IsNot Nothing AndAlso (layer.IsFrozen OrElse Not layer.IsVisible) Then Return
        Dim insert = TryCast(entity, Insert)
        If insert IsNot Nothing Then
            If insert.Block Is Nothing Then Return
            If depth >= MaxBlockDepth Then
                problems.Add("Ploki " & insert.Block.Name & " pesastus on liiga sügav")
                Return
            End If
            Dim children As List(Of EntityObject)
            Try
                children = insert.Explode()
            Catch ex As Exception
                problems.Add("Plokki " & insert.Block.Name & " ei saanud lahti võtta: " & ex.Message)
                Return
            End Try
            For Each child In children
                Add(items, owner, child, name, depth + 1, problems)
            Next
            Return
        End If
        items.Add(New SourceItem With {.Owner = owner, .Entity = entity, .Layer = name, .Index = items.Count})
    End Sub

    ' Objektikoordinaatide süsteem: tasapinnaline on ainult ±Z normaal; -Z korral on OCS-i x-telg -X (sama reegel mis teegi DxfGeometryCollector-is).
    ' Tagastab 0, kui objekt ei ole XY-tasapinnas.
    Public Function OcsSign(normal As Vector3) As Integer
        Dim length = normal.Modulus()
        If Not (length > 0) Then Return 1
        If Math.Abs(normal.X / length) > 0.000001 OrElse Math.Abs(normal.Y / length) > 0.000001 Then Return 0
        Return If(normal.Z < 0, -1, 1)
    End Function

    ' Objekti liik aruande jaoks (LWPOLYLINE, SPLINE, ELLIPSE …).
    Public Function KindName(entity As EntityObject) As String
        If TypeOf entity Is Polyline2D Then Return "LWPOLYLINE"
        If TypeOf entity Is Polyline3D Then Return "POLYLINE"
        Return entity.Type.ToString().ToUpperInvariant()
    End Function
End Module
