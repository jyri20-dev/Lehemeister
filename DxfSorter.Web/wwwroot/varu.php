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

/**
 * 1.39.0 (kasutaja 25.12.2026: "see varu on mul kodus ja minu pea server, siis peab sellel võimalusi, õiguseid rohkem olema kui kohapeal"):
 * peaserver = varu-NAS, millele omanik on töö NAS-is andnud täisõigused (varu.json → home_main, vaikimisi jah). Siis saab seal muuta
 * kõike: administraatoreid, paroole, konto aadresse, seadeid, programmi, vigade logi, ettepanekuid ja arvuteid; sama välja samaaegsel
 * muutmisel jääb peaserveri oma. Ühenduse algatab endiselt töö NAS (seda ei avata internetti). Muudatused käivad kahel viisil:
 *   - väljad (kontod, rühmad, seaded): võrdlus viimati saadetud seisuga (varu-base.json, level 2);
 *   - toimingud (kustutamised, kutsed, koodid, aadressi muutmine): järjekord varu-jark.json, mille töö NAS täidab üks kord ja kinnitab.
 * Omaniku kontol saab ka peaserverist muuta ainult nime ja parooli. Andmebaasi faile ja vestlusi peaserverist ei muudeta.
 */
const SYNC_LEVEL = 2;
const SYNC_FULL = ['role', 'hash'];
const SYNC_SETTINGS = ['hidden', 'login_pin', 'public_download', 'update_folder', 'release_auto', 'smtp'];
const HOME_MAIN_ACTIONS = ['invite', 'invite_delete', 'invite_info', 'accept', 'forgot', 'change_password', 'owner_challenge', 'owner_recover', 'settings_save', 'mail_test',
    'request_approve', 'request_reject', 'user_pin', 'device_revoke', 'auth_export', 'errors', 'error_get', 'errors_delete', 'suggestions', 'suggestion_done', 'suggestion_delete',
    'clients', 'client_delete', 'release_put', 'release_adopt', 'release_delete', 'release_auto_set', 'release_folder_set'];
const POLL_SECONDS = 60;                        // nii tihti küsib töö NAS peaserverilt, kas seal on midagi muudetud

/** Kas see server on peaserver (varu-NAS täisõigustega). */
function is_home_main(string $dir): bool { $config = backup_config($dir); return ($config['role'] ?? '') === 'mirror' && !empty($config['full']); }

/** Töö NAS: kas kodune server on peaserver. */
function home_main_on(array $config): bool { return ($config['role'] ?? '') === 'main' && ($config['home_main'] ?? true) !== false; }

/** Muudetavad kontod: aadress → väljad. Ilma täisõigusteta jäävad administraatorid ja paroolid välja. */
function sync_users(array $users, bool $full = false): array
{
    $out = [];
    foreach ($users as $user) {
        if (!is_array($user)) continue;
        $owner = is_owner_email((string)($user['email'] ?? ''));
        if (!$full && ($owner || ($user['role'] ?? 'user') === 'admin')) continue;
        $row = ['email' => (string)$user['email']];
        foreach ($owner ? ['name', 'hash'] : ($full ? array_merge(SYNC_FIELDS, SYNC_FULL) : SYNC_FIELDS) as $field) if (isset($user[$field])) $row[$field] = $user[$field];
        $out[fold((string)$user['email'])] = $row;
    }
    return $out;
}

function sync_settings(array $settings): array
{
    $out = [];
    foreach (SYNC_SETTINGS as $field) if (isset($settings[$field])) $out[$field] = $settings[$field];
    return $out;
}

/** Võõras sisend (peaserverist) → lubatud seadete väljad; vigane väli jääb välja. */
function settings_clean(array $in): array
{
    $out = [];
    foreach (['login_pin', 'public_download', 'release_auto'] as $field) if (is_bool($in[$field] ?? null)) $out[$field] = $in[$field];
    if (is_array($in['hidden'] ?? null)) {
        $hidden = array_values(array_intersect(FEATURES, array_filter($in['hidden'], 'is_string')));
        if (count($hidden) < count(FEATURES)) $out['hidden'] = $hidden;
    }
    if (is_string($in['update_folder'] ?? null) && valid_update_folder($in['update_folder'])) $out['update_folder'] = $in['update_folder'];
    $smtp = $in['smtp'] ?? null;
    if (is_array($smtp)) {
        $text = fn(string $key): string => is_string($smtp[$key] ?? null) && strlen($smtp[$key]) <= 500 && preg_match('/[\r\n\0]/', $smtp[$key]) !== 1 ? $smtp[$key] : '';
        $host = $text('host');
        $from = $text('from_email');
        if (($host === '' || preg_match('/^[A-Za-z0-9.\-]+$/D', $host) === 1) && ($from === '' || filter_var($from, FILTER_VALIDATE_EMAIL) !== false))
            $out['smtp'] = ['host' => $host, 'port' => max(1, min(65535, (int)($smtp['port'] ?? 587))), 'security' => in_array($smtp['security'] ?? '', ['starttls', 'ssl', 'none'], true) ? $smtp['security'] : 'starttls',
                'user' => $text('user'), 'password' => $text('password'), 'from_email' => $from, 'from_name' => clean_name($text('from_name') !== '' ? $text('from_name') : 'Lehemeister')];
    }
    return $out;
}

function sync_fields(array $row, array $old): array
{
    $fields = [];
    foreach (array_merge(SYNC_FIELDS, SYNC_FULL) as $field) if (($row[$field] ?? null) !== ($old[$field] ?? null)) $fields[$field] = $row[$field] ?? null;
    return $fields;
}

function sync_groups(array $settings): array { return array_column(load_groups($settings), null, 'key'); }

