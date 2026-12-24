<?php
// 1.31.0 (kasutaja 24.12.2026: "kontroliks minu kodu oma, eraldi litsentsi backup … kui ühele ei vasta, vaatab kohe teist"): varu-NAS.
// Mõlemas NAS-is on sama pakett. Põhi-NAS (töö) saadab varu-NAS-i (kodu) kontod, õigused, seansid ja ühise andmebaasi; vestlusi,
// vigade logi ega kirjade parooli ei saadeta. 1.33.0: Lehemeister.exe saadetakse osadena, et selle saaks alla laadida ka varu-NAS-ist. Varu-NAS on ainult lugemiseks: vastab programmile, kas seanss ja litsents
// kehtivad. Kõik saadetav on krüptitud ja allkirjastatud ühise võtmega (AES-256-GCM), mille varu-NAS loob ja omanik kopeerib põhi-NAS-i.
// Seaded: auth/varu.json (ei lähe varukoopiasse ega teise NAS-i).
declare(strict_types=1);

const BACKUP_AAD = 'lehemeister-varu-v1';
const BACKUP_MINUTES = 5;                       // nii tihti saadab põhi-NAS muudatused
const BACKUP_CHUNK = 4 * 1024 * 1024;           // Lehemeister.exe osa suurus
const BACKUP_MAX_FILE = 10 * 1024 * 1024;       // suurem fail jäetakse vahele (PHP post_max_size on 16 MB)

function backup_config(string $dir): array { return read_json($dir . '/varu.json', []); }
function is_mirror(string $dir): bool { return (backup_config($dir)['role'] ?? '') === 'mirror'; }

function caller_ip(): string
{
    $ip = (string)($_SERVER['REMOTE_ADDR'] ?? '');
    // Edastatud aadressi usutakse ainult NAS-i enda pöördproksilt; otse tulnud päringus saab selle igaüks ise kirjutada.
    if (strncmp($ip, '127.', 4) !== 0 && $ip !== '::1') return $ip;
    $parts = array_filter(array_map('trim', explode(',', (string)($_SERVER['HTTP_X_FORWARDED_FOR'] ?? ''))));
    return $parts !== [] ? (string)end($parts) : $ip;
}

/** Kohtvõrk või (varu-NAS-is) sama avalik aadress, kust põhi-NAS andmeid saadab = ettevõtte võrk. */
function company_client(string $dir): bool
{
    if (is_local_client((string)($_SERVER['REMOTE_ADDR'] ?? ''))) return true;
    $config = backup_config($dir);
    return ($config['role'] ?? '') === 'mirror' && ($config['work_ip'] ?? '') !== '' && $config['work_ip'] === caller_ip();
}

/**
 * 1.35.0 (kasutaja 24.12.2026: "saan ka selle varu omas seadistada ja hallata ning nad suhtlevad omavahel … mõtlen kasutajatega"):
 * tavakasutajaid ja rühmi saab muuta ka varuserveris. Põhi-NAS võtab ise ühendust (töö NAS-i ei avata internetti): teate vastuses annab
 * varuserver muudatused, mis seal on pärast viimast saatmist tehtud (võrdlus failiga varu-base.json). Kui sama välja muudeti mõlemas,
 * jääb põhi-NAS-i oma. Omanikku, administraatoreid, paroole ega konto aadressi varuserverist EI võeta vastu – ka siis, kui varuserver
 * on kellegi teise käes (kontrollib põhi-NAS, sync_apply).
 */
const MIRROR_EDIT = ['user_add', 'user_update', 'user_features', 'user_operators', 'user_chat_only', 'user_delete', 'group_save', 'group_delete'];
const SYNC_FIELDS = ['name', 'active', 'team', 'hidden', 'seat_limit', 'operators', 'chat_only', 'contact'];

/** Muudetavad kontod: aadress → väljad. Administraatorid ja parooliga kontod jäävad välja. */
function sync_users(array $users): array
{
    $out = [];
    foreach ($users as $user) {
        if (!is_array($user) || ($user['role'] ?? 'user') === 'admin' || is_owner_email((string)($user['email'] ?? ''))) continue;
        $row = ['email' => (string)$user['email']];
        foreach (SYNC_FIELDS as $field) if (isset($user[$field])) $row[$field] = $user[$field];
        $out[fold((string)$user['email'])] = $row;
    }
    return $out;
}

