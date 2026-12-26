Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports netDxf
Imports netDxf.Entities

Public Class CleaningOptions
    Public Property RemoveText As Boolean = True
    Public Property RemoveDimensions As Boolean = True
    Public Property RemoveHatches As Boolean
    Public Property RemoveDuplicates As Boolean = True
    Public Property RemoveZeroLengthLines As Boolean
    Public Property ExcludedLayers As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    ' 1.13.11: eemaldamine joonetüübi järgi (objekti enda joonetüüp; ByLayer = kihi joonetüüp), nt CENTER, HIDDEN.
    Public Property ExcludedLinetypes As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    ' 1.13.11: kasutamata kihid, plokid, joonetüübid ja stiilid välja (CAD-i PURGE). Geomeetriat ei muuda.
    Public Property Purge As Boolean
    ' 1.13.33: joonise vormistus kuju järgi (SolidWorksi märkuste plokid, lehe raam kirjanurgaga, avade teljejooned, külgvaade), vt SheetDecor.
    Public Property RemoveSheetDecor As Boolean = True
    ' 1.13.45: CAD-i vormistuskihid kihireeglite järgi (LayerRules, Bending/Rules/kihireeglid.csv). Vaikimisi väljas: puhastaja
    ' aknad lülitavad selle esimesel analüüsil sisse ja märgivad leitud kihid kihiloendis (siis kehtib kasutaja valik).
    Public Property RemoveRuleLayers As Boolean
End Class

