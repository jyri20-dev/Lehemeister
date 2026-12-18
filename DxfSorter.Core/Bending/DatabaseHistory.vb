Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Painutuse andmebaasi (pingi tabelite Bending/Press/*.csv) muudatuste ajalugu, fail Bending/Press/andmebaasi_muudatused.csv
    ' (manustatud). Kasutaja soov 15.12.2026: Abi all peab olema näha, millal andmebaasi uuendati ning mis väärtus oli enne ja on nüüd.
    ' Windows: WorkspaceHelpForm → DatabaseHistoryForm; veeb: AndmebaasiMuudatused.razor (abitekstide "?" all ja Andmebaasi lehel).
    Public NotInheritable Class DatabaseHistory
        Private Sub New()
        End Sub

        Public Const Resource As String = "PressTable.andmebaasi_muudatused.csv"
        Public Const Added As String = "lisatud"
        Public Const Removed As String = "eemaldatud"

        Public Class Change
            Public Property [Date] As Date
            ' Programmi versioon, millega muudatus tuli; tühi, kui ei ole teada.
            Public Property Version As String = ""
            Public Property Machine As String = ""
            Public Property Material As String = ""
            Public Property Thickness As Double
            Public Property DieWidth As Double
            Public Property DieRadius As Double
            Public Property PunchRadius As Double
            Public Property Angle As Double = 90
            ' Mahaarvamine enne ja pärast muudatust; NaN = ei ole teada.
            Public Property Before As Double = Double.NaN
            Public Property After As Double = Double.NaN
            Public Property Kind As String = ""
            Public Property Basis As String = ""

            Public ReadOnly Property DateText As String
                Get
                    Return [Date].ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                End Get
            End Property

            ' Võti loetaval kujul: "S355MC t10 · V80 (r10) + tempel r10 · 90°".
            Public ReadOnly Property KeyText As String
                Get
                    Return Material & " t" & Number(Thickness) & " · V" & Number(DieWidth) & " (r" & Number(DieRadius) & ") + tempel r" & Number(PunchRadius) &
                        " · " & Number(Angle) & "°"
                End Get
            End Property

            Public ReadOnly Property BeforeText As String
                Get
                    Return If(Double.IsNaN(Before), "–", Number(Before))
                End Get
            End Property

            Public ReadOnly Property AfterText As String
                Get
                    Return If(Double.IsNaN(After), "–", Number(After))
                End Get
            End Property

            ' Kui palju mahaarvamine painde kohta muutus (nyyd − enne); NaN, kui üks pool ei ole teada.
            Public ReadOnly Property Difference As Double
                Get
                    Return After - Before
                End Get
            End Property

            Public ReadOnly Property DifferenceText As String
                Get
                    If Double.IsNaN(Difference) Then Return "–"
                    Return If(Difference > 0, "+", "") & Difference.ToString("0.00", CultureInfo.CurrentCulture)
                End Get
            End Property
        End Class

        Private Shared Function Number(value As Double) As String
            Return value.ToString("0.###", CultureInfo.CurrentCulture)
        End Function

        Private Shared cached As List(Of Change)

        ' Kõik muudatused, uuemad eespool.
        Public Shared Function Load() As List(Of Change)
            If cached Is Nothing Then
                Using stream = GetType(DatabaseHistory).Assembly.GetManifestResourceStream(Resource)
                    If stream Is Nothing Then
                        cached = New List(Of Change)
                    Else
                        Using reader As New StreamReader(stream, Encoding.UTF8)
                            cached = Parse(reader.ReadToEnd())
                        End Using
                    End If
                End Using
            End If
            Return cached.ToList()
        End Function

        Public Shared Function Parse(text As String) As List(Of Change)
            Dim rows As New List(Of Change)
            For Each raw In If(text, "").Split({ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim line = raw.Trim().TrimStart(ChrW(&HFEFF))
                If line = "" OrElse line.StartsWith("#") OrElse line.StartsWith("kuupaev;", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim f = line.Split(";"c)
                If f.Length < 12 Then Continue For
                Dim day As Date
                If Not Date.TryParseExact(f(0).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, day) Then Continue For
                Dim item As New Change With {.Date = day, .Version = f(1).Trim(), .Machine = f(2).Trim(), .Material = f(3).Trim(),
                    .Thickness = Value(f(4)), .DieWidth = Value(f(5)), .DieRadius = Value(f(6)), .PunchRadius = Value(f(7)), .Angle = Value(f(8)),
                    .Before = Value(f(9)), .After = Value(f(10)), .Kind = f(11).Trim(), .Basis = If(f.Length > 12, String.Join(";", f.Skip(12)).Trim(), "")}
                If Double.IsNaN(item.Angle) Then item.Angle = 90
                rows.Add(item)
            Next
            Return rows.OrderByDescending(Function(r) r.Date).ToList()
        End Function

        Private Shared Function Value(text As String) As Double
            Dim number As Double
            If Double.TryParse(text.Trim().Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, number) Then Return number
            Return Double.NaN
        End Function

        ' Üks rida Abi aknasse: "Viimati muudetud 18.12.2026 (versioon 1.13.14): 2 rida. Kokku 19 muudatust alates 08.12.2026."
        Public Shared Function Summary() As String
            Dim all = Load()
            If all.Count = 0 Then Return "Muudatuste ajalugu ei ole."
            Dim latest = all(0)
            Dim sameDay = all.Where(Function(r) r.Date = latest.Date AndAlso r.Version = latest.Version).Count()
            Return "Viimati muudetud " & latest.DateText & If(latest.Version = "", "", " (versioon " & latest.Version & ")") & ": " &
                sameDay.ToString(CultureInfo.InvariantCulture) & " rida. Kokku " & all.Count.ToString(CultureInfo.InvariantCulture) &
                " muudatust alates " & all(all.Count - 1).DateText & "."
        End Function
    End Class
End Namespace
