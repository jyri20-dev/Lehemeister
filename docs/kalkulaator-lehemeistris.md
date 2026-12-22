# Kalkulaator Lehemeistris

Alates Lehemeister 1.13.69-st avab päise **Kalkulaator** töövaate samas aknas. Pesituse, lõikeaja ja pakkumise tööriistu saab kasutada olemasolevate tööde kõrval. Kalkulaatori **DXF korrastaja** nupp viib tagasi Lehemeisteri eelmisesse vaatesse.

## Ehitamine ja NAS

Käivita `Build-Exe.cmd`. Windowsi väljundi kaustas olev `Lehemeister.exe` sisaldab nii Lehemeisterit kui ka Kalkulaatorit. Ava NAS-i veebis **Haldus → Seaded → Windowsi programm NAS-is** ja laadi see EXE üles. Windowsi paigalduspaki ZIP sisaldab EXE-d ja kasutusjuhendeid. Eraldi Kalkulaatori ZIP-i ehitus enam ei tekita.

Kalkulaatori andmed ja litsents jäävad sama Windowsi kasutaja alla. Esimesel avamisel kopeerib Lehemeister varasema kõrvalkausta või NAS-ist alla laaditud Kalkulaatori seaded uude kasutajakausta. Hilisemad uuendused ei kirjuta neid üle. Pakkumiste SQLite-andmebaas jääb oma senisesse asukohta. Kui Kalkulaatori seaded olid mõnes muus arvutis või teises kaustas, saab need üle tuua Kalkulaatori seadete impordist.

Olemasolev Kalkulaatori ühine andmeserver töötab edasi. Serveri värske paigalduspaki jaoks on endiselt `Calculaator/EHITA_WINDOWS.cmd`. Seda pakki on vaja serveri paigaldamisel või uuendamisel, mitte Lehemeisteri töökohale paigaldamisel. Valikuline OCR ja Pythoni import kasutavad olemasolevat importimiskeskkonda, kui see on paigaldatud.
