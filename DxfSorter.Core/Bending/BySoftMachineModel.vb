Imports System.Globalization
Imports System.IO
Imports System.Xml.Linq

Namespace Bending

    Public NotInheritable Class BySoftMachineModel
        Public Property Ram As SimPoint()
        Public Property Table As SimPoint()
        Public ReadOnly Property Axes As New Dictionary(Of String, (Minimum As Double, Maximum As Double))(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Property BackStops As New List(Of BackStopModel)

        Public Class BackStopModel
            Public Property Contour As SimPoint()
            Public Property XAxis As String
            Public ReadOnly Property Contacts As New List(Of (X As Double, Y As Double, Z As Double))
        End Class

        Friend Shared Function Read(root As XElement) As BySoftMachineModel
            If root Is Nothing OrElse root.Name.LocalName <> "BendingMachine" Then Throw New InvalidDataException("BySofti masina mudel puudub.")
            Dim machine As New BySoftMachineModel
            machine.Ram = ReadContactContour(ModelInside(root, "Beam"), "LowerContactPoint")
            machine.Table = ReadContactContour(ModelInside(root, "Table"), "UpperContactPoint")
            For Each axis In root.Descendants().Where(Function(e) e.Attribute("AxisName") IsNot Nothing AndAlso e.Attribute("PositionRange") IsNot Nothing)
                Dim minimum As Double, maximum As Double
                If Not BendTools.TryPair(axis.Attribute("PositionRange").Value, minimum, maximum) OrElse minimum > maximum Then
                    Throw New InvalidDataException("BySofti telje käiguvahemik on vigane.")
                End If
                machine.Axes.Add(axis.Attribute("AxisName").Value, (minimum, maximum))
            Next
            For Each stopElement In root.Descendants().Where(Function(e) e.Name.LocalName = "BackStop")
                Dim x = stopElement.Descendants().Select(Function(e) e.Attribute("AxisName")?.Value).
                    FirstOrDefault(Function(name) name IsNot Nothing AndAlso name.StartsWith("XB", StringComparison.OrdinalIgnoreCase))
                Dim model = stopElement.Elements().FirstOrDefault(Function(e) e.Name.LocalName = "Model")
                If x Is Nothing OrElse model Is Nothing Then Continue For
                Dim stopModel As New BackStopModel With {.XAxis = x, .Contour = BendTools.ContourPoints(model)}
                For Each contact In model.Descendants().Where(Function(e) e.Name.LocalName = "BackStopReferencePoint" AndAlso e.Attribute("Type")?.Value = "Stop")
                    Dim px = BystronicData.Number(contact, "OffsetX"), py = BystronicData.Number(contact, "OffsetY"), pz = BystronicData.Number(contact, "OffsetZ")
                    If Double.IsFinite(px) AndAlso Double.IsFinite(py) AndAlso Double.IsFinite(pz) Then stopModel.Contacts.Add((px, py, pz))
                Next
                If stopModel.Contacts.Count > 0 Then machine.BackStops.Add(stopModel)
            Next
            Return machine
        End Function

        Private Shared Function ModelInside(root As XElement, group As String) As XElement
            Return root.Elements().FirstOrDefault(Function(e) e.Name.LocalName = group)?.
                Elements().FirstOrDefault(Function(e) e.Name.LocalName = "Model")
        End Function

        Private Shared Function ReadContactContour(model As XElement, contact As String) As SimPoint()
            Dim x As Double, y As Double
            If model Is Nothing OrElse Not BendTools.TryPair(model.Attribute(contact)?.Value, x, y) Then
                Throw New InvalidDataException("BySofti masina ühenduspunkt " & contact & " puudub.")
            End If
            Return BendTools.ContourPoints(model).Select(Function(point) New SimPoint(point.X - x, point.Y - y)).ToArray()
        End Function

        ' XY-ristlõike jaoks pakutav kontakt. R-, Z- ja Y-telje masinakoordinaadid vajavad eraldi kontrolli.
        Friend Function GaugeAt(edgeX As Double) As (StopModel As BackStopModel, X As Double, ContactY As Double)?
            For Each model In BackStops
                Dim travel As (Minimum As Double, Maximum As Double)
                If Not Axes.TryGetValue(model.XAxis, travel) Then Continue For
                For Each contact In model.Contacts.OrderBy(Function(point) point.X).ThenBy(Function(point) point.Y)
                    Dim x = edgeX - contact.X
                    If x >= travel.Minimum AndAlso x <= travel.Maximum Then Return (model, x, contact.Y)
                Next
            Next
            Return Nothing
        End Function

        Public Function DescribeAxes() As String
            Dim wanted = {"XB1", "XB2", "RB1", "RB2", "ZB1", "ZB2", "Y1", "Y2"}
            Return String.Join(" · ", wanted.Where(Function(name) Axes.ContainsKey(name)).
                Select(Function(name) name & " " & Axes(name).Minimum.ToString("0.#", CultureInfo.CurrentCulture) & "…" &
                       Axes(name).Maximum.ToString("0.#", CultureInfo.CurrentCulture) & " mm"))
        End Function
    End Class
End Namespace
