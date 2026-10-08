# STEP-tugi

STEP-koostude eraldaja kasutab Open CASCADE XCAF-andmemudelit.
Täispakett sisaldab Python 3.11 käitusmootorit ja OCP 7.8.1.1.post1 teeki.
Detailid ja valitud alamkoostud salvestatakse STEP-failidena; kogused tulevad komponentide esinemiste arvust.
Lähtekoodist käivitamisel valmista ühine CAD/PDF/STEP mootor ette hoidla juurkausta skriptiga `Setup-CadEngine.cmd`, seejärel koosta Visual Studio projekt uuesti. Skript on taaskäivitatav ja kontrollib ka PDF-i sõltuvusi; korras mootorit ei laadita uuesti alla. Tavaline rakenduse käivitus ega MSBuild mootorit ei paigalda.
Käsurea näide: `python step_splitter.py --input koost.step --output tulemus --include-assemblies`.
Failid `step-manifest.json` ja `step-manifest.csv` sisaldavad koostu struktuuri ning kogustabelit.
Täielikud juhised, piirangud, allikad ja litsentsid: [docs/step-support.md](../docs/step-support.md).
