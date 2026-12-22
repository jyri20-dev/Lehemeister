Namespace StepImport

    ''' <summary>
    ''' Tööriistajaam Xpert 320 pingi programmis (1.13.84, kasutaja 22.12.2026: "tähtis on, et tööriistad failis näitaks ilusti ära").
    ''' Ilma jaamata (ToolSetups tühi) on pingis tööriistade koht tühi. Tükkide pikkused ja arv: 195 pingi programmis nähtud tükid, arv on
    ''' suurim, mis ühes programmis korraga kasutusel oli. Paigutus samade programmide järgi: templi algus 50 mm sammuga keskkoha 2050 ümber,
    ''' matriits templiga samal keskel, detaili nihe jaamas (ToolStationOffset) = pool templi ja painde pikkuse vahest.
    ''' Telgi siin ei arvutata: need arvutab pink.
    ''' </summary>
    Public Class BpxToolStation
        Private Const Centre As Double = 2050
        Private Const GridStep As Double = 50
        Private Const PressLength As Integer = 4100

        ' tööriist = pikkus×arv …
        Private Shared ReadOnly SeenPieces As String() = {
            "P02SR-155=515×2 375×1 300×2 100×3 10×1", "P02R-175=515×3 300×1 50×1", "P04SR-155=375×2 30×2 20×1", "P04R-H250 - BY10040=515×1",
            "P05R-155=515×5 100×5 50×1 45×2 40×3 35×1 30×2 25×1", "P05SR-175=515×4 375×3 300×3 100×3 50×1 30×1 20×1 15×1 10×1",
            "P05R-250 - BY10032=515×2 200×4 175×5 80×2 55×1 50×1", "P07R-175=515×8 300×1 100×3 50×1 45×1 40×2 35×2 30×2 25×1 20×2 15×1 10×1",
            "P07R-250 - BY10258=1030×1 515×1 375×2 300×1 100×4 50×1 40×1 35×2 30×1 20×1 15×1", "P07SR-155=50×1", "P07SR-155-200=300×1", "P09SR-250=40×1",
            "P10SR-130-R15=1030×2", "P10SR-130-R20=1030×3", "P12R-110-R05=1030×2 375×2", "P12SR-110-R10=1030×3 515×2 375×2 300×2",
            "V06-30=515×3 50×1", "V10-30=515×1 200×9 100×1 50×1 45×3 40×2 35×1", "V10S-30=1030×1 480×1 410×1 110×2",
            "V16-30=515×2 200×5 100×1 50×1 40×3 35×2 30×2 25×1", "V16-85=610×1 515×4 375×2 310×1 300×2 100×1 55×5 50×1 30×3 25×5 20×1", "V24-30=1030×3",
            "V24-85=930×3 515×2 500×1 375×2 205×1 200×3 100×1 95×1 50×1 30×1 20×1 15×1 10×1", "V32-30=1030×3 515×1 200×1 40×1",
            "V32-85=1030×2 965×1 625×2 515×2 270×2 200×1 100×1 65×1 40×2 35×2 30×1 25×3", "V50-60=1030×3 825×2 515×1 200×1 100×5 50×3 45×5 40×1 35×1 20×1",
            "V50-60_s12=1030×1", "V80-80=1030×3", "V100-80=515×6 200×1 100×1", "V120-80=1030×2"}

        Public Property Upper As New List(Of Integer)
        Public Property Lower As New List(Of Integer)

        Public ReadOnly Property UpperLength As Double
            Get
                Return Upper.Sum()
            End Get
        End Property

        Public ReadOnly Property LowerLength As Double
            Get
                Return Lower.Sum()
            End Get
        End Property

        Public ReadOnly Property UpperLeft As Double
            Get
                Return Math.Max(0, Math.Floor((Centre - UpperLength / 2) / GridStep + 0.5) * GridStep)
            End Get
        End Property

        Public ReadOnly Property LowerLeft As Double
            Get
                Return UpperLeft + (UpperLength - LowerLength) / 2
            End Get
        End Property

        ''' <summary>Painde algus templi vasakust otsast: paine templi keskel.</summary>
        Public Function OffsetFor(bendLength As Double) As Double
            Return (UpperLength - bendLength) / 2
        End Function

        ''' <summary>Jaam kõige pikema painde järgi; Nothing, kui tööriista tükke ei ole pingi programmides nähtud või neist ei jätku.
        ''' fewest: võimalikult vähe tükke (kõik painded samas suunas); muidu võimalikult lühike, et teised küljed vastu ei läheks.</summary>
        Public Shared Function ForTools(upperTool As String, lowerTool As String, longestBend As Double, fewest As Boolean) As BpxToolStation
            If Not (longestBend > 0) Then Return Nothing
            Dim up = PickPieces(upperTool, longestBend, fewest), down = PickPieces(lowerTool, longestBend, fewest)
            If up Is Nothing OrElse down Is Nothing Then Return Nothing
            Return New BpxToolStation With {.Upper = up, .Lower = down}
        End Function

        Private Shared Function PickPieces(tool As String, needed As Double, fewest As Boolean) As List(Of Integer)
            Dim row = SeenPieces.FirstOrDefault(Function(r) String.Equals(r.Substring(0, r.IndexOf("="c)), If(tool, "").Trim(), StringComparison.OrdinalIgnoreCase))
            If row Is Nothing Then Return Nothing
            ' Iga pikkuse jaoks väikseima tükkide arvuga valik.
            Dim best(PressLength) As List(Of Integer)
            best(0) = New List(Of Integer)
            For Each group In row.Substring(row.IndexOf("="c) + 1).Split(" "c)
                Dim cells = group.Split("×"c)
                Dim length = Integer.Parse(cells(0), Globalization.CultureInfo.InvariantCulture)
                For n = 1 To Integer.Parse(cells(1), Globalization.CultureInfo.InvariantCulture)
                    For total = PressLength To length Step -1
                        Dim before = best(total - length)
                        If before Is Nothing OrElse best(total) IsNot Nothing AndAlso best(total).Count <= before.Count + 1 Then Continue For
                        best(total) = New List(Of Integer)(before) From {length}
                    Next
                Next
            Next
            Dim choices = Enumerable.Range(0, PressLength + 1).Where(Function(t) best(t) IsNot Nothing AndAlso t >= needed - 0.5).ToList()
            If choices.Count = 0 Then Return Nothing
            Dim perPiece = If(fewest, 10000, 60)
            Return best(choices.OrderBy(Function(t) t + perPiece * best(t).Count).ThenBy(Function(t) t).First())
        End Function
    End Class
End Namespace
