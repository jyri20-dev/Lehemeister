Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Globalization

' 1.27.3: Joonestuse lindi oma nupupildid. Pildid joonistatakse koodis (jooned, kaared, sõlmed) 24 × 24 ühiku ruudustikule ja
' venitatakse nupu suuruseks – nii on need terava servaga igal ekraani eraldusel (enne suurendati CADability 16 × 15 piksli pilte).
' Iga pilt on lühike käsurida: käsud eraldab semikoolon, arvud tühik. Väiketähed käsu ees: a = rõhuvärv, r = punane, g = roheline,
' o = abijoone oranž, s = hele täide, w = valge, d = kriipsjoon, h = peen joon. Käsud: L murdjoon, P kinnine kontuur, F täidetud
' hulknurk, C ring, K täidetud ring, E ellips, U ellipsi kaar, A kaar (keskpunkt, raadius, algusnurk, ulatus kraadides päripäeva),
' N sõlm, V nool, W kahe otsaga nool, R ristkülik, B täidetud ristkülik, T tekst (x, y, suurus, tekst), X rist.
Friend NotInheritable Class CadIcons

    Private Sub New()
    End Sub

    Private Shared ReadOnly Scripts As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
        {"sheetnew", "sF 2 15 12 10 22 14 12 20; P 2 15 12 10 22 14 12 20; L 2 15 2 17 12 22 12 20; L 12 22 22 16 22 14"},
        {"bendline", "P 2 7 15 4 22 17 9 20; hdL 8.5 5.5 15.5 18.5; aV 19 10 19 2"},
        {"bendpoints", "P 2 7 15 4 22 17 9 20; hdL 7 9 17 14; aK 7 9 1.7; aK 17 14 1.7"},
        {"bendchange", "hdL 3 19 14 19; aL 3 19 11 7; aA 3 19 8 304 56; aT 13 3 9 °"},
        {"foldnow", "sF 2 16 10 12 18 16 10 20; P 2 16 10 12 18 16 10 20; P 2 16 2 7 10 3 10 12; aV 21 14 21 5"},
        {"sheetdraw", "hdR 3 2 9 7; aV 13 5 19 5; aL 19 5 19 8; sF 2 17 12 12 22 16 12 21; P 2 17 12 12 22 16 12 21"},
        {"hem", "sF 2 14 12 19 22 12 12 8; P 2 14 12 19 22 12 12 8; asF 12 19 22 12 17 9 7 14; aP 12 19 22 12 17 9 7 14; aV 15 5 9 8"},
        {"wall", "sF 2 17 12 21 21 16 11 12; P 2 17 12 21 21 16 11 12; asF 12 21 21 16 21 5 12 10; aP 12 21 21 16 21 5 12 10; aV 5 11 5 3"},
        {"pulledge", "sF 2 14 11 18 17 14 8 10; P 2 14 11 18 17 14 8 10; aL 11 18 17 14; aV 15 17 21 21; hdL 17 14 21 11"},
        {"unfold", "L 3 5 3 12 9 12; aA 14 8 6 100 110; aF 15 1 15 6 19 3; aL 3 19 21 19; hdL 9 16 9 22"},
        {"flatdraw", "wF 4 3 17 3 20 6 20 21 4 21; P 4 3 17 3 20 6 20 21 4 21; aR 7 9 10 7; hdL 12 7 12 18"},
        {"sheetsolid", "L 2 6 2 12 8 12; aV 10 9 14 9; R 15 6 7 7; L 15 6 17 3 22 3 22 11; L 22 6 22 3"},
        {"solidsheet", "R 2 6 7 7; L 2 6 4 3 9 3 9 6; aV 11 9 15 9; L 17 6 17 12 22 12"},
        {"viewplan", "P 4 4 20 4 20 20 4 20; aC 12 12 3; aL 12 1 12 7; aL 12 17 12 23; aL 1 12 7 12; aL 17 12 23 12"},
        {"viewbottom", "P 4 8 12 12 20 8 20 16 12 20 4 16; asF 4 16 12 20 20 16 12 14; L 12 12 12 20"},
        {"viewback", "P 4 8 12 4 20 8 20 16 12 20 4 16; asF 12 4 20 8 20 16 12 12"},
        {"viewleft", "P 4 8 12 4 20 8 20 16 12 20 4 16; asF 4 8 12 4 12 12 4 16"},
        {"new", "wF 6 3 15 3 19 7 19 21 6 21; P 6 3 15 3 19 7 19 21 6 21; L 15 3 15 7 19 7"},
        {"open", "L 3 20 3 5 9 5 11 8 19 8 19 11; sF 3 20 6 11 22 11 19 20; P 3 20 6 11 22 11 19 20"},
        {"savedxf", "wF 4 4 17 4 20 7 20 20 4 20; P 4 4 17 4 20 7 20 20 4 20; R 8 4 7 4; aT 12 15 8 2D"},
        {"savestep", "wF 4 4 17 4 20 7 20 20 4 20; P 4 4 17 4 20 7 20 20 4 20; R 8 4 7 4; aT 12 15 8 3D"},
        {"undo", "L 19 19 19 12 15 8 8 8; aF 9 3.5 9 12.5 3 8"},
        {"redo", "L 5 19 5 12 9 8 16 8; aF 15 3.5 15 12.5 21 8"},
        {"delete", "rX 12 12 6"},
        {"calc", "R 5 2 14 20; hR 7.5 5 9 3.5; K 9 12.5 1.2; K 15 12.5 1.2; K 9 17.5 1.2; K 15 17.5 1.2"},
        {"erase", "hdL 3 19 13 9; rX 16 7 4.2; hL 3 21 21 21"},
        {"erasecontour", "hdP 3 9 12 9 12 20 3 20; rX 17 7 4"},
        {"eraseprop", "K 6 6 2.6; aK 6 12.5 2.6; gK 6 19 2.6; hL 11 6 15 6; hL 11 19 15 19; rX 17.5 12.5 3.8"},
        {"erasesmall", "hdC 6 17 2.4; hdC 13 19 1.6; hdR 8 10 3 3; rX 17 7 4"},
        {"eraseshort", "L 3 18 6 18; L 9 18 12 18; L 15 18 18 18; rX 12 9 4"},
        {"bevel2", "hdL 5 11 5 4 15 4; L 5 20 5 9; L 15 4 21 4; aL 5 9 15 4; hT 9 12 7 a; hT 12 17 7 b"},
        {"notch", "hdL 5 14 5 4 11 4; L 5 21 5 14; L 11 4 21 4; aL 5 14 11 14 11 4"},
        {"notchsq", "hdL 5 13 5 4 14 4; L 5 21 5 13; L 14 4 21 4; aL 5 13 14 13 14 4; aK 14 13 1.8"},
        {"sidenotch", "L 2 7 7 7; L 17 7 22 7; aL 7 7 7 17 17 17 17 7; hdL 7 7 17 7"},
        {"trinotch", "L 2 7 6 7; L 18 7 22 7; aL 6 7 12 18 18 7; hdL 6 7 18 7"},
        {"relief", "hdL 5 13 5 5 13 5; L 5 21 5 12; L 12 5 21 5; aA 5 5 7 0 90"},
        {"splitx", "L 3 20 20 4; L 4 5 21 19; rX 12 12 2.6; N 3 20; N 21 19"},
        {"combine", "L 3 16 11 12; L 11 12 21 7; gK 11 12 2.6"},
        {"closecontour", "L 13 4 4 4 4 20 20 20 20 11; adL 13 4 20 11; N 13 4; N 20 11"},
        {"movex", "hdR 2 8 7 8; R 14 8 7 8; aV 5 12 17 12"},
        {"movey", "hdR 8 15 8 7; R 8 2 8 7; aV 12 18 12 5"},
        {"copyx", "R 2 8 7 8; aR 14 8 7 8; aV 5 12 17 12"},
        {"copyy", "R 8 15 8 7; aR 8 2 8 7; aV 12 18 12 5"},
        {"copy2", "R 2 14 8 7; aR 13 3 8 7; aV 6 17 17 6"},
        {"rotate2", "A 9 14 6 60 250; aF 11 5.5 16 8.5 10.5 11.5; aV 12 12 21 3"},
        {"rotatecopy2", "R 3 14 6 6; aP 14 6 19 3 22 8 17 11; aA 12 14 8 190 90"},
        {"scale2", "hdR 3 11 10 10; R 3 15 6 6; aV 10 14 20 4"},
        {"scalecopy", "R 3 13 8 8; aR 8 3 13 13"},
        {"mirrorh", "P 5 10 19 10 5 4; hdL 2 12 22 12; aP 5 14 19 14 5 20"},
        {"mirrorv", "P 10 19 10 5 4 19; hdL 12 2 12 22; aP 14 19 14 5 20 19"},
        {"mirrorc", "P 3 10 10 10 10 3; aP 21 14 14 14 14 21; K 12 12 2"},
        {"mirrorcopy", "P 3 18 9 18 9 7; hdL 12 2 12 22; aP 21 18 15 18 15 7; aL 17 3 21 3; aL 19 1 19 5"},
        {"stretchx", "L 13 5 3 5 3 19 13 19; adL 13 5 20 5 20 19 13 19; aV 9 12 18 12"},
        {"stretchy", "L 5 11 5 21 19 21 19 11; adL 5 11 5 4 19 4 19 11; aV 12 17 12 6"},
        {"stretch2", "L 11 7 3 7 3 21 17 21 17 13; adL 11 7 21 3 17 13; aV 9 15 18 5"},
        {"circledia", "C 12 12 8; aL 4 12 20 12; N 12 12"},
        {"circleconc", "C 12 12 4.5; aC 12 12 8.5; K 12 12 1.4"},
        {"circlettp", "C 12 13 6; aL 3 21 9 3; aL 21 21 15 3; N 12 19"},
        {"circletpp", "C 12 11 6.5; aL 3 17.5 21 17.5; N 6.6 7.5; N 17.4 7.5"},
        {"circletc", "C 12 11 6.5; aL 3 17.5 21 17.5; N 12 11"},
        {"arcdia", "A 12 15 8.5 180 180; aL 3.5 15 20.5 15; N 3.5 15; N 20.5 15"},
        {"arcconc", "A 5 19 8 270 90; aA 5 19 14 270 90; K 5 19 1.6"},
        {"arcang", "hL 5 19 20 19; hL 5 19 14 5; A 5 19 14 302 58; aA 5 19 6 302 58; K 5 19 1.6"},
        {"arcchain", "A 7 12 4.5 180 180; A 16 12 4.5 0 180; N 2.5 12; N 11.5 12; N 20.5 12"},
        {"trace", "odL 2 7 22 7; odL 2 18 22 18; odL 6 2 6 22; odL 18 2 18 22; L 6 18 6 7 18 7 18 18"},
        {"tuberound", "sF 6 6 19 6 21 12 19 18 6 18; L 6 6 19 6; L 6 18 19 18; E 19 12 2.6 6; aE 19 12 1.5 4.2; U 6 12 2.6 6 90 180"},
        {"tubebox", "sF 2 9 14 9 14 20 2 20; P 2 9 14 9 14 20 2 20; L 2 9 9 3 21 3 14 9; L 21 3 21 14 14 20; aP 15.5 10 19.5 6.4 19.5 13.3 15.5 17"},
        {"tubelength", "L 3 7 16 7; L 3 16 16 16; E 16 11.5 2 4.5; aW 3 21 21 21; hdL 21 7 21 19"},
        {"tubemiter", "sF 2 6 20 6 12 17 2 17; L 2 6 20 6; L 2 17 12 17; aL 20 6 12 17; hdL 20 17 20 6; hdL 12 17 20 17"},
        {"tubesaddle", "sF 2 8 13 8 13 16 2 16; L 2 8 13.5 8; L 2 16 13.5 16; hC 18 12 5; aA 18 12 6 138 84"},
        {"tubestraight", "sF 2 6 16 6 16 17 2 17; L 2 6 16 6; L 2 17 16 17; aL 16 6 16 17; hL 20 3 20 20"},
        {"tubehole", "L 2 5 22 5; L 2 19 22 19; hdL 2 12 22 12; aC 12 12 3.6"},
        {"tubesquare", "L 2 5 22 5; L 2 19 22 19; hdL 2 12 22 12; aR 7 9 10 6"},
        {"tubeslot", "L 2 5 22 5; L 2 19 22 19; hdL 2 12 22 12; aL 9 9.2 15 9.2; aL 9 14.8 15 14.8; aA 9 12 2.8 90 180; aA 15 12 2.8 270 180"},
        {"tuberow", "L 2 5 22 5; L 2 19 22 19; aC 5.5 12 2.2; aC 12 12 2.2; aC 18.5 12 2.2"},
        {"tubespread", "wF 3 4 21 4 21 20 3 20; aL 3 20 3 9; L 3 4 21 4 21 20 3 20 3 4; hdL 3 8 9 12 15 12 21 8; aC 12 16 2"},
        {"tubethrough", "L 2 7 22 7; L 2 17 22 17; aL 9 7 9 17; aL 15 7 15 17; aV 12 2 12 22"},
        {"holeround", "hR 3 4 18 16; aC 12 12 4.5; hL 12 10 12 14; hL 10 12 14 12"},
        {"slot", "hR 2 4 20 16; aL 8 8.5 16 8.5; aL 8 15.5 16 15.5; aA 8 12 3.5 90 180; aA 16 12 3.5 270 180"},
        {"holerect", "hR 2 4 20 16; aR 6 8 12 8"},
        {"holerow", "aC 4.5 12 2.6; aC 12 12 2.6; aC 19.5 12 2.6; hL 4.5 18 19.5 18"},
        {"holering", "hdC 12 12 7.5; aC 12 4.5 2.2; aC 19.5 12 2.2; aC 12 19.5 2.2; aC 4.5 12 2.2"},
        {"holegrid", "aC 5 6 2.1; aC 12 6 2.1; aC 19 6 2.1; aC 5 17 2.1; aC 12 17 2.1; aC 19 17 2.1"},
        {"textedit", "T 9 11 17 A; aV 21 6 14 19"},
        {"zero", "aL 12 3 12 21; aL 3 12 21 12; C 12 12 4"},
        {"measurex", "hL 4 5 4 19; hL 20 5 20 19; aW 5 9 19 9; T 12 17 9 X"},
        {"measurey", "hL 5 4 19 4; hL 5 20 19 20; aW 9 5 9 19; T 17 12 9 Y"},
        {"measurep", "aX 7 16 3; T 16 7 8 XY"},
        {"measurec", "C 10 13 7; aV 10 13 15 8; T 20 5 9 R"},
        {"measurea", "L 4 20 21 20; L 4 20 15 5; aA 4 20 10 306 54; T 18 11 8 ∠"},
        {"guideangle", "L 3 20 20 14; aL 7 18.6 15 3; hA 7 18.6 6 298 42; N 7 18.6"},
        {"viewprev", "C 13 10 6.5; L 17.8 14.8 22 21; aV 14 10 2 10"},
        {"viewsave", "R 3 5 18 14; aV 12 2 12 14"},
        {"viewget", "R 3 5 18 14; aV 12 16 12 3"},
        {"jointsopen", "L 4 19 4 6 15 6; hdL 15 6 20 6 20 19 4 19; rB 12.5 3.5 5 5; rB 1.5 16.5 5 5"},
        {"joints", "R 4 6 16 13; gB 1.8 3.8 4.4 4.4; gB 17.8 3.8 4.4 4.4; gB 17.8 16.8 4.4 4.4; gB 1.8 16.8 4.4 4.4"},
        {"select", "wF 6 3 6 19 10 15.5 13 21 15.5 20 12.5 14.5 18 14.5; P 6 3 6 19 10 15.5 13 21 15.5 20 12.5 14.5 18 14.5"},
        {"line", "L 5 19 19 5; N 5 19; N 19 5"},
        {"hline", "L 4 12 20 12; N 4 12; N 20 12"},
        {"vline", "L 12 4 12 20; N 12 4; N 12 20"},
        {"polyline", "L 3 19 8 7 14 16 21 5; N 3 19; N 8 7; N 14 16; N 21 5"},
        {"rect", "R 4 6 16 12; N 4 18; N 20 6"},
        {"rectwh", "P 4 14 15 7 20 14 9 21; N 4 14"},
        {"polygon", "P 12 3 20 7.5 20 16.5 12 21 4 16.5 4 7.5; aK 12 12 1.6"},
        {"circle", "C 12 12 8; hL 12 12 17.7 6.3; N 12 12"},
        {"circle2p", "C 12 12 8; N 4 12; N 20 12"},
        {"circle3p", "C 12 12 8; N 12 4; N 5.1 16; N 18.9 16"},
        {"circletpr", "C 12 12 7; aL 3 19 21 19; N 12 5"},
        {"circlettr", "C 12 11 6; aL 3 17 21 17; aL 6 2 6 21"},
        {"circlettt", "aP 12 2 22 20 2 20; C 12 14.2 5.6"},
        {"arc", "A 12 14 9 200 140; N 3.5 11; N 12 5; N 20.5 11"},
        {"arccse", "hL 9 6 9 17 20 17; A 9 17 11 270 90; N 9 17; N 9 6; N 20 17"},
        {"arc2pr", "A 12 14 9 200 140; N 3.5 11; N 20.5 11; aT 12 17 8 R"},
        {"arcttr", "L 4 3 4 12; L 12 20 21 20; aA 12 12 8 90 90"},
        {"ellipse", "E 12 12 9 5.5; N 12 12"},
        {"point", "aL 12 5 12 19; aL 5 12 19 12; K 12 12 2.2"},
        {"text", "T 12 12 19 A"},
        {"hatch", "R 4 5 16 14; hL 4 11 10 5; hL 4 17 16 5; hL 8 19 20 7; hL 14 19 20 13"},
        {"chamfer", "hdL 5 11 5 5 13 5; L 5 20 5 11; L 13 5 20 5; aL 5 11 13 5"},
        {"fillet", "hdL 5 13 5 5 13 5; L 5 20 5 13; L 13 5 20 5; aA 13 13 8 180 90"},
        {"filletin", "L 5 20 5 13; L 13 5 20 5; aA 5 5 8 0 90"},
        {"filletmulti", "L 4 20 4 10; aA 9 10 5 180 90; L 9 5 15 5; aA 15 10 5 270 90; L 20 10 20 20"},
        {"trim", "L 8 3 8 21; L 3 12 8 12; rdL 8 12 21 12; aK 8 12 2"},
        {"scissors", "L 5 3 14.5 16; L 19 3 9.5 16; C 7 18.5 2.8; C 17 18.5 2.8; adL 2 9.5 22 9.5"},
        {"doubles", "L 4 9 20 9; aL 4 12 20 12; rX 12 18 2.6; N 4 9; N 20 9"},
        {"dimany", "hL 4 6 4 21; hL 20 6 20 21; aW 4 9 20 9; aC 12 16.5 3.6; aL 9 19.5 15 13.5"},
        {"extend", "L 19 3 19 21; L 3 12 10 12; aV 10 12 18.5 12"},
        {"split", "L 3 16 10 13; L 14 11 21 8; rX 12 12 2.6"},
        {"connect", "hdL 4 9 4 4 9 4; L 4 20 4 9; L 9 4 20 4; aK 4 4 2.2"},
        {"offset", "L 3 20 3 9 9 3 21 3; aL 8 21 8 11 11 8 21 8"},
        {"move", "aV 12 12 12 2.5; aV 12 12 12 21.5; aV 12 12 2.5 12; aV 12 12 21.5 12"},
        {"rotate", "A 12 12 8 60 250; aF 15 1.5 21.5 5.5 14.5 9.5; K 12 12 1.8"},
        {"mirror", "P 3 18 9 18 9 7; hdL 12 2 12 22; aP 21 18 15 18 15 7"},
        {"scale", "hdR 3 3 18 18; sB 3 12 9 9; R 3 12 9 9; aV 11 13 20 4"},
        {"copygrid", "R 3 4 7 6; R 14 4 7 6; R 3 14 7 6; aR 14 14 7 6"},
        {"copyring", "hdC 12 12 8; K 12 4 2.3; K 18.9 16 2.3; K 5.1 16 2.3; aK 12 12 1.6"},
        {"colour", "rK 8 9 4.2; gK 16 9 4.2; aK 12 16 4.2"},
        {"coloursel", "hdR 2 2 20 20; rK 8 9 3.6; gK 16 9 3.6; aK 12 16 3.6"},
        {"linetype", "L 3 6 21 6; dL 3 12 21 12; hL 3 18 6 18; hL 9 18 12 18; hL 15 18 18 18"},
        {"radius", "A 6 18 13 270 90; aV 6 18 15.2 8.8; K 6 18 1.6"},
        {"diameter", "C 12 12 8; aW 6.3 17.7 17.7 6.3"},
        {"parallel", "L 3 15 15 3; aL 9 21 21 9; hW 9.5 9.5 14.5 14.5"},
        {"parallelpt", "L 3 15 15 3; aL 9 21 21 9; N 15 15"},
        {"perp", "L 3 19 21 19; aL 12 19 12 5; N 12 5; hL 12 16 15 16 15 19"},
        {"tangent", "C 9 14 6; aL 21 5 4 9.1; N 21 5"},
        {"tangent2", "C 7 15 4.5; C 17 11 4.5; aL 2.5 11.9 18.1 5.7"},
        {"lineangle", "L 4 19 20 19; aL 4 19 17 6; hA 4 19 9 315 45"},
        {"bisect", "L 4 20 21 20; L 4 20 14 4; aL 4 20 20 10"},
        {"midperp", "L 4 13 20 13; N 4 13; N 20 13; aL 12 4 12 22"},
        {"auxshow", "A 12 19 11 222 96; A 12 5 11 42 96; aK 12 12 3"},
        {"auxdelete", "odL 3 17 21 7; rX 15 16 4"},
        {"measure", "wF 2 14 16 3 21 9 7 20; P 2 14 16 3 21 9 7 20; hL 5.6 14.6 7.6 17.1; hL 8.4 12.4 10.4 14.9; hL 11.2 10.2 13.2 12.7; hL 14 8 16 10.5"},
        {"measureobj", "L 4 18 20 18; hL 4 15 4 6; hL 20 15 20 6; aW 5 9 19 9"},
        {"dimh", "L 4 19 20 13; hL 4 16 4 4; hL 20 10 20 4; aW 5 7 19 7"},
        {"dimv", "L 19 4 13 20; hL 16 4 4 4; hL 10 20 4 20; aW 7 5 7 19"},
        {"dimslope", "L 7 21 21 10; hL 7 21 3.5 16; hL 21 10 17.5 5; aW 4.5 15.3 16.7 5.7"},
        {"dimdist", "L 4 4 4 20; L 20 4 20 20; aW 5 12 19 12"},
        {"dimangle", "L 4 20 21 20; L 4 20 16 5; aA 4 20 11 309 51"},
        {"dimpoint", "aX 8 16 3; hL 8 16 13 8 21 8"},
        {"label", "aV 13 9 5 19; L 13 9 21 9"},
        {"extrude", "sF 4 17 12 13 20 17 12 21; P 4 17 12 13 20 17 12 21; aV 12 17 12 3"},
        {"revolve", "hdL 6 2 6 22; sF 9 7 14 7 14 17 9 17; P 9 7 14 7 14 17 9 17; aA 6 12 14 325 70; aF 21 16 15 16.5 19 20.5"},
        {"pushpull", "sF 3 12 10 8 17 12 10 16; P 3 12 10 8 17 12 10 16; L 3 12 3 18 10 22 17 18 17 12; L 10 16 10 22; aV 10 12 10 2"},
        {"box", "sF 4 8 12 4 20 8 12 12; P 4 8 12 4 20 8 12 12; L 4 8 4 16 12 20 20 16 20 8; L 12 12 12 20"},
        {"cylinder", "sF 5 6 19 6 19 18 5 18; E 12 6 7 3; L 5 6 5 18; L 19 6 19 18; U 12 18 7 3 0 180"},
        {"cone", "E 12 18 7 3; L 5 18 12 3 19 18"},
        {"sphere", "C 12 12 8; hU 12 12 8 3 0 180"},
        {"torus", "E 12 12 9 6; E 12 11 3.6 1.9"},
        {"union", "sF 3 3 14 3 14 10 21 10 21 21 10 21 10 14 3 14; P 3 3 14 3 14 10 21 10 21 21 10 21 10 14 3 14"},
        {"subtract", "sF 3 3 14 3 14 10 10 10 10 14 3 14; P 3 3 14 3 14 10 10 10 10 14 3 14; hdL 14 10 21 10 21 21 10 21 10 14"},
        {"intersect", "hdP 3 3 14 3 14 14 3 14; hdP 10 10 21 10 21 21 10 21; aF 10 10 14 10 14 14 10 14"},
        {"fillet3d", "sF 4 20 4 12 6 7 12 4 20 4 20 20; L 4 12 4 20 20 20 20 4 12 4; aA 12 12 8 180 90"},
        {"chamfer3d", "sF 4 20 4 12 12 4 20 4 20 20; L 4 12 4 20 20 20 20 4 12 4; aL 4 12 12 4"},
        {"shell", "sF 3 4 7 4 7 16 17 16 17 4 21 4 21 20 3 20; P 3 4 7 4 7 16 17 16 17 4 21 4 21 20 3 20"},
        {"zoomfit", "L 3 8 3 3 8 3; L 16 3 21 3 21 8; L 21 16 21 21 16 21; L 8 21 3 21 3 16; aR 8 9 8 6"},
        {"zoomwindow", "C 10 10 6.5; L 14.8 14.8 21 21; ahR 7 8 6 4"},
        {"zoomin", "C 10 10 6.5; L 14.8 14.8 21 21; aL 7 10 13 10; aL 10 7 10 13"},
        {"zoomout", "C 10 10 6.5; L 14.8 14.8 21 21; aL 7 10 13 10"},
        {"refresh", "A 12 12 8 30 285; aF 21.5 4 21.5 12 14 9.5"},
        {"viewtop", "aF 12 3 20 7 12 11 4 7; P 12 3 20 7 20 16 12 20 4 16 4 7; L 4 7 12 11 20 7; L 12 11 12 20"},
        {"viewfront", "aF 4 7 12 11 12 20 4 16; P 12 3 20 7 20 16 12 20 4 16 4 7; L 4 7 12 11 20 7; L 12 11 12 20"},
        {"viewright", "aF 12 11 20 7 20 16 12 20; P 12 3 20 7 20 16 12 20 4 16 4 7; L 4 7 12 11 20 7; L 12 11 12 20"},
        {"viewiso", "sF 12 3 20 7 20 16 12 20 4 16 4 7; P 12 3 20 7 20 16 12 20 4 16 4 7; L 4 7 12 11 20 7; L 12 11 12 20"},
        {"bringflat", "hdL 4 19 21 19; L 4 19 13 19 19 9; aV 21 17.5 20 11"},
        {"tobending", "F 8 2 16 2 12 9; sF 3 22 3 15 9 15 12 19.5 15 15 21 15 21 22; P 3 22 3 15 9 15 12 19.5 15 15 21 15 21 22; aL 3 10 12 13.5 21 10"},
        {"mode2d", "R 4 5 16 14; aL 4 14 12 14 12 5"},
        {"mode3d", "sF 4 8 12 4 20 8 12 12; P 4 8 12 4 20 8 12 12; L 4 8 4 16 12 20 20 16 20 8; L 12 12 12 20"},
        {"sheet", "sF 3 14 14 8 21 12 10 18; P 3 14 14 8 21 12 10 18"},
        {"darkcanvas", "F 3 4 21 4 21 20 3 20; wL 6 16 11 9 15 13 19 8"},
        {"menu", "L 4 7 20 7; L 4 12 20 12; L 4 17 20 17"}}

    Friend Shared Function Has(key As String) As Boolean
        If String.IsNullOrEmpty(key) Then Return False
        Return Scripts.ContainsKey(If(key.StartsWith("aux:", StringComparison.Ordinal), key.Substring(4), key))
    End Function

    Friend Shared ReadOnly Property AllKeys As IEnumerable(Of String)
        Get
            Return Scripts.Keys
        End Get
    End Property

    ''' <summary>Joonistab pildi ruutu box. dark = tume teema (heledad jooned), faded = nupp ei ole kasutatav.</summary>
    Friend Shared Sub Draw(g As Graphics, key As String, box As RectangleF, dark As Boolean, Optional faded As Boolean = False)
        If String.IsNullOrEmpty(key) Then Return
        Dim aux = key.StartsWith("aux:", StringComparison.Ordinal)
        Dim script As String = Nothing
        If Not Scripts.TryGetValue(If(aux, key.Substring(4), key), script) Then Return
        Dim ink = If(dark, Color.FromArgb(226, 231, 238), Color.FromArgb(52, 62, 76))
        Dim accent = If(dark, Color.FromArgb(110, 176, 255), Color.FromArgb(22, 108, 214))
        Dim red = If(dark, Color.FromArgb(255, 120, 110), Color.FromArgb(208, 52, 52))
        Dim green = If(dark, Color.FromArgb(110, 214, 140), Color.FromArgb(34, 142, 70))
        Dim orange = If(dark, Color.FromArgb(255, 184, 92), Color.FromArgb(214, 122, 14))
        Dim soft = If(dark, Color.FromArgb(62, 92, 132), Color.FromArgb(206, 224, 248))
        Dim paper = If(dark, Color.FromArgb(48, 58, 72), Color.White)
        If aux Then ink = orange
        If faded Then
            ink = Color.FromArgb(110, ink) : accent = Color.FromArgb(110, accent) : red = Color.FromArgb(110, red)
            green = Color.FromArgb(110, green) : orange = Color.FromArgb(110, orange) : soft = Color.FromArgb(110, soft)
        End If
        Dim unit = Math.Min(box.Width, box.Height) / 24.0F
        Dim left = box.Left + (box.Width - unit * 24.0F) / 2.0F, top = box.Top + (box.Height - unit * 24.0F) / 2.0F
        Dim state = g.Save()
        Try
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.PixelOffsetMode = PixelOffsetMode.HighQuality
            g.TranslateTransform(left, top)
            g.ScaleTransform(unit, unit)
            Dim thick = Math.Max(1.55F, 1.25F / unit), thin = Math.Max(0.95F, 1.0F / unit)
            For Each raw In script.Split(";"c)
                Dim parts = raw.Trim().Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries)
                If parts.Length = 0 Then Continue For
                Dim word = parts(0)
                Dim op = word(word.Length - 1)
                Dim tint = ink, dashed = aux, width = thick
                For index = 0 To word.Length - 2
                    Select Case word(index)
                        Case "a"c : tint = accent
                        Case "r"c : tint = red
                        Case "g"c : tint = green
                        Case "o"c : tint = orange
                        Case "s"c : tint = soft
                        Case "w"c : tint = paper
                        Case "d"c : dashed = True
                        Case "h"c : width = thin
                    End Select
                Next
                If op = "T"c Then
                    Dim size = Num(parts(3))
                    Using face As New Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel), brush As New SolidBrush(tint),
                          format As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
                        g.DrawString(parts(4), face, brush, Num(parts(1)), Num(parts(2)), format)
                    End Using
                    Continue For
                End If
                Dim n(parts.Length - 2) As Single
                For index = 1 To parts.Length - 1
                    n(index - 1) = Num(parts(index))
                Next
                Using pen As New Pen(tint, width) With {.LineJoin = LineJoin.Round, .StartCap = LineCap.Round, .EndCap = LineCap.Round}, brush As New SolidBrush(tint)
                    If dashed AndAlso op <> "N"c AndAlso op <> "K"c AndAlso op <> "F"c AndAlso op <> "B"c Then
                        pen.DashStyle = DashStyle.Custom
                        pen.DashPattern = New Single() {2.2F, 1.9F}
                        pen.StartCap = LineCap.Flat : pen.EndCap = LineCap.Flat
                    End If
                    Select Case op
                        Case "L"c
                            If n.Length >= 4 Then g.DrawLines(pen, Points(n))
                        Case "P"c
                            If n.Length >= 6 Then g.DrawPolygon(pen, Points(n))
                        Case "F"c
                            If n.Length >= 6 Then g.FillPolygon(brush, Points(n))
                        Case "C"c
                            g.DrawEllipse(pen, n(0) - n(2), n(1) - n(2), n(2) * 2, n(2) * 2)
                        Case "K"c
                            g.FillEllipse(brush, n(0) - n(2), n(1) - n(2), n(2) * 2, n(2) * 2)
                        Case "E"c
                            g.DrawEllipse(pen, n(0) - n(2), n(1) - n(3), n(2) * 2, n(3) * 2)
                        Case "U"c
                            g.DrawArc(pen, n(0) - n(2), n(1) - n(3), n(2) * 2, n(3) * 2, n(4), n(5))
                        Case "A"c
                            g.DrawArc(pen, n(0) - n(2), n(1) - n(2), n(2) * 2, n(2) * 2, n(3), n(4))
                        Case "R"c
                            g.DrawRectangle(pen, n(0), n(1), n(2), n(3))
                        Case "B"c
                            g.FillRectangle(brush, n(0), n(1), n(2), n(3))
                        Case "N"c
                            Using fill As New SolidBrush(If(aux, orange, accent))
                                g.FillRectangle(fill, n(0) - 1.9F, n(1) - 1.9F, 3.8F, 3.8F)
                            End Using
                        Case "X"c
                            Dim reach = n(2)
                            pen.Width = width * 1.35F
                            g.DrawLine(pen, n(0) - reach, n(1) - reach, n(0) + reach, n(1) + reach)
                            g.DrawLine(pen, n(0) - reach, n(1) + reach, n(0) + reach, n(1) - reach)
                        Case "V"c, "W"c
                            g.DrawLine(pen, n(0), n(1), n(2), n(3))
                            ArrowHead(g, brush, n(0), n(1), n(2), n(3))
                            If op = "W"c Then ArrowHead(g, brush, n(2), n(3), n(0), n(1))
                    End Select
                End Using
            Next
        Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is ArgumentException
        Finally
            g.Restore(state)
        End Try
    End Sub

    Private Shared Function Num(text As String) As Single
        Return Single.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
    End Function

    Private Shared Function Points(n As Single()) As PointF()
        Dim result(n.Length \ 2 - 1) As PointF
        For index = 0 To result.Length - 1
            result(index) = New PointF(n(index * 2), n(index * 2 + 1))
        Next
        Return result
    End Function

    Private Shared Sub ArrowHead(g As Graphics, brush As Brush, fromX As Single, fromY As Single, tipX As Single, tipY As Single)
        Dim dx = tipX - fromX, dy = tipY - fromY
        Dim length = CSng(Math.Sqrt(dx * dx + dy * dy))
        If length < 0.01F Then Return
        dx /= length : dy /= length
        Dim size = 4.4F, half = 2.5F
        Dim baseX = tipX - dx * size, baseY = tipY - dy * size
        g.FillPolygon(brush, New PointF() {New PointF(tipX + dx * 0.9F, tipY + dy * 0.9F), New PointF(baseX - dy * half, baseY + dx * half), New PointF(baseX + dy * half, baseY - dx * half)})
    End Sub

    ''' <summary>Pilt bitmapina (menüüde ja kontrolllehe jaoks).</summary>
    Friend Shared Function Render(key As String, size As Integer, dark As Boolean) As Bitmap
        Dim result As New Bitmap(size, size, Imaging.PixelFormat.Format32bppArgb)
        Using g = Graphics.FromImage(result)
            g.Clear(Color.Transparent)
            Draw(g, key, New RectangleF(0, 0, size, size), dark)
        End Using
        Return result
    End Function
End Class