/** Mis on $now-s teisiti kui $base-s: ['users' => [võti => väljad või null (kustutatud)], 'groups' => [...]]. */
function sync_diff(array $base, array $now): array
{
    $changes = ['users' => [], 'groups' => []];
    foreach ($now['users'] as $key => $row) {
        $old = $base['users'][$key] ?? null;
        if ($old === null) { $changes['users'][$key] = ['new' => true] + $row; continue; }
        $fields = sync_fields($row, $old);
        if ($fields !== []) $changes['users'][$key] = $fields;
    }
    foreach (array_keys(array_diff_key($base['users'], $now['users'])) as $key) $changes['users'][$key] = null;
    foreach ($now['groups'] as $key => $row) if ($row !== ($base['groups'][$key] ?? null)) $changes['groups'][$key] = $row;
    foreach (array_keys(array_diff_key($base['groups'], $now['groups'])) as $key) $changes['groups'][$key] = null;
    if (isset($base['settings'], $now['settings']))
        foreach ($now['settings'] as $field => $value) if ($value !== ($base['settings'][$field] ?? null)) $changes['settings'][$field] = $value;
    return $changes;
}

/**
 * Jätab alles ainult need muudatused, mis töö NAS-is veel puuduvad. Kui sama välja muudeti ka seal, jääb töö NAS-i oma –
 * peaserveri ($full) puhul aga peaserveri oma. Töö NAS-is kustutatud kontot peaserveri välja muudatus tagasi ei too.
 */
function sync_keep(array $changes, array $base, array $main, bool $full = false): array
{
    foreach ($changes['users'] as $key => $row) {
        $old = $base['users'][$key] ?? null;
        $now = $main['users'][$key] ?? null;
        if ($row === null) { if ($now === null || (!$full && $now !== $old)) unset($changes['users'][$key]); continue; }
        if (!empty($row['new'])) { if ($now !== null) unset($changes['users'][$key]); continue; }
        if ($now === null) { unset($changes['users'][$key]); continue; }
        foreach ($row as $field => $value)
            if ((!$full && ($now[$field] ?? null) !== ($old[$field] ?? null)) || ($now[$field] ?? null) === $value) unset($changes['users'][$key][$field]);
        if ($changes['users'][$key] === []) unset($changes['users'][$key]);
    }
    foreach ($changes['groups'] as $key => $row) {
        $now = $main['groups'][$key] ?? null;
        if ((!$full && $now !== ($base['groups'][$key] ?? null)) || $now === $row) unset($changes['groups'][$key]);
    }
    foreach ($changes['settings'] ?? [] as $field => $value) if (!$full || ($main['settings'][$field] ?? null) === $value) unset($changes['settings'][$field]);
    return $changes;
}

/**
 * Kannab muudatused kontode ja rühmade peale. Kasutab nii põhi-NAS (võõras sisend: iga väli kontrollitakse uuesti) kui ka varuserver.
 * Tagastab [kasutajad, rühmad, kirjeldused, kustutatud aadressid, aadressid, mille seansid lõpevad].
 */
function sync_apply(array $users, array $groups, array $changes, bool $full = false): array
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
        $owner = $user !== null && is_owner($user);
        if ($user !== null && !$full && ($owner || ($user['role'] ?? 'user') === 'admin')) continue;
        if ($row === null) {
            if ($user === null || $owner) continue;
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
        foreach ($owner ? ['name', 'hash'] : ($full ? ['hash', 'role', ...SYNC_FIELDS] : SYNC_FIELDS) as $field) {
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
                // Parool ainult räsina; administraatoril peab parool olema.
                case 'hash':
                    if (is_string($value) && preg_match('/^\$(2y|argon2id?)\$[\x21-\x7E]{20,250}$/D', $value) === 1) $user['hash'] = $value;
                    elseif (($value === null || $value === '') && !$owner && ($row['role'] ?? $user['role']) !== 'admin') $user['hash'] = '';
                    break;
                case 'role': $user['role'] = $value === 'admin' && $user['hash'] !== '' ? 'admin' : 'user'; break;
            }
        }
        if ($user === $before && !$new) continue;
        $hash = (string)($before['hash'] ?? '');
        if ((($before['active'] ?? true) && !$user['active']) || (($before['role'] ?? 'user') === 'admin' && $user['role'] !== 'admin') || ($hash !== '' && $hash !== (string)($user['hash'] ?? ''))) $disabled[] = (string)$user['email'];
        $done[] = ($new ? 'konto lisatud: ' : 'konto muudetud: ') . $user['email'];
        if ($index === null) $users[] = $user; else $users[$index] = $user;
    }
    foreach ($users as $i => $user) if (($user['team'] ?? '') !== '' && !isset($groups[$user['team']]) && ($user['role'] ?? 'user') !== 'admin') $users[$i]['team'] = '';
    return [array_values($users), array_values($groups), $done, $deleted, $disabled];
}

/** Teises serveris juba kasutatud kutse või paroolilink kaob: konto tekkis või selle parool muutus. */
function used_invites(string $dir, array $before, array $after): void
{
    $old = [];
    foreach ($before as $user) $old[fold((string)($user['email'] ?? ''))] = (string)($user['hash'] ?? '');
    $used = [];
    foreach ($after as $user) {
        $email = fold((string)($user['email'] ?? ''));
        if (!array_key_exists($email, $old) || $old[$email] !== (string)($user['hash'] ?? '')) $used[$email] = true;
    }
    $invites = load_invites($dir);
    $left = array_values(array_filter($invites, fn($i) => !isset($used[fold((string)($i['email'] ?? ''))])));
    if (count($left) !== count($invites)) save_invites($dir, $left);
}