function sync_groups(array $settings): array { return array_column(load_groups($settings), null, 'key'); }

/** Mis on $now-s teisiti kui $base-s: ['users' => [võti => väljad või null (kustutatud)], 'groups' => [...]]. */
function sync_diff(array $base, array $now): array
{
    $changes = ['users' => [], 'groups' => []];
    foreach ($now['users'] as $key => $row) {
        $old = $base['users'][$key] ?? null;
        if ($old === null) { $changes['users'][$key] = ['new' => true] + $row; continue; }
        $fields = [];
        foreach (SYNC_FIELDS as $field) if (($row[$field] ?? null) !== ($old[$field] ?? null)) $fields[$field] = $row[$field] ?? null;
        if ($fields !== []) $changes['users'][$key] = $fields;
    }
    foreach (array_keys(array_diff_key($base['users'], $now['users'])) as $key) $changes['users'][$key] = null;
    foreach ($now['groups'] as $key => $row) if ($row !== ($base['groups'][$key] ?? null)) $changes['groups'][$key] = $row;
    foreach (array_keys(array_diff_key($base['groups'], $now['groups'])) as $key) $changes['groups'][$key] = null;
    return $changes;
}

/** Jätab alles ainult need muudatused, mille kohta põhi-NAS-is ei ole pärast sama algseisu midagi muudetud ja mis seal veel puuduvad. */
function sync_keep(array $changes, array $base, array $main): array
{
    foreach ($changes['users'] as $key => $row) {
        $old = $base['users'][$key] ?? null;
        $now = $main['users'][$key] ?? null;
        if ($row === null) { if ($now === null || $now !== $old) unset($changes['users'][$key]); continue; }
        if (!empty($row['new'])) { if ($now !== null) unset($changes['users'][$key]); continue; }
        if ($now === null) { unset($changes['users'][$key]); continue; }
        foreach ($row as $field => $value)
            if (($now[$field] ?? null) !== ($old[$field] ?? null) || ($now[$field] ?? null) === $value) unset($changes['users'][$key][$field]);
        if ($changes['users'][$key] === []) unset($changes['users'][$key]);
    }
    foreach ($changes['groups'] as $key => $row) {
        $now = $main['groups'][$key] ?? null;
        if ($now !== ($base['groups'][$key] ?? null) || $now === $row) unset($changes['groups'][$key]);
    }
    return $changes;
}

/**
 * Kannab muudatused kontode ja rühmade peale. Kasutab nii põhi-NAS (võõras sisend: iga väli kontrollitakse uuesti) kui ka varuserver.
 * Tagastab [kasutajad, rühmad, kirjeldused, kustutatud aadressid, väljalülitatud aadressid].
 */
