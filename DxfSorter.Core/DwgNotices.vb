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
' 14.12.2026 (1.12.22): XRECORD-i sees olev viide puuduvale objektile (rakenduse lisaandmed, nt 360|109 või 340|0) ja topelt VPORT-kirje
' (ekraani vaateakna seadistus) ei kanna geomeetriat; samuti DXF-i kirjutamisel vanema versiooni jaoks liiga pikk APPID nimi (nt
' ACAD_DSTYLE_DIMANGULAR_EXTENSION R2000-s) ja sellest tulenev puuduv APPID lisaandmetes (XDATA). Need lükkasid 35 päris DWG-d eraldajas ja puhastajas tagasi; geomeetria
' võrdlus (DescribeStructure) jääb otsustajaks. Kontroll: CadInputRegression (HarmlessNoticeRules).
' 15.12.2026 (1.12.30): tabeli sisu objekt TABLECONTENT (tabel ise on ACAD_TABLE, mis puhastajas eemaldatakse) ja väljaloendi viide
' puuduvale väljale (FieldList, tiitliploki automaatväljad) ei kanna geomeetriat; need lükkasid puhastajas 3 päris DWG-d tagasi.
' Sõnastiku puuduv kirje (nt AutoCAD Mechanicu seaded AMG/AcMgSettings) on mittegraafiline andmeobjekt (1.12.31).
Public Module DwgNotices
    Private ReadOnly Harmless As Regex() = {
        New Regex("^Reactor with handle [0-9A-F]+ not found$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name (RAPIDRTRENDERSETTINGS|MENTALRAYRENDERSETTINGS|ACDBDETAILVIEWSTYLE|ACDBSECTIONVIEWSTYLE) has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name (ACDBASSOC[A-Z0-9_]*|ACDBPERSSUBENTMANAGER|ACDB_[A-Z0-9_]*|ACAD_EVALUATION_GRAPH|BLOCK[A-Z0-9_]*(PARAMETER|ACTION|GRIP|VISIBILITY[A-Z0-9_]*|REPRESENTATION[A-Z0-9_]*|PROPERTIES[A-Z0-9_]*|USERPARAMETER|LOOKUP[A-Z0-9_]*)|ACDBNAVISWORKSMODELDEF|GEODATA|LIGHTLIST|SUN|SUNSTUDY|RENDERENVIRONMENT|RENDERGLOBAL|RENDERENTRY|FIELD|FIELDLIST|SCALE|DATATABLE|TABLESTYLE|MLEADERSTYLE|CELLSTYLEMAP|ACDBPLACEHOLDER|LAYER_INDEX|SPATIAL_INDEX|SPATIAL_FILTER|IDBUFFER|WIPEOUTVARIABLES|VBA_PROJECT|ACAD_PROXY_OBJECT|ACDBASSOCNETWORK) has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.Tables\.TextStyle table reference .*ACadSharp\.Objects\.TableStyle\+CellStyle$", RegexOptions.CultureInvariant),
        New Regex("^Entity in SortEntitiesTable .* not found ", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.(Objects\.XRecord|Entities\.Hatch) does not implement IDxfClassDefined$", RegexOptions.CultureInvariant),
        New Regex("^Object not implemented : ACadSharp\.Objects\.[A-Za-z0-9_+.]+$", RegexOptions.CultureInvariant),
        New Regex("^XRecord reference not found [0-9]+\|[0-9A-Fa-f]+$", RegexOptions.CultureInvariant),
        New Regex("^Duplicated entry with name .+ found in VPORT$", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.Tables\.AppId with name [A-Za-z0-9_$-]+ is not valid for version AC[0-9]{4}\.$", RegexOptions.CultureInvariant),
        New Regex("^AppId in extended data with handle [A-Za-z0-9_$-]+ not found$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name TABLECONTENT has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^Field [0-9A-Fa-f]+ not found for FieldList [0-9A-Fa-f]+$", RegexOptions.CultureInvariant),
        New Regex("^Entry not found [A-Za-z0-9_$*-]+\|[0-9A-Fa-f]+ for dictionary [A-Za-z0-9_$*-]+\|[0-9A-Fa-f]+$", RegexOptions.CultureInvariant)}

    Public Function IsHarmless(message As String) As Boolean
        Return message IsNot Nothing AndAlso Harmless.Any(Function(rule) rule.IsMatch(message))
    End Function
End Module
