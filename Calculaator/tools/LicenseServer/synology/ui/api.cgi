#!/bin/sh
# Calculaator litsents 1.4.1 (Jüri 09.11): litsentsihalduse API vahendaja DSM-i enda veebiserveris,
# et haldus töötaks DSM-i sees ka QuickConnecti kaudu (sama päritolu kui DSM).
#
#  1. Nõuab DSM-i SynoTokenit (CSRF) ja sisse logitud DSM-i kasutajat (authenticate.cgi), kes on administrators-grupis.
#  2. Lubab ainult halduse marsruute (meetod + tee täpse loendi järgi); keha kuni 32 KB (GET-tunnelis kuni 6 KB).
#  3. Edastab http://127.0.0.1:5088 teenusele ainult Content-Type ja halduri seansivõtme; Origin ja Cookie ei lähe edasi.
#  4. /dsm/session: DSM-i administraatorile halduri seanss ilma meilikoodita (silla saladus läheb ainult teenuse /owner/dsm-ile).
#  Vastus on alati HTTP 200 ja tegelik olek päises X-Calc-Status: nii ei asenda DSM-i veebiserver veavastust oma lehega
#  ja leht näeb, kas vastas see skript (X-Calc-Cgi) või DSM ise. Ei kasuta eval-i; kõik muutujad on jutumärkides.
PATH=/bin:/usr/bin:/sbin:/usr/sbin:/usr/syno/bin
umask 077
CALC_VERSION="1.4.3"
CALC_BACKEND="${CALC_BACKEND:-http://127.0.0.1:5088}"
CALC_AUTH_CGI="${CALC_AUTH_CGI:-/usr/syno/synoman/webman/modules/authenticate.cgi}"
CALC_CURL="${CALC_CURL:-/usr/bin/curl}"
CALC_ADMIN_URL_FILE="${CALC_ADMIN_URL_FILE:-/var/packages/CalculaatorLicense/var/admin_url.txt}"
CALC_BRIDGE_FILE="${CALC_BRIDGE_FILE:-/var/packages/CalculaatorLicense/var/secrets/dsm_bridge.txt}"
CALC_GROUP_FILE="${CALC_GROUP_FILE:-/etc/group}"
CALC_MAX_BODY=32768
CALC_MAX_TUNNEL=6144

headers_start() {
    # $1 = tegelik olek (nt 401), $2 = Content-Type
    printf 'Status: 200 OK\r\nX-Calc-Status: %s\r\nX-Calc-Cgi: %s\r\nContent-Type: %s\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n' "$1" "$CALC_VERSION" "$2"
}
reply() {
    # $1 = olek ("401 Unauthorized"), $2 = eestikeelne teade (ainult meie enda konstantsed tekstid)
    headers_start "${1%% *}" "application/json; charset=utf-8"
    printf '\r\n{"message":"%s"}\n' "$2"
    exit 0
}
reply_json() {
    headers_start 200 "application/json; charset=utf-8"
    printf '\r\n%s\n' "$1"
    exit 0
}
json_bool() { if [ "$1" = yes ]; then printf true; else printf false; fi; }
# JSON-stringiks: ainult lubatud märgid jäävad, \ ja " põgenetakse.
json_text() { printf '%s' "$1" | tr -d '\000-\037\177' | sed 's/\\/\\\\/g; s/"/\\"/g'; }

# Üks päringuparameeter QUERY_STRING-ist (ilma dekodeerimiseta; väärtusi kontrollitakse hiljem rangelt).
query_param() {
    printf '%s' "${QUERY_STRING:-}" | tr '&' '\n' | sed -n "s/^$1=//p" | head -n 1
}

work=$(mktemp -d "${TMPDIR:-/tmp}/calc-api.XXXXXX") || reply "500 Internal Server Error" "Ajutist kausta ei saanud luua."
trap 'rm -rf "$work"' EXIT HUP INT TERM
: > "$work/body"

method="${REQUEST_METHOD:-GET}"
route=$(query_param p | sed 's/%2[Ff]/\//g')
tunnel=no

# ---- 0. Keha loetakse ENNE DSM-i kontrolli, et authenticate.cgi ei saaks seda tarbida ----
if [ "$method" = POST ]; then
    length="${CONTENT_LENGTH:-0}"
    case "$length" in ''|*[!0-9]*) reply "411 Length Required" "Päringu pikkus puudub." ;; esac
    [ "$length" -le "$CALC_MAX_BODY" ] || reply "413 Payload Too Large" "Päring on liiga suur (üle 32 KB)."
    if [ "$length" -gt 0 ]; then
        head -c "$length" > "$work/body"
        [ "$(wc -c < "$work/body" | tr -d ' ')" -eq "$length" ] || reply "400 Bad Request" "Päringu keha jäi poolikuks."
    fi
