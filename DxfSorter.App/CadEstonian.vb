Imports System.Collections.Generic

' 1.27.3: CADability käskude sisestusväljade ja omaduste nimed eesti keeles. CADability-l on ainult saksa ja inglise tekstid; kui
' Lehemeistri keel on eesti, asendatakse siin loetletud ingliskeelsed nimed (vasaku paneeli osa "Käsk: mõõdud ja valikud": käsu nimi,
' punktid, pikkus, nurk, omadused). Nimed, mida siin ei ole, jäävad inglise keelde. Rida: ingliskeelne nimi | eestikeelne nimi.
Friend NotInheritable Class CadEstonian

    Private Sub New()
    End Sub

    Private Shared done As Boolean

    Friend Shared Sub Apply()
        If done Then Return
        done = True
        If DxfSorter.UiText.Language <> "et" Then Return
        Try
            Dim names As New Dictionary(Of String, String)(StringComparer.Ordinal)
            For Each row In Pairs.Split(New Char() {ChrW(13), ChrW(10)}, StringSplitOptions.RemoveEmptyEntries)
                Dim cut = row.IndexOf("|"c)
                If cut > 0 Then names(row.Substring(0, cut).Trim()) = row.Substring(cut + 1).Trim()
            Next
            Using stream = GetType(CADability.Project).Assembly.GetManifestResourceStream("CADability.StringTableEnglish.xml")
                If stream Is Nothing Then
                    Diagnostics.EventInfo("Joonestus: eestikeelsed nimed", "CADability tekstitabelit ei leitud")
                    Return
                End If
                Dim table As New System.Xml.XmlDocument()
                table.Load(stream)
                Dim changed = 0
                For Each node As System.Xml.XmlNode In table.SelectNodes("/root/data/label")
                    Dim local As String = Nothing
                    If names.TryGetValue(node.InnerText.Trim(), local) Then
                        node.InnerText = local
                        changed += 1
                    End If
                Next
                CADability.UserInterface.StringTable.AddStrings(table)
                Diagnostics.EventInfo("Joonestus: eestikeelsed nimed", "asendatud " & changed.ToString(Globalization.CultureInfo.InvariantCulture))
            End Using
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException
            Diagnostics.EventInfo("Joonestus: eestikeelsed nimed", ex.Message)
        End Try
    End Sub

    Private Const Pairs As String = "
