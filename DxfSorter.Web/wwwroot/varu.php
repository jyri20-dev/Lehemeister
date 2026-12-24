<?php
// 1.31.0 (kasutaja 24.12.2026: "kontroliks minu kodu oma, eraldi litsentsi backup … kui ühele ei vasta, vaatab kohe teist"): varu-NAS.
// Mõlemas NAS-is on sama pakett. Põhi-NAS (töö) saadab varu-NAS-i (kodu) kontod, õigused, seansid ja ühise andmebaasi; vestlusi,
// vigade logi, kirjade parooli ega programmifaile ei saadeta. Varu-NAS on ainult lugemiseks: vastab programmile, kas seanss ja litsents
// kehtivad. Kõik saadetav on krüptitud ja allkirjastatud ühise võtmega (AES-256-GCM), mille varu-NAS loob ja omanik kopeerib põhi-NAS-i.
// Seaded: auth/varu.json (ei lähe varukoopiasse ega teise NAS-i).
declare(strict_types=1);

const BACKUP_AAD = 'lehemeister-varu-v1';
const BACKUP_MINUTES = 10;                      // nii tihti saadab põhi-NAS muudatused
const BACKUP_MAX_FILE = 10 * 1024 * 1024;       // suurem fail jäetakse vahele (PHP post_max_size on 16 MB)

function backup_config(string $dir): array { return read_json($dir . '/varu.json', []); }
function is_mirror(string $dir): bool { return (backup_config($dir)['role'] ?? '') === 'mirror'; }

function caller_ip(): string
{
    $parts = array_filter(array_map('trim', explode(',', (string)($_SERVER['HTTP_X_FORWARDED_FOR'] ?? ''))));
    return $parts !== [] ? (string)end($parts) : (string)($_SERVER['REMOTE_ADDR'] ?? '');
}

/** Kohtvõrk või (varu-NAS-is) sama avalik aadress, kust põhi-NAS andmeid saadab = ettevõtte võrk. */
function company_client(string $dir): bool
{
    if (is_local_client((string)($_SERVER['REMOTE_ADDR'] ?? ''))) return true;
    $config = backup_config($dir);
    return ($config['role'] ?? '') === 'mirror' && ($config['work_ip'] ?? '') !== '' && $config['work_ip'] === caller_ip();
}

function backup_seal(string $key, array $value): string
{
    $iv = random_bytes(12);
    $tag = '';
    $text = openssl_encrypt(gzcompress((string)json_encode($value, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES)), 'aes-256-gcm', hex2bin($key), OPENSSL_RAW_DATA, $iv, $tag, BACKUP_AAD);
    if ($text === false) throw new RuntimeException('Krüptimine ebaõnnestus.');
    return $iv . $tag . $text;
}

function backup_open(string $key, string $blob): ?array
{
    if (strlen($blob) < 29) return null;
    $text = openssl_decrypt(substr($blob, 28), 'aes-256-gcm', hex2bin($key), OPENSSL_RAW_DATA, substr($blob, 0, 12), substr($blob, 12, 16), BACKUP_AAD);
    $plain = $text === false ? false : @gzuncompress($text);
    $value = $plain === false ? null : json_decode($plain, true);
    return is_array($value) ? $value : null;
}

/** https alati; http ainult kohtvõrgu või VPN-i aadressile. */
function backup_url(string $value): string
{
    $url = rtrim(trim($value), '/') . '/';
    $parts = parse_url($url);
    $host = trim((string)($parts['host'] ?? ''), '[]');
    if (!is_array($parts) || $host === '' || isset($parts['user']) || isset($parts['query']) || !in_array($parts['scheme'] ?? '', ['https', 'http'], true)) fail(400, 'Vigane aadress. Näide: https://minu-nas.synology.me/lehemeister/');
    if (preg_match('/(^|\.)quickconnect\.(to|cn)$/i', $host) === 1) fail(400, 'QuickConnecti aadress avab ainult DSM-i, mitte Lehemeistrit. Kasuta kodu NAS-i enda aadressi, nt https://minu-nas.synology.me/lehemeister/');
    if ($parts['scheme'] === 'http' && (filter_var($host, FILTER_VALIDATE_IP) === false
        || filter_var($host, FILTER_VALIDATE_IP, FILTER_FLAG_NO_PRIV_RANGE | FILTER_FLAG_NO_RES_RANGE) !== false)) fail(400, 'Avaliku aadressi korral peab ühendus olema https:// (sertifikaadiga).');
    return $url;
}

