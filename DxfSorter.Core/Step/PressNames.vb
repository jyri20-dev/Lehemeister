Imports System.IO
Imports System.Text

Namespace StepImport

    ''' <summary>
    ''' Pingi andmebaasi nimed (1.13.80, kasutaja 22.12.2026: pink ei leidnud materjali, "kui teeb pingi faili, siis saaks seda ka muuta,
    ''' kui puudub"). Pink võrdleb materjali ja tööriista nime täht-tähelt. Kasutaja parandatud nimi jääb meelde pingi ja meie nime järgi
    ''' faili pingi-nimed.csv (pink;liik;meie nimi;pingi nimi) ja pakutakse järgmisel korral ise.
    ''' </summary>
    Public Class PressNames
        Public Const MaterialKind As String = "materjal"
        Public Const UpperKind As String = "tempel"
        Public Const LowerKind As String = "matriits"

        Private ReadOnly entries As New Dictionary(Of String, (Machine As String, Kind As String, Ours As String, Press As String))(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly filePath As String

        Public Sub New(path As String)
            filePath = path
            If Not File.Exists(path) Then Return
            For Each row In File.ReadAllLines(path, Encoding.UTF8)
                Dim cells = row.Split(";"c)
                If row.StartsWith("#", StringComparison.Ordinal) OrElse cells.Length < 4 OrElse cells(3).Trim() = "" Then Continue For
                entries(KeyOf(cells(0), cells(1), cells(2))) = (cells(0), cells(1), cells(2), cells(3))
            Next
        End Sub

        Private Shared Function KeyOf(machine As String, kind As String, ours As String) As String
            Return machine.Trim() & ";" & kind.Trim() & ";" & If(ours, "").Trim()
        End Function

        ''' <summary>Meeles olev pingi nimi või Nothing.</summary>
        Public Function Find(machine As String, kind As String, ours As String) As String
            Dim found As (Machine As String, Kind As String, Ours As String, Press As String) = Nothing
            Return If(entries.TryGetValue(KeyOf(machine, kind, ours), found), found.Press, Nothing)
        End Function

        ''' <summary>Selle pingi jaoks meelde jäetud nimed (valikuloendi täiendus).</summary>
        Public Function Known(machine As String, kind As String) As List(Of String)
            Return entries.Values.Where(Function(e) String.Equals(e.Machine, machine, StringComparison.OrdinalIgnoreCase) AndAlso e.Kind = kind).Select(Function(e) e.Press).Distinct().ToList()
        End Function

        ''' <summary>Jätab nime meelde; kui pingi nimi on sama mis vaikimisi, unustatakse varasem parandus.</summary>
        Public Sub Remember(machine As String, kind As String, ours As String, press As String, standard As String)
            If press.IndexOfAny({";"c, ChrW(10), ChrW(13)}) >= 0 Then Throw New ArgumentException("Nimes ei tohi olla semikoolonit.")
            If String.Equals(press, standard, StringComparison.Ordinal) Then
                entries.Remove(KeyOf(machine, kind, ours))
            Else
                entries(KeyOf(machine, kind, ours)) = (machine, kind, If(ours, "").Trim(), press)
            End If
        End Sub

        Public Sub Save()
            Directory.CreateDirectory(Path.GetDirectoryName(filePath))
            Dim rows As New List(Of String) From {"# Pingi andmebaasi nimed: pink;liik;Lehemeistri nimi;pingi nimi (täht-tähelt nagu pingi loendis)"}
            rows.AddRange(entries.Values.OrderBy(Function(e) e.Machine).ThenBy(Function(e) e.Kind).ThenBy(Function(e) e.Ours).Select(Function(e) String.Join(";", e.Machine, e.Kind, e.Ours, e.Press)))
            File.WriteAllLines(filePath, rows, New UTF8Encoding(True))
        End Sub

        ''' <summary>Pingi programmides nähtud nimed koos meelde jäetutega.</summary>
        Public Function Choices(machine As String, kind As String) As List(Of String)
            Return BpxExport.KnownNames(machine, kind).Concat(Known(machine, kind)).Distinct(StringComparer.Ordinal).OrderBy(Function(n) n, StringComparer.OrdinalIgnoreCase).ToList()
        End Function
    End Class
End Namespace
