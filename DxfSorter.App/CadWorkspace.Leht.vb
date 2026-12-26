Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports CADability
Imports CADability.GeoObject
Imports DxfSorter.Bending
Imports DxfSorter.Drafting

' 1.40.0 (Jüri 25.12.2026: "3D osa pead korralikult üle vaatama, tee täpselt 1/1 nagu disainer"): lehtdetail 3D mudelis. Detaili kirjeldus
' (SheetPart: põhiplaat, seinad servade küljes, avad) on seotud mudeli kehaga; iga muudatus teeb uue kirjelduse, voldib selle
' (BentSolidStep – sama voltimine, mida kasutab Painutus) ja vahetab keha ühe sammuna. Tagasivõtmine toob vana keha koos vana
' kirjeldusega. Värvid: pealispind hallikassinine, paksuse küljed heleroheline, paine lilla – nii on ühe pilguga näha, mis on leht ja kus
' on paine.
Partial Friend NotInheritable Class CadWorkspace

    ''' <summary>Keha juurde kuuluv lehtdetail ja selle volditud osad.</summary>
    Friend NotInheritable Class SheetBody
        Public Property Part As SheetPart
        Public Property Folded As FoldedSheet
        ''' <summary>Lahti laotatud kuju; Nothing, kui detail on volditud.</summary>
        Public Property Spread As FoldedSheet
        ''' <summary>Paindejooned lahti laotatud kujul: joon ja suund (1.44.0).</summary>
        Public Property Folds As List(Of DrawingBendMark)
        ''' <summary>Uue seina raadius ja tööriista valik siis, kui see detail tehti: tagasivõtmine toob ka need tagasi.</summary>
        Public Property Radius As Double
        Public Property Neutral As Double
        Public Property RadiusTyped As Boolean
        ''' <summary>See, mis ekraanil on.</summary>
        Public ReadOnly Property Shown As FoldedSheet
            Get
                Return If(Spread, Folded)
            End Get
        End Property
    End Class

    Private Shared ReadOnly sheetBodies As New Runtime.CompilerServices.ConditionalWeakTable(Of IGeoObject, SheetBody)

    Friend Shared ReadOnly SkinColour As Color = Color.FromArgb(184, 206, 227)
    Friend Shared ReadOnly RimColour As Color = Color.FromArgb(178, 223, 178)
    Friend Shared ReadOnly BendColour As Color = Color.FromArgb(190, 150, 214)
    Friend Shared ReadOnly PlainColour As Color = Color.FromArgb(196, 202, 212)
    Friend Shared ReadOnly EdgeInk As Color = Color.FromArgb(52, 58, 68)

    Friend Shared Function SheetOf(item As IGeoObject) As SheetBody
        Dim found As SheetBody = Nothing
        If item IsNot Nothing Then sheetBodies.TryGetValue(item, found)
        Return found
    End Function

    ''' <summary>Mudeli lehtdetailid.</summary>
    Friend Function Sheets() As List(Of (Item As IGeoObject, Body As SheetBody))
        Dim result As New List(Of (Item As IGeoObject, Body As SheetBody))
        If cad Is Nothing Then Return result
        Dim model = DrawingModel
        For index = 0 To model.Count - 1
            Dim body = SheetOf(model(index))
            If body IsNot Nothing Then result.Add((model(index), body))
        Next
        Return result
    End Function

    Friend Shared Function Gp3(p As Double()) As GeoPoint
        Return New GeoPoint(p(0), p(1), p(2))
    End Function

    Friend Shared Function Gv3(v As Double()) As GeoVector
        Return New GeoVector(v(0), v(1), v(2))
    End Function

    Private Shared Function TempFile(name As String) As String
        Dim folder = IO.Path.Combine(IO.Path.GetTempPath(), "Lehemeister", "joonestus")
        Directory.CreateDirectory(folder)
        Return IO.Path.Combine(folder, name)
    End Function

    ''' <summary>
    ''' Voldib detaili. Mudelis on detail servajoontega plokk (kiire), pinnad joonistab CadWorkspace.Ruum.vb; tahke keha tehakse sellest
    ''' alles salvestamisel või Painutusse saatmisel samast kirjeldusest. Viga (sein ei mahu jne) tuleb InvalidDataException-ina.
    ''' </summary>
    Private Function MakeSheet(part As SheetPart, Optional spread As Boolean = False) As IGeoObject
        Dim folded = part.Fold("")
        Dim body As New SheetBody With {.Part = part, .Folded = folded, .Radius = sheetRadius, .Neutral = sheetNeutral, .RadiusTyped = radiusTyped}
        If spread Then
            body.Spread = part.Unfolded().Fold("")
            body.Folds = part.Flatten().Marks.ToList()
        End If
        Dim block = CADability.GeoObject.Block.Construct()
        block.Name = "Leht"
        For Each row In body.Shown.Lines
            Dim path = Polyline.Construct()
            path.SetPoints(row.Points.Select(AddressOf Gp3).ToArray(), False)
            block.Add(path)
        Next
        cad.CadFrame.Project.SetDefaults(block)
        sheetBodies.AddOrUpdate(block, body)
        Return block
    End Function

    ''' <summary>Avad, mis on juba joonisel painde alas: öeldakse kohe, sest kehas ja STEP-is neid ei ole.</summary>
    Private Function LostNote(body As SheetBody) As String
        If body Is Nothing OrElse body.Folded.Skipped = 0 Then Return ""
        Return DxfSorter.UiText.Translate("Avasid painde alas:") & " " & body.Folded.Skipped.ToString(Globalization.CultureInfo.CurrentCulture) & ". " &
            DxfSorter.UiText.Translate("3D-s on neist näha ainult piirjoon ja STEP-faili need ei lähe. Lahtilaotuses (DXF) ja Painutusse saates on need alles.")
    End Function

    ''' <summary>Paneb mudelisse uue lehtdetaili või vahetab vana välja (üks tagasivõtmise samm). False: viga on juba käsureal öeldud.</summary>
    Private Function PlaceSheet(part As SheetPart, Optional instead As IGeoObject = Nothing, Optional spread As Boolean = False) As Boolean
        If part Is Nothing Then Return False
        If instead IsNot Nothing AndAlso Not StillInModel(instead) Then
            Say("Detail muutus vahepeal: alusta käsku uuesti.")
            Return False
        End If
        Try
            Dim body = MakeSheet(part, spread)
            ' Muudatus ei tohi ava painde alla lükata: 3D-s ja STEP-is seda ava siis enam ei oleks.
            Dim before = SheetOf(instead)
            If before IsNot Nothing AndAlso SheetOf(body).Folded.Skipped > before.Folded.Skipped Then
                Say("Üks ava jääks painde alasse. Nihuta või kustuta see ava enne, või pane sein plaadist väljapoole.")
                Return False
            End If
            AsOneStep(Sub()
                          If instead IsNot Nothing Then DrawingModel.Remove(instead)
                          DrawingModel.Add(body)
                      End Sub)
            ' Sama detail lahti või kokku laotatud: joonis, millest see tehti, kehtib edasi.
            If before IsNot Nothing AndAlso part Is before.Part AndAlso OriginOf(instead) IsNot Nothing Then origins.AddOrUpdate(body, OriginOf(instead))
            sceneHover = Nothing
            ClearGhost()
            If Not fillingPanel Then partNote.Text = PartFacts()
            RefreshMarks()
            RestartRunning()
            Return True
        Catch ex As InvalidDataException
            Say(ex.Message)
            Return False
        End Try
    End Function
End Class
