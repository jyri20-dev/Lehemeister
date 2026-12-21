Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

' 1.13.45: puhastaja kihireeglid (Bending/Rules/kihireeglid.csv). Eri CAD-programmide vormistuskihid (mõõdud, tekst, viirutus,
' varjatud ja kesktelg, raam ja nurgatempel) tuntakse ära kihi nime järgi. Puhastaja eemaldab need ja ütleb märkuses, mis kihid
' ja mis põhjusel; kasutaja saab kihi kihiloendis tagasi võtta. Kiht "0" ja painde keskjoon jäävad alati alles.
Public NotInheritable Class LayerRules
    Private Sub New()
    End Sub

    Public Const ResourceName As String = "BendRules.kihireeglid.csv"
    Private Shared ReadOnly Rules As New Lazy(Of List(Of (Pattern As Regex, Role As String, Program As String)))(AddressOf Load)

    ''' <summary>Kihi roll reeglifaili järgi ("mõõdud", "vormistus" …); Nothing, kui kiht on lõikegeomeetria või tundmatu.</summary>
    Public Shared Function RoleOf(layer As String) As String
        Dim name = If(layer, "").Trim()
        If name = "" OrElse name = "0" Then Return Nothing
        If name.IndexOf("bend", StringComparison.OrdinalIgnoreCase) >= 0 Then Return "paine"
        For Each rule In Rules.Value
            If rule.Pattern.IsMatch(name) Then Return rule.Role
        Next
        Return Nothing
    End Function

    ''' <summary>1.13.46: True, kui puhastaja eemaldab kihi reeglite järgi (roll ei ole "lõige" ega "paine").</summary>
    Public Shared Function Removes(layer As String) As Boolean
        Dim role = RoleOf(layer)
        Return role IsNot Nothing AndAlso role <> "lõige" AndAlso role <> "paine"
    End Function

    ''' <summary>1.13.46: CAD-programm kihinimede järgi (partiikontrolli aruandele): Inventor (… (ISO)/(ANSI)/(DIN)), AutoCAD Mechanical (AM_0…),
    ''' SolidWorks (FORMAT koos DIMENSIONS-iga). "" kui ei tunne ära. Ainult vihje, puhastus ei sõltu sellest.</summary>
    Public Shared Function ProgramHint(layers As IEnumerable(Of String)) As String
        Dim names = layers.Select(Function(l) If(l, "").Trim()).ToList()
        If names.Any(Function(n) Regex.IsMatch(n, "\((ISO|ANSI|DIN|JIS|GB|BSI)\)$", RegexOptions.IgnoreCase)) Then Return "Inventor"
        If names.Any(Function(n) Regex.IsMatch(n, "^AM_\d+$", RegexOptions.IgnoreCase)) Then Return "AutoCAD Mechanical"
        If names.Any(Function(n) n.Equals("FORMAT", StringComparison.OrdinalIgnoreCase)) AndAlso
            names.Any(Function(n) n.Equals("DIMENSIONS", StringComparison.OrdinalIgnoreCase)) Then Return "SolidWorks"
        Return ""
    End Function

    Private Shared Function Load() As List(Of (Pattern As Regex, Role As String, Program As String))
        Dim result As New List(Of (Pattern As Regex, Role As String, Program As String))
        Using stream = GetType(LayerRules).Assembly.GetManifestResourceStream(ResourceName)
            If stream Is Nothing Then Return result
            Using reader As New StreamReader(stream, Encoding.UTF8)
                Dim line = reader.ReadLine()
                While line IsNot Nothing
                    Dim value = line.Trim()
                    If value <> "" AndAlso Not value.StartsWith("#") AndAlso Not value.StartsWith("muster;", StringComparison.OrdinalIgnoreCase) Then
                        Dim fields = value.Split(";"c)
                        If fields.Length >= 2 AndAlso fields(0).Trim() <> "" Then
                            ' Nime ees võib olla number, lõpus standard sulgudes: "60 Måttsättning", "Hidden (ISO)".
                            Dim pattern As New Regex("^(?:\d+\s+)?(?:" & fields(0).Trim() & ")(?:\s*\([^)]*\))?$", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
                            result.Add((pattern, fields(1).Trim(), If(fields.Length > 2, fields(2).Trim(), "")))
                        End If
                    End If
                    line = reader.ReadLine()
                End While
            End Using
        End Using
        Return result
    End Function
End Class