function backup_post(array $config, array $value): array
{
    $value['time'] = microtime(true);
    $context = stream_context_create(['http' => ['method' => 'POST', 'timeout' => 20, 'ignore_errors' => true, 'follow_location' => 0,
        'header' => "Content-Type: application/octet-stream\r\nX-Lehemeister: 1\r\n", 'content' => backup_seal($config['key'], $value)],
        'ssl' => ['verify_peer' => true, 'verify_peer_name' => true]]);
    $text = @file_get_contents($config['url'] . 'api.php?a=mirror_put', false, $context);
    if ($text === false) throw new RuntimeException('Varu-NAS ei vasta (aadress, port või sertifikaat).');
    $reply = json_decode($text, true);
    if (!is_array($reply)) throw new RuntimeException('Sellel aadressil ei vasta Lehemeister.');
    if (empty($reply['ok'])) throw new RuntimeException((string)($reply['error'] ?? 'Varu-NAS keeldus.'));
    return $reply;
}

/** Saadab muudatused. Tagastab veateksti või tühja. */
function backup_push(string $data, bool $force = false): string
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    if (($config['role'] ?? '') !== 'main') return 'Varu-NAS on seadistamata.';
    $gate = fopen($dir . '/.varu-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX | LOCK_NB)) return 'Saatmine juba käib.';
    $error = '';
    $skipped = 0;
    try {
        $users = load_users($dir);
        if (!owner_exists($users)) throw new RuntimeException('Omaniku kontot ei ole: loo see enne varundamist.');
        $settings = load_settings($dir);
        unset($settings['smtp'], $settings['allow_remote'], $settings['public_url']);
        $sessions = [];
        foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
            $session = read_json($file, []);
            if (($session['expires'] ?? 0) > time()) $sessions[basename($file, '.json')] = $session;
        }
        $root = rtrim($data, '/') . '/files';
        $files = [];
        foreach (list_files($root) as $item) {
            if ($item['size'] > BACKUP_MAX_FILE) { $skipped++; continue; }
            $files[$item['path']] = $item['sha'];
        }
        $reply = backup_post($config, ['kind' => 'state', 'users' => $users, 'settings' => $settings, 'sessions' => (object)$sessions, 'files' => (object)$files, 'force' => $force]);
        $until = time() + 120;
        foreach ($reply['need'] ?? [] as $path) {
            if (!isset($files[$path])) continue;
            if (time() > $until) throw new RuntimeException('Faile on palju: ülejäänud saadetakse järgmisel korral.');
            $bytes = @file_get_contents($root . '/' . $path);
            if ($bytes !== false) backup_post($config, ['kind' => 'file', 'path' => $path, 'bytes' => base64_encode($bytes)]);
        }
    } catch (Throwable $e) {
        $error = $e->getMessage();
    }
    // Omanik võis vahepeal seadet muuta: kirjutatakse ainult siis, kui võti on sama.
    $now = backup_config($dir);
    if (($now['key'] ?? '') === $config['key'] && ($now['role'] ?? '') === 'main') {
        $now['last_try'] = time();
        $now['last_error'] = $error;
        $now['skipped'] = $skipped;
        if ($error === '') $now['last_ok'] = time();
        write_json($dir . '/varu.json', $now);
    }
    fclose($gate);
    return $error;
}

