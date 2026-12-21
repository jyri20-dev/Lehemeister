Imports System.Globalization
Imports System.Text.RegularExpressions

Namespace Bending

    ' Robotpainutus (kasutaja 21.12.2026: "Meil ka robot painutust"): TRUMPF TruBend 5130 (130 t, painutuspikkus 3230 mm) koos
    ' BendMaster BM60 robotiga, programmid TecZone Bendis (pingi nimi "Robot Painutus").
    ' Tööriistad on TecZone'i nimekirjast "Robot1 tools" (.btools): matriits EV W<V>/<V nurk> R<õla raadius>, tempel OW... R<raadius>/<nurk> H<kõrgus>.
    ' Pikkused on failis Rules/tooriistade_pikkused.csv (pink Robot Painutus, kinnitamata: E).
    ' Materjalid on samad mis teistel pinkidel (paksuste valik), mahaarvamine tuleb pingi tabelist (Press/robot_painutus.csv) või valemist.
    ' Kokkupõrke simulatsiooni ja pingiprogrammi robotile ei tehta: robot haarab, keerab ja ladustab detaili TecZone'i programmi järgi.
    ' Tööriista väikseimat nurka (MinBendAngle) ei panda: Painutuse teated nimetavad seal Bystronicu andmeid.
    Public NotInheritable Class RobotPress
        Private Sub New()
        End Sub

        Public Shared ReadOnly DieNames As String() = {
            "EV W6/84 R0.6", "EV W10/84 R1", "EV003 W10/30 R3", "EV W30/80 R5", "EV W40/80 R5", "EV W50/80 R5"}
        Public Shared ReadOnly PunchNames As String() = {
            "OW200/K R1/86 H120", "OW203/S R4/60 H220", "OW261/S R6/60 H220", "OW302/S R3/28 H310"}

        Private Shared ReadOnly DiePattern As New Regex("W(?<v>\d+(?:\.\d+)?)/(?<a>\d+(?:\.\d+)?)\s+R(?<r>\d+(?:\.\d+)?)", RegexOptions.CultureInvariant)
        Private Shared ReadOnly PunchPattern As New Regex("\sR(?<r>\d+(?:\.\d+)?)/(?<a>\d+(?:\.\d+)?)", RegexOptions.CultureInvariant)
        Private Shared ReadOnly gate As New Object()
        Private Shared lastSource As BystronicData
        Private Shared lastData As BystronicData

        Public Shared Function DieFromName(name As String) As DieTool
            Dim match = DiePattern.Match(If(name, ""))
            If Not match.Success Then Return Nothing
            Return New DieTool With {.Name = name, .OpeningWidth = Value(match, "v"), .OpeningAngle = Value(match, "a"), .OpeningRadius = Value(match, "r")}
        End Function

        Public Shared Function PunchFromName(name As String) As PunchTool
            Dim match = PunchPattern.Match(If(name, ""))
            If Not match.Success Then Return Nothing
            Return New PunchTool With {.Name = name, .Radius = Value(match, "r")}
        End Function

        ''' <summary>Robotipingi andmed: allika materjalid ja robotipingi tööriistad. Sama allika korral sama objekt
        ''' (Painutus vahetab andmed ainult siis, kui objekt muutub).</summary>
        Public Shared Function Data(source As BystronicData) As BystronicData
            If source Is Nothing Then Return Nothing
            SyncLock gate
                If source Is lastSource AndAlso lastData IsNot Nothing Then Return lastData
                Dim result As New BystronicData With {.Origin = "Robot Painutus (TecZone Robot1 tools) · materjalid: " & source.Origin}
                result.Materials.AddRange(source.Materials)
                result.Dies.AddRange(DieNames.Select(AddressOf DieFromName).Where(Function(tool) tool IsNot Nothing))
                result.Punches.AddRange(PunchNames.Select(AddressOf PunchFromName).Where(Function(tool) tool IsNot Nothing))
                lastSource = source
                lastData = result
                Return result
            End SyncLock
        End Function

        Private Shared Function Value(match As Match, group As String) As Double
            Return Double.Parse(match.Groups(group).Value, NumberStyles.Float, CultureInfo.InvariantCulture)
        End Function
    End Class

End Namespace
