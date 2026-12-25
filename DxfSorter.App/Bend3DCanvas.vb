Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization
Imports System.Windows.Forms
Imports DxfSorter.Bending
Imports DxfSorter.StepImport

' Painutatud detaili 3D-vaade (1.8.0): GDI+ joonistus ilma lisateekideta. Võrk ja projektsioon tulevad DxfSorter.Core/Bending/BendGeometry-st
' (kontroll BendRegression); siin on ainult kaamera (lohistamine pöörab, ratas suumib, topeltklõps taastab) ja värvimine.
Friend Class Bend3DCanvas
    Inherits Control

    Private meshQuads As List(Of MeshQuad)
    Private viewYaw As Double = -35
    Private viewPitch As Double = 25
    Private viewZoom As Double = 1
    Private dragOrigin As Point
    Private dragActive As Boolean
    Private pickedBend As Integer = -1
    ' Valitud paine on 3D-s ja lahtilaotusel roheline (MeshRaster.PickedColor); kiri on sama tooni tumedam.
    Friend Shared ReadOnly PickedInk As Color = Color.FromArgb(20, 110, 54)
    Private emptyMessage As String = DefaultEmptyMessage
    ' Lisatekst vasakul üleval (nt pinnalaotuse simulatsiooni samm); Nothing = ei näidata.
    Private overlayText As String
    Private pressOrigin As Point
    ' Mõõdusildid: klõps äärel või paindel lülitab selle sildi sisse/välja; ShowAllLabels näitab kõiki.
    Private flangeLabels As String() = Array.Empty(Of String)()
    Private bendLabels As String() = Array.Empty(Of String)()
    Private ReadOnly shownFlanges As New HashSet(Of Integer)
    Private ReadOnly shownBends As New HashSet(Of Integer)
    Private allLabels As Boolean
    ' Lukus mõõdud (kasutaja pani mõõdu lukku: selle muutmine muudab kontuuri) ja viimati joonistatud siltide kastid klõpsu jaoks.
    Private ReadOnly lockedFlanges As New HashSet(Of Integer)
    Private ReadOnly lockedBends As New HashSet(Of Integer)
    Private ReadOnly labelBoxes As New List(Of (Box As RectangleF, IsBend As Boolean, Index As Integer))
    ' Klõps mõõdusildil: kasutaja tahab seda mõõtu muuta või lukku panna.
    Public Event LabelClicked(isBend As Boolean, index As Integer)

    Public Function IsLocked(isBend As Boolean, index As Integer) As Boolean
        Return If(isBend, lockedBends.Contains(index), lockedFlanges.Contains(index))
    End Function

    Public Sub SetLocked(isBend As Boolean, index As Integer, value As Boolean)
        Dim target = If(isBend, lockedBends, lockedFlanges)
        If value Then target.Add(index) Else target.Remove(index)
        ' Lukus mõõt jääb alati nähtavale.
        If value Then
            If isBend Then shownBends.Add(index) Else shownFlanges.Add(index)
        End If
        Invalidate()
    End Sub

    ' Ääre ja painde sildid indeksite järjekorras. Nothing jätab vastavad sildid välja.
    Public Sub SetLabels(flanges As String(), bends As String())
        flangeLabels = If(flanges, Array.Empty(Of String)())
        bendLabels = If(bends, Array.Empty(Of String)())
        shownFlanges.RemoveWhere(Function(index) index >= flangeLabels.Length)
        shownBends.RemoveWhere(Function(index) index >= bendLabels.Length)
        lockedFlanges.RemoveWhere(Function(index) index >= flangeLabels.Length)
        lockedBends.RemoveWhere(Function(index) index >= bendLabels.Length)
        Invalidate()
    End Sub

    Public Sub ShowAllLabels(value As Boolean)
        allLabels = value
        If Not value Then
            shownFlanges.Clear()
            shownBends.Clear()
        End If
        Invalidate()
    End Sub

    ' Sildid detaili peale: ankur = elemendi nelinurkade keskpunkt, kast lükatakse detaili keskelt eemale ja ühendatakse joonega.
    Private Sub PaintLabels(g As Graphics, quads As List(Of ViewQuad), fit As Double, midX As Double, midY As Double, area As Rectangle)
        labelBoxes.Clear()
        If flangeLabels.Length = 0 AndAlso bendLabels.Length = 0 Then Return
        Using lockPen As New Pen(Color.DarkOrange, 2.5F), boxBrush As New SolidBrush(Color.FromArgb(245, 255, 255, 255)), flangePen As New Pen(Color.FromArgb(40, 60, 90), 1.0F), bendPen As New Pen(Color.FromArgb(0, 90, 200), 1.5F), textBrush As New SolidBrush(Color.Black),
            markPen As New Pen(Color.FromArgb(206, 92, 0), 2.0F), markBrush As New SolidBrush(Color.FromArgb(206, 92, 0))
            For pass = 0 To 1
                Dim labels = If(pass = 0, flangeLabels, bendLabels)
                For index = 0 To labels.Length - 1
                    If String.IsNullOrEmpty(labels(index)) Then Continue For
                    Dim locked = If(pass = 0, lockedFlanges.Contains(index), lockedBends.Contains(index))
                    If Not allLabels AndAlso Not locked AndAlso Not If(pass = 0, shownFlanges.Contains(index), shownBends.Contains(index)) Then Continue For
                    Dim caption = labels(index) & If(locked, "  (lukus)", "")
                    Dim sumX = 0.0, sumY = 0.0, count = 0
                    For Each quad In quads
                        If If(pass = 0, quad.BendIndex < 0 AndAlso quad.FlangeIndex = index, quad.BendIndex = index) Then
                            For corner = 0 To 3
                                sumX += quad.X(corner) : sumY += quad.Y(corner) : count += 1
                            Next
                        End If
                    Next
                    If count = 0 Then Continue For
                    Dim anchorX = CSng(midX + sumX / count * fit), anchorY = CSng(midY - sumY / count * fit)
                    ' Kast detaili keskelt eemale; painde silt kaugemale kui ääre silt, et need ei kattuks.
                    Dim awayX = anchorX - CSng(midX), awayY = anchorY - CSng(midY)
                    Dim away = CSng(Math.Sqrt(awayX * awayX + awayY * awayY))
                    If away < 1 Then
                        awayX = 0 : awayY = -1 : away = 1
                    End If
                    Dim reach = If(pass = 0, 30.0F, 54.0F)
                    Dim textSize = g.MeasureString(caption, Font)
                    Dim boxX = anchorX + awayX / away * reach - textSize.Width / 2, boxY = anchorY + awayY / away * reach - textSize.Height / 2
                    boxX = Math.Max(2, Math.Min(ClientSize.Width - textSize.Width - 6, boxX))
                    boxY = Math.Max(area.Top + 2, Math.Min(area.Bottom - textSize.Height - 2, boxY))
                    ' 1.18.0 (painete järjekorra pilt): tähised ei tohi üksteist katta – kattuv silt lükatakse eelmise alla
                    ' (või üles, kui all ei ole ruumi).
                    If PlainHint Then
                        For attempt = 1 To 6
                            Dim candidate As New RectangleF(CSng(boxX - 3), CSng(boxY - 1), textSize.Width + 6, textSize.Height + 2)
                            Dim blocker = labelBoxes.FirstOrDefault(Function(item) item.Box.IntersectsWith(candidate))
                            If blocker.Box.IsEmpty Then Exit For
                            boxY = If(blocker.Box.Bottom + 4 + textSize.Height + 2 <= area.Bottom, blocker.Box.Bottom + 4, blocker.Box.Top - textSize.Height - 5)
                        Next
                    End If
                    ' Valitud painde tähis on täidetud (järjekorra pildil on see samm, mida parajasti vaadatakse).
                    Dim marked = PlainHint AndAlso pass = 1 AndAlso index = pickedBend
                    Dim linePen = If(pass = 0, flangePen, If(marked, markPen, bendPen))
                    g.DrawLine(linePen, anchorX, anchorY, boxX + textSize.Width / 2, boxY + textSize.Height / 2)
                    g.FillRectangle(If(marked, markBrush, boxBrush), boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2)
                    g.DrawRectangle(If(locked, lockPen, linePen), boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2)
                    g.DrawString(caption, Font, If(marked, Brushes.White, textBrush), boxX, boxY)
                    labelBoxes.Add((New RectangleF(boxX - 3, boxY - 1, textSize.Width + 6, textSize.Height + 2), pass = 1, index))
                Next
            Next
        End Using
    End Sub
    ' Klõps (ilma lohistamata) detailil: tabelirea number.
    Public Event RowPicked(rowIndex As Integer)
    Public Const DefaultEmptyMessage As String = "3D-vaade ilmub, kui valikud ja mõõdud on korras."

    ' Tekst, mida näidatakse, kui detaili ei ole (nt miks 3D-vaadet ei saa teha).
    Public Sub SetOverlay(value As String)
        overlayText = value
        Invalidate()
    End Sub

    Public Sub SetEmptyMessage(message As String)
        emptyMessage = If(String.IsNullOrEmpty(message), DefaultEmptyMessage, message)
        Invalidate()
    End Sub

    ' 3D mõõtmine ja lõige (1.13.12): tööriistad vaate vasakus ülanurgas tekstiridade all. Arvutus on Core-is (MeshMeasure).
    Private ReadOnly toolPanel As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .Visible = False, .BackColor = Color.White, .Margin = New Padding(0)}
    Private ReadOnly measureBox As New CheckBox With {.Text = "Mõõda", .Appearance = Appearance.Button, .AutoSize = True, .Margin = New Padding(2)}
    Private ReadOnly sectionBox As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 118, .Margin = New Padding(2, 4, 2, 2)}
    Private ReadOnly sectionBar As New TrackBar With {.Minimum = 0, .Maximum = 200, .Value = 100, .TickStyle = TickStyle.None, .AutoSize = False, .Width = 130, .Height = 26, .Visible = False, .Margin = New Padding(2)}
    Private ReadOnly flipBox As New CheckBox With {.Text = "Teine pool", .AutoSize = True, .Visible = False, .Margin = New Padding(2, 6, 2, 2)}
    Private shownQuads As List(Of MeshQuad)
    Private viewCentre As Vec3
    Private viewRadius As Double
    Private sectionCut As MeshSection
    Private measureA As MeshHit
    Private measureB As MeshHit
    Private measureText As String
    ' 1.13.66: pildipuhver (MeshRaster), lohistamise olek ja tööriistade asukoht (vaate nupureal, kui DockTools).
    Private frame As Bitmap
    Private dragMoved As Boolean
    Private toolsWanted As Boolean = True
    Private meshShown As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = Color.White
        sectionBox.Items.AddRange(New Object() {"Lõige puudub", "Lõige X", "Lõige Y", "Lõige Z"})
        sectionBox.SelectedIndex = 0
        toolPanel.Controls.AddRange(New Control() {measureBox, sectionBox, sectionBar, flipBox})
        Controls.Add(toolPanel)
        Dim tip As New ToolTip()
        tip.SetTipText(measureBox, "Klõpsa detailil kaks punkti: kaugus ja ΔX, ΔY, ΔZ. Punkt haarab pinna serva tipu külge.")
        tip.SetTipText(sectionBox, "Lõika detail tasapinnaga: näha on ristlõige, selle mõõt ja pindala.")
        AddHandler measureBox.CheckedChanged, Sub()
                                                  measureA = Nothing : measureB = Nothing
                                                  measureText = If(measureBox.Checked, "Mõõtmine: klõpsa detailil esimene punkt.", Nothing)
                                                  Invalidate()
                                              End Sub
        AddHandler sectionBox.SelectedIndexChanged, Sub() RebuildShown()
        AddHandler sectionBar.ValueChanged, Sub() RebuildShown()
        AddHandler flipBox.CheckedChanged, Sub() RebuildShown()
        AddHandler toolPanel.SizeChanged, Sub() PlaceTools()
    End Sub

    ''' <summary>1.13.66 (kasutaja: "Mõõda ja Lõige võiks olla üleval nupureal"): tööriistad teise konteinerisse, nt vaate nuppude ritta.</summary>
    Friend Sub DockTools(host As Control)
        If host Is Nothing OrElse toolPanel.Parent Is host Then Return
        Controls.Remove(toolPanel)
        toolPanel.BackColor = Color.Transparent
        toolPanel.Margin = New Padding(10, 3, 3, 3)
        host.Controls.Add(toolPanel)
        UpdateTools()
    End Sub

    ''' <summary>Tööriistad on nähtavad ainult 3D-detaili vaates (külgvaates ja simulatsioonis peidus).</summary>
    Friend Property ToolsAllowed As Boolean
        Get
            Return toolsWanted
        End Get
        Set(value As Boolean)
            toolsWanted = value
            UpdateTools()
        End Set
    End Property

    Private Sub UpdateTools()
        toolPanel.Visible = meshShown AndAlso toolsWanted
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            frame?.Dispose()
            frame = Nothing
            If toolPanel.Parent IsNot Me Then toolPanel.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

    Private Sub PlaceTools()
        If toolPanel.Parent IsNot Me Then Return
        ' Vasakul tekstiridade (valitud paine, lisatekst) all: kitsas aknas ulatub vaate parem serv nähtavast alast välja.
        toolPanel.Location = New Point(8, 2 * Font.Height + 26)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        PlaceTools()
    End Sub

    Public Sub Display(quads As List(Of MeshQuad))
        meshQuads = quads
        measureA = Nothing : measureB = Nothing
        If measureBox.Checked Then measureText = "Mõõtmine: klõpsa detailil esimene punkt."
        RebuildShown()
    End Sub

    ' Näidatav võrk: terve detail või lõike korral üks pool (mõlemalt poolt nähtav, et õõnsuse sisemus paistaks).
    Private Sub RebuildShown()
        Dim hasMesh = meshQuads IsNot Nothing AndAlso meshQuads.Count > 0
        meshShown = hasMesh
        UpdateTools()
        sectionBar.Visible = sectionBox.SelectedIndex > 0
        flipBox.Visible = sectionBox.SelectedIndex > 0
        sectionCut = Nothing
        If Not hasMesh Then
            shownQuads = Nothing
            Invalidate()
            Return
        End If
        viewRadius = BendGeometry.Bounds(meshQuads, viewCentre)
        If FixedRadius > 0 Then viewRadius = Math.Max(viewRadius, FixedRadius)
        If sectionBox.SelectedIndex <= 0 Then
            shownQuads = meshQuads
        Else
            Dim axis = sectionBox.SelectedIndex - 1
            Dim range = MeshMeasure.Range(meshQuads, axis)
            Dim position = range.Min + (range.Max - range.Min) * sectionBar.Value / 200.0
            Dim kept = MeshMeasure.Cut(meshQuads, axis, position, flipBox.Checked, sectionCut)
            Dim both As New List(Of MeshQuad)(kept.Count * 2)
            both.AddRange(kept)
            For Each quad In kept
                both.Add(New MeshQuad With {.Corners = {quad.Corners(3), quad.Corners(2), quad.Corners(1), quad.Corners(0)}, .Normal = New Vec3(-quad.Normal.X, -quad.Normal.Y, -quad.Normal.Z),
                                            .BendIndex = quad.BendIndex, .FlangeIndex = quad.FlangeIndex, .EdgeMask = 0})
            Next
            shownQuads = both
        End If
        Invalidate()
    End Sub

    ' 1.17.0 (kasutaja 23.12.2026: "see detail jne oleks ilusti peal mitte ei jääks teksti peale"): tekstiread üleval
    ' (valitud paine, lisatekst) ja all (mõõtmine, lõige, juhis) on omal ribal; detail mahutatakse nende vahele.
    Private Const HintFlags As TextFormatFlags = TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix

    ''' <summary>1.18.0 (painete järjekorra aken): vaate kindel raadius millimeetrites, et sammhaaval painutatav detail ei muudaks
    ''' pildil suurust; 0 = võrgu enda järgi.</summary>
    Friend Property FixedRadius As Double
    ''' <summary>1.18.0: sildid on ainult tähised (mõõtu ei muudeta ega lukustata), juhis räägib ainult vaate liigutamisest.</summary>
    Friend Property PlainHint As Boolean

    Private Function HintText() As String
        Dim hint = "Lohista = pööra · ratas = suum · topeltklõps = algvaade"
        If PlainHint Then Return hint
        If flangeLabels.Length > 0 OrElse bendLabels.Length > 0 Then hint &= " · klõps detailil = mõõt · klõps mõõdul = muuda / lukusta"
        Return hint
    End Function

    Private Function InfoLines() As List(Of String)
        Return {measureText, If(sectionCut Is Nothing, Nothing, sectionCut.Describe())}.Where(Function(info) Not String.IsNullOrEmpty(info)).ToList()
    End Function

    Private Function HasPickedBend() As Boolean
        Return pickedBend >= 0 AndAlso meshQuads IsNot Nothing AndAlso meshQuads.Any(Function(quad) quad.BendIndex = pickedBend)
    End Function

    ' Detaili ala ja juhise kõrgus (0 = väga madal vaade: juhis jääb ära, et detail oleks näha). Kitsas vaates murtakse juhis
    ' mitmele reale, mitte ei lõigata servast ära.
    Private Function ViewLayout() As (Model As Rectangle, HintHeight As Integer)
        Dim top = 4
        If HasPickedBend() AndAlso Not PlainHint Then top = 8 + Font.Height + 4
        If Not String.IsNullOrEmpty(overlayText) Then top = 8 + Font.Height + 6 + CInt(Math.Ceiling(Font.Height * 1.2)) + 4
        If toolPanel.Parent Is Me AndAlso toolPanel.Visible Then top = Math.Max(top, toolPanel.Bottom + 4)
        Dim info = InfoLines().Count * (Font.Height + 4)
        Dim hintHeight = TextRenderer.MeasureText(HintText(), Font, New Size(Math.Max(1, ClientSize.Width - 16), Integer.MaxValue), HintFlags).Height
        If ClientSize.Height - top - info - hintHeight - 8 < 90 * DeviceDpi \ 96 Then hintHeight = 0
        Dim bottom = info + If(hintHeight > 0, hintHeight + 8, 4)
        Return (New Rectangle(0, top, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height - top - bottom)), hintHeight)
    End Function

    Private Function ViewFit(area As Rectangle) As Double
        Return Math.Min(area.Width, area.Height) / (2 * Math.Max(viewRadius, 1)) * 0.92 * viewZoom
    End Function

    Private Function ToScreen(point As Vec3, fit As Double, area As Rectangle) As PointF
        Dim p = MeshMeasure.ToView(point, viewCentre, viewYaw, viewPitch)
        Return New PointF(CSng(area.Left + area.Width / 2.0 + p.X * fit), CSng(area.Top + area.Height / 2.0 - p.Y * fit))
    End Function

    ' Akna suitsutest: lõige keskelt annab lõikejoone ja väiksema võrgu; klõps vaate keskel annab punkti; lõpuks algolek.
    Friend Function SelfCheck() As String
        If meshQuads Is Nothing OrElse meshQuads.Count = 0 Then Return "3D-vaates ei ole mudelit lõike proovimiseks."
        Dim problem As String = Nothing
        sectionBox.SelectedIndex = 1
        sectionBar.Value = 100
        If sectionCut Is Nothing OrElse sectionCut.Segments.Count = 0 OrElse shownQuads Is Nothing OrElse shownQuads.Count = 0 Then problem = "3D lõige X keskelt ei andnud lõikejoont."
        flipBox.Checked = True
        If problem Is Nothing AndAlso (sectionCut Is Nothing OrElse sectionCut.Segments.Count = 0) Then problem = "3D lõike teine pool ei andnud lõikejoont."
        flipBox.Checked = False
        sectionBox.SelectedIndex = 0
        If problem Is Nothing AndAlso (sectionCut IsNot Nothing OrElse shownQuads IsNot meshQuads) Then problem = "3D lõike väljalülitamine ei taastanud tervet mudelit."
        measureBox.Checked = True
        Dim found = 0
        For Each offset In {(0.0, 0.0), (0.2, 0.1), (-0.2, -0.1), (0.1, -0.2), (-0.1, 0.2)}
            If MeasureClick(offset.Item1 * viewRadius, offset.Item2 * viewRadius) Then found += 1
            If found = 2 Then Exit For
        Next
        If problem Is Nothing AndAlso (found < 2 OrElse measureText Is Nothing OrElse Not measureText.StartsWith("Kaugus", StringComparison.Ordinal)) Then problem = "3D mõõtmine ei andnud kahe punkti kaugust: " & measureText
        measureBox.Checked = False
        Return problem
    End Function

    ' Mõõtmise klõps vaate ühikutes (keskpunkti suhtes); True, kui tabati detaili.
    Private Function MeasureClick(viewX As Double, viewY As Double) As Boolean
        Dim fit = ViewFit(ViewLayout().Model)
        If shownQuads Is Nothing OrElse fit <= 0 Then Return False
        Dim hit = MeshMeasure.Pick(shownQuads, viewCentre, viewYaw, viewPitch, viewX, viewY, 9 / fit)
        If hit Is Nothing Then
            measureText = "Mõõtmine: klõps ei tabanud detaili."
            Invalidate()
            Return False
        End If
        If measureA Is Nothing OrElse measureB IsNot Nothing Then
            measureA = hit : measureB = Nothing
            measureText = $"Esimene punkt{If(hit.Snapped, " (tipp)", "")}: X {hit.Point.X:0.00}  Y {hit.Point.Y:0.00}  Z {hit.Point.Z:0.00}. Klõpsa teine punkt."
        Else
            measureB = hit
            measureText = MeshMeasure.DescribeDistance(measureA.Point, measureB.Point)
        End If
        Invalidate()
        Return True
    End Function

    ' Näidatavate nelinurkade arv (akna suitsutest).
    Friend ReadOnly Property QuadCount As Integer
        Get
            Return If(meshQuads Is Nothing, 0, meshQuads.Count)
        End Get
    End Property

    ' Esile tõstetav paine (−1 = mitte ükski).
    Public Sub Highlight(bendIndex As Integer)
        If pickedBend = bendIndex Then Return
        pickedBend = bendIndex
        Invalidate()
    End Sub

    ' Mahuta vaatesse: suum tagasi algseks, vaatenurk jääb.
    Public Sub Fit()
        viewZoom = 1
        Invalidate()
    End Sub

    Public Sub SetView(yawDegrees As Double, pitchDegrees As Double)
        viewYaw = yawDegrees : viewPitch = pitchDegrees : viewZoom = 1
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        If meshQuads Is Nothing OrElse meshQuads.Count = 0 Then
            TextRenderer.DrawText(g, emptyMessage, Font, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Return
        End If
        If shownQuads Is Nothing Then RebuildShown()
        Dim layout = ViewLayout()
        Dim area = layout.Model
        Dim fit = ViewFit(area)
        Dim midX = area.Left + area.Width / 2.0, midY = area.Top + area.Height / 2.0
        ' 1.13.66: detail sügavuspuhvriga pildiks (MeshRaster); lohistamise ajal ilma silumiseta, et pööramine ei hakiks.
        Dim fast = dragActive AndAlso dragMoved
        If ClientSize.Width > 0 AndAlso ClientSize.Height > 0 Then
            Dim pixels = MeshRaster.Render(shownQuads, viewCentre, viewYaw, viewPitch, fit, area.Width, area.Height, pickedBend,
                                           If(fast OrElse area.Width * area.Height > 2500000, 1, 2), Color.FromArgb(252, 253, 255).ToArgb(), Color.FromArgb(214, 224, 236).ToArgb())
            If frame Is Nothing OrElse frame.Width <> area.Width OrElse frame.Height <> area.Height Then
                frame?.Dispose()
                frame = New Bitmap(area.Width, area.Height, Imaging.PixelFormat.Format32bppArgb)
            End If
            Dim data = frame.LockBits(New Rectangle(0, 0, frame.Width, frame.Height), Imaging.ImageLockMode.WriteOnly, Imaging.PixelFormat.Format32bppArgb)
            Try
                Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length)
            Finally
                frame.UnlockBits(data)
            End Try
            g.DrawImageUnscaled(frame, area.Left, area.Top)
        End If
        ' Lõike- ja mõõtejooned ei tohi suumimisel tekstiribadele ulatuda.
        g.SetClip(area)
        ' Sildid vajavad ekraanile projitseeritud nelinurki ainult siis, kui mõni silt on nähtav.
        Dim needLabels = (flangeLabels.Length > 0 OrElse bendLabels.Length > 0) AndAlso
            (allLabels OrElse shownFlanges.Count > 0 OrElse shownBends.Count > 0 OrElse lockedFlanges.Count > 0 OrElse lockedBends.Count > 0)
        Dim projected = If(needLabels, BendGeometry.ProjectAround(shownQuads, viewCentre, viewYaw, viewPitch), New List(Of ViewQuad))
        If sectionCut IsNot Nothing Then
            Using cutPen As New Pen(Color.Crimson, 2.0F)
                For Each segment In sectionCut.Segments
                    g.DrawLine(cutPen, ToScreen(segment.A, fit, area), ToScreen(segment.B, fit, area))
                Next
            End Using
        End If
        If measureA IsNot Nothing Then
            Using markPen As New Pen(Color.Crimson, 2.0F)
                Dim first = ToScreen(measureA.Point, fit, area)
                g.DrawRectangle(markPen, first.X - 4, first.Y - 4, 8, 8)
                If measureB IsNot Nothing Then
                    Dim second = ToScreen(measureB.Point, fit, area)
                    g.DrawRectangle(markPen, second.X - 4, second.Y - 4, 8, 8)
                    g.DrawLine(markPen, first, second)
                End If
            End Using
        End If
        g.ResetClip()
        PaintLabels(g, projected, fit, midX, midY, area)
        Dim infoTop = ClientSize.Height - If(layout.HintHeight > 0, layout.HintHeight + 8, 4)
        For Each info In InfoLines()
            infoTop -= Font.Height + 4
            Dim box = TextRenderer.MeasureText(g, info, Font)
            g.FillRectangle(Brushes.White, 6, infoTop - 1, box.Width + 4, box.Height + 2)
            TextRenderer.DrawText(g, info, Font, New Point(8, infoTop), Color.Crimson)
        Next
        If HasPickedBend() AndAlso Not PlainHint Then
            TextRenderer.DrawText(g, "Valitud paine P" & (pickedBend + 1).ToString(), Font, New Point(12, 8), PickedInk)
        End If
        If Not String.IsNullOrEmpty(overlayText) Then
            Using overlayFont As New Font(Font.FontFamily, Font.Size * 1.15F, FontStyle.Bold)
                TextRenderer.DrawText(g, overlayText, overlayFont, New Point(12, 8 + Font.Height + 6), Color.FromArgb(0, 96, 112))
            End Using
        End If
        If layout.HintHeight > 0 Then
            TextRenderer.DrawText(g, HintText(), Font, New Rectangle(8, ClientSize.Height - layout.HintHeight - 4, Math.Max(1, ClientSize.Width - 16), layout.HintHeight),
                                  Color.Gray, HintFlags)
        End If
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        If e.Button = MouseButtons.Left Then
            dragActive = True
            dragMoved = False
            dragOrigin = e.Location
            pressOrigin = e.Location
            Capture = True
        End If
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If Not dragActive Then Return
        If e.Location = dragOrigin Then Return
        dragMoved = True
        viewYaw += (e.X - dragOrigin.X) * 0.5
        viewPitch = Math.Max(-89, Math.Min(89, viewPitch + (e.Y - dragOrigin.Y) * 0.5))
        dragOrigin = e.Location
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        Dim wasClick = dragActive AndAlso e.Button = MouseButtons.Left AndAlso Math.Abs(e.X - pressOrigin.X) <= 3 AndAlso Math.Abs(e.Y - pressOrigin.Y) <= 3
        dragActive = False
        Capture = False
        ' Pärast pööramist joonistatakse uuesti silutult.
        If dragMoved Then
            dragMoved = False
            Invalidate()
        End If
        Dim area = ViewLayout().Model
        Dim centreX = area.Left + area.Width / 2.0, centreY = area.Top + area.Height / 2.0
        If wasClick AndAlso measureBox.Checked AndAlso shownQuads IsNot Nothing Then
            Dim scale = ViewFit(area)
            If scale > 0 Then MeasureClick((e.X - centreX) / scale, (centreY - e.Y) / scale)
            Return
        End If
        If wasClick Then
            ' Klõps sildil: mõõdu muutmine / lukustamine (enne detaili enda tabamist, sest silt on detaili peal).
            For boxNumber = labelBoxes.Count - 1 To 0 Step -1
                If labelBoxes(boxNumber).Box.Contains(e.X, e.Y) Then
                    RaiseEvent LabelClicked(labelBoxes(boxNumber).IsBend, labelBoxes(boxNumber).Index)
                    Return
                End If
            Next
        End If
        If wasClick AndAlso meshQuads IsNot Nothing AndAlso meshQuads.Count > 0 Then
            ' Sama teisendus mis OnPaint-is.
            Dim fit = ViewFit(area)
            If fit > 0 AndAlso shownQuads IsNot Nothing Then
                Dim onBend As Boolean
                Dim picked = BendGeometry.PickElement(BendGeometry.ProjectAround(shownQuads, viewCentre, viewYaw, viewPitch), (e.X - centreX) / fit, (centreY - e.Y) / fit, onBend)
                If picked >= 0 Then
                    ' Klõps lülitab selle elemendi mõõdusildi ja valib sama rea tabelis.
                    Dim shown = If(onBend, shownBends, shownFlanges)
                    If Not shown.Remove(picked) Then shown.Add(picked)
                    Invalidate()
                    RaiseEvent RowPicked(picked)
                End If
            End If
        End If
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        viewZoom = Math.Max(0.2, Math.Min(20, viewZoom * Math.Pow(1.1, e.Delta / 120.0)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        MyBase.OnMouseDoubleClick(e)
        SetView(-35, 25)
    End Sub
End Class

Friend Class BendFlatCanvas
    Inherits Control

    Private shownResult As FlatResult
    Private shownPattern As FlatPattern
    Private patternCaption As String
    Private directionUnknown As Boolean
    Private markingsVisible As Boolean = True
    Private stripWidthMm As Double
    Private pickedBend As Integer = -1
    Private rowForLine As Func(Of FlatBendLine, Integer)
    Private ReadOnly markedHoles As New HashSet(Of Integer)

    ' 1.13.55 (kasutaja 21.12.2026: "saaks käsitsi mõõta nagu punased jooned ja kannab juurde mõõdud; serv → painde joon → keskel →
    ' teine painde joon"). Mõõtahel: kõik paindejooned paralleelsed → mõõdud servast esimese jooneni, joonte vahel ja viimasest servani
    ' (laotuse all, ristpainetel paremal). "Mõõda": kaks klõpsu = mõõtjoon punasega (kaugus, ΔX, ΔY); punkt haarab tipu, joone keskkoha,
    ' paindejoone või serva külge. Paremklõps kustutab mõõdud. Geomeetria muutumisel kustuvad mõõdud ise.
    Private ReadOnly measureBox As New CheckBox With {.Text = "Mõõda", .Appearance = Appearance.Button, .AutoSize = True,
        .AccessibleName = "Mõõda lahtilaotusel"}
    Private ReadOnly measures As New List(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
    Private hasPending As Boolean
    Private pendingX, pendingY As Double
    Private hasHover As Boolean
    Private hoverX, hoverY As Double
    Private hoverSnapped As Boolean
    Private geometryKey As String = ""
    Private ReadOnly dimensionColor As Color = Color.FromArgb(70, 84, 104)
    Private ReadOnly measureColor As Color = Color.FromArgb(214, 40, 40)

    Public Event RowPicked(rowIndex As Integer)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.White
        Controls.Add(measureBox)
        SetUpMarking()
        AddHandler measureBox.CheckedChanged,
            Sub()
                hasPending = False
                hasHover = False
                If Not measureBox.Checked Then measures.Clear()
                Cursor = If(measureBox.Checked, Cursors.Cross, Cursors.Default)
                Invalidate()
            End Sub
    End Sub

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        measureBox.Location = New Point(Math.Max(0, ClientSize.Width - measureBox.Width - 8), 3)
        markBox.Location = New Point(Math.Max(0, measureBox.Left - markBox.Width - 6), 3)
    End Sub
    ' ---- 1.13.64 (kasutaja 21.12.2026: "vastates võiks üleval olla tööriist märgi: saaksin teavitada, et need 3 ava venivad välja") ----
    ' Nupp "Märgi" (Mõõda kõrval): hiirega lohistades punane ring/ovaal ümber koha, siis küsitakse märkust (võib jätta tühjaks).
    ' Klõps ilma lohistamata = väike ring. Paremklõps märgil kustutab selle. Märgid jäävad laotusele (ka siis, kui nupp on väljas),
    ' lähevad jagamisel pildiga ja seadistusega kaasa ning saaja näeb neid Painutuses. Uus joonis ja Puhasta kustutavad märgid.
    Friend Class FlatMark
        Public Property X1 As Double
        Public Property Y1 As Double
        Public Property X2 As Double
        Public Property Y2 As Double
        Public Property Note As String = ""
    End Class

    Private ReadOnly markBox As New CheckBox With {.Text = "Märgi", .Appearance = Appearance.Button, .AutoSize = True,
        .AccessibleName = "Märgi koht laotusel (ring ja märkus)"}
    Private ReadOnly markList As New List(Of FlatMark)
    Private markDragging As Boolean
    Private markX0, markY0, markX1, markY1 As Double

    Friend ReadOnly Property DrawingMarks As IReadOnlyList(Of FlatMark)
        Get
            Return markList
        End Get
    End Property

    Friend Sub SetDrawingMarks(items As IEnumerable(Of FlatMark))
        markList.Clear()
        If items IsNot Nothing Then markList.AddRange(items)
        Invalidate()
    End Sub

    Friend Sub ClearDrawingMarks()
        If markList.Count = 0 AndAlso Not markBox.Checked Then Return
        markList.Clear()
        markBox.Checked = False
        Invalidate()
    End Sub

    Private Sub SetUpMarking()
        Controls.Add(markBox)
        AddHandler markBox.CheckedChanged,
            Sub()
                If markBox.Checked AndAlso measureBox.Checked Then measureBox.Checked = False
                markDragging = False
                Cursor = If(markBox.Checked, Cursors.Cross, If(measureBox.Checked, Cursors.Cross, Cursors.Default))
                Invalidate()
            End Sub
        AddHandler measureBox.CheckedChanged, Sub() If measureBox.Checked AndAlso markBox.Checked Then markBox.Checked = False
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If Not markBox.Checked OrElse e.Button <> MouseButtons.Left Then Return
        Dim p = Unproject(e.Location)
        If Double.IsNaN(p.X) Then Return
        markDragging = True
        markX0 = p.X : markY0 = p.Y : markX1 = p.X : markY1 = p.Y
        Capture = True
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        If Not markBox.Checked Then Return
        If e.Button = MouseButtons.Right Then
            ' Paremklõps märgil kustutab selle.
            Dim p = Unproject(e.Location)
            Dim hit = markList.LastOrDefault(Function(m) p.X >= Math.Min(m.X1, m.X2) AndAlso p.X <= Math.Max(m.X1, m.X2) AndAlso
                                                           p.Y >= Math.Min(m.Y1, m.Y2) AndAlso p.Y <= Math.Max(m.Y1, m.Y2))
            If hit IsNot Nothing Then
                markList.Remove(hit)
                Invalidate()
            End If
            Return
        End If
        If Not markDragging OrElse e.Button <> MouseButtons.Left Then Return
        markDragging = False
        Capture = False
        Dim scale = FlatView().Scale
        If scale <= 0 Then Return
        ' Klõps ilma lohistamata: väike ring (12 px raadiusega) klõpsu ümber.
        If Math.Abs(markX1 - markX0) * scale < 6 AndAlso Math.Abs(markY1 - markY0) * scale < 6 Then
            Dim r = 12 * DeviceDpi / 96.0 / scale
            markX0 -= r : markY0 -= r : markX1 = markX0 + 2 * r : markY1 = markY0 + 2 * r
        End If
        Invalidate()
        Dim note = UiMessage.AskText("Märkus selle koha kohta (nt ""3 ava venivad välja""; võib jätta tühjaks):", "Märgi", "")
        markList.Add(New FlatMark With {.X1 = Math.Min(markX0, markX1), .Y1 = Math.Min(markY0, markY1),
                                            .X2 = Math.Max(markX0, markX1), .Y2 = Math.Max(markY0, markY1), .Note = If(note, "").Trim()})
        Invalidate()
    End Sub

    ''' <summary>Shift all hoides mõõdujoon sirgelt: rõhtsalt või püstiselt (kumb suund on suurem).</summary>
    Private Function Straighten(x As Double, y As Double) As (X As Double, Y As Double)
        If Not hasPending OrElse (ModifierKeys And Keys.Shift) <> Keys.Shift Then Return (x, y)
        If Math.Abs(x - pendingX) >= Math.Abs(y - pendingY) Then Return (x, pendingY)
        Return (pendingX, y)
    End Function

    Private Sub PaintMarks(g As Graphics, project As Func(Of Double, Double, PointF))
        If markList.Count = 0 AndAlso Not markDragging AndAlso Not markBox.Checked Then Return
        Using pen As New Pen(measureColor, 2.5F), back As New SolidBrush(Color.FromArgb(235, 255, 244, 244))
            For i = 0 To markList.Count - 1
                Dim m = drawingMarks(i)
                Dim a = project(m.X1, m.Y2), b = project(m.X2, m.Y1)
                Dim box = RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y))
                g.DrawEllipse(pen, box)
                Dim label = (i + 1).ToString() & If(m.Note = "", "", " · " & m.Note)
                Dim size = TextRenderer.MeasureText(g, label, Font)
                Dim at As New Rectangle(CInt(Math.Min(box.Right + 4, ClientSize.Width - size.Width - 2)), CInt(Math.Max(Font.Height + 8, box.Top - size.Height)), size.Width, size.Height)
                g.FillRectangle(back, at)
                TextRenderer.DrawText(g, label, Font, at, measureColor)
            Next
            If markDragging Then
                Using dashed As New Pen(measureColor, 1.5F) With {.DashStyle = DashStyle.Dash}
                    Dim a = project(markX0, markY0), b = project(markX1, markY1)
                    g.DrawEllipse(dashed, RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)))
                End Using
            End If
            If markBox.Checked Then
                TextRenderer.DrawText(g, DxfSorter.UiText.Translate("Märkimine: lohista ümber koha (ring) ja kirjuta märkus; paremklõps märgil kustutab."), Font,
                                      New Rectangle(16, Font.Height + 10, Math.Max(1, ClientSize.Width - 32), Font.Height + 4), measureColor, TextFormatFlags.EndEllipsis)
            End If
        End Using
    End Sub


    Public Sub Display(result As FlatResult, partWidthMm As Double)
        shownResult = result
        stripWidthMm = partWidthMm
        ResetMeasuresIfChanged()
        Invalidate()
    End Sub

    Public Sub DisplayPattern(pattern As FlatPattern, Optional caption As String = "STEP-i lahtilaotus", Optional unknownDirection As Boolean = False,
                              Optional rowForLine As Func(Of FlatBendLine, Integer) = Nothing)
        shownPattern = pattern
        patternCaption = caption
        directionUnknown = unknownDirection
        Me.rowForLine = rowForLine
        markedHoles.Clear()
        ResetMeasuresIfChanged()
        Invalidate()
    End Sub

    ' Ümberarvutus kutsub Display-d iga muudatuse järel: mõõdud kustuvad ainult siis, kui laotuse kuju muutus.
    Private Sub ResetMeasuresIfChanged()
        Dim key As String
        If HasPattern Then
            key = "p" & shownPattern.MinX.ToString("0.###", CultureInfo.InvariantCulture) & "/" & shownPattern.MinY.ToString("0.###", CultureInfo.InvariantCulture) & "/" &
                shownPattern.Width.ToString("0.###", CultureInfo.InvariantCulture) & "/" & shownPattern.Height.ToString("0.###", CultureInfo.InvariantCulture) & "/" &
                shownPattern.BendLines.Count.ToString(CultureInfo.InvariantCulture)
        ElseIf shownResult IsNot Nothing Then
            key = "r" & shownResult.FlatLength.ToString("0.###", CultureInfo.InvariantCulture) & "/" & stripWidthMm.ToString("0.###", CultureInfo.InvariantCulture) & "/" &
                String.Join(";", Enumerable.Range(0, shownResult.BendCount).Select(Function(i) shownResult.BendLines(i).ToString("0.###", CultureInfo.InvariantCulture)))
        Else
            key = ""
        End If
        If key = geometryKey Then Return
        geometryKey = key
        measures.Clear()
        hasPending = False
    End Sub

    ''' <summary>Avad (indeks FlatPattern.Holes-is), mis on paindele liiga lähedal: joonistatakse punaselt.</summary>
    Public Sub MarkHoles(indices As IEnumerable(Of Integer))
        markedHoles.Clear()
        If indices IsNot Nothing Then markedHoles.UnionWith(indices)
        Invalidate()
    End Sub

    Friend ReadOnly Property MarkedHoleCount As Integer
        Get
            Return markedHoles.Count
        End Get
    End Property

    Public Sub ShowMarkings(value As Boolean)
        markingsVisible = value
        Invalidate()
    End Sub

    Public Sub Highlight(bendIndex As Integer)
        If pickedBend = bendIndex Then Return
        pickedBend = bendIndex
        Invalidate()
    End Sub

    Friend ReadOnly Property SelectedBend As Integer
        Get
            Return pickedBend
        End Get
    End Property

    Private ReadOnly Property HasPattern As Boolean
        Get
            Return shownPattern IsNot Nothing AndAlso shownPattern.Contours.Count > 0
        End Get
    End Property

    Private ReadOnly Property ShapeMinX As Double
        Get
            Return If(HasPattern, shownPattern.MinX, 0)
        End Get
    End Property

    Private ReadOnly Property ShapeMinY As Double
        Get
            Return If(HasPattern, shownPattern.MinY, 0)
        End Get
    End Property

    Private ReadOnly Property ShapeWidth As Double
        Get
            Return If(HasPattern, shownPattern.Width, If(shownResult?.FlatLength, 0))
        End Get
    End Property

    Private ReadOnly Property ShapeHeight As Double
        Get
            Return If(HasPattern, shownPattern.Height, Math.Max(1, stripWidthMm))
        End Get
    End Property

    ''' <summary>Mõõtahel: Horizontal = paindejooned püstised, positsioonid X-teljel (servast servani); muidu Y-teljel. Nothing = paralleelseid jooni ei ole.</summary>
    Private Function DimensionChain() As (Horizontal As Boolean, Positions As List(Of Double))?
        If ShapeWidth <= 0 OrElse ShapeHeight <= 0 Then Return Nothing
        Dim lines = VisibleBends().Select(Function(item) item.Bend).Where(Function(line) line.Length > 0.01).ToList()
        If lines.Count = 0 Then Return Nothing
        Dim vertical = lines.All(Function(line) Math.Abs(line.X2 - line.X1) <= 0.01 * line.Length + 0.01)
        Dim horizontal = lines.All(Function(line) Math.Abs(line.Y2 - line.Y1) <= 0.01 * line.Length + 0.01)
        If Not vertical AndAlso Not horizontal Then Return Nothing
        Dim low = If(vertical, ShapeMinX, ShapeMinY)
        Dim high = low + If(vertical, ShapeWidth, ShapeHeight)
        Dim positions As New List(Of Double) From {low}
        For Each value In lines.Select(Function(line) If(vertical, (line.X1 + line.X2) / 2, (line.Y1 + line.Y2) / 2)).OrderBy(Function(v) v)
            If value <= low + 0.05 OrElse value >= high - 0.05 OrElse value - positions(positions.Count - 1) < 0.05 Then Continue For
            positions.Add(value)
        Next
        positions.Add(high)
        Return (vertical, positions)
    End Function

    Private Shared Function MmText(value As Double) As String
        Return value.ToString("0.##", CultureInfo.CurrentCulture)
    End Function

    ' Vaate mõõtkava ja nihe: sama joonistamiseks, klõpsu tabamiseks ja klõpsu tagasiarvutuseks.
    Private ReadOnly Property CompactFlat As Boolean
        Get
            Return ClientSize.Height < Math.Max(145, 5 * Font.Height + 42)
        End Get
    End Property

    Private Function FlatView() As (Scale As Double, Left As Double, Bottom As Double)
        Dim width = ShapeWidth, height = ShapeHeight
        Dim top = If(CompactFlat, 5, Font.Height + 13)
        Dim chain = If(CompactFlat, Nothing, DimensionChain())
        Dim bottomReserve = 0, rightReserve = 0
        If chain.HasValue Then
            If chain.Value.Horizontal Then
                bottomReserve = 2 * (Font.Height + 2) + 14
            Else
                Dim widest = 0
                For i = 1 To chain.Value.Positions.Count - 1
                    widest = Math.Max(widest, TextRenderer.MeasureText(MmText(chain.Value.Positions(i) - chain.Value.Positions(i - 1)), Font).Width)
                Next
                rightReserve = widest + 26
            End If
        End If
        Dim areaWidth = ClientSize.Width - 40 - rightReserve, areaHeight = ClientSize.Height - top - 12 - bottomReserve
        If areaWidth <= 10 OrElse areaHeight <= 10 OrElse width <= 0 OrElse height <= 0 Then Return (0.0, 0.0, 0.0)
        Dim scale = Math.Min(areaWidth / width, areaHeight / height)
        Dim left = (ClientSize.Width - rightReserve - width * scale) / 2
        Dim bottom = top + (areaHeight + height * scale) / 2
        Return (scale, left, bottom)
    End Function

    Private Function ProjectFlat() As Func(Of Double, Double, PointF)
        Dim view = FlatView()
        If view.Scale <= 0 Then Return Nothing
        Dim originX = ShapeMinX, originY = ShapeMinY
        Return Function(x, y) New PointF(CSng(view.Left + (x - originX) * view.Scale), CSng(view.Bottom - (y - originY) * view.Scale))
    End Function

    Private Function Unproject(point As Point) As (X As Double, Y As Double)
        Dim view = FlatView()
        If view.Scale <= 0 Then Return (Double.NaN, Double.NaN)
        Return (ShapeMinX + (point.X - view.Left) / view.Scale, ShapeMinY + (view.Bottom - point.Y) / view.Scale)
    End Function

    Private Iterator Function VisibleBends() As IEnumerable(Of (Bend As FlatBendLine, Row As Integer))
        If HasPattern Then
            If Not markingsVisible AndAlso Not directionUnknown Then Return
            For Each bend In If(directionUnknown, shownPattern.BendLines.AsEnumerable(), shownPattern.MarkingLines)
                Yield (bend, If(rowForLine Is Nothing, bend.BendIndex, rowForLine(bend)))
            Next
        ElseIf shownResult IsNot Nothing AndAlso markingsVisible Then
            For i = 0 To shownResult.BendCount - 1
                Dim x = shownResult.BendLines(i)
                Yield (New FlatBendLine With {.X1 = x, .X2 = x, .Y2 = Math.Max(1, stripWidthMm), .Up = shownResult.Ups(i)}, i)
            Next
        End If
    End Function

    ' Mõõtmise haardepunktid: servade ja paindejoonte lõigud (mudeli mm).
    Private Iterator Function SnapSegments() As IEnumerable(Of (X1 As Double, Y1 As Double, X2 As Double, Y2 As Double))
        If HasPattern Then
            For Each contour In shownPattern.Contours.Concat(shownPattern.Holes)
                Dim points = contour.ToPoints(0.05)
                For i = 0 To points.Count - 1
                    Dim a = points(i), b = points((i + 1) Mod points.Count)
                    Yield (a.X, a.Y, b.X, b.Y)
                Next
            Next
            For Each line In shownPattern.BendLines
                Yield (line.X1, line.Y1, line.X2, line.Y2)
            Next
        ElseIf shownResult IsNot Nothing Then
            Dim w = shownResult.FlatLength, h = Math.Max(1, stripWidthMm)
            Yield (0.0, 0.0, w, 0.0) : Yield (w, 0.0, w, h) : Yield (w, h, 0.0, h) : Yield (0.0, h, 0.0, 0.0)
            For i = 0 To shownResult.BendCount - 1
                Yield (shownResult.BendLines(i), 0.0, shownResult.BendLines(i), h)
            Next
        End If
    End Function

    ''' <summary>Klõpsu punkt mudelis: tipp või lõigu keskkoht (eelistatud), siis lähim punkt servas või paindejoonel, muidu klõpsu koht.</summary>
    Private Function SnapPoint(location As Point) As (X As Double, Y As Double, Snapped As Boolean)
        Dim raw = Unproject(location)
        If Double.IsNaN(raw.X) Then Return (Double.NaN, Double.NaN, False)
        Dim scale = FlatView().Scale
        Dim reach = 10 * DeviceDpi / 96.0 / scale
        Dim bestPoint = (X:=raw.X, Y:=raw.Y), bestPointGap = reach * reach
        Dim bestEdge = (X:=raw.X, Y:=raw.Y), bestEdgeGap = reach * reach
        Dim foundPoint = False, foundEdge = False
        For Each segment In SnapSegments()
            For Each candidate In {(X:=segment.X1, Y:=segment.Y1), (X:=segment.X2, Y:=segment.Y2), (X:=(segment.X1 + segment.X2) / 2, Y:=(segment.Y1 + segment.Y2) / 2)}
                Dim gap = (candidate.X - raw.X) ^ 2 + (candidate.Y - raw.Y) ^ 2
                If gap < bestPointGap Then bestPoint = candidate : bestPointGap = gap : foundPoint = True
            Next
            Dim dx = segment.X2 - segment.X1, dy = segment.Y2 - segment.Y1
            Dim length = dx * dx + dy * dy
            If length <= 0 Then Continue For
            Dim t = Math.Clamp(((raw.X - segment.X1) * dx + (raw.Y - segment.Y1) * dy) / length, 0, 1)
            Dim foot = (X:=segment.X1 + t * dx, Y:=segment.Y1 + t * dy)
            Dim edgeGap = (foot.X - raw.X) ^ 2 + (foot.Y - raw.Y) ^ 2
            If edgeGap < bestEdgeGap Then bestEdge = foot : bestEdgeGap = edgeGap : foundEdge = True
        Next
        If foundPoint Then Return (bestPoint.X, bestPoint.Y, True)
        If foundEdge Then Return (bestEdge.X, bestEdge.Y, True)
        Return (raw.X, raw.Y, False)
    End Function

    Friend Function PickBend(point As Point) As Integer
        Dim project = ProjectFlat()
        If project Is Nothing Then Return -1
        Dim best = -1, distance = (9 * DeviceDpi / 96.0) ^ 2
        For Each item In VisibleBends()
            If item.Row < 0 Then Continue For
            Dim a = project(item.Bend.X1, item.Bend.Y1), b = project(item.Bend.X2, item.Bend.Y2)
            Dim dx = CDbl(b.X - a.X), dy = CDbl(b.Y - a.Y)
            Dim length = dx * dx + dy * dy
            If length = 0 Then Continue For
            Dim t = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1)
            Dim gap = (point.X - a.X - t * dx) ^ 2 + (point.Y - a.Y - t * dy) ^ 2
            If gap < distance Then
                best = item.Row
                distance = gap
            End If
        Next
        Return best
    End Function

    Friend Sub CheckBendClick(line As FlatBendLine, expected As Integer)
        Dim project = ProjectFlat()
        If project Is Nothing Then Throw New InvalidOperationException("Laotuse klõpsutesti vaate suurus on " & ClientSize.ToString() & ".")
        Dim clickPoint = Point.Round(project((line.X1 + line.X2) / 2, (line.Y1 + line.Y2) / 2))
        If PickBend(clickPoint) <> expected Then Throw New InvalidOperationException("Laotuse lõigult ei leitud õiget painet.")
        OnMouseClick(New MouseEventArgs(MouseButtons.Left, 1, clickPoint.X, clickPoint.Y, 0))
    End Sub

    ''' <summary>Smoke-test: mõõtmine kahe paindejoone vahel annab joonte kauguse; tagastab probleemi või Nothing.</summary>
    Friend Function CheckMeasureClick() As String
        Dim chain = DimensionChain()
        If Not chain.HasValue OrElse chain.Value.Positions.Count < 3 Then Return Nothing
        Dim project = ProjectFlat()
        If project Is Nothing Then Return "Laotuse mõõtmise test: vaade on liiga väike."
        Dim positions = chain.Value.Positions
        Dim middle = If(chain.Value.Horizontal, ShapeMinY + ShapeHeight / 2, ShapeMinX + ShapeWidth / 2)
        Dim first = If(chain.Value.Horizontal, project(positions(0), middle), project(middle, positions(0)))
        Dim second = If(chain.Value.Horizontal, project(positions(1), middle), project(middle, positions(1)))
        measureBox.Checked = True
        OnMouseClick(New MouseEventArgs(MouseButtons.Left, 1, CInt(Math.Round(first.X)), CInt(Math.Round(first.Y)), 0))
        OnMouseClick(New MouseEventArgs(MouseButtons.Left, 1, CInt(Math.Round(second.X)), CInt(Math.Round(second.Y)), 0))
        Dim problem As String = Nothing
        If measures.Count <> 1 Then
            problem = "Laotuse mõõtmine: kahe klõpsuga ei tekkinud mõõtu."
        Else
            Dim m = measures(0)
            Dim length = Math.Sqrt((m.X2 - m.X1) ^ 2 + (m.Y2 - m.Y1) ^ 2)
            Dim expected = positions(1) - positions(0)
            If Math.Abs(length - expected) > Math.Max(0.5, expected * 0.01) Then problem = "Laotuse mõõtmine: serv → P1 " & MmText(length) & " mm, mõõtahelas " & MmText(expected) & " mm."
        End If
        measureBox.Checked = False
        Return problem
    End Function

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        If markBox.Checked Then Return
        If measureBox.Checked Then
            If e.Button = MouseButtons.Right Then
                measures.Clear()
                hasPending = False
                Invalidate()
                Return
            End If
            If e.Button <> MouseButtons.Left Then Return
            Dim point = SnapPoint(e.Location)
            If Double.IsNaN(point.X) Then Return
            If Not hasPending Then
                pendingX = point.X : pendingY = point.Y : hasPending = True
            Else
                Dim straight = Straighten(point.X, point.Y)
                measures.Add((pendingX, pendingY, straight.X, straight.Y))
                hasPending = False
            End If
            Invalidate()
            Return
        End If
        If e.Button <> MouseButtons.Left Then Return
        Dim index = PickBend(e.Location)
        If index >= 0 Then RaiseEvent RowPicked(index)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If markDragging Then
            Dim p = Unproject(e.Location)
            If Not Double.IsNaN(p.X) Then
                markX1 = p.X : markY1 = p.Y
                Invalidate()
            End If
            Return
        End If
        If Not measureBox.Checked Then Return
        Dim point = SnapPoint(e.Location)
        hasHover = Not Double.IsNaN(point.X)
        Dim straight = Straighten(point.X, point.Y)
        hoverX = straight.X : hoverY = straight.Y : hoverSnapped = point.Snapped
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If hasHover Then
            hasHover = False
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim project = ProjectFlat()
        If project Is Nothing Then Return
        Dim caption = If(HasPattern, patternCaption & " · " & shownPattern.Width.ToString("0.##") & " × " & shownPattern.Height.ToString("0.##"),
                         "Lahtilaotus · " & If(shownResult?.FlatLength, 0).ToString("0.##") & " × " & stripWidthMm.ToString("0.##")) & " mm"
        If Not CompactFlat Then
            TextRenderer.DrawText(g, caption, Font, New Rectangle(16, 5, Math.Max(1, markBox.Left - 24), Font.Height + 8),
                                  Color.FromArgb(32, 54, 80), TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter)
        End If
        Using outline As New Pen(Color.FromArgb(46, 63, 83), 1.5F),
              upPen As New Pen(Color.Firebrick, 1.7F), downPen As New Pen(Color.RoyalBlue, 1.7F) With {.DashStyle = DashStyle.Dash},
              rolledPen As New Pen(Color.DarkOrange, 1.6F) With {.DashStyle = DashStyle.Dot}, unknownPen As New Pen(Color.ForestGreen, 1.6F),
              selectedPen As New Pen(Color.FromArgb(60, 190, 100), 5.0F), holePen As New Pen(Color.Red, 2.5F)
            If HasPattern Then
                For Each contour In shownPattern.Contours
                    Dim points = contour.ToPoints(0.05).Select(Function(v) project(v.X, v.Y)).ToArray()
                    If points.Length >= 3 Then g.DrawPolygon(outline, points)
                Next
                For holeIndex = 0 To shownPattern.Holes.Count - 1
                    Dim points = shownPattern.Holes(holeIndex).ToPoints(0.05).Select(Function(v) project(v.X, v.Y)).ToArray()
                    If points.Length >= 3 Then g.DrawPolygon(If(markedHoles.Contains(holeIndex), holePen, outline), points)
                Next
            Else
                Dim a = project(0, Math.Max(1, stripWidthMm)), b = project(shownResult.FlatLength, 0)
                g.DrawRectangle(outline, a.X, a.Y, b.X - a.X, b.Y - a.Y)
            End If
            Dim labels As New List(Of (Bend As FlatBendLine, Row As Integer, A As PointF, B As PointF))
            For Each item In VisibleBends()
                Dim a = project(item.Bend.X1, item.Bend.Y1), b = project(item.Bend.X2, item.Bend.Y2)
                If item.Row >= 0 AndAlso item.Row = pickedBend Then g.DrawLine(selectedPen, a, b)
                g.DrawLine(If(directionUnknown, unknownPen, If(item.Bend.IsRolled, rolledPen, If(item.Bend.Up, upPen, downPen))), a, b)
                If Not CompactFlat AndAlso item.Row >= 0 Then labels.Add((item.Bend, item.Row, a, b))
            Next
            Dim used As New List(Of Rectangle)
            For Each group In labels.GroupBy(Function(item) item.Row).OrderByDescending(Function(items) items.Key = pickedBend)
                Dim item = group.OrderByDescending(Function(entry) entry.Bend.Length).First()
                Dim label = "P" & (item.Row + 1).ToString()
                If Not directionUnknown Then label &= If(item.Bend.Up, " ↑", " ↓")
                Dim size = TextRenderer.MeasureText(g, label, Font)
                Dim x = CInt((item.A.X + item.B.X - size.Width) / 2)
                Dim y = CInt(Math.Min(item.A.Y, item.B.Y)) - size.Height - 2
                Dim bounds As New Rectangle(Math.Clamp(x, 2, Math.Max(2, ClientSize.Width - size.Width - 2)),
                                            Math.Clamp(y, Font.Height + 8, Math.Max(Font.Height + 8, ClientSize.Height - size.Height - 2)), size.Width, size.Height)
                If used.Any(Function(box) box.IntersectsWith(bounds)) Then Continue For
                used.Add(bounds)
                Dim active = item.Row = pickedBend
                TextRenderer.DrawText(g, label, Font, bounds, If(active, Bend3DCanvas.PickedInk, Color.FromArgb(32, 54, 80)),
                                      If(active, Color.FromArgb(224, 245, 232), BackColor), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Next
        End Using
        If Not CompactFlat Then PaintChain(g, project)
        PaintMeasures(g, project)
        PaintMarks(g, project)
    End Sub

    ' Mõõtahel: abijooned laotuse servast, mõõtjoon kaldkriipsudega, mõõt keskel; kitsas vahe läheb teisele reale.
    Private Sub PaintChain(g As Graphics, project As Func(Of Double, Double, PointF))
        Dim chain = DimensionChain()
        If Not chain.HasValue Then Return
        Dim positions = chain.Value.Positions
        Dim row = Font.Height + 2
        Using pen As New Pen(dimensionColor, 1.0F), helper As New Pen(Color.FromArgb(150, dimensionColor), 1.0F) With {.DashStyle = DashStyle.Dot}
            If chain.Value.Horizontal Then
                Dim edge = project(ShapeMinX, ShapeMinY).Y
                Dim lineY = edge + 12
                Dim ticks = positions.Select(Function(x) project(x, ShapeMinY).X).ToList()
                For Each x In ticks
                    g.DrawLine(helper, x, edge + 2, x, lineY + 5)
                    g.DrawLine(pen, x - 4, lineY + 4, x + 4, lineY - 4)
                Next
                g.DrawLine(pen, ticks(0), lineY, ticks(ticks.Count - 1), lineY)
                Dim lastRight = {Integer.MinValue, Integer.MinValue}
                For i = 1 To positions.Count - 1
                    Dim text = MmText(positions(i) - positions(i - 1))
                    Dim size = TextRenderer.MeasureText(g, text, Font)
                    Dim centre = (ticks(i - 1) + ticks(i)) / 2
                    Dim left = CInt(centre - size.Width / 2)
                    Dim level = If(left > lastRight(0) + 4 AndAlso size.Width + 6 <= ticks(i) - ticks(i - 1), 0, If(left > lastRight(1) + 4, 1, 0))
                    Dim bounds As New Rectangle(left, CInt(lineY + 3 + level * row), size.Width, size.Height)
                    TextRenderer.DrawText(g, text, Font, bounds, dimensionColor, BackColor, TextFormatFlags.HorizontalCenter)
                    lastRight(level) = bounds.Right
                Next
            Else
                Dim edge = project(ShapeMinX + ShapeWidth, ShapeMinY).X
                Dim lineX = edge + 12
                Dim ticks = positions.Select(Function(y) project(ShapeMinX + ShapeWidth, y).Y).ToList()
                For Each y In ticks
                    g.DrawLine(helper, edge + 2, y, lineX + 5, y)
                    g.DrawLine(pen, lineX - 4, y + 4, lineX + 4, y - 4)
                Next
                g.DrawLine(pen, lineX, ticks(0), lineX, ticks(ticks.Count - 1))
                For i = 1 To positions.Count - 1
                    Dim text = MmText(positions(i) - positions(i - 1))
                    Dim size = TextRenderer.MeasureText(g, text, Font)
                    Dim centre = (ticks(i - 1) + ticks(i)) / 2
                    TextRenderer.DrawText(g, text, Font, New Rectangle(CInt(lineX + 6), CInt(centre - size.Height / 2), size.Width, size.Height), dimensionColor, BackColor)
                Next
            End If
        End Using
    End Sub

    Private Sub PaintMeasures(g As Graphics, project As Func(Of Double, Double, PointF))
        If Not measureBox.Checked Then Return
        Using pen As New Pen(measureColor, 2.0F), thin As New Pen(Color.FromArgb(160, measureColor), 1.0F) With {.DashStyle = DashStyle.Dash},
              mark As New SolidBrush(measureColor)
            For Each m In measures
                Dim a = project(m.X1, m.Y1), b = project(m.X2, m.Y2)
                g.DrawLine(pen, a, b)
                g.FillEllipse(mark, a.X - 3, a.Y - 3, 6, 6)
                g.FillEllipse(mark, b.X - 3, b.Y - 3, 6, 6)
                Dim dx = m.X2 - m.X1, dy = m.Y2 - m.Y1
                Dim text = MmText(Math.Sqrt(dx * dx + dy * dy)) & " mm"
                If Math.Abs(dx) > 0.01 AndAlso Math.Abs(dy) > 0.01 Then text &= "  (ΔX " & MmText(Math.Abs(dx)) & ", ΔY " & MmText(Math.Abs(dy)) & ")"
                Dim size = TextRenderer.MeasureText(g, text, Font)
                Dim centre = New PointF((a.X + b.X) / 2, (a.Y + b.Y) / 2)
                Dim bounds As New Rectangle(CInt(centre.X - size.Width / 2), CInt(centre.Y - size.Height - 4), size.Width, size.Height)
                bounds.X = Math.Clamp(bounds.X, 2, Math.Max(2, ClientSize.Width - size.Width - 2))
                bounds.Y = Math.Clamp(bounds.Y, Font.Height + 8, Math.Max(Font.Height + 8, ClientSize.Height - size.Height - 2))
                TextRenderer.DrawText(g, text, Font, bounds, measureColor, Color.FromArgb(255, 244, 244))
            Next
            If hasPending Then
                Dim a = project(pendingX, pendingY)
                g.FillEllipse(mark, a.X - 3, a.Y - 3, 6, 6)
                If hasHover Then g.DrawLine(thin, a, project(hoverX, hoverY))
            End If
            If hasHover Then
                Dim h = project(hoverX, hoverY)
                g.DrawEllipse(If(hoverSnapped, pen, thin), h.X - 5, h.Y - 5, 10, 10)
            End If
            Dim hint = If(hasPending, "Klõpsa teine punkt (Shift = sirge joon, paremklõps kustutab mõõdud).",
                          If(measures.Count = 0, "Mõõtmine: klõpsa esimene punkt (tipp, serv, paindejoon või selle keskkoht).", "Klõpsa uus punkt või paremklõps kustutab mõõdud."))
            TextRenderer.DrawText(g, DxfSorter.UiText.Translate(hint), Font, New Rectangle(16, Font.Height + 10, Math.Max(1, ClientSize.Width - 32), Font.Height + 4), measureColor, TextFormatFlags.EndEllipsis)
        End Using
    End Sub
End Class
