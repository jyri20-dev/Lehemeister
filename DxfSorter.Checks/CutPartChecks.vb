Imports System.Globalization
Imports System.IO

' E3a „Lõikedetail“ (kavand §11.2) ilma akendeta: DxfSorter.Checks --cutpart-checks <prep-fixtures> <väljundkaust>.
' Testjoonised on sünteetilised (netDxf siin või DrawingPrep.Regression --write-prep-fixtures); kliendijooniseid ei kasutata.
' Iga juhtum jookseb eraldi (Check), et ebaõnnestumisel näeks korraga kõiki vigaseid juhtumeid. Eksporditud failid jäävad väljundkausta,
' kus CI kontrollib neid ezdxf-iga (verify_sidecars.py).
' Klass (mitte Module), et abimeetodid Check/Require/Near ei satuks teiste kontrollmoodulite nimeruumi; kasutajad impordivad selle.
Friend NotInheritable Class CutPartChecks
    Private Shared ReadOnly failures As New List(Of String)

    Private Sub New()
    End Sub

    Public Shared Sub Run(fixtures As String, output As String)
        failures.Clear()
        If Directory.Exists(output) AndAlso Directory.EnumerateFileSystemEntries(output).Any() Then Throw New IOException("Väljundkaust peab olema uus või tühi: " & output)
        Directory.CreateDirectory(output)
        Dim temp = Path.Combine(Path.GetTempPath(), "DxfSorter-cutpart-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(temp)
        Try
            PrepCutDataRegression.Run(fixtures)
            CutPartRowRegression.Run(fixtures)
            ExactContoursRegression.Run(fixtures, temp)
            CutPartExportRegression.Run(fixtures, output, temp)
            SidecarRegression.Run(fixtures, output, temp)
        Finally
            Try
                Directory.Delete(temp, True)
            Catch ex As IOException
            End Try
        End Try
        If failures.Count > 0 Then Throw New Exception("Lõikedetaili kontrollid ebaõnnestusid (" & failures.Count.ToString(CultureInfo.InvariantCulture) & "):" & Environment.NewLine & String.Join(Environment.NewLine, failures))
        Console.WriteLine("PASS: lõikedetail: Prep andmed ja vaate valik, rea olekud ja reeglid, tagasikaardistus, eksport ja andmefailid (lõikedetail ja eraldaja).")
    End Sub

    Friend Shared Sub Check(name As String, action As Action)
        Try
            action()
        Catch ex As Exception
            failures.Add(name & ": " & ex.Message)
        End Try
    End Sub

    Friend Shared Sub Require(condition As Boolean, message As String)
        If Not condition Then Throw New Exception(message)
    End Sub

    Friend Shared Function Near(a As Double, b As Double, Optional tolerance As Double = 0.000000001) As Boolean
        Return Math.Abs(a - b) <= tolerance
    End Function
End Class
