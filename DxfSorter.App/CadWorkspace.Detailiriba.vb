Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.44.0 (Jüri 26.12.2026: "kui ma selle sama detaili avan 3d võiks olla nupp kus valin paksuse ja ta teeb automaatselt selle 2d kujutuse 3d",
' lisaks pilt tema 3D CAD-ist): lindi all on detaili riba (materjal, paksus, mõõdud, painded), sama 2D joonisel ja 3D mudelil. 2D joonis ja
' 3D detail on sama detaili kaks vaadet: 3D-sse minnes tehakse joonisest kohe leht (paindejoontega painutatud), 2D-sse tagasi tulles on
' joonis alles. Vaadete nupud on lõuendi all keskel.
Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>Joonis, millest 3D-detail tehti. Kuni detaili ennast 3D-s muudetud ei ole, on joonis detaili alus.</summary>
    Private NotInheritable Class DrawnOrigin
        Public Property Items As List(Of IGeoObject)
        ''' <summary>Joonis DXF-ina: uue paksusega detail tehakse sellest uuesti.</summary>
        Public Property Drawing As Byte()
        ''' <summary>Kasutaja andis siseraadiuse ise või võttis selle tööriistast: joonisele kirjutatud raadius enam ei kehti.</summary>
        Public Property OwnRadius As Boolean
        ''' <summary>Joonisele kirjutatud K-tegur; 0 = ei olnud.</summary>
        Public Property Neutral As Double
        ''' <summary>Jooned, millest detail tehti (joonisel võib olla ka teisi detaile).</summary>
        Public Property Members As HashSet(Of IGeoObject)
    End Class

    ' Mudeli keha → joonis. Seinte või avade muutmine teeb uue keha, millel joonist ei ole; tagasivõtmine toob vana keha koos oma joonisega.
    Private ReadOnly origins As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, DrawnOrigin)

    Private Function OriginOf(item As IGeoObject) As DrawnOrigin
        Dim found As DrawnOrigin = Nothing
        If item IsNot Nothing Then origins.TryGetValue(item, found)
        Return found
    End Function

    Private ReadOnly partBar As New Panel With {.Dock = DockStyle.Top, .Height = 38}
    Private ReadOnly materialCaption As New Label With {.AutoSize = False, .Text = "Materjal", .TextAlign = ContentAlignment.MiddleLeft}
    Private ReadOnly thicknessCaption As New Label With {.AutoSize = False, .Text = "Paksus", .TextAlign = ContentAlignment.MiddleLeft}
    Private ReadOnly millimetres As New Label With {.AutoSize = False, .Text = "mm", .TextAlign = ContentAlignment.MiddleLeft}
    Private ReadOnly partSizes As New Label With {.AutoSize = False, .TextAlign = ContentAlignment.MiddleLeft, .AutoEllipsis = True}
    Private ReadOnly foldButton As New Button With {.Text = "Tee 3D", .FlatStyle = FlatStyle.Flat, .TabStop = False, .Visible = False}
    Private ReadOnly viewPill As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .BorderStyle = BorderStyle.FixedSingle, .Visible = False}
    Private ReadOnly viewButtons As New List(Of (Box As Button, Icon As String, OnlySolid As Boolean, IsOn As Func(Of Boolean)))
    ''' <summary>Paksus on küsitud ja veel valimata: väli on kollane.</summary>
    Private thicknessWanted As Boolean
    ''' <summary>Paksus tuli failinimest: väli on kollane, kuni kasutaja selle välja üle vaatab (Enter, valik või väljalt lahkumine).</summary>
    Private thicknessGuessed As Boolean
    ''' <summary>Paksus, mille riba ise väljale kirjutas. Kui väljal on see alles, ei ole kasutaja midagi trükkinud.</summary>
    Private stockShown As String = ""

    Private Sub BuildPartBar()
        For Each label In {materialCaption, thicknessCaption}
            label.Text = DxfSorter.UiText.Translate(label.Text)
        Next
        foldButton.Text = DxfSorter.UiText.Translate(foldButton.Text)
        partBar.Controls.AddRange({materialCaption, materialBox, thicknessCaption, thicknessField, millimetres, partSizes, foldButton})
        flatTips.SetToolTip(materialBox, DxfSorter.UiText.Translate("Detaili materjal: selle ja paksuse järgi tulevad tööriist, siseraadius ja mahaarvamine."))
        flatTips.SetToolTip(thicknessField, DxfSorter.UiText.Translate("Lehe paksus. 3D mudelis tehakse 2D joonisest kohe selle paksusega detail; paindejooned volditakse."))
        flatTips.SetToolTip(foldButton, DxfSorter.UiText.Translate("Tee 2D joonisest 3D detail. Paindejoontega joonis volditakse kokku, ilma paindejoonteta saab tasase plaadi."))
        AddHandler foldButton.Click, Sub()
                                         If draftStyle Then PickMode(False) Else FoldDrawn(True)
                                         If Not thicknessWanted Then FocusCanvas()
                                     End Sub
        ' Loendist valitud: kursor läheb joonisele tagasi (muidu jääksid Ctrl+Z ja käskude numbrid ribale).
        For Each list In {materialBox, thicknessField}
            AddHandler list.DropDownClosed, Sub() BeginInvoke(Sub() If partBar.ContainsFocus AndAlso Not thicknessWanted Then FocusCanvas())
        Next
        AddHandler partBar.Resize, Sub() ArrangePartBar()
        ViewButton("mode3d", "3D detail: 2D joonisest tehakse kohe 3D.", Sub() PickMode(False), False, Function() Not draftStyle)
        ViewButton("mode2d", "2D joonis.", Sub() PickMode(True), False, Function() draftStyle)
        ' Ühised nupud on ees ja riba vasak serv püsib paigal: vaate vahetus ei too hiire alla teist nuppu.
        ViewButton("zoomfit", "Mahuta kogu joonis vaatesse (Ctrl+Enter, kui käsk ei käi).", Sub() If draftStyle Then RunCommand("Zoom.Total") Else FitScene(), False, Nothing)
        ViewButton("unfold", "Laota detail samas vaates lahti või voldi tagasi kokku.", Sub() ToggleSpread(), True, Function() Sheets().Any(Function(one) one.Body.Spread IsNot Nothing))
        ViewButton("viewtop", "Vaade pealt.", Sub() SeeFrom(-CADability.GeoVector.ZAxis, CADability.GeoVector.YAxis), True, Nothing)
        ViewButton("viewiso", "Ruumiline vaade.", Sub() SeeHome(), True, Nothing)
        host.Controls.Add(viewPill)
        AddHandler host.Resize, Sub() PlacePill()
        AddHandler viewPill.SizeChanged, Sub() PlacePill()
    End Sub

    Private Sub ViewButton(icon As String, tip As String, run As System.Action, onlySolid As Boolean, isOn As Func(Of Boolean))
        Dim box As New Button With {.FlatStyle = FlatStyle.Flat, .TabStop = False, .AccessibleName = DxfSorter.UiText.Translate(tip), .Margin = New Padding(1), .UseVisualStyleBackColor = False}
        flatTips.SetToolTip(box, DxfSorter.UiText.Translate(tip))
        AddHandler box.Click, Sub()
                                  run()
                                  ShowPartBar()
                                  If Not thicknessWanted Then FocusCanvas()
                              End Sub
        ' Nupp on lõuendi peal ja klõps viib fookuse lõuendile: esiletõst tuleb hiire lahkumisel kindlasti maha võtta.
        AddHandler box.MouseLeave, Sub() box.Invalidate()
        viewButtons.Add((box, icon, onlySolid, isOn))
        viewPill.Controls.Add(box)
    End Sub

    Private Sub StylePartBar(strip As Color, ink As Color, paper As Color, accent As Color)
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        partBar.BackColor = strip
        partBar.Height = CInt(36 * ratio)
        For Each label In {materialCaption, thicknessCaption, millimetres, partSizes}
            label.Font = promptFont
            label.BackColor = strip
            label.ForeColor = ink
        Next
        For Each field In New Control() {materialBox, thicknessField}
            field.Font = promptFont
            field.BackColor = paper
            field.ForeColor = ink
        Next
        PaintThickness()
        foldButton.Font = promptFont
        foldButton.ForeColor = Color.White
        foldButton.BackColor = If(AppTheme.Dark, Color.FromArgb(0, 122, 148), Color.FromArgb(0, 98, 120))
        foldButton.FlatAppearance.BorderSize = 0
        viewPill.BackColor = strip
        viewPill.Padding = New Padding(CInt(2 * ratio))
        For Each entry In viewButtons
            entry.Box.Size = New Size(CInt(34 * ratio), CInt(32 * ratio))
            entry.Box.FlatAppearance.BorderSize = 0
            entry.Box.FlatAppearance.MouseOverBackColor = accent
            If CStr(entry.Box.Tag) <> ToolLook() Then
                entry.Box.Tag = ToolLook()
                Dim old = entry.Box.Image
                entry.Box.Image = CadIcons.Render(entry.Icon, CInt(22 * ratio), AppTheme.Dark)
                old?.Dispose()
            End If
        Next
        pillOn = accent
        pillOff = strip
        ArrangePartBar()
        LoadBendData()
        FillStock()
        ShowPartBar()
    End Sub

    Private pillOn As Color
    Private pillOff As Color

    Private Sub ArrangePartBar()
        Dim ratio = Math.Max(1.0, DeviceDpi / 96.0)
        Dim px = Function(value As Double) CInt(value * ratio)
        Dim tall = px(25), top = (partBar.Height - tall) \ 2, x = px(10)
        Dim place = Sub(item As Control, wide As Integer, gap As Integer)
                        item.SetBounds(x, top, wide, tall)
                        x += wide + gap
                    End Sub
        Dim wide_ = Function(label As Label) TextRenderer.MeasureText(label.Text, promptFont).Width + px(4)
        place(materialCaption, wide_(materialCaption), px(4))
        place(materialBox, px(150), px(16))
        place(thicknessCaption, wide_(thicknessCaption), px(4))
        place(thicknessField, px(74), px(4))
        place(millimetres, wide_(millimetres), px(16))
        Dim button_ = TextRenderer.MeasureText(foldButton.Text, promptFont).Width + px(28)
        If foldButton.Visible Then place(foldButton, button_, px(16))
        place(partSizes, Math.Max(0, partBar.ClientSize.Width - x - px(8)), 0)
    End Sub

    Private Sub PlacePill()
        If Not viewPill.Visible Then Return
        Dim whole = viewPill.Padding.Horizontal + 2 + viewButtons.Sum(Function(entry) entry.Box.Width + entry.Box.Margin.Horizontal)
        Dim place As New System.Drawing.Point(Math.Max(0, (host.ClientSize.Width - whole) \ 2), Math.Max(0, host.ClientSize.Height - viewPill.Height - CInt(8 * Math.Max(1.0, DeviceDpi / 96.0))))
        If viewPill.Location <> place Then
            viewPill.Location = place
            viewPill.Invalidate(True)
        End If
        viewPill.BringToFront()
    End Sub

    ''' <summary>Vaatesse mahutatav ala koos ribaga alumiste nuppude jaoks: muidu jääks detaili alumine serv nuppude alla ja seda ei saaks klõpsata.</summary>
    Private Function AbovePill(seen As CADability.BoundingRect) As CADability.BoundingRect
        Dim wide = host.ClientSize.Width, tall = host.ClientSize.Height
        Dim taken = If(viewPill.Visible, tall - viewPill.Top, 0) * 1.0
        If taken <= 0 OrElse wide <= 0 OrElse taken > tall / 2 Then Return seen
        ' mm piksli kohta, kui detail mahub nuppude kohale (1,1 = CADability varu mahutamisel)
        Dim scale = 1.1 * Math.Max(seen.Width / wide, seen.Height / (tall - 1.1 * taken))
        seen.Bottom -= taken * scale
        Return seen
    End Function

    ' ---------- mis ribal on ----------

    ''' <summary>Joonise detail, millest 3D-d veel ei ole: mudelis on ainult 2D joonis.</summary>
    Private Function OnlyDrawing() As Boolean
        Dim items = SceneItems()
        Return items.Count > 0 AndAlso items.All(Function(item) TypeOf item Is ICurve OrElse TypeOf item Is CADability.GeoObject.Text OrElse TypeOf item Is Dimension OrElse TypeOf item Is Hatch)
    End Function

    ''' <summary>Paksus, mida riba näitab; 0: joonise paksus ei ole teada.</summary>
    Private Function StockThickness() As Double
        ' Kui mudelis on leht, kehtib alati selle enda paksus: ka 2D vaates ja pärast tagasivõtmist.
        Dim found = Sheets()
        If found.Count = 1 Then Return found(0).Body.Part.Thickness
        Return If(draftStyle OrElse OnlyDrawing(), drawnThickness, sheetThickness)
    End Function

    ''' <summary>Materjal ja paksus ribale. all: ka see väli, kuhu parajasti trükitakse.</summary>
    Private Sub FillStock(Optional all As Boolean = False)
        Dim was = fillingPanel
        fillingPanel = True
        Try
            Dim culture = Globalization.CultureInfo.CurrentCulture
            If all OrElse Not thicknessField.Focused OrElse thicknessField.Text = stockShown Then
                Dim choices = bendData?.ThicknessChoices(bendData.Material(sheetMaterial))
                If choices IsNot Nothing AndAlso Not choices.Select(Function(value) value.ToString("0.###", culture)).SequenceEqual(thicknessField.Items.Cast(Of String)()) Then
                    thicknessField.Items.Clear()
                    thicknessField.Items.AddRange(choices.Select(Function(value) DirectCast(value.ToString("0.###", culture), Object)).ToArray())
                End If
                Dim value_ = StockThickness(), text = If(value_ > 0, value_.ToString("0.###", culture), "")
                If text = "" Then thicknessField.SelectedIndex = -1
                If thicknessField.Text <> text Then thicknessField.Text = text
                If Not thicknessField.Focused AndAlso thicknessField.SelectionLength > 0 Then thicknessField.Select(0, 0)
                stockShown = text
            End If
        Finally
            fillingPanel = was
        End Try
        If StockThickness() > 0 Then WantThickness(False)
    End Sub

    Private Sub WantThickness(wanted As Boolean)
        If thicknessWanted = wanted Then Return
        thicknessWanted = wanted
        PaintThickness()
    End Sub

    Private Sub GuessedThickness(guessed As Boolean)
        If thicknessGuessed = guessed Then Return
        thicknessGuessed = guessed
        PaintThickness()
    End Sub

    Private Sub PaintThickness()
        Dim marked = thicknessWanted OrElse thicknessGuessed
        thicknessField.BackColor = If(marked, AppTheme.HighlightBack, materialBox.BackColor)
        thicknessField.ForeColor = If(marked, AppTheme.HighlightText, materialBox.ForeColor)
    End Sub

    ''' <summary>Mõõdud, painded ja vaadete nupud praeguse mudeli järgi.</summary>
    Private Sub ShowPartBar()
        If cad Is Nothing Then Return
        Dim culture = Globalization.CultureInfo.CurrentCulture
        Dim tubes_ = Not draftStyle AndAlso tubePanel.Visible
        Dim sketch = Not tubes_ AndAlso (draftStyle OrElse Sheets().Count = 0) AndAlso OnlyDrawing()
        Dim facts As New List(Of String)
        If tubes_ Then
            facts.Add(DxfSorter.UiText.Translate("Toru mõõdud on paremal paneelil."))
        ElseIf sketch Then
            If DrawingModel.Count <= 5000 Then
                Dim edges = ContourPieces()
                If edges.Count > 0 Then
                    Dim points = edges.SelectMany(Function(found) found.Curve.Outline(Math.PI / 12)).ToList()
                    facts.Add(DxfSorter.UiText.Translate("Mõõdud") & " " & (points.Max(Function(p) p.X) - points.Min(Function(p) p.X)).ToString("0.##", culture) & " × " &
                              (points.Max(Function(p) p.Y) - points.Min(Function(p) p.Y)).ToString("0.##", culture) & " mm")
                End If
            End If
            facts.Add(DxfSorter.UiText.Translate("Painded") & " " & BendLines().Count.ToString(culture))
        ElseIf Sheets().Count = 1 Then
            Dim body = Sheets()(0).Body, box = SceneOfFold(body.Shown).Box
            facts.Add(DxfSorter.UiText.Translate(If(body.Spread Is Nothing, "Mõõdud", "Laotus")) & " " & (box.Xmax - box.Xmin).ToString("0.##", culture) & " × " & (box.Ymax - box.Ymin).ToString("0.##", culture) & " × " & (box.Zmax - box.Zmin).ToString("0.##", culture) & " mm")
            facts.Add(DxfSorter.UiText.Translate("Painded") & " " & (body.Part.Marks.Count + body.Part.Flanges.Count).ToString(culture))
        End If
        Dim shown = String.Join("     ", facts)
        If partSizes.Text <> shown Then partSizes.Text = shown
        materialBox.Enabled = Not tubes_
        thicknessField.Enabled = Not tubes_
        If foldButton.Visible <> sketch Then
            foldButton.Visible = sketch
            ArrangePartBar()
        End If
        FillStock()
        Dim redraw = Not viewPill.Visible
        For Each entry In viewButtons
            Dim wanted = Not entry.OnlySolid OrElse Not draftStyle
            Dim colour = If(entry.IsOn IsNot Nothing AndAlso entry.IsOn(), pillOn, pillOff)
            If entry.Box.Visible = wanted AndAlso entry.Box.BackColor = colour Then Continue For
            entry.Box.Visible = wanted
            entry.Box.BackColor = colour
            redraw = True
        Next
        If Not viewPill.Visible Then viewPill.Visible = True
        PlacePill()
        ' Nupud on lõuendi peal: teise kohta nihkunud nupu alla jäi muidu eelmise pilt.
        If redraw Then viewPill.Invalidate(True)
    End Sub

    ' ---------- 2D ja 3D vahel ----------

    ' Lõuendi all olev nupp teeb sama mis nupud "2D joonis" ja "3D mudel" üleval.
    Private Sub PickMode(flat As Boolean)
        If flat <> draftStyle Then
            If flat Then RaiseEvent WantsDraftStyle() Else RaiseEvent WantsSolidStyle()
        End If
        ModePicked()
    End Sub

    ''' <summary>Kasutaja valis vaate: 3D-s tehakse joonisest detail, 2D-s tuleb muutmata detaili joonis tagasi.</summary>
    Friend Sub ModePicked()
        If cad Is Nothing Then Return
        If draftStyle Then BringDrawingBack() Else FoldDrawn(False)
        ShowPartBar()
    End Sub

    ''' <summary>2D joonisest 3D detail. Kui paksus ei ole teada, küsitakse see ribal: valik teeb detaili kohe.</summary>
    Private Sub FoldDrawn(asked As Boolean)
        If draftStyle OrElse Sheets().Count > 0 OrElse Not OnlyDrawing() OrElse BodyBack() Then Return
        Dim pieces = PartPieces()
        Dim parts = DraftParts.Find(pieces.Select(Function(found) found.Curve).ToList())
        If parts.Count = 0 Then
            Say("Joonisel ei ole kinnist kontuuri: 3D detail vajab väliskontuuri, mis on igalt poolt kinni.")
            Return
        End If
        If BendLines().Any(Function(item) Not BendNoteOf(item).Known) Then
            Say("Mõnel paindejoonel ei ole nurka (joonisel küsimärk): anna see 2D joonisel käsuga Muuda painet.")
            Return
        End If
        If Not (drawnThickness > 0) Then
            WantThickness(True)
            Say("Vali ülal ribal paksus: siis tehakse joonisest kohe 3D detail.")
            thicknessField.Focus()
            If asked AndAlso thicknessField.Items.Count > 0 Then thicknessField.DroppedDown = True
            Return
        End If
        ChoosePart("Tee 3D", "Joonisel on mitu detaili: klõpsa sellel, millest tehakse 3D detail.", AddressOf FoldPart)
    End Sub

    ''' <summary>Muutmata 3D detaili joonis tagasi 2D-sse. Muudetud detail jääb mudelisse: selle joonis on lahtilaotus.</summary>
    Private Sub BringDrawingBack()
        Dim found = Sheets()
        If found.Count > 1 Then Say("Mudelis on mitu lehtdetaili: 2D-s on näha nende pealtvaade. Lahtilaotuse joonis tehakse ühest detailist.")
        If found.Count = 0 Then UnfoldSolid()
        If found.Count <> 1 Then Return
        Dim source = OriginOf(found(0).Item)
        If source Is Nothing Then
            ' Avatud või 3D-s muudetud detail: joonis on selle lahtilaotus.
            ShowFlatOf(found(0).Item, found(0).Body.Part, found(0).Body)
            Return
        End If
        PickNothing()
        Dim drawn = source.Items
        If source.OwnRadius Then
            Dim limit = StepImport.SheetMetalModel.RolledRadiusFactor * found(0).Body.Part.Thickness
            Dim rolled = drawn.Any(Function(item) IsBendLine(item) AndAlso Not ClosedHem.IsHem(BendNoteOf(item).Angle) AndAlso Not (BendNoteOf(item).Radius > limit))
            ' 3D-s antud raadius läheb selle detaili paindejoontele (90° R2), nii näitavad mõlemad vaated sama; tööriista oma raadiust
            ' joonisele ei kirjutata. Muudetud joon on uus objekt: Ctrl+Z toob vana joone koos vana raadiusega.
            drawn = drawn.Select(Function(item) As IGeoObject
                                     If Not IsBendLine(item) OrElse (source.Members IsNot Nothing AndAlso Not source.Members.Contains(item)) Then Return item
                                     Dim note = BendNoteOf(item)
                                     If ClosedHem.IsHem(note.Angle) OrElse (rolled AndAlso note.Radius > limit) Then Return item
                                     Dim line = item.Clone()
                                     SetBendNote(line, New BendNote With {.Up = note.Up, .Angle = note.Angle, .Known = note.Known, .Radius = If(found(0).Body.RadiusTyped, found(0).Body.Radius, 0)})
                                     Return line
                                 End Function).ToList()
        End If
        drawnNeutral = If(source.OwnRadius, 0, source.Neutral)
        AsOneStep(Sub()
                      DrawingModel.Remove(found(0).Item)
                      For Each item In drawn
                          DrawingModel.Add(item)
                      Next
                  End Sub)
        ' Paksus võis muutuda 3D-s.
        drawnThickness = found(0).Body.Part.Thickness
        TryCast(cad.CadFrame.ActiveView, CADability.ModelView)?.ZoomTotal(1.1)
        RefreshMarks()
        RefreshStructure()
    End Sub

    ''' <summary>Uus paksus, raadius või materjal joonisest tehtud detailile: joonis on alus, laotus ei muutu.</summary>
    Private Function Refold(item As IGeoObject, spread As Boolean) As Boolean
        Dim source = OriginOf(item), target = TempFile("leheks.dxf")
        Try
            File.WriteAllBytes(target, source.Drawing)
            If takingRadius AndAlso Not source.OwnRadius Then source = New DrawnOrigin With {.Items = source.Items, .Drawing = source.Drawing, .Members = source.Members, .Neutral = source.Neutral, .OwnRadius = True}
            Dim part = PartOfDrawing(target, source.OwnRadius)
            If Not PlaceSheet(part, item, spread) Then Return False
            origins.AddOrUpdate(Sheets()(0).Item, source)
            drawnThickness = sheetThickness
            Return True
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is IOException
            Say(DxfSorter.UiText.Translate("Selle paksusega ei saa joonisest detaili teha:") & " " & DxfSorter.UiText.Translate(FoldTrouble(ex.Message)))
            Return False
        End Try
    End Function

    ' Arvutuse sisemine teade ("silmus jäi lahti, painde tsoonis -1, koht …") kasutajale arusaadavaks; lähim paine jääb alles.
    Private Shared Function FoldTrouble(message As String) As String
        If Not message.StartsWith("Kontuuri silmus jäi lahti", StringComparison.Ordinal) Then Return message
        Dim rest = message.IndexOf(").", StringComparison.Ordinal)
        Return "Painde ala ei mahu ära: paindejoon on servale, avale või teisele paindele liiga lähedal." & If(rest < 0, "", message.Substring(rest + 2))
    End Function

    ''' <summary>Joonis lehtdetailiks ribal valitud paksuse ja materjaliga. own: paneeli raadius asendab joonisele kirjutatud R väärtused.</summary>
    Private Function PartOfDrawing(source As String, own As Boolean) As SheetPart
        Dim part = SheetPart.FromDrawing(source, sheetThickness, sheetRadius, sheetNeutral, AddressOf DeductionFor)
        If own Then
            For Each mark In part.Marks.Where(Function(one) Not part.KeepsRadius(one.Angle, one.Radius)).ToList()
                mark.Radius = sheetRadius
            Next
            part.KFactor = sheetNeutral
        End If
        part.Joint = sheetJoint
        part.Material = sheetMaterial
        ShowRadiusOf(part)
        Return part
    End Function

    ''' <summary>Joonisele kirjutatud siseraadius (R…) ja K-tegur kehtivad detailil: paneel näitab neid, mitte tööriista soovitust.</summary>
    Private Sub ShowRadiusOf(part As SheetPart)
        Dim own = part.Marks.Where(Function(mark) Not Double.IsNaN(mark.Radius) AndAlso Not part.KeepsRadius(mark.Angle, mark.Radius)).Select(Function(mark) mark.Radius).ToList()
        If own.Count = 0 OrElse own.Max() - own.Min() > 0.005 Then Return
        sheetRadius = own(0)
        sheetNeutral = part.KFactor
    End Sub

    ' Klõps väljal valib kogu arvu, et uus arv asendaks vana (muidu sai „2,5“-st ja „4“-st „2,54“). Lohistades saab valida ka osa.
    Private Shared Sub PickWholeOnClick(field As Control)
        Dim wait As New Timer With {.Interval = 30}
        Dim before = ""
        ' Ainult hiirega väljale tulles. Tab valib teksti ise ja kohe: hilisem valimine sööks juba trükitud esimese numbri.
        AddHandler field.Enter, Sub()
                                    If Control.MouseButtons = MouseButtons.None Then Return
                                    before = field.Text
                                    wait.Start()
                                End Sub
        AddHandler field.Disposed, Sub() wait.Dispose()
        AddHandler wait.Tick, Sub()
                                  If Control.MouseButtons <> MouseButtons.None Then Return
                                  wait.Stop()
                                  If field.ContainsFocus AndAlso field.Text = before Then PickWhole(field, False)
                              End Sub
    End Sub

    Private Shared Sub PickWhole(field As Control, always As Boolean)
        Dim list = TryCast(field, ComboBox), box = TryCast(field, TextBoxBase)
        If list IsNot Nothing AndAlso list.DropDownStyle <> ComboBoxStyle.DropDownList AndAlso Not list.DroppedDown AndAlso (always OrElse list.SelectionLength = 0) Then list.SelectAll()
        If box IsNot Nothing AndAlso (always OrElse box.SelectionLength = 0) Then box.SelectAll()
    End Sub

    ''' <summary>Ribal valitud või trükitud paksus. Joonisest, millest 3D-d veel ei ole, tehakse see kohe.</summary>
    Private Sub TakeThickness(value As Double)
        If value < 0.2 OrElse value > 40 Then
            Say("Paksus peab olema 0,2 kuni 40 mm.")
            FillStock(True)
            Return
        End If
        Dim fold = Not draftStyle AndAlso Sheets().Count = 0 AndAlso OnlyDrawing()
        If draftStyle OrElse fold Then drawnThickness = value
        ApplyStock()
        WantThickness(False)
        If fold Then FoldDrawn(False)
        If draftStyle Then RefreshMarks()
        ShowPartBar()
    End Sub
End Class
