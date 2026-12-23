Imports System.Collections.Generic
Imports System.Linq

Namespace Bending

    ''' <summary>Kasutaja määratud painete järjekord (1.17.0, kasutaja 23.12.2026: "võimalus painete järjekorda muuta"):
    ''' sama järjekord näidatakse simulatsioonis ja kirjutatakse pingi faili. Paindenumbrid on 0-põhised.</summary>
    Public Module BendOrdering
        ''' <summary>Kasutaja järjekord praeguste paindenumbrite peal: olemasolevad tema järjekorras, puuduvad lõppu algses järjekorras.</summary>
        Public Function ArrangeBends(available As IEnumerable(Of Integer), wanted As IEnumerable(Of Integer)) As Integer()
            Dim all = If(available, Enumerable.Empty(Of Integer)()).Distinct().ToList()
            Dim result = If(wanted, Enumerable.Empty(Of Integer)()).Where(Function(bend) all.Contains(bend)).Distinct().ToList()
            result.AddRange(all.Where(Function(bend) Not result.Contains(bend)).ToList())
            Return result.ToArray()
        End Function

        ''' <summary>Uus loend, kus element kohalt fromIndex on tõstetud kohale toIndex (piiridest välja minev koht lõigatakse).</summary>
        Public Function MovedBend(order As IList(Of Integer), fromIndex As Integer, toIndex As Integer) As Integer()
            Dim result = If(order, New List(Of Integer)).ToList()
            If fromIndex < 0 OrElse fromIndex >= result.Count Then Return result.ToArray()
            Dim bend = result(fromIndex)
            result.RemoveAt(fromIndex)
            result.Insert(Math.Max(0, Math.Min(result.Count, toIndex)), bend)
            Return result.ToArray()
        End Function

        ''' <summary>Painde nurgad detailil, mis on painutatud järjekorra sammuni position (1.18.0, järjekorra akna 3D-pilt): varasemad
        ''' sammud lõppnurgaga, samm position osaga fraction (0…1) lõppnurgast, hilisemad 0 (veel sirge). position &lt; 0 = valmis detail.</summary>
        Public Function StageAngles(angles As IList(Of Double), order As IList(Of Integer), position As Integer, fraction As Double) As Double()
            Dim result(angles.Count - 1) As Double
            If position < 0 OrElse order Is Nothing Then
                For i = 0 To angles.Count - 1
                    result(i) = angles(i)
                Next
                Return result
            End If
            Dim share = Math.Max(0, Math.Min(1, fraction))
            For place = 0 To Math.Min(position, order.Count - 1)
                Dim bend = order(place)
                If bend < 0 OrElse bend >= angles.Count Then Continue For
                result(bend) = If(place < position, angles(bend), angles(bend) * share)
            Next
            Return result
        End Function

        ''' <summary>Iga rea (keys: rea paine) järjekorranumber 0…n−1 pingi faili jaoks (BendSeqOrder). order = Nothing jätab faili järjekorra;
        ''' loendist puuduvad painded tulevad lõppu.</summary>
        Public Function SequenceNumbers(keys As IList(Of Integer), order As IList(Of Integer)) As Integer()
            Dim rank = Function(row As Integer) As Integer
                           If order Is Nothing Then Return 0
                           Dim position = order.IndexOf(keys(row))
                           Return If(position < 0, order.Count, position)
                       End Function
            Dim sorted = Enumerable.Range(0, keys.Count).OrderBy(rank).ToList()
            Dim result(keys.Count - 1) As Integer
            For position = 0 To sorted.Count - 1
                result(sorted(position)) = position
            Next
            Return result
        End Function
    End Module
End Namespace
