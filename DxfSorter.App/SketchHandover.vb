''' <summary>1.44.1: detail, mille Painutus annab Joonestusele (või Joonestuse 3D oma lahtilaotus 2D joonisele).</summary>
Friend NotInheritable Class SketchHandover
    ''' <summary>Ajutine fail: lahtilaotuse DXF või STEP-mudel.</summary>
    Public Property FileName As String
    ''' <summary>True: avaneb 2D joonisena. False: 3D mudelina.</summary>
    Public Property Flat As Boolean
    ''' <summary>Painutuses valitud materjal: sama tööriist ja mahaarvamine ka Joonestuses.</summary>
    Public Property Material As String = ""
    ''' <summary>Painutuses kehtiv paksus, kui joonisel seda kirjas ei ole.</summary>
    Public Property Thickness As Double
    ''' <summary>Ainult 3D: FileName on lahtilaotus, millest detail volditakse; kui see ei õnnestu, kirjutab see funktsioon valmis mudeli STEP-ina.</summary>
    Public Property SolidFile As Func(Of String)
End Class
