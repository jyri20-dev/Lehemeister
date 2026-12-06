Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ' Kinnituste lahknevused: iga kinnitatud.csv rea mõõdetud mahaarvamine painde kohta võrreldakse tabeli väärtusega, mille programm
    ' sama seadistuse (materjal, t, tööriistad, pink) ja nurkadega ilma kinnitusteta arvutab (FlatResult.TableValues). Seadistused, kus
    ' vahe on üle piiri (vaikimisi 0,3 mm painde kohta), koondatakse ühele reale: kinnituste arv, vahemik, tabeli allikas.
    Public NotInheritable Class VerifiedDiscrepancies
        Private Sub New()
        End Sub

        Public Const DefaultLimit As Double = 0.3
        Public Const CsvHeader As String = "pink;materjal;paksus;v_ava;matriitsi_raadius;templi_raadius;matriits;tempel;kinnitusi;lahknevaid;moodetud;tabel;vahe;vahe_min;vahe_max;tabeli_allikas;kuupaevad"

        ' Üks kinnitatud.csv rida tabeli kõrval.
        Public Class Item
            Public Property Record As VerifiedRecord
            Public Property Measured As Double
            Public Property Table As Double = Double.NaN
            Public Property Source As String = ""
            Public Property Problem As String = ""
            Public ReadOnly Property Difference As Double
                Get
                    Return Measured - Table
                End Get
            End Property
        End Class

        ' Seadistus, kus vähemalt üks kinnitus erineb tabelist üle piiri.
        Public Class Group
            Public Property Machine As String = ""
            Public Property Material As String = ""
            Public Property Thickness As Double
            Public Property DieWidth As Double
            Public Property DieRadius As Double
            Public Property PunchRadius As Double
            Public Property DieName As String = ""
            Public Property PunchName As String = ""
            Public Property Items As New List(Of Item)
            Public Property Limit As Double = DefaultLimit

            Public ReadOnly Property Over As List(Of Item)
                Get
                    Return Items.Where(Function(i) Math.Abs(i.Difference) > Limit).ToList()
                End Get
            End Property

            Public ReadOnly Property MeanMeasured As Double
                Get
                    Return Items.Average(Function(i) i.Measured)
                End Get
            End Property

            Public ReadOnly Property MeanTable As Double
                Get
                    Return Items.Average(Function(i) i.Table)
                End Get
            End Property

            Public ReadOnly Property MeanDifference As Double
                Get
                    Return Items.Average(Function(i) i.Difference)
                End Get
            End Property

            Public ReadOnly Property Sources As String
                Get
                    Return String.Join(", ", Items.Select(Function(i) i.Source).Distinct())
                End Get
            End Property

            Public Function Describe() As String
                Return If(String.IsNullOrWhiteSpace(Machine), PressBrakeMachine.Xpert320Name, Machine) & " · " & Material & " " & Num(Thickness) & " mm V" & Num(DieWidth) &
                    " r" & Num(DieRadius) & " / tempel r" & Num(PunchRadius) & If(DieName <> "" OrElse PunchName <> "", " (" & DieName & " / " & PunchName & ")", "")
            End Function
        End Class

        Public Class Report
            Public Property Limit As Double = DefaultLimit
            ' Kõik seadistused (ka piiri sees), kinnitatud.csv järjekorras esimese rea järgi.
            Public Property Groups As New List(Of Group)
            ' Read, mida ei saanud arvutada (materjal puudub, vigane geomeetria).
            Public Property Skipped As New List(Of Item)

            Public ReadOnly Property Discrepant As List(Of Group)
                Get
                    Return Groups.Where(Function(g) g.Over.Count > 0).OrderByDescending(Function(g) g.Over.Max(Function(i) Math.Abs(i.Difference))).ToList()
                End Get
            End Property

            Public Function Lines() As List(Of String)
                Dim result As New List(Of String)
                For Each g In Discrepant
                    Dim diffs = g.Items.Select(Function(i) i.Difference).ToList()
                    result.Add(g.Describe() & ": " & g.Over.Count & "/" & g.Items.Count & " kinnitust erineb üle " & Num(Limit) & " mm painde kohta; mõõdetud " &
                        Num(g.MeanMeasured) & ", tabel " & Num(g.MeanTable) & " (" & g.Sources & "), vahe " & Signed(g.MeanDifference) &
                        If(g.Items.Count > 1, " (" & Signed(diffs.Min()) & "…" & Signed(diffs.Max()) & ")", "") & " mm")
                Next
                Return result
            End Function

            Public Sub WriteCsv(target As String)
                Using writer As New StreamWriter(target, False, New UTF8Encoding(True))
                    writer.WriteLine(CsvHeader)
                    For Each g In Discrepant
                        Dim diffs = g.Items.Select(Function(i) i.Difference).ToList()
                        writer.WriteLine(String.Join(";", If(String.IsNullOrWhiteSpace(g.Machine), PressBrakeMachine.Xpert320Name, g.Machine), g.Material, Inv(g.Thickness), Inv(g.DieWidth),
                            Inv(g.DieRadius), Inv(g.PunchRadius), g.DieName, g.PunchName, g.Items.Count.ToString(CultureInfo.InvariantCulture), g.Over.Count.ToString(CultureInfo.InvariantCulture),
                            Inv(g.MeanMeasured), Inv(g.MeanTable), Inv(g.MeanDifference), Inv(diffs.Min()), Inv(diffs.Max()), g.Sources,
                            String.Join(" ", g.Items.Select(Function(i) i.Record.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Distinct())))
                    Next
                End Using
            End Sub
        End Class

        Public Shared Function Build(verified As VerifiedBends, data As BystronicData, Optional limit As Double = DefaultLimit) As Report
            Dim report As New Report With {.Limit = limit}
            If verified Is Nothing OrElse data Is Nothing Then Return report
            Dim byKey As New Dictionary(Of String, Group)(StringComparer.OrdinalIgnoreCase)
            For Each record In verified.Records
                Dim item As New Item With {.Record = record}
                Try
                    item.Measured = record.Deduction()
                    Dim setup = SetupFor(record, data)
                    If setup Is Nothing Then
                        item.Problem = "materjal puudub: " & record.Material
                        report.Skipped.Add(item)
                        Continue For
                    End If
                    Dim angles = record.BendAngles()
                    Dim flanges = record.Segments.Select(Function(length, i) New BendFlange With {.Length = length, .BendAngle = If(i < angles.Length, angles(i), 0), .Up = True}).ToList()
                    Dim result = BendCalculator.Calculate(flanges, record.Mode, setup, Nothing, allowPartMatch:=False)
                    item.Table = result.TableValues.Average(Function(b) b.Deduction)
                    item.Source = String.Join("+", result.TableValues.Select(Function(b) BendCalculator.SourceText(b.Source)).Distinct())
                Catch ex As Exception
                    item.Problem = ex.Message
                    report.Skipped.Add(item)
                    Continue For
                End Try
                Dim key = String.Join("|", If(record.Machine, "").Trim(), record.Material.Trim(), Inv(record.Thickness), Inv(record.DieWidth), Inv(record.DieRadius),
                                      Inv(record.PunchRadius), If(record.DieName, "").Trim(), If(record.PunchName, "").Trim())
                Dim g As Group = Nothing
                If Not byKey.TryGetValue(key, g) Then
                    g = New Group With {.Machine = If(record.Machine, "").Trim(), .Material = record.Material.Trim(), .Thickness = record.Thickness, .DieWidth = record.DieWidth,
                        .DieRadius = record.DieRadius, .PunchRadius = record.PunchRadius, .DieName = If(record.DieName, "").Trim(), .PunchName = If(record.PunchName, "").Trim(), .Limit = limit}
                    byKey.Add(key, g)
                    report.Groups.Add(g)
                End If
                g.Items.Add(item)
            Next
            Return report
        End Function

        ' Seadistus kinnituse järgi: tööriist nime järgi andmetest, muidu kinnituse mõõtudega. Pink nagu kinnitusel (tühi = Xpert 320).
        Public Shared Function SetupFor(record As VerifiedRecord, data As BystronicData) As BendSetup
            Dim material = data.Material(record.Material)
            If material Is Nothing Then Return Nothing
            Dim die = data.Dies.FirstOrDefault(Function(d) record.DieName <> "" AndAlso String.Equals(If(d.Name, "").Trim(), record.DieName.Trim(), StringComparison.OrdinalIgnoreCase) AndAlso
                BystronicData.Same(d.OpeningWidth, record.DieWidth))
            If die Is Nothing Then die = New DieTool With {.Name = If(record.DieName = "", "V" & Num(record.DieWidth), record.DieName), .OpeningWidth = record.DieWidth, .OpeningRadius = record.DieRadius}
            Dim punch = data.Punches.FirstOrDefault(Function(p) record.PunchName <> "" AndAlso String.Equals(If(p.Name, "").Trim(), record.PunchName.Trim(), StringComparison.OrdinalIgnoreCase) AndAlso
                BystronicData.Same(p.Radius, record.PunchRadius))
            If punch Is Nothing Then punch = New PunchTool With {.Name = If(record.PunchName = "", "P r" & Num(record.PunchRadius), record.PunchName), .Radius = record.PunchRadius}
            Return New BendSetup With {.Material = material, .Thickness = record.Thickness, .Die = die, .Punch = punch, .Machine = If(record.Machine, "").Trim()}
        End Function

        Private Shared Function Num(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        Private Shared Function Signed(value As Double) As String
            Return If(value > 0, "+", "") & value.ToString("0.00", CultureInfo.CurrentCulture)
        End Function

        Private Shared Function Inv(value As Double) As String
            Return value.ToString("0.###", CultureInfo.InvariantCulture)
        End Function
    End Class

End Namespace
