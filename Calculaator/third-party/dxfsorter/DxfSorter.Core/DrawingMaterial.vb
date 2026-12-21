Imports System.Globalization

' Detailide materjali tuvastus (Jüri 27.10): iga detaili infotekstist (PART_NAME / positsioonisilt), muidu ühest materjalist joonise muudes
' tekstides (tiitelplokk, tabel). Reeglid ja margid: PartMaterial. Midagi ei oleta: mitme erineva materjaliga tekst või joonis jätab materjali
' määramata (hoiatus), tundmatu materjaliga detail salvestatakse nagu varem (paksuse kaust otse sihtkausta all).
Partial Public Class Drawing
    Private Sub DetectMaterials()
        If Parts.Count = 0 Then Return
        Dim mixed As New List(Of String)
        For Each p In Parts
            If p.Label Is Nothing Then Continue For
            Dim ambiguous As Boolean
            Dim found = PartMaterial.FromLabel(EntityText(p.Label), ambiguous)
            If found.HasValue Then
                p.Material = found.Value.Family : p.MaterialGrade = found.Value.Grade : p.MaterialOrigin = PartMaterial.OriginLabel
            ElseIf ambiguous Then
                mixed.Add(p.Name)
            End If
        Next
        If mixed.Count > 0 Then Warnings.Add("Detaili infotekstis on mitu erinevat materjali (" & ListSome(mixed) & "): materjal jäi määramata. Jäta infoteksti ainult üks materjal (nt MATERIAL=S355).")

        ' Joonise muud tekstid (tiitelplokk, tabeli päis, ka paberiruum): kui neis on täpselt üks materjal, kehtib see materjalita detailidele.
        Dim missing = Parts.Where(Function(p) p.Material Is Nothing AndAlso Not mixed.Contains(p.Name)).ToList()
        If missing.Count > 0 Then
            Dim families As New List(Of PartMaterial.MaterialMatch)
            Dim conflict As Boolean
            ' Detaili enda infotekstid on juba üle vaadatud (oma materjal jääb), siin loetakse ainult ülejäänud tekstid.
            Dim labels As New HashSet(Of Entity)(Parts.Where(Function(p) p.Label IsNot Nothing).Select(Function(p) p.Label))
            For Each e In entities.Where(Function(x) {"TEXT", "MTEXT"}.Contains(x.Kind) AndAlso Not labels.Contains(x))
                Dim ambiguous As Boolean
                Dim found = PartMaterial.FromLabel(EntityText(e), ambiguous)
                If ambiguous Then conflict = True
                If found.HasValue AndAlso Not families.Any(Function(x) String.Equals(x.Family, found.Value.Family, StringComparison.OrdinalIgnoreCase)) Then families.Add(found.Value)
            Next
            If conflict OrElse families.Count > 1 Then
                Warnings.Add("Joonisel on mitu erinevat materjali" & If(families.Count > 1, " (" & String.Join(", ", families.Select(Function(x) x.Family)) & ")", "") & ": materjal jäi määramata. Märgi detaili infotekstis MATERIAL=… (nt MATERIAL=S355 või MATERIAL=Roostevaba).")
            ElseIf families.Count = 1 Then
                For Each p In missing
                    p.Material = families(0).Family : p.MaterialGrade = families(0).Grade : p.MaterialOrigin = PartMaterial.OriginDrawing
                Next
            End If
        End If

        If Parts.Any(Function(p) p.Material IsNot Nothing) Then
            Dim without = Parts.Where(Function(p) p.Material Is Nothing).Count()
            Warnings.Add("Materjal tuvastatud: " & PartMaterial.Summary(Parts) & ". Detailid salvestatakse materjali kaustadesse (<materjal>\<paksus>mm)" _
                         & If(without > 0, "; materjalita " & without.ToString(CultureInfo.InvariantCulture) & " detaili salvestatakse paksuse kausta otse sihtkausta alla.", "."))
        End If
    End Sub

    ' Detaili kaust sihtkausta all: materjali kaust (kui materjal on teada) ja selle all paksuse kaust; materjalita detail ainult paksuse kaust.
    Private Shared Function PartFolder(p As Part) As String
        Return If(p.Material Is Nothing, ThicknessFolder(p), System.IO.Path.Combine(p.Material, ThicknessFolder(p)))
    End Function
End Class