/** Töö NAS: teises serveris tehtud muudatused. Tagastab mitu muudatust tuli. */
function sync_receive(string $data, array $changes, bool $full = false): int
{
    $dir = auth_dir($data);
    $lock = auth_lock($dir);
    $users = load_users($dir);
    $settings = load_settings($dir);
    [$merged, $groups, $done, $deleted, $ended] = sync_apply($users, sync_groups($settings), $changes, $full);
    $next = $settings;
    if ($groups !== load_groups($settings)) $next['groups'] = $groups;
    if ($full && is_array($changes['settings'] ?? null)) {
        foreach (settings_clean($changes['settings']) as $field => $value) {
            if (($settings[$field] ?? null) === $value) continue;
            $next[$field] = $value;
            $done[] = 'seade muudetud: ' . (['hidden' => 'tööülesanded kõigile', 'login_pin' => 'kood uues arvutis', 'public_download' => 'allalaadimine väljast', 'update_folder' => 'uuenduste kaust',
                'release_auto' => 'uus programm ise kasutusele', 'smtp' => 'kirjade saatmine'][$field]);
        }
    }
    if ($done !== []) {
        // Peaserverist tuleb kasutatud kutse kustutamine järjekorras eraldi; siin kaoks uue konto äsja saadetud paroolilink.
        if ($merged !== $users) { if (!$full) used_invites($dir, $users, $merged); save_users($dir, $merged); }
        if ($next !== $settings) write_json($dir . '/settings.json', $next);
        foreach ($deleted as $email) {
            update_topic_membership(dirname($dir), $email);
            remove_group_membership(dirname($dir) . '/shares', $email);
            save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => ($i['email'] ?? '') !== $email)));
        }
        foreach (array_merge($deleted, $ended) as $email) end_sessions_of($dir, $email);
        foreach ($done as $text) audit($dir, null, ($full ? 'Peaserverist: ' : 'Varuserverist: ') . $text);
    }
    fclose($lock);
    return count($done);
}

// ---- 1.39.0: peaserveri toimingute järjekord (varu-jark.json: next, items)

function mirror_queue(string $dir, array $item): void
{
    if (!is_home_main($dir)) return;
    $gate = fopen($dir . '/.varu-jark-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX)) fail(500, 'Muudatust ei saanud töö NAS-i järjekorda panna.');
    $queue = read_json($dir . '/varu-jark.json', []);
    // Number ajast: pärast varukoopiast taastamist ei alga loendus uuesti (töö NAS peaks väikesi numbreid juba tehtuks).
    $n = max((int)($queue['next'] ?? 1), (int)(microtime(true) * 1000));
    $queue['items'][] = ['n' => $n, 't' => time()] + $item;
    $queue['next'] = $n + 1;
    write_json($dir . '/varu-jark.json', $queue);
    fclose($gate);
}

function mirror_pending(string $dir): array
{
    $items = read_json($dir . '/varu-jark.json', [])['items'] ?? [];
    return is_array($items) ? array_values(array_filter($items, 'is_array')) : [];
}

/** Võrdluse alus uue aadressiga (konto e-post muudeti peaserveris). */
function base_rename(array $base, array $item): array
{
    [$from, $to] = [fold((string)($item['from'] ?? '')), (string)($item['to'] ?? '')];
    if (!isset($base['users'][$from]) || isset($base['users'][fold($to)])) return $base;
    $base['users'][fold($to)] = ['email' => $to] + $base['users'][$from];
    unset($base['users'][$from]);
    return $base;
}

/** Töö NAS on toimingud kuni numbrini $ack täitnud. */
function mirror_ack(string $dir, int $ack): void
{
    if ($ack < 1 || mirror_pending($dir) === []) return;
    $gate = fopen($dir . '/.varu-jark-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX)) return;
    $queue = read_json($dir . '/varu-jark.json', []);
    $base = $old = read_json($dir . '/varu-base.json', []);
    foreach ($queue['items'] ?? [] as $item) if ((int)($item['n'] ?? 0) <= $ack && ($item['op'] ?? '') === 'rename') $base = base_rename($base, $item);
    if ($base !== $old) write_json($dir . '/varu-base.json', $base);
    $queue['items'] = array_values(array_filter($queue['items'] ?? [], fn($i) => (int)($i['n'] ?? 0) > $ack));
    write_json($dir . '/varu-jark.json', $queue);
    fclose($gate);
}

/** Ootel toimingu väärtused, nt kustutatud vigade tunnused: mirror_wanted($dir, 'errors_delete', 'ids'). */
function mirror_wanted(string $dir, string $op, string $field): array
{
    $out = [];
    foreach (mirror_pending($dir) as $item) if (($item['op'] ?? '') === $op) foreach ((array)($item[$field] ?? []) as $value) if (is_string($value)) $out[$value] = true;
    return $out;
}

/** Töö NAS: täidab peaserveri toimingud, mida veel ei ole tehtud. Iga väli kontrollitakse uuesti. Tagastab viimase täidetud numbri. */
function queue_run(string $data, array $items, int $done): int
{
    $dir = auth_dir($data);
    foreach ($items as $item) {
        if (!is_array($item)) continue;
        $n = (int)($item['n'] ?? 0);
        if ($n <= $done) continue;
        $text = fn(string $key): string => is_string($item[$key] ?? null) ? $item[$key] : '';
        $ids = fn(string $pattern): array => array_values(array_filter((array)($item['ids'] ?? []), fn($id) => is_string($id) && preg_match($pattern, $id) === 1));
        $note = '';
        $lock = auth_lock($dir);
        switch ($text('op')) {
            case 'errors_delete':
                $count = delete_errors($data, $ids('/^\d{8}-\d{6}-[a-f0-9]{8}$/D'));
                if ($count > 0) $note = 'vigade logist kustutatud ' . $count . ' kirjet';
                break;
            case 'suggestion_delete':
                $count = 0;
                foreach ($ids('/^[a-zA-Z0-9\-]{8,60}$/D') as $id) if (suggestion_remove($data, $id)) $count++;
                if ($count > 0) $note = 'ettepanekutest kustutatud ' . $count;
                break;
            case 'suggestion_done':
                if (preg_match('/^[a-zA-Z0-9\-]{8,60}$/D', $text('id')) === 1) suggestion_mark($data, $text('id'), !empty($item['done']), error_text($item, 'note', 2000));
                break;
            case 'client_delete':
                if (preg_match('/^[a-f0-9]{40}$/D', $text('id')) === 1) @unlink(rtrim($data, '/') . '/clients/' . $text('id') . '.json');
                break;
            case 'request_done':
                $requests = load_requests($dir);
                save_requests($dir, array_values(array_filter($requests, fn($r) => (string)($r['id'] ?? '') !== $text('id'))));
                break;
            case 'invite':
                $invite = $item['invite'] ?? null;
                if (!is_array($invite) || !is_string($invite['email'] ?? null) || preg_match('/^[a-f0-9]{64}$/D', (string)($invite['hash'] ?? '')) !== 1 || (int)($invite['expires'] ?? 0) <= time()) break;
                $clean = ['hash' => $invite['hash'], 'email' => clean_key($invite['email']), 'name' => clean_name((string)($invite['name'] ?? '')), 'role' => ($invite['role'] ?? '') === 'admin' ? 'admin' : 'user',
                    'kind' => ($invite['kind'] ?? '') === 'reset' ? 'reset' : 'invite', 'by' => (string)($invite['by'] ?? ''), 'created' => (int)($invite['created'] ?? time()), 'expires' => min((int)$invite['expires'], time() + INVITE_DAYS * 86400)];
                save_invites($dir, array_merge(array_values(array_filter(load_invites($dir), fn($i) => fold((string)($i['email'] ?? '')) !== fold($clean['email']))), [$clean]));
                $note = ($clean['kind'] === 'reset' ? 'parooli link: ' : 'kutse: ') . $clean['email'];
                break;
            case 'invite_delete':
                save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => fold((string)($i['email'] ?? '')) !== fold($text('email')))));
                break;
            case 'pin':
                $entry = $item['entry'] ?? null;
                if (!is_array($entry) || preg_match('/^\$(2y|argon2id?)\$/', (string)($entry['hash'] ?? '')) !== 1) break;
                $pins = read_json($dir . '/pins.json', []);
                $pins[$text('key')] = ['hash' => $entry['hash'], 'until' => min((int)($entry['until'] ?? 0), time() + 86400), 'sent' => time(), 'tries' => 0];
                write_json($dir . '/pins.json', $pins);
                $note = 'sisselogimise kood: ' . explode('|', $text('key'))[0];
                break;
            case 'revoke':
                $users = load_users($dir);
                $index = find_user($users, $text('email'));
                if ($index === null || preg_match('/^[a-f0-9]{64}$/D', $text('device')) !== 1) break;
                $clients = active_devices($dir, (string)$users[$index]['email'])[$text('device')]['clients'] ?? [];
                $seat = session_lock($dir);
                revoke_sessions($dir, $users[$index]['email'], $text('device'));
                fclose($seat);
                $users[$index]['trusted'] = array_values(array_diff($users[$index]['trusted'] ?? [], $clients, [$text('device')]));
                save_users($dir, $users);
                $note = 'seadmekoht vabastatud: ' . $text('email');
                break;
            case 'rename':
                $users = load_users($dir);
                $index = find_user($users, $text('from'));
                $to = $text('to');
                if ($index === null || is_owner($users[$index]) || is_owner_email($to) || filter_var($to, FILTER_VALIDATE_EMAIL) === false || login_taken($users, $to)) break;
                $users[$index]['email'] = $to;
                save_users($dir, $users);
                end_sessions_of($dir, $text('from'));
                save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => fold((string)($i['email'] ?? '')) !== fold($text('from')))));
                move_user_shares(rtrim($data, '/') . '/shares', $text('from'), $to, (string)($users[$index]['name'] ?? ''));
                $note = 'konto e-post muudetud: ' . $text('from') . ' → ' . $to;
                break;
        }
        fclose($lock);
        if ($note !== '') audit($dir, null, 'Peaserverist: ' . $note);
        $done = $n;
    }
    return $done;
}

