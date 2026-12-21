' Väljundfailide nimed (kasutaja 21.12.2026: "Lisa linnukese võimalus et jätaks originaal nime"). Vaikimisi lisatakse nimele
' paksus ja mõõdud (Painutus, Laserile) või _puhas / _laser (puhastaja). KeepOriginalName = True: fail saab algse joonise nime.
' Valik on päises (Windows: fail nimed.txt; veeb: brauseri mälu). Algfaili üle ei kirjutata: puhastaja jätab siis lisandi alles,
' Laserile lisab (2), Painutus küsib enne olemasoleva faili ülekirjutamist.
Public Module OutputNaming
    Public Property KeepOriginalName As Boolean
End Module