Public Class CleaningPlan
    Private ReadOnly outputBytes As Byte()
    Public ReadOnly Property SourcePath As String
    Public ReadOnly Property OriginalCount As Integer
    Public ReadOnly Property KeptCount As Integer
    Public ReadOnly Property Removed As IReadOnlyDictionary(Of String, Integer)
    Public ReadOnly Property Layers As IReadOnlyList(Of String)
    Public ReadOnly Property Linetypes As IReadOnlyList(Of String)
    ' Eemaldatud kasutamata kirjete arv (CleaningOptions.Purge).
    Public ReadOnly Property Purged As Integer
    Private warningList As New List(Of String)
    Private ruleLayerList As IReadOnlyList(Of String) = Array.Empty(Of String)()
    Public ReadOnly Property Warnings As IReadOnlyList(Of String)
        Get
            Return warningList.AsReadOnly()
        End Get
    End Property
    ''' <summary>1.13.45: kihid, mis eemaldati kihireeglite järgi (CleaningOptions.RemoveRuleLayers). Kihiloendis märgitakse need.</summary>
    Public ReadOnly Property RuleLayers As IReadOnlyList(Of String)
        Get
            Return ruleLayerList
        End Get
    End Property

    Friend Sub AddFirstWarning(note As String)
        warningList.Insert(0, note)
    End Sub

    Friend Function WithRuleLayers(layers As List(Of String), note As String) As CleaningPlan
        ruleLayerList = layers.AsReadOnly()
        warningList.Insert(0, note)
        Return Me
    End Function
    Public ReadOnly Property SourceSha256 As String
    Public ReadOnly Property RemovedCount As Integer
        Get
            Return OriginalCount - KeptCount
        End Get
    End Property

    ' Vana DXF (R10–R14 / versioonita, LegacyDxfCleaner): netDxf seda ei loe, eelvaade BendDxf-i vana vormingu lugejaga.
    Private ReadOnly legacyFormat As Boolean
    ' DWG koopia sobituspunktidega splainidega (DrawingCleaner.FromDwgCopy): eelvaates need splainid välja.
    Private ReadOnly fitSplines As Boolean

    Friend Sub New(source As String, data As Byte(), count As Integer, kept As Integer, reasons As Dictionary(Of String, Integer), layerNames As List(Of String), notes As List(Of String), sourceHash As String, Optional legacy As Boolean = False, Optional fitSplinePreview As Boolean = False, Optional linetypeNames As List(Of String) = Nothing, Optional purgedCount As Integer = 0)
        Linetypes = If(linetypeNames, New List(Of String)).AsReadOnly()
        Purged = purgedCount
        legacyFormat = legacy
        fitSplines = fitSplinePreview
        SourcePath = source
        outputBytes = data
        OriginalCount = count
        KeptCount = kept
        Removed = New System.Collections.ObjectModel.ReadOnlyDictionary(Of String, Integer)(reasons)
        Layers = layerNames.AsReadOnly()
        warningList = notes
        SourceSha256 = sourceHash
    End Sub

    Public Function CreatePreviewDocument() As DxfDocument
        If legacyFormat Then Return Bending.BendDxf.LoadLegacyPreview(outputBytes)
        Using stream As New MemoryStream(If(fitSplines, DrawingCleaner.WithoutFitOnlySplines(outputBytes), outputBytes), False)
            Return DxfDocument.Load(stream)
        End Using
    End Function

    Private sceneCache As DrawingScene

    ''' <summary>Puhastatud joonis vaataja andmetena (mõõtmine, kihid, tekstiotsing); loetakse üks kord.</summary>
    Public Function Scene() As DrawingScene
        If sceneCache Is Nothing Then sceneCache = DrawingScene.FromDocument(CreatePreviewDocument())
        Return sceneCache
    End Function

    Public Sub Export(filename As String)
        If KeptCount = 0 Then Throw New InvalidOperationException("Kõik mudeliruumi objektid eemaldataks. Muuda puhastusvalikuid.")
        filename = Path.GetFullPath(filename)
        If String.Equals(filename, SourcePath, StringComparison.OrdinalIgnoreCase) Then Throw New IOException("Algfaili ei tohi üle kirjutada. Vali uus väljundfail.")
        Directory.CreateDirectory(Path.GetDirectoryName(filename))
        Dim created = False
        Try
            Using output As New FileStream(filename, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created = True
                output.Write(outputBytes, 0, outputBytes.Length)
            End Using
        Catch
            If created Then File.Delete(filename)
            Throw
        End Try
    End Sub
End Class

Public NotInheritable Class DrawingCleaner
    Private Sub New()
    End Sub

    ''' <summary>1.13.45: kihireeglitega (options.RemoveRuleLayers) analüüsitakse kaks korda: esmalt kihid, siis reeglite kihid
    ''' välja jäetuna. Kui reeglid jätaksid joonisest midagi alles ei jääks, jääb esimene tulemus ja märkus.</summary>
    Public Shared Function Analyze(filename As String, options As CleaningOptions) As CleaningPlan
        If options Is Nothing Then Throw New ArgumentNullException(NameOf(options))
        Dim plan = AnalyzeWithSource(filename, options)
        If Not options.RemoveRuleLayers Then Return plan
        Dim matched = plan.Layers.Where(Function(layer) Not options.ExcludedLayers.Contains(layer) AndAlso LayerRules.Removes(layer)).ToList()
        If matched.Count = 0 Then Return plan
        Dim narrowed As New CleaningOptions With {.RemoveText = options.RemoveText, .RemoveDimensions = options.RemoveDimensions, .RemoveHatches = options.RemoveHatches,
            .RemoveDuplicates = options.RemoveDuplicates, .RemoveZeroLengthLines = options.RemoveZeroLengthLines, .Purge = options.Purge, .RemoveSheetDecor = options.RemoveSheetDecor,
            .ExcludedLayers = New HashSet(Of String)(options.ExcludedLayers.Concat(matched), StringComparer.OrdinalIgnoreCase),
            .ExcludedLinetypes = New HashSet(Of String)(options.ExcludedLinetypes, StringComparer.OrdinalIgnoreCase)}
        Dim described = String.Join(", ", matched.Select(Function(layer) layer & " (" & LayerRules.RoleOf(layer) & ")"))
        Dim result = AnalyzeWithSource(filename, narrowed)
        If result.KeptCount = 0 Then
            Return plan.WithRuleLayers(New List(Of String), "Kihireeglid jätaksid joonisest alles 0 objekti, seega neid ei rakendatud (kihid " & described & ").")
        End If
        Return result.WithRuleLayers(matched, "Kihireeglite järgi eemaldati CAD-i vormistuskihid: " & described & ". Kihi saab kihiloendis tagasi võtta.")
    End Function

    ' 1.13.46, 1.42.0: IGES ja GEO (ForeignDrawing) teisendatakse enne puhastust DXF-iks; teisenduse kokkuvõte on esimene hoiatus.
    Private Shared Function AnalyzeWithSource(filename As String, options As CleaningOptions) As CleaningPlan
        Dim igesNote As String = Nothing
        Dim plan = AnalyzeOnce(filename, options, igesNote)
        If igesNote IsNot Nothing Then plan.AddFirstWarning(igesNote)
        Return plan
    End Function

    Private Shared Function AnalyzeOnce(filename As String, options As CleaningOptions, ByRef igesNote As String) As CleaningPlan
        filename = Path.GetFullPath(filename)
        Dim snapshot = Drawing.ReadInputBytes(filename)
        Dim sourceHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(snapshot))
        If ForeignDrawing.Needs(filename) Then snapshot = ForeignDrawing.ToDxfBytes(filename, snapshot, igesNote)
        Dim dwg As DwgCleaningInput = Nothing
        If Path.GetExtension(filename).Equals(".dwg", StringComparison.OrdinalIgnoreCase) Then
            dwg = DwgCleaningInput.Read(snapshot, options)
            snapshot = dwg.Data
        End If
        If Encoding.ASCII.GetString(snapshot.Take(22).ToArray()).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal) Then Throw New InvalidDataException("Puhastaja vajab ASCII DXF-faili.")
        ' R10–R14 ja versioonita DXF: netDxf ei loe, puhastatakse teksti tasemel (vorming jääb samaks).
        If dwg Is Nothing AndAlso LegacyDxfCleaner.Applies(snapshot) Then Return LegacyDxfCleaner.Clean(filename, snapshot, options, sourceHash)
        Dim extraDimensions = 0, extraLayers = 0, extraTables = 0, extraOle = 0, extraProxies = 0
        snapshot = RemoveSelectedMultileaders(snapshot, options, extraDimensions, extraLayers, extraTables, extraOle, extraProxies)
        extraOle += extraProxies
        Dim document = DxfStructureCheck.Load(Drawing.NetDxfInput(snapshot))
        Dim repairedGroups = 0
        If document Is Nothing AndAlso dwg Is Nothing Then
            Dim repaired = RepairGroups(snapshot, repairedGroups)
            If repairedGroups > 0 Then
                document = DxfStructureCheck.Load(Drawing.NetDxfInput(repaired))
                If document IsNot Nothing Then snapshot = repaired Else repairedGroups = 0
            End If
        End If
        If document Is Nothing AndAlso dwg IsNot Nothing AndAlso FitOnlySplines(snapshot).Count > 0 Then Return FromDwgCopy(filename, snapshot, dwg, extraDimensions, extraLayers, extraTables, extraOle, sourceHash)
        If document Is Nothing Then Throw New InvalidDataException("DXF-faili CAD-struktuuri ei saanud lugeda.")
        Dim droppedAttributes = ValidateLoadedEntities(snapshot, document, options.RemoveText)
        document.Entities.ActiveLayout = "Model"
        ' 1.21.0: Tekla detailijoonis (kõik on nimelistes plokkides): põhivaate plokid võetakse enne loendust lahti ja kõik muu
        ' (mõõdud, märked, teised vaated, peitjooned, teljeristid) läheb vormistusena välja (TeklaSheet).
        Dim teklaNotes As New List(Of String)
        Dim teklaDecor As HashSet(Of EntityObject) = If(options.RemoveSheetDecor, TeklaSheet.Prepare(document, teklaNotes), Nothing)
        Dim originals = document.Entities.All.ToList()
        Dim layers = originals.Select(Function(e) e.Layer.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).ToList()
        Dim linetypes = originals.Select(Function(e) EffectiveLinetype(e)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).ToList()
        Dim reasons As New Dictionary(Of String, Integer) From {{"Kiht", 0}, {"Joonetüüp", 0}, {"Tekst", 0}, {"Mõõdud", 0}, {"Täited", 0}, {"Duplikaadid", 0}, {"Nullpikkus", 0}, {"Muud", 0}, {SheetDecor.Reason, 0}}
        reasons("Mõõdud") = extraDimensions
        reasons("Kiht") = extraLayers
        reasons("Tekst") = extraTables
        reasons("Muud") = extraOle
        If dwg IsNot Nothing Then
            For Each item In dwg.Removed : reasons(item.Key) += item.Value : Next
            layers = layers.Concat(dwg.Layers).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name).ToList()
            linetypes = linetypes.Concat(dwg.Linetypes).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).ToList()
        End If
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        Dim wipeouts = 0
        Dim removals As New List(Of EntityObject)
        Dim removalReasons As New Dictionary(Of EntityObject, String)
        Dim decorNotes As New List(Of String)
        Dim decor As New HashSet(Of EntityObject)
        If options.RemoveSheetDecor Then
            Dim annotated = extraDimensions > 0 OrElse extraTables > 0 OrElse originals.Any(Function(e) TypeOf e Is Text OrElse TypeOf e Is MText OrElse TypeOf e Is Dimension OrElse TypeOf e Is Leader) OrElse
                (dwg IsNot Nothing AndAlso dwg.Removed.Any(Function(item) item.Value > 0 AndAlso (item.Key = "Tekst" OrElse item.Key = "Mõõdud")))
            If teklaDecor Is Nothing Then
                decor = SheetDecor.Find(originals, Function(e) options.ExcludedLayers.Contains(e.Layer.Name) OrElse options.ExcludedLinetypes.Contains(EffectiveLinetype(e)), annotated, decorNotes)
            Else
                decor = teklaDecor
                decorNotes.AddRange(teklaNotes)
            End If
        End If
        For Each entity In originals
            Dim reason As String = Nothing
            If options.ExcludedLayers.Contains(entity.Layer.Name) Then
                reason = "Kiht"
            ElseIf options.ExcludedLinetypes.Count > 0 AndAlso options.ExcludedLinetypes.Contains(EffectiveLinetype(entity)) Then
                reason = "Joonetüüp"
            ElseIf options.RemoveText AndAlso (TypeOf entity Is Text OrElse TypeOf entity Is MText) Then
                reason = "Tekst"
            ElseIf options.RemoveDimensions AndAlso (TypeOf entity Is Dimension OrElse TypeOf entity Is Leader OrElse (TypeOf entity Is Insert AndAlso LaserReady.IsDimensionBlock(DirectCast(entity, Insert)))) Then
                reason = "Mõõdud"
            ElseIf options.RemoveHatches AndAlso TypeOf entity Is Hatch Then
                reason = "Täited"
            ElseIf decor.Contains(entity) Then
                reason = SheetDecor.Reason
            ElseIf TypeOf entity Is Wipeout Then
                ' Kattemask (WIPEOUT) peidab CAD-is enda all olevaid jooni, lõikegeomeetria see ei ole: eemaldatakse alati nagu OLE-objekt.
                reason = "Muud"
                wipeouts += 1
            ElseIf options.RemoveZeroLengthLines AndAlso TypeOf entity Is Line AndAlso entity.XData.Count = 0 AndAlso entity.Reactors.Count = 0 Then
                Dim line = DirectCast(entity, Line)
                If line.StartPoint.Equals(line.EndPoint) AndAlso line.Thickness = 0 Then reason = "Nullpikkus"
            End If
            If reason Is Nothing AndAlso options.RemoveDuplicates Then
                Dim signature = ExactGeometryKey(entity)
                If signature IsNot Nothing AndAlso Not seen.Add(signature) Then reason = "Duplikaadid"
            End If
            If reason IsNot Nothing Then
                removals.Add(entity)
                removalReasons(entity) = reason
                reasons(reason) += 1
            End If
        Next
        ' netDxf ei eemalda objekti, mille küljes on veel teine objekt (nt viitejoone LEADER tekst MTEXT): eemalda korduvalt, kuni midagi
        ' ei muutu. Kui seotud omanik jääb alles (viitejooned säilitatakse), jääb ka tema tekst alles ja seda ei loeta eemaldatuks.
        ' netDxf eemaldab viitejoonega koos ka selle teksti: see loetakse viitejoone osaks (sama põhjus), et objektide arv klapiks.
        For Each leader In removals.OfType(Of Leader)().ToList()
            If leader.Annotation IsNot Nothing AndAlso Not removalReasons.ContainsKey(leader.Annotation) Then
                removals.Add(leader.Annotation)
                removalReasons(leader.Annotation) = removalReasons(leader)
                reasons(removalReasons(leader)) += 1
            End If
        Next
        Dim pending = removals.ToList(), linkedKept = 0
        Dim progress = True
        While progress AndAlso pending.Count > 0
            progress = False
            For Each entity In pending.ToList()
                If entity.Owner Is Nothing OrElse document.Entities.Remove(entity) Then pending.Remove(entity) : progress = True
            Next
        End While
        For Each entity In pending
            If entity.Reactors.Count = 0 Then Throw New InvalidDataException("Valitud objekti ei saanud eemaldada.")
            removals.Remove(entity)
            reasons(removalReasons(entity)) -= 1
            linkedKept += 1
        Next
        Dim kept = document.Entities.All.Count()
        If kept <> originals.Count - removals.Count Then Throw New InvalidDataException("Puhastamisel muutus ootamatult teiste objektide arv.")
        Dim notes As New List(Of String)
        If dwg IsNot Nothing Then notes.AddRange(dwg.Warnings)
        notes.AddRange(decorNotes)
        If linkedKept > 0 Then notes.Add("Viitejoonega seotud tekste jäeti alles " & linkedKept.ToString(CultureInfo.InvariantCulture) & ", sest viitejoon säilitatakse.")
        If repairedGroups > 0 Then notes.Add("Objektigruppidest (GROUP) eemaldati " & repairedGroups.ToString(CultureInfo.InvariantCulture) & " viidet kustutatud või korduvatele objektidele; geomeetriat see ei muuda.")
        If extraProxies > 0 Then notes.Add("Eemaldati " & extraProxies.ToString(CultureInfo.InvariantCulture) & " CAD-rakenduse objekti (ACAD_PROXY_ENTITY, nt AutoCAD Mechanicu sümbol). Kontrolli, et see ei olnud lõikegeomeetria.")
        If droppedAttributes > 0 Then notes.Add("Plokkide seest jäi välja " & droppedAttributes.ToString(CultureInfo.InvariantCulture) & " korduva sildiga atribuudi määrangut (ATTDEF): CAD-lugeja hoiab ploki atribuute sildi järgi. See on tekst, mitte lõikegeomeetria.")
        If extraTables > 0 Then notes.Add("Tabeleid (ACAD_TABLE) eemaldati " & extraTables.ToString(CultureInfo.InvariantCulture) & ": tabel on tekst, mitte lõikegeomeetria.")
        If extraOle > 0 Then notes.Add("Manustatud OLE-objekte (nt logo nurgatemplis) eemaldati " & extraOle.ToString(CultureInfo.InvariantCulture) & ": need ei ole lõikegeomeetria ja puhastaja ei saa neid säilitada.")
        If wipeouts > 0 Then notes.Add("Kattemaske (WIPEOUT) eemaldati " & wipeouts.ToString(CultureInfo.InvariantCulture) & ": mask ei ole lõikegeomeetria. Selle all olnud jooned on failis alles – kontrolli eelvaates.")
        If dwg Is Nothing AndAlso originals.Any(Function(e) TypeOf e Is Insert) Then notes.Add("Plokkide sisu säilitatakse; teksti ja mõõtude valikud puudutavad mudeliruumi iseseisvaid objekte.")
        If document.Layouts.Any(Function(layout) layout.Name <> "Model" AndAlso layout.AssociatedBlock.Entities.Count > 0) Then notes.Add("Paberiruumi paigutused säilitatakse; puhastatakse mudeliruumi.")
        If kept = 0 Then notes.Add("Kõik mudeliruumi objektid eemaldataks. Salvestamine on keelatud.")
        Dim purged = 0
        Dim layerLook As Dictionary(Of String, String) = Nothing
        If options.Purge AndAlso kept > 0 Then
            Dim detail As String = Nothing
            purged = PurgeUnused(document, detail)
            layerLook = UsedLayerLook(document)
            If purged > 0 Then notes.Add("Eemaldati " & purged.ToString(CultureInfo.InvariantCulture) & " kasutamata kirjet (" & detail & "). Geomeetriat see ei muuda.")
        End If
        Dim serialized As Byte()
        Using output As New MemoryStream()
            If Not document.Save(output, False) Then Throw New IOException("Puhastatud DXF-i koostamine ebaõnnestus.")
            serialized = PreserveHatchPathFlags(PreserveSplineFlags(Drawing.NormalizeRasterOwner(output.ToArray()), snapshot), snapshot)
        End Using
        Using output As New MemoryStream(serialized, False)
            Dim reopened = DxfDocument.Load(output)
            If reopened Is Nothing Then Throw New InvalidDataException("Puhastatud DXF-i ei saanud uuesti avada.")
            reopened.Entities.ActiveLayout = "Model"
            If reopened.Entities.All.Count() <> kept Then Throw New InvalidDataException("Puhastatud DXF-i objektide arv ei klapi.")
            If reopened.DrawingVariables.InsUnits <> document.DrawingVariables.InsUnits Then Throw New InvalidDataException("DXF-i ühikud muutusid puhastamisel.")
            If layerLook IsNot Nothing Then
                Dim after = UsedLayerLook(reopened)
                If after.Count <> layerLook.Count OrElse layerLook.Any(Function(entry) Not after.ContainsKey(entry.Key) OrElse after(entry.Key) <> entry.Value) Then Throw New InvalidDataException("Kasutamata kirjete eemaldamisel muutus kasutusel oleva kihi värv või joonetüüp. Võta valik maha.")
            End If
        End Using
        Return New CleaningPlan(filename, serialized, originals.Count + extraDimensions + extraLayers + extraTables + extraOle + If(dwg Is Nothing, 0, dwg.Removed.Values.Sum()), kept, reasons, layers, notes, sourceHash, linetypeNames:=linetypes, purgedCount:=purged)
    End Function

    ''' <summary>Objekti tegelik joonetüüp: ByLayer korral kihi joonetüüp.</summary>
    Friend Shared Function EffectiveLinetype(entity As EntityObject) As String
        If entity.Linetype Is Nothing Then Return "Continuous"
        If entity.Linetype.IsByLayer AndAlso entity.Layer IsNot Nothing AndAlso entity.Layer.Linetype IsNot Nothing Then Return entity.Layer.Linetype.Name
        Return entity.Linetype.Name
    End Function

    ' Kõigi paigutuste ja plokkide objektide kihid: nimi → värv ja joonetüüp (kontroll, et purge ei muuda kasutusel kihti).
    Private Shared Function UsedLayerLook(document As DxfDocument) As Dictionary(Of String, String)
        Dim result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        For Each block In document.Blocks
            For Each entity In block.Entities
                result(entity.Layer.Name) = entity.Layer.Color.ToString() & "|" & entity.Layer.Linetype.Name.ToUpperInvariant()
            Next
        Next
        Return result
    End Function

    ' CAD-i PURGE: netDxf eemaldab kirje ainult siis, kui see ei ole reserveeritud ega kasutusel. Korratakse, sest ploki eemaldamine
    ' vabastab selle kihid ja stiilid.
    Private Shared Function PurgeUnused(document As DxfDocument, ByRef detail As String) As Integer
        Dim counts As New Dictionary(Of String, Integer) From {{"plokke", 0}, {"kihte", 0}, {"joonetüüpe", 0}, {"tekstistiile", 0}, {"mõõdustiile", 0}, {"muid", 0}}
        Dim changed = True, rounds = 0
        While changed AndAlso rounds < 20
            changed = False
            rounds += 1
            For Each item In document.Blocks.Items.ToList()
                If document.Blocks.Remove(item) Then counts("plokke") += 1 : changed = True
            Next
            For Each item In document.DimensionStyles.Items.ToList()
                If document.DimensionStyles.Remove(item) Then counts("mõõdustiile") += 1 : changed = True
            Next
            For Each item In document.MlineStyles.Items.ToList()
                If document.MlineStyles.Remove(item) Then counts("muid") += 1 : changed = True
            Next
            For Each item In document.Layers.Items.ToList()
                If document.Layers.Remove(item) Then counts("kihte") += 1 : changed = True
            Next
            For Each item In document.TextStyles.Items.ToList()
                If document.TextStyles.Remove(item) Then counts("tekstistiile") += 1 : changed = True
            Next
            For Each item In document.Linetypes.Items.ToList()
                If document.Linetypes.Remove(item) Then counts("joonetüüpe") += 1 : changed = True
            Next
        End While
        detail = String.Join(", ", counts.Where(Function(entry) entry.Value > 0).Select(Function(entry) entry.Key & " " & entry.Value.ToString(CultureInfo.InvariantCulture)))
        Return counts.Values.Sum()
    End Function

    ''' <summary>Joonis vaatamiseks ilma midagi eemaldamata (tekstiotsing, mõõtmine algsel joonisel). Kui joonisel on objekt, mida
    ''' puhastaja ei saa säilitada (tabel, MULTILEADER, rakenduse objekt), proovitakse ilma mõõtude ja siis ilma tekstideta;
    ''' removedNote ütleb, mis jäi vaatest välja.</summary>
    Public Shared Function AnalyzeForViewing(filename As String, ByRef removedNote As String) As CleaningPlan
        removedNote = Nothing
        Dim first As Exception = Nothing
        For attempt = 0 To 2
            Dim options As New CleaningOptions With {.RemoveSheetDecor = False, .RemoveText = attempt = 2, .RemoveDimensions = attempt >= 1, .RemoveHatches = False, .RemoveDuplicates = False}
            Try
                Dim plan = Analyze(filename, options)
                If attempt = 1 Then removedNote = "Algses vaates ei ole mõõte ja viitejooni: joonisel on objekt, mida ei saa koos nendega lugeda."
                If attempt = 2 Then removedNote = "Algses vaates ei ole tekste ega mõõte: joonisel on tabel või objekt, mida ei saa koos nendega lugeda."
                Return plan
            Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is NotSupportedException
                If first Is Nothing Then first = ex
            End Try
        Next
        Throw New InvalidDataException(first.Message, first)
    End Function

    ' 15.12.2026 (1.12.30): DWG-s on splain sageli ainult sobituspunktidega (73 = 0 kontrollpunkti). ACadSharp kirjutab selle nii DXF-i
    ' (AutoCAD loeb), kuid netDxf ei loe sellist faili üldse (4 päris DWG-d 76-st). DWG puhastuskoopia on ACadSharp-iga juba kadudeta
    ' kontrollitud (DescribeStructure), nii et see salvestatakse otse; duplikaate siis ei otsita ja eelvaates neid splaine ei näidata.
    Private Shared Function FromDwgCopy(filename As String, data As Byte(), dwg As DwgCleaningInput, extraDimensions As Integer, extraLayers As Integer, extraTables As Integer, extraOle As Integer, sourceHash As String) As CleaningPlan
        Dim reasons As New Dictionary(Of String, Integer) From {{"Kiht", extraLayers}, {"Joonetüüp", 0}, {"Tekst", extraTables}, {"Mõõdud", extraDimensions}, {"Täited", 0}, {"Duplikaadid", 0}, {"Nullpikkus", 0}, {"Muud", extraOle}, {SheetDecor.Reason, 0}}
        For Each item In dwg.Removed : reasons(item.Key) += item.Value : Next
        Dim notes As New List(Of String)(dwg.Warnings)
        Dim splines = FitOnlySplines(data).Count
        notes.Add("Joonisel on " & splines.ToString(CultureInfo.InvariantCulture) & " sobituspunktidega splaini: puhastatud koopia salvestatakse DWG-lugeja kontrollitud kujul; kattuvaid duplikaate ei otsitud ja eelvaates neid splaine ei näidata.")
        If dwg.KeptCount = 0 Then notes.Add("Kõik mudeliruumi objektid eemaldataks. Salvestamine on keelatud.")
        Dim layers = dwg.Layers.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).ToList()
        Return New CleaningPlan(filename, data, dwg.KeptCount + reasons.Values.Sum(), dwg.KeptCount, reasons, layers, notes, sourceHash, fitSplinePreview:=True, linetypeNames:=dwg.Linetypes.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(name) name, StringComparer.OrdinalIgnoreCase).ToList())
    End Function

    ' 15.12.2026 (päris joonis): GROUP viitab kustutatud ja korduvatele objektidele (340) ja netDxf ei loe faili üldse. Grupp ei ole
    ' geomeetria: jäetakse alles ainult viited olemasolevatele objektidele, igaüks üks kord. removed = eemaldatud viidete arv.
    Friend Shared Function RepairGroups(data As Byte(), ByRef removed As Integer) As Byte()
        removed = 0
        Dim text = Encoding.Latin1.GetString(data)
        Dim lines = text.Split(ChrW(10))
        Dim count = lines.Length - (lines.Length Mod 2)
        Dim known As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For index = 0 To count - 2 Step 2
            If lines(index).Trim() = "5" Then known.Add(lines(index + 1).Trim())
        Next
        Dim keep = Enumerable.Repeat(True, lines.Length).ToArray()
        Dim inGroup = False
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For index = 0 To count - 2 Step 2
            Dim code = lines(index).Trim()
            If code = "0" Then
                inGroup = lines(index + 1).Trim() = "GROUP"
                seen.Clear()
            ElseIf inGroup AndAlso code = "340" Then
                Dim target = lines(index + 1).Trim()
                If Not known.Contains(target) OrElse Not seen.Add(target) Then
                    keep(index) = False : keep(index + 1) = False
                    removed += 1
                End If
            End If
        Next
        If removed = 0 Then Return data
        Return Encoding.Latin1.GetBytes(String.Join(ChrW(10), lines.Where(Function(line, index) keep(index))))
    End Function

    ''' <summary>ENTITIES- ja BLOCKS-sektsiooni SPLINE-kirjed, millel pole kontrollpunkte (73 = 0): reavahemikud (algus, lõpp).</summary>
    Friend Shared Function FitOnlySplines(data As Byte()) As List(Of (Start As Integer, Finish As Integer))
        Dim lines = Encoding.Latin1.GetString(data).Split(ChrW(10))
        Dim result As New List(Of (Integer, Integer))
        Dim section = "", start = -1, controls = -1
        For index = 0 To lines.Length - 2 Step 2
            Dim code = lines(index).Trim()
            If code = "0" Then
                If start >= 0 AndAlso controls = 0 Then result.Add((start, index))
                start = -1 : controls = -1
                Dim value = lines(index + 1).Trim()
                If value = "SECTION" AndAlso index + 3 < lines.Length Then section = lines(index + 3).Trim()
                If value = "SPLINE" AndAlso (section = "ENTITIES" OrElse section = "BLOCKS") Then start = index
            ElseIf start >= 0 AndAlso code = "73" Then
                Integer.TryParse(lines(index + 1).Trim(), controls)
            End If
        Next
        Return result
    End Function

    ''' <summary>Eelvaate jaoks: sobituspunktidega splainid välja (netDxf ei loe neid).</summary>
    Friend Shared Function WithoutFitOnlySplines(data As Byte()) As Byte()
        Dim ranges = FitOnlySplines(data)
        If ranges.Count = 0 Then Return data
        Dim lines = Encoding.Latin1.GetString(data).Split(ChrW(10))
        Dim keep = Enumerable.Repeat(True, lines.Length).ToArray()
        For Each range In ranges
            For index = range.Start To range.Finish - 1 : keep(index) = False : Next
        Next
        Return Encoding.Latin1.GetBytes(String.Join(ChrW(10), lines.Where(Function(line, index) keep(index))))
    End Function

    Private Shared Function PreserveHatchPathFlags(output As Byte(), source As Byte()) As Byte()
        ' netDxf assigns External|Derived to every hatch boundary on load.
        ' Restore each original path flag, including hole/outer boundary semantics.
        Dim paths As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)
        Dim sourceLines = DxfStructureCheck.AsciiLines(source)
        Dim kind As String = Nothing, handle As String = Nothing
        For index = 0 To sourceLines.Length - 2 Step 2
            Dim code = sourceLines(index).Trim()
            If code = "0" Then
                kind = sourceLines(index + 1).Trim() : handle = Nothing
            ElseIf kind = "HATCH" Then
                If code = "5" Then
                    handle = sourceLines(index + 1).Trim()
                    paths.Add(handle, New List(Of String))
                End If
                If code = "92" Then
                    If handle Is Nothing Then Throw New InvalidDataException("HATCH-objektil puudub tunnus.")
                    paths(handle).Add(sourceLines(index + 1).Trim())
                End If
            End If
        Next
        If paths.Count = 0 Then Return output
        Dim lines = Encoding.Latin1.GetString(output).Split(ChrW(10)), pathIndex = 0
        Dim checkCount As Action = Sub()
                                      If kind = "HATCH" AndAlso handle IsNot Nothing AndAlso paths.ContainsKey(handle) AndAlso pathIndex <> paths(handle).Count Then Throw New InvalidDataException("HATCH-i piirjoonte arv muutus puhastamisel.")
                                  End Sub
        kind = Nothing : handle = Nothing
        For index = 0 To lines.Length - 2 Step 2
            Dim code = lines(index).Trim()
            If code = "0" Then
                checkCount()
                kind = lines(index + 1).Trim() : handle = Nothing : pathIndex = 0
            ElseIf kind = "HATCH" Then
                If code = "5" Then handle = lines(index + 1).Trim()
                If code = "92" Then
                    If handle Is Nothing OrElse Not paths.ContainsKey(handle) OrElse pathIndex >= paths(handle).Count Then Throw New InvalidDataException("HATCH-i piirjoonte lippe ei saa algfailiga seostada.")
                    Dim originalFlag = Integer.Parse(paths(handle)(pathIndex), CultureInfo.InvariantCulture)
                    Dim currentFlag = Integer.Parse(lines(index + 1).Trim(), CultureInfo.InvariantCulture)
                    If (originalFlag And 2) <> (currentFlag And 2) Then Throw New InvalidDataException("HATCH-i piirjoone esitus muutus puhastamisel.")
                    lines(index + 1) = paths(handle)(pathIndex) & If(lines(index + 1).EndsWith(vbCr, StringComparison.Ordinal), vbCr, "")
                    pathIndex += 1
                End If
            End If
        Next
        checkCount()
        Return Encoding.Latin1.GetBytes(String.Join(vbLf, lines))
    End Function

    Private Shared Function PreserveSplineFlags(output As Byte(), source As Byte()) As Byte()
        ' netDxf 2023.11.10 writes open clamped splines with the closed flag.
        ' Preserve the input flags by handle so CAD does not close an open curve.
        Dim flags As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim sourceLines = DxfStructureCheck.AsciiLines(source)
        Dim kind As String = Nothing, handle As String = Nothing, value As String = Nothing
        For index = 0 To sourceLines.Length - 2 Step 2
            Dim code = sourceLines(index).Trim()
            If code = "0" Then
                If kind = "SPLINE" Then
                    If handle Is Nothing OrElse value Is Nothing Then Throw New InvalidDataException("SPLINE-objektil puudub tunnus või lipuväli. Salvesta algjoonis CAD-programmis uuesti DXF-ina.")
                    flags(handle) = value
                End If
                kind = sourceLines(index + 1).Trim() : handle = Nothing : value = Nothing
            ElseIf kind = "SPLINE" Then
                If code = "5" Then handle = sourceLines(index + 1).Trim()
                If code = "70" Then value = sourceLines(index + 1).Trim()
            End If
        Next
        If flags.Count = 0 Then Return output
        Dim lines = Encoding.Latin1.GetString(output).Split(ChrW(10))
        kind = Nothing : handle = Nothing
        For index = 0 To lines.Length - 2 Step 2
            Dim code = lines(index).Trim()
            If code = "0" Then
                kind = lines(index + 1).Trim() : handle = Nothing
            ElseIf kind = "SPLINE" Then
                If code = "5" Then handle = lines(index + 1).Trim()
                If code = "70" AndAlso handle IsNot Nothing AndAlso flags.ContainsKey(handle) Then lines(index + 1) = flags(handle) & If(lines(index + 1).EndsWith(vbCr, StringComparison.Ordinal), vbCr, "")
            End If
        Next
        Return Encoding.Latin1.GetBytes(String.Join(vbLf, lines))
    End Function

    Private Shared Function RemoveSelectedMultileaders(data As Byte(), options As CleaningOptions, ByRef dimensions As Integer, ByRef layerCount As Integer, ByRef tables As Integer, ByRef oleFrames As Integer, Optional ByRef proxies As Integer = 0) As Byte()
        ' MULTILEADER is not read by netDxf. Remove it explicitly only when
        ' requested, rather than letting an unsupported object disappear.
        ' ACAD_TABLE (tekst) eemaldatakse teksti valikuga; OLE2FRAME (manustatud pilt/logo) alati, aruandes loendatuna.
        ' Mõlemat ei loe netDxf ja need võivad olla ka plokkides (nurgatempel).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim header = Encoding.ASCII.GetString(data.Take(4096).ToArray())
        Dim version = Regex.Match(header, "AC(\d{4})")
        Dim codePage = Regex.Match(header, "\$DWGCODEPAGE\s*\r?\n\s*3\s*\r?\n\s*ANSI_(\d+)", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant)
        Dim skip = DxfStructureCheck.Utf8BomLength(data)
        Dim readerEncoding As Encoding = If(skip > 0 OrElse (version.Success AndAlso Integer.Parse(version.Groups(1).Value, CultureInfo.InvariantCulture) >= 1021),
            New UTF8Encoding(False, True), Encoding.GetEncoding(If(codePage.Success, Integer.Parse(codePage.Groups(1).Value, CultureInfo.InvariantCulture), 1252)))
        Dim lines = DxfStructureCheck.SplitLines(readerEncoding.GetString(data, skip, data.Length - skip))
        Dim count = DxfStructureCheck.UsableLineCount(lines, DxfStructureCheck.TrimmedCount(lines))
        Dim retained As New List(Of String), inEntities = False, inBlocks = False, index = 0
        While index < count
            Dim code As Integer
            If Not Integer.TryParse(lines(index).Trim(), code) Then Throw New InvalidDataException("Vigane DXF-kood.")
            Dim value = lines(index + 1).Trim()
            If code = 2 AndAlso index >= 2 AndAlso lines(index - 1).Trim() = "SECTION" Then inEntities = value = "ENTITIES" : inBlocks = value = "BLOCKS"
            If code = 0 AndAlso value = "ENDSEC" Then inEntities = False : inBlocks = False
            If (inEntities OrElse inBlocks) AndAlso code = 0 AndAlso (value = "ACAD_TABLE" OrElse value = "OLE2FRAME") Then
                If value = "ACAD_TABLE" AndAlso Not options.RemoveText Then Throw New InvalidDataException("Joonisel on tabel (ACAD_TABLE), mida puhastaja ei saa säilitada. Märgi valik 'Eemalda tekstid'.")
                Dim finish = index + 2
                While finish < count AndAlso lines(finish).Trim() <> "0"
                    finish += 2
                End While
                If value = "ACAD_TABLE" Then tables += 1 Else oleFrames += 1
                index = finish
                Continue While
            End If
            ' 18.12.2026: rakenduse objekt DXF-is (ACAD_PROXY_ENTITY, nt AutoCAD Mechanicu sümbol) – netDxf ei loe; eemaldatakse mõõtude
            ' valikuga nagu DWG-s (DwgCleaningInput), aruandes Muud + hoiatus. Ilma valikuta jääb keeld (ValidateLoadedEntities).
            If (inEntities OrElse inBlocks) AndAlso code = 0 AndAlso value = "ACAD_PROXY_ENTITY" AndAlso options.RemoveDimensions Then
                Dim proxyEnd = index + 2
                While proxyEnd < count AndAlso lines(proxyEnd).Trim() <> "0"
                    proxyEnd += 2
                End While
                proxies += 1
                index = proxyEnd
                Continue While
            End If
            If inEntities AndAlso code = 0 AndAlso {"MULTILEADER", "MLEADER"}.Contains(value) Then
                Dim finish = index + 2, layer = "0", paper = False
                While finish < count AndAlso lines(finish).Trim() <> "0"
                    If lines(finish).Trim() = "8" Then layer = lines(finish + 1).Trim()
                    If lines(finish).Trim() = "67" AndAlso lines(finish + 1).Trim() = "1" Then paper = True
                    If lines(finish).Trim() = "410" AndAlso Not lines(finish + 1).Trim().Equals("Model", StringComparison.OrdinalIgnoreCase) Then paper = True
                    finish += 2
                End While
                If Not paper AndAlso (options.RemoveDimensions OrElse options.ExcludedLayers.Contains(layer)) Then
                    If options.ExcludedLayers.Contains(layer) Then
                        layerCount += 1
                    Else
                        dimensions += 1
                    End If
                    index = finish
                    Continue While
                End If
            End If
            retained.Add(lines(index)) : retained.Add(lines(index + 1))
            index += 2
        End While
        If dimensions + layerCount + tables + oleFrames + proxies = 0 Then Return data
        Return readerEncoding.GetBytes(String.Join(vbLf, retained) & vbLf)
    End Function

    Private Shared Function Number(value As Double) As String
        Return If(value = 0, "0", value.ToString("R", CultureInfo.InvariantCulture))
    End Function

    Private Shared Function Vector(value As Vector3) As String
        Return Number(value.X) & "," & Number(value.Y) & "," & Number(value.Z)
    End Function

    Private Shared Function ExactGeometryKey(entity As EntityObject) As String
        ' Preserve linked geometry and extended metadata. Compare only exact
        ' coordinates on the same layer with identical display properties.
        If entity.XData.Count <> 0 OrElse entity.Reactors.Count <> 0 Then Return Nothing
        Dim geometry As String
        Select Case True
            Case TypeOf entity Is Line
                Dim line = DirectCast(entity, Line)
                Dim ends = {Vector(line.StartPoint), Vector(line.EndPoint)}
                Array.Sort(ends, StringComparer.Ordinal)
                geometry = "LINE|" & String.Join("|", ends) & "|" & Number(line.Thickness)
            Case TypeOf entity Is Circle
                Dim circle = DirectCast(entity, Circle)
                geometry = "CIRCLE|" & Vector(circle.Center) & "|" & Number(circle.Radius) & "|" & Number(circle.Thickness)
            Case TypeOf entity Is Arc
                Dim arc = DirectCast(entity, Arc)
                geometry = "ARC|" & Vector(arc.Center) & "|" & Number(arc.Radius) & "|" & Number(arc.StartAngle) & "|" & Number(arc.EndAngle) & "|" & Number(arc.Thickness)
            Case TypeOf entity Is Polyline2D
                Dim poly = DirectCast(entity, Polyline2D)
                If CInt(poly.SmoothType) <> 0 Then Return Nothing
                Dim vertices = poly.Vertexes.Select(Function(vertex) Number(vertex.Position.X) & "," & Number(vertex.Position.Y) & "," & Number(vertex.Bulge) & "," & Number(vertex.StartWidth) & "," & Number(vertex.EndWidth))
                geometry = "POLY|" & poly.IsClosed.ToString() & "|" & poly.LinetypeGeneration.ToString() & "|" & Number(poly.Elevation) & "|" & Number(poly.Thickness) & "|" & String.Join(";", vertices)
            Case Else
                Return Nothing
        End Select
        Return String.Join("|", {entity.Layer.Name.ToUpperInvariant(), entity.Color.ToString(), entity.Linetype.Name.ToUpperInvariant(), CInt(entity.Lineweight).ToString(CultureInfo.InvariantCulture), entity.Transparency.Value.ToString(CultureInfo.InvariantCulture), Number(entity.LinetypeScale), entity.IsVisible.ToString(), Vector(entity.Normal), geometry})
    End Function

    ' Tagastab, mitu ploki ATTDEF-i jäi CAD-lugejal sildi korduse tõttu välja (lubatud ainult teksti eemaldamisel, 15.12.2026 päris joonis).
    Private Shared Function ValidateLoadedEntities(snapshot As Byte(), document As DxfDocument, removeText As Boolean) As Integer
        ' Refuse unsupported entities that the CAD library silently skips.
        ' Inventory structural records separately from top-level objects.
        Dim lines = DxfStructureCheck.AsciiLines(snapshot)
        Dim count = DxfStructureCheck.UsableLineCount(lines, DxfStructureCheck.TrimmedCount(lines))
        Dim inEntities = False, inBlocks = False, topCount = 0, dropped = 0, layoutBlock = False
        For index = 0 To count - 2 Step 2
            Dim code As Integer
            If Not Integer.TryParse(lines(index).Trim(), code) Then Throw New InvalidDataException("Vigane DXF-kood.")
            Dim value = lines(index + 1).Trim()
            If code = 2 AndAlso index >= 2 AndAlso lines(index - 1).Trim() = "SECTION" Then
                inEntities = value = "ENTITIES"
                inBlocks = value = "BLOCKS"
            End If
            If code <> 0 Then Continue For
            If value = "ENDSEC" Then
                inEntities = False : inBlocks = False : Continue For
            End If
            If Not inEntities AndAlso Not inBlocks Then Continue For
            If value = "BLOCK" Then
                ' Mitme paberilehega joonisel (18.12.2026, nestingu väljund 13 lehega) on mitteaktiivsete lehtede objektid BLOCKS-sektsioonis
                ' plokkides *Paper_SpaceN; CAD-lugeja loeb need lehtede alla, seega loetakse need ka siin lehe objektideks.
                layoutBlock = False
                For nextIndex = index + 2 To count - 2 Step 2
                    If lines(nextIndex).Trim() = "0" Then Exit For
                    If lines(nextIndex).Trim() = "2" Then
                        Dim blockName = lines(nextIndex + 1).Trim()
                        layoutBlock = blockName.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) OrElse blockName.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase)
                        Exit For
                    End If
                Next
            End If
            If value = "ENDBLK" Then layoutBlock = False : Continue For
            If {"BLOCK", "VERTEX", "SEQEND", "ATTRIB"}.Contains(value) Then Continue For
            Dim handle As String = Nothing
            For nextIndex = index + 2 To count - 2 Step 2
                If lines(nextIndex).Trim() = "0" Then Exit For
                If lines(nextIndex).Trim() = "5" Then handle = lines(nextIndex + 1).Trim()
            Next
            ' A layout's primary paper viewport is stored in Layout.Viewport,
            ' outside AssociatedBlock.Entities and the object-handle lookup.
            If value = "VIEWPORT" AndAlso handle IsNot Nothing AndAlso document.Layouts.Any(Function(layout) layout.Viewport IsNot Nothing AndAlso layout.Viewport.Handle = handle) Then Continue For
            If inEntities OrElse (inBlocks AndAlso layoutBlock) Then topCount += 1
            If handle IsNot Nothing AndAlso inBlocks AndAlso removeText AndAlso value = "ATTDEF" AndAlso document.GetObjectByHandle(handle) Is Nothing Then
                dropped += 1
                Continue For
            End If
            If handle IsNot Nothing AndAlso document.GetObjectByHandle(handle) Is Nothing Then Throw New InvalidDataException("Puhastaja ei toeta objekti " & value & " (" & handle & "). Algfaili ei muudeta.")
        Next
        Dim imported = document.Layouts.Sum(Function(layout) layout.AssociatedBlock.Entities.Count + layout.AssociatedBlock.AttributeDefinitions.Count)
        If topCount <> imported Then Throw New InvalidDataException("CAD-lugeja ei säilitanud kõiki DXF-objekte. Seda faili ei puhastata automaatselt.")
        Return dropped
    End Function
End Class