/** Võti, mille järgi peaserver võrdleb oma seisu töö NAS-i omaga. */
function sync_state(array $users, array $settings, bool $full): array
{
    return ['users' => sync_users($users, $full), 'groups' => sync_groups($settings)] + ($full ? ['level' => SYNC_LEVEL, 'settings' => sync_settings($settings)] : []);
}

/** Kas võrdluse alus sobib täisõigustega võrdlemiseks (vana versiooni alus ei tunne rolli ega parooli). */
function sync_base_full(array $base, bool $full): bool { return $full && ($base['level'] ?? 0) === SYNC_LEVEL; }

/** Varuserver: mitu siin tehtud muudatust ootab töö NAS-i. */
function sync_waiting(string $dir): int
{
    $base = read_json($dir . '/varu-base.json', []);
    if (!is_mirror($dir) || !isset($base['users'], $base['groups'])) return 0;
    $full = sync_base_full($base, is_home_main($dir));
    $changes = sync_diff($base, sync_state(load_users($dir), load_settings($dir), $full));
    return count($changes['users']) + count($changes['groups']) + count($changes['settings'] ?? []) + count(mirror_pending($dir));
}

/** Varuserveris (ilma täisõigusteta) lubatud muudatus? Ülejäänu (administraatorid, paroolid, konto aadress) tehakse töö NAS-is. */
function check_mirror_edit(string $action, string $dir): void
{
    if (!is_file($dir . '/varu-base.json')) fail(503, 'Varuserver ei ole veel töö NAS-ilt andmeid saanud: vajuta seal „Saada kohe“.');
    if (is_home_main($dir) || strncmp($action, 'group_', 6) === 0) return;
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
    $got = 0;
    $full = home_main_on($config);
    $ack = (int)($config['queue_done'] ?? 0);
    try {
        if (!owner_exists(load_users($dir))) throw new RuntimeException('Omaniku kontot ei ole: loo see enne varundamist.');
        $root = rtrim($data, '/') . '/files';
        $files = [];
        foreach (list_files($root) as $item) {
            if ($item['size'] > BACKUP_MAX_FILE) { $skipped++; continue; }
            $files[$item['path']] = $item['sha'];
        }
        // Peaserveris ootel toimingud (nt konto aadressi muutmine) enne kontode seisu.
        $level = (int)($config['mirror_level'] ?? 0);
        if ($full && $level >= SYNC_LEVEL) $got += backup_extra($data, $config, $ack);
        $state = function () use ($data, $dir, &$config, &$ack, $files, $force, $full, &$level): array {
            $settings = load_settings($dir);
            unset($settings['allow_remote'], $settings['public_url']);
            // Kirjade saatmine läheb ainult peaserverisse (saadab ise kutseid ja koode); tavalisse varusse mitte.
            if (!$full || $level < SYNC_LEVEL) unset($settings['smtp']);
            $sessions = [];
            foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
                $session = read_json($file, []);
                if (($session['expires'] ?? 0) > time()) $sessions[basename($file, '.json')] = $session;
            }
            return backup_post($config, ['kind' => 'state', 'users' => load_users($dir), 'settings' => $settings, 'sessions' => (object)$sessions, 'files' => (object)$files, 'force' => $force, 'full' => $full, 'ack' => $ack]);
        };
        $reply = $state();
        $config['cert'] = $reply['pin'];
        $pinned = $reply['pin'];
        $again = false;
        if ($full && $level < SYNC_LEVEL && (int)($reply['level'] ?? 0) >= SYNC_LEVEL) { $got += backup_extra($data, $config, $ack); $again = true; }
        $level = (int)($reply['level'] ?? 0);
        // 1.35.0: teises serveris muudetud kontod ja rühmad siia; ühtlustatud seis läheb tagasi samas korras.
        $came = is_array($reply['changes'] ?? null) ? sync_receive($data, $reply['changes'], $full) : 0;
        $got += $came;
        if ($came > 0 || $again) $reply = $state();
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
        if (isset($reply['release'])) { $now['mirror_release'] = (string)$reply['release']; $now['mirror_release_version'] = (string)($reply['release_version'] ?? ''); $now['mirror_release_time'] = isset($reply['release_time']) ? (float)$reply['release_time'] : null; $now['mirror_release_busy'] = !empty($reply['release_busy']); }
        if (isset($level)) $now['mirror_level'] = $level;
        $now['queue_done'] = $ack;
        write_json($dir . '/varu.json', $now);
    }
    fclose($gate);
    return $error;
}

