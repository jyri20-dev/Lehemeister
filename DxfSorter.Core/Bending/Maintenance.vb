Imports System.Globalization
Imports System.IO
Imports System.Text

Namespace Bending

    ''' <summary>Üks hooldustöö ühel seadmel.</summary>
    Public NotInheritable Class MaintenanceTask
        Public Property Machine As String = ""
        Public Property Id As String = ""
        Public Property Interval As String = ""
        Public Property Work As String = ""
        Public Property Who As String = ""
        Public Property Reference As String = ""
    End Class

    ''' <summary>Üks tehtuks märkimine.</summary>
    Public NotInheritable Class MaintenanceRecord
        Public Property DoneAt As DateTime
        Public Property Machine As String = ""
        Public Property Id As String = ""
        Public Property Work As String = ""
        Public Property DoneBy As String = ""
        Public Property Note As String = ""
    End Class

    Public Enum MaintenanceState
        ' Selle perioodi töö on tehtud.
        Done
        ' Selles perioodis veel tegemata.
        Due
        ' Ka eelmine periood (või intervall) on vahele jäänud.
        Late
        ' Pole kunagi märgitud.
        NeverDone
        ' Intervall on määramata.
        NoInterval
    End Enum

    ''' <summary>Pinkide hooldusplaan (Rules/hooldusplaan.csv, kasutaja kaustas sama nimega fail asendab) ja tehtud tööd
    ''' (hooldus_tehtud.csv kasutaja kaustas; read ainult lisatakse, NasDataSync liidab need).</summary>
    Public Module MaintenancePlan
        Public Const PlanFileName As String = "hooldusplaan.csv"
        Public Const RecordsFileName As String = "hooldus_tehtud.csv"
        Public Const RecordsHeader As String = "aeg;seade;id;ulesanne;tegija;markus"
        Private Const TimeFormat As String = "yyyy-MM-dd HH:mm:ss"

        Public Function LoadTasks(folder As String, problems As List(Of String)) As List(Of MaintenanceTask)
            Dim text = ""
            Dim local = If(String.IsNullOrEmpty(folder), "", Path.Combine(folder, PlanFileName))
            If local <> "" AndAlso File.Exists(local) Then
                Try
                    text = File.ReadAllText(local, Encoding.UTF8)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    If problems IsNot Nothing Then problems.Add(local & ": " & ex.Message & " — kasutan programmi sisse ehitatud plaani")
                End Try
            End If
            If text = "" Then text = BendRules.EmbeddedText(PlanFileName)
            Return ParseTasks(text, problems)
        End Function

        Public Function ParseTasks(text As String, problems As List(Of String)) As List(Of MaintenanceTask)
            Dim tasks As New List(Of MaintenanceTask)
            Dim lines = If(text, "").Split({vbCrLf, vbLf}, StringSplitOptions.None)
            For i = 0 To lines.Length - 1
                Dim line = lines(i).Trim()
                If line = "" OrElse line.StartsWith("#") OrElse line.StartsWith("seade;", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim f = VerifiedBends.SplitCsv(line)
                While f.Count < 6 : f.Add("") : End While
                If f(0).Trim() = "" OrElse f(1).Trim() = "" OrElse f(3).Trim() = "" Then
                    If problems IsNot Nothing Then problems.Add("hooldusplaani rida " & (i + 1).ToString(CultureInfo.InvariantCulture) & ": puudub seade, id või ülesanne")
                    Continue For
                End If
                For Each machine In f(0).Split("|"c)
                    If machine.Trim() = "" Then Continue For
                    tasks.Add(New MaintenanceTask With {.Machine = machine.Trim(), .Id = f(1).Trim(), .Interval = f(2).Trim().ToLowerInvariant(),
                        .Work = f(3).Trim(), .Who = f(4).Trim(), .Reference = f(5).Trim()})
                Next
            Next
            Return tasks
        End Function

        Public Function LoadRecords(folder As String) As List(Of MaintenanceRecord)
            Dim records As New List(Of MaintenanceRecord)
            If String.IsNullOrEmpty(folder) Then Return records
            Dim file = Path.Combine(folder, RecordsFileName)
            If Not System.IO.File.Exists(file) Then Return records
            For Each line In System.IO.File.ReadAllLines(file, Encoding.UTF8)
                Dim f = VerifiedBends.SplitCsv(line)
                While f.Count < 6 : f.Add("") : End While
                Dim at As DateTime
                If Not DateTime.TryParseExact(f(0).Trim(), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, at) Then Continue For
                records.Add(New MaintenanceRecord With {.DoneAt = at, .Machine = f(1).Trim(), .Id = f(2).Trim(), .Work = f(3).Trim(), .DoneBy = f(4).Trim(), .Note = f(5).Trim()})
            Next
            Return records
        End Function

        Public Sub AddRecords(folder As String, records As IEnumerable(Of MaintenanceRecord))
            Directory.CreateDirectory(folder)
            Dim file = Path.Combine(folder, RecordsFileName)
            Dim text As New StringBuilder()
            If Not System.IO.File.Exists(file) Then
                text.AppendLine(RecordsHeader)
            Else
                Dim existing = System.IO.File.ReadAllText(file, Encoding.UTF8)
                If existing.Length > 0 AndAlso Not existing.EndsWith(vbLf) Then text.AppendLine()
            End If
            For Each r In records
                text.AppendLine(String.Join(";", {r.DoneAt.ToString(TimeFormat, CultureInfo.InvariantCulture), Cell(r.Machine), Cell(r.Id), Cell(r.Work), Cell(r.DoneBy), Cell(r.Note)}))
            Next
            If Not System.IO.File.Exists(file) Then
                System.IO.File.WriteAllText(file, text.ToString(), New UTF8Encoding(True))
            Else
                System.IO.File.AppendAllText(file, text.ToString(), New UTF8Encoding(False))
            End If
        End Sub

        Private Function Cell(value As String) As String
            Dim s = If(value, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
            If s.Contains(";"c) OrElse s.Contains(""""c) Then Return """" & s.Replace("""", """""") & """"
            Return s
        End Function

        Public Function LastDone(task As MaintenanceTask, records As IEnumerable(Of MaintenanceRecord)) As MaintenanceRecord
            Return records.Where(Function(r) r.Id = task.Id AndAlso String.Equals(r.Machine, task.Machine, StringComparison.OrdinalIgnoreCase)).
                OrderByDescending(Function(r) r.DoneAt).FirstOrDefault()
        End Function

        ' Kalendriperioodi algus (päev, nädal alates esmaspäevast, kuu, juuni või detsember); Nothing = jooksev intervall.
        Private Function PeriodStart(interval As String, today As Date) As Date?
            Select Case interval
                Case "päev" : Return today
                Case "nädal" : Return today.AddDays(-((CInt(today.DayOfWeek) + 6) Mod 7))
                Case "kuu" : Return New Date(today.Year, today.Month, 1)
                Case "juuni+detsember"
                    If today.Month = 12 Then Return New Date(today.Year, 12, 1)
                    If today.Month >= 6 Then Return New Date(today.Year, 6, 1)
                    Return New Date(today.Year - 1, 12, 1)
                Case Else : Return Nothing
            End Select
        End Function

        ' Jooksvad intervallid: loetakse viimasest tegemisest.
        Private Function NextDue(interval As String, last As Date) As Date?
            Select Case interval
                Case "6 kuud" : Return last.AddMonths(6)
                Case "aasta" : Return last.AddYears(1)
                Case "3 aastat" : Return last.AddYears(3)
                Case "6 aastat" : Return last.AddYears(6)
                Case Else : Return Nothing
            End Select
        End Function

        ' Eelmise kalendriperioodi algus: kui viimane tegemine on sellest vanem, on vähemalt üks periood vahele jäänud.
        Private Function PreviousStart(interval As String, start As Date) As Date
            Select Case interval
                Case "päev"
                    ' Nädalavahetust ei loeta vahele jäänud päevaks.
                    Dim previous = start.AddDays(-1)
                    While previous.DayOfWeek = DayOfWeek.Saturday OrElse previous.DayOfWeek = DayOfWeek.Sunday
                        previous = previous.AddDays(-1)
                    End While
                    Return previous
                Case "nädal" : Return start.AddDays(-7)
                Case "kuu" : Return start.AddMonths(-1)
                Case Else : Return start.AddMonths(-6)
            End Select
        End Function

        Public Function StateOf(task As MaintenanceTask, last As MaintenanceRecord, today As Date) As MaintenanceState
            Dim start = PeriodStart(task.Interval, today.Date)
            If start.HasValue Then
                If last Is Nothing Then Return MaintenanceState.NeverDone
                If last.DoneAt.Date >= start.Value Then Return MaintenanceState.Done
                Return If(last.DoneAt.Date >= PreviousStart(task.Interval, start.Value), MaintenanceState.Due, MaintenanceState.Late)
            End If
            Dim known = NextDue(task.Interval, today.Date)
            If Not known.HasValue Then Return MaintenanceState.NoInterval
            If last Is Nothing Then Return MaintenanceState.NeverDone
            Dim due = NextDue(task.Interval, last.DoneAt.Date).Value
            If today.Date < due Then Return MaintenanceState.Done
            Return If(today.Date <= due.AddDays(14), MaintenanceState.Due, MaintenanceState.Late)
        End Function

        Public Function StateText(state As MaintenanceState) As String
            Select Case state
                Case MaintenanceState.Done : Return "Tehtud"
                Case MaintenanceState.Due : Return "Teha"
                Case MaintenanceState.Late : Return "Hilinenud"
                Case MaintenanceState.NeverDone : Return "Pole märgitud"
                Case Else : Return "Intervall määramata"
            End Select
        End Function

        ''' <summary>Intervallide järjekord nimekirjas: lühem enne.</summary>
        Public Function IntervalOrder(interval As String) As Integer
            Dim order = {"päev", "nädal", "kuu", "juuni+detsember", "6 kuud", "aasta", "3 aastat", "6 aastat"}
            Dim at = Array.IndexOf(order, interval)
            Return If(at < 0, order.Length, at)
        End Function
    End Module
End Namespace
