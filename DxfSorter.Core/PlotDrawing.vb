Imports System.Globalization
Imports System.IO
Imports System.Text
Imports netDxf
Imports netDxf.Entities

' 1.42.0 (kasutaja 25.12.2026: "võiks suuta eraldi erinevaid cad jooniseid ka lugeda Geo Jne."): plotteri fail (.plt, .hpgl) DXF-iks. TruTops CAD ja
' lõikeplotterite programmid salvestavad kontuure HPGL-ina. Ühik 1/40 mm (0,025 mm); pliiats (SP) saab oma kihi, et märgistust saaks
' lõikejoonest eristada. Loetakse PU, PD, PA, PR, AA, AR, CI, EA, ER; tekst ja muu, mis joonistab, loendatakse kokkuvõttes. Plotter teeb
' kõveratest lühikesed lõigud: neid siin kaarteks tagasi ei arvata.
Public NotInheritable Class PlotDrawing
    Private Sub New()
    End Sub

    Private Const UnitMm As Double = 0.025
    ' Käsud, mis kuju ei muuda (seaded, kiirus, leht, joone laad).
    Private Shared ReadOnly Quiet As New HashSet(Of String) From {"IN", "DF", "PS", "RO", "IP", "IW", "PG", "NR", "WU", "PW", "LT", "LA", "VS", "FS", "AS", "CO", "TR", "NP", "PC", "MC", "BP", "EC", "CT", "DT", "SI", "SR", "DI", "DR", "CS", "SS", "SA", "CA", "FT", "AC", "ES", "SL", "LO", "UL", "SM", "PP"}

    Public Shared Function IsPlot(path As String) As Boolean
        Dim extension = System.IO.Path.GetExtension(If(path, "")).ToLowerInvariant()
        Return extension = ".plt" OrElse extension = ".hpgl" OrElse extension = ".hpg"
    End Function

    Public Shared Function ToDocument(data As Byte(), ByRef summary As String) As DxfDocument
        Dim text = Encoding.Latin1.GetString(data)
        ' Printeri ümbris (PCL/PJL) enne ja pärast HPGL-i.
        text = RegularExpressions.Regex.Replace(text, "\x1B%-?\d+[A-Za-z]|\x1B[^A-Za-z@]*[A-Za-z@]|\x1B\.[A-Za-z@][^:]*:?|@PJL[^\n]*\n", " ")
        Dim document As New DxfDocument()
        document.DrawingVariables.InsUnits = netDxf.Units.DrawingUnits.Millimeters
        Dim layers As New Dictionary(Of Integer, netDxf.Tables.Layer)
        Dim counts As New SortedDictionary(Of String, Integer), leftOut As New SortedDictionary(Of String, Integer)
        Dim x = 0.0, y = 0.0, down = False, relative = False, pen = 1, scaled = False, commands = 0
        Dim count = Sub(list As SortedDictionary(Of String, Integer), name As String) list(name) = If(list.ContainsKey(name), list(name), 0) + 1
        Dim layerOf = Function() As netDxf.Tables.Layer
                          If pen <= 1 Then Return netDxf.Tables.Layer.Default
                          Dim found As netDxf.Tables.Layer = Nothing
                          If Not layers.TryGetValue(pen, found) Then
                              found = New netDxf.Tables.Layer("PLIIATS_" & pen.ToString(CultureInfo.InvariantCulture)) With {.Color = New AciColor(CShort((pen - 2) Mod 6 + 1))}
                              layers(pen) = found
                          End If
                          Return found
                      End Function
        Dim draw = Sub(nx As Double, ny As Double)
                       If down AndAlso (Math.Abs(nx - x) > 0.0001 OrElse Math.Abs(ny - y) > 0.0001) Then
                           document.Entities.Add(New Line(New Vector2(x * UnitMm, y * UnitMm), New Vector2(nx * UnitMm, ny * UnitMm)) With {.Layer = layerOf()})
                           count(counts, "sirge")
                       End If
                       x = nx : y = ny
                   End Sub
        Dim at = 0, textEnd = ChrW(3)
        While at < text.Length
            If Not Char.IsLetter(text(at)) Then
                at += 1
                Continue While
            End If
            If at + 1 >= text.Length OrElse Not Char.IsLetter(text(at + 1)) Then
                at += 1
                Continue While
            End If
            Dim name = text.Substring(at, 2).ToUpperInvariant()
            at += 2
            If name = "LB" Then
                ' Tekst kestab lõpumärgini (vaikimisi ETX, käsuga DT muu märk).
                Dim finish = text.IndexOf(textEnd, at)
                at = If(finish < 0, text.Length, finish + 1)
                count(leftOut, "tekst")
                Continue While
            End If
            If name = "DT" Then
                ' DT ilma märgita taastab ETX-i; märk on kohe käsu järel.
                textEnd = ChrW(3)
                If at < text.Length AndAlso text(at) <> ";"c Then
                    textEnd = text(at)
                    at += 1
                End If
                Dim finish = text.IndexOf(";"c, at)
                If finish >= 0 AndAlso finish - at <= 3 Then at = finish + 1
                Continue While
            End If
            If name = "PE" Then
                Dim finish = text.IndexOf(";"c, at)
                at = If(finish < 0, text.Length, finish + 1)
                count(leftOut, "PE")
                Continue While
            End If
            Dim stopAt = at
            While stopAt < text.Length AndAlso Not Char.IsLetter(text(stopAt)) AndAlso text(stopAt) <> ";"c
                stopAt += 1
            End While
            Dim n As New List(Of Double)
            For Each match As RegularExpressions.Match In RegularExpressions.Regex.Matches(text.Substring(at, stopAt - at), "[+-]?(?:\d+\.?\d*|\.\d+)")
                n.Add(Double.Parse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture))
            Next
            at = stopAt
            commands += 1
            Select Case name
                Case "PU", "PD", "PA", "PR"
                    If name = "PU" Then down = False
                    If name = "PD" Then down = True
                    If name = "PA" Then relative = False
                    If name = "PR" Then relative = True
                    For k = 0 To n.Count \ 2 - 1
                        If relative Then draw(x + n(2 * k), y + n(2 * k + 1)) Else draw(n(2 * k), n(2 * k + 1))
                    Next
                Case "SP" : pen = If(n.Count > 0, CInt(Math.Clamp(n(0), 0, 255)), 0)
                Case "SC" : If n.Count >= 4 Then scaled = True
                Case "CI"
                    If n.Count > 0 AndAlso n(0) <> 0 Then
                        document.Entities.Add(New Circle(New Vector2(x * UnitMm, y * UnitMm), Math.Abs(n(0)) * UnitMm) With {.Layer = layerOf()})
                        count(counts, "ring")
                    End If
                Case "AA", "AR"
                    If n.Count >= 3 Then
                        Dim cx = If(name = "AR", x, 0) + n(0), cy = If(name = "AR", y, 0) + n(1)
                        Dim radius = Math.Sqrt((x - cx) ^ 2 + (y - cy) ^ 2), start = Math.Atan2(y - cy, x - cx) * 180 / Math.PI, sweep = n(2)
                        Dim finish = (start + sweep) * Math.PI / 180
                        If down AndAlso radius > 0 AndAlso sweep <> 0 Then
                            If Math.Abs(sweep) >= 360 Then
                                document.Entities.Add(New Circle(New Vector2(cx * UnitMm, cy * UnitMm), radius * UnitMm) With {.Layer = layerOf()})
                                count(counts, "ring")
                            Else
                                document.Entities.Add(New Arc(New Vector2(cx * UnitMm, cy * UnitMm), radius * UnitMm, Turn(If(sweep > 0, start, start + sweep)), Turn(If(sweep > 0, start + sweep, start))) With {.Layer = layerOf()})
                                count(counts, "kaar")
                            End If
                        End If
                        x = cx + radius * Math.Cos(finish) : y = cy + radius * Math.Sin(finish)
                    End If
                Case "EA", "ER"
                    If n.Count >= 2 Then
                        Dim ox = x, oy = y, wasDown = down
                        Dim ex = If(name = "ER", x, 0) + n(0), ey = If(name = "ER", y, 0) + n(1)
                        down = True
                        draw(ex, oy) : draw(ex, ey) : draw(ox, ey) : draw(ox, oy)
                        down = wasDown
                    End If
                Case Else
                    If Not Quiet.Contains(name) Then count(leftOut, name)
            End Select
        End While
        If document.Entities.All.Count() = 0 Then Throw New InvalidDataException("Plotteri failis ei ole jooni (HPGL käske " & commands.ToString(CultureInfo.InvariantCulture) & ")." & If(leftOut.Count > 0, " Lugemata: " & String.Join(", ", leftOut.Keys) & ".", ""))
        Dim notes As New List(Of String) From {"HPGL teisendati DXF-iks (ühik 0,025 mm): " & String.Join(", ", counts.Select(Function(c) c.Key & " " & c.Value.ToString(CultureInfo.InvariantCulture)))}
        If scaled Then notes.Add("KONTROLLI mõõtu: failis on oma mõõtkava (SC), mida siin ei rakendata")
        If leftOut.Count > 0 Then notes.Add("lugemata elemendid: " & String.Join(", ", leftOut.Select(Function(s) s.Key & " × " & s.Value.ToString(CultureInfo.InvariantCulture))))
        summary = String.Join("; ", notes) & "."
        Return document
    End Function

    Private Shared Function Turn(angle As Double) As Double
        Dim value = angle Mod 360
        Return If(value < 0, value + 360, value)
    End Function
End Class
