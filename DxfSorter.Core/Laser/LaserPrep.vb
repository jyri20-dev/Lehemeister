Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports DxfSorter.StepImport

Namespace Laser

    Public Enum LaserStatus
        ' Mõõtkava kinnitatud, detail sobib laserisse.
        Ok = 0
        ' Fail tehtud, aga midagi on eeldatud või ei klapi: vaata enne lõikamist üle.
        Check = 1
        ' Ei ole laseriplaat (toru, profiil, 3D) või detaili ei leitud: faili ei tehta.
        Rejected = 2
    End Enum

    ''' <summary>Lahtilaotuse paindejoon algjoonise ühikutes (kontuurini lõigatud) ja selle märge (UP 90° R9).</summary>
    Public Class LaserBend
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property Up As Boolean
        Public Property Angle As Double
        Public Property Radius As Double
        Public Property Text As String = ""
    End Class

    ''' <summary>Üks lõigatav detail joonisel (1:1 mm pärast mõõtkava rakendamist).</summary>
    Public Class LaserPart
        Public Property Name As String = ""
        Public Property Sheet As String = ""
        Public Property Status As LaserStatus
        ' Joonise ühikust millimeetriteks (1:3 joonisel 3).
        Public Property Factor As Double = 1
        Public Property ScaleText As String = "1:1"
        Public Property ScaleSource As String = ""
        Public Property AgreeingDimensions As Integer
        Public Property Thickness As Double?
        Public Property ThicknessSource As String = ""
        Public Property Material As String = ""
        Public Property Quantity As Integer?
        ' Sama kontuur mitu korda joonisel (nesti puhul kogus).
        Public Property Copies As Integer = 1
        Public Property Width As Double
        Public Property Height As Double
        Public Property HoleCount As Integer
        Public Property OutputPath As String = ""
        Public ReadOnly Property Notes As New List(Of String)
        ' Detaili asukoht algjoonisel (joonise ühikutes).
        Public ReadOnly Property SourceBounds As (MinX As Double, MinY As Double, MaxX As Double, MaxY As Double)
            Get
                Return (Outline.MinX, Outline.MinY, Outline.MaxX, Outline.MaxY)
            End Get
        End Property
        Friend Property Outline As LaserLoop
        Friend Property Holes As New List(Of LaserLoop)
        ' Lahtilaotus (joonisel paindemärked UP/DOWN … R … ja nende paindejooned): Painutus loeb sama vaate.
        Public Property IsFlatPattern As Boolean
        Public ReadOnly Property SourceBends As New List(Of LaserBend)

        ''' <summary>Väliskontuuri kõverad algjoonise ühikutes (järjestatud ahel).</summary>
        Public ReadOnly Property OutlineCurves As IReadOnlyList(Of LaserCurve)
            Get
                Return Outline.Curves
            End Get
        End Property

        ''' <summary>Avad algjoonise ühikutes: iga ava kõverate ahel (ring = üks Circle-kõver).</summary>
        Public ReadOnly Property HoleCurves As IReadOnlyList(Of IReadOnlyList(Of LaserCurve))
            Get
                Return Holes.Select(Function(h) CType(h.Curves, IReadOnlyList(Of LaserCurve))).ToList()
            End Get
        End Property

        ''' <summary>Väliskontuur ja avad punktidena algjoonise ühikutes (eelvaade).</summary>
        Public Function SourceContours() As List(Of List(Of (X As Double, Y As Double)))
            Dim result As New List(Of List(Of (X As Double, Y As Double))) From {Outline.Points.ToList()}
            result.AddRange(Holes.Select(Function(h) h.Points.ToList()))
            Return result
        End Function

        Friend Sub Raise(status As LaserStatus, note As String)
            If status > Me.Status Then Me.Status = status
            If Not String.IsNullOrEmpty(note) AndAlso Not Notes.Contains(note) Then Notes.Add(note)
        End Sub

        ''' <summary>Lõikekontuur millimeetrites (FlatPattern), nullpunkt detaili ümbrise vasakus alumises nurgas.</summary>
        Public Function ToPattern() As FlatPattern
            Dim pattern As New FlatPattern With {.Thickness = If(Thickness, 0)}
            pattern.Contours.Add(ToFlatLoop(Outline))
            For Each hole In Holes
                pattern.Holes.Add(ToFlatLoop(hole))
            Next
            pattern.MinX = Outline.MinX * Factor : pattern.MinY = Outline.MinY * Factor
            pattern.MaxX = Outline.MaxX * Factor : pattern.MaxY = Outline.MaxY * Factor
            Return pattern
        End Function

        Private Function ToFlatLoop(source As LaserLoop) As FlatLoop
            Dim result As New FlatLoop
            If source.IsCircle Then
                Dim c = source.Curves(0)
                result.Vertices.Add(New FlatVertex((c.CX - c.Radius) * Factor, c.CY * Factor, 1))
                result.Vertices.Add(New FlatVertex((c.CX + c.Radius) * Factor, c.CY * Factor, 1))
                Return result
            End If
            For Each curve In source.Curves
                Dim bulge = If(curve.Kind = LaserCurveKind.Arc, Math.Tan(curve.Sweep() / 4), 0)
                result.Vertices.Add(New FlatVertex(curve.X1 * Factor, curve.Y1 * Factor, bulge))
            Next
            Return result
        End Function
    End Class

    ''' <summary>Ühe sisendjoonise tulemus.</summary>
    Public Class LaserDrawing
        Public Property SourcePath As String = ""
        Public Property Status As LaserStatus
        Public Property DuplicateOf As String = ""
        Public ReadOnly Property Parts As New List(Of LaserPart)
        Public ReadOnly Property Notes As New List(Of String)
        ' Kõrvale jäetud kontuurid põhjuse kaupa (raam, külgvaade, isomeetria, mõõtmeteta …).
        Public ReadOnly Property Ignored As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

        ' Kõrvale jäetud kontuuride asukohad (joonise ühikutes) eelvaate jaoks.
        Public ReadOnly Property IgnoredAreas As New List(Of (Reason As String, MinX As Double, MinY As Double, MaxX As Double, MaxY As Double))
        ' Leht, millest detailid võeti (eelvaade).
        Public Property Sheet As LaserSheet

        Friend Sub Ignore(reason As String, Optional item As LaserLoop = Nothing)
            Ignored(reason) = If(Ignored.ContainsKey(reason), Ignored(reason), 0) + 1
            If item IsNot Nothing Then IgnoredAreas.Add((reason, item.MinX, item.MinY, item.MaxX, item.MaxY))
        End Sub

        Friend Sub Raise(status As LaserStatus, note As String)
            If status > Me.Status Then Me.Status = status
            If Not String.IsNullOrEmpty(note) AndAlso Not Notes.Contains(note) Then Notes.Add(note)
        End Sub
    End Class

    ''' <summary>Tükitabeli plaadirida: positsioon, kogus, paksus, mõõdud (A x B või Ø) ja materjal.</summary>
    Public Class LaserTableEntry
        Public Property Position As String = ""
        Public Property Quantity As Integer?
        Public Property Thickness As Double
        Public Property A As Double
        Public Property B As Double
        Public Property Diameter As Double?
        Public Property Material As String = ""
        Public Property Row As String = ""

        Public ReadOnly Property SizeText As String
            Get
                If Diameter.HasValue Then Return "Ø" & Diameter.Value.ToString("0.##", CultureInfo.InvariantCulture)
                Return A.ToString("0.##", CultureInfo.InvariantCulture) & "x" & B.ToString("0.##", CultureInfo.InvariantCulture)
            End Get
        End Property

        ''' <summary>Kas detaili mõõdud (mm) klapivad tabeli mõõtudega (tabelis ümardatud; lahtilaotus kuni 1,5 mm / 1 %).</summary>
        Public Function Fits(width As Double, height As Double) As Boolean
            Dim near = Function(x As Double, y As Double) Math.Abs(x - y) <= Math.Max(1.5, y * 0.01)
            If Diameter.HasValue Then Return near(width, Diameter.Value) AndAlso near(height, Diameter.Value)
            Return (near(width, A) AndAlso near(height, B)) OrElse (near(width, B) AndAlso near(height, A))
        End Function
    End Class

    ''' <summary>Partii ettevalmistus laserile: loeb 1…N joonist, leiab lõigatavad detailid, kontrollib mõõtkava mõõtude järgi,
    ''' kirjutab iga detaili eraldi 1:1 mm DXF-ina (kontrollitud kausta juurde, kahtlased alamkausta "Kontrolli") ja aruande.</summary>
    Public Module LaserPrep
        Public Const CheckFolder As String = "Kontrolli"
        Public Const ReportName As String = "laseri-aruanne.csv"

        ' Tavalised mõõtkavad (joonise ühikust mm-ks): 1:1 … 1:100, suurendused 2:1 … 10:1, tollid, cm, m.
        Private ReadOnly StandardFactors As Double() = {1, 2, 2.5, 3, 4, 5, 6, 8, 10, 15, 20, 25, 30, 40, 50, 75, 100, 0.5, 0.4, 0.25, 0.2, 0.1, 25.4, 1000}

        Private ReadOnly ScaleLabel As New Regex("(?<![\d.,:])(\d+(?:[.,]\d+)?)\s*:\s*(\d+(?:[.,]\d+)?)(?![\d.,:])", RegexOptions.CultureInvariant)
        Private ReadOnly ScaleWord As New Regex("(?i)(m[õo]{1,2}tkava|mittakaava|scale|ma(ß|ss)stab|skala|skaala|^\s*\(?\s*m\s*\d|^[A-Z]{0,3}\s*\(\s*\d+(?:[.,]\d+)?\s*:\s*\d+(?:[.,]\d+)?\s*\)\s*$|^\s*\d+(?:[.,]\d+)?\s*:\s*\d+(?:[.,]\d+)?\s*$)", RegexOptions.CultureInvariant)
        Private ReadOnly ThicknessText As New Regex("(?i)(?:\b(?:s|t)\s*=\s*|\bPL\s*-?\s*|\b(?:paksus|thickness|aineenvahvuus|ainevahvuus|vahvuus|tjocklek|blechdicke|dicke|st[äa]rke)\s*[:=]?\s*)(\d+(?:[.,]\d+)?)", RegexOptions.CultureInvariant)
        Private ReadOnly PlateText As New Regex("(?i)(?<![\d.,])(\d+(?:[.,]\d+)?)\s*[x×*]\s*(\d+(?:[.,]\d+)?)(?:\s*[x×*]\s*(\d+(?:[.,]\d+)?))?", RegexOptions.CultureInvariant)
        Private ReadOnly MaterialText As New Regex("(?i)\b(S\d{3}(?:[A-Z]{1,3}\d?)?(?:\+[A-Z]+)?|DC0\d|DD1\d|DX5\dD(?:\+Z\d+)?|AISI\s?\d{3}L?|1\.4\d{3}|EN\s?AW[- ]?\d{4}(?:[- ]?H\d+)?|AW[- ]?\d{4}(?:[- ]?H\d+)?|HARDOX\s?\d{3}|STRENX\s?\d{3}|RAEX\s?\d{3}|R?ST\s?3[67]|ST\s?52|AlMg\d(?:Mn)?|COR-?TEN)\b", RegexOptions.CultureInvariant)
        Private ReadOnly QuantityText As New Regex("(?i)(?<![\w.,])(\d{1,5})\s*(?:tk|kpl|pcs|pc|stk|st)\b\.?", RegexOptions.CultureInvariant)
        Private ReadOnly PositionText As New Regex("(?i)\bpos(?:itsioon|ition)?\.?\s*[:=]?\s*([A-Za-z0-9][\w-]*)", RegexOptions.CultureInvariant)
        Private ReadOnly TubeText As New Regex("(?i)(\b(toru|torud|tube|tubes|pipe|putki|r[öo]r|rohr|RHS|SHS|CHS|KVR|HEA|HEB|HEM|IPE|UNP|UPE|INP|profiil|profile)\b|\bRR\s?\d|Ø\s?\d+(?:[.,]\d+)?\s?[x×]\s?\d)", RegexOptions.CultureInvariant)
        ' Sama märge mis Painutuse joonislehe lugejal (DrawingSheetBends): DOWN 90° R9, UP 89° R 12.
        Private ReadOnly BendMark As New Regex("(?<dir>DOWN|UP)(?<a>\d+(?:[.,]\d+)?)[°º˚]R(?<r>\d+(?:[.,]\d+)?)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Private ReadOnly AnnotationLayer As New Regex("(?i)(symbol|dimension|hidden|annotation|hatch|mõõt|text|tekst)", RegexOptions.CultureInvariant)
        Private ReadOnly BendLayer As New Regex("(?i)(bend|painde|taiv|bieg)", RegexOptions.CultureInvariant)
        Private ReadOnly BendNote As New Regex("(?im)^\s*(up|down|yl[öo]s|alas|upp|ner|üles|alla)\s*\d{1,3}(?:[.,]\d+)?\s*°?\s*(?:R\s*\d+(?:[.,]\d+)?)?\s*$", RegexOptions.CultureInvariant)
        Private ReadOnly HarmlessNotice As New Regex("(?i)(MULTILEADER|MLEADER|ARC_DIMENSION|LARGE_RADIAL_DIMENSION|ATTDEF|ATTRIB|XRecord|OLE2FRAME|DimensionAssociation|ACAD_TABLE|TABLESTYLE|TableEntity|DICTIONARY|PLOTSETTINGS|VISUALSTYLE|MATERIAL|SCALE|PROXY|DBCOLOR|SORTENTSTABLE|FIELD|GEODATA|IMAGEDEF|RASTERVARIABLES|WIPEOUT|MLINESTYLE|SPATIAL_FILTER|LAYER_INDEX|EVALUATION_GRAPH|ACDB|ACAD_)", RegexOptions.CultureInvariant)
        ' Tükitabeli plaadirida: PL-6 51x40, PL-8 3000x153, PL-5 Ø330 (Inventori PARTS LIST).
        Private ReadOnly TableSpec As New Regex("(?i)^\s*(?:PL|FL|BL|PLT)\s*-?\s*(?<t>\d+(?:[.,]\d+)?)\s*(?:[x×*]\s*)?(?:(?<a>\d+(?:[.,]\d+)?)\s*[x×*]\s*(?<b>\d+(?:[.,]\d+)?)|(?:[Ø⌀∅]|%%c)\s*(?<d>\d+(?:[.,]\d+)?))", RegexOptions.CultureInvariant)
        Private ReadOnly FlatText As New Regex("(?i)(lahtilaotus|pinnalaotus|flat\s*pattern|levitys|avattu|abwicklung|utbredning|developed)", RegexOptions.CultureInvariant)

        ''' <summary>Analüüsib joonise ilma midagi kirjutamata.</summary>
        Public Function Analyze(path As String) As LaserDrawing
            Dim drawing As New LaserDrawing With {.SourcePath = path}
            Dim notes As New List(Of String)
            Dim sheets As List(Of LaserSheet)
            Try
                sheets = LaserReader.Read(path, notes)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                                       TypeOf ex Is NotSupportedException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException OrElse
                                       TypeOf ex Is FormatException OrElse TypeOf ex Is NullReferenceException OrElse TypeOf ex Is IndexOutOfRangeException
                drawing.Raise(LaserStatus.Rejected, "Joonist ei saanud lugeda: " & ex.Message)
                Return drawing
            End Try
            ' Lugemisteated: märkustega objektid (viited, tabelid, OLE, seosed) ei ole lõikegeomeetria; muu teade → kontrolli.
            Dim serious = notes.Where(Function(n) Not HarmlessNotice.IsMatch(n)).Distinct().ToList()
            Dim meta = FileNameMetadata.Parse(path)
            ' Mudeliruum esimesena; paberiruumi paigutused ainult siis, kui mudeliruumist detaili ei leitud.
            For Each relaxed In {False, True}
                For Each sheet In sheets
                    Dim parts = AnalyzeSheet(sheet, drawing, meta, relaxed)
                    If parts.Count > 0 OrElse drawing.Sheet Is Nothing Then drawing.Sheet = sheet
                    If parts.Count > 0 Then
                        drawing.Parts.AddRange(parts)
                        Exit For
                    End If
                Next
                If drawing.Parts.Count > 0 Then Exit For
                ' Teine katse: mõõdud ei seondunud ühegi kontuuriga → mõõtmeteta kontuurid kontrollimiseks.
                drawing.Ignored.Clear()
                drawing.IgnoredAreas.Clear()
            Next
            If notes.Count > serious.Count Then drawing.Notes.Add("DWG: " & (notes.Count - serious.Count).ToString(CultureInfo.InvariantCulture) & " lugemisteadet märkuste/tabelite kohta (ei mõjuta lõikejooni).")
            If drawing.Parts.Count > 0 AndAlso drawing.Sheet IsNot Nothing Then NoteSkippedAndUnits(drawing, drawing.Sheet)
            For Each part In drawing.Parts
                If serious.Count > 0 Then part.Raise(LaserStatus.Check, "DWG lugemisel teade (geomeetria võib puududa): " & String.Join("; ", serious.Take(2)))
            Next
            If drawing.Parts.Count = 0 Then
                drawing.Raise(LaserStatus.Rejected, "Lõigatavat detaili ei leitud.")
            Else
                Dim index = 1
                Dim needIndex = drawing.Parts.Count > 1
                For Each part In drawing.Parts
                    Dim baseName = If(meta.Name <> "", meta.Name, IO.Path.GetFileNameWithoutExtension(path))
                    If part.Name <> "" AndAlso needIndex Then
                        part.Name = baseName & "_pos" & part.Name
                    ElseIf needIndex Then
                        part.Name = baseName & "_" & index.ToString(CultureInfo.InvariantCulture)
                    Else
                        part.Name = baseName
                    End If
                    index += 1
                    If part.Status > drawing.Status Then drawing.Status = part.Status
                Next
                ' Sama nimi kaks korda (nt sama pos-silt): järjenumber lõppu.
                For Each group In drawing.Parts.GroupBy(Function(p) p.Name, StringComparer.OrdinalIgnoreCase).Where(Function(g) g.Count() > 1)
                    Dim n = 1
                    For Each part In group
                        part.Name &= "_" & n.ToString(CultureInfo.InvariantCulture)
                        n += 1
                    Next
                Next
            End If
            Return drawing
        End Function

        ' 1.13.32: lugeja kõrvale jäetud objektid (LaserSheet.Skipped) ja joonise ühik ei jää enam vaikseks. Märkuse liigid (mõõt,
        ' abijoon, viide, viirutus, punkt, nooleots, peidetud kiht) on teadmiseks joonise märkustes; muu liik (MLINE, 3DSOLID, REGION,
        ' loetamatu splain, liiga sügav plokk …) võib olla lõikegeomeetria → iga detail Kontrolli. Ühik, mis ei ole mm ega määramata → Kontrolli.
        Private ReadOnly AnnotationKind As New Regex("(?i)^(mõõt|abijoon|sümbol|peidetud|LEADER|MULTILEADER|MLEADER|HATCH|SOLID|TRACE|TOLERANCE|POINT|VIEWPORT|ATTDEF|ATTRIB|IMAGE|WIPEOUT|OLE2?FRAME|ACAD_TABLE|TABLE|\w*UNDERLAY|TEXT|MTEXT|\w*DIMENSION|SEQEND|VERTEX)\b", RegexOptions.CultureInvariant)

        Private Sub NoteSkippedAndUnits(drawing As LaserDrawing, sheet As LaserSheet)
            Dim list = Function(items As IEnumerable(Of KeyValuePair(Of String, Integer))) String.Join(", ", items.OrderBy(Function(kv) kv.Key, StringComparer.Ordinal).Select(Function(kv) kv.Key & " " & kv.Value.ToString(CultureInfo.InvariantCulture)))
            Dim harmless = sheet.Skipped.Where(Function(kv) AnnotationKind.IsMatch(kv.Key)).ToList()
            Dim unknown = sheet.Skipped.Where(Function(kv) Not AnnotationKind.IsMatch(kv.Key)).ToList()
            If harmless.Count > 0 Then drawing.Notes.Add("Lõikesse ei läinud: " & list(harmless) & ".")
            Dim unit = UnitText(sheet.Units)
            For Each part In drawing.Parts
                If unknown.Count > 0 Then part.Raise(LaserStatus.Check, "KONTROLLI: lugeja jättis välja " & unknown.Sum(Function(kv) kv.Value).ToString(CultureInfo.InvariantCulture) & " objekti (" & list(unknown) & ") – võib olla lõikegeomeetria.")
                If unit <> "" Then part.Raise(LaserStatus.Check, "KONTROLLI: joonise ühik on " & unit & ", mitte mm – ühikut ei teisendata, kontrolli mõõtkava.")
            Next
        End Sub

        ' Joonise ühik (INSUNITS) eesti keeles; tühi, kui mm või määramata.
        Friend Function UnitText(units As String) As String
            Select Case If(units, "").Trim().ToUpperInvariant()
                Case "", "UNITLESS", "MILLIMETERS" : Return ""
                Case "INCHES" : Return "toll"
                Case "FEET" : Return "jalg"
                Case "CENTIMETERS" : Return "cm"
                Case "METERS" : Return "m"
                Case Else : Return units.Trim()
            End Select
        End Function

        Private Function Fmt(value As Double) As String
            Return value.ToString("0.##", CultureInfo.InvariantCulture)
        End Function

        Friend Function ScaleName(factor As Double) As String
            If factor >= 1 Then Return "1:" & Fmt(factor)
            Return Fmt(1 / factor) & ":1"
        End Function

        Private Function ParseNumber(text As String) As Double
            Return Double.Parse(text.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture)
        End Function

        ' Mõõtkava märgendid lehel: (x, y, tegur). "1:3" → 3, "2:1" → 0.5.
        Private Function ScaleLabels(sheet As LaserSheet) As List(Of (X As Double, Y As Double, Factor As Double, IsTitle As Boolean))
            Dim result As New List(Of (X As Double, Y As Double, Factor As Double, IsTitle As Boolean))
            For Each tx In sheet.Texts
                If Not ScaleWord.IsMatch(tx.Text) Then Continue For
                For Each m As Match In ScaleLabel.Matches(tx.Text)
                    Dim a = ParseNumber(m.Groups(1).Value), b = ParseNumber(m.Groups(2).Value)
                    If a <= 0 OrElse b <= 0 Then Continue For
                    If Math.Abs(a - 1) > 0.000001 AndAlso Math.Abs(b - 1) > 0.000001 Then Continue For
                    Dim isTitle = Regex.IsMatch(tx.Text, "(?i)(m[õo]{1,2}tkava|mittakaava|scale|ma(ß|ss)stab|skala|skaala)")
                    result.Add((tx.X, tx.Y, b / a, isTitle))
                Next
            Next
            Return result
        End Function

        ''' <summary>Mõõtude järgi tegur: iga mõõdu lubatud vahemik (näidatud arvu ümardus / mõõdetud pikkus) ja tavaline mõõtkava, millega
        ''' klapib kõige rohkem mõõte. Klappimatud mõõdud tagastatakse eraldi (katkestatud vaade, vale mõõt).</summary>
        Friend Function FactorFromDimensions(dimensions As IEnumerable(Of LaserDimension)) As (Factor As Double?, Agree As List(Of LaserDimension), Disagree As List(Of LaserDimension))
            Dim usable = dimensions.Where(Function(d) d.Shown.HasValue AndAlso d.Measured > 0.000001 AndAlso d.Shown.Value > 0).ToList()
            Dim empty = (CType(Nothing, Double?), New List(Of LaserDimension), New List(Of LaserDimension))
            If usable.Count = 0 Then Return empty
            Dim ranges = usable.Select(Function(d) (Dimension:=d, Range:=AllowedRange(d))).ToList()
            Dim fits = Function(range As (Low As Double, High As Double), f As Double) f >= range.Low * 0.9995 AndAlso f <= range.High * 1.0005
            Dim bestFactor As Double? = Nothing, bestCount = 0, bestSpread = Double.MaxValue
            Dim candidates = StandardFactors.ToList()
            ' Ebatavaline tegur (nt vale ühik): täpsete mõõtude tegurid kandidaatideks.
            candidates.AddRange(ranges.Select(Function(r) (r.Range.Low + r.Range.High) / 2))
            For Each f In candidates
                Dim count = ranges.Where(Function(r) fits(r.Range, f)).Count()
                If count = 0 Then Continue For
                Dim spread = ranges.Where(Function(r) fits(r.Range, f)).Sum(Function(r) Math.Abs(Math.Log(f / ((r.Range.Low + r.Range.High) / 2))))
                Dim isStandard = StandardFactors.Contains(f)
                If Not isStandard AndAlso (count < 2 OrElse f < 0.01 OrElse f > 1000) Then Continue For
                ' Tavaline mõõtkava võidab sama arvu klappivate mõõtude korral.
                If count > bestCount OrElse (count = bestCount AndAlso isStandard AndAlso Not StandardFactors.Contains(bestFactor.Value)) OrElse
                   (count = bestCount AndAlso isStandard = StandardFactors.Contains(bestFactor.Value) AndAlso spread < bestSpread) Then
                    bestFactor = f : bestCount = count : bestSpread = spread
                End If
            Next
            If Not bestFactor.HasValue Then Return empty
            Dim agree = ranges.Where(Function(r) fits(r.Range, bestFactor.Value)).Select(Function(r) r.Dimension).ToList()
            Dim disagree = ranges.Where(Function(r) Not fits(r.Range, bestFactor.Value)).Select(Function(r) r.Dimension).ToList()
            Return (bestFactor, agree, disagree)
        End Function

        ' Näidatud arvu ümardus: "<>" = täpne; "275" ± 0,5; "274,9" ± 0,05.
        Private Function AllowedRange(d As LaserDimension) As (Low As Double, High As Double)
            Dim plain = LaserReader.PlainText(d.Text)
            Dim precision As Double
            If plain = "" OrElse plain.Contains("<>") Then
                precision = Math.Max(d.Shown.Value * 0.00001, 0.0005)
            Else
                Dim m = Regex.Match(Regex.Replace(plain, "\b\d+\s*[xX×]\s*", " "), "(?<![\d.,])\d+(?:[.,](\d+))?")
                Dim decimals = If(m.Success AndAlso m.Groups(1).Success, m.Groups(1).Value.Length, 0)
                precision = 0.5 * Math.Pow(10, -decimals) + 0.0005
            End If
            Return (Math.Max(0, d.Shown.Value - precision) / d.Measured, (d.Shown.Value + precision) / d.Measured)
        End Function

        ' Painutatud profiil: õhuke ja piklik, ilma avadeta, vähemalt üks samakeskne kaarepaar (siseraadius r ja välisraadius r + paksus).
        Friend Function IsBendProfile(item As LaserLoop, holeCount As Integer, tolerance As Double) As Boolean
            If holeCount > 0 OrElse item.IsCircle Then Return False
            Dim width = item.MeanWidth
            If width <= 0 OrElse Math.Max(item.Width, item.Height) / width < 4 Then Return False
            Dim arcs = item.Curves.Where(Function(c) c.Kind = LaserCurveKind.Arc).ToList()
            For i = 0 To arcs.Count - 1
                For j = i + 1 To arcs.Count - 1
                    Dim a = arcs(i), b = arcs(j)
                    If Math.Abs(a.CX - b.CX) <= tolerance * 5 AndAlso Math.Abs(a.CY - b.CY) <= tolerance * 5 AndAlso
                       Math.Abs(Math.Abs(a.Radius - b.Radius) - width) <= Math.Max(width * 0.15, tolerance * 5) Then Return True
                Next
            Next
            Return False
        End Function

        ' Detail on plaadil, mille üldmõõdud on kinnitatud (või samas formaadis plaadil – nest-lehel mitu ühesugust plaati).
        ' Kas polügoon lõikub iseendaga (mittenaaberlõigud ristuvad).
        Friend Function SelfIntersects(item As LaserLoop) As Boolean
            Dim pts = item.Points
            Dim n = pts.Count
            If n < 4 OrElse n > 4000 OrElse item.IsCircle Then Return False
            Dim cross = Function(ax As Double, ay As Double, bx As Double, by As Double, cx As Double, cy As Double) (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)
            For i = 0 To n - 1
                Dim a = pts(i), b = pts((i + 1) Mod n)
                Dim minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X), minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y)
                For j = i + 2 To n - 1
                    If i = 0 AndAlso j = n - 1 Then Continue For
                    Dim c = pts(j), d = pts((j + 1) Mod n)
                    If Math.Max(c.X, d.X) < minX OrElse Math.Min(c.X, d.X) > maxX OrElse Math.Max(c.Y, d.Y) < minY OrElse Math.Min(c.Y, d.Y) > maxY Then Continue For
                    Dim d1 = cross(a.X, a.Y, b.X, b.Y, c.X, c.Y), d2 = cross(a.X, a.Y, b.X, b.Y, d.X, d.Y)
                    Dim d3 = cross(c.X, c.Y, d.X, d.Y, a.X, a.Y), d4 = cross(c.X, c.Y, d.X, d.Y, b.X, b.Y)
                    If ((d1 > 0 AndAlso d2 < 0) OrElse (d1 < 0 AndAlso d2 > 0)) AndAlso ((d3 > 0 AndAlso d4 < 0) OrElse (d3 < 0 AndAlso d4 > 0)) Then Return True
                Next
            Next
            Return False
        End Function

        ''' <summary>Tükitabeli rida (tekstid samal real), kus mõõdud A x B klapivad detaili ümbrisega (tabelis ümardatud: kuni 1,5 mm / 0,2 %).</summary>
        Friend Function TableRow(texts As List(Of LaserText), width As Double, height As Double) As String
            Dim near = Function(a As Double, b As Double) Math.Abs(a - b) <= Math.Max(1.5, b * 0.002)
            For Each label In texts
                For Each m As Match In PlateText.Matches(label.Text)
                    Dim a = ParseNumber(m.Groups(1).Value), b = ParseNumber(m.Groups(2).Value)
                    If a < 5 OrElse b < 5 Then Continue For
                    If Not ((near(a, width) AndAlso near(b, height)) OrElse (near(a, height) AndAlso near(b, width))) Then Continue For
                    Dim reach = Math.Max(label.Height * 0.6, 0.5)
                    Dim cells = texts.Where(Function(t) Math.Abs(t.Y - label.Y) <= reach AndAlso Math.Abs(t.X - label.X) <= label.Height * 60).OrderBy(Function(t) t.X).Select(Function(t) t.Text.Trim()).Where(Function(t) t <> "")
                    Return String.Join(" | ", cells)
                Next
            Next
            Return Nothing
        End Function

        ''' <summary>Tükitabel: read, kus üks lahter on plaat (PL-6 51x40, PL-5 Ø330); vasakul täisarvud = positsioon ja kogus, materjal samalt realt.</summary>
        Friend Function PartsTable(texts As List(Of LaserText)) As List(Of LaserTableEntry)
            Dim result As New List(Of LaserTableEntry)
            For Each label In texts
                Dim m = TableSpec.Match(LaserReader.PlainText(label.Text))
                If Not m.Success Then Continue For
                Dim reach = Math.Max(label.Height * 0.6, 0.5)
                Dim cells = texts.Where(Function(t) Math.Abs(t.Y - label.Y) <= reach AndAlso Math.Abs(t.X - label.X) <= label.Height * 60 AndAlso LaserReader.PlainText(t.Text).Trim() <> "").OrderBy(Function(t) t.X).ToList()
                Dim numbers = cells.Where(Function(t) t.X < label.X - label.Height * 0.5 AndAlso Regex.IsMatch(LaserReader.PlainText(t.Text).Trim(), "^\d{1,4}$")).Select(Function(t) LaserReader.PlainText(t.Text).Trim()).ToList()
                If numbers.Count = 0 Then Continue For
                Dim entry As New LaserTableEntry With {.Position = numbers(0), .Thickness = ParseNumber(m.Groups("t").Value),
                    .Row = String.Join(" | ", cells.Select(Function(t) LaserReader.PlainText(t.Text).Trim()))}
                If numbers.Count > 1 Then entry.Quantity = Integer.Parse(numbers(1), CultureInfo.InvariantCulture)
                If m.Groups("d").Success Then
                    entry.Diameter = ParseNumber(m.Groups("d").Value)
                Else
                    entry.A = ParseNumber(m.Groups("a").Value) : entry.B = ParseNumber(m.Groups("b").Value)
                End If
                Dim material = MaterialText.Match(entry.Row)
                If material.Success Then entry.Material = material.Value.ToUpperInvariant()
                If entry.Thickness <= 0 OrElse entry.Thickness > 100 OrElse result.Any(Function(r) r.Position = entry.Position) Then Continue For
                result.Add(entry)
            Next
            Return result
        End Function

        ''' <summary>Kriipsudena antud paindejoon üheks: samal sirgel (kuni 0,05 + tolerants) ja vahe kuni 15 ühikut.</summary>
        Private Function MergeCollinear(lines As List(Of LaserCurve), tolerance As Double) As List(Of LaserCurve)
            Dim left = lines.Where(Function(l) l.Length() > 0.000001).ToList()
            Dim merged As New List(Of LaserCurve)
            Dim slack = Math.Max(0.05, tolerance * 5)
            While left.Count > 0
                Dim seed = left(0)
                left.RemoveAt(0)
                Dim length = seed.Length()
                Dim ux = (seed.X2 - seed.X1) / length, uy = (seed.Y2 - seed.Y1) / length
                Dim t0 = 0.0, t1 = length
                Dim grew = True
                While grew
                    grew = False
                    For i = left.Count - 1 To 0 Step -1
                        Dim other = left(i)
                        Dim a = (other.X1 - seed.X1) * ux + (other.Y1 - seed.Y1) * uy, b = (other.X2 - seed.X1) * ux + (other.Y2 - seed.Y1) * uy
                        Dim offA = Math.Abs((other.X1 - seed.X1) * -uy + (other.Y1 - seed.Y1) * ux), offB = Math.Abs((other.X2 - seed.X1) * -uy + (other.Y2 - seed.Y1) * ux)
                        If offA > slack OrElse offB > slack Then Continue For
                        Dim lo = Math.Min(a, b), hi = Math.Max(a, b)
                        If lo > t1 + 15 OrElse hi < t0 - 15 Then Continue For
                        t0 = Math.Min(t0, lo) : t1 = Math.Max(t1, hi)
                        left.RemoveAt(i)
                        grew = True
                    Next
                End While
                merged.Add(New LaserCurve With {.Kind = LaserCurveKind.Line, .X1 = seed.X1 + ux * t0, .Y1 = seed.Y1 + uy * t0, .X2 = seed.X1 + ux * t1, .Y2 = seed.Y1 + uy * t1, .Layer = seed.Layer})
            End While
            Return merged
        End Function

        ''' <summary>Sirge lõigatud kontuuriga: esimene ja viimane lõikepunkt polügooni servadega (Nothing, kui alla kahe).</summary>
        Private Function ClipToOutline(line As LaserCurve, item As LaserLoop) As (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)?
            Dim length = line.Length()
            If length <= 0 Then Return Nothing
            Dim ux = (line.X2 - line.X1) / length, uy = (line.Y2 - line.Y1) / length
            Dim hits As New List(Of Double)
            Dim pts = item.Points
            For i = 0 To pts.Count - 1
                Dim a = pts(i), b = pts((i + 1) Mod pts.Count)
                Dim ex = b.X - a.X, ey = b.Y - a.Y
                Dim denominator = ux * ey - uy * ex
                If Math.Abs(denominator) < 0.000000001 Then Continue For
                Dim t = ((a.X - line.X1) * ey - (a.Y - line.Y1) * ex) / denominator
                Dim s = ((a.X - line.X1) * uy - (a.Y - line.Y1) * ux) / denominator
                If s >= -0.000001 AndAlso s <= 1.000001 Then hits.Add(t)
            Next
            If hits.Count < 2 Then Return Nothing
            Dim lo = hits.Min(), hi = hits.Max()
            Return (line.X1 + ux * lo, line.Y1 + uy * lo, line.X1 + ux * hi, line.Y1 + uy * hi)
        End Function

        ''' <summary>Kontuuri paindejooned: iga märke (detaili ümbrises) kõrval lähim paralleelne joon, mis läheb üle detaili.</summary>
        Private Function BendsOf(item As LaserLoop, marks As List(Of (Text As LaserText, Match As Match)), lines As List(Of LaserCurve), leaders As List(Of List(Of (X As Double, Y As Double)))) As List(Of LaserBend)
            Dim result As New List(Of LaserBend)
            Dim size = Math.Max(item.Width, item.Height)
            Dim pad = size * 0.05
            Dim used As New HashSet(Of LaserCurve)
            Dim inBox = Function(x As Double, y As Double) x >= item.MinX - pad AndAlso x <= item.MaxX + pad AndAlso y >= item.MinY - pad AndAlso y <= item.MaxY + pad
            For Each mark In marks
                Dim label = mark.Text
                If Not inBox(label.CenterX, label.CenterY) Then
                    ' Märge detailist eemal: viitejoon, mille üks ots on märke juures ja teine paindejoonel detaili sees.
                    Dim reach = label.Height * (3 + label.Text.Length * 0.4)
                    Dim tip As (X As Double, Y As Double)? = Nothing
                    For Each arrow In leaders
                        Dim first = arrow(0), last = arrow(arrow.Count - 1)
                        Dim dFirst = Math.Sqrt((first.X - label.CenterX) ^ 2 + (first.Y - label.CenterY) ^ 2), dLast = Math.Sqrt((last.X - label.CenterX) ^ 2 + (last.Y - label.CenterY) ^ 2)
                        Dim far = If(dFirst <= dLast, last, first)
                        If Math.Min(dFirst, dLast) <= reach AndAlso inBox(far.X, far.Y) Then tip = far : Exit For
                    Next
                    If Not tip.HasValue Then Continue For
                    Dim tipBest As LaserCurve = Nothing, tipClip As (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)? = Nothing, tipDistance = Double.MaxValue
                    Dim bendFirst = lines.Where(Function(l) BendLayer.IsMatch(If(l.Layer, ""))).ToList()
                    For Each pass In {bendFirst, lines}
                        If tipBest IsNot Nothing Then Exit For
                        For Each line In pass
                            If used.Contains(line) Then Continue For
                            Dim length = line.Length()
                            If length < size * 0.1 Then Continue For
                            Dim distance = Math.Abs((tip.Value.X - line.X1) * -(line.Y2 - line.Y1) / length + (tip.Value.Y - line.Y1) * (line.X2 - line.X1) / length)
                            If distance > Math.Max(label.Height * 1.5, size * 0.03) OrElse distance >= tipDistance Then Continue For
                            Dim clip = ClipToOutline(line, item)
                            If Not clip.HasValue Then Continue For
                            Dim c = clip.Value
                            If Math.Sqrt((c.X2 - c.X1) ^ 2 + (c.Y2 - c.Y1) ^ 2) < size * 0.2 Then Continue For
                            tipBest = line : tipClip = clip : tipDistance = distance
                        Next
                    Next
                    If tipBest Is Nothing Then Continue For
                    used.Add(tipBest)
                    Dim tm = mark.Match
                    Dim tv = tipClip.Value
                    result.Add(New LaserBend With {.X1 = tv.X1, .Y1 = tv.Y1, .X2 = tv.X2, .Y2 = tv.Y2, .Up = tm.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase),
                        .Angle = ParseNumber(tm.Groups("a").Value), .Radius = ParseNumber(tm.Groups("r").Value), .Text = label.Text.Trim()})
                    Continue For
                End If
                Dim ux = Math.Cos(label.Angle), uy = Math.Sin(label.Angle)
                Dim best As LaserCurve = Nothing, bestClip As (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double)? = Nothing, bestDistance = Double.MaxValue
                ' Paindejoonte kihil (Bend Centerline, BEND) olevad jooned enne teisi.
                Dim onBendLayer = lines.Where(Function(l) BendLayer.IsMatch(If(l.Layer, ""))).ToList()
                For Each pass In {onBendLayer, lines}
                If best IsNot Nothing Then Exit For
                For Each line In pass
                    If used.Contains(line) Then Continue For
                    Dim length = line.Length()
                    If length < size * 0.1 Then Continue For
                    If Math.Abs(((line.X2 - line.X1) * uy - (line.Y2 - line.Y1) * ux) / length) > 0.05 Then Continue For
                    Dim distance = Math.Abs((label.CenterX - line.X1) * -(line.Y2 - line.Y1) / length + (label.CenterY - line.Y1) * (line.X2 - line.X1) / length)
                    If distance > Math.Max(label.Height * 6, size * 0.08) OrElse distance >= bestDistance Then Continue For
                    Dim clip = ClipToOutline(line, item)
                    If Not clip.HasValue Then Continue For
                    Dim c = clip.Value
                    Dim clipped = Math.Sqrt((c.X2 - c.X1) ^ 2 + (c.Y2 - c.Y1) ^ 2)
                    If clipped < size * 0.2 Then Continue For
                    ' Märge on joone kõrval (mitte joone pikenduse taga).
                    Dim along = (label.CenterX - c.X1) * (c.X2 - c.X1) / clipped + (label.CenterY - c.Y1) * (c.Y2 - c.Y1) / clipped
                    If along < -clipped * 0.1 OrElse along > clipped * 1.1 Then Continue For
                    best = line : bestClip = clip : bestDistance = distance
                Next
                Next
                If best Is Nothing Then Continue For
                used.Add(best)
                Dim m = mark.Match
                Dim v = bestClip.Value
                result.Add(New LaserBend With {.X1 = v.X1, .Y1 = v.Y1, .X2 = v.X2, .Y2 = v.Y2, .Up = m.Groups("dir").Value.Equals("UP", StringComparison.OrdinalIgnoreCase),
                    .Angle = ParseNumber(m.Groups("a").Value), .Radius = ParseNumber(m.Groups("r").Value), .Text = label.Text.Trim()})
            Next
            Return result
        End Function

        ''' <summary>Joonise lahtilaotus (Painutuse jaoks): esimene leitud lahtilaotus koos paindejoontega või Nothing.</summary>
        Public Function FlatPatternOf(path As String) As LaserPart
            Dim drawing = Analyze(path)
            Return drawing.Parts.Where(Function(p) p.IsFlatPattern AndAlso p.SourceBends.Count > 0 AndAlso p.Status <> LaserStatus.Rejected).OrderByDescending(Function(p) p.SourceBends.Count).FirstOrDefault()
        End Function

        Private Function InsidePlate(item As LaserLoop, plates As HashSet(Of LaserLoop)) As Boolean
            Dim p = item.Parent
            While p IsNot Nothing
                Dim candidate = p
                If p.IsContainer AndAlso p.IsRectangle AndAlso plates.Any(Function(q) Math.Abs(q.Width - candidate.Width) <= q.Width * 0.005 AndAlso Math.Abs(q.Height - candidate.Height) <= q.Height * 0.005) Then Return True
                p = p.Parent
            End While
            Return False
        End Function

        Private Function IsIsometric(loopItem As LaserLoop) As Boolean
            Dim total = 0.0, slanted = 0.0
            Dim lines = loopItem.Curves.Concat(loopItem.InnerLines).Where(Function(c) c.Kind = LaserCurveKind.Line)
            For Each line In lines
                Dim length = line.Length()
                total += length
                Dim angle = Math.Atan2(line.Y2 - line.Y1, line.X2 - line.X1) * 180 / Math.PI
                angle = ((angle Mod 180) + 180) Mod 180
                If Math.Abs(angle - 30) < 1.5 OrElse Math.Abs(angle - 150) < 1.5 Then slanted += length
            Next
            Return total > 0 AndAlso slanted / total > 0.3
        End Function

        ' 1.13.32: kontuuri raskuskese (polügooni pindalakese; ring = keskpunkt).
        Private Function Centroid(loopItem As LaserLoop) As (X As Double, Y As Double)
            If loopItem.IsCircle Then Return (loopItem.Curves(0).CX, loopItem.Curves(0).CY)
            Dim pts = loopItem.Points
            Dim area = 0.0, sx = 0.0, sy = 0.0
            For i = 0 To pts.Count - 1
                Dim a = pts(i), b = pts((i + 1) Mod pts.Count)
                Dim cross = a.X * b.Y - b.X * a.Y
                area += cross : sx += (a.X + b.X) * cross : sy += (a.Y + b.Y) * cross
            Next
            If Math.Abs(area) < 0.000000000001 Then Return ((loopItem.MinX + loopItem.MaxX) / 2, (loopItem.MinY + loopItem.MaxY) / 2)
            Return (sx / (3 * area), sy / (3 * area))
        End Function

        ' 1.13.32: avade paigutus millimeetrites pööramisest ja peegeldusest sõltumatult: avade keskpunktide kaugused väliskontuuri
        ' raskuskeskmest ja (kuni 30 ava korral) avade omavahelised kaugused, kumbki sorteeritult.
        Private Function HoleLayout(loopItem As LaserLoop, factor As Double) As (Radial As List(Of Double), Pairs As List(Of Double))
            Dim centre = Centroid(loopItem)
            Dim holes = loopItem.Children.Where(Function(c) Not c.IsContainer).Select(Function(h) Centroid(h)).ToList()
            Dim radial = holes.Select(Function(p) Math.Sqrt((p.X - centre.X) ^ 2 + (p.Y - centre.Y) ^ 2) * factor).OrderBy(Function(v) v).ToList()
            Dim pairs As New List(Of Double)
            If holes.Count <= 30 Then
                For i = 0 To holes.Count - 1
                    For j = i + 1 To holes.Count - 1
                        pairs.Add(Math.Sqrt((holes(i).X - holes(j).X) ^ 2 + (holes(i).Y - holes(j).Y) ^ 2) * factor)
                    Next
                Next
                pairs.Sort()
            End If
            Return (radial, pairs)
        End Function

        ''' <summary>Kas kaks kontuuri on sama detail (korduv vaade / nesti koopia): pindala, ümbermõõt, avade arv ja ümbermõõt
        ''' (Signature) ning 1.13.32 ka avade asukohad (lubatud 0,25 mm või 0,1 % detaili suurusest). Varem loeti kaks eri detaili,
        ''' millel avad on eri kohas, korduvaks vaateks ja teine jäi lõikamata.</summary>
        Private Function SameShape(a As LaserLoop, factorA As Double, b As LaserLoop, factorB As Double) As Boolean
            If Signature(a, factorA) <> Signature(b, factorB) Then Return False
            Dim first = HoleLayout(a, factorA), second = HoleLayout(b, factorB)
            If first.Radial.Count <> second.Radial.Count OrElse first.Pairs.Count <> second.Pairs.Count Then Return False
            Dim slack = Math.Max(0.25, Math.Max(a.Width, a.Height) * factorA * 0.001)
            For i = 0 To first.Radial.Count - 1
                If Math.Abs(first.Radial(i) - second.Radial(i)) > slack Then Return False
            Next
            For i = 0 To first.Pairs.Count - 1
                If Math.Abs(first.Pairs(i) - second.Pairs(i)) > 2 * slack Then Return False
            Next
            Return True
        End Function

        Private Function Signature(loopItem As LaserLoop, factor As Double) As String
            Dim holes = loopItem.Children.Where(Function(c) Not c.IsContainer).ToList()
            Return Math.Round(loopItem.Area * factor * factor / 10).ToString(CultureInfo.InvariantCulture) & "|" &
                   Math.Round(loopItem.Perimeter * factor).ToString(CultureInfo.InvariantCulture) & "|" &
                   holes.Count.ToString(CultureInfo.InvariantCulture) & "|" &
                   Math.Round(holes.Sum(Function(h) h.Perimeter) * factor).ToString(CultureInfo.InvariantCulture)
        End Function

        ' relaxed: mõõtmeteta kontuurid jäävad alles (teine katse, kui esimene ei leidnud midagi); kõik detailid siis Kontrolli.
        Private Function AnalyzeSheet(sheet As LaserSheet, drawing As LaserDrawing, meta As FileNameMetadata, relaxed As Boolean) As List(Of LaserPart)
            Dim result As New List(Of LaserPart)
            If sheet.Curves.Count = 0 Then Return result
            Dim boxes = sheet.Curves.Select(Function(c) c.Bounds()).ToList()
            Dim minX = boxes.Min(Function(b) b.MinX), maxX = boxes.Max(Function(b) b.MaxX)
            Dim minY = boxes.Min(Function(b) b.MinY), maxY = boxes.Max(Function(b) b.MaxY)
            Dim diagonal = Math.Sqrt((maxX - minX) ^ 2 + (maxY - minY) ^ 2)
            Dim tolerance = Math.Max(0.001, Math.Min(0.05, diagonal * 0.00001))
            ' 1.13.32: loose = kõverad, mis ühtegi kontuuri ei läinud (rippuvad ahelad); detaili sees olevad annavad hoiatuse.
            Dim loose As New List(Of LaserCurve)
            Dim loops = LaserLoops.Build(sheet.Curves, tolerance, loose).Where(Function(l) l.Area > (tolerance * 20) ^ 2).ToList()
            ' Ebareaalselt suur kontuur (üle 30 m, kaugele jäänud prügi): ei ole detail ega raam.
            For Each item In loops.Where(Function(l) Math.Max(l.Width, l.Height) > 30000).ToList()
                drawing.Ignore("ebareaalne suurus", item)
                loops.Remove(item)
            Next
            If loops.Count = 0 Then Return result
            LaserLoops.Nest(loops)
            ' Tekstid väikseimasse ümbritsevasse kontuuri.
            Dim ascending = loops.OrderBy(Function(l) l.Area).ToList()
            For Each tx In sheet.Texts
                Dim owner = ascending.FirstOrDefault(Function(l) l.ContainsPoint(tx.X, tx.Y))
                If owner IsNot Nothing Then owner.DirectTexts += 1
            Next
            ' Mõõdud kontuuride külge. DIMENSION: mõõdu punkt kontuuri kõveral või kaare keskpunktis.
            ' Lahti võetud mõõt (joon + arv): mõõdujoone otsad kontuuri tunnuspunktide kohal.
            Dim attachTolerance = Math.Max(tolerance * 5, diagonal * 0.00002)
            Dim attached As New Dictionary(Of LaserLoop, List(Of LaserDimension))
            Dim attach = Sub(owner As LaserLoop, dimension As LaserDimension)
                             If Not attached.ContainsKey(owner) Then attached(owner) = New List(Of LaserDimension)
                             If Not attached(owner).Contains(dimension) Then attached(owner).Add(dimension)
                         End Sub
            Dim usableDims = sheet.Dimensions.Where(Function(d) d.Shown.HasValue AndAlso d.Measured > 0).ToList()
            For Each dimension In usableDims
                For Each owner In loops
                    For Each p In dimension.Points
                        If p.X < owner.MinX - attachTolerance OrElse p.X > owner.MaxX + attachTolerance OrElse p.Y < owner.MinY - attachTolerance OrElse p.Y > owner.MaxY + attachTolerance Then Continue For
                        If owner.DistanceTo(p.X, p.Y) <= attachTolerance Then
                            attach(owner, dimension)
                            Exit For
                        End If
                    Next
                Next
            Next
            Dim contourCurves As New HashSet(Of LaserCurve)
            For Each item In loops
                For Each curve In item.Curves
                    contourCurves.Add(If(curve.Source, curve))
                Next
                For Each curve In item.InnerLines
                    contourCurves.Add(If(curve.Source, curve))
                Next
            Next
            Dim textDims = LaserTextDimensions.Find(sheet, contourCurves)
            Dim dimsOf = Function(l As LaserLoop) If(attached.ContainsKey(l), attached(l), New List(Of LaserDimension))
            ' Raamid, tiitliplokid ja plaadid (nest): mitte detailid; nende sisu tõuseb taseme võrra. Mõõdetud kontuur ei ole kunagi raam.
            Dim plates As New HashSet(Of LaserLoop)
            For Each item In ascending
                Dim rectangular = item.IsRectangle
                Dim nonCircle = item.Children.Where(Function(c) Not c.IsCircle).Count()
                Dim withInner = item.Children.Where(Function(c) c.Children.Count > 0 OrElse c.DirectTexts > 0).Count()
                If dimsOf(item).Count > 0 Then
                    ' Nesti plaat: ristkülik, mille mõõdud on ainult üldmõõdud (6000 x 2000) ja sees mitu detaili.
                    Dim overall = dimsOf(item).All(Function(d) Math.Abs(d.Measured - item.Width) <= item.Width * 0.005 OrElse Math.Abs(d.Measured - item.Height) <= item.Height * 0.005)
                    If rectangular AndAlso overall AndAlso nonCircle >= 3 AndAlso withInner >= 2 Then
                        item.IsContainer = True
                        plates.Add(item)
                    End If
                    Continue For
                End If
                If item.Children.Any(Function(c) c.IsContainer) Then
                    item.IsContainer = True
                ElseIf rectangular AndAlso item.DirectTexts >= 3 Then
                    item.IsContainer = True
                ElseIf rectangular AndAlso nonCircle >= 2 AndAlso (withInner >= 1 OrElse item.DirectTexts >= 1) Then
                    item.IsContainer = True
                ElseIf rectangular AndAlso item.Children.Where(Function(c) dimsOf(c).Count > 0 AndAlso Not c.IsCircle).Count() >= 2 Then
                    ' 1.13.35: mõõdetud ringid ristküliku sees on plaadi avad (Ø-mõõdud), mitte raami sees olevad detailid.
                    item.IsContainer = True
                End If
            Next
            For Each item In loops.Where(Function(l) l.IsContainer)
                drawing.Ignore("raam/tiitlitabel/plaat", item)
            Next
            ' Lahti võetud mõõdud alles nüüd: raami "avad" on detailid, mitte tunnuspunktid.
            For Each dimension In textDims
                For Each owner In loops
                    If owner.IsContainer Then Continue For
                    If LaserTextDimensions.Measures(dimension, owner, owner.Children.Where(Function(c) Not c.IsContainer), attachTolerance) Then attach(owner, dimension)
                Next
            Next
            ' Lahti võetud mõõt loeb ainult siis, kui see mõõdab mõnda kontuuri (muidu karedusmärk, tiitliploki number …).
            Dim allDims = usableDims.Concat(textDims.Where(Function(d) attached.Values.Any(Function(list) list.Contains(d)))).ToList()
            Dim sheetHasDimensions = allDims.Count >= 2
            ' Materjali tase: mitte-raamist esivanemate arv. 0 = detail, 1 = ava, 2 = saar ava sees.
            Dim level = Function(l As LaserLoop) As Integer
                            Dim n = 0
                            Dim p = l.Parent
                            While p IsNot Nothing
                                If Not p.IsContainer Then n += 1
                                p = p.Parent
                            End While
                            Return n
                        End Function
            Dim holesOf = Function(l As LaserLoop) l.Children.Where(Function(c) Not c.IsContainer).ToList()
            Dim labels = ScaleLabels(sheet)
            Dim sheetFactor = FactorFromDimensions(allDims)
            Dim nestLike = Not sheetHasDimensions OrElse plates.Count > 0
            ' Plaadi üldmõõdud kinnitavad nesti mõõtkava.
            Dim plateFactor = FactorFromDimensions(plates.SelectMany(Function(p) dimsOf(p)))
            If plateFactor.Factor.HasValue AndAlso plateFactor.Disagree.Count = 0 Then sheetFactor = plateFactor
            Dim allTexts = String.Join(" | ", sheet.Texts.Select(Function(t) t.Text))
            Dim hasFlatLabel = FlatText.IsMatch(allTexts) OrElse sheet.Texts.Any(Function(t) BendNote.IsMatch(t.Text))
            ' Positsioonisildid (Pos.19-284 …): silt detaili all või kõrval hoiab detaili ka ilma mõõtudeta.
            Dim positionLabels = sheet.Texts.Where(Function(t) PositionText.IsMatch(t.Text)).ToList()
            Dim labelled = Function(l As LaserLoop) positionLabels.Any(Function(t) t.X >= l.MinX - l.Width * 0.2 AndAlso t.X <= l.MaxX + l.Width * 0.2 AndAlso
                                                                           t.Y >= l.MinY - Math.Max(l.Height * 0.5, t.Height * 4) AndAlso t.Y <= l.MaxY + l.Height * 0.2)
            ' Kandidaadid: detaili tasemel kontuurid (ka saared avade sees nestis).
            Dim candidates As New List(Of LaserLoop)
            For Each item In loops.Where(Function(l) Not l.IsContainer)
                Dim lv = level(item)
                If lv = 0 Then
                    candidates.Add(item)
                ElseIf lv Mod 2 = 0 Then
                    Dim hole = item.Parent
                    ' Süvisava/kaardava: ava sees samakeskne väiksem ring → lõigatakse väiksem (InnerCut).
                    If item.IsCircle AndAlso hole IsNot Nothing AndAlso hole.IsCircle AndAlso Math.Abs(item.Curves(0).CX - hole.Curves(0).CX) < attachTolerance AndAlso Math.Abs(item.Curves(0).CY - hole.Curves(0).CY) < attachTolerance Then
                        Continue For
                    End If
                    If nestLike AndAlso hole IsNot Nothing AndAlso item.Area >= hole.Area * 0.02 Then
                        candidates.Add(item)
                    Else
                        drawing.Ignore("kontuur ava sees", item)
                    End If
                End If
            Next
            Dim guessFactor = If(sheetFactor.Factor, 1.0)
            ' Lahtilaotus: kontuur, mille juures on paindemärked (UP/DOWN 90° R9) ja nende kõrval paindejooned üle detaili.
            ' Kui joonisel on lahtilaotus, on teised sildita kontuurid sama detaili vaated (külg-, pealt-, eestvaade) → kõrvale.
            Dim flatBends As New Dictionary(Of LaserLoop, List(Of LaserBend))
            Dim marks = sheet.Texts.Select(Function(t) (Text:=t, Match:=BendMark.Match(Regex.Replace(t.Text, "\s+", "")))).Where(Function(n) n.Match.Success).ToList()
            If marks.Count > 0 Then
                ' Paindejoone kandidaadid: abijooned (mitte sümbolite, mõõtude ega peidetud servade kihilt) ja kontuuri sisejooned.
                Dim bendPool = MergeCollinear(sheet.AuxLines.Where(Function(l) Not AnnotationLayer.IsMatch(l.Layer)).ToList(), tolerance)
                For Each item In candidates
                    Dim found = BendsOf(item, marks.Select(Function(m) (m.Text, m.Match)).ToList(), bendPool.Concat(item.InnerLines.Where(Function(c) c.Kind = LaserCurveKind.Line)).ToList(), sheet.Leaders)
                    If found.Count > 0 Then flatBends(item) = found
                Next
            End If
            ' Raam, milles kontuur on (mitu joonist ühel lehel: teise raami detailid jäävad alles).
            Dim frameOf = Function(l As LaserLoop) As LaserLoop
                              Dim p = l.Parent
                              While p IsNot Nothing AndAlso Not p.IsContainer
                                  p = p.Parent
                              End While
                              Return p
                          End Function
            ' Tükitabel (PARTS LIST): iga plaadirea (PL-6 51x40, PL-5 Ø330) mõõtudele vastav kontuur on detail (pos N), ka teises mõõtkavas
            ' (suurendatud) ja mõõtmeteta; sama raami teised kontuurid on vaated, detailvaated ja sõlmed → kõrvale.
            Dim tableOf As New Dictionary(Of LaserLoop, LaserTableEntry)
            Dim tableMissing As New List(Of LaserTableEntry)
            If Not nestLike Then
                Dim factorOf = Function(l As LaserLoop) If(FactorFromDimensions(dimsOf(l).Concat(holesOf(l).SelectMany(Function(h) dimsOf(h))).Distinct()).Factor, guessFactor)
                For Each entry In PartsTable(sheet.Texts)
                    Dim current = entry
                    Dim matches = candidates.Where(Function(c) Not tableOf.ContainsKey(c)).Select(Function(c) (Item:=c, Factor:=factorOf(c))).
                        Where(Function(c) current.Fits(c.Item.Width * c.Factor, c.Item.Height * c.Factor)).ToList()
                    If matches.Count = 0 Then
                        tableMissing.Add(entry)
                        Continue For
                    End If
                    Dim best = matches.OrderByDescending(Function(c) flatBends.ContainsKey(c.Item)).ThenByDescending(Function(c) dimsOf(c.Item).Count).
                        ThenByDescending(Function(c) holesOf(c.Item).Count).ThenByDescending(Function(c) c.Item.Area).First()
                    tableOf(best.Item) = entry
                Next
                If tableOf.Count > 0 Then
                    Dim tableFrames = tableOf.Keys.Select(Function(l) frameOf(l)).ToList()
                    For Each item In candidates.ToList()
                        If tableOf.ContainsKey(item) Then Continue For
                        Dim frame = frameOf(item)
                        If Not tableFrames.Any(Function(f) f Is frame) Then Continue For
                        drawing.Ignore(If(flatBends.ContainsKey(item), "lahtilaotus, tükitabelis pole", "vaade (tükitabelis pole)"), item)
                        candidates.Remove(item)
                    Next
                Else
                    tableMissing.Clear()
                End If
            End If
            If flatBends.Count > 0 AndAlso Not nestLike Then
                Dim flatFrames = flatBends.Keys.Select(Function(l) frameOf(l)).ToList()
                For Each item In candidates.ToList()
                    If flatBends.ContainsKey(item) OrElse labelled(item) OrElse tableOf.ContainsKey(item) Then Continue For
                    Dim frame = frameOf(item)
                    If Not flatFrames.Any(Function(f) f Is frame) Then Continue For
                    drawing.Ignore("vaade (joonisel on lahtilaotus)", item)
                    candidates.Remove(item)
                Next
            End If
            ' Painutatud detaili profiil: õhuke, ilma avadeta, samakeskse kaarepaariga (sise- ja välisraadius) – ka mõõtmeteta.
            Dim bent = False
            For Each item In candidates.ToList()
                If Not flatBends.ContainsKey(item) AndAlso Not tableOf.ContainsKey(item) AndAlso IsBendProfile(item, holesOf(item).Count, tolerance) Then
                    bent = True
                    drawing.Ignore("painutatud profiili vaade", item)
                    candidates.Remove(item)
                End If
            Next
            ' Külgvaated: õhuke piklik ristkülik ilma avadeta, mille pikk külg = mõne paksema vaate laius/kõrgus → paksus (ka mõõtmeteta).
            Dim sideThickness As New List(Of Double)
            For Each item In If(nestLike, New List(Of LaserLoop), candidates.ToList())
                Dim longSide = Math.Max(item.Width, item.Height)
                If tableOf.ContainsKey(item) OrElse Not item.IsRectangle OrElse holesOf(item).Count > 0 OrElse longSide / Math.Max(item.MeanWidth, 0.000001) < 4 Then Continue For
                Dim own = dimsOf(item)
                Dim factor = If(FactorFromDimensions(own).Factor, guessFactor)
                If item.MeanWidth * factor > 30 Then Continue For
                Dim current = item
                Dim fatter = candidates.Any(Function(o) o IsNot current AndAlso o.MeanWidth > current.MeanWidth * 1.5 AndAlso
                                                (Math.Abs(o.Width - longSide) <= Math.Max(tolerance * 5, longSide * 0.01) OrElse Math.Abs(o.Height - longSide) <= Math.Max(tolerance * 5, longSide * 0.01)))
                If fatter Then
                    sideThickness.Add(Math.Round(Math.Min(item.Width, item.Height) * factor, 2))
                    drawing.Ignore("külgvaade", item)
                    candidates.Remove(item)
                End If
            Next
            Dim kept As New List(Of (Item As LaserLoop, Factor As Double, Source As String, Agree As List(Of LaserDimension), Disagree As List(Of LaserDimension)))
            Dim undimensioned As New List(Of LaserLoop)
            For Each item In candidates
                Dim own = dimsOf(item).Concat(holesOf(item).SelectMany(Function(h) dimsOf(h))).Distinct().ToList()
                Dim estimate = FactorFromDimensions(own)
                Dim factor = If(estimate.Factor, guessFactor)
                Dim source = If(estimate.Factor.HasValue, "mõõdud", If(sheetFactor.Factor.HasValue, "lehe mõõdud", "eeldatud"))
                If Not estimate.Factor.HasValue AndAlso plateFactor.Factor.HasValue AndAlso plateFactor.Disagree.Count = 0 AndAlso InsidePlate(item, plates) Then source = "plaadi mõõdud"
                If IsIsometric(item) Then
                    drawing.Ignore("isomeetriline vaade", item)
                    Continue For
                End If
                ' Tabel või tekstiplokk (palju tekste sees, DIMENSION-mõõte pole).
                If item.DirectTexts >= 5 AndAlso Not own.Any(Function(d) d.Kind <> LaserTextDimensions.Kind) Then
                    drawing.Ignore("tabel/tekstiplokk", item)
                    Continue For
                End If
                If Not nestLike AndAlso Not relaxed AndAlso own.Count = 0 AndAlso Not labelled(item) AndAlso Not flatBends.ContainsKey(item) AndAlso Not tableOf.ContainsKey(item) Then
                    drawing.Ignore("mõõtmeteta kontuur", item)
                    If item.DirectTexts < 5 AndAlso Not (item.IsRectangle AndAlso Math.Max(item.Width, item.Height) / Math.Max(item.MeanWidth, 0.000001) >= 4) Then undimensioned.Add(item)
                    Continue For
                End If
                If Math.Max(item.Width, item.Height) * factor < 2 Then
                    drawing.Ignore("liiga väike", item)
                    Continue For
                End If
                ' Tiitliploki sümbol (projektsioonimärk, logo): väike kontuur tekstide keskel.
                Dim size = Math.Max(item.Width, item.Height)
                If Not nestLike AndAlso own.Count = 0 AndAlso Not tableOf.ContainsKey(item) AndAlso size < diagonal * 0.03 AndAlso sheet.Texts.Where(Function(t) Math.Abs(t.X - (item.MinX + item.MaxX) / 2) <= size * 3 AndAlso Math.Abs(t.Y - (item.MinY + item.MaxY) / 2) <= size * 3).Count() >= 3 Then
                    drawing.Ignore("tiitliploki sümbol", item)
                    Continue For
                End If
                kept.Add((item, factor, source, estimate.Agree, estimate.Disagree))
            Next
            ' Kattuvad/ristuvad kontuurid (sümbol ava peal, konstruktsioonijooned): detailid ei kattu kunagi → väiksem kõrvale, suurem kontrolli.
            Dim crossed As New HashSet(Of LaserLoop)
            Dim levelZero = loops.Where(Function(l) Not l.IsContainer AndAlso level(l) = 0).ToList()
            For Each entry In kept.ToList()
                Dim item = entry.Item
                Dim cx = (item.MinX + item.MaxX) / 2, cy = (item.MinY + item.MaxY) / 2
                If kept.Any(Function(o) o.Item IsNot item AndAlso o.Item.Area > item.Area AndAlso o.Item.ContainsPoint(cx, cy)) Then
                    kept.Remove(entry)
                    drawing.Ignore("kattuv kontuur", item)
                    Continue For
                End If
                For Each other In levelZero
                    If other Is item OrElse other.MaxX < item.MinX OrElse other.MinX > item.MaxX OrElse other.MaxY < item.MinY OrElse other.MinY > item.MaxY Then Continue For
                    ' Ainult selgelt sees/väljas olevad punktid (ühine lõikejoon nestis ei ole ristumine).
                    Dim margin = attachTolerance * 4
                    Dim clear = other.Points.Where(Function(p) item.DistanceTo(p.X, p.Y) > margin).ToList()
                    Dim inside = clear.Where(Function(p) item.ContainsPoint(p.X, p.Y)).Count()
                    If inside > 0 AndAlso inside < clear.Count Then crossed.Add(item)
                Next
            Next
            ' Külgvaated: õhuke piklik ristkülik, mille pikk külg = mõne teise vaate laius/kõrgus → paksus.
            Dim views As New List(Of (Item As LaserLoop, Factor As Double, Source As String, Agree As List(Of LaserDimension), Disagree As List(Of LaserDimension)))
            For Each entry In kept
                Dim item = entry.Item
                Dim longSide = Math.Max(item.Width, item.Height)
                Dim thin = item.MeanWidth * entry.Factor <= 30 AndAlso holesOf(item).Count = 0 AndAlso longSide / Math.Max(item.MeanWidth, 0.000001) >= 4
                If thin AndAlso item.IsRectangle AndAlso Not nestLike AndAlso Not tableOf.ContainsKey(item) Then
                    Dim fatterMatch = kept.Any(Function(o) o.Item IsNot item AndAlso o.Item.MeanWidth > item.MeanWidth * 1.5 AndAlso
                                                   (Math.Abs(o.Item.Width * o.Factor - longSide * entry.Factor) <= Math.Max(0.5, longSide * entry.Factor * 0.01) OrElse
                                                    Math.Abs(o.Item.Height * o.Factor - longSide * entry.Factor) <= Math.Max(0.5, longSide * entry.Factor * 0.01)))
                    If fatterMatch Then
                        sideThickness.Add(Math.Round(Math.Min(item.Width, item.Height) * entry.Factor, 2))
                        drawing.Ignore("külgvaade", item)
                        Continue For
                    End If
                End If
                views.Add(entry)
            Next
            ' Mitu vaadet samast detailist: vaated on projektsioonis joondatud (sama vasak/parem serv üksteise kohal või sama üla/alaserv kõrvuti).
            Dim aligned As New HashSet(Of LaserLoop)
            Dim largest = If(views.Count = 0, 0.0, views.Max(Function(v) Math.Max(v.Item.Width, v.Item.Height)))
            ' Võrdluseks ka mõõtmeteta suuremad vaated (nt painutatud detaili eestvaade).
            Dim others = undimensioned.Where(Function(c) Math.Max(c.Width, c.Height) >= largest * 0.2 AndAlso Not c.IsCircle AndAlso Not IsIsometric(c)).ToList()
            If Not nestLike Then
                Dim near = Function(a As Double, b As Double) Math.Abs(a - b) <= Math.Max(attachTolerance * 4, diagonal * 0.0002)
                For i = 0 To views.Count - 1
                    For j = i + 1 To views.Count - 1
                        Dim a = views(i).Item, b = views(j).Item
                        Dim stacked = a.MaxY <= b.MinY + attachTolerance OrElse b.MaxY <= a.MinY + attachTolerance
                        Dim sideBySide = a.MaxX <= b.MinX + attachTolerance OrElse b.MaxX <= a.MinX + attachTolerance
                        If (stacked AndAlso (near(a.MinX, b.MinX) OrElse near(a.MaxX, b.MaxX))) OrElse (sideBySide AndAlso (near(a.MinY, b.MinY) OrElse near(a.MaxY, b.MaxY))) Then
                            Dim sameSize = Math.Abs(a.Width - b.Width) <= a.Width * 0.01 AndAlso Math.Abs(a.Height - b.Height) <= a.Height * 0.01
                            If Not sameSize AndAlso Not SameShape(a, views(i).Factor, b, views(j).Factor) Then
                                aligned.Add(a)
                                aligned.Add(b)
                            End If
                        End If
                    Next
                    For Each b In others
                        Dim a = views(i).Item
                        Dim stacked = a.MaxY <= b.MinY + attachTolerance OrElse b.MaxY <= a.MinY + attachTolerance
                        Dim sideBySide = a.MaxX <= b.MinX + attachTolerance OrElse b.MaxX <= a.MinX + attachTolerance
                        ' Sama suurusega vaade on tagantvaade (lame detail), mitte 3D tõend.
                        Dim sameSize = Math.Abs(a.Width - b.Width) <= a.Width * 0.01 AndAlso Math.Abs(a.Height - b.Height) <= a.Height * 0.01
                        If Not sameSize AndAlso ((stacked AndAlso (near(a.MinX, b.MinX) OrElse near(a.MaxX, b.MaxX))) OrElse (sideBySide AndAlso (near(a.MinY, b.MinY) OrElse near(a.MaxY, b.MaxY)))) Then aligned.Add(a)
                    Next
                Next
            End If
            ' Põhimõõtkava: enamiku vaadete tegur. Teises mõõtkavas vaade on tõenäoliselt detailvaade.
            Dim mainFactor = If(views.Count = 0, 1.0, views.GroupBy(Function(v) v.Factor).OrderByDescending(Function(g) g.Sum(Function(v) v.Item.Area * v.Factor * v.Factor)).First().Key)
            ' Toru: rõngas (ring ringis) ja ristkülik, mille külg = rõnga välisläbimõõt.
            Dim tube = False
            For Each entry In views
                Dim item = entry.Item
                Dim inner = holesOf(item)
                If Not nestLike AndAlso item.IsCircle AndAlso inner.Count = 1 AndAlso inner(0).IsCircle Then
                    Dim d = item.Width * entry.Factor
                    If views.Any(Function(o) o.Item IsNot item AndAlso o.Item.IsRectangle AndAlso
                                     (Math.Abs(o.Item.Width * o.Factor - d) <= Math.Max(0.5, d * 0.01) OrElse Math.Abs(o.Item.Height * o.Factor - d) <= Math.Max(0.5, d * 0.01))) Then tube = True
                End If
            Next
            ' Topelt vaated (sama kontuur mitu korda): üks detail, koopiate arv.
            Dim unique As New List(Of (Entry As (Item As LaserLoop, Factor As Double, Source As String, Agree As List(Of LaserDimension), Disagree As List(Of LaserDimension)), Copies As Integer))
            For Each entry In views
                Dim current = entry
                Dim index = unique.FindIndex(Function(u) SameShape(u.Entry.Item, u.Entry.Factor, current.Item, current.Factor))
                If index >= 0 Then
                    unique(index) = (unique(index).Entry, unique(index).Copies + 1)
                    If Not nestLike Then drawing.Ignore("korduv vaade", entry.Item)
                Else
                    unique.Add((entry, 1))
                End If
            Next
            ' 1.13.32: lahtised jooned ilma mõõdujoonteta (lahti võetud mõõt, mis mõõdab mõnda kontuuri, ei ole lõikejoon).
            Dim dimensionLines = textDims.Where(Function(d) d.Points.Count = 2 AndAlso attached.Values.Any(Function(list) list.Contains(d))).ToList()
            Dim sameSpot = Function(x1 As Double, y1 As Double, x2 As Double, y2 As Double) Math.Abs(x1 - x2) <= tolerance AndAlso Math.Abs(y1 - y2) <= tolerance
            Dim looseCut = loose.Where(Function(c) Not (c.Kind = LaserCurveKind.Line AndAlso dimensionLines.Any(Function(d) sameSpot(c.X1, c.Y1, d.Points(0).X, d.Points(0).Y) AndAlso sameSpot(c.X2, c.Y2, d.Points(1).X, d.Points(1).Y)))).ToList()
            Dim tubeHit = TubeText.Match(allTexts)
            Dim sheetThickness = ThicknessFrom(allTexts)
            Dim sheetMaterial = MaterialText.Match(allTexts)
            For Each u In unique
                Dim entry = u.Entry
                Dim item = entry.Item
                Dim part As New LaserPart With {.Sheet = sheet.Name, .Outline = item, .Factor = entry.Factor, .ScaleText = ScaleName(entry.Factor), .Copies = u.Copies}
                part.Holes.AddRange(holesOf(item).Select(Function(h) InnerCut(h, attachTolerance)))
                part.HoleCount = part.Holes.Count
                part.Width = Math.Round(item.Width * entry.Factor, 3)
                part.Height = Math.Round(item.Height * entry.Factor, 3)
                ' Detaili tekstid: kontuuri sees (nesti sildid) või ühe detailiga lehel kogu leht.
                Dim inside = sheet.Texts.Where(Function(t) item.ContainsPoint(t.X, t.Y) AndAlso Not part.Holes.Any(Function(h) h.ContainsPoint(t.X, t.Y))).Select(Function(t) t.Text).ToList()
                Dim nearby = sheet.Texts.Where(Function(t) t.X >= item.MinX - item.Width * 0.3 AndAlso t.X <= item.MaxX + item.Width * 0.3 AndAlso
                                                   t.Y >= item.MinY - item.Height * 0.3 AndAlso t.Y <= item.MaxY + item.Height * 0.3).Select(Function(t) t.Text).ToList()
                Dim ownText = String.Join(" | ", If(inside.Count > 0, inside, If(unique.Count = 1, sheet.Texts.Select(Function(t) t.Text).ToList(), nearby)))
                Dim pos = PositionText.Match(ownText)
                If pos.Success AndAlso unique.Count > 1 Then part.Name = pos.Groups(1).Value
                Dim material = MaterialText.Match(ownText)
                part.Material = If(material.Success, material.Value, If(sheetMaterial.Success AndAlso unique.Count = 1, sheetMaterial.Value, "")).ToUpperInvariant()
                Dim quantity = QuantityText.Match(ownText)
                If quantity.Success Then
                    part.Quantity = Integer.Parse(quantity.Groups(1).Value, CultureInfo.InvariantCulture)
                ElseIf meta.Quantity.HasValue AndAlso unique.Count = 1 Then
                    part.Quantity = meta.Quantity
                ElseIf nestLike AndAlso u.Copies > 1 Then
                    part.Quantity = u.Copies
                End If
                ' Paksus: tekst detaili juures → lehe tekst → külgvaade → failinimi.
                Dim own = ThicknessFrom(ownText)
                If own.HasValue Then
                    part.Thickness = own : part.ThicknessSource = "tekst"
                ElseIf sheetThickness.HasValue AndAlso unique.Count = 1 Then
                    part.Thickness = sheetThickness : part.ThicknessSource = "tekst"
                ElseIf sideThickness.Count > 0 Then
                    part.Thickness = sideThickness.GroupBy(Function(t) t).OrderByDescending(Function(g) g.Count()).First().Key : part.ThicknessSource = "külgvaade"
                ElseIf meta.Thickness IsNot Nothing Then
                    Dim t As Double
                    If Double.TryParse(meta.Thickness.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, t) Then part.Thickness = t : part.ThicknessSource = "failinimi"
                End If
                ' Tükitabeli rida on detaili kohta kõige täpsem: positsioon, paksus, materjal, kogus.
                Dim tableEntry As LaserTableEntry = Nothing
                If tableOf.TryGetValue(item, tableEntry) Then
                    part.Name = tableEntry.Position
                    part.Thickness = tableEntry.Thickness : part.ThicknessSource = "tükitabel"
                    If tableEntry.Material <> "" Then part.Material = tableEntry.Material
                    If tableEntry.Quantity.HasValue Then part.Quantity = tableEntry.Quantity
                End If
                If part.Thickness.HasValue AndAlso sideThickness.Count > 0 AndAlso part.ThicknessSource <> "külgvaade" AndAlso part.ThicknessSource <> "tükitabel" AndAlso Not sideThickness.Any(Function(t) Math.Abs(t - part.Thickness.Value) < 0.05) Then
                    part.Raise(LaserStatus.Check, "Paksus tekstis " & Fmt(part.Thickness.Value) & " mm, külgvaates " & Fmt(sideThickness(0)) & " mm.")
                End If
                ' Tükitabel (PL-6 734x1234 | S235jrg2): rida, mille mõõdud klapivad detaili ümbrisega → paksus ja materjal.
                Dim row = If(tableEntry IsNot Nothing, tableEntry.Row, TableRow(sheet.Texts, part.Width, part.Height))
                If row IsNot Nothing Then
                    Dim rowThickness = ThicknessFrom(row)
                    If Not part.Thickness.HasValue AndAlso rowThickness.HasValue Then part.Thickness = rowThickness : part.ThicknessSource = "tükitabel"
                    Dim rowMaterial = MaterialText.Match(row)
                    If part.Material = "" AndAlso rowMaterial.Success Then part.Material = rowMaterial.Value.ToUpperInvariant()
                    part.Notes.Add("Tükitabel: " & row)
                End If
                If Not part.Thickness.HasValue Then part.Notes.Add("Paksust ei leitud.")
                ' Mõõtkava kontroll.
                Dim label = NearestLabel(labels, item)
                Select Case entry.Source
                    Case "mõõdud"
                        part.AgreeingDimensions = entry.Agree.Count
                        part.ScaleSource = entry.Agree.Count.ToString(CultureInfo.InvariantCulture) & " mõõtu klapib"
                        If entry.Disagree.Count > 0 Then
                            Dim samples = entry.Disagree.Take(3).Select(Function(d) "'" & LaserReader.PlainText(If(d.Text = "", "<>", d.Text)).Replace("<>", Fmt(d.Shown.Value)) & "' joonisel " & Fmt(d.Measured * entry.Factor))
                            part.Raise(LaserStatus.Check, entry.Disagree.Count.ToString(CultureInfo.InvariantCulture) & " mõõtu ei klapi geomeetriaga (katkestatud vaade või vale mõõt): " & String.Join("; ", samples))
                        End If
                        If entry.Agree.All(Function(d) LaserReader.PlainText(d.Text) = "" OrElse d.Text.Contains("<>")) Then
                            part.ScaleSource &= " (CAD-mõõdud)"
                        End If
                    Case "plaadi mõõdud"
                        part.AgreeingDimensions = plateFactor.Agree.Count
                        part.ScaleSource = "nesti plaadi mõõdud klapivad (" & plateFactor.Agree.Count.ToString(CultureInfo.InvariantCulture) & ")"
                    Case "lehe mõõdud"
                        part.ScaleSource = "lehe mõõtudest"
                        If sheetFactor.Disagree.Count > 0 Then part.Raise(LaserStatus.Check, "Detailil endal mõõte pole ja lehe mõõdud ei klapi kõik.")
                    Case Else
                        part.ScaleSource = "mõõte pole"
                End Select
                ' Suurusetekst (PL-6 734x1234, 6000x2000x3) kinnitab või lükkab ümber.
                Dim sizeCheck = If(row IsNot Nothing, 1, SizeFromText(ownText, part.Width, part.Height))
                If sizeCheck = 1 Then
                    part.ScaleSource &= If(part.ScaleSource = "", "", ", ") & "mõõdud tekstis klapivad"
                    If entry.Source <> "mõõdud" Then part.AgreeingDimensions += 1
                ElseIf sizeCheck = -1 AndAlso inside.Count > 0 Then
                    part.Raise(LaserStatus.Check, "Detaili sildi mõõdud ei klapi kontuuriga (" & Fmt(part.Width) & " x " & Fmt(part.Height) & ").")
                End If
                If entry.Source <> "mõõdud" AndAlso entry.Source <> "plaadi mõõdud" AndAlso sizeCheck <> 1 Then
                    If label.HasValue Then
                        part.Raise(LaserStatus.Check, "Mõõtkava kontrollimata: joonisel silt " & ScaleName(label.Value) & ", mõõte pole – kasutatud " & part.ScaleText & ".")
                    Else
                        part.Raise(LaserStatus.Check, "Mõõtkava kontrollimata (mõõte ega silti pole) – eeldatud " & part.ScaleText & ".")
                    End If
                ElseIf label.HasValue AndAlso Math.Abs(label.Value - entry.Factor) > 0.0001 AndAlso entry.Source = "mõõdud" Then
                    part.Notes.Add("Silt " & ScaleName(label.Value) & ", mõõdud näitavad " & part.ScaleText & " – kasutatud mõõte.")
                End If
                If Math.Max(part.Width, part.Height) > 30000 Then
                    part.Raise(LaserStatus.Rejected, "Ebareaalne suurus " & Fmt(part.Width) & " x " & Fmt(part.Height) & " mm.")
                ElseIf Math.Max(part.Width, part.Height) > 12000 OrElse Math.Max(part.Width, part.Height) < 3 Then
                    part.Raise(LaserStatus.Check, "Ebatavaline suurus " & Fmt(part.Width) & " x " & Fmt(part.Height) & " mm – kontrolli mõõtkava.")
                End If
                ' Laua mõõdud (LaserTable): fiibrile mittemahtuv detail saab märkuse; kummalegi lauale mittemahtuv läheb kontrolli.
                If part.Status <> LaserStatus.Rejected Then
                    Dim tableNote = LaserTable.TableSizeNote(part.Width, part.Height)
                    If tableNote <> "" Then part.Raise(If(LaserTable.FitsGas(part.Width, part.Height), part.Status, LaserStatus.Check), tableNote)
                End If
                If crossed.Contains(item) Then part.Raise(LaserStatus.Check, "Kontuuriga ristub teine kontuur (konstruktsioonijooned, ava serval?).")
                Dim touching = part.Holes.Where(Function(h) h.Points.Any(Function(p) item.DistanceTo(p.X, p.Y) <= attachTolerance OrElse Not item.ContainsPoint(p.X, p.Y))).Count()
                If touching > 0 Then part.Raise(LaserStatus.Check, touching.ToString(CultureInfo.InvariantCulture) & " sisekontuuri puutub välisserva või ulatub välja (mitte tavaline ava?).")
                If SelfIntersects(item) Then part.Raise(LaserStatus.Check, "Välisserv lõikub iseendaga (konstruktsioonijooned?).")
                ' 1.13.32: kontuuri sees olevad lahtised jooned (nt ava, mille kontuuris on vahe) – faili need ei lähe, detail Kontrolli.
                Dim looseInside = looseCut.Where(Function(c) IsLooseInside(c, item, part.Holes, attachTolerance)).Count()
                If looseInside > 0 Then part.Raise(LaserStatus.Check, "KONTROLLI: " & looseInside.ToString(CultureInfo.InvariantCulture) & " lahtist joont kontuuri sees (võimalik lahtine ava).")
                ' Õhuke mitte-ristkülikukujuline kontuur ilma avadeta: tõenäoliselt painutatud detaili profiilivaade.
                If Not item.IsRectangle AndAlso part.HoleCount = 0 AndAlso item.MeanWidth * entry.Factor <= 25 AndAlso Math.Max(item.Width, item.Height) / Math.Max(item.MeanWidth, 0.000001) >= 6 Then
                    part.Raise(LaserStatus.Check, "Õhuke profiil (" & Fmt(item.MeanWidth * entry.Factor) & " mm) – painutatud detaili vaade, mitte lahtilaotus?")
                End If
                Dim isFlat = flatBends.ContainsKey(item)
                If isFlat Then
                    part.IsFlatPattern = True
                    part.SourceBends.AddRange(flatBends(item))
                    part.Notes.Add("Lahtilaotus: " & part.SourceBends.Count.ToString(CultureInfo.InvariantCulture) & " painet (" & String.Join(", ", part.SourceBends.Select(Function(b) b.Text)) & "); paindejooni ei lõigata.")
                End If
                If item.InnerEdges > 0 AndAlso Not isFlat Then
                    If hasFlatLabel AndAlso item.InnerEdges <= 40 AndAlso item.InnerLines.All(Function(c) c.Kind = LaserCurveKind.Line) Then
                        part.Notes.Add("Lahtilaotus: kontuuri sees " & item.InnerEdges.ToString(CultureInfo.InvariantCulture) & " joont (painde jooned, ei lõigata).")
                    Else
                        part.Raise(LaserStatus.Check, "Kontuuri sees on " & item.InnerEdges.ToString(CultureInfo.InvariantCulture) & " joont (painde-/faasijooned?) – kas see on lahtilaotus?")
                    End If
                End If
                If bent AndAlso Not hasFlatLabel AndAlso Not isFlat Then part.Raise(LaserStatus.Check, "Painutatud detail – vaade ei pruugi olla lahtilaotus.")
                If aligned.Contains(item) AndAlso Not isFlat AndAlso tableEntry Is Nothing Then part.Raise(LaserStatus.Check, "Joonisel mitu vaadet samast detailist (3D või painutatud?) – vali õige vaade.")
                If Not nestLike AndAlso Not isFlat AndAlso flatBends.Count = 0 AndAlso tableEntry Is Nothing AndAlso Math.Abs(entry.Factor - mainFactor) > 0.000001 Then part.Raise(LaserStatus.Check, "Vaade teises mõõtkavas (" & ScaleName(entry.Factor) & ", lehel " & ScaleName(mainFactor) & ") – detailvaade?")
                If tube Then
                    part.Raise(LaserStatus.Rejected, "Toru (rõngas + külgvaade) – ei ole laseriplaat.")
                ElseIf tubeHit.Success AndAlso unique.Count <= 3 Then
                    part.Raise(LaserStatus.Check, "Tekstis '" & tubeHit.Value & "' – kas toru/profiil?")
                End If
                If sheet.NonPlanar > 0 Then part.Notes.Add("Joonisel on 3D-objekte (" & sheet.NonPlanar.ToString(CultureInfo.InvariantCulture) & ").")
                If u.Copies > 1 AndAlso Not nestLike Then part.Notes.Add("Sama kontuur joonisel " & u.Copies.ToString(CultureInfo.InvariantCulture) & " korda.")
                result.Add(part)
            Next
            ' Üksik väike ring teiste detailide kõrval: seib või sümbol (detailvaate märk)?
            If Not nestLike AndAlso result.Count > 1 Then
                Dim biggest = result.Max(Function(p) Math.Max(p.Width, p.Height))
                For Each part In result.Where(Function(p) p.Outline.IsCircle AndAlso p.HoleCount = 0 AndAlso Math.Max(p.Width, p.Height) < biggest * 0.25 AndAlso Not tableOf.ContainsKey(p.Outline))
                    part.Raise(LaserStatus.Check, "Üksik ring Ø" & Fmt(part.Width) & " – seib või joonise sümbol?")
                Next
            End If
            ' Nestis väike täisring (alla 20 mm): markeri või teksti jäänus, mitte tõenäoliselt detail.
            If nestLike Then
                For Each part In result.Where(Function(p) p.Outline.IsCircle AndAlso p.HoleCount = 0 AndAlso p.Width < 20)
                    part.Raise(LaserStatus.Check, "Väike ring Ø" & Fmt(part.Width) & " – detail või marker?")
                Next
            End If
            ' Tükitabeli plaat, mida joonisel ei leitud: partii ei ole täielik.
            For Each missing In tableMissing
                For Each part In result
                    part.Raise(LaserStatus.Check, "Tükitabelis pos " & missing.Position & " (PL-" & Fmt(missing.Thickness) & " " & missing.SizeText & "), aga joonisel sobivat kontuuri ei leitud.")
                Next
            Next
            If relaxed Then
                For Each part In result
                    part.Raise(LaserStatus.Check, "Joonise mõõdud ei seondu detailiga – mõõtkava ja vaade kontrolli.")
                Next
            End If
            ' Lehe tasemel kahtlus (mitu vaadet, painutus) kehtib kõigile selle lehe detailidele (v.a nest).
            If Not nestLike AndAlso aligned.Count > 0 Then
                For Each part In result.Where(Function(p) Not p.IsFlatPattern AndAlso flatBends.Count = 0 AndAlso tableOf.Count = 0)
                    part.Raise(LaserStatus.Check, "Joonisel mitu vaadet samast detailist (3D või painutatud?) – vali õige vaade.")
                Next
            End If
            ' Tükitabeli järjekord: pos 1, pos 2, pos 3.
            If tableOf.Count > 0 Then
                Dim order = Function(p As LaserPart) As Integer
                                Dim n As Integer
                                Return If(Integer.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, n), n, Integer.MaxValue)
                            End Function
                result = result.OrderBy(order).ToList()
            End If
            If result.Count > 0 AndAlso sheet.Name <> "Model" Then
                For Each part In result
                    part.Notes.Add("Paberiruumist (" & sheet.Name & ").")
                Next
            End If
            Return result
        End Function

        ' 1.13.32: lahtine kõver on detaili sees, kui selle keskkoht on väliskontuuri sees (mitte serval) ja kõver ei ole tervenisti
        ' mõne ava sees (ava sisu on jääde).
        Private Function IsLooseInside(curve As LaserCurve, outline As LaserLoop, holes As List(Of LaserLoop), tolerance As Double) As Boolean
            Dim middle = curve.PointAt(0.5)
            If Not outline.ContainsPoint(middle.X, middle.Y) Then Return False
            If outline.Curves.Any(Function(c) LaserLoop.CurveDistance(c, middle.X, middle.Y) <= tolerance) Then Return False
            Return Not holes.Any(Function(h) h.ContainsPoint(middle.X, middle.Y) AndAlso h.ContainsPoint(curve.X1, curve.Y1) AndAlso h.ContainsPoint(curve.X2, curve.Y2))
        End Function

        ' Süvisava: ava sees samakeskne väiksem ring → lõigatakse väiksem.
        Private Function InnerCut(hole As LaserLoop, tolerance As Double) As LaserLoop
            If Not hole.IsCircle Then Return hole
            Dim inner = hole.Children.Where(Function(c) c.IsCircle AndAlso Math.Abs(c.Curves(0).CX - hole.Curves(0).CX) < tolerance AndAlso Math.Abs(c.Curves(0).CY - hole.Curves(0).CY) < tolerance).OrderBy(Function(c) c.Area).FirstOrDefault()
            Return If(inner, hole)
        End Function

        Private Function NearestLabel(labels As List(Of (X As Double, Y As Double, Factor As Double, IsTitle As Boolean)), item As LaserLoop) As Double?
            If labels.Count = 0 Then Return Nothing
            Dim reach = Math.Max(item.Width, item.Height) * 0.6
            Dim near = labels.Where(Function(l) Not l.IsTitle AndAlso l.X >= item.MinX - reach AndAlso l.X <= item.MaxX + reach AndAlso l.Y >= item.MinY - reach AndAlso l.Y <= item.MaxY + reach).
                OrderBy(Function(l) Math.Abs(l.X - (item.MinX + item.MaxX) / 2) + Math.Abs(l.Y - (item.MinY + item.MaxY) / 2)).ToList()
            If near.Count > 0 Then Return near(0).Factor
            Dim titles = labels.Where(Function(l) l.IsTitle).ToList()
            If titles.Count > 0 Then Return titles(0).Factor
            Return labels(0).Factor
        End Function

        Friend Function ThicknessFrom(text As String) As Double?
            Dim m = ThicknessText.Match(text)
            If m.Success Then
                Dim value = ParseNumber(m.Groups(1).Value)
                If value > 0 AndAlso value <= 100 Then Return value
            End If
            ' Plaat "6000x2000x3".
            For Each p As Match In PlateText.Matches(text)
                If p.Groups(3).Success Then
                    Dim value = ParseNumber(p.Groups(3).Value)
                    If value > 0 AndAlso value <= 100 Then Return value
                End If
            Next
            Return Nothing
        End Function

        ' 1 = tekstis on mõõdud A x B, mis klapivad detaili ümbrisega; -1 = on, aga ei klapi; 0 = pole.
        Friend Function SizeFromText(text As String, width As Double, height As Double) As Integer
            Dim found = False
            For Each m As Match In PlateText.Matches(text)
                Dim a = ParseNumber(m.Groups(1).Value), b = ParseNumber(m.Groups(2).Value)
                If a < 5 OrElse b < 5 Then Continue For
                found = True
                Dim near = Function(x As Double, y As Double) Math.Abs(x - y) <= Math.Max(0.6, y * 0.002)
                If (near(a, width) AndAlso near(b, height)) OrElse (near(a, height) AndAlso near(b, width)) Then Return 1
            Next
            Return If(found, -1, 0)
        End Function

        ''' <summary>Partii: iga fail analüüsitakse, OK detailid kirjutatakse sihtkausta, kahtlased alamkausta "Kontrolli", aruanne CSV-na.
        ''' Roostevaba detailid lähevad mõlemas alamkausta "a" ja alumiinium alamkausta "al".
        ''' Baidiliselt sama fail töödeldakse üks kord. Olemasolevaid faile üle ei kirjutata (nimele lisatakse järjenumber).</summary>
        Public Function Process(paths As IEnumerable(Of String), destination As String, Optional progress As IProgress(Of (Done As Integer, Total As Integer, File As String)) = Nothing,
                                Optional cancel As CancellationToken = Nothing) As List(Of LaserDrawing)
            Dim list = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            Dim results As New List(Of LaserDrawing)
            Dim hashes As New Dictionary(Of String, String)(StringComparer.Ordinal)
            Directory.CreateDirectory(destination)
            For i = 0 To list.Count - 1
                cancel.ThrowIfCancellationRequested()
                progress?.Report((i, list.Count, IO.Path.GetFileName(list(i))))
                results.Add(ProcessNext(list(i), destination, results, hashes))
            Next
            progress?.Report((list.Count, list.Count, ""))
            WriteReport(results, IO.Path.Combine(destination, ReportName))
            Return results
        End Function

        ''' <summary>Partii üks samm (veebiversioon: brauser joonistab vahepeal edenemise): fail analüüsitakse ja detailid kirjutatakse
        ''' sihtkausta (OK) või alamkausta "Kontrolli". Baidiliselt sama fail (hashes) märgitakse korduseks. Aruande kirjutab
        ''' <see cref="WriteReport"/> pärast viimast faili.</summary>
        Public Function ProcessNext(source As String, destination As String, results As List(Of LaserDrawing), hashes As Dictionary(Of String, String)) As LaserDrawing
            Directory.CreateDirectory(destination)
            Dim hash As String
            Try
                Using sha = SHA256.Create()
                    hash = Convert.ToHexString(sha.ComputeHash(Drawing.ReadInputBytes(source)))
                End Using
            Catch ex As IOException
                Dim failed As New LaserDrawing With {.SourcePath = source}
                failed.Raise(LaserStatus.Rejected, ex.Message)
                Return failed
            End Try
            If hashes.ContainsKey(hash) Then
                Dim original = results.FirstOrDefault(Function(r) String.Equals(r.SourcePath, hashes(hash), StringComparison.OrdinalIgnoreCase))
                Dim duplicate As New LaserDrawing With {.SourcePath = source, .DuplicateOf = hashes(hash), .Status = If(original Is Nothing, LaserStatus.Check, original.Status)}
                duplicate.Notes.Add("Sama fail mis " & IO.Path.GetFileName(ForeignDrawing.OriginalOf(hashes(hash))) & " – ei tehtud uuesti.")
                Return duplicate
            End If
            hashes(hash) = source
            Dim drawingResult = Analyze(source)
            ' 1.43.0: teisendatud failil (GEO, IGES, SVG, PLT) võis midagi jääda lugemata või mõõtkava olla teadmata: siis kausta "Kontrolli".
            Dim converted = ForeignDrawing.NoteOf(source)
            If ForeignDrawing.IsWarning(converted) Then
                ' Teade on üks kord: detailide juures, detailita joonisel faili juures.
                For Each part In drawingResult.Parts
                    part.Raise(LaserStatus.Check, converted)
                Next
                If drawingResult.Parts.Count = 0 Then
                    drawingResult.Raise(LaserStatus.Check, converted)
                ElseIf drawingResult.Status < LaserStatus.Check Then
                    drawingResult.Status = LaserStatus.Check
                End If
            End If
            For Each part In drawingResult.Parts
                If part.Status = LaserStatus.Rejected Then Continue For
                ' Roostevaba alamkausta "a", alumiinium alamkausta "al" (MaterialFolders); must teras põhikausta.
                Dim folder = MaterialFolders.Combine(If(part.Status = LaserStatus.Ok, destination, IO.Path.Combine(destination, CheckFolder)), part.Material)
                Try
                    part.OutputPath = Write(part, folder)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
                    part.Raise(LaserStatus.Rejected, "Faili ei saanud kirjutada: " & ex.Message)
                    If part.Status > drawingResult.Status Then drawingResult.Status = part.Status
                End Try
            Next
            Return drawingResult
        End Function

        ''' <summary>Kirjutab detaili 1:1 mm DXF-iks (StepFlatExport: kirjutatu loetakse uuesti ja võrreldakse). Tagastab tee.</summary>
        Public Function Write(part As LaserPart, folder As String) As String
            Dim pattern = part.ToPattern()
            Dim baseName = part.Name
            Dim n = 2
            While File.Exists(IO.Path.Combine(folder, StepFlatExport.FileNameFor(baseName, pattern)))
                baseName = part.Name & "(" & n.ToString(CultureInfo.InvariantCulture) & ")"
                n += 1
            End While
            Dim written = StepFlatExport.Export(pattern, folder, baseName, False)
            If part.Thickness.HasValue OrElse OutputNaming.KeepOriginalName Then Return written
            ' Paksus teadmata: nimes ilma "_0mm".
            Dim target = IO.Path.Combine(folder, Drawing.CleanName(baseName) & "_" & Fmt(pattern.Width) & "x" & Fmt(pattern.Height) & ".dxf")
            If File.Exists(target) Then Return written
            File.Move(written, target)
            Return target
        End Function

        Friend Function StatusText(status As LaserStatus) As String
            Select Case status
                Case LaserStatus.Ok : Return "OK"
                Case LaserStatus.Check : Return "Kontrolli"
                Case Else : Return "Ei sobi"
            End Select
        End Function

        Private Function Csv(value As String) As String
            Dim s = If(value, "")
            If s.IndexOfAny({";"c, """"c, ControlChars.Cr, ControlChars.Lf}) >= 0 Then s = """" & s.Replace("""", """""") & """"
            Return s
        End Function

        ''' <summary>Aruanne (semikoolon, UTF-8 BOM – avaneb Excelis): üks rida detaili kohta, detailita joonis ühe reana.</summary>
        Public Sub WriteReport(results As IEnumerable(Of LaserDrawing), target As String)
            Dim sb As New StringBuilder()
            sb.AppendLine("Fail;Detail;Olek;Mõõtkava;Kontroll;Paksus;Materjal;Kogus;Laius;Kõrgus;Avasid;Väljund;Märkused")
            For Each d In results
                Dim fileName = IO.Path.GetFileName(ForeignDrawing.OriginalOf(d.SourcePath))
                Dim ignored = If(d.Ignored.Count = 0, "", "Kõrvale: " & String.Join(", ", d.Ignored.Select(Function(kv) kv.Key & " " & kv.Value.ToString(CultureInfo.InvariantCulture))))
                If d.Parts.Count = 0 Then
                    sb.AppendLine(String.Join(";", {Csv(fileName), "", Csv(StatusText(d.Status)), "", "", "", "", "", "", "", "", "", Csv(String.Join(" ", d.Notes.Concat({ignored}).Where(Function(x) x <> "")))}))
                    Continue For
                End If
                For Each p In d.Parts
                    sb.AppendLine(String.Join(";", {Csv(fileName), Csv(p.Name), Csv(StatusText(p.Status)), Csv(p.ScaleText), Csv(p.ScaleSource),
                        If(p.Thickness.HasValue, Fmt(p.Thickness.Value), ""), Csv(p.Material), If(p.Quantity.HasValue, p.Quantity.Value.ToString(CultureInfo.InvariantCulture), ""),
                        Fmt(p.Width), Fmt(p.Height), p.HoleCount.ToString(CultureInfo.InvariantCulture), Csv(If(p.OutputPath = "", "", IO.Path.GetRelativePath(IO.Path.GetDirectoryName(target), p.OutputPath))),
                        Csv(String.Join(" ", p.Notes.Concat(d.Notes).Concat({ignored}).Where(Function(x) x <> "")))}))
                Next
            Next
            Dim temporary = target & ".tmp"
            File.WriteAllText(temporary, sb.ToString(), New UTF8Encoding(True))
            File.Move(temporary, target, True)
        End Sub
    End Module
End Namespace