elif [ "$method" = GET ] && [ -n "$(query_param m)" ]; then
    # GET-tunnel (kui DSM ei luba POST-i 3rdparty CGI-le): m=POST&b=<base64url JSON>, kuni 6 KB.
    [ "$(query_param m)" = POST ] || reply "403 Forbidden" "Tunnelis on lubatud ainult POST."
    encoded=$(query_param b)
    case "$encoded" in *[!A-Za-z0-9_-]*) reply "400 Bad Request" "Vigane tunneli keha." ;; esac
    [ "${#encoded}" -le 8192 ] || reply "413 Payload Too Large" "Tunneli keha on liiga suur (üle 6 KB). Kasuta HTTPS-domeeni või kohtvõrku."
    padded=$(printf '%s' "$encoded" | tr '_-' '/+')
    case $(( ${#padded} % 4 )) in 2) padded="$padded==" ;; 3) padded="$padded=" ;; 1) reply "400 Bad Request" "Vigane tunneli keha." ;; esac
    if command -v base64 >/dev/null 2>&1; then
        printf '%s' "$padded" | base64 -d > "$work/body" 2>/dev/null || reply "400 Bad Request" "Vigane tunneli keha."
    else
        printf '%s' "$padded" | openssl base64 -d -A > "$work/body" 2>/dev/null || reply "400 Bad Request" "Vigane tunneli keha."
    fi
    [ "$(wc -c < "$work/body" | tr -d ' ')" -le "$CALC_MAX_TUNNEL" ] || reply "413 Payload Too Large" "Tunneli keha on liiga suur (üle 6 KB)."
    method=POST
    tunnel=yes
fi

# ---- 1. DSM-i administraator ----
syno_token="${HTTP_X_SYNO_TOKEN:-}"
[ -n "$syno_token" ] || syno_token=$(query_param SynoToken)
dsm_user=""
if [ -n "$syno_token" ]; then
    # authenticate.cgi käivitatakse GET-ina ja tühja sisendiga (POST-i korral võib see muidu sisendit lugeda; vt toafez/DSM7DemoSPK).
    dsm_user=$(REQUEST_METHOD=GET CONTENT_LENGTH=0 "$CALC_AUTH_CGI" < /dev/null 2>/dev/null | head -n 1 | tr -d '\r\n')
fi
user_ok=no
case "$dsm_user" in
    # 1.4.3: DSM-i kasutajanimes võivad olla täpitähed (nt „jüri”) – lubatud on kõik peale juht- ja shelli erimärkide.
    ''|-*|*[\"\'\`\$\;\|\&\<\>\(\)\{\}\*\?\[\]/]*|*[[:cntrl:]]*) ;;
    *) [ "${#dsm_user}" -le 64 ] && user_ok=yes ;;
esac
is_admin=no
if [ "$user_ok" = yes ]; then
    if id -Gn "$dsm_user" 2>/dev/null | tr ' ' '\n' | grep -Fxq administrators; then
        is_admin=yes
    elif awk -F: '$1=="administrators"{print $4}' "$CALC_GROUP_FILE" 2>/dev/null | tr ',' '\n' | grep -Fxq -- "$dsm_user"; then
        is_admin=yes
    fi
fi

backend_health() {
    "$CALC_CURL" -sS --noproxy '*' --max-time 5 -o /dev/null -w '%{http_code}' "$CALC_BACKEND/health" 2>/dev/null || true
}

# Ühenduse kontroll: töötab ka ilma administraatorita (näitab, mis puudu on); teenust küsitakse ainult administraatorile.
if [ "$method $route" = "GET /dsm/diag" ]; then
    secret_readable=no
    [ -r "$CALC_BRIDGE_FILE" ] && head -n 1 "$CALC_BRIDGE_FILE" 2>/dev/null | grep -Eq '^[0-9a-fA-F]{64}$' && secret_readable=yes
    decoder=none
    if command -v base64 >/dev/null 2>&1; then decoder=base64; elif command -v openssl >/dev/null 2>&1; then decoder=openssl; fi
    health="-"
    [ "$is_admin" = yes ] && health=$(backend_health)
    reply_json "{\"cgi\":\"$CALC_VERSION\",\"token\":$( [ -n "$syno_token" ] && printf true || printf false ),\"user\":\"$(json_text "$dsm_user")\",\"admin\":$(json_bool "$is_admin"),\"runAs\":\"$(json_text "$(id -un 2>/dev/null)")\",\"bridgeSecretReadable\":$(json_bool "$secret_readable"),\"decoder\":\"$decoder\",\"backendHealth\":\"$(json_text "$health")\",\"method\":\"$(json_text "${REQUEST_METHOD:-}")\"}"
fi

[ -n "$syno_token" ] || reply "401 Unauthorized" "DSM-i seanss puudub. Logi DSM-i sisse ja ava rakendus uuesti."
[ -n "$dsm_user" ] || reply "401 Unauthorized" "DSM-i seanss puudub või aegus. Logi DSM-i uuesti sisse."
[ "$user_ok" = yes ] || reply "403 Forbidden" "DSM-i kasutajanimi ei sobi."
[ "$is_admin" = yes ] || reply "403 Forbidden" "Litsentsihaldus on lubatud ainult DSM-i administraatoritele."

# ---- 2. Marsruut ----
case "$route" in
    ''|*[!A-Za-z/-]*) reply "403 Forbidden" "See päring ei ole halduses lubatud." ;;
esac
case "$method $route" in
    "POST /dsm/ping")
        reply_json "{\"ok\":true,\"method\":\"$(json_text "${REQUEST_METHOD:-}")\",\"tunnel\":$(json_bool "$tunnel"),\"bytes\":$(wc -c < "$work/body" | tr -d ' ')}" ;;
    "GET /dsm/config")
        # Halduse HTTPS-domeen (valikuline) ühendusaadressiks Calculaatori arvutitele; ainult lubatud märgid.
        admin_url=""
        if [ -r "$CALC_ADMIN_URL_FILE" ]; then
            admin_url=$(head -n 1 "$CALC_ADMIN_URL_FILE" | tr -d ' \t\r\n')
            printf '%s\n' "$admin_url" | grep -Eq '^https://[a-z0-9.-]+(:[0-9]{1,5})?/$' || admin_url=""
        fi
        reply_json "{\"adminUrl\":\"$admin_url\",\"dsmUser\":true}" ;;
    "GET /dsm/session")
        # Halduri seanss DSM-i administraatorile: saladus failist päisefaili (mitte käsureale), ainult teenuse /owner/dsm-ile.
        [ -r "$CALC_BRIDGE_FILE" ] || reply "503 Service Unavailable" "DSM-i silla saladus ei ole loetav. Logi sisse meilikoodiga."
        secret=$(head -n 1 "$CALC_BRIDGE_FILE" | tr -d ' \r\n')
        printf '%s\n' "$secret" | grep -Eq '^[0-9a-fA-F]{64}$' || reply "503 Service Unavailable" "DSM-i silla saladus on vigane. Paigalda pakett uuesti."
        printf 'X-Calc-Bridge: %s\n' "$secret" > "$work/bridge-header"
        printf '{"user":"%s"}' "$(printf '%s' "$dsm_user" | sed 's/\\/\\\\/g')" > "$work/body"
        method=POST
        route=/owner/dsm ;;
    "GET /health"|"GET /owner/status"|"GET /licenses/history"|"GET /licenses/devices"|"GET /activation/requests"|\
    "GET /vault/backup"|"GET /vault/public-key"|\
    "POST /owner/code"|"POST /owner/verify"|"POST /owner/logout"|\
    "POST /vault/lock"|"POST /vault/unlock"|"POST /vault/import"|"POST /vault/create"|\
    "POST /licenses/issue"|"POST /activation/approve"|"POST /activation/reject") ;;
    *) reply "403 Forbidden" "See päring ei ole halduses lubatud." ;;
