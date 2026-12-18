Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports ACadSharp
Imports ACadSharp.IO
Imports ACadSharp.Entities
Imports CadEntity = ACadSharp.Entities.Entity

Friend NotInheritable Class DwgCleaningInput
    Public Property Data As Byte()
    Public Property Removed As New Dictionary(Of String, Integer) From {{"Kiht", 0}, {"Joonetüüp", 0}, {"Tekst", 0}, {"Mõõdud", 0}, {"Täited", 0}, {"Muud", 0}}
    Public Property Layers As New List(Of String)
    Public Property Linetypes As New List(Of String)
    Public Property Warnings As New List(Of String)
    ' Mudeliruumi objektide arv puhastatud koopias (DrawingCleaner kasutab, kui netDxf koopiat ei loe: sobituspunktidega splain).
    Public Property KeptCount As Integer

    Public Shared Function Read(snapshot As Byte(), options As CleaningOptions) As DwgCleaningInput
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim result As New DwgCleaningInput, notes As New List(Of String), rejected As New List(Of String)
        Dim recoveredStyle As Boolean
        ' Geomeetriat mitte mõjutavad lugeja teated (DwgNotices) koondatakse üheks reaks: 15.12.2026 täitis ühe joonise 70 rida "Field … not found".
        Dim harmless = 0
        Dim notify As NotificationEventHandler = Sub(sender, item)
                                                     Dim message = item.NotificationType.ToString() & ": " & item.Message
                                                     If item.NotificationType = NotificationType.None Then Return
                                                     If item.Exception Is Nothing AndAlso DwgNotices.IsHarmless(item.Message) Then
                                                         harmless += 1
                                                         Return
                                                     End If
                                                     If KnownNotice(item, options.RemoveDimensions, recoveredStyle) Then
                                                         notes.Add(message)
                                                     ElseIf item.NotificationType <> NotificationType.NotImplemented AndAlso item.NotificationType <> NotificationType.NotSupported AndAlso item.NotificationType <> NotificationType.Error AndAlso item.NotificationType <> NotificationType.Warning AndAlso item.Exception Is Nothing Then
                                                         notes.Add(message)
                                                     Else
                                                         rejected.Add(message)
                                                     End If
                                                 End Sub
        Dim original As CadDocument
        Using stream As New MemoryStream(snapshot, False)
            original = DwgReader.Read(stream, New DwgReaderConfiguration With {.Failsafe = True, .KeepUnknownEntities = True, .KeepUnknownNonGraphicalObjects = True, .IgnoreProxyGraphics = False}, notify)
        End Using
        If rejected.Count > 0 Then Throw New InvalidDataException("DWG puhastaja ei saa kinnitada kõigi jooniseobjektide lugemist: " & ShortList(rejected))
        If original.Entities.Count = 0 Then Throw New InvalidDataException("DWG mudeliruum on tühi.")
        Dim referenced As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim supported As New HashSet(Of String)(StringComparer.Ordinal) From {"LINE", "ARC", "CIRCLE", "LWPOLYLINE", "POLYLINE", "TEXT", "MTEXT", "INSERT", "ATTRIB", "ATTDEF", "ELLIPSE", "SPLINE", "DIMENSION", "HATCH", "POINT", "SOLID", "TRACE", "LEADER"}
        Dim validate As Action(Of IEnumerable(Of CadEntity)) = Nothing
        validate = Sub(entities)
                       For Each entity In entities
                           If Not result.Layers.Contains(entity.Layer.Name, StringComparer.OrdinalIgnoreCase) Then result.Layers.Add(entity.Layer.Name)
                           Dim linetypeName = EffectiveLinetype(entity)
                           If Not result.Linetypes.Contains(linetypeName, StringComparer.OrdinalIgnoreCase) Then result.Linetypes.Add(linetypeName)
                           If RemovalReason(entity, options) IsNot Nothing Then Continue For
                           If Not supported.Contains(entity.ObjectName) Then
                               If {"MULTILEADER", "MLEADER", "TOLERANCE", "ARC_DIMENSION", "LARGE_RADIAL_DIMENSION"}.Contains(entity.ObjectName) Then Throw New NotSupportedException("DWG mudelis on viide või mõõt " & entity.ObjectName & ", mida puhastaja ei saa säilitada. Märgi valik 'Eemalda mõõdud ja viitejooned'.")
                               If entity.ObjectName = "ACAD_TABLE" Then Throw New NotSupportedException("DWG mudelis on tabel (ACAD_TABLE), mida puhastaja ei saa säilitada. Märgi valik 'Eemalda tekstid'.")
                               If {"3DSOLID", "BODY", "REGION", "SURFACE", "MESH"}.Contains(entity.ObjectName) Then Throw New NotSupportedException("DWG mudelis on 3D-objekt " & entity.ObjectName & ", mida puhastaja ei saa säilitada. 3D-keha lahtivoltimiseks kasuta STEP-i ja Painutust.")
                               Throw New NotSupportedException("DWG mudelis on puhastajale toetamata objekt " & entity.ObjectName & " (kiht " & entity.Layer.Name & "). Eemalda see kiht puhastaja kihtide loendis või salvesta joonis CAD-is lihtsate joontena (EXPLODE).")
                           End If
                           If TypeOf entity Is Insert Then
                               Dim block = DirectCast(entity, Insert).Block
                               If block.IsDynamic OrElse block.BlockEntity.Flags.HasFlag(ACadSharp.Blocks.BlockTypeFlags.XRef) OrElse block.BlockEntity.Flags.HasFlag(ACadSharp.Blocks.BlockTypeFlags.XRefOverlay) Then Throw New NotSupportedException("DWG sisaldab dünaamilist plokki või välisviidet: " & block.Name & ". Kasuta täielikku CAD-teisendajat.")
                               If referenced.Add(block.Name) Then validate(block.Entities)
                           End If
                       Next
                   End Sub
        validate(original.Entities)
        Dim cleaned As New CadDocument
        cleaned.Header.InsUnits = original.Header.InsUnits
        ' ACadSharp emits spline hatch fit data; use a DXF version that defines it.
        ' R14 DXFs cannot be read by netDxf, and 2000 mislabels that hatch data.
        cleaned.Header.Version = ACadVersion.AC1027
        For Each entity In original.Entities
            Dim reason = RemovalReason(entity, options)
            If reason IsNot Nothing Then
                result.Removed(reason) += 1
            Else
                cleaned.Entities.Add(DirectCast(entity.Clone(), CadEntity))
            End If
        Next
        Dim removedNested = 0
        For Each block In cleaned.BlockRecords
            If block.Name.Equals("*Model_Space", StringComparison.OrdinalIgnoreCase) OrElse block.Name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) Then Continue For
            For Each entity In block.Entities.ToList()
                If RemovalReason(entity, options) IsNot Nothing Then
                    block.Entities.Remove(entity) : removedNested += 1
                End If
            Next
        Next
        If options.RemoveText Then
            For Each block In cleaned.BlockRecords
                For Each insert In block.Entities.OfType(Of Insert)()
                    For Each attribute In insert.Attributes.ToList()
                        insert.Attributes.Remove(attribute) : removedNested += 1
                    Next
                Next
            Next
        End If
        result.KeptCount = cleaned.Entities.Count
        Dim expected = NativeDwgConversion.DescribeStructure(cleaned)
        rejected.Clear()
        Dim strictNotify As NotificationEventHandler = Sub(sender, item)
                                                           If item.Exception IsNot Nothing OrElse {NotificationType.Warning, NotificationType.Error, NotificationType.NotImplemented, NotificationType.NotSupported}.Contains(item.NotificationType) Then rejected.Add(item.Message)
                                                       End Sub
        Using stream As New MemoryStream
            DxfWriter.Write(stream, cleaned, False, Nothing, strictNotify)
            result.Data = stream.ToArray()
        End Using
        Using stream As New MemoryStream(result.Data, False)
            Dim reread = DxfReader.Read(stream, strictNotify)
            If NativeDwgConversion.DescribeStructure(reread) <> expected Then Throw New InvalidDataException("DWG puhastuse DXF-i geomeetria, plokid või ühikud muutusid kirjutamisel.")
        End Using
        If rejected.Count > 0 Then Throw New InvalidDataException("DWG puhastuskoopiat ei saanud kadudeta koostada: " & ShortList(rejected))
        result.Warnings.Add("DWG-st koostati mudeliruumi puhastuskoopia; paberiruumi paigutused ei kuulu väljundisse. Painutatud detailide 2D-vaated säilivad ega muutu lõikepinnalaotuseks; algne DWG säilib.")
        If removedNested > 0 Then result.Warnings.Add("Plokkide seest eemaldati valitud reeglite järgi " & removedNested.ToString() & " teksti-, mõõdu-, täite- või kihiobjekti/atribuuti; ülejäänud plokigeomeetria säilib.")
        Dim proxies = original.Entities.Where(Function(e) e.ObjectName = "ACAD_PROXY_ENTITY" AndAlso RemovalReason(e, options) = "Muud").ToList()
        Dim masks = original.Entities.Where(Function(e) e.ObjectName = "WIPEOUT" AndAlso RemovalReason(e, options) = "Muud").Count()
        Dim oleCount = result.Removed("Muud") - proxies.Count - masks
        If masks > 0 Then result.Warnings.Add("Kattemaske (WIPEOUT) eemaldati " & masks.ToString() & ": mask ei ole lõikegeomeetria. Selle all olnud jooned on failis alles – kontrolli eelvaates.")
        If oleCount > 0 Then result.Warnings.Add("Manustatud OLE-objekte (nt logo nurgatemplis) eemaldati " & oleCount.ToString() & ": need ei ole lõikegeomeetria.")
        If proxies.Count > 0 Then result.Warnings.Add("Eemaldati " & proxies.Count.ToString() & " CAD-rakenduse objekti (ACAD_PROXY_ENTITY, nt AutoCAD Mechanicu sümbol; kiht " &
            String.Join(", ", proxies.Select(Function(e) e.Layer.Name).Distinct()) & "): neid ei saa lugeda. Kontrolli eelvaates, et lõikegeomeetria on alles.")
        If recoveredStyle Then result.Warnings.Add("Taastati lugemine pärast nullkõrgusega DIMSTYLE-i viga. Mõõduobjektid eemaldati kasutaja puhastusvaliku järgi; joonise geomeetriat ei tasandatud ega lahtivolditud.")
        result.Warnings.AddRange(notes.Distinct())
        If harmless > 0 Then result.Warnings.Add("DWG-lugeja jättis vahele " & harmless.ToString() & " tehnilist kirjet (tabelite väljad, rakenduste andmed): geomeetriat need ei mõjuta.")
        If original.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Unitless OrElse original.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Inches Then result.Warnings.Add("DWG ühikud on " & original.Header.InsUnits.ToString() & ". Mõõtkava säilitati; kontrolli enne lõikamist tegelikke mõõte.")
        Return result
    End Function

    ' Teadete loetelu tabelisse/teatesse (enne tuli sadu ridu): erinevad teated, kuni 3, ja ülejäänute arv.
    Friend Shared Function ShortList(messages As IEnumerable(Of String)) As String
        Dim distinct = messages.Distinct().ToList()
        Dim shown = String.Join(" | ", distinct.Take(3))
        Return If(distinct.Count > 3, shown & " | … (veel " & (distinct.Count - 3).ToString() & " teadet)", shown)
    End Function

    ''' <summary>Algne DWG ACadSharp-i dokumendiks sama lugeja seadetega mis puhastajal (viidetega joonise lugemiseks, LeaderPlateDrawing).
    ''' Teated, mis võivad tähendada kadunud geomeetriat, lükkavad faili tagasi nagu Read.</summary>
    Friend Shared Function ReadDocument(snapshot As Byte()) As CadDocument
        Return ReadDocument(snapshot, Nothing)
    End Function

    ''' <summary>Sama lugeja ja seaded. notices = Nothing: teated lükkavad faili tagasi (nagu üleval). notices antud (laseri ettevalmistus):
    ''' fail loetakse, teated kogutakse sinna ja kutsuja otsustab (märkuste või „Kontrolli“ olekuga).</summary>
    Friend Shared Function ReadDocument(snapshot As Byte(), notices As List(Of String)) As CadDocument
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Dim rejected As New List(Of String)
        Dim recoveredStyle As Boolean
        Dim notify As NotificationEventHandler = Sub(sender, item)
                                                     If item.NotificationType = NotificationType.None Then Return
                                                     If KnownNotice(item, True, recoveredStyle) Then Return
                                                     If item.NotificationType = NotificationType.NotImplemented OrElse item.NotificationType = NotificationType.NotSupported OrElse item.NotificationType = NotificationType.Error OrElse item.NotificationType = NotificationType.Warning OrElse item.Exception IsNot Nothing Then
                                                         rejected.Add(item.NotificationType.ToString() & ": " & item.Message)
                                                     End If
                                                 End Sub
        Dim document As CadDocument
        Using stream As New MemoryStream(snapshot, False)
            document = DwgReader.Read(stream, New DwgReaderConfiguration With {.Failsafe = True, .KeepUnknownEntities = True, .KeepUnknownNonGraphicalObjects = True, .IgnoreProxyGraphics = False}, notify)
        End Using
        If notices IsNot Nothing Then
            notices.AddRange(rejected)
            Return document
        End If
        If rejected.Count > 0 Then Throw New InvalidDataException("DWG-d ei saanud kadudeta lugeda: " & ShortList(rejected))
        Return document
    End Function

    ' Objekti tegelik joonetüüp: ByLayer korral kihi joonetüüp (nagu DrawingCleaner.EffectiveLinetype).
    Private Shared Function EffectiveLinetype(entity As CadEntity) As String
        Dim own = If(entity.LineType?.Name, "ByLayer")
        If own.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) Then Return If(entity.Layer?.LineType?.Name, "Continuous")
        Return own
    End Function

    Private Shared Function RemovalReason(entity As CadEntity, options As CleaningOptions) As String
        If options.ExcludedLayers.Contains(entity.Layer.Name) Then Return "Kiht"
        If options.ExcludedLinetypes.Count > 0 AndAlso options.ExcludedLinetypes.Contains(EffectiveLinetype(entity)) Then Return "Joonetüüp"
        If options.RemoveDimensions AndAlso (TypeOf entity Is Dimension OrElse TypeOf entity Is Leader OrElse entity.ObjectName = "LARGE_RADIAL_DIMENSION" OrElse entity.ObjectName = "MULTILEADER" OrElse entity.ObjectName = "MLEADER" OrElse entity.ObjectName = "TOLERANCE" OrElse entity.ObjectName = "ARC_DIMENSION") Then Return "Mõõdud"
        If options.RemoveText AndAlso (TypeOf entity Is TextEntity OrElse TypeOf entity Is MText) Then Return "Tekst"
        ' Tabel (ACAD_TABLE, nt tükitabel) on tekst nagu DXF-puhastajas (DrawingCleaner.RemoveSelectedMultileaders); 15.12.2026 lükkas DWG tagasi.
        If options.RemoveText AndAlso entity.ObjectName = "ACAD_TABLE" Then Return "Tekst"
        If options.RemoveHatches AndAlso TypeOf entity Is Hatch Then Return "Täited"
        ' Manustatud OLE-objekt (nt logo nurgatemplis) ei ole lõikegeomeetria; DXF-puhastaja eemaldab selle samuti alati.
        If entity.ObjectName = "OLE2FRAME" Then Return "Muud"
        ' Kattemask (WIPEOUT) peidab CAD-is enda all olevaid jooni, lõikegeomeetria see ei ole: eemaldatakse alati (DXF-puhastaja teeb sama).
        If entity.ObjectName = "WIPEOUT" Then Return "Muud"
        ' 15.12.2026 (1.12.30): rakenduse objekt (ACAD_PROXY_ENTITY, nt AutoCAD Mechanicu pinnakaredus-, keevitus- või viitesümbol kihil AM_5)
        ' ei ole loetav ega säilitatav. Mõõtude/viidete eemaldamisel eemaldatakse see koos märgetega ja aruandes on hoiatus kihi nimega;
        ' ilma selle valikuta lükkab puhastaja joonise endiselt tagasi (võib olla geomeetria).
        If options.RemoveDimensions AndAlso entity.ObjectName = "ACAD_PROXY_ENTITY" Then Return "Muud"
        Return Nothing
    End Function

    Private Shared Function KnownNotice(item As NotificationEventArgs, removeDimensions As Boolean, ByRef recovered As Boolean) As Boolean
        If item.Exception IsNot Nothing Then
            Dim failure = TryCast(item.Exception.GetBaseException(), ArgumentOutOfRangeException)
            If removeDimensions AndAlso failure IsNot Nothing AndAlso failure.Message.Contains("TextHeight", StringComparison.Ordinal) AndAlso Convert.ToDouble(failure.ActualValue, Globalization.CultureInfo.InvariantCulture) = 0 AndAlso If(failure.StackTrace, "").Contains("readDimStyle", StringComparison.Ordinal) Then
                recovered = True : Return True
            End If
            Return False
        End If
        If item.NotificationType <> NotificationType.Warning Then Return False
        Dim message = item.Message
        If DwgNotices.IsHarmless(message) Then Return True
        If {"ACadSharp.Objects.XRecord does not implement IDxfClassDefined", "ACadSharp.Entities.Hatch does not implement IDxfClassDefined"}.Contains(message) Then Return True
        If Regex.IsMatch(message, "^Unlisted object with DXF name (RAPIDRTRENDERSETTINGS|MENTALRAYRENDERSETTINGS|ACDBDETAILVIEWSTYLE|ACDBSECTIONVIEWSTYLE) has been read as an UnknownNonGraphicalObject$") Then Return True
        If removeDimensions AndAlso message = "Unlisted object with DXF name LARGE_RADIAL_DIMENSION has been read as an UnknownEntity" Then Return True
        If recovered AndAlso removeDimensions AndAlso message.StartsWith("ACadSharp.Tables.DimensionStyle table reference", StringComparison.Ordinal) AndAlso (message.Contains("ACadSharp.Entities.Leader", StringComparison.Ordinal) OrElse message.Contains("ACadSharp.Entities.Dimension", StringComparison.Ordinal)) Then Return True
        If message.StartsWith("ACadSharp.Tables.TextStyle table reference", StringComparison.Ordinal) AndAlso message.EndsWith("ACadSharp.Objects.TableStyle+CellStyle", StringComparison.Ordinal) Then Return True
        If message.StartsWith("Entity in SortEntitiesTable ", StringComparison.Ordinal) AndAlso message.Contains(" not found ", StringComparison.Ordinal) Then Return True
        Return False
    End Function
End Class
