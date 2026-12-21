#!/bin/sh
# Calculaator litsents 1.3.0+: uuendusaken näitab senist halduse HTTPS-domeeni (var/admin_url.txt). Tühi väli jätab senise alles.
# DSM käivitab selle enne uuendust ja loeb vormi JSON-i failist SYNOPKG_TEMP_LOGFILE.
current=""
file="/var/packages/CalculaatorLicense/var/admin_url.txt"
if [ -r "$file" ]; then
    current=$(head -n 1 "$file" | tr -d ' \t\r\n')
    # Ainult lubatud märgid (sama kontroll nagu postinst), muidu JSON-i ei lisata.
    printf '%s\n' "$current" | grep -Eq '^https://[a-z0-9.-]+(:[0-9]{1,5})?/$' || current=""
fi
out="${SYNOPKG_TEMP_LOGFILE:-/dev/stdout}"
cat > "$out" <<JSON
[
  {
    "step_title": "Calculaatori litsentsiteenuse uuendus",
    "items": [
      {"type":"description","desc":"Andmed, võtmehoidla ja SMTP-parool jäävad alles. Uus versioon ehitatakse NAS-is lähtekoodist (vajab internetti, mõni minut). Alates 1.4.0 avaneb haldus DSM-i sees ka QuickConnecti kaudu."},
      {"type":"textfield","desc":"Halduse HTTPS-domeen (valikuline)","subitems":[{"key":"wizard_admin_url","desc":"Halduse HTTPS-aadress","defaultValue":"$current","emptyText":"https://litsents.firma.ee","validator":{"allowBlank":true,"regex":{"expr":"/^(https:\\\\/\\\\/[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?(:[0-9]{1,5})?\\\\/?)?$/","errorText":"Sisesta kujul https://litsents.firma.ee (ainult domeen, ilma teeta)."}}}]},
      {"type":"description","desc":"Valikuline domeen Calculaatori arvutitele väljastpoolt kohtvõrku (reverse proxy → http://127.0.0.1:5088). Tühi väli jätab senise alles."}
    ]
  }
]
JSON
exit 0