/**
 * 1.39.0: peaserveri haldusele vajalik lisa (taotlused, vead, ettepanekud, arvutid, turvalogi) ja sealt ootel toimingud.
 * $ack = viimane täidetud toiming. Tagastab täidetud toimingute arvu.
 */
function backup_extra(string $data, array $config, int &$ack): int
{
    $dir = auth_dir($data);
    $clients = [];
    foreach (glob(rtrim($data, '/') . '/clients/*.json') ?: [] as $file) $clients[basename($file, '.json')] = read_json($file, []);
    $reply = backup_post($config, ['kind' => 'extra', 'full' => true, 'ack' => $ack, 'work_url' => base_url(load_settings($dir)), 'requests' => load_requests($dir), 'clients' => (object)$clients,
        'suggestions' => suggestion_list($data), 'errors' => array_map(fn($n) => basename($n, '.json'), error_names(error_folder($data))), 'audit' => audit_rows($dir, 300)]);
    $items = is_array($reply['queue'] ?? null) ? $reply['queue'] : [];
    $before = $ack;
    if ($items !== []) {
        $ack = queue_run($data, $items, $ack);
        // Kohe kirja: kui ühendus nüüd katkeb, ei tehta sama toimingut teist korda.
        $now = backup_config($dir);
        if (($now['key'] ?? '') === $config['key']) { $now['queue_done'] = $ack; write_json($dir . '/varu.json', $now); }
    }
    $batch = [];
    $size = 0;
    $until = time() + 60;
    $send = function () use (&$batch, &$size, $config): void { if ($batch !== []) backup_post($config, ['kind' => 'errors', 'errors' => (object)$batch]); $batch = []; $size = 0; };
    foreach (array_slice(is_array($reply['need_errors'] ?? null) ? $reply['need_errors'] : [], 0, KEEP_ERRORS) as $id) {
        if (!is_string($id) || preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/D', $id) !== 1) continue;
        $record = read_error(error_folder($data) . '/' . $id . '.json');
        if ($record === null) continue;
        $batch[$id] = $record;
        $size += strlen((string)($record['log'] ?? '')) + strlen((string)($record['details'] ?? '')) + 1000;
        if ($size > 3 * 1024 * 1024) $send();
        if (time() > $until) break;
    }
    $send();
    return $ack - $before;
}

/** Töö NAS küsib peaserverilt, kas seal on midagi muudetud (kerge päring iga minuti järel). */
function backup_poll(string $data): bool
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    if (!home_main_on($config) || (int)($config['mirror_level'] ?? 0) < SYNC_LEVEL) return false;
    try {
        return (int)(backup_post($config, ['kind' => 'poll'], 10)['waiting'] ?? 0) > 0;
    } catch (Throwable $e) {
        return false; // viga näitab järgmine tavaline saatmine
    }
}

