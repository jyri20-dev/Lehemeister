Imports System.IO
Imports System.IO.Compression

''' <summary>
''' Kalkulaatori ZIP-paki lahtipakkimine (ilma aknatüüpideta, et seda saaks eraldi kontrollida). Pakk on kaust valmis\Calculaator
''' kokku pakituna: failid võivad olla ZIP-i juures või ühe ülemkausta sees (Windowsi "Saada → Tihendatud kaust" lisab kausta nime).
''' Uuendamisel ei kirjutata üle olemasolevaid ConfigData faile: seal on kasutaja masinad, materjalid ja seaded.
''' </summary>
Friend Module CalculatorPackage
    Public Const ExecutableName As String = "Calculaator.exe"
    Private Const KeepFolder As String = "ConfigData"

    ''' <summary>Pakib <paramref name="archivePath"/> kausta <paramref name="folder"/>; tagastab kirjutatud failide arvu.</summary>
    Public Function Install(archivePath As String, folder As String) As Integer
        Dim root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) & Path.DirectorySeparatorChar
        Dim written = 0
        Using archive = ZipFile.OpenRead(archivePath)
            Dim files = archive.Entries.Where(Function(entry) entry.Name <> "").ToList()
            Dim names = files.Select(Function(entry) entry.FullName.Replace("\"c, "/"c)).ToList()
            ' Ülemkaust: see osa teest, mille all Calculaator.exe on (tühi, kui fail on ZIP-i juures).
            Dim executable = names.Where(Function(name) name.Equals(ExecutableName, StringComparison.OrdinalIgnoreCase) OrElse
                                             name.EndsWith("/" & ExecutableName, StringComparison.OrdinalIgnoreCase)).
                OrderBy(Function(name) name.Length).FirstOrDefault()
            If executable Is Nothing Then Throw New InvalidDataException("Pakis ei ole faili Calculaator.exe.")
            Dim prefix = executable.Substring(0, executable.Length - ExecutableName.Length)
            Directory.CreateDirectory(root)
            For i = 0 To files.Count - 1
                If Not names(i).StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim relative = names(i).Substring(prefix.Length)
                If relative = "" Then Continue For
                Dim destination = Path.GetFullPath(Path.Combine(root, relative.Replace("/"c, Path.DirectorySeparatorChar)))
                ' ZIP-i kirje ei tohi sihtkaustast välja viia.
                If Not destination.StartsWith(root, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("Pakis on lubamatu tee: " & names(i))
                Dim keep = relative.StartsWith(KeepFolder & "/", StringComparison.OrdinalIgnoreCase)
                If keep AndAlso File.Exists(destination) Then Continue For
                Directory.CreateDirectory(Path.GetDirectoryName(destination))
                files(i).ExtractToFile(destination, True)
                written += 1
            Next
        End Using
        If Not File.Exists(Path.Combine(root, ExecutableName)) Then Throw New InvalidDataException("Calculaator.exe ei jõudnud sihtkausta.")
        Return written
    End Function
End Module