function sync_apply(array $users, array $groups, array $changes): array
{
    $done = $deleted = $disabled = [];
    foreach (is_array($changes['groups'] ?? null) ? $changes['groups'] : [] as $key => $row) {
        $key = (string)$key;
        if ($row === null) {
            if (!isset($groups[$key])) continue;
            $done[] = 'rühm kustutatud: ' . $groups[$key]['name'];
            unset($groups[$key]);
            continue;
        }
        $clean = is_array($row) ? load_groups(['groups' => [['key' => $key] + $row]]) : [];
        if (count($clean) !== 1 || (!isset($groups[$key]) && count($groups) >= MAX_GROUPS)) continue;
        $done[] = (isset($groups[$key]) ? 'rühm muudetud: ' : 'rühm lisatud: ') . $clean[0]['name'];
        $groups[$key] = $clean[0];
    }
    known_groups(array_values($groups));
    foreach (is_array($changes['users'] ?? null) ? $changes['users'] : [] as $row_key => $row) {
        $index = find_user($users, (string)$row_key);
        $user = $index === null ? null : $users[$index];
        if ($user !== null && (($user['role'] ?? 'user') === 'admin' || is_owner($user))) continue;
        if ($row === null) {
            if ($user === null) continue;
            $deleted[] = (string)$user['email'];
            $done[] = 'konto kustutatud: ' . $user['email'];
            array_splice($users, $index, 1);
            continue;
        }
        if (!is_array($row)) continue;
        $new = !empty($row['new']);
        if ($new === ($user !== null)) continue;
        if ($new) {
            $email = trim((string)($row['email'] ?? ''));
            $name = clean_name(is_string($row['name'] ?? null) ? $row['name'] : '');
            $valid = strpos($email, '@') !== false ? filter_var($email, FILTER_VALIDATE_EMAIL) !== false : clean_name($email) === $email;
            if ($email === '' || strlen($email) > 254 || !$valid || $name === '' || preg_match('/[<>"]/', $email . $name) || is_owner_email($email) || is_owner_email($name) || login_taken($users, $email)) continue;
            $user = ['email' => $email, 'name' => $name, 'role' => 'user', 'active' => true, 'hash' => '', 'created' => time(), 'last_login' => 0];
        }
        $before = $user;
        foreach (SYNC_FIELDS as $field) {
            if (!array_key_exists($field, $row)) continue;
            $value = $row[$field];
            switch ($field) {
                case 'name':
                    $value = clean_name(is_string($value) ? $value : '');
                    $taken = false;
                    foreach ($users as $i => $other) if ($i !== $index && (fold((string)($other['name'] ?? '')) === fold($value) || fold((string)($other['email'] ?? '')) === fold($value))) $taken = true;
                    if ($value !== '' && !preg_match('/[<>"]/', $value) && !$taken) $user['name'] = $value;
                    break;
                case 'contact':
                    if ($value === null || $value === '') $user['contact'] = '';
                    elseif (is_string($value) && filter_var($value, FILTER_VALIDATE_EMAIL) !== false && !is_owner_email($value) && !login_taken($users, $value)) $user['contact'] = $value;
                    break;
                case 'active': $user['active'] = $value !== false; break;
                case 'team': $user['team'] = clean_team($value ?? ''); break;
                case 'hidden': $user['hidden'] = is_array($value) ? array_values(array_intersect(FEATURES, array_filter($value, 'is_string'))) : []; break;
                case 'seat_limit': $user['seat_limit'] = max(1, min(1000, (int)$value)); break;
                case 'operators': $user['operators'] = operator_list($value ?? []); break;
                case 'chat_only': if ($value === true) $user['chat_only'] = true; else unset($user['chat_only']); break;
            }
        }
        if ($user === $before && !$new) continue;
        if (($before['active'] ?? true) && !$user['active']) $disabled[] = (string)$user['email'];
        $done[] = ($new ? 'konto lisatud: ' : 'konto muudetud: ') . $user['email'];
        if ($index === null) $users[] = $user; else $users[$index] = $user;
    }
    foreach ($users as $i => $user) if (($user['team'] ?? '') !== '' && !isset($groups[$user['team']]) && ($user['role'] ?? 'user') !== 'admin') $users[$i]['team'] = '';
    return [array_values($users), array_values($groups), $done, $deleted, $disabled];
}

/** Põhi-NAS: varuserveris tehtud muudatused. Tagastab mitu muudatust tuli. */
function sync_receive(string $data, array $changes): int
{
    $dir = auth_dir($data);
    $lock = auth_lock($dir);
    $users = load_users($dir);
    $settings = load_settings($dir);
    [$merged, $groups, $done, $deleted, $disabled] = sync_apply($users, sync_groups($settings), $changes);
    if ($done !== []) {
        if ($merged !== $users) save_users($dir, $merged);
        if ($groups !== load_groups($settings)) { $settings['groups'] = $groups; write_json($dir . '/settings.json', $settings); }
        foreach ($deleted as $email) {
            update_topic_membership(dirname($dir), $email);
            remove_group_membership(dirname($dir) . '/shares', $email);
            save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => ($i['email'] ?? '') !== $email)));
        }
        foreach (array_merge($deleted, $disabled) as $email) end_sessions_of($dir, $email);
        foreach ($done as $text) audit($dir, null, 'Varuserverist: ' . $text);
    }
    fclose($lock);
    return count($done);
}