/** 1.39.0: peaserverisse pandud uuem programm tuleb osadena siia (sama kontrollsummaga). */
function backup_release_pull(string $data, array $config): void
{
    $dir = auth_dir($data);
    $sha = (string)$config['mirror_release'];
    $version = (string)$config['mirror_release_version'];
    if (preg_match('/^[A-F0-9]{64}$/D', $sha) !== 1 || preg_match('/^\d+(\.\d+){1,3}$/D', $version) !== 1) return;
    $uploads = rtrim($data, '/') . '/uploads';
    ensure_dir($uploads);
    $part = $uploads . '/pea-' . $sha . '.part';
    foreach (glob($uploads . '/pea-*.part') ?: [] as $stale) if ($stale !== $part) @unlink($stale);
    $note = '';
    try {
        $until = time() + 240;
        while (true) {
            clearstatcache(true, $part);
            $have = is_file($part) ? (int)filesize($part) : 0;
            $reply = backup_post($config, ['kind' => 'release_read', 'sha' => $sha, 'offset' => $have], 60);
            $size = (int)($reply['size'] ?? 0);
            $bytes = base64_decode((string)($reply['bytes'] ?? ''), true);
            if ($size < 1 || $size > MAX_RELEASE || $have > $size || $bytes === false || $have + strlen($bytes) > $size) { @unlink($part); throw new RuntimeException('peaserveri vastus ei sobi'); }
            if ($bytes !== '' && file_put_contents($part, $bytes, FILE_APPEND) !== strlen($bytes)) { @unlink($part); throw new RuntimeException('faili ei saanud salvestada (kas kettal on ruumi?)'); }
            $have += strlen($bytes);
            if ($have >= $size) break;
            if ($bytes === '') throw new RuntimeException('peaserveri vastus ei sobi');
            $note = 'Lehemeister.exe ' . $version . ' tuleb peaserverist: ' . (int)floor($have * 100 / $size) . ' %, jätkub.';
            if (time() > $until) throw new RuntimeException('');
        }
        clearstatcache(true, $part);
        if (strtoupper((string)hash_file('sha256', $part)) !== $sha || exe_version($part) !== $version) { @unlink($part); throw new RuntimeException('kontrollsumma ei klapi, laaditakse uuesti'); }
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        // Toomise ajal pandi siia uuem programm või tehti uus otsus: see jääb.
        if (release_busy($data) || release_choice($data)['time'] >= (float)$config['mirror_release_time']) { fclose($lock); @unlink($part); throw new RuntimeException('siin on vahepeal uuem programm'); }
        $folder = release_dir($data);
        $target = $folder . '/' . RELEASE_EXE;
        $previous = read_json($folder . '/release.json', []);
        if (is_file($target)) @rename($target, $folder . '/eelmine-' . RELEASE_EXE);
        if (!@rename($part, $target)) throw new RuntimeException('faili ei saanud salvestada kausta ' . $folder);
        @chmod($target, 0660);
        clearstatcache();
        write_json($folder . '/release.json', ['version' => $version, 'size' => filesize($target), 'mtime' => filemtime($target), 'sha' => $sha, 'time' => time(), 'by' => 'peaserver', 'previous' => (string)($previous['version'] ?? '')]);
        release_ignore_folders($data);
        release_chosen($data, $sha, (float)$config['mirror_release_time']);
        fclose($lock);
        audit($dir, null, 'Peaserverist: Windowsi programm ' . $version . ', SHA-256 ' . $sha);
        $note = 'Lehemeister.exe ' . $version . ' tuli peaserverist.';
    } catch (Throwable $e) {
        if ($e->getMessage() !== '') $note = 'Lehemeister.exe toomine peaserverist katkes: ' . $e->getMessage();
    }
    $now = backup_config($dir);
    if (($now['key'] ?? '') === $config['key']) { $now['release_note'] = $note; write_json($dir . '/varu.json', $now); }
}

/** 1.33.0: saadab Lehemeister.exe (~170 MB) osadena, kui varus on muu versioon. Pooleli jäänud saatmine jätkub järgmisel korral. */
function backup_release(string $data): void
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    $info = release_info($data);
    if (($config['role'] ?? '') !== 'main' || !isset($config['mirror_release']) || $config['mirror_release'] === ($info['sha'] ?? '')) return;
    // Kummaski kausta pandud uus fail ei ole veel kasutusel: enne saab see paika, siis võrreldakse.
    if (!empty($config['mirror_release_busy']) || release_busy($data)) return;
    $mine = release_choice($data);
    $gate = fopen($dir . '/.varu-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX | LOCK_NB)) return;
    // Kehtib hilisem otsus, mitte suurem number: nii saab vigase versiooni tagasi võtta või eemaldada kummaski serveris.
    if (home_main_on($config) && isset($config['mirror_release_time']) && (float)$config['mirror_release_time'] > $mine['time']) {
        if ($config['mirror_release'] !== '') backup_release_pull($data, $config);
        else {
            release_remove($data, (float)$config['mirror_release_time']);
            audit($dir, null, 'Peaserverist: Windowsi programm eemaldatud');
        }
        fclose($gate);
        return;
    }
    if ($info === null) {
        try {
            if ($mine['time'] > 0 && (int)($config['mirror_level'] ?? 0) >= SYNC_LEVEL) backup_post($config, ['kind' => 'release_drop', 'released' => $mine['time']]);
        } catch (Throwable $e) {
            // Järgmisel korral uuesti.
        }
        fclose($gate);
        return;
    }
    $meta = ['kind' => 'release', 'version' => $info['version'], 'size' => (int)$info['size'], 'sha' => $info['sha'], 'released' => $mine['time']];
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
    if (is_home_main(auth_dir($data)) && (release_busy($data) || release_choice($data)['time'] > (float)($in['released'] ?? 0))) { @unlink($part); fail(409, 'Peaserveris on vahepeal uuem programm.'); }
    $folder = release_dir($data);
    @unlink($folder . '/release.json');
    if (!rename($part, $folder . '/' . RELEASE_EXE)) fail(500, 'Programmifaili ei saanud salvestada.');
    clearstatcache();
    write_json($folder . '/release.json', ['version' => $version, 'size' => $size, 'mtime' => filemtime($folder . '/' . RELEASE_EXE), 'sha' => $sha, 'time' => max(time(), (int)($in['released'] ?? 0)), 'by' => 'töö NAS', 'previous' => '']);
    release_ignore_folders($data);
    release_chosen($data, $sha, (float)($in['released'] ?? microtime(true)));
    return ['done' => true];
}

/**
 * Pärast kasutaja päringut (vastus on juba saadetud): kui viimasest saatmisest on üle BACKUP_MINUTES minuti, saadetakse muudatused.
 * 1.39.0: vahepeal küsitakse iga minuti järel, kas peaserveris on midagi muudetud; siis saadetakse kohe.
 */
