Imports System.Text.RegularExpressions

' ACadSharp-i DWG lugemise ja DXF-i kirjutamise teated, mis ei mõjuta mudeliruumi geomeetriat: puuduva reaktori viide, tundmatu
' vaate- või renderdusstiili objekt, tabelistiili lahtri tekstistiil, joonistusjärjestuse tabeli puuduv objekt ning mõõdu seose
' (DimensionAssociation) ja visuaalse stiili objektid, mida DXF-i ei kirjutata. AutoCADi päris DWG-des
' on need tavalised (1.0.5 J7: "DXF ja DWG alates AutoCAD 2004"). NativeDwgConversion ei lükka DWG-d nende tõttu tagasi (ka CAD-import mitte);
' DwgCleaningInput võtab need vastu (puuduv reaktor ei lükka puhastajat enam tagasi) ja näitab hoiatustena. Iga muu hoiatus või viga lükkab
' teisenduse endiselt tagasi ja teisenduse järel kontrollitakse struktuuri nagu varem.
' Kontrollid: CadInputRegression (HarmlessNoticesEndToEnd, MissingReactorDwg, HarmlessNoticeRules).
' 26.11.2026: AutoCAD 2026 (AC1032) päris joonis andis ainult kahjutuid teateid, kuid netDxf-i taaslugemine (ploki SPLINE) lükkas
' teisenduse tagasi; see kontroll on nüüd teade, mitte otsustaja (NativeDwgConversion). Lisaks lubatakse uuemad mittegraafilised objektid.
' Reegel 3: AutoCAD 2018+ (AC1032) mittegraafilised objektid, mida ACadSharp 3.8.0 ei tunne: seoste võrk (parameetrilised piirangud), ploki
' esituse andmed, dünaamilise ploki parameetrid/tegevused, hindamisgraaf, renderdus-, valgustus- ja geoandmed, väljade ja mõõtkavade loendid.
' Ükski neist ei kanna mudeliruumi geomeetriat; graafiline tundmatu objekt (UnknownEntity) jääb endiselt ohtlikuks.
' Reegel 7: ACadSharp.Objects.* on mittegraafiline (DimensionAssociation, VisualStyle, uuemad stiili- ja seoseobjektid); ACadSharp.Entities.* mitte.
Public Module DwgNotices
    Private ReadOnly Harmless As Regex() = {
        New Regex("^Reactor with handle [0-9A-F]+ not found$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name (RAPIDRTRENDERSETTINGS|MENTALRAYRENDERSETTINGS|ACDBDETAILVIEWSTYLE|ACDBSECTIONVIEWSTYLE) has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name (ACDBASSOC[A-Z0-9_]*|ACDBPERSSUBENTMANAGER|ACDB_[A-Z0-9_]*|ACAD_EVALUATION_GRAPH|BLOCK[A-Z0-9_]*(PARAMETER|ACTION|GRIP|VISIBILITY[A-Z0-9_]*|REPRESENTATION[A-Z0-9_]*|PROPERTIES[A-Z0-9_]*|USERPARAMETER|LOOKUP[A-Z0-9_]*)|ACDBNAVISWORKSMODELDEF|GEODATA|LIGHTLIST|SUN|SUNSTUDY|RENDERENVIRONMENT|RENDERGLOBAL|RENDERENTRY|FIELD|FIELDLIST|SCALE|DATATABLE|TABLESTYLE|MLEADERSTYLE|CELLSTYLEMAP|ACDBPLACEHOLDER|LAYER_INDEX|SPATIAL_INDEX|SPATIAL_FILTER|IDBUFFER|WIPEOUTVARIABLES|VBA_PROJECT|ACAD_PROXY_OBJECT|ACDBASSOCNETWORK) has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.Tables\.TextStyle table reference .*ACadSharp\.Objects\.TableStyle\+CellStyle$", RegexOptions.CultureInvariant),
        New Regex("^Entity in SortEntitiesTable .* not found ", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.(Objects\.XRecord|Entities\.Hatch) does not implement IDxfClassDefined$", RegexOptions.CultureInvariant),
        New Regex("^Object not implemented : ACadSharp\.Objects\.[A-Za-z0-9_+.]+$", RegexOptions.CultureInvariant)}

    Public Function IsHarmless(message As String) As Boolean
        Return message IsNot Nothing AndAlso Harmless.Any(Function(rule) rule.IsMatch(message))
    End Function
End Module
