Imports System.Text.RegularExpressions

' ACadSharp-i DWG lugemise ja DXF-i kirjutamise teated, mis ei mõjuta mudeliruumi geomeetriat: puuduva reaktori viide, tundmatu
' vaate- või renderdusstiili objekt, tabelistiili lahtri tekstistiil, joonistusjärjestuse tabeli puuduv objekt ning mõõdu seose
' (DimensionAssociation) ja visuaalse stiili objektid, mida DXF-i ei kirjutata. AutoCADi päris DWG-des
' on need tavalised (1.0.5 J7: "DXF ja DWG alates AutoCAD 2004"). NativeDwgConversion ei lükka DWG-d nende tõttu tagasi (ka CAD-import mitte);
' DwgCleaningInput võtab need vastu (puuduv reaktor ei lükka puhastajat enam tagasi) ja näitab hoiatustena. Iga muu hoiatus või viga lükkab
' teisenduse endiselt tagasi ja teisenduse järel kontrollitakse struktuuri nagu varem.
' Kontrollid: CadInputRegression (HarmlessNoticesEndToEnd, MissingReactorDwg, HarmlessNoticeRules).
Public Module DwgNotices
    Private ReadOnly Harmless As Regex() = {
        New Regex("^Reactor with handle [0-9A-F]+ not found$", RegexOptions.CultureInvariant),
        New Regex("^Unlisted object with DXF name (RAPIDRTRENDERSETTINGS|MENTALRAYRENDERSETTINGS|ACDBDETAILVIEWSTYLE|ACDBSECTIONVIEWSTYLE) has been read as an UnknownNonGraphicalObject$", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.Tables\.TextStyle table reference .*ACadSharp\.Objects\.TableStyle\+CellStyle$", RegexOptions.CultureInvariant),
        New Regex("^Entity in SortEntitiesTable .* not found ", RegexOptions.CultureInvariant),
        New Regex("^ACadSharp\.(Objects\.XRecord|Entities\.Hatch) does not implement IDxfClassDefined$", RegexOptions.CultureInvariant),
        New Regex("^Object not implemented : ACadSharp\.Objects\.(DimensionAssociation|VisualStyle)$", RegexOptions.CultureInvariant)}

    Public Function IsHarmless(message As String) As Boolean
        Return message IsNot Nothing AndAlso Harmless.Any(Function(rule) rule.IsMatch(message))
    End Function
End Module