Line|Joon
Starting point|Alguspunkt
Ending point|Lõpp-punkt
X-value|X
Y-value|Y
Z-value|Z
Angle (in the X/Y plane)|Nurk (XY-tasandil)
Angle (to the X/Y plane)|Nurk (XY-tasandi suhtes)
Length|Pikkus
Ellipse: Center and radii|Ellips: keskpunkt ja raadiused
Center|Keskpunkt
1st Radius|1. raadius
2nd Radius|2. raadius
1st vertex|1. tipp
2nd vertex|2. tipp
Ellipse angle|Ellipsi nurk
Selected objects|Valitud objektid
Circle|Ring
Ellipse|Ellips
Display|Kuva
Selection frame|Valiku raam
Fixed point|Kinnispunkt
Handle size|Pideme suurus
Angle|Nurk
Direction|Suund
Face|Pind
Solid|Keha
Name|Nimi
Construct a point|Punkt
Circle: center and point on arc|Ring: keskpunkt ja punkt ringil
Point on arc|Punkt kaarel
Circle: two points|Ring: kaks punkti
Circle: two points and radius|Ring: kaks punkti ja raadius
Circle: three points|Ring: kolm punkti
Point of circle|Punkt ringil
1st Point of circle|1. punkt ringil
2nd Point of circle|2. punkt ringil
3rd Point of circle|3. punkt ringil
Circle: Center/radius|Ring: keskpunkt ja raadius
Radius|Raadius
Diameter|Läbimõõt
Circular arc: Center/radius|Kaar: keskpunkt ja raadius
Circular arc: 3 tangents|Kaar: kolm puutujat
Circular arc: 2 tangents and radius|Kaar: kaks puutujat ja raadius
Circular arc: 2 tangents and point|Kaar: kaks puutujat ja punkt
Circular arc: tangent, point and radius|Kaar: puutuja, punkt ja raadius
Circle: 3 tangents|Ring: kolm puutujat
Circle: 2 tangents and radius|Ring: kaks puutujat ja raadius
Circle: 2 tangents and point|Ring: kaks puutujat ja punkt
Circle: tangent, point and radius|Ring: puutuja, punkt ja raadius
Starting angle|Algusnurk
Ending angle|Lõppnurk
Circular arc: 2 points, radius|Kaar: kaks punkti ja raadius
Circular arc: 3 points|Kaar: kolm punkti
Point on circle|Punkt ringil
1st Point on circle|1. punkt ringil
2nd Point on circle|2. punkt ringil
3rd Point on circle|3. punkt ringil
Circular arc: center, starting and ending point|Kaar: keskpunkt, algus ja lõpp
Line: parallel at a distance|Joon: paralleelne kindlal kaugusel
Base line|Alusjoon
Distance|Kaugus
Line: parallel through a point|Joon: paralleelne läbi punkti
Point|Punkt
Line: double tangent|Joon: puutuja kahele ringile
Line: inclined tangent|Joon: puutuja nurga all
Line: tangent from a point|Joon: puutuja punktist
Tangential object|Puutuja objekt
2nd Tangential object|2. puutuja objekt
1st Tangential object|1. puutuja objekt
3rd Tangential object|3. puutuja objekt
Line: perpendicular to an object|Joon: risti objektiga
Base object|Alusobjekt
Line: perpendicular bisector|Joon: keskristsirge
Line: bisector of an angle|Joon: nurgapoolitaja
Line: point, length, direction|Joon: punkt, pikkus ja suund
Line: two points|Joon: kaks punkti
Bisector: Object|Nurgapoolitaja: objekt
Rectangle: Point/width/height/direction|Ristkülik: punkt, laius, kõrgus ja suund
Rectangle: 2 points/height|Ristkülik: kaks punkti ja kõrgus
Rectangle: 2 diagonal points|Ristkülik: kaks vastasnurka
Parallelogram: Point/2 directions|Rööpkülik: punkt ja kaks suunda
Center point|Keskpunkt
2nd Point|2. punkt
Diagonal point|Vastasnurk
Height|Kõrgus
Width|Laius
Main direction|Põhisuund
Secondary direction|Teine suund
Text: position|Tekst: asukoht
Text: 2 points|Tekst: kaks punkti
Reference point|Alguspunkt
Horizontal linear dimension|Horisontaalmõõt
Vertical linear dimension|Vertikaalmõõt
Inclined linear dimension|Kaldmõõt
Coordinate dimension|Koordinaatmõõt
Dimension line position|Mõõtjoone asukoht
Mode|Režiim
Dimension: Distance|Mõõt: kaugus
1st Object|1. objekt
2nd Object|2. objekt
Angular dimension (3 points)|Nurga mõõt (3 punkti)
1st angle point|1. nurgapunkt
2nd angle point|2. nurgapunkt
Angular dimension (4 points)|Nurga mõõt (4 punkti)
1st point|1. punkt
2nd point|2. punkt
3rd point|3. punkt
4th point|4. punkt
Angular dimension (objects)|Nurga mõõt (objektid)
Arc or line|Kaar või joon
Radius Dimension|Raadiuse mõõt
Diameter dimension|Läbimõõdu mõõt
Circle or arc|Ring või kaar
Object|Objekt
Annotation|Viide
Position|Asukoht
Text|Tekst
Label position|Viite asukoht
Hatching: Inner point|Viirutus: punkt kontuuri sees
Hatching: With holes|Viirutus: avadega
Hatching: Hull|Viirutus: väliskontuur
Inner point|Punkt sees
Circular arc|Kaar
Path|Kontuur
Polyline|Murdjoon
Vertices|Tipud
Vertex {0}|Tipp {0}
Polyline vertices|Murdjoone tipud
Vertex|Tipp
Move objects|Nihuta objekte
Offset|Nihe
Rotate objects|Pööra objekte
Axis|Telg
Scale objects|Skaleeri objekte
Fixpoint|Kinnispunkt
Factor|Tegur
X-factor|X-tegur
Y-factor|Y-tegur
Z-factor|Z-tegur
Distortion|Moonutus
Reflect objects|Peegelda objekte
Plane|Tasand
Trim object|Kärbi objekti
Split object|Poolita objekt
Trim|Kärbi
Trim destination|Kärpimise piir
Extend object|Pikenda objekti
Object to extend|Pikendatav objekt
Extend to|Pikenda kuni
Connect objects|Ühenda objektid
1st object|1. objekt
2nd object|2. objekt
Fillet objects|Ümarda nurk
Fillet multiple|Ümarda mitu nurka
Channel|Kanal
Chamfer objects|Faasi nurk
Chamfer multiple|Faasi mitu nurka
Position for chamfering|Faasi asukoht
Copy matrix|Kopeeri ridadesse
Copies to the right|Koopiaid paremale
Copies to the left|Koopiaid vasakule
Copies upward|Koopiaid üles
Copies downward|Koopiaid alla
Horizontal distance|Samm horisontaalis
Vertical distance|Samm vertikaalis
Copy circular|Kopeeri ringi
Number|Arv
Arrangement|Paigutus
Orientation mode|Pööramise viis
Point symbol|Punkti sümbol
Bold|Paks
Italic|Kaldkiri
Underlined|Allajoonitud
Crossed out|Läbikriipsutatud
Contents|Sisu
Location|Asukoht
Character size|Tähe suurus
Column width|Veeru laius
Text font|Kirjatüüp
Text format|Teksti vorming
Intermediate point|Vahepunkt
Ratio|Suhe
Intersection point|Lõikepunkt
Point on object|Punkt objektil
Distance of two points|Kahe punkti kaugus
Distance point to curve|Punkti kaugus joonest
Distance of two curves|Kahe joone kaugus
1st curve|1. joon
2nd curve|2. joon
Length of curve|Joone pikkus
Curve|Joon
Direction of a curve|Joone suund
Direction of 2 points|Kahe punkti suund
Offset vector|Nihkevektor
Polar|Polaarne
Line alignment|Rea joondus
Text alignment|Teksti joondus
Enter text|Sisesta tekst
Glyph angle|Tähe nurk
Line direction|Rea suund
Glyph direction|Tähe suund
Too many objects ({0:##})|Liiga palju objekte ({0:##})
Major radius|Suur raadius
Minor radius|Väike raadius
Major axis|Suur telg
Minor axis|Väike telg
Basis direction|Alussuund
Rectangle|Ristkülik
Parallelogram|Rööpkülik
Point dimensioning|Punkti mõõt
Reference dimensioning|Viitemõõt
Angular dimensioning|Nurga mõõt
Radius dimensioning|Raadiuse mõõt
Diameter dimensioning|Läbimõõdu mõõt
Coordinate dimensioning|Koordinaatmõõt
Points|Punktid
Plus tolerance|Plusstolerants
Minus tolerance|Miinustolerants
Prefix|Eesliide
Postfix|Järelliide
Alternate postfix|Teine järelliide
Text position|Teksti asukoht
Common properties|Ühised omadused
Line pattern|Joonetüüp
Various|Erinevad
Line width|Joone laius
Layer|Kiht
Color|Värv
Count|Arv
Dimension Block|Mõõdu plokk
Ending|Lõpp
Origin|Nullpunkt
X-direction|X-suund
Y-direction|Y-suund
Drawing plane|Joonestustasand
Area|Pindala
Base curve|Alusjoon
Through point|Läbi punkti
Equidistant|Samakaugus
Layer filter|Kihi filter
Color filter|Värvi filter
Line width filter|Joone laiuse filter
Line pattern filter|Joonetüübi filter
Hatch style filter|Viirutuse filter
Dimension style filter|Mõõdustiili filter
Filter|Filter
Extrude objects|Pressi objektid välja
Offset direction|Nihke suund
Offset distance|Nihke kaugus
Plane of extrusion|Väljapressimise tasand
Axis direction|Telje suund
Axis point|Telje punkt
Ellipse: Two points two directions|Ellips: kaks punkti ja kaks suunda
1st direction|1. suund
2nd direction|2. suund
Extrude face|Pressi pind välja
Rotate face|Pööra pind kehaks
Edges|Servad
Ruled solid|Joonpinnaga keha
1st path|1. kontuur
2nd path|2. kontuur
Insertion mode|Lisamise viis
Perpendicular, two points|Risti, kaks punkti
Point of direction|Suuna punkt
Location and normal|Asukoht ja normaal
Normal vector|Normaalvektor
By three points|Kolme punkti järgi
Height of extrusion|Väljapressimise kõrgus
Direction of extrusion|Väljapressimise suund
Curve of extrusion|Väljapressimise joon
Extrusion path|Väljapressimise tee
Axis of rotation|Pöörlemistelg
Face from object|Pind objektist
Sharp corners from|Teravad nurgad alates
Split curve|Jaga joon osadeks
Segment lengths|Lõikude pikkused
Segment {0:##}|Lõik {0:##}
Frame color|Raami värv
Hotspot color|Pideme värv
Select color|Valiku värv
Focus color|Fookuse värv
Selection width|Valiku laius
Transparency|Läbipaistvus
Drag distance|Lohistamise kaugus
Pick radius|Haaramise raadius
Fillet|Ümardus
Face-Edges|Pinna servad
Chamfer|Faas
Reference face|Aluspind
Distance 1|Kaugus 1
Distance 2|Kaugus 2
Push/pull faces|Tõmba pindu
Faces|Pinnad
Hollow out solid|Õõnesta keha
Openings|Avad
Wall thickness|Seina paksus
No wall is left: every face is an opening|Seina ei jää alles: iga pind on ava
The openings cannot be made|Avasid ei saa teha
The wall is too thick: no cavity is left|Sein on liiga paks: õõnsust ei jää
The result is not a closed solid|Tulemus ei ole kinnine keha
The solid cannot be hollowed out with these values|Nende väärtustega ei saa keha õõnestada
Solution {0}|Lahend {0}
Solid ({0})|Keha ({0})
Style|Stiil
Volume|Ruumala
Ruled face|Joonpind
Max. Gap|Suurim vahe
Box|Kast
Start point|Alguspunkt
Box lengths|Kasti mõõdud
Box directions|Kasti suunad
X-Direction|X-suund
Y-Direction|Y-suund
Z-Direction|Z-suund
Cylinder|Silinder
Cone|Koonus
1st radius|1. raadius
2nd radius|2. raadius
Sphere|Kera
Torus|Rõngas
Orbit radius|Rõnga raadius
Ring radius|Toru raadius
Plane in model|Tasand mudelis
Planar surface|Tasapind
Direction of a surface|Pinna suund
Surface|Pind
Reverse|Pööra ümber
Object types|Objektide liigid
End point|Lõpp-punkt
Arc Length|Kaare pikkus
Fast Feedback|Kiire eelvaade
Feedback Color|Eelvaate värv
distance|kaugus
Source plane|Lähtetasand
Target plane|Sihttasand
offset|nihe
Face edges|Pinna servad
Solid edges|Keha servad
Orientation|Suund
X-axis of the plane|Tasandi X-telg
Y-axis of the plane|Tasandi Y-telg
Regular polygon|Korrapärane hulknurk
Number of sides|Külgede arv
Side length|Külje pikkus
Outer radius|Välisraadius
Inner radius|Siseraadius
Polygon|Hulknurk
Attributes|Omadused
Thin|Peen
Continuous|Pidevjoon
Black|Must
Red|Punane
Blue|Sinine
Green|Roheline
Selected object|Valitud objekt
Properties|Omadused
Arc|Kaar
"
End Class