/** Varuserver: mitu siin tehtud muudatust ootab põhi-NAS-i. */
function sync_waiting(string $dir): int
{
    $base = read_json($dir . '/varu-base.json', []);
    if (!is_mirror($dir) || !isset($base['users'], $base['groups'])) return 0;
    $changes = sync_diff($base, ['users' => sync_users(load_users($dir)), 'groups' => sync_groups(load_settings($dir))]);
    return count($changes['users']) + count($changes['groups']);
}

/** Varuserveris lubatud muudatus? Ülejäänu (administraatorid, paroolid, konto aadress) tehakse põhi-NAS-is. */
function check_mirror_edit(string $action, string $dir): void
{
    if (!is_file($dir . '/varu-base.json')) fail(503, 'Varuserver ei ole veel töö NAS-ilt andmeid saanud: vajuta seal „Saada kohe“.');
    if (strncmp($action, 'group_', 6) === 0) return;
    $body = json_body();
    if (($body['role'] ?? 'user') !== 'user') fail(503, 'See on varuserver: administraatoreid saab lisada ja muuta ainult töö NAS-is.');
    if ($action === 'user_add') return;
    $users = load_users($dir);
    $index = find_user($users, (string)($body['email'] ?? ''));
    if ($index === null) return;
    if (($users[$index]['role'] ?? 'user') === 'admin') fail(503, 'See on varuserver: administraatori kontot saab muuta ainult töö NAS-is.');
    $key = (string)$users[$index]['email'];
    if (isset($body['new_email']) && strpos($key, '@') !== false && fold(trim((string)$body['new_email'])) !== fold($key)) fail(503, 'See on varuserver: konto e-posti saab muuta ainult töö NAS-is.');
}

function backup_seal(string $key, array $value): string
{
    $iv = random_bytes(12);
    $tag = '';
    $text = openssl_encrypt((string)json_encode($value, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_INVALID_UTF8_SUBSTITUTE), 'aes-256-gcm', hex2bin($key), OPENSSL_RAW_DATA, $iv, $tag, BACKUP_AAD);
    if ($text === false) throw new RuntimeException('Krüptimine ebaõnnestus.');
    return $iv . $tag . $text;
}

function backup_open(string $key, string $blob): ?array
{
    if (strlen($blob) < 29) return null;
    $text = openssl_decrypt(substr($blob, 28), 'aes-256-gcm', hex2bin($key), OPENSSL_RAW_DATA, substr($blob, 0, 12), substr($blob, 12, 16), BACKUP_AAD);
    // 1.34.0: ilma pakkimiseta – Synology PHP profiilis ei ole zlib laiendust (gzcompress puudus päris NAS-is).
    $value = $text === false ? null : json_decode($text, true);
    return is_array($value) ? $value : null;
}

/** https alati; http ainult kohtvõrgu või VPN-i aadressile. */
function backup_url(string $value): string
{
    $url = rtrim(trim($value), '/') . '/';
    $parts = parse_url($url);
    $host = trim((string)($parts['host'] ?? ''), '[]');
    if (!is_array($parts) || $host === '' || isset($parts['user']) || isset($parts['query']) || !in_array($parts['scheme'] ?? '', ['https', 'http'], true)) fail(400, 'Vigane aadress. Näide: https://minu-nas.synology.me:53492/');
    if (preg_match('/(^|\.)quickconnect\.(to|cn)$/i', $host) === 1) fail(400, 'QuickConnecti aadress avab ainult DSM-i, mitte Lehemeistrit. Kasuta kodu NAS-i enda aadressi, nt https://minu-nas.synology.me:53492/');
    if ($parts['scheme'] === 'http' && (filter_var($host, FILTER_VALIDATE_IP) === false
        || filter_var($host, FILTER_VALIDATE_IP, FILTER_FLAG_NO_PRIV_RANGE | FILTER_FLAG_NO_RES_RANGE) !== false)) fail(400, 'Avaliku aadressi korral peab ühendus olema https:// (sertifikaadiga).');
    return $url;
}

