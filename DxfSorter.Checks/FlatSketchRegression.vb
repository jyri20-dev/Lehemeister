Imports System.IO
Imports DxfSorter.Bending

''' <summary>Joonestus (1.22.0): lahtilaotus pealtvaates – plaat, neli paindejoont ja nurga töötlus igas ristumiskohas.
''' Kontrollib nurga lõikekujude pindala (sälk, ruut, ümar auk, kinnine nurk), kaari kontuuris, painutatud tahkist ning seda,
''' et salvestatud DXF (paindejoonte kihiga) loetakse samade painetega tagasi.</summary>
Friend Module FlatSketchRegression
    Private Function Tray(relief As SketchRelief, Optional size As Double = 0) As FlatSketch
        Dim sketch As New FlatSketch With {.Name = "kandik", .Thickness = 3, .DefaultRelief = relief}
        sketch.SetRectangle(289, 289)
        For Each line In {(0.0, 28.0, 289.0, 28.0), (0.0, 261.0, 289.0, 261.0), (28.0, 0.0, 28.0, 289.0), (261.0, 0.0, 261.0, 289.0)}
            sketch.Bends.Add(New SketchBend With {.X1 = line.Item1, .Y1 = line.Item2, .X2 = line.Item3, .Y2 = line.Item4, .Angle = 90, .Up = False, .Radius = 5})
        Next
        sketch.RefreshCorners()
        For Each corner In sketch.Corners
            corner.Size = size
        Next
        Return sketch
    End Function

    Private Function AreaOf(blank As FlatBlank) As Double
        ' Kontuuri pindala: sirged kingapaela valemiga, kaare segment eraldi.
        Dim sum = 0.0
        For Each s In blank.Contour
            sum += (s.X1 * s.Y2 - s.X2 * s.Y1) / 2
            If s.IsArc Then
                Dim sweep = s.A1 - s.A0
                While sweep <= 0 : sweep += 2 * Math.PI : End While
                Dim cap = s.R * s.R / 2 * (sweep - Math.Sin(sweep))
                Dim forward = Math.Abs(s.CX + s.R * Math.Cos(s.A0) - s.X1) < 0.001 AndAlso Math.Abs(s.CY + s.R * Math.Sin(s.A0) - s.Y1) < 0.001
                sum += If(forward, cap, -cap)
            End If
        Next
        Return Math.Abs(sum)
    End Function

    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Joonestus-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim full = 289.0 * 289.0
            Dim plain = Tray(SketchRelief.Keep)
            If plain.Corners.Count <> 4 Then Throw New Exception("Nelja paindejoonega plaadil peab olema 4 nurka, on " & plain.Corners.Count)
            Dim kept = plain.Build()
            If kept.Problem <> "" OrElse Math.Abs(AreaOf(kept.Blank) - full) > 0.01 OrElse kept.Marks.Count <> 4 Then Throw New Exception("Muutmata nurgad: plaat jääb terveks ja 4 painet. " & kept.Problem)

            Dim notch = Tray(SketchRelief.Notch).Build()
            If notch.Problem <> "" OrElse Math.Abs(AreaOf(notch.Blank) - (full - 4 * 28 * 28)) > 0.01 OrElse notch.Blank.Contour.Count <> 12 Then
                Throw New Exception("Sälk: pindala " & AreaOf(notch.Blank) & ", lõike " & If(notch.Blank Is Nothing, -1, notch.Blank.Contour.Count) & ". " & notch.Problem)
            End If
            If notch.Marks.Any(Function(m) Math.Abs(m.Length - 233) > 0.01) Then Throw New Exception("Sälguga plaadil on paindejoone pikkus 233 (sälgust sälguni).")

            Dim square = Tray(SketchRelief.Square, 10).Build()
            If square.Problem <> "" OrElse Math.Abs(AreaOf(square.Blank) - (full - 4 * (28 * 28 + 75))) > 0.01 Then Throw New Exception("Ruut 10: pindala " & AreaOf(square.Blank) & ". " & square.Problem)

            Dim round = Tray(SketchRelief.Round, 10).Build()
            Dim roundArcs = round.Blank.Contour.Where(Function(s) s.IsArc).ToList()
            If round.Problem <> "" OrElse roundArcs.Count <> 4 OrElse roundArcs.Any(Function(s) Math.Abs(s.R - 5) > 0.0001) OrElse
                Math.Abs(AreaOf(round.Blank) - (full - 4 * (28 * 28 + 0.75 * Math.PI * 25))) > 0.05 Then
                Throw New Exception("Ümar auk Ø10: kaari " & roundArcs.Count & ", pindala " & AreaOf(round.Blank) & " (ootus " & (full - 4 * (28 * 28 + 0.75 * Math.PI * 25)) & "). " & round.Problem)
            End If

            Dim closedSketch = Tray(SketchRelief.Closed)
            Dim closed = closedSketch.Build()
            Dim zone = closedSketch.HalfZone(closedSketch.Bends(0))
            Dim tips = closed.Blank.Contour.Where(Function(s) s.IsArc).ToList()
            Dim closedArea = AreaOf(closed.Blank)
            If closed.Problem <> "" OrElse tips.Count <> 4 OrElse tips.Any(Function(s) Math.Abs(s.R - 0.3) > 0.0001) OrElse
                Not (closedArea < full - 4 * 28 * 28 - 1 AndAlso closedArea > full - 4 * (28 * 28 + 3 * zone * zone)) Then
                Throw New Exception("Kinnine nurk: tipukaari " & tips.Count & ", pindala " & closedArea & ". " & closed.Problem)
            End If

            ' Igast kujust peab saama painutatud tahkise (nurk mudelis lihtsustatud) ja töökoja laotuse.
            For Each relief In {SketchRelief.Notch, SketchRelief.Square, SketchRelief.Round, SketchRelief.Closed}
                Dim built = Tray(relief).Build()
                Dim stepFile = Path.Combine(folder, relief.ToString() & ".step")
                Dim report As New BentSolidReport With {.SimplifyCorners = True}
                If BentSolidStep.Write(stepFile, "kandik", built.Blank.Contour, built.Blank.Holes, built.Marks, 3, report, built.Blank.Cutouts) <= 0 Then
                    Throw New Exception("Nurga kujuga " & relief.ToString() & " peab painutatud tahkis tekkima.")
                End If
            Next

            ' Salvestatud DXF loetakse samade painetega tagasi (paindejoonte kiht, nurk ja raadius tekstist, paksus t=3).
            Dim file = Path.Combine(folder, "kandik.dxf")
            Dim source = Tray(SketchRelief.Round, 10)
            source.Holes.Add(New SketchHole With {.X = 144.5, .Y = 144.5, .Diameter = 20})
            source.Save(file, False)
            Dim sheet = DrawingSheetBends.Read(file)
            If sheet.Blank Is Nothing OrElse sheet.Marks.Count <> 4 OrElse sheet.Marks.Any(Function(m) m.Up OrElse Math.Abs(m.Angle - 90) > 0.001 OrElse Math.Abs(m.Radius - 5) > 0.001) OrElse
                Math.Abs(sheet.Facts.Thickness - 3) > 0.001 OrElse sheet.Blank.Holes.Count <> 1 Then
                Throw New Exception("Salvestatud laotus peab tagasi tulema 4 paindega (alla, 90°, R5), paksusega 3 ja ühe avaga: " & String.Join(" / ", sheet.Notes))
            End If
            Dim again = FlatSketch.FromFile(file)
            If again.Bends.Count <> 4 OrElse again.Corners.Count <> 4 OrElse again.Corners.Any(Function(c) c.Relief <> SketchRelief.Keep) OrElse Math.Abs(again.Thickness - 3) > 0.001 Then
                Throw New Exception("Joonis muutmiseks: 4 painet, 4 muutmata nurka ja paksus 3; on " & again.Bends.Count & " / " & again.Corners.Count)
            End If
            ' Laetud joonisel on sälgud juba sees: ruudu lisamine samasse nurka ei tohi midagi katki teha.
            For Each corner In again.Corners
                corner.Relief = SketchRelief.Square
                corner.Size = 14
            Next
            Dim edited = again.Build()
            If edited.Problem <> "" OrElse Not (AreaOf(edited.Blank) < AreaOf(sheet.Blank) - 4 * 20) Then Throw New Exception("Laetud joonise nurkadesse ruudu lisamine: " & edited.Problem & " pindala " & AreaOf(edited.Blank))
            ' Kasutaja juhtum 23.12.2026 (1.22.0): plaat 300 × 200, t=2, kaks ristuvat painet servast 12 ja 18 mm, raadius määramata.
            ' Painutus teeb laotusest tahkise ja loeb selle tagasi. Väikese siseraadiusega jääb kõrvalääre otsaserv ääre sisepinna taha
            ' lähemale kui paksus: vastaspinna otsing ei tohi selle taha kinni jääda ("Keha ei ole ühtlase paksusega leht").
            For Each relief In {SketchRelief.Square, SketchRelief.Notch, SketchRelief.Round, SketchRelief.Closed}
                For Each radius In {1.0, 2.0, 3.0, 5.0}
                    Dim plate As New FlatSketch With {.Name = "nurk", .Thickness = 2, .DefaultRelief = relief}
                    plate.SetRectangle(300, 200)
                    plate.Bends.Add(New SketchBend With {.X1 = 0, .Y1 = 18, .X2 = 300, .Y2 = 18})
                    plate.Bends.Add(New SketchBend With {.X1 = 12, .Y1 = 0, .X2 = 12, .Y2 = 200})
                    plate.RefreshCorners()
                    Dim plateBuilt = plate.Build()
                    If plateBuilt.Problem <> "" OrElse plateBuilt.UncutCorners <> 0 Then Throw New Exception("Kahe ristuva paindega plaat (" & relief.ToString() & "): " & plateBuilt.Problem)
                    Dim plateFile = Path.Combine(folder, "nurk.dxf")
                    plate.Save(plateFile, True)
                    Dim plateSheet = DrawingSheetBends.Read(plateFile)
                    For Each mark In plateSheet.Marks
                        If Double.IsNaN(mark.Radius) Then mark.Radius = radius
                    Next
                    Dim plateStep = Path.Combine(folder, "nurk.step")
                    BentSolidStep.Write(plateStep, "nurk", plateSheet.Blank.Contour, plateSheet.Blank.Holes, plateSheet.Marks, 2, New BentSolidReport With {.SimplifyCorners = True}, plateSheet.Blank.Cutouts)
                    Dim plateModel = DxfSorter.StepImport.SheetMetalModel.Load(plateStep)
                    If plateModel.Bends.Count <> 2 OrElse Math.Abs(plateModel.Thickness - 2) > 0.01 Then
                        Throw New Exception("Kahe ristuva paindega plaat peab Painutuses avanema 2 paindega ja paksusega 2 (" & relief.ToString() & ", R" & radius.ToString() & "): " & plateModel.Bends.Count.ToString())
                    End If
                Next
            Next
            ' Lahti lõikamata nurk ("Ei muuda" täisnurksel plaadil): öeldakse välja, ise ei lõigata.
            Dim uncut As New FlatSketch With {.Name = "nurk", .Thickness = 2, .DefaultRelief = SketchRelief.Keep}
            uncut.SetRectangle(300, 200)
            uncut.Bends.Add(New SketchBend With {.X1 = 0, .Y1 = 18, .X2 = 300, .Y2 = 18})
            uncut.Bends.Add(New SketchBend With {.X1 = 12, .Y1 = 0, .X2 = 12, .Y2 = 200})
            uncut.RefreshCorners()
            Dim uncutBuilt = uncut.Build()
            If uncutBuilt.UncutCorners <> 1 OrElse Not uncutBuilt.Notes.Any(Function(n) n.Contains("lahti lõikamata")) Then Throw New Exception("Lahti lõikamata nurk peab olema märkuses välja öeldud.")
            ' 1.28.0: suure raadiusega paine, mille tsoon ulatub lehe servani (24.12.2026: kumer plaat, R450 38,16°, tsooni serv jäi 0,65 mm
            ' kaugusele keelte otstest – "Kontuuri silmus jäi lahti"). Plaat 600 × 400, all kaks keelt (40 × 5 mm); paine R200 40° nii, et
            ' tsooni alumine serv on 0,5 mm keelte otstest ülevalpool.
            Dim rollT = 4.0, rollR = 200.0, rollAngle = 40.0
            Dim rollWidth = rollAngle * Math.PI / 180 * (rollR + BentSolidStep.KFactor * rollT)
            Dim rollY = -5 + 0.5 + rollWidth / 2
            Dim outline = {(0.0, 0.0), (100.0, 0.0), (100.0, -5.0), (140.0, -5.0), (140.0, 0.0), (460.0, 0.0), (460.0, -5.0), (500.0, -5.0), (500.0, 0.0), (600.0, 0.0), (600.0, 400.0), (0.0, 400.0)}
            Dim rollContour As New List(Of DrawSegment)
            For i = 0 To outline.Length - 1
                Dim a = outline(i), b = outline((i + 1) Mod outline.Length)
                rollContour.Add(New DrawSegment With {.X1 = a.Item1, .Y1 = a.Item2, .X2 = b.Item1, .Y2 = b.Item2})
            Next
            Dim rollMarks As New List(Of DrawingBendMark) From {New DrawingBendMark With {.X1 = 0, .Y1 = rollY, .X2 = 600, .Y2 = rollY, .Angle = rollAngle, .Up = False, .Radius = rollR, .Length = 600}}
            Dim rollReport As New BentSolidReport With {.SimplifyCorners = True}
            Dim rollFile = Path.Combine(folder, "valts.step")
            BentSolidStep.Write(rollFile, "valts", rollContour, New List(Of FlatBlank.Hole), rollMarks, rollT, rollReport)
            If Not rollReport.Notes.Any(Function(n) n.Contains("lehe servani")) Then Throw New Exception("Lehe servani ulatuv painde tsoon peab olema märkuses välja öeldud.")
            Dim rollModel = DxfSorter.StepImport.SheetMetalModel.Load(rollFile)
            If rollModel.Bends.Count <> 1 OrElse Math.Abs(rollModel.Bends(0).InnerRadius - rollR) > 0.01 OrElse Math.Abs(rollModel.Bends(0).Angle - rollAngle) > 0.3 Then
                Throw New Exception("Lehe servani ulatuv paine R200 40° peab Painutuses avanema ühe paindena: paindeid " & rollModel.Bends.Count.ToString())
            End If
            ' Sama plaat ilma keelteta ja paine keset plaati: tsooni mõlemal poolel on tasane osa, märkust ei tohi tulla.
            Dim plainReport As New BentSolidReport With {.SimplifyCorners = True}
            Dim plainMarks As New List(Of DrawingBendMark) From {New DrawingBendMark With {.X1 = 0, .Y1 = 200, .X2 = 600, .Y2 = 200, .Angle = rollAngle, .Up = False, .Radius = rollR, .Length = 600}}
            BentSolidStep.Write(Path.Combine(folder, "valts2.step"), "valts2", rollContour, New List(Of FlatBlank.Hole), plainMarks, rollT, plainReport)
            If plainReport.Notes.Any(Function(n) n.Contains("lehe servani")) Then Throw New Exception("Keset plaati oleval paindel ei tohi olla lehe servani ulatuva tsooni märkust.")
            ' 1.28.1: kõrv külgserval painde tsooni sees (24.12.2026 ülevaatus: valtsitud plaadi küljel 2,8 mm kõrv; kui tsoon kõrva
            ' kattis, jäi silmus lahti). Plaat 600 × 400, kummalgi küljel 3 × 20 mm kõrv (y 190…210), paine R200 40° keset plaati:
            ' tahkis peab tekkima, avanema ühe paindena ja tagasi lahti laotatuna peavad kõrvad alles olema (pindala sama mis joonisel).
            Dim earOutline = {(0.0, 0.0), (600.0, 0.0), (600.0, 190.0), (603.0, 190.0), (603.0, 210.0), (600.0, 210.0), (600.0, 400.0), (0.0, 400.0), (0.0, 210.0), (-3.0, 210.0), (-3.0, 190.0), (0.0, 190.0)}
            Dim earContour As New List(Of DrawSegment)
            For i = 0 To earOutline.Length - 1
                Dim a = earOutline(i), b = earOutline((i + 1) Mod earOutline.Length)
                earContour.Add(New DrawSegment With {.X1 = a.Item1, .Y1 = a.Item2, .X2 = b.Item1, .Y2 = b.Item2})
            Next
            Dim earFile = Path.Combine(folder, "korv.step")
            BentSolidStep.Write(earFile, "korv", earContour, New List(Of FlatBlank.Hole), plainMarks, rollT, New BentSolidReport With {.SimplifyCorners = True})
            Dim earModel = DxfSorter.StepImport.SheetMetalModel.Load(earFile)
            If earModel.Bends.Count <> 1 OrElse Math.Abs(earModel.Bends(0).Angle - rollAngle) > 0.3 Then
                Throw New Exception("Kõrvaga plaat (kõrv painde tsoonis) peab avanema ühe paindena: paindeid " & earModel.Bends.Count.ToString())
            End If
            Dim earFlat = DxfSorter.StepImport.Unfolder.Unfold(earModel, Function(angle, radius) angle * Math.PI / 180 * (radius + BentSolidStep.KFactor * rollT), Nothing)
            Dim earArea = 0.0
            For Each flatLoop In earFlat.Contours
                Dim points = flatLoop.ToPoints(0.001)
                Dim twice = 0.0
                For i = 0 To points.Count - 1
                    Dim a = points(i), b = points((i + 1) Mod points.Count)
                    twice += a.X * b.Y - b.X * a.Y
                Next
                earArea += Math.Abs(twice) / 2
            Next
            If earFlat.Holes.Count <> 0 OrElse Math.Abs(earArea - (600 * 400 + 2 * 3 * 20)) > 2 Then
                Throw New Exception("Kõrvaga plaat: tagasi lahti laotatud kontuuri pindala peab olema 240120 mm² (kõrvad alles), saadi " & earArea.ToString("0.0", Globalization.CultureInfo.InvariantCulture))
            End If
            ' Kaks kattuva tsooniga painet: teade peab ütlema, mis on valesti (enne ainult "silmus jäi lahti" koos koordinaatidega).
            Dim clash As New List(Of DrawingBendMark) From {
                New DrawingBendMark With {.X1 = 0, .Y1 = 200, .X2 = 600, .Y2 = 200, .Angle = rollAngle, .Up = False, .Radius = rollR, .Length = 600},
                New DrawingBendMark With {.X1 = 0, .Y1 = 240, .X2 = 600, .Y2 = 240, .Angle = 90, .Up = True, .Radius = 4, .Length = 600}}
            Dim clashText = ""
            Try
                BentSolidStep.Write(Path.Combine(folder, "kattuvad.step"), "kattuvad", rollContour, New List(Of FlatBlank.Hole), clash, rollT, New BentSolidReport With {.SimplifyCorners = True})
            Catch ex As InvalidDataException
                clashText = ex.Message
            End Try
            If Not clashText.Contains("kattuvad") OrElse Not clashText.Contains("R200") Then Throw New Exception("Kattuvate tsoonidega painete teade peab nimetama painded ja põhjuse, saadi: " & clashText)
            ' Sälk, mille tipp (200; 838) jääb laia tsooni serva (y = 838,1) sisse: serva taga on kaks eraldi tasast tükki ja lahtiseks
            ' jääv koht ei ole ühegi painde tsoonis. Teade peab siis nimetama lähima painde; kui mudel edaspidi sellise kuju ära
            ' teeb, on seegi õige.
            Dim notchOutline = {(0.0, 0.0), (2400.0, 0.0), (2400.0, 900.0), (200.0, 900.0), (200.0, 838.0), (154.0, 884.0), (-40.0, 690.0), (0.0, 650.0)}
            Dim notchContour As New List(Of DrawSegment)
            For i = 0 To notchOutline.Length - 1
                Dim a = notchOutline(i), b = notchOutline((i + 1) Mod notchOutline.Length)
                notchContour.Add(New DrawSegment With {.X1 = a.Item1, .Y1 = a.Item2, .X2 = b.Item1, .Y2 = b.Item2})
            Next
            Dim notchMarks As New List(Of DrawingBendMark) From {
                New DrawingBendMark With {.X1 = 0, .Y1 = 150, .X2 = 2400, .Y2 = 150, .Angle = 78.5, .Up = False, .Radius = 1000, .Length = 2400},
                New DrawingBendMark With {.X1 = 200, .Y1 = 850, .X2 = 2400, .Y2 = 850, .Angle = 90, .Up = True, .Radius = 8, .Length = 2200}}
            Dim notchText = ""
            Try
                BentSolidStep.Write(Path.Combine(folder, "salk-tsooni-serval.step"), "salk", notchContour, New List(Of FlatBlank.Hole), notchMarks, 10, New BentSolidReport With {.SimplifyCorners = True})
            Catch ex As InvalidDataException
                notchText = ex.Message
            End Try
            If notchText <> "" AndAlso Not notchText.Contains("R1000") Then Throw New Exception("Lahtise silmuse teade peab nimetama lähima painde ka siis, kui koht ei ole ühegi painde tsoonis, saadi: " & notchText)
            ' 1.28.2: Painutusest Joonestusse minev laotus (FlatSketch.BendLayerDxf valmis laotusest, suure tekstiga) peab tulema tagasi
            ' samade painetega – nurk, suund, raadius, joone otsad, ava ja paksus. Nurgata märge kirjutatakse tekstita ja loetakse
            ' tagasi 90°-na koos hoiatusega (Painutus näitab seda otsuse real).
            Dim tripSketch As New FlatSketch With {.Name = "ring", .Thickness = 8, .DefaultRelief = SketchRelief.Keep}
            tripSketch.SetRectangle(600, 400)
            tripSketch.Holes.Add(New SketchHole With {.X = 300, .Y = 250, .Diameter = 40})
            Dim tripBlank = tripSketch.Build().Blank
            If tripBlank Is Nothing Then Throw New Exception("Paindejoonteta plaadist peab tekkima laotus.")
            Dim tripMarks As New List(Of DrawingBendMark) From {
                New DrawingBendMark With {.X1 = 0, .Y1 = 150, .X2 = 600, .Y2 = 150, .Angle = 38.16, .Up = False, .Radius = 450, .Length = 600},
                New DrawingBendMark With {.X1 = 0, .Y1 = 380, .X2 = 600, .Y2 = 380, .Angle = 90, .Up = True, .Radius = 8, .Length = 600},
                New DrawingBendMark With {.X1 = 0, .Y1 = 280, .X2 = 600, .Y2 = 280, .Up = True, .Length = 600}}
            Dim tripDocument = FlatSketch.BendLayerDxf(tripBlank, tripMarks, 8, 12)
            Dim tripTexts = tripDocument.Entities.MTexts.Where(Function(t) t.Value.Contains("°")).ToList()
            If tripTexts.Count <> 2 OrElse tripTexts.Any(Function(t) Math.Abs(t.Height - 12) > 0.001) Then Throw New Exception("Painde tekste peab olema kaks (nurgata märkel ei ole), kõrgus 12 mm.")
            ' Lugeja otsib nurga teksti kuni 10 mm kauguselt joonest: tekst peab olema joone lähedal ka suure kõrguse korral.
            If tripTexts.Any(Function(t) Math.Min(Math.Abs(t.Position.Y - 150), Math.Abs(t.Position.Y - 380)) > 4.001) Then Throw New Exception("Painde tekst peab jääma joonest kuni 4 mm kaugusele.")
            Dim tripFile = Path.Combine(folder, "painutusest-joonestusse.dxf")
            If Not tripDocument.Save(tripFile) Then Throw New Exception("Painutusest Joonestusse minevat laotust ei saanud kirjutada.")
            Dim tripBack = DrawingSheetBends.Read(tripFile)
            If tripBack Is Nothing OrElse tripBack.Blank Is Nothing OrElse tripBack.Marks.Count <> 3 Then Throw New Exception("Tagasi loetud laotusel peab olema kolm painet, saadi " & If(tripBack Is Nothing, "mitte midagi", tripBack.Marks.Count.ToString()))
            Dim tripRolled = tripBack.Marks.Single(Function(m) Math.Abs(m.Y1 - 150) < 0.01)
            Dim tripSharp = tripBack.Marks.Single(Function(m) Math.Abs(m.Y1 - 380) < 0.01)
            Dim tripPlain = tripBack.Marks.Single(Function(m) Math.Abs(m.Y1 - 280) < 0.01)
            If Math.Abs(tripRolled.Angle - 38.16) > 0.001 OrElse tripRolled.Up OrElse Math.Abs(tripRolled.Radius - 450) > 0.001 OrElse Math.Abs(tripRolled.Length - 600) > 0.01 Then Throw New Exception("Valtsitud paine tuli tagasi valesti: " & tripRolled.Angle.ToString() & "° R" & tripRolled.Radius.ToString())
            If Math.Abs(tripSharp.Angle - 90) > 0.001 OrElse Not tripSharp.Up OrElse Math.Abs(tripSharp.Radius - 8) > 0.001 Then Throw New Exception("90° paine tuli tagasi valesti.")
            If Math.Abs(tripPlain.Angle - 90) > 0.001 OrElse Not Double.IsNaN(tripPlain.Radius) OrElse Not tripBack.Notes.Any(Function(note) note.Contains("eeldatud 90°")) Then Throw New Exception("Nurgata paindejoon peab tulema 90°-na koos hoiatusega.")
            If tripBack.Facts Is Nothing OrElse Math.Abs(tripBack.Facts.Thickness - 8) > 0.001 Then Throw New Exception("Paksus 8 mm peab failist tagasi tulema.")
            If tripBack.Blank.Holes.Count <> 1 OrElse Math.Abs(tripBack.Blank.Holes(0).Diameter - 40) > 0.001 Then Throw New Exception("Ava Ø40 peab tagasi tulema.")
            Console.WriteLine("PASS: joonestus: Painutusest Joonestusse minev laotus (paindejoonte kihid, suur tekst) tuleb tagasi samade painete, ava ja paksusega; nurgata joon 90°-na koos hoiatusega")
            Console.WriteLine("PASS: joonestus: suure raadiusega paine, mille tsoon ulatub lehe servani (keeled serval), annab tahkise ja avaneb Painutuses ühe paindena")
            Console.WriteLine("PASS: joonestus: kõrv külgserval painde tsooni sees jääb mudelisse ja lahtilaotusse alles; kattuvate tsoonidega painete teade nimetab painded; tsoonist eemal lahtiseks jäänud silmuse teade nimetab lähima painde")
            Console.WriteLine("PASS: joonestus: plaat nelja paindejoonega, nurga töötlus (sälk, ruut, ümar auk, kinnine nurk), tahkis igast kujust, DXF edasi-tagasi; kahe ristuva paindega plaat avaneb Painutuses (R1–R5), lahti lõikamata nurk öeldakse välja.")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub
End Module
