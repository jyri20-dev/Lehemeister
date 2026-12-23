Imports System.IO
Imports netDxf
Imports netDxf.Blocks
Imports netDxf.Entities
Imports netDxf.Tables
Imports DxfSorter

''' <summary>Tekla Structuresi detailijoonis puhastajas (1.21.0, kasutaja 23.12.2026: puhastamata DWG ja käsitsi puhastatud DXF
''' õppimiseks). Sünteetiline näidis samade plokinimedega: põhivaade (detail ümarnurga, sisejoone ja peitjoonega; ümar ava ja pikiava
''' teljeristidega), mõõdud ja märked plokkidena, teine vaade. Kliendi joonist repos ei ole.</summary>
Module TeklaSheetRegression
    Public Sub Run()
        Dim folder = Path.Combine(Path.GetTempPath(), "Tekla-" & Guid.NewGuid().ToString("N"))
        Directory.CreateDirectory(folder)
        Try
            Dim input = Path.Combine(folder, "detail.dxf")
            If Not Sheet().Save(input) Then Throw New Exception("Tekla näidisjoonise loomine ebaõnnestus.")
            Dim plan = DrawingCleaner.Analyze(input, New CleaningOptions())
            If Not plan.Warnings.Any(Function(w) w.StartsWith("Tekla detailijoonis: alles jäi põhivaate lõikekontuur 100 × 40", StringComparison.Ordinal)) Then
                Throw New Exception("Tekla joonis peab olema ära tuntud: " & String.Join(" / ", plan.Warnings))
            End If
            If Not plan.Warnings.Any(Function(w) w.Contains("eemaldati 1 sisejoont")) Then Throw New Exception("Servast servani sisejoon peab olema eemaldatud ja märkuses.")
            If plan.KeptCount <> 13 Then Throw New Exception("Alles peab jääma 13 objekti (11 joont, kaar, ring), jäi " & plan.KeptCount & ": " & String.Join(" / ", plan.Warnings))
            Dim output = Path.Combine(folder, "puhas.dxf")
            plan.Export(output)
            Dim cleaned = DxfDocument.Load(output)
            cleaned.Entities.ActiveLayout = "Model"
            If cleaned.Entities.Inserts.Any() OrElse cleaned.Entities.Lines.Count() <> 11 OrElse cleaned.Entities.Arcs.Count() <> 1 OrElse cleaned.Entities.Circles.Count() <> 1 Then
                Throw New Exception("Puhastatud failis peab olema 11 joont, 1 kaar ja 1 ring ilma plokkideta; on " & cleaned.Entities.Lines.Count() & " / " &
                                    cleaned.Entities.Arcs.Count() & " / " & cleaned.Entities.Circles.Count() & " / plokke " & cleaned.Entities.Inserts.Count())
            End If
            Dim corner = cleaned.Entities.Arcs.First()
            Dim sweep = ((corner.EndAngle - corner.StartAngle) Mod 360 + 360) Mod 360
            If Math.Abs(sweep - 90) > 0.01 OrElse Math.Abs(corner.Radius - 5) > 0.0001 OrElse Math.Abs(corner.Center.X - 95) > 0.0001 Then
                Throw New Exception("Ümarnurk peab olema üks 90° kaar r5 (lühikesed lõigud liidetud), on " & sweep & "°")
            End If
            If cleaned.Entities.Lines.Any(Function(l) l.Linetype.Name <> "Continuous" AndAlso l.Linetype.Name <> "ByLayer") Then Throw New Exception("Peitjooned peavad olema väljas.")
            If cleaned.Entities.Lines.Any(Function(l) Math.Abs(l.StartPoint.Y - 30) < 0.001 AndAlso Math.Abs(l.EndPoint.Y - 30) < 0.001) Then Throw New Exception("Sisejoon y = 30 peab olema väljas.")
            If cleaned.Entities.Lines.Any(Function(l) l.StartPoint.X > 500 OrElse l.EndPoint.X > 500) Then Throw New Exception("Teine vaade peab olema väljas.")
            ' Vormistuse eemaldamine väljas: joonis jääb nii, nagu on (plokid alles).
            Dim untouched = DrawingCleaner.Analyze(input, New CleaningOptions With {.RemoveSheetDecor = False})
            If untouched.KeptCount <> 10 OrElse untouched.Warnings.Any(Function(w) w.StartsWith("Tekla", StringComparison.Ordinal)) Then
                Throw New Exception("Ilma vormistuse eemaldamiseta peavad kõik 10 plokki alles jääma, jäi " & untouched.KeptCount)
            End If
            ' Tavaline joonis plokiga ei ole Tekla joonis.
            Dim plain As New DxfDocument()
            plain.Entities.Add(New Line(New Vector2(0, 0), New Vector2(50, 0)))
            plain.Entities.Add(New Insert(New Block("Detail-A", New EntityObject() {New Line(New Vector2(0, 0), New Vector2(5, 5))}), New Vector3(10, 10, 0)))
            Dim plainFile = Path.Combine(folder, "tavaline.dxf")
            plain.Save(plainFile)
            If DrawingCleaner.Analyze(plainFile, New CleaningOptions()).Warnings.Any(Function(w) w.StartsWith("Tekla", StringComparison.Ordinal)) Then
                Throw New Exception("Tavaline plokiga joonis ei tohi minna Tekla joonise teed.")
            End If
            Console.WriteLine("PASS: Tekla detailijoonis puhastajas: põhivaate lõikekontuur (ümarnurk üheks kaareks, sisejoon, peitjooned, teljeristid, mõõdud ja teine vaade väljas).")
        Finally
            Try
                Directory.Delete(folder, True)
            Catch ex As IOException
            End Try
        End Try
    End Sub

    Private Function Sheet() As DxfDocument
        Dim doc As New DxfDocument()
        doc.DrawingVariables.InsUnits = Units.DrawingUnits.Millimeters
        Dim rad = Math.PI / 180
        Dim at = Function(angle As Double) New Vector2(95 + 5 * Math.Cos(angle * rad), 35 + 5 * Math.Sin(angle * rad))
        Dim part As New List(Of EntityObject) From {
            New Line(New Vector2(0, 0), New Vector2(100, 0)),
            New Line(New Vector2(100, 0), New Vector2(100, 0)) With {.Linetype = Linetype.Dashed},
            New Line(New Vector2(100, 0), New Vector2(0, 0)),
            New Line(New Vector2(0, 0), New Vector2(100, 0)) With {.Linetype = Linetype.Dashed},
            New Line(New Vector2(100, 0), New Vector2(100, 35)),
            New Line(New Vector2(100, 35), at(18)),
            New Arc(New Vector2(95, 35), 5, 18, 72),
            New Line(at(72), New Vector2(95, 40)),
            New Line(New Vector2(95, 40), New Vector2(0, 40)),
            New Line(New Vector2(0, 40), New Vector2(0, 30)),
            New Line(New Vector2(0, 30), New Vector2(0, 0)),
            New Line(New Vector2(0, 30), New Vector2(100, 30))}
        Dim round As New List(Of EntityObject) From {
            New Circle(New Vector2(20, 15), 4), New Line(New Vector2(12, 15), New Vector2(28, 15)), New Line(New Vector2(20, 7), New Vector2(20, 23))}
        ' Pikiava hulknurgana (kuus joont), tipus nullpikkusega joon ja teljerist, mis ava ei puuduta.
        Dim slotPoints = {New Vector2(50, 12), New Vector2(70, 12), New Vector2(73, 15), New Vector2(70, 18), New Vector2(50, 18), New Vector2(47, 15)}
        Dim slot As New List(Of EntityObject)
        For i = 0 To slotPoints.Length - 1
            slot.Add(New Line(slotPoints(i), slotPoints((i + 1) Mod slotPoints.Length)))
        Next
        slot.Add(New Line(New Vector2(73, 15), New Vector2(73, 15)))
        slot.Add(New Line(New Vector2(52, 15), New Vector2(68, 15)))
        slot.Add(New Line(New Vector2(60, 9), New Vector2(60, 21)))
        Dim dimension As New List(Of EntityObject) From {
            New Line(New Vector2(0, -3), New Vector2(0, -12)), New Line(New Vector2(100, -3), New Vector2(100, -12)), New Line(New Vector2(0, -10), New Vector2(100, -10)),
            New Line(New Vector2(0, -10), New Vector2(3, -9)), New Line(New Vector2(100, -10), New Vector2(97, -9))}
        Dim mark As New List(Of EntityObject) From {New Line(New Vector2(30, 40), New Vector2(40, 50)), New Line(New Vector2(40, 50), New Vector2(60, 50))}
        Dim radius As New List(Of EntityObject) From {New Arc(New Vector2(95, 35), 5, 0, 90), New Line(New Vector2(95, 35), New Vector2(110, 50))}
        Dim side As New List(Of EntityObject) From {
            New Line(New Vector2(1000, 0), New Vector2(1100, 0)), New Line(New Vector2(1100, 0), New Vector2(1100, 8)),
            New Line(New Vector2(1100, 8), New Vector2(1000, 8)), New Line(New Vector2(1000, 8), New Vector2(1000, 0))}
        Dim sideBolt As New List(Of EntityObject) From {New Line(New Vector2(1016, 0), New Vector2(1016, 8)), New Line(New Vector2(1024, 0), New Vector2(1024, 8))}
        Dim add = Sub(name As String, entities As List(Of EntityObject))
                      doc.Entities.Add(New Insert(New Block(name, entities), Vector3.Zero))
                  End Sub
        add("Unknown-100-1 - 5", New List(Of EntityObject) From {New Line(New Vector2(-20, -20), New Vector2(-19, -20))})
        add("Part-100-10 - 5", part)
        add("Bolt-100-11 - 5", round)
        add("Bolt-100-12 - 5", slot)
        add("StraightDimension-100-13 - 5", dimension)
        add("Mark-100-14 - 5", mark)
        add("RadiusDimension-100-15 - 5", radius)
        add("Part-100-20 - 7", side)
        add("Bolt-100-21 - 7", sideBolt)
        add("StraightDimension-100-22 - 7", New List(Of EntityObject) From {New Line(New Vector2(1000, 12), New Vector2(1100, 12))})
        Return doc
    End Function
End Module