/** Avab ühenduse. $verify = tavaline sertifikaadi kontroll; muidu tagastatakse sertifikaadi sõrmejälg, mille kutsuja kontrollib ise. */
function backup_connect(string $url, bool $verify, int $timeout, string &$cert)
{
    $parts = parse_url($url);
    $host = trim((string)$parts['host'], '[]');
    $tls = $parts['scheme'] === 'https';
    $ssl = $verify ? ['verify_peer' => true, 'verify_peer_name' => true] : ['verify_peer' => false, 'verify_peer_name' => false, 'allow_self_signed' => true, 'capture_peer_cert' => true];
    // IP-aadressi puhul ei saadeta serveri nime (SNI): NAS vastab siis oma vaikimisi sertifikaadiga.
    if (filter_var($host, FILTER_VALIDATE_IP) === false) $ssl['peer_name'] = $host; else $ssl['SNI_enabled'] = false;
    $target = ($tls ? 'ssl://' : 'tcp://') . (strpos($host, ':') !== false ? '[' . $host . ']' : $host) . ':' . (int)($parts['port'] ?? ($tls ? 443 : 80));
    $socket = @stream_socket_client($target, $code, $text, min($timeout, 10), STREAM_CLIENT_CONNECT, stream_context_create(['ssl' => $ssl]));
    if ($socket === false) return null;
    $cert = '';
    if ($tls && !$verify) {
        $peer = stream_context_get_params($socket)['options']['ssl']['peer_certificate'] ?? null;
        $cert = $peer === null ? '' : strtoupper((string)openssl_x509_fingerprint($peer, 'sha256'));
    }
    return $socket;
}

/**
 * Saadab krüptitud teate. 1.34.0 (kasutaja 24.12.2026: kodus on staatiline IP, domeeni ei ole): kui sertifikaat ei vasta aadressile, peab
 * varu-NAS ühise võtmega tõendama, et ühenduses nähtud sertifikaat on tema oma (own_certificate + HMAC). Nii ei saa keegi vahele tulla
 * ja sertifikaadi uuenemisel ei pea midagi uuesti seadma. Tõendatud sõrmejälg (config cert) antakse ka Windowsi programmidele.
 * Ise tehtud HTTP-päring: ei sõltu PHP seadest allow_url_fopen ega laiendustest peale openssl-i.
 */
function backup_post(array $config, array $value, int $timeout = 20): array
{
    $value['time'] = microtime(true);
    $value['nonce'] = bin2hex(random_bytes(16));
    $body = backup_seal($config['key'], $value);
    $state = ($value['kind'] ?? '') === 'state';
    $pin = (string)($config['cert'] ?? '');
    $cert = '';
    $socket = $state || $pin === '' ? backup_connect($config['url'], true, $timeout, $cert) : null;
    if ($socket === null) $socket = backup_connect($config['url'], false, $timeout, $cert);
    if ($socket === null) throw new RuntimeException('Varu-NAS ei vasta aadressil ' . $config['url'] . ' (kontrolli aadressi, ruuteri pordi suunamist ja kas varuserver käib).');
    if (!$state && $cert !== '' && !hash_equals($pin, $cert)) { fclose($socket); throw new RuntimeException('Varu-NAS-i sertifikaat muutus: vajuta „Saada kohe“.'); }
    $parts = parse_url($config['url']);
    $host = $parts['host'] . (isset($parts['port']) ? ':' . $parts['port'] : '');
    stream_set_timeout($socket, $timeout);
    $out = 'POST ' . ($parts['path'] ?? '/') . "api.php?a=mirror_put HTTP/1.0\r\nHost: " . $host . "\r\nContent-Type: application/octet-stream\r\nX-Lehemeister: 1\r\nContent-Length: " . strlen($body) . "\r\nConnection: close\r\n\r\n" . $body;
    for ($sent = 0; $sent < strlen($out); $sent += $n) {
        $n = @fwrite($socket, substr($out, $sent, 65536));
        if ($n === false || $n === 0) { fclose($socket); throw new RuntimeException('Ühendus varu-NAS-iga katkes saatmise ajal.'); }
    }
    $text = (string)stream_get_contents($socket);
    fclose($socket);
    $split = strpos($text, "\r\n\r\n");
    $reply = $split === false ? null : json_decode(substr($text, $split + 4), true);
    if (!is_array($reply)) {
        $line = strtok($text, "\r\n");
        throw new RuntimeException('Sellel aadressil ei vasta Lehemeister' . ($line !== false && preg_match('#^HTTP/\S+ (\d{3})#', $line, $m) === 1 ? ' (viga ' . $m[1] . ')' : '') . '.');
    }
    if (empty($reply['ok'])) throw new RuntimeException((string)($reply['error'] ?? 'Varu-NAS keeldus.'));
    if ($state && $cert !== '') {
        $own = (string)($reply['cert'] ?? '');
        if ($own === '' || !hash_equals(backup_proof($config['key'], $value['nonce'], $own), (string)($reply['proof'] ?? ''))) throw new RuntimeException('Varu-NAS-i sertifikaat ei vasta aadressile ja varu-NAS ei saanud seda kinnitada. Paigalda kodu NAS-i sama versiooni varuserveri pakett.');
        if (!hash_equals($own, $cert)) throw new RuntimeException('Hoiatus: sellel aadressil vastab võõra sertifikaadiga server. Midagi ei avaldatud (andmed on krüptitud). Kontrolli aadressi ja ruuterit.');
    }
    $reply['pin'] = $cert;
    return $reply;
}