/** Pärast kasutaja päringut (vastus on juba saadetud): kui viimasest saatmisest on üle BACKUP_MINUTES minuti, saadetakse muudatused. */
function backup_tick(string $data): void
{
    $config = backup_config(auth_dir($data));
    if (($config['role'] ?? '') !== 'main' || (int)($config['last_try'] ?? 0) > time() - BACKUP_MINUTES * 60) return;
    register_shutdown_function(function () use ($data) {
        if (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
        @set_time_limit(180);
        backup_push($data);
    });
}

/** Varu-NAS võtab andmed vastu. */
function mirror_receive(string $data): void
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    if (($config['role'] ?? '') !== 'mirror') fail(404, 'See NAS ei ole varu-NAS (Haldus → Seaded → Varu-NAS).');
    $keys = ['v:' . caller_ip()];
    if (locked_out($dir, $keys)) fail(429, 'Liiga palju valesid katseid. Proovi hiljem.');
    $in = backup_open((string)$config['key'], (string)file_get_contents('php://input'));
    if ($in === null) { record_failure($dir, $keys); fail(403, 'Võti ei sobi varu-NAS-iga.'); }
    $lock = auth_lock($dir);
    $config = backup_config($dir);
    if ((float)($in['time'] ?? 0) <= (float)($config['last'] ?? 0)) fail(409, 'Vanad andmed (kontrolli NAS-ide kellaaega).');
    $root = rtrim($data, '/') . '/files';
    ensure_dir($root);
    $need = [];
    if (($in['kind'] ?? '') === 'file') {
        $path = clean_path($in['path'] ?? null);
        $bytes = base64_decode((string)($in['bytes'] ?? ''), true);
        if ($bytes === false) fail(400, 'Vigane fail.');
        ensure_dir(dirname($root . '/' . $path));
        $temp = $root . '/' . $path . '.' . bin2hex(random_bytes(4)) . '.tmp';
        if (file_put_contents($temp, $bytes) !== strlen($bytes) || !rename($temp, $root . '/' . $path)) { @unlink($temp); fail(500, 'Faili ei saanud salvestada.'); }
    } elseif (($in['kind'] ?? '') === 'state') {
        $users = $in['users'] ?? null;
        $files = $in['files'] ?? null;
        if (!is_array($users) || !is_array($files) || !is_array($in['sessions'] ?? null) || !is_array($in['settings'] ?? null) || !owner_exists($users)) fail(400, 'Vigased andmed.');
        $have = array_column(list_files($root), 'sha', 'path');
        // Kaitse: tühjaks jäänud või uuesti paigaldatud põhi-NAS ei tohi varukoopiat üle kirjutada.
        if (empty($in['force']) && !empty($config['last'])
            && (count($users) * 2 < count(load_users($dir)) || (count($have) > 5 && count($files) * 2 < count($have)))) {
            fail(409, 'Põhi-NAS-is on üle poole vähem andmeid kui varus: varu jäi muutmata. Kui see on õige, vajuta „Saada kohe“.');
        }
        foreach ($files as $path => $sha) if (($have[clean_path((string)$path)] ?? '') !== $sha) $need[] = (string)$path;
        foreach ($have as $path => $sha) if (!isset($files[$path])) @unlink($root . '/' . $path);
        $old = load_settings($dir);
        $settings = $in['settings'];
        foreach (['smtp', 'allow_remote', 'public_url'] as $own) if (array_key_exists($own, $old)) $settings[$own] = $old[$own];
        $gate = session_lock($dir);
        foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
            // Varu-NAS-i enda halduse seanss (brauser) jääb alles, muidu loetakse kehtivaks ainult põhi-NAS-i seansid.
            if (!isset($in['sessions'][basename($file, '.json')]) && empty(read_json($file, [])['mirror_own'])) @unlink($file);
        }
        foreach ($in['sessions'] as $id => $session) if (preg_match('/^[a-f0-9]{64}$/D', (string)$id) && is_array($session)) write_json($dir . '/sessions/' . $id . '.json', $session);
        fclose($gate);
        save_users($dir, $users);
        write_json($dir . '/settings.json', $settings);
    } else fail(400, 'Tundmatu teade.');
    $config['last'] = $in['time'];
    $config['last_ok'] = time();
    $config['work_ip'] = caller_ip();
    write_json($dir . '/varu.json', $config);
    reply(200, ['ok' => true, 'need' => $need]);
}

