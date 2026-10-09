# CAD/PDF/STEP mootori seadistus Visual Studios

GitHubi lähtekood ei sisalda suurt binaarset Python/OCP mootorit. Kui käivitad `bin/Debug/net8.0-windows/DxfSorter.App.exe` ilma eelneva seadistuseta, ei saa kõverate/plokkide DXF-ettevalmistus, PDF-i teisendamine ega STEP-i tööriistad mootorit kasutada. Lihtsa 2D-DXF-i puhastamine ja kontuuride kontroll ei vaja Pythonit.

1. Windows x64 arvutis ava projekti juurkaust, kus on `DxfSorter.sln`.
2. Käivita **Setup-CadEngine.cmd**. Esimene kord laadib see alla ametliku Python 3.11.9 NuGet-käituse ning `cadquery-ocp-novtk==7.8.1.1.post1`, `ezdxf==1.4.4`, `pdfplumber==0.11.8` ja `reportlab==4.4.9` paketid. Internet on vajalik ainult paigaldamiseks või puuduva sõltuvuse parandamiseks.
3. Oota teadet, et mootor on valmis. Skript kontrollib pakettide versioone ja natiivteekide importimist. Korduskäivitus kasutab korras mootorit allalaadimiseta.
4. Koosta Visual Studio projekt uuesti (**Build → Rebuild Solution**) ja käivita **F5** või **Ctrl+F5**. Tööskriptid ja olemasolev `StepTools/runtime` kopeeritakse EXE kõrvale; muutmata faile ei kopeerita igal koostamisel uuesti.

PowerShellist saab sama teha käsuga `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Setup-CadEngine.ps1`. Mootor leitakse ka lähtekoodi juurkaustast; süsteemi `PATH`-i Pythonit ei valita automaatselt. Soovi korral osuta keskkonnamuutujaga `DXFSORTER_ENGINE_HOME` täieliku paketi või lähtekoodi juurkaustale, milles on `CadTools/cad_worker.py` ja `StepTools/runtime/python.exe`.

Rakenduse käivitamine ega tavaline `dotnet build` ei laadi mootoreid alla. Kui olemasolevas `StepTools/runtime` kaustas puudub `python.exe`, säilita või nimeta see katkine kaust ümber ning käivita seadistus uuesti. Kui Python töötab, aga CAD/PDF paketid puuduvad või on vanemad, uuendab seadistus need nõutud versioonideni.

**Valmispakett:** paki kogu `DxfSorter-Windows-<versioon>.zip` ühte kausta. Hoia EXE ning `CadTools` ja `StepTools/runtime` koos. Ära käivita EXE-t otse ZIP-i seest. `-DXF-only` pakett ei sisalda Python-mootorit; see ei võimalda PDF/STEP teisendamist ega plokkide/kõverate DXF-ettevalmistust. Täispaketi koostamiseks kasuta `Build-Exe.cmd`: see seadistab vajadusel mootori, kopeerib selle ja kontrollib avaldatud paketi terviklikkust enne ZIP-i loomist.

**DWG ja lahtivoltimine:** ACadSharp on .NET-rakenduses kaasas; ODA File Converter paigaldatakse ainult vajadusel DWG varuteeks. FreeCAD/SheetMetal paigaldatakse eraldi, sest need pole ühise Python-mootori osad. Nende failiteed valitakse CAD importimise aknas. Need pole tavalise DXF-i ettevalmistamiseks ega PDF-iks vajalikud.
