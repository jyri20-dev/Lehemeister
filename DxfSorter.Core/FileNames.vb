Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions

Public Partial Class Drawing
    ' Detaili nime pikim lubatud pikkus (märki). Pikema nimega detaili ei salvestata: ta saab veaoleku, ülejäänud detailid salvestatakse.
    ' Nime ei lühendata vaikselt.
    Public Const MaxPartNameLength As Integer = 12
    ' Paksuseta detailide kaust (paksuse alamkaustade kõrval).
    Public Const NoThicknessFolder As String = "Paksuseta"

    Private Shared ReadOnly ReservedNamePattern As New Regex("^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)

    Private Shared Function ShortText(value As String) As String
        Return If(value.Length > 60, value.Substring(0, 30) & "..." & value.Substring(value.Length - 20), value)
    End Function

    ' Windowsi failinimes keelatud märgid asendatakse: "/" ja "\" -> "-" (nt 02/21 -> 02-21, Monitor loeb), muud keelatud märgid ja juhtmärgid -> "_".
    Public Shared Function CleanName(value As String) As String
        Return Regex.Replace(If(value, "").Replace("/", "-").Replace("\", "-"), "[<>:""|?*\x00-\x1F]", "_")
    End Function

    ' Nothing, kui (puhastatud) nimi sobib; muidu põhjus(ed) eesti keeles. Piirid: MaxPartNameLength märki, mitte Windowsi reserveeritud nimi
    ' (CON, PRN, AUX, NUL, COM1-9, LPT1-9, ka laiendiga "PRN.1") ning ilma lõpu punkti ja tühikuta.
    Public Shared Function NameProblem(name As String) As String
        If String.IsNullOrWhiteSpace(name) Then Return "nimi puudub"
        Dim reasons As New List(Of String)
        If name.Length > MaxPartNameLength Then reasons.Add("nimi on " & name.Length.ToString(CultureInfo.InvariantCulture) & " märki, lubatud " & MaxPartNameLength.ToString(CultureInfo.InvariantCulture))
        If ReservedNamePattern.IsMatch(name) Then reasons.Add("nimi on Windowsi reserveeritud failinimi")
        If name.EndsWith(".") OrElse name.EndsWith(" ") Then reasons.Add("nimi lõpeb punkti või tühikuga")
        Return If(reasons.Count = 0, Nothing, String.Join("; ", reasons))
    End Function

    ' Keelatud märgid asendatakse ("nimi muudetud: algne -> uus"); pärast seda liiga pika, reserveeritud või punkti/tühikuga lõppeva nimega
    ' detail saab veaoleku ja jääb salvestamata (teised salvestatakse). Vaikset lühendamist ei ole.
    Private Sub CheckPartNames()
        Dim bad As New List(Of String)
        For Each p In Parts.Where(Function(x) x.Status = "Valmis" OrElse x.NeedsContourChoice)
            Dim problem = ApplyNameRules(p)
            If problem Is Nothing Then Continue For
            If p.NeedsContourChoice Then
                ' Segane detail: olek jääb (kontuuri saab valida), märkus näitab nimeprobleemi juba enne klõpsu.
                p.Note = "nimi ei sobi: " & problem
            Else
                p.Status = "Nimi ei sobi: " & problem
            End If
            bad.Add("'" & ShortText(p.Name) & "' (" & problem & ")")
        Next
        If bad.Count > 0 Then Warnings.Add(bad.Count.ToString(CultureInfo.InvariantCulture) & " detaili nimi ei sobi, neid ei salvestata: " & ListSome(bad) & ". Muuda nimi CAD-is ja ava joonis uuesti.")
    End Sub

    ' Asendab keelatud märgid (hoiatus "Nimi muudetud") ja annab Nothing, kui nimi sobib, muidu põhjuse.
    Private Function ApplyNameRules(p As Part) As String
        Dim clean = CleanName(p.Name)
        If clean <> p.Name Then
            Warnings.Add("Nimi muudetud: '" & ShortText(p.Name) & "' -> '" & ShortText(clean) & "' (Windowsi failinimes keelatud märgid).")
            p.OriginalName = p.Name : p.Name = clean
        End If
        Return NameProblem(p.Name)
    End Function

    ' Paksuseta detailid salvestatakse kausta "Paksuseta"; paksust ei valita kunagi vaikimisi.
    Private Sub ReportMissingThickness()
        Dim missing = Parts.Where(Function(x) x.Status = "Valmis" AndAlso x.Thickness Is Nothing).Select(Function(x) x.Name).ToList()
        If missing.Count > 0 Then Warnings.Add("Paksus puudub " & missing.Count.ToString(CultureInfo.InvariantCulture) & " detailil (" & ListSome(missing) & "): salvestatakse kausta '" & NoThicknessFolder & "'.")
    End Sub

    Private Shared Function ListSome(items As List(Of String)) As String
        Return String.Join("; ", items.Take(8)) & If(items.Count > 8, "; ... ja veel " & (items.Count - 8).ToString(CultureInfo.InvariantCulture), "")
    End Function

    Private Shared Function ThicknessFolder(p As Part) As String
        Return If(p.Thickness Is Nothing, NoThicknessFolder, p.Thickness & "mm")
    End Function
End Class