function backup_public(array $config): array
{
    return ['ok' => true, 'role' => (string)($config['role'] ?? ''), 'url' => (string)($config['url'] ?? ''), 'last_ok' => (int)($config['last_ok'] ?? 0),
        'last_error' => (string)($config['last_error'] ?? ''), 'skipped' => (int)($config['skipped'] ?? 0), 'work_ip' => (string)($config['work_ip'] ?? '')];
}

/** Enne muid tegevusi (api.php). Varu-NAS-is on lubatud ainult kontroll, omaniku haldus ja andmete vastuvõtt. */
function handle_backup(string $action, string $data): void
{
    $dir = auth_dir($data);
    if ($action === 'mirror_put') { require_post_header(); mirror_receive($data); }
    if ($action === 'backup_state') { require_owner($dir, 'varu-NAS-i seaded'); reply(200, backup_public(backup_config($dir))); }
    if ($action === 'backup_push') {
        require_post_header();
        $owner = require_owner($dir, 'varu-NAS-i saatmine');
        $error = backup_push($data, true);
        audit($dir, $owner, 'Varu-NAS: saadetud kohe' . ($error === '' ? '' : ' – ' . $error));
        reply(200, backup_public(['last_error' => $error] + backup_config($dir)));
    }
    if ($action === 'backup_setup') {
        require_post_header();
        $owner = require_owner($dir, 'varu-NAS-i seaded');
        $in = json_body();
        $role = (string)($in['role'] ?? '');
        if (!extension_loaded('openssl')) fail(500, 'PHP openssl laiendus puudub.');
        if ($role === 'mirror') {
            $config = ['role' => 'mirror', 'key' => bin2hex(random_bytes(32))];
            $text = 'See NAS on nüüd varu-NAS';
            // Omaniku praegune seanss selles NAS-is jääb pärast esimest andmete vastuvõttu alles.
            $gate = session_lock($dir);
            foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
                $session = read_json($file, []);
                if (is_owner_email((string)($session['email'] ?? ''))) write_json($file, ['mirror_own' => true] + $session);
            }
            fclose($gate);
        } elseif ($role === 'main') {
            $key = strtolower((string)preg_replace('/\s+/', '', (string)($in['key'] ?? '')));
            if (preg_match('/^[a-f0-9]{64}$/D', $key) !== 1) fail(400, 'Varu-NAS-i võti peab olema 64 märki. Kopeeri see varu-NAS-i haldusest.');
            $config = ['role' => 'main', 'url' => backup_url((string)($in['url'] ?? '')), 'key' => $key];
            $text = 'Varu-NAS seadistatud: ' . $config['url'];
        } elseif ($role === '') {
            $config = [];
            $text = 'Varu-NAS välja lülitatud';
        } else fail(400, 'Vigane valik.');
        write_json($dir . '/varu.json', $config);
        audit($dir, $owner, $text);
        if ($role === 'main') backup_push($data);
        reply(200, backup_public(backup_config($dir)) + ($role === 'mirror' ? ['key' => $config['key']] : []));
    }
    if (is_mirror($dir) && !in_array($action, ['ping', 'auth_state', 'login', 'logout', 'settings', 'users', 'audit', 'list', 'get', 'release_get', 'calc_get'], true)) {
        fail(503, 'See on varu-NAS: muudatusi saab teha ainult põhi-NAS-is.');
    }
}
