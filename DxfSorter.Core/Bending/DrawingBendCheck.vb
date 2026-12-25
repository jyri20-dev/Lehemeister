Imports System.Globalization
Imports DxfSorter.StepImport

Namespace Bending

    ''' <summary>Üks paine pinnalaotuse joonisel: paindejoon (mm), nurk ja raadius joonise märkest.</summary>
    Public Class DrawingBendMark
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        ''' <summary>Nurk sirgest (89° = 89° painutus); NaN = märget ei leitud.</summary>
        Public Property Angle As Double = Double.NaN
        Public Property Up As Boolean
        Public Property Radius As Double = Double.NaN
        Public Property Length As Double
        ''' <summary>True: pikkus on lõigatud DXF-i kontuuriga, False: PDF-i joone pikkus.</summary>
        Public Property ClippedToContour As Boolean
        ''' <summary>1.40.0: painde ala laius lahtilaotusel, kui see ei tule K-tegurist (kinnine äärepaine); NaN = K-teguri järgi.</summary>
        Public Property Zone As Double = Double.NaN
        ''' <summary>1.40.0: K-tegur, millega see laotus tehti (joonisel tekst K=…, kirjutab Joonestus); NaN = teadmata, kehtib vaikimisi tegur.
        ''' Ilma selleta tuleksid tööriista järgi tehtud laotusest tagasi arvutatud välismõõdud valed.</summary>
        Public Property KFactor As Double = Double.NaN
    End Class

    ''' <summary>Pinnalaotuse joonise painete kontroll ilma simulatsioonita: iga paine mahaarvamine, pingi jõud ja tööriistapiirid
    ''' sama arvutusega mis STEP-i üldisel lahtilaotusel (<see cref="StepBending.ProbeBend"/> + <see cref="BendCalculator.CheckMachine"/>).</summary>
    Public NotInheritable Class DrawingBendCheck

        Private Sub New()
        End Sub

        Private Shared Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.CurrentCulture)
        End Function

        ''' <summary>Kui lähedal (joonise ühikutes) peab joonisel paindejoone ots kontuurile olema, et see loetaks seal lõppevaks.</summary>
        Public Const DrawnEndTolerance As Double = 0.5

        ''' <summary>Pikendab paindejoone üle kontuuri ja lõikab selle kontuuriga (väliskontuuri kõige kaugemad lõikepunktid).
        ''' ownStretch = True: ainult joone enda lõik kontuurist kontuurini (lähimad lõikepunktid joone otstele), nii jäävad
        ''' sälkudega tükeldatud paindejoone tükid eraldi. False, kui joon ei lõiku kontuuriga vähemalt kahes punktis (siis jääb PDF-i pikkus).</summary>
        Public Shared Function ClipToContour(mark As DrawingBendMark, contour As IEnumerable(Of DrawSegment), Optional ownStretch As Boolean = False) As Boolean
            Return ClipToContour(mark, contour, ownStretch, DrawnEndTolerance)
        End Function

        ''' <summary>Sama, aga kutsuja ütleb, kui lähedal peab joone ots kontuurile olema, et joon seal lõpeks (1.28.1). PDF-i paindejoon
        ''' viiakse DXF-i kontuurile vaate kastide järgi: mõõtkavas 1:20 joonisel on see sidumine umbes 0,7 mm täpsusega ja 0,5 mm
        ''' lubatud vahega pikendati sälgu servas lõppenud joon läbi naaberääre kontuuri kaugeima servani (painde pikkus tuli 107 mm
        ''' liiga suur). Väiksemat vahet kui <see cref="DrawnEndTolerance"/> ei kasutata.</summary>
        Public Shared Function ClipToContour(mark As DrawingBendMark, contour As IEnumerable(Of DrawSegment), ownStretch As Boolean, endTolerance As Double) As Boolean
            Dim dx = mark.X2 - mark.X1, dy = mark.Y2 - mark.Y1
            Dim len = Math.Sqrt(dx * dx + dy * dy)
            If len < 0.001 Then Return False
            dx /= len : dy /= len
            Dim hits As New List(Of Double)
            For Each segment In contour
                Dim points As New List(Of (X As Double, Y As Double))
                If segment.IsArc Then
                    Dim sweep = segment.A1 - segment.A0
                    If sweep <= 0 Then sweep += 2 * Math.PI
                    Dim n = Math.Max(8, CInt(Math.Ceiling(sweep / (Math.PI / 90))))
                    For k = 0 To n
                        points.Add((segment.CX + segment.R * Math.Cos(segment.A0 + sweep * k / n), segment.CY + segment.R * Math.Sin(segment.A0 + sweep * k / n)))
                    Next
                Else
                    points.Add((segment.X1, segment.Y1))
                    points.Add((segment.X2, segment.Y2))
                End If
                For k = 0 To points.Count - 2
                    Dim a = points(k), b = points(k + 1)
                    Dim sx = b.X - a.X, sy = b.Y - a.Y
                    Dim denom = dx * sy - dy * sx
                    If Math.Abs(denom) < 0.000000001 Then Continue For
                    Dim qx = a.X - mark.X1, qy = a.Y - mark.Y1
                    Dim t = (qx * sy - qy * sx) / denom
                    Dim u = (qx * dy - qy * dx) / denom
                    ' Sälgu nurk võib olla paindejoone otsas: väike lubatud vahe (0,05 ühikut) lõigu otstes.
                    Dim slack = If(ownStretch, 0.05 / Math.Max(Math.Sqrt(sx * sx + sy * sy), 0.000001), 0.000001)
                    If u >= -slack AndAlso u <= 1 + slack Then hits.Add(t)
                Next
            Next
            If hits.Count < 2 Then Return False
            Dim t0 = hits.Min(), t1 = hits.Max()
            If ownStretch Then
                Dim middle = len / 2
                Dim before = hits.Where(Function(t) t <= middle).ToList()
                Dim after = hits.Where(Function(t) t >= middle).ToList()
                If before.Count = 0 OrElse after.Count = 0 Then Return False
                t0 = before.OrderBy(Function(t) Math.Abs(t)).First()
                t1 = after.OrderBy(Function(t) Math.Abs(t - len)).First()
            Else
                ' Joonisel täpselt kontuuril lõppev paindejoon (pilu või sälgu serv, mille taga olev osa jääb painutamata) lõpeb seal:
                ' kõige kaugemasse lõikepunkti pikendatakse ainult seda otsa, mis on joonisel kontuurist lühem või pikem.
                Dim allowed = Math.Max(DrawnEndTolerance, endTolerance)
                Dim nearStart = hits.Where(Function(t) Math.Abs(t) <= allowed).ToList()
                Dim nearEnd = hits.Where(Function(t) Math.Abs(t - len) <= allowed).ToList()
                If nearStart.Count > 0 Then t0 = nearStart.OrderBy(Function(t) Math.Abs(t)).First()
                If nearEnd.Count > 0 Then t1 = nearEnd.OrderBy(Function(t) Math.Abs(t - len)).First()
            End If
            If t1 - t0 < 0.001 Then Return False
            Dim ox = mark.X1, oy = mark.Y1
            mark.X1 = ox + dx * t0 : mark.Y1 = oy + dy * t0
            mark.X2 = ox + dx * t1 : mark.Y2 = oy + dy * t1
            mark.Length = t1 - t0
            mark.ClippedToContour = True
            Return True
        End Function

        ''' <summary>Kontrollib iga painet valitud tööriistade ja pingiga. Märgeta paine jäetakse vahele ja märgitakse märkuses.</summary>
        Public Shared Function Check(marks As IEnumerable(Of DrawingBendMark), setup As BendSetup, Optional verified As VerifiedBends = Nothing,
                                     Optional blank As FlatBlank = Nothing) As StepShopResult
            If marks Is Nothing Then Throw New ArgumentNullException(NameOf(marks))
            If setup Is Nothing Then Throw New ArgumentNullException(NameOf(setup))
            Dim outcome As New StepShopResult
            Dim index = 0
            For Each mark In marks
                index += 1
                Dim label = "Paine " & index.ToString(CultureInfo.InvariantCulture)
                If Double.IsNaN(mark.Angle) OrElse mark.Angle <= 0 OrElse mark.Angle >= 180 Then
                    outcome.MachineCheckComplete = False
                    outcome.Notes.Add(label & ": joonisel ei ole nurgamärget, painet ei kontrollitud.")
                    Continue For
                End If
                Dim info As New StepBendInfo With {.Index = index, .Angle = mark.Angle, .Up = mark.Up,
                    .Radius = If(Double.IsNaN(mark.Radius), 0.0, mark.Radius), .Length = mark.Length, .WorkingSpan = mark.Length}
                outcome.Bends.Add(info)
                Dim calculated = StepBending.ProbeBend(setup, mark.Angle, verified)
                info.Deduction = calculated.Bends(0).Deduction
                info.Source = BendCalculator.SourceText(calculated.Bends(0).Source)
                Dim verdict = BendCalculator.CheckMachine(calculated, setup, info.Length, info.WorkingSpan)
                info.RequiredTons = verdict.RequiredTons
                If Not Double.IsNaN(verdict.RequiredTons) AndAlso (Double.IsNaN(outcome.MaxTons) OrElse verdict.RequiredTons > outcome.MaxTons) Then outcome.MaxTons = verdict.RequiredTons
                If Not verdict.CanBend Then outcome.CanBend = False
                If Not verdict.IsComplete Then outcome.MachineCheckComplete = False
                For Each problem In verdict.Problems
                    Dim line = label & ": " & problem
                    If Not outcome.Problems.Contains(line) Then outcome.Problems.Add(line)
                Next
                For Each note In verdict.Notes.Concat(calculated.Warnings)
                    If Not outcome.Notes.Contains(note) Then outcome.Notes.Add(note)
                Next
                If Not mark.ClippedToContour Then
                    outcome.Notes.Add(label & ": pikkus " & Fmt(mark.Length) & " mm on PDF-i paindejoone pikkus (DXF-i kontuuriga ei lõigatud).")
                End If
            Next
            Dim radii = marks.Where(Function(m) Not Double.IsNaN(m.Radius)).Select(Function(m) Math.Round(m.Radius, 2)).Distinct().ToList()
            If radii.Count > 1 Then
                outcome.Notes.Add("Joonisel on mitu raadiust (" & String.Join("; ", radii.Select(Function(r) "R" & Fmt(r))) &
                                  "): tööriistad on valitud ühe raadiuse järgi, kontrolli teised painded eraldi.")
            End If
            Dim edgeWarnings = FlatEdgeCheck.ForBlank(blank, marks, setup)
            If edgeWarnings.Count > 0 Then
                outcome.Notes.AddRange(edgeWarnings)
                outcome.MachineCheckComplete = False
            End If
            Return outcome
        End Function
    End Class
End Namespace
