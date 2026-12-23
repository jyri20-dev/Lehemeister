# CADability Lehemeistris

Kaustas `lib` on avatud lähtekoodiga 3D CAD tuuma **CADability** valmis ehitatud teegid (MIT litsents, vt `LICENSE.txt` ja `LICENSES/`):

| Fail | Suurus (baiti) | MD5 |
|---|---|---|
| `lib/CADability.dll` | 5125120 | a0d24fb524d05ab92fadbc1cc1e13ed9 |
| `lib/CADability.Forms.dll` | 389632 | 9ed2dcebb1560ead18b189cb8162ce34 |
| `lib/CADability.Printing.Gdi.dll` | 54784 | cc8af6dea7e25f9111efe2ba4e26ffd9 |

Lehemeister kasutab neid Joonestuse saki režiimis „2D/3D joonestus“ (`DxfSorter.App/CadWorkspace.vb`); `DxfSorter.App.vbproj` viitab neile otse. `MathNet.Numerics` 5.0.0 (CADability sõltuvus) tuleb NuGetist.

## Millest need on ehitatud

- Allikas: https://github.com/FriendsOfCADability/CADability
- Versioon 2.1.0, lähtekoodi seis 22.12.2026 (commit d0c6d86).
- Kolm projekti: `CADability` (tuum), `CADability.Printing.Gdi` (printimine), `CADability.Forms` (Windows.Forms liides).
- Ehitatud 23.12.2026 .NET 8 SDK-ga, konfiguratsioon Release, kaustas `ehitus` olevate projektifailidega.

## Mida on ülesvoolu lähtekoodis muudetud

1. `CADability/ImportDxf.cs` – üks rida: `if (row.Cells[c].MergedValue && ...` → `if (System.Convert.ToInt32(row.Cells[c].MergedValue) != 0 && ...`. ACadSharp 3.8.0-s on `MergedValue` arv (ülesvoolu ACadSharpi harus tõeväärtus). Nii töötab tuum sama ACadSharp 3.8.0-ga, mida Lehemeister mujal kasutab; teist ACadSharpi ei ole.
2. `CADability/Properties/AssemblyInfo.cs` – `InternalsVisibleTo("CADability.Forms")` ja `InternalsVisibleTo("CADability.Printing.Gdi")` ilma avaliku võtmeta, sest teeke ei allkirjastata.
3. Projektifailid on meie omad (`ehitus/*.csproj.txt`): .NET 8 (ülesvoolu Forms-kiht on .NET 10), silumiskood (`#if DEBUG`) välja lülitatud, hoiatused välja lülitatud.

Muud lähtekoodi ei ole muudetud. Kaasa ei ole ehitatud ülesvoolu ACadSharpi haru, teste, dokumentatsiooni ega näidisrakendust.

## Uuesti ehitamine (kui tuuma on vaja muuta või uuendada)

1. `git clone https://github.com/FriendsOfCADability/CADability` (ilma alammooduliteta).
2. Tee punktide 1 ja 2 muudatused.
3. Asenda kolme projekti `.csproj` failid kausta `ehitus` omadega (eemalda nimest `.txt`).
4. `dotnet build CADability.Forms -c Release` ja kopeeri kolm DLL-i kausta `lib`.

## Kasutatud teegid ja litsentsid

- CADability – MIT, Copyright (c) 2020 SOFA GmbH (`LICENSE.txt`).
- Hershey fondid (tuuma sees joonfondid) – `HERSHEY-FONTS.txt`, `LICENSES/LicenseRef-Hershey.txt`.
- Ülesvoolu ülejäänud litsentsitekstid – `LICENSES/`.
- MathNet.Numerics 5.0.0 – MIT (`../MathNet-LICENSE.txt`).
- ACadSharp 3.8.0 – MIT (`../ACadSharp-LICENSE.txt`).