function backup_proof(string $key, string $nonce, string $cert): string { return hash_hmac('sha256', 'sertifikaat|' . $nonce . '|' . $cert, (string)hex2bin($key)); }

/** Varu-NAS: selle serveri enda sertifikaadi sõrmejälg (ühendus iseendaga; port = see, millele päring tuli). Tühi = http või ei õnnestunud. */
function own_certificate(): string
{
    if (!is_https()) return '';
    $host = (string)($_SERVER['HTTP_HOST'] ?? '');
    $port = preg_match('/:(\d{1,5})$/D', $host, $m) === 1 ? (int)$m[1] : 443;
    $name = trim((string)preg_replace('/:\d{1,5}$/D', '', $host), '[]');
    $ssl = ['verify_peer' => false, 'verify_peer_name' => false, 'allow_self_signed' => true, 'capture_peer_cert' => true];
    if (filter_var($name, FILTER_VALIDATE_IP) === false && preg_match('/^[A-Za-z0-9.\-]+$/D', $name) === 1) $ssl['peer_name'] = $name; else $ssl['SNI_enabled'] = false;
    foreach (array_unique([(int)($_SERVER['SERVER_PORT'] ?? 0), $port]) as $try) {
        if ($try < 1 || $try > 65535) continue;
        $socket = @stream_socket_client('ssl://127.0.0.1:' . $try, $code, $text, 3, STREAM_CLIENT_CONNECT, stream_context_create(['ssl' => $ssl]));
        if ($socket === false) continue;
        $peer = stream_context_get_params($socket)['options']['ssl']['peer_certificate'] ?? null;
        fclose($socket);
        if ($peer !== null) return strtoupper((string)openssl_x509_fingerprint($peer, 'sha256'));
    }
    return '';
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
        $config['cert'] = $reply['pin'];
        $pinned = $reply['pin'];
        // 1.35.0: varuserveris muudetud kontod ja rühmad siia; ühtlustatud seis läheb tagasi samas korras.
        if (is_array($reply['changes'] ?? null) && ($got = sync_receive($data, $reply['changes'])) > 0) {
            $settings = load_settings($dir);
            unset($settings['smtp'], $settings['allow_remote'], $settings['public_url']);
            $reply = backup_post($config, ['kind' => 'state', 'users' => load_users($dir), 'settings' => $settings, 'sessions' => (object)$sessions, 'files' => (object)$files, 'force' => $force]);
        }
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
        if (isset($pinned)) $now['cert'] = $pinned;
        if (!empty($got)) { $now['got'] = $got; $now['got_time'] = time(); }
        if (isset($reply['release'])) $now['mirror_release'] = (string)$reply['release'];
        write_json($dir . '/varu.json', $now);
    }
    fclose($gate);
    return $error;
}