esac

# Halduri seansivõti (teenuse enda meilikoodiga või /dsm/session-iga saadud): X-Calc-Auth või Authorization: Bearer; ainult 64 hex-märki.
owner_token="${HTTP_X_CALC_AUTH:-}"
if [ -z "$owner_token" ]; then
    case "${HTTP_AUTHORIZATION:-}" in "Bearer "*) owner_token="${HTTP_AUTHORIZATION#Bearer }" ;; esac
fi
if [ -n "$owner_token" ]; then
    printf '%s\n' "$owner_token" | grep -Eq '^[A-Fa-f0-9]{64}$' || reply "400 Bad Request" "Vigane haldusseansi võti."
fi

# ---- 3. Edastus ----
set -- -sS --noproxy '*' --max-time 60 -X "$method" -o "$work/out" -D "$work/headers" -w '%{http_code}'
if [ "$method" = POST ]; then set -- "$@" -H "Content-Type: application/json" -H "Expect:" --data-binary "@$work/body"; fi
if [ "$route" = /owner/dsm ]; then
    set -- "$@" -H "@$work/bridge-header"
elif [ -n "$owner_token" ]; then
    set -- "$@" -H "Authorization: Bearer $owner_token"
fi
code=$("$CALC_CURL" "$@" "$CALC_BACKEND$route" 2>/dev/null) || code=""
rm -f "$work/bridge-header"
case "$code" in
    [1-5][0-9][0-9]) ;;
    *) reply "502 Bad Gateway" "Litsentsiteenus ei vasta. Kontrolli Package Centeris, et Calculaator litsentsiteenus töötab." ;;
esac
# Ainult ohutud päised tagasi (Content-Type, Content-Disposition), märgid piiratud.
header_value() {
    tr -d '\r' < "$work/headers" | awk -v name="$1" 'index($0,":")>1 && tolower(substr($0,1,index($0,":")-1))==name {v=substr($0,index($0,":")+1)} END{print v}' \
        | sed 's/^[[:space:]]*//' | tr -cd 'A-Za-z0-9 ;=/._+"*-'
}
content_type=$(header_value 'content-type')
disposition=$(header_value 'content-disposition')
[ -n "$content_type" ] || content_type="application/octet-stream"
headers_start "$code" "$content_type"
if [ -n "$disposition" ]; then printf 'Content-Disposition: %s\r\n' "$disposition"; fi
printf '\r\n'
cat "$work/out"
exit 0
