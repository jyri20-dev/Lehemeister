Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Kasutaja määratud painete järjekord (1.17.0). Paindenumbrid on samad, mida kasutaja näeb: profiilil tabeli paine (P1 = 0),
' STEP-i üldisel lahtilaotusel "Paine 1" = 0, joonise 3D-järjekorral märke number.
Partial Friend Class BendCheckForm
    Private ReadOnly orderButton As New Button With {.Text = "Painete järjekord…", .AutoSize = True, .Tag = "compact", .Enabled = False}
    Private userOrder As Integer()
    ' Mille kohta järjekord käib: uus detail või muutunud painete arv alustab automaatsest.
    Private userOrderPart As String = ""

    ' Uus detail (read täideti programmist, failist või puhastati): eelmise detaili järjekord ei kandu üle.
    Private Sub ForgetOrder()
        userOrder = Nothing
        userOrderPart = ""
    End Sub

    Private Function IsGeneralStepPart() As Boolean
        Return inputMode = "step" AndAlso stepShop IsNot Nothing AndAlso Not stepIsProfile
    End Function

    ' Praeguse detaili painded järjekorra akna jaoks; tühi loend = järjekorda muuta ei saa (karp, paindeid alla kahe).
    Private Function OrderRows() As List(Of BendOrderForm.BendOrderRow)
        Dim result As New List(Of BendOrderForm.BendOrderRow)
        If inputMode = "tray" Then Return result
        If IsGeneralStepPart() Then
            For i = 0 To stepShop.Bends.Count - 1
                Dim bend = stepShop.Bends(i)
                result.Add(New BendOrderForm.BendOrderRow With {.Id = i, .Name = "Paine " & (i + 1).ToString(), .Up = bend.Up, .Angle = bend.Angle, .Length = bend.Length})
            Next
        ElseIf HasDrawingPreview() AndAlso current Is Nothing Then
            For i = 0 To lastFlatMarks.Count - 1
                Dim mark = lastFlatMarks(i)
                If Double.IsNaN(mark.Angle) OrElse mark.Angle <= 0 Then Continue For
                result.Add(New BendOrderForm.BendOrderRow With {.Id = i, .Name = "P" & (i + 1).ToString(), .Up = mark.Up, .Angle = mark.Angle, .Length = mark.Length})
            Next
        ElseIf current IsNot Nothing Then
            For i = 0 To current.BendCount - 1
                Dim up = current.Ups Is Nothing OrElse i >= current.Ups.Length OrElse current.Ups(i)
                result.Add(New BendOrderForm.BendOrderRow With {.Id = i, .Name = "P" & (i + 1).ToString(), .Up = up, .Angle = current.Angles(i), .Length = SimSpanFor(i)})
            Next
        End If
        Return result
    End Function

    Private Function OrderPartKey(count As Integer) As String
        Return inputMode & "|" & stepName & "|" & openedProgram & "|" & count.ToString()
    End Function

    ' Kasutaja järjekord, kui see käib praeguse detaili kohta; muidu Nothing.
    Private Function ActiveOrder(count As Integer) As Integer()
        If userOrder Is Nothing OrElse userOrder.Length <> count OrElse userOrderPart <> OrderPartKey(count) OrElse
            userOrder.Distinct().Count() <> count Then Return Nothing
        Return userOrder
    End Function

    Private Function HasOwnOrder() As Boolean
        If IsGeneralStepPart() Then Return ActiveOrder(stepShop.Bends.Count) IsNot Nothing
        Return current IsNot Nothing AndAlso ActiveOrder(current.BendCount) IsNot Nothing
    End Function

    Private Sub UpdateOrderButton()
        Dim count = 0
        If inputMode <> "tray" Then
            If IsGeneralStepPart() Then
                count = stepShop.Bends.Count
            ElseIf current IsNot Nothing Then
                count = current.BendCount
            ElseIf HasDrawingPreview() Then
                count = lastFlatMarks.Where(Function(mark) Not Double.IsNaN(mark.Angle) AndAlso mark.Angle > 0).Count()
            End If
        End If
        orderButton.Visible = NasAccount.Visible("order")
        orderButton.Enabled = count > 1
        orderButton.Text = If(ActiveOrder(count) Is Nothing, "Painete järjekord…", "Painete järjekord (sinu) …")
    End Sub

    Private Sub ChangeBendOrder(sender As Object, e As EventArgs)
        If Not flangeGrid.EndEdit() Then Return
        RecalculateNow()
        Dim rows = OrderRows()
        If rows.Count < 2 Then Return
        Dim natural = rows.Select(Function(row) row.Id).ToArray()
        Dim chosen = ActiveOrder(rows.Count)
        Dim automatic = natural
        Dim check As Func(Of Integer(), (Ok As Boolean, Text As String)) = Nothing
        ' Kokkupõrge kontrollitakse samadel tingimustel, mil on olemas simulatsioon (profiil, tööriistade kontuurid, kuni 10 painet).
        Dim tools = simTools, part = current
        If Not IsGeneralStepPart() AndAlso part IsNot Nothing AndAlso tools IsNot Nothing AndAlso simPlan IsNot Nothing AndAlso part.BendCount <= BendSimulation.MaxBends Then
            Dim best = BendSimulation.FindOrder(part, tools)
            If best.Feasible Then automatic = best.Order
            check = Function(order)
                        Dim plan = BendSimulation.CheckOrder(part, tools, order)
                        If Not plan.Feasible Then Return (False, plan.Message)
                        Dim moves As New List(Of String)
                        If plan.Flips > 0 Then moves.Add(plan.Flips.ToString() & " ümberpööramist")
                        If plan.Turns > 0 Then moves.Add(plan.Turns.ToString() & " otsa vahetust")
                        Return (True, "Kokkupõrkeid ei leitud" & If(moves.Count > 0, " (" & String.Join(", ", moves) & ")", "") & ".")
                    End Function
        End If
        Using dialog As New BendOrderForm(rows, If(chosen, automatic), automatic, check, OrderScene(rows))
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            userOrder = dialog.ResultOrder
            userOrderPart = OrderPartKey(rows.Count)
        End Using
        Diagnostics.EventInfo("Painete järjekord", If(userOrder Is Nothing, "automaatne", String.Join(" → ", userOrder.Select(Function(b) (b + 1).ToString()))), stepName)
        dirty = True
        drawingSimSteps = Nothing
        RecalculateNow()
        If currentView = "sim" AndAlso IsDrawingSimMode() Then StartDrawingSim()
        UpdateOrderButton()
    End Sub

    ''' <summary>1.18.0 (kasutaja 23.12.2026: "painde järjekord võiks kuvada kõrval ka seda pilti et mida muudad" ja "3d formaadis võiks
    ''' muutus näidata"): pilt järjekorra aknale (BendOrderScenes). Nothing = pilti ei saa teha: aken avaneb ilma pildita ja
    ''' järjekorda saab ikka muuta.</summary>
    Private Function OrderScene(rows As List(Of BendOrderForm.BendOrderRow)) As BendOrderScene
        Try
            Dim ids = rows.Select(Function(bendRow) bendRow.Id).ToList()
            If HasDrawingPreview() AndAlso (IsGeneralStepPart() OrElse current Is Nothing) AndAlso BendOrderScenes.MarksMatch(lastFlatMarks, ids) Then
                Return BendOrderScenes.ForDrawing(lastFlatBlank.Contour, lastFlatBlank.Holes, lastFlatBlank.Cutouts, lastFlatMarks, lastFlatThickness, ids)
            End If
            If IsGeneralStepPart() Then
                ' 1.24.0: kui mudelit saab sammhaaval painutada (SolidFold), näitab pilt detaili valitud sammuni; muidu valmis mudelit.
                If HasStepFold() Then
                    Return BendOrderScenes.ForFold(stepShop.Pattern, Function(bendLine) stepShop.Bends.FindIndex(Function(bend) bend.Index = bendLine.BendIndex), stepFold,
                                                   stepShop.Bends.Select(Function(bend) bend.Index).ToList())
                End If
                Return BendOrderScenes.ForSolid(stepShop.Pattern, Function(bendLine) stepShop.Bends.FindIndex(Function(bend) bend.Index = bendLine.BendIndex), stepSolidMesh)
            End If
            If current IsNot Nothing Then
                Return BendOrderScenes.ForProfile(current, CDbl(partWidthBox.Value), If(inputMode = "step" AndAlso stepIsProfile, stepShop?.Pattern, Nothing), AddressOf ProfileBendRow)
            End If
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IndexOutOfRangeException OrElse
            TypeOf ex Is IO.InvalidDataException
            Diagnostics.Record("Painete järjekord: pilt", ex)
        End Try
        Return Nothing
    End Function

    ' Pingi faili järjekord lahtilaotuse paindenumbritena (BpxSettings.BendOrder). Nothing = faili järjekord nagu enne.
    Private Function PressBendOrder(fromStep As Boolean) As IList(Of Integer)
        If IsGeneralStepPart() Then
            Dim chosen = ActiveOrder(stepShop.Bends.Count)
            Return chosen?.Select(Function(i) stepShop.Bends(i).Index).ToList()
        End If
        If current Is Nothing Then Return Nothing
        Dim order = ActiveOrder(current.BendCount)
        If order Is Nothing OrElse Not fromStep Then Return order
        ' STEP-profiil: tabeli paine → mudeli paine.
        If order.Any(Function(i) i >= profileBendReferences.Count) Then Return Nothing
        Return order.Select(Function(i) profileBendReferences(i).BendIndex).ToList()
    End Function
End Class