function backup_tick(string $data): void
{
    $dir = auth_dir($data);
    $config = backup_config($dir);
    if (($config['role'] ?? '') !== 'main') return;
    $due = (int)($config['last_try'] ?? 0) <= time() - BACKUP_MINUTES * 60;
    $poll = !$due && home_main_on($config) && (int)($config['mirror_level'] ?? 0) >= SYNC_LEVEL && (int)@filemtime($dir . '/.varu-kysitud') <= time() - POLL_SECONDS;
    if (!$due && !$poll) return;
    @touch($dir . '/.varu-kysitud');
    register_shutdown_function(function () use ($data, $due) {
        if (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
        @set_time_limit(400);
        if (!$due && !backup_poll($data)) return;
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
    // Ainult töö NAS (ühine võti) saab öelda, et see server on peaserver.
    if (in_array($in['kind'] ?? '', ['state', 'extra'], true)) $config['full'] = !empty($in['full']);
    $full = !empty($config['full']);
    if (isset($in['ack'])) mirror_ack($dir, (int)$in['ack']);
    if (($in['kind'] ?? '') === 'release') {
        $extra = mirror_release($data, $in);
    } elseif (($in['kind'] ?? '') === 'release_drop') {
        if ((float)($in['released'] ?? 0) > release_choice($data)['time']) release_remove($data, (float)$in['released']);
    } elseif (($in['kind'] ?? '') === 'poll') {
        $extra = ['waiting' => sync_waiting($dir)];
    } elseif (($in['kind'] ?? '') === 'release_read') {
        $info = release_info($data);
        if (!$full || $info === null || $info['sha'] !== (string)($in['sha'] ?? '')) fail(404, 'Seda programmi peaserveris enam ei ole.');
        $handle = fopen(release_path($data) . '/' . RELEASE_EXE, 'rb');
        fseek($handle, max(0, (int)($in['offset'] ?? 0)));
        $extra = ['size' => (int)$info['size'], 'bytes' => base64_encode((string)fread($handle, BACKUP_CHUNK))];
        fclose($handle);
    } elseif (($in['kind'] ?? '') === 'extra') {
        if (!$full) fail(400, 'Vigased andmed.');
        $extra = mirror_extra($data, $in);
        $config['work_url'] = is_string($in['work_url'] ?? null) ? $in['work_url'] : '';
    } elseif (($in['kind'] ?? '') === 'errors') {
        $gone = mirror_wanted($dir, 'errors_delete', 'ids');
        foreach (is_array($in['errors'] ?? null) ? $in['errors'] : [] as $id => $record)
            if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/D', (string)$id) === 1 && is_array($record) && !isset($gone[$id])) write_json(error_folder($data) . '/' . $id . '.json', $record);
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
        foreach (array_key_exists('smtp', $settings) ? ['allow_remote', 'public_url'] : ['smtp', 'allow_remote', 'public_url'] as $own) if (array_key_exists($own, $old)) $settings[$own] = $old[$own];
        // Siin muudetud, aga töö NAS-is veel muutmata konto aadress: seis tõlgitakse uuele aadressile.
        if (!$full && ($left = count(mirror_pending($dir))) > 0) {
            // Peaserveri õigused võeti ära ajal, kui siin olid muudatused ootel: töö NAS neid enam ei täida.
            mirror_ack($dir, PHP_INT_MAX);
            audit($dir, null, 'Peaserveri õigused on ära võetud: ' . $left . ' ootel toimingut jäi tegemata');
        }
        $base = read_json($dir . '/varu-base.json', []);
        foreach (mirror_pending($dir) as $item) {
            if (($item['op'] ?? '') !== 'rename') continue;
            $index = find_user($users, (string)$item['from']);
            if ($index !== null && !login_taken($users, (string)$item['to'])) $users[$index]['email'] = (string)$item['to'];
            $base = base_rename($base, $item);
        }
        $gate = session_lock($dir);
        foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
            // Varu-NAS-i enda halduse seanss (brauser) jääb alles, muidu loetakse kehtivaks ainult põhi-NAS-i seansid.
            if (!isset($in['sessions'][basename($file, '.json')]) && empty(read_json($file, [])['mirror_own'])) @unlink($file);
        }
        foreach ($in['sessions'] as $id => $session) if (preg_match('/^[a-f0-9]{64}$/D', (string)$id) && is_array($session)) write_json($dir . '/sessions/' . $id . '.json', $session);
        fclose($gate);
        // Siin lõpetatud seadmekohad, mida töö NAS veel ei tea.
        foreach (mirror_pending($dir) as $item) if (($item['op'] ?? '') === 'revoke') revoke_sessions($dir, (string)$item['email'], (string)$item['device']);
        // 1.35.0: siin tehtud muudatused jäävad alles ja lähevad vastusega töö NAS-i.
        $main = sync_state($users, $settings, $full);
        if (isset($base['users'], $base['groups'])) {
            $deep = sync_base_full($base, $full);
            $changes = sync_keep(sync_diff($base, sync_state(load_users($dir), $old, $deep)), $base, sync_state($users, $settings, $deep), $deep);
            if ($changes['users'] !== [] || $changes['groups'] !== [] || ($changes['settings'] ?? []) !== []) {
                [$users, $settings['groups']] = sync_apply($users, $main['groups'], $changes, $deep);
                foreach ($changes['settings'] ?? [] as $field => $value) $settings[$field] = $value;
                $extra['changes'] = $changes;
            }
        }
        used_invites($dir, load_users($dir), $users);
        save_users($dir, $users);
        write_json($dir . '/settings.json', $settings);
        // Võrdluse alus = põhi-NAS-i seis ILMA siinsete muudatusteta: kui vastus põhi-NAS-i ei jõua, saadetakse need järgmisel korral uuesti.
        write_json($dir . '/varu-base.json', $main);
        $own = own_certificate();
        $config['own_cert'] = $own;
        if ($own !== '') $extra += ['cert' => $own, 'proof' => backup_proof((string)$config['key'], (string)($in['nonce'] ?? ''), $own)];
        $extra['level'] = SYNC_LEVEL;
    } else fail(400, 'Tundmatu teade.');
    $config['last'] = $in['time'];
    $config['last_ok'] = time();
    $config['work_ip'] = caller_ip();
    write_json($dir . '/varu.json', $config);
    $info = release_info($data);
    // Kodust serverit keegi teine peaaegu ei küsi: siia kausta pandud uus programm võetakse kasutusele töö NAS-i päringu peale.
    if (in_array($in['kind'] ?? '', ['state', 'poll'], true) && release_auto($data) && release_scan($data)['found'] !== null) release_auto_later($data);
    reply(200, ['ok' => true, 'need' => $need, 'release' => (string)($info['sha'] ?? ''), 'release_version' => (string)($info['version'] ?? ''), 'release_time' => release_choice($data)['time'], 'release_busy' => release_busy($data)] + $extra);
}

/** Peaserver: töö NAS-i taotlused, arvutid, ettepanekud, vead ja turvalogi. Siin juba kustutatu jääb välja, kuni töö NAS selle täidab. */
function mirror_extra(string $data, array $in): array
{
    $dir = auth_dir($data);
    $list = fn(string $key): array => is_array($in[$key] ?? null) ? $in[$key] : [];
    $done = mirror_wanted($dir, 'request_done', 'id');
    save_requests($dir, array_values(array_filter($list('requests'), fn($r) => is_array($r) && !isset($done[(string)($r['id'] ?? '')]))));
    $folder = rtrim($data, '/') . '/clients';
    ensure_dir($folder);
    $gone = mirror_wanted($dir, 'client_delete', 'id');
    $clients = array_filter($list('clients'), fn($record, $id) => is_array($record) && preg_match('/^[a-f0-9]{40}$/D', (string)$id) === 1 && !isset($gone[$id]), ARRAY_FILTER_USE_BOTH);
    foreach (glob($folder . '/*.json') ?: [] as $file) if (!isset($clients[basename($file, '.json')])) @unlink($file);
    foreach ($clients as $id => $record) write_json($folder . '/' . $id . '.json', $record);
    $gone = mirror_wanted($dir, 'suggestion_delete', 'ids');
    $rows = array_values(array_filter($list('suggestions'), fn($m) => is_array($m) && !isset($gone[(string)($m['id'] ?? '')])));
    foreach (mirror_pending($dir) as $item) if (($item['op'] ?? '') === 'suggestion_done')
        foreach ($rows as $i => $row) if (($row['id'] ?? '') === $item['id']) $rows[$i] = ['done' => (bool)$item['done'], 'done_note' => (string)$item['note']] + $row;
    write_json(rtrim($data, '/') . '/suggestions.json', $rows);
    write_json($dir . '/audit-too.json', $list('audit'));
    $errors = error_folder($data);
    $gone = mirror_wanted($dir, 'errors_delete', 'ids');
    $wanted = [];
    foreach ($list('errors') as $id) if (is_string($id) && preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/D', $id) === 1 && !isset($gone[$id])) $wanted[$id] = true;
    foreach (error_names($errors) as $name) {
        $id = basename($name, '.json');
        // Peaserveri enda vead (nt kiri ei läinud) jäävad alles.
        if (isset($wanted[$id])) unset($wanted[$id]); elseif (empty(read_error($errors . '/' . $name)['mirror_own'])) @unlink($errors . '/' . $name);
    }
    return ['queue' => mirror_pending($dir), 'need_errors' => array_reverse(array_keys($wanted))];
}

function backup_public(array $config): array
{
    return ['ok' => true, 'role' => (string)($config['role'] ?? ''), 'url' => (string)($config['url'] ?? ''), 'last_ok' => (int)($config['last_ok'] ?? 0),
        'last_error' => (string)($config['last_error'] ?? ''), 'skipped' => (int)($config['skipped'] ?? 0), 'release_note' => (string)($config['release_note'] ?? ''), 'cert' => (string)($config['cert'] ?? ''), 'got' => (int)($config['got'] ?? 0), 'got_time' => (int)($config['got_time'] ?? 0), 'work_ip' => (string)($config['work_ip'] ?? ''),
        'home_main' => ($config['role'] ?? '') === 'mirror' ? !empty($config['full']) : home_main_on($config)];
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
    if ($action === 'backup_home_main') {
        // 1.39.0: ainult töö NAS-is; peaserver ise endale õigusi ei anna.
        require_post_header();
        $owner = require_owner($dir, 'peaserveri õigused');
        $config = backup_config($dir);
        if (($config['role'] ?? '') !== 'main') fail(400, 'Peaserveri õigused antakse töö NAS-is.');
        $on = (json_body()['on'] ?? false) === true;
        if (!$on && home_main_on($config)) {
            // Peaserveris juba tehtud, aga siia veel jõudmata muudatused enne ära.
            backup_push($data);
            $config = backup_config($dir);
        }
        $config['home_main'] = $on;
        write_json($dir . '/varu.json', $config);
        audit($dir, $owner, 'Kodune server ' . ($config['home_main'] ? 'on peaserver (täisõigused)' : 'ei ole enam peaserver'));
        $error = backup_push($data);
        reply(200, backup_public(backup_config($dir)));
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
            // Omaniku varasem otsus peaserveri õiguste kohta jääb kehtima ka uue võtmega.
            $config = ['role' => 'main', 'url' => backup_url((string)($in['url'] ?? '')), 'key' => $key] + array_intersect_key(backup_config($dir), ['home_main' => 1]);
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
    if (!is_mirror($dir)) return;
    if (in_array($action, MIRROR_EDIT, true)) { check_mirror_edit($action, $dir); return; }
    if (in_array($action, ['ping', 'auth_state', 'login', 'logout', 'settings', 'users', 'requests', 'release_folder', 'audit', 'list', 'get', 'release_get', 'calc_get', 'installer'], true)) return;
    if (!is_home_main($dir)) fail(503, 'See on varuserver: siin saab muuta kasutajaid ja rühmi. Muu tehakse töö NAS-is.');
    if (!is_file($dir . '/varu-base.json')) fail(503, 'Peaserver ei ole veel töö NAS-ilt andmeid saanud: vajuta seal „Saada kohe“.');
    if (!in_array($action, HOME_MAIN_ACTIONS, true)) fail(503, 'Seda tehakse töö NAS-is: andmebaasi failid ja vestlused on seal.');
}