/** 1.33.0: saadab Lehemeister.exe (~170 MB) osadena, kui varus on muu versioon. Pooleli jäänud saatmine jätkub järgmisel korral. */
function backup_release(string $data): void
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    $info = release_info($data);
    if (($config['role'] ?? '') !== 'main' || !isset($config['mirror_release']) || $info === null || $config['mirror_release'] === $info['sha']) return;
    $gate = fopen($dir . '/.varu-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX | LOCK_NB)) return;
    $meta = ['kind' => 'release', 'version' => $info['version'], 'size' => (int)$info['size'], 'sha' => $info['sha'], 'released' => (int)($info['time'] ?? 0)];
    $note = '';
    $done = false;
    $handle = @fopen(release_path($data) . '/' . RELEASE_EXE, 'rb');
    try {
        if ($handle === false) throw new RuntimeException('faili ei saa lugeda');
        $until = time() + 240;
        $reply = backup_post($config, $meta);
        while (empty($reply['done'])) {
            $have = (int)($reply['have'] ?? -1);
            if ($have < 0 || $have >= $meta['size']) throw new RuntimeException('varu-NAS-i vastus ei sobi');
            $note = 'Lehemeister.exe ' . $info['version'] . ': saadetud ' . (int)floor($have * 100 / $meta['size']) . ' %, jätkub.';
            if (time() > $until) break;
            fseek($handle, $have);
            $reply = backup_post($config, $meta + ['offset' => $have, 'bytes' => base64_encode((string)fread($handle, BACKUP_CHUNK))], 60);
        }
        $done = !empty($reply['done']);
        if ($done) $note = 'Lehemeister.exe ' . $info['version'] . ' on ka varu-NAS-is.';
    } catch (Throwable $e) {
        $note = 'Lehemeister.exe saatmine katkes: ' . $e->getMessage();
    }
    if (is_resource($handle)) fclose($handle);
    $now = backup_config($dir);
    if (($now['key'] ?? '') === $config['key'] && ($now['role'] ?? '') === 'main') {
        $now['release_note'] = $note;
        if ($done) $now['mirror_release'] = $info['sha'];
        write_json($dir . '/varu.json', $now);
    }
    fclose($gate);
}

/** Programmifail läheb teele pärast vastuse saatmist (omanik ei oota brauseris). */
function backup_release_later(string $data): void
{
    register_shutdown_function(function () use ($data) {
        if (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
        @set_time_limit(400);
        backup_release($data);
    });
}

/** Varu-NAS: programmifaili osa. Fail läheb kasutusse alles siis, kui kogu faili kontrollsumma klapib. */
function mirror_release(string $data, array $in): array
{
    $sha = (string)($in['sha'] ?? '');
    $version = (string)($in['version'] ?? '');
    $size = (int)($in['size'] ?? 0);
    if (preg_match('/^[A-F0-9]{64}$/D', $sha) !== 1 || preg_match('/^\d+(\.\d+){1,3}$/D', $version) !== 1 || $size < 1 || $size > MAX_RELEASE) fail(400, 'Vigane programmifaili kirje.');
    if ((release_info($data)['sha'] ?? '') === $sha) return ['done' => true];
    $uploads = rtrim($data, '/') . '/uploads';
    ensure_dir($uploads);
    $part = $uploads . '/varu-' . $sha . '.part';
    foreach (glob($uploads . '/varu-*.part') ?: [] as $stale) if ($stale !== $part) @unlink($stale);
    clearstatcache(true, $part);
    $have = is_file($part) ? (int)filesize($part) : 0;
    if (isset($in['bytes']) && (int)($in['offset'] ?? -1) === $have) {
        $bytes = base64_decode((string)$in['bytes'], true);
        if ($bytes === false || $bytes === '' || $have + strlen($bytes) > $size) fail(400, 'Vigane programmifaili osa.');
        if (file_put_contents($part, $bytes, FILE_APPEND) !== strlen($bytes)) { @unlink($part); fail(500, 'Programmifaili osa ei saanud salvestada (kas kettal on ruumi?).'); }
        $have += strlen($bytes);
    }
    if ($have < $size) return ['done' => false, 'have' => $have];
    if (strtoupper((string)hash_file('sha256', $part)) !== $sha) { @unlink($part); fail(409, 'Programmifaili kontrollsumma ei klapi: saadetakse uuesti.'); }
    $folder = release_dir($data);
    @unlink($folder . '/release.json');
    if (!rename($part, $folder . '/' . RELEASE_EXE)) fail(500, 'Programmifaili ei saanud salvestada.');
    write_json($folder . '/release.json', ['version' => $version, 'size' => $size, 'sha' => $sha, 'time' => max(time(), (int)($in['released'] ?? 0)), 'by' => 'põhi-NAS', 'previous' => '']);
    return ['done' => true];
}

/** Pärast kasutaja päringut (vastus on juba saadetud): kui viimasest saatmisest on üle BACKUP_MINUTES minuti, saadetakse muudatused. */
function backup_tick(string $data): void
{
    $config = backup_config(auth_dir($data));
    if (($config['role'] ?? '') !== 'main' || (int)($config['last_try'] ?? 0) > time() - BACKUP_MINUTES * 60) return;
    register_shutdown_function(function () use ($data) {
        if (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
        @set_time_limit(400);
        if (backup_push($data) === '') backup_release($data);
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
    $extra = [];
    if (($in['kind'] ?? '') === 'release') {
        $extra = mirror_release($data, $in);
    } elseif (($in['kind'] ?? '') === 'file') {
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
        // 1.35.0: siin tehtud muudatused jäävad alles ja lähevad vastusega põhi-NAS-i.
        $main = ['users' => sync_users($users), 'groups' => sync_groups($settings)];
        $base = read_json($dir . '/varu-base.json', []);
        if (isset($base['users'], $base['groups'])) {
            $changes = sync_keep(sync_diff($base, ['users' => sync_users(load_users($dir)), 'groups' => sync_groups($old)]), $base, $main);
            if ($changes['users'] !== [] || $changes['groups'] !== []) {
                [$users, $settings['groups']] = sync_apply($users, $main['groups'], $changes);
                $extra['changes'] = $changes;
            }
        }
        save_users($dir, $users);
        write_json($dir . '/settings.json', $settings);
        // Võrdluse alus = põhi-NAS-i seis ILMA siinsete muudatusteta: kui vastus põhi-NAS-i ei jõua, saadetakse need järgmisel korral uuesti.
        write_json($dir . '/varu-base.json', $main);
        $own = own_certificate();
        $config['own_cert'] = $own;
        if ($own !== '') $extra += ['cert' => $own, 'proof' => backup_proof((string)$config['key'], (string)($in['nonce'] ?? ''), $own)];
    } else fail(400, 'Tundmatu teade.');
    $config['last'] = $in['time'];
    $config['last_ok'] = time();
    $config['work_ip'] = caller_ip();
    write_json($dir . '/varu.json', $config);
    reply(200, ['ok' => true, 'need' => $need, 'release' => (string)(release_info($data)['sha'] ?? '')] + $extra);
}

function backup_public(array $config): array
{
    return ['ok' => true, 'role' => (string)($config['role'] ?? ''), 'url' => (string)($config['url'] ?? ''), 'last_ok' => (int)($config['last_ok'] ?? 0),
        'last_error' => (string)($config['last_error'] ?? ''), 'skipped' => (int)($config['skipped'] ?? 0), 'release_note' => (string)($config['release_note'] ?? ''), 'cert' => (string)($config['cert'] ?? ''), 'got' => (int)($config['got'] ?? 0), 'got_time' => (int)($config['got_time'] ?? 0), 'work_ip' => (string)($config['work_ip'] ?? '')];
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
        if ($error === '') backup_release_later($data);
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
        if ($role === 'main' && backup_push($data) === '') backup_release_later($data);
        reply(200, backup_public(backup_config($dir)) + ($role === 'mirror' ? ['key' => $config['key']] : []));
    }
    if (is_mirror($dir) && in_array($action, MIRROR_EDIT, true)) { check_mirror_edit($action, $dir); return; }
    if (is_mirror($dir) && !in_array($action, ['ping', 'auth_state', 'login', 'logout', 'settings', 'users', 'requests', 'release_folder', 'audit', 'list', 'get', 'release_get', 'calc_get', 'installer'], true)) {
        fail(503, 'See on varuserver: siin saab muuta kasutajaid ja rühmi. Muu tehakse töö NAS-is.');
    }
}
