<?php
// Lehemeister NAS: kasutajad ja sisselogimine (api.php kaasab selle faili; otse avades ei tee midagi).
//
// Andmed paketi andmekaustas (väljaspool veebikausta, säilib uuendamisel): <data>/auth/
//   users.json     kasutajad: võti (adminil e-post, tavakasutajal nimi), nimi, roll (admin|user), parooli räsi (password_hash;
//                  tavakasutajal tühi = logib kohtvõrgust sisse ainult nimega, kasutaja otsus 15.12.2026), aktiivne
//   invites.json   kutsed ja parooli taastamise lingid (ainult tunnuse räsi, kehtib 7 päeva, ühekordne)
//   settings.json  SMTP (kirjade saatmine), ligipääs väljastpoolt kohtvõrku, avalik aadress
//   sessions/      seansid (küpsise tunnuse räsi -> e-post, aegub 14 päeva kasutamata)
//   attempts/      valede paroolide loendur (lukk 15 minutiks pärast 8 viga)
//   audit.log      turvalogi (1.29.0; loeb ainult omanik), omaniku-kinnitus.json = omaniku võtme väljakutse (ainult räsi)
//
// Esimene admin luuakse brauseris ("setup"), ainult kohtvõrgust ja ainult siis, kui ühtegi kasutajat veel ei ole. Alates 1.29.0
// saab esimene administraator olla ainult omanik (OWNER_EMAIL; kui paketis on omaniku võti, siis võtme allkirjaga) – vt "omanik".
// Kõik POST-päringud peavad kandma päist X-Lehemeister: 1 (teiselt saidilt saadetud vorm seda ei saa) ja küpsis on SameSite=Strict.

declare(strict_types=1);

if (!defined('LEHEMEISTER_API')) {
    http_response_code(404);
    exit;
}

const SESSION_COOKIE = 'lehemeister_session';
const DEVICE_COOKIE = 'lehemeister_device';
const SESSION_DAYS = 14;
const LICENSE_NOTICE_DAYS = 15;
const INVITE_DAYS = 7;
// Windowsi programmi litsents (kasutaja soov 16.12.2026): kui NAS ei ole kasutajat nii kaua kinnitanud, programm sulgub ja küsib sisselogimist.
const LICENSE_DAYS = 30;
const MIN_PASSWORD = 8;
const MAX_FAILURES = 8;
const LOCK_MINUTES = 15;

function auth_dir(string $data): string
{
    $dir = rtrim($data, '/') . '/auth';
    ensure_dir($dir);
    return $dir;
}

function read_json(string $file, array $default): array
{
    if (!is_file($file)) return $default;
    $text = file_get_contents($file);
    $value = $text === false ? null : json_decode($text, true);
    return is_array($value) ? $value : $default;
}

function write_json(string $file, array $value): void
{
    // 1.16.0: kui andmeid ei saa JSON-iks teha (poolik täht), ei tohi faili tühjaks kirjutada.
    $json = json_encode($value, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRETTY_PRINT);
    if ($json === false) fail(500, 'Andmeid ei saanud salvestada: vigane tekst (' . json_last_error_msg() . ').');
    $temp = $file . '.' . bin2hex(random_bytes(4)) . '.tmp';
    if (file_put_contents($temp, $json, LOCK_EX) === false) fail(500, 'Andmeid ei saanud salvestada.');
    @chmod($temp, 0660);
    if (!rename($temp, $file)) { @unlink($temp); fail(500, 'Andmeid ei saanud salvestada.'); }
}

/** Kasutajate ja kutsete muutmine ühe lukuga (kaks admini korraga ei kirjuta teineteise üle). */
function auth_lock(string $dir)
{
    $lock = fopen($dir . '/.lock', 'c');
    if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Kasutajate faili ei saanud lukustada.');
    return $lock;
}

function json_body(): array
{
    $text = file_get_contents('php://input');
    if ($text === false || $text === '') return [];
    if (strlen($text) > 64 * 1024) fail(413, 'Päring on liiga suur.');
    $value = json_decode($text, true);
    if (!is_array($value)) fail(400, 'Vigane päring.');
    return $value;
}

function clean_email($value): string
{
    $email = strtolower(trim((string)$value));
    if ($email === '' || strlen($email) > 200 || filter_var($email, FILTER_VALIDATE_EMAIL) === false || preg_match('/[\r\n<>"]/', $email)) fail(400, 'Vigane e-posti aadress.');
    return $email;
}

/** Kasutaja võti: administraatoril e-post, tavakasutajal (ilma paroolita, kasutaja otsus 15.12.2026) nimi. */
function clean_key($value): string
{
    $key = clean_name($value);
    if ($key === '' || strlen($key) > 200 || preg_match('/[<>"]/', $key)) fail(400, 'Vigane kasutaja.');
    return $key;
}

/** Võrdlus suur- ja väiketähti eristamata (ka õ ä ö ü š ž; mbstring ei pruugi olla). */
function fold(string $text): string
{
    return strtr(strtolower(trim($text)), ['Õ' => 'õ', 'Ä' => 'ä', 'Ö' => 'ö', 'Ü' => 'ü', 'Š' => 'š', 'Ž' => 'ž']);
}

/** Märkide arv UTF-8-s (mbstring ei pruugi NAS-i PHP profiilis olla). */
function char_count(string $text): int
{
    return (int)preg_match_all('/./su', $text);
}

function clean_name($value): string
{
    $name = trim(preg_replace('/[\x00-\x1F\x7F]/u', '', (string)$value) ?? '');
    if (char_count($name) > 100 && preg_match('/^.{100}/su', $name, $m)) $name = $m[0];
    return $name;
}

function check_password($value): string
{
    $password = (string)$value;
    if (char_count($password) < MIN_PASSWORD) fail(400, 'Parool peab olema vähemalt ' . MIN_PASSWORD . ' märki.');
    if (strlen($password) > 200) fail(400, 'Parool on liiga pikk.');
    return $password;
}

function require_post_header(): void
{
    if (($_SERVER['REQUEST_METHOD'] ?? 'GET') !== 'POST') fail(405, 'Kasuta POST-i.');
    if (($_SERVER['HTTP_X_LEHEMEISTER'] ?? '') !== '1') fail(403, 'Päring ei tulnud Lehemeistri lehelt.');
}

function is_https(): bool
{
    return (!empty($_SERVER['HTTPS']) && $_SERVER['HTTPS'] !== 'off') || strtolower((string)($_SERVER['HTTP_X_FORWARDED_PROTO'] ?? '')) === 'https';
}

/**
 * Lehe aadress (kutse ja parooli lingi jaoks): seadetes antud avalik aadress. Kui see on tühi, siis päringu Host-päise järgi, aga ainult
 * kohtvõrgust tulnud päringu korral ja ainult korrektse hostinimega (1.13.32: Host-päise saab väline päring ise valida ja nii saaks
 * parooli lingi suunata võõrasse serverisse). Tühi vastus = aadressi ei tea, linki ei saadeta.
 */
function base_url(array $settings): string
{
    $public = trim((string)($settings['public_url'] ?? ''));
    if ($public !== '') return rtrim($public, '/') . '/';
    $host = (string)($_SERVER['HTTP_HOST'] ?? '');
    if (!is_local_client((string)($_SERVER['REMOTE_ADDR'] ?? ''))) return '';
    if (preg_match('/^(?:[A-Za-z0-9](?:[A-Za-z0-9.\-]{0,251}[A-Za-z0-9])?|\[[0-9A-Fa-f:.]{2,45}\])(?::\d{1,5})?$/', $host) !== 1) return '';
    $path = rtrim(str_replace('\\', '/', dirname((string)($_SERVER['SCRIPT_NAME'] ?? '/'))), '/') . '/';
    return (is_https() ? 'https' : 'http') . '://' . $host . $path;
}

const NO_BASE_URL = 'Linki ei saa koostada: NAS-i avalik aadress on seadistamata ja päring ei tulnud kohtvõrgust. Administraator: sisesta Haldus → Kasutajad → Seaded → „Avalik aadress“ või tee seda toimingut ettevõtte võrgust.';

/** Aadress kirja teksti jaoks (kui aadressi ei tea, siis selgitus lingi asemel). */
function base_url_text(array $settings): string
{
    $url = base_url($settings);
    return $url !== '' ? $url : '(NAS-i aadress on seadistamata: Haldus → Kasutajad → Seaded → Avalik aadress)';
}

function cookie_path(): string
{
    return rtrim(str_replace('\\', '/', dirname((string)($_SERVER['SCRIPT_NAME'] ?? '/'))), '/') . '/';
}

function set_session_cookie(string $value, int $expires): void
{
    setcookie(SESSION_COOKIE, $value, ['expires' => $expires, 'path' => cookie_path(), 'secure' => is_https(), 'httponly' => true, 'samesite' => 'Strict']);
}

/** 1.13.93: konto all olevad operaatorid (nt painutaja → Tõnu, Sass): kuni 50 nime, korduseta. */
function operator_list($value): array
{
    $names = [];
    $seen = [];
    foreach (is_array($value) ? $value : [] as $item) {
        if (!is_string($item)) continue;
        $name = trim((string)preg_replace('/\s+/u', ' ', $item));
        if ($name === '' || char_count($name) > 60 || preg_match('/[<>"·,]/u', $name)) continue;
        if (in_array(fold($name), $seen, true)) continue;
        $seen[] = fold($name);
        $names[] = $name;
        if (count($names) >= 50) break;
    }
    return $names;
}

function public_user(array $user): array
{
    return ['email' => $user['email'], 'name' => $user['name'] ?? '', 'role' => $user['role'] ?? 'user', 'active' => (bool)($user['active'] ?? true),
        'created' => $user['created'] ?? 0, 'last_login' => $user['last_login'] ?? 0, 'password' => (string)($user['hash'] ?? '') !== '',
        'seat_limit' => seat_limit($user), 'hidden' => own_hidden($user), 'contact' => (string)($user['contact'] ?? ''),
        'team' => clean_team($user['team'] ?? ''), 'operators' => operator_list($user['operators'] ?? []), 'chat_only' => chat_only($user),
        'owner' => is_owner($user)];
}

/**
 * 1.19.0 (kasutaja 23.12.2026: "programmi saab panna kuvama ka ainult vestluseid … haldus menüüs linnuke"): kasutaja, kellele
 * näidatakse ainult vestlusi (Haldus → Kasutajad → „Näita ainult vestlusi“, toiming user_chat_only). Administraatorile ei kehti:
 * tal peab jääma Haldus.
 */
function chat_only(?array $user): bool
{
    return $user !== null && !empty($user['chat_only']) && ($user['role'] ?? 'user') !== 'admin';
}

/**
 * Kasutajad. 1.13.32: kui users.json ON olemas, aga ei ole loetav JSON (katkine ketas, pooleli jäänud kirjutamine), siis vastatakse veaga.
 * Enne loeti see tühjaks: siis oli „esimese administraatori loomine“ (setup) kõigile kohtvõrgus lubatud ja fail kirjutati üle.
 */
function load_users(string $dir): array
{
    $file = $dir . '/users.json';
    clearstatcache(true, $file);
    if (!file_exists($file)) return [];
    $text = is_file($file) ? @file_get_contents($file) : false;
    $value = $text === false ? null : json_decode($text, true);
    if (!is_array($value) || !is_array($value['users'] ?? null)) {
        fail(500, 'NAS-i kasutajate fail (users.json) on vigane või loetamatu. Sisselogimine ja muudatused on peatatud, et faili üle ei kirjutataks. '
            . 'NAS-i administraator: taasta fail koopiast users.json.bak (Lehemeistri paketi andmekaust, alamkaust auth).');
    }
    return $value['users'];
}

function save_users(string $dir, array $users): void
{
    // 1.13.32: eelmine sisu jääb faili users.json.bak (üks põlvkond).
    $file = $dir . '/users.json';
    if (is_file($file) && @copy($file, $file . '.bak')) @chmod($file . '.bak', 0660);
    write_json($file, ['users' => array_values($users)]);
}

function find_user(array $users, string $email): ?int
{
    $key = fold($email);
    foreach ($users as $i => $user) if (fold((string)($user['email'] ?? '')) === $key) return $i;
    return null;
}

/** Sisselogimisel: võti (e-post või nimi) või ühene nimi. */
function find_login(array $users, string $login): ?int
{
    $index = find_user($users, $login);
    if ($index !== null) return $index;
    $key = fold($login);
    $found = array_keys(array_filter($users, fn($u) => fold((string)($u['name'] ?? '')) === $key));
    return count($found) === 1 ? $found[0] : null;
}

/** Nimi või e-post on juba kellegi võti või nimi. */
function login_taken(array $users, string $login): bool
{
    $key = fold($login);
    foreach ($users as $user) if (fold((string)($user['email'] ?? '')) === $key || fold((string)($user['name'] ?? '')) === $key) return true;
    return false;
}

/**
 * 1.13.65: kasutaja nime või e-posti muutmisel jagatud painutuste sõnumites (shares/<id>/message.json) saatja/saaja
 * aadress ja nimi ning 'peidetud'/'arhiveeritud' loendid uuele aadressile, et postkast jääks samaks.
 */
function move_user_shares(string $folder, string $oldEmail, string $newEmail, string $newName): void
{
    if (fold($oldEmail) !== fold($newEmail)) {
        update_topic_membership(dirname($folder), $oldEmail, $newEmail);
        move_chat_prefs($folder, $oldEmail, $newEmail);
    }
    $old = fold($oldEmail);
    if ($old === '' || !is_dir($folder)) return;
    // Üleslaadimise omanik (owner.txt: kes võib sõnumi faile lisada).
    foreach (glob($folder . '/*/owner.txt') ?: [] as $file) {
        if (fold((string)@file_get_contents($file)) === $old) @file_put_contents($file, $newEmail, LOCK_EX);
    }
    foreach (glob($folder . '/*/message.json') ?: [] as $file) {
        $message = read_json($file, []);
        if ($message === []) continue;
        $changed = false;
        foreach (['from', 'to'] as $side) {
            if (fold((string)($message[$side]['email'] ?? '')) !== $old) continue;
            $message[$side]['email'] = $newEmail;
            $operator = (string)($message[$side]['operator'] ?? '');
            if ($newName !== '') $message[$side]['name'] = $newName . ($operator === '' ? '' : ' · ' . $operator);
            $changed = true;
        }
        foreach (['hidden', 'archived_by', 'group_members'] as $list) {
            if (!is_array($message[$list] ?? null)) continue;
            foreach ($message[$list] as $n => $value) {
                if (fold((string)$value) === $old) { $message[$list][$n] = $list === 'group_members' ? fold($newEmail) : $newEmail; $changed = true; }
            }
        }
        // 1.16.0: reaktsioonid on aadressi järgi.
        if ($old !== fold($newEmail) && is_array($message['reactions'] ?? null) && isset($message['reactions'][$old])) {
            $message['reactions'][fold($newEmail)] = $message['reactions'][$old];
            unset($message['reactions'][$old]);
            $changed = true;
        }
        if ($changed) write_json($file, $message);
        if ((($message['topic'] ?? '') !== '' || !empty($message['group_members'])) && $old !== fold($newEmail)) {
            $read = dirname($file) . '/read-' . hash('sha256', $old);
            if (is_file($read)) @rename($read, dirname($file) . '/read-' . hash('sha256', fold($newEmail)));
        }
    }
}

/** 1.16.0: aadressi muutmisel kasutaja vestluste eelistused ja teiste eelistustes tema vestluse võtmed. */
function move_chat_prefs(string $folder, string $oldEmail, string $newEmail): void
{
    $old = fold($oldEmail);
    $new = fold($newEmail);
    if ($old === '' || $new === '' || $old === $new || !is_dir($folder . '/prefs')) return;
    $from = $folder . '/prefs/' . hash('sha256', $old) . '.json';
    if (is_file($from)) @rename($from, $folder . '/prefs/' . hash('sha256', $new) . '.json');
    foreach (glob($folder . '/prefs/*.json') ?: [] as $file) {
        $prefs = read_json($file, []);
        if (!is_array($prefs['conversations'] ?? null)) continue;
        $renamed = [];
        foreach ($prefs['conversations'] as $key => $value) {
            $key = (string)$key;
            if ($key === 'u:' . $old) $key = 'u:' . $new;
            elseif (str_starts_with($key, 'g:')) {
                $members = array_map(fn($m) => $m === $old ? $new : $m, explode(',', substr($key, 2)));
                sort($members, SORT_STRING);
                $key = 'g:' . implode(',', $members);
            }
            $renamed[$key] = $value;
        }
        if ($renamed !== $prefs['conversations']) {
            $prefs['conversations'] = $renamed;
            write_json($file, $prefs);
        }
    }
}

function remove_group_membership(string $folder, string $email): void
{
    $member = fold($email);
    foreach (glob($folder . '/*/message.json') ?: [] as $file) {
        $message = read_json($file, []);
        if (!in_array($member, $message['group_members'] ?? [], true)) continue;
        $message['group_members'] = array_values(array_filter($message['group_members'], fn($id) => $id !== $member));
        if ($message['group_members'] === []) $message['group_members'] = ['']; // rühma dokument ei muutu otsesõnumiks
        write_json($file, $message);
    }
}

function update_topic_membership(string $data, string $oldEmail, string $newEmail = ''): void
{
    $file = $data . '/share-topics.json';
    if (!is_file($file)) return;
    $lock = fopen($file . '.lock', 'c');
    if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Teemade liikmeid ei saanud lukustada.');
    try {
        $topics = read_json($file, []);
        $old = fold($oldEmail);
        $new = fold($newEmail);
        foreach ($topics as &$topic) {
            if (!in_array($old, $topic['members'] ?? [], true)) continue;
            $topic['members'] = array_values(array_filter($topic['members'], fn($email) => $email !== $old));
            if ($new !== '' && !in_array($new, $topic['members'], true)) $topic['members'][] = $new;
        }
        unset($topic);
        write_json($file, $topics);
    } finally {
        fclose($lock);
    }
}

function admin_count(array $users): int
{
    return count(array_filter($users, fn($u) => ($u['role'] ?? '') === 'admin' && ($u['active'] ?? true)));
}

// ---------------------------------------------------------------- omanik (1.29.0)
// Kasutaja 24.12.2026: "litsentsi saan ainult mina taastada (jyri.vahter@hotmail.com), mitte keegi teine – sisse ehitatud peab
// olema … halduse osa peab olema väga turvaline". Omanik on konto, mille võti on OWNER_EMAIL. Reeglid:
//   - omaniku kontot ei saa keegi teine muuta, välja lülitada, kustutada ega sellele parooli linki teha; aadress ja roll on kindlad;
//   - ainult omanik lisab ja eemaldab administraatoreid, teeb administraatorile parooli lingi, laeb kontod alla ja taastab need,
//     muudab kirjade, ligipääsu ja uuenduste seadeid ning paneb NAS-i Windowsi programmi;
//   - DSM-i taastelink (ui/taasta.cgi) ja taasteaadressid on ära võetud. Omanik taastab oma ligipääsu kas lingiga, mis läheb
//     ainult aadressile OWNER_EMAIL („Unustasid parooli?“), või omaniku võtmega: wwwroot/omanik.pub on võtme avalik pool
//     (teeb Windowsi programm: Lehemeister.exe --omanik), salajane pool on ainult omaniku käes. NAS annab väljakutse
//     (owner_challenge), omanik allkirjastab selle oma võtmega ja saadab tagasi (owner_recover, esimesel käivitusel setup).
//   - auth/audit.log: turvalogi (kes, mida, kust); loeb ainult omanik (toiming audit), kustutamise toimingut ei ole.
// Piir: kes saab NAS-is faile muuta (root), saab muuta ka seda faili. Selle vastu on allkirjastatud litsents (Windowsi programm).
const OWNER_EMAIL = 'jyri.vahter@hotmail.com';
const OWNER_CHALLENGE_MINUTES = 15;
const OWNER_SIGN_PREFIX = "Lehemeister omaniku kinnitus v1\n";
const AUDIT_MAX_BYTES = 2 * 1024 * 1024;

function is_owner_email(string $email): bool
{
    return fold($email) === OWNER_EMAIL;
}

/** Omanik = administraatori konto, mille võti on OWNER_EMAIL. */
function is_owner(?array $user): bool
{
    return $user !== null && is_owner_email((string)($user['email'] ?? '')) && ($user['role'] ?? 'user') === 'admin';
}

function owner_exists(array $users): bool
{
    return find_user($users, OWNER_EMAIL) !== null;
}

/** Omaniku võtme avalik pool (PEM) või tühi, kui paketti ei ole võtit sisse ehitatud. */
function owner_public_key(): string
{
    $file = __DIR__ . '/omanik.pub';
    $text = is_file($file) ? trim((string)@file_get_contents($file)) : '';
    return strpos($text, '-----BEGIN PUBLIC KEY-----') === 0 && function_exists('openssl_verify') ? $text : '';
}

/** Kas $actor tohib muuta kontot $target: omaniku kontot ainult omanik, teist administraatorit ainult omanik. */
function may_manage(array $actor, array $target): bool
{
    if (is_owner($actor)) return true;
    if (is_owner($target)) return false;
    if (($target['role'] ?? 'user') === 'admin') return fold((string)($actor['email'] ?? '')) === fold((string)($target['email'] ?? ''));
    return true;
}

function require_manage(string $dir, array $actor, array $target, string $what): void
{
    if (may_manage($actor, $target)) return;
    audit($dir, $actor, 'Keelatud: ' . $what . ' – ' . (string)($target['email'] ?? ''));
    fail(403, is_owner($target) ? 'Omaniku kontot saab muuta ainult omanik ise.' : 'Teise administraatori kontot saab muuta ainult omanik.');
}

/** Turvalogi rida. $actor = sisseloginud kasutaja (või null: sisselogimata päring). Ei katkesta toimingut, kui kirjutada ei saa. */
function audit(string $dir, ?array $actor, string $text): void
{
    $file = $dir . '/audit.log';
    if (is_file($file) && filesize($file) > AUDIT_MAX_BYTES) @rename($file, $dir . '/audit.1.log');
    $name = $actor === null ? '' : (string)(($actor['name'] ?? '') !== '' ? $actor['name'] : ($actor['email'] ?? ''));
    $line = json_encode(['t' => time(), 'who' => $actor === null ? '' : (string)($actor['email'] ?? ''), 'name' => $name,
        'text' => cut_audit($text), 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? '')], JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_INVALID_UTF8_SUBSTITUTE);
    if ($line === false) return;
    if (@file_put_contents($file, $line . "\n", FILE_APPEND | LOCK_EX) !== false) @chmod($file, 0660);
}

function cut_audit(string $text): string
{
    $text = trim((string)preg_replace('/[\x00-\x1F\x7F]+/', ' ', $text));
    return preg_match('/^.{0,400}/su', $text, $m) === 1 ? $m[0] : substr($text, 0, 400);
}

/** Turvalogi read, uuemad eespool (praegune fail ja üks eelmine). */
function audit_rows(string $dir, int $limit): array
{
    $rows = [];
    foreach ([$dir . '/audit.log', $dir . '/audit.1.log'] as $file) {
        if (!is_file($file)) continue;
        $lines = file($file, FILE_IGNORE_NEW_LINES | FILE_SKIP_EMPTY_LINES) ?: [];
        for ($i = count($lines) - 1; $i >= 0 && count($rows) < $limit; $i--) {
            $row = json_decode($lines[$i], true);
            if (is_array($row) && isset($row['t'], $row['text'])) {
                $rows[] = ['t' => (int)$row['t'], 'who' => (string)($row['who'] ?? ''), 'name' => (string)($row['name'] ?? ''),
                    'text' => (string)$row['text'], 'ip' => (string)($row['ip'] ?? '')];
            }
        }
    }
    return $rows;
}

function require_owner(string $dir, string $what): array
{
    $user = require_admin($dir);
    if (!is_owner($user)) {
        audit($dir, $user, 'Keelatud: ' . $what);
        fail(403, 'Seda saab teha ainult omanik.');
    }
    return $user;
}

/** Uus väljakutse omaniku võtmele: 40 kuueteistkümnendmärki, ühekordne. NAS hoiab ainult räsi. */
function owner_challenge_new(string $dir, string $purpose): string
{
    $challenge = bin2hex(random_bytes(20));
    write_json($dir . '/omaniku-kinnitus.json', ['hash' => hash('sha256', $challenge), 'expires' => time() + OWNER_CHALLENGE_MINUTES * 60,
        'purpose' => $purpose, 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? '')]);
    return $challenge;
}

/**
 * Omaniku tõend: väljakutse (owner_challenge) ja sellele omaniku võtmega antud allkiri (ECDSA P-256 + SHA-256, DER, base64).
 * Allkirjastatud tekst on OWNER_SIGN_PREFIX . väljakutse. Väljakutse kehtib ühe korra; vale allkiri loetakse valeks katseks.
 */
function require_owner_proof(string $dir, array $body, string $purpose): void
{
    $key = owner_public_key();
    if ($key === '') fail(409, 'Omaniku võti ei ole sellesse paketti sisse ehitatud.');
    $keys = ['o:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
    if (locked_out($dir, $keys)) fail(429, 'Liiga palju katseid. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
    $challenge = strtolower(preg_replace('/[^A-Fa-f0-9]/', '', (string)($body['challenge'] ?? '')) ?? '');
    $signature = base64_decode(preg_replace('/\s+/', '', (string)($body['signature'] ?? '')) ?? '', true);
    $file = $dir . '/omaniku-kinnitus.json';
    $stored = read_json($file, []);
    $valid = strlen($challenge) === 40 && ($stored['purpose'] ?? '') === $purpose && (int)($stored['expires'] ?? 0) > time()
        && hash_equals((string)($stored['hash'] ?? ''), hash('sha256', $challenge));
    if (!$valid) {
        record_failure($dir, $keys);
        fail(403, 'Väljakutse on aegunud või vale. Küsi uus ja allkirjasta see.');
    }
    @unlink($file);
    if ($signature === false || $signature === '' || openssl_verify(OWNER_SIGN_PREFIX . $challenge, $signature, $key, OPENSSL_ALGO_SHA256) !== 1) {
        record_failure($dir, $keys);
        audit($dir, null, 'Omaniku võtme allkiri ei sobinud (' . $purpose . ')');
        fail(403, 'Allkiri ei sobi omaniku võtmega. Küsi uus väljakutse ja allkirjasta see õige võtmefailiga.');
    }
    clear_failures($dir, $keys);
}

/**
 * 1.29.0, tehakse üks kord (settings.json → owner_split): DSM-i taastelink ja taasteaadressid kaovad; pooleli lingid, mis
 * annaksid administraatori konto ja mida ei teinud omanik ega konto ise („Unustasid parooli?“), kustutatakse.
 */
function migrate_owner(string $dir, array $settings): array
{
    if (!empty($settings['owner_split'])) return $settings;
    $lock = auth_lock($dir);
    $settings = load_settings($dir);
    if (empty($settings['owner_split'])) {
        @unlink($dir . '/dsm-taaste.json');
        $users = is_file($dir . '/users.json') ? load_users($dir) : [];
        $invites = load_invites($dir);
        $kept = array_values(array_filter($invites, fn($invite) => owner_invite_valid($users, $invite)));
        if (count($kept) !== count($invites)) save_invites($dir, $kept);
        unset($settings['recovery']);
        $settings['owner_split'] = true;
        write_json($dir . '/settings.json', $settings);
        audit($dir, null, 'Versioon 1.29.0: omanik on ' . OWNER_EMAIL . '; DSM-i taastelink ja taasteaadressid on eemaldatud');
    }
    fclose($lock);
    return $settings;
}

/** Kas link tohib anda (või taastada) administraatori konto: ainult omaniku tehtud või konto enda e-postile saadetud. */
function owner_invite_valid(array $users, array $invite): bool
{
    $index = find_user($users, (string)($invite['email'] ?? ''));
    $admin = $index !== null ? ($users[$index]['role'] ?? 'user') === 'admin' : ($invite['role'] ?? 'user') === 'admin';
    if (!$admin && !is_owner_email((string)($invite['email'] ?? ''))) return true;
    return in_array(fold((string)($invite['by'] ?? '')), [OWNER_EMAIL, 'parooli taastamine', 'omaniku taastamine'], true);
}

// ---------------------------------------------------------------- konto taotlused (kasutaja soov 15.12.2026)
// Tavakasutaja sisestab ise nime ja e-posti (veebis või Windowsi programmis), administraator saab teate ja kinnitab:
// siis tekib paroolita kasutaja (võti = nimi, e-post kontaktiks), kes logib kohtvõrgust sisse nimega.

function load_requests(string $dir): array
{
    return read_json($dir . '/requests.json', ['requests' => []])['requests'] ?? [];
}

function save_requests(string $dir, array $requests): void
{
    write_json($dir . '/requests.json', ['requests' => array_values($requests)]);
}

function find_request(array $requests, string $login): ?int
{
    $key = fold($login);
    foreach ($requests as $i => $request) {
        if (fold((string)($request['name'] ?? '')) === $key || fold((string)($request['email'] ?? '')) === $key) return $i;
    }
    return null;
}

function public_request(array $request): array
{
    return ['id' => (string)$request['id'], 'name' => (string)($request['name'] ?? ''), 'email' => (string)($request['email'] ?? ''),
        'created' => (int)($request['created'] ?? 0), 'source' => (string)($request['source'] ?? ''), 'computer' => (string)($request['computer'] ?? '')];
}

/** Teade kõigile aktiivsetele e-postiga administraatoritele (kui SMTP on seadistatud). Tagastab, kas vähemalt üks kiri läks. */
function notify_admins(array $settings, array $users, string $subject, string $text): bool
{
    if (!mail_configured($settings)) return false;
    $sent = false;
    foreach ($users as $user) {
        if (($user['role'] ?? '') !== 'admin' || !($user['active'] ?? true)) continue;
        $email = (string)($user['email'] ?? '');
        if (filter_var($email, FILTER_VALIDATE_EMAIL) === false) continue;
        if (smtp_send($settings['smtp'], $email, $subject, $text) === null) $sent = true;
    }
    return $sent;
}

function load_settings(string $dir): array
{
    return read_json($dir . '/settings.json', ['smtp' => [], 'allow_remote' => false, 'public_url' => '']);
}

/** Võrgukaust kujul \\\\NAS\\kaust\\alamkaust või tühi. */
function valid_update_folder(string $folder): bool
{
    return $folder === '' || (strlen($folder) <= 260 && preg_match('/^\\\\\\\\[^\\\\\/:*?"<>|\x00-\x1f]+\\\\[^\x00-\x1f*?"<>|]+$/', $folder) === 1);
}

/** Peaserveris: seaded töö NAS-i aadressiga (kutsed ja kinnitused viivad inimesed oma tavalisse serverisse). */
function work_settings(string $dir, array $settings): array
{
    $url = is_home_main($dir) ? (string)(backup_config($dir)['work_url'] ?? '') : '';
    return $url === '' ? $settings : ['public_url' => $url] + $settings;
}

/** Tavakasutajate eest peidetud tööülesanded (admin valib Halduses; kasutaja soov 15.12.2026). Administraator näeb kõiki. */
// 1.32.0 (kasutaja 24.12.2026): siin on ainult eraldi programmid, mille Jüri nimetab. Tööriista osa (nt „Painete järjekord“) käib oma programmiga kaasas.
const FEATURES = ['sort', 'laser', 'clean', 'measure', 'sketch', 'bend', 'calc', 'service', 'chat'];
/** Tööülesannete nimed turvalogisse (samad mis Auth.cs Features). */
const FEATURE_NAMES = ['sort' => 'Eralda detailid', 'laser' => 'Laserile', 'clean' => 'Puhasta joonis', 'measure' => 'Mõõdumeister', 'sketch' => 'Joonestus',
    'bend' => 'Painutus', 'calc' => 'Kalkulaator', 'chat' => 'Vestlused'];

/**
 * Salvestatav peidetud loend. Kliendid saadavad "known" = tööülesanded, mida nad tunnevad; vana klient (ilma selleta) ei tunne
 * Mõõdumeistrit ja selle senine väärtus jääb alles.
 */
function merge_hidden(array $body, array $before): array
{
    $hidden = array_values(array_intersect(FEATURES, array_map('strval', is_array($body['hidden'] ?? null) ? $body['hidden'] : [])));
    $known = is_array($body['known'] ?? null) ? array_filter($body['known'], 'is_string') : ['sort', 'laser', 'clean', 'bend', 'calc'];
    foreach (array_diff($before, $known) as $keep)
        if (!in_array($keep, $hidden, true)) $hidden[] = $keep;
    return array_values(array_intersect(FEATURES, $hidden));
}

function hidden_features(array $settings): array
{
    $hidden = $settings['hidden'] ?? [];
    return is_array($hidden) ? array_values(array_intersect(FEATURES, $hidden)) : [];
}

// 1.13.81 (kasutaja 22.12.2026: "pean saama ka neid rühmasi koostada ning kuhu lisan operaatorid"): rühmad on administraatori teha
// (settings.json → groups). Kuni ta midagi ei muuda, kehtivad vaikimisi rühmad. Rühm ei anna õigusi (roll annab); rühma tööülesanded
// kirjutatakse liikme kontole (hidden), nii et Windowsi programm ja vana klient saavad need auth_state'ist nagu enne.
const DEFAULT_GROUPS = [
    ['key' => 'operator', 'name' => 'Pingi operaatorid', 'one' => 'Pingi operaator', 'color' => '#d9822b', 'features' => ['bend', 'service', 'chat']],
    ['key' => 'drafter', 'name' => 'Joonestajad', 'one' => 'Joonestaja', 'color' => '#2f80c2', 'features' => ['sort', 'clean', 'measure', 'sketch', 'bend', 'service', 'chat']],
    ['key' => 'laser', 'name' => 'Laseri operaatorid', 'one' => 'Laseri operaator', 'color' => '#8e5cc4', 'features' => ['sort', 'laser', 'clean', 'measure', 'chat']],
    ['key' => 'sales', 'name' => 'Müük ja hinnastus', 'one' => 'Müük / hinnastus', 'color' => '#2f9e6e', 'features' => ['sort', 'calc', 'chat']],
    ['key' => 'lead', 'name' => 'Meistrid ja juhid', 'one' => 'Meister / juht', 'color' => '#b8456b', 'features' => ['sort', 'laser', 'clean', 'measure', 'sketch', 'bend', 'calc', 'service', 'chat']],
];
const MAX_GROUPS = 40;

/**
 * 1.13.97 (kasutaja 22.12.2026: "siin puudub möödumeister"): Mõõdumeister sai oma linnukese. Enne kehtis talle puhastaja õigus, seega
 * kellel „Puhasta joonis“ oli peidetud (või rühmas puudu), sellel jääb ka Mõõdumeister peidetuks. Tehakse üks kord (settings.json →
 * measure_split); vanast varukoopiast taastamisel uuesti.
 */
function migrate_measure(string $dir): array
{
    $settings = load_settings($dir);
    if (!empty($settings['measure_split'])) return $settings;
    if (!is_file($dir . '/users.json')) return $settings; // uus paigaldus: midagi üle viia ei ole
    $lock = auth_lock($dir);
    $settings = load_settings($dir);
    if (empty($settings['measure_split'])) {
        $split = function (array $hidden): array {
            if (in_array('clean', $hidden, true) && !in_array('measure', $hidden, true)) $hidden[] = 'measure';
            return $hidden;
        };
        $users = load_users($dir);
        foreach ($users as $i => $user)
            if (is_array($user['hidden'] ?? null)) $users[$i]['hidden'] = $split($user['hidden']);
        if (is_array($settings['hidden'] ?? null)) $settings['hidden'] = $split($settings['hidden']);
        if (is_array($settings['groups'] ?? null))
            foreach ($settings['groups'] as $i => $group)
                if (is_array($group['features'] ?? null) && in_array('clean', $group['features'], true) && !in_array('measure', $group['features'], true))
                    $settings['groups'][$i]['features'][] = 'measure';
        save_users($dir, $users);
        $settings['measure_split'] = true;
        write_json($dir . '/settings.json', $settings);
    }
    flock($lock, LOCK_UN);
    fclose($lock);
    return $settings;
}

/**
 * 1.14.0 (kasutaja 22.12.2026: uus vaade „Hooldus“): kellel Painutus on peidetud (või rühmas puudu), sellel jääb ka Hooldus
 * peidetuks, teised näevad seda. Tehakse üks kord (settings.json → service_split); vanast varukoopiast taastamisel uuesti.
 */
function migrate_service(string $dir, array $settings): array
{
    if (!empty($settings['service_split'])) return $settings;
    if (!is_file($dir . '/users.json')) return $settings; // uus paigaldus: midagi üle viia ei ole
    $lock = auth_lock($dir);
    $settings = load_settings($dir);
    if (empty($settings['service_split'])) {
        $split = function (array $hidden): array {
            if (in_array('bend', $hidden, true) && !in_array('service', $hidden, true)) $hidden[] = 'service';
            return $hidden;
        };
        $users = load_users($dir);
        foreach ($users as $i => $user)
            if (is_array($user['hidden'] ?? null)) $users[$i]['hidden'] = $split($user['hidden']);
        if (is_array($settings['hidden'] ?? null)) $settings['hidden'] = $split($settings['hidden']);
        if (is_array($settings['groups'] ?? null))
            foreach ($settings['groups'] as $i => $group)
                if (is_array($group['features'] ?? null) && in_array('bend', $group['features'], true) && !in_array('service', $group['features'], true))
                    $settings['groups'][$i]['features'][] = 'service';
        save_users($dir, $users);
        $settings['service_split'] = true;
        write_json($dir . '/settings.json', $settings);
    }
    flock($lock, LOCK_UN);
    fclose($lock);
    return $settings;
}

/**
 * 1.16.0 (kasutaja 22.12.2026: uus vaade „Vestlused“ saab oma linnukese): senistel rühmadel jääb vestlus nähtavaks. Tehakse üks
 * kord (settings.json → chat_split); vanast varukoopiast taastamisel uuesti.
 */
function migrate_chat(string $dir, array $settings): array
{
    if (!empty($settings['chat_split'])) return $settings;
    if (!is_file($dir . '/users.json')) return $settings; // uus paigaldus: midagi üle viia ei ole
    $lock = auth_lock($dir);
    $settings = load_settings($dir);
    if (empty($settings['chat_split'])) {
        if (is_array($settings['groups'] ?? null))
            foreach ($settings['groups'] as $i => $group)
                if (is_array($group['features'] ?? null) && !in_array('chat', $group['features'], true))
                    $settings['groups'][$i]['features'][] = 'chat';
        $settings['chat_split'] = true;
        write_json($dir . '/settings.json', $settings);
    }
    flock($lock, LOCK_UN);
    fclose($lock);
    return $settings;
}

/**
 * 1.22.0 (kasutaja 23.12.2026: eraldi sakk „Joonestus“; iga uus tööriist peab olema ka tööülesannete all): „Joonestus“ sai oma
 * linnukese. Seda näeb see, kellel on nii Painutus kui ka „Puhasta joonis“ (joonestajad, meistrid); kellel üks neist on peidetud
 * (või rühmas puudu), sellel jääb ka Joonestus peidetuks. Tehakse üks kord (settings.json → sketch_split); vanast varukoopiast
 * taastamisel uuesti.
 */
function migrate_sketch(string $dir, array $settings): array
{
    if (!empty($settings['sketch_split'])) return $settings;
    if (!is_file($dir . '/users.json')) return $settings; // uus paigaldus: midagi üle viia ei ole
    $lock = auth_lock($dir);
    $settings = load_settings($dir);
    if (empty($settings['sketch_split'])) {
        $split = function (array $hidden): array {
            if ((in_array('bend', $hidden, true) || in_array('clean', $hidden, true)) && !in_array('sketch', $hidden, true)) $hidden[] = 'sketch';
            return $hidden;
        };
        $users = load_users($dir);
        foreach ($users as $i => $user)
            if (is_array($user['hidden'] ?? null)) $users[$i]['hidden'] = $split($user['hidden']);
        if (is_array($settings['hidden'] ?? null)) $settings['hidden'] = $split($settings['hidden']);
        if (is_array($settings['groups'] ?? null))
            foreach ($settings['groups'] as $i => $group)
                if (is_array($group['features'] ?? null) && in_array('bend', $group['features'], true) && in_array('clean', $group['features'], true) &&
                    !in_array('sketch', $group['features'], true))
                    $settings['groups'][$i]['features'][] = 'sketch';
        save_users($dir, $users);
        $settings['sketch_split'] = true;
        write_json($dir . '/settings.json', $settings);
    }
    flock($lock, LOCK_UN);
    fclose($lock);
    return $settings;
}

/** Rühmad seadetest (ka varukoopiast tulnud väärtused kontrollitakse siin). */
function load_groups(array $settings): array
{
    if (!is_array($settings['groups'] ?? null)) return DEFAULT_GROUPS;
    $groups = [];
    foreach ($settings['groups'] as $group) {
        if (!is_array($group) || count($groups) >= MAX_GROUPS) continue;
        $key = is_string($group['key'] ?? null) ? $group['key'] : '';
        $name = clean_name(is_string($group['name'] ?? null) ? $group['name'] : '');
        if (preg_match('/^[a-z0-9]{1,40}$/D', $key) !== 1 || $name === '' || isset($groups[$key])) continue;
        $one = clean_name(is_string($group['one'] ?? null) ? $group['one'] : '');
        $color = is_string($group['color'] ?? null) ? $group['color'] : '';
        $features = is_array($group['features'] ?? null) ? array_filter($group['features'], 'is_string') : [];
        $groups[$key] = ['key' => $key, 'name' => $name, 'one' => $one !== '' ? $one : $name,
            'color' => preg_match('/^#[0-9a-fA-F]{6}$/D', $color) === 1 ? strtolower($color) : '#5b7a99',
            'features' => array_values(array_intersect(FEATURES, $features))];
    }
    return array_values($groups);
}

/** Selle päringu rühmad: handle_auth paneb need seadetest paika. */
function known_groups(?array $set = null): array
{
    static $groups = null;
    if ($set !== null) $groups = $set;
    return $groups ?? DEFAULT_GROUPS;
}

function clean_team($value): string
{
    $team = strtolower(trim((string)$value));
    return in_array($team, array_column(known_groups(), 'key'), true) ? $team : '';
}

/**
 * 1.38.0: rühma tööülesanded inimesele samas päringus, millega ta rühma läheb (follow_team). Enne arvutas need veebileht oma vana
 * koopia järgi: teise administraatori muudatus jäi vahele ja kustutatud rühma tõstetud inimene jäi rühmata, aga teade oli roheline.
 * Tühi rühm (rühmast välja): tööülesanded jäävad samaks (null).
 */
function team_hidden(array $body, string $dir): ?array
{
    if (!(bool)($body['follow_team'] ?? false)) return null;
    $wanted = is_string($body['team'] ?? null) ? strtolower(trim($body['team'])) : '';
    if ($wanted === '') return null;
    // Kutsuja hoiab lukku: rühmad loetakse uuesti (päringu alguses loetud koopiat võis teine päring vahepeal muuta).
    foreach (known_groups(load_groups(load_settings($dir))) as $group) if ($group['key'] === $wanted) return group_hidden($group);
    fail(404, 'Seda rühma ei ole enam (keegi kustutas selle vahepeal). Uuenda andmeid.');
}

/** Rühma liikmele peidetavad tööülesanded. */
function group_hidden(array $group): array
{
    return array_values(array_diff(FEATURES, $group['features']));
}

/** Kasutaja enda peidetud tööülesanded (admin valib kasutaja kaupa; kasutaja soov 15.12.2026, ka Windowsi programm). */
function own_hidden(array $user): array
{
    $hidden = $user['hidden'] ?? [];
    return is_array($hidden) ? array_values(array_intersect(FEATURES, array_map('strval', $hidden))) : [];
}

/** Kasutajale peidetud = kõigile peidetud + tema enda omad. Ainult vestluste kasutajal (chat_only) on peidetud kõik peale
 *  vestluste, olenemata tema tööülesannete linnukestest (need jäävad alles ja kehtivad jälle, kui režiim maha võetakse).
 *  Kui vestlused on kõigile välja lülitatud, siis režiim ei kehti. */
function effective_hidden(?array $user, array $settings): array
{
    $hidden = hidden_features($settings);
    if (chat_only($user) && !in_array('chat', $hidden, true)) return array_values(array_diff(FEATURES, ['chat']));
    if ($user !== null) $hidden = array_values(array_unique(array_merge($hidden, own_hidden($user))));
    return array_values(array_intersect(FEATURES, $hidden));
}

function mail_configured(array $settings): bool
{
    $smtp = $settings['smtp'] ?? [];
    return trim((string)($smtp['host'] ?? '')) !== '' && trim((string)($smtp['from_email'] ?? '')) !== '';
}

// ---------------------------------------------------------------- seansid

function session_file(string $dir, string $token): string
{
    ensure_dir($dir . '/sessions');
    return $dir . '/sessions/' . hash('sha256', $token) . '.json';
}

function session_lock(string $dir)
{
    ensure_dir($dir . '/sessions');
    $lock = fopen($dir . '/sessions/.lock', 'c');
    if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Seadmekohti ei saanud lukustada.');
    return $lock;
}

function seat_limit(array $user): int
{
    return ($user['role'] ?? '') === 'admin' ? 0 : max(1, (int)($user['seat_limit'] ?? 1));
}

function active_devices(string $dir, string $email): array
{
    $devices = [];
    foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
        $session = read_json($file, []);
        $device = (string)($session['device'] ?? '');
        if ($device === '' || ($session['email'] ?? '') !== $email || ($session['expires'] ?? 0) <= time() || !empty($session['revoked'])) continue;
        $last = (int)($session['last'] ?? 0);
        $windows = !empty($session['windows']);
        $seen = $devices[$device] ?? ['id' => $device, 'name' => '', 'last' => 0, 'windows' => false, 'local_verified' => 0, 'clients' => [], 'ips' => []];
        // Ühel seadmekohal võib olla sama arvuti Windowsi programm ja brauser (1.13.89): nimi tuleb Windowsi programmilt.
        if ($seen['name'] === '' || ($windows && !$seen['windows']) || ($windows === $seen['windows'] && $last > $seen['last'])) $seen['name'] = (string)($session['device_name'] ?? 'Seade');
        $seen['last'] = max($seen['last'], $last);
        $seen['windows'] = $seen['windows'] || $windows;
        $seen['local_verified'] = max($seen['local_verified'], (int)($session['local_verified'] ?? 0));
        $seen['clients'][] = (string)($session['client'] ?? $device);
        if (($session['ip'] ?? '') !== '') $seen['ips'][] = (string)$session['ip'];
        $devices[$device] = $seen;
    }
    uasort($devices, fn($a, $b) => $b['last'] <=> $a['last']);
    return $devices;
}

/** Päringu kohtvõrgu aadress arvuti äratundmiseks; tühi, kui aadress ei näita üht arvutit (väljast, NAS ise või vaheserver). */
function computer_address(): string
{
    $ip = (string)($_SERVER['REMOTE_ADDR'] ?? '');
    if (!is_local_client($ip) || $ip === '::1' || strncmp($ip, '127.', 4) === 0 || $ip === (string)($_SERVER['SERVER_ADDR'] ?? '')) return '';
    return $ip;
}

/**
 * Kas sellel kontol on sama arvuti juba seadmekohal (1.13.89, kasutaja 22.12.2026: "kui kasutaja on samas arvutis, siis ei peaks uuesti
 * küsima sisselogimist"). Vana Windowsi klient logis sisse ilma arvuti tunnuseta ja pärast uuendust loeti sama arvuti teiseks seadmeks.
 * Tuntakse ära: sama klient, kehtiv seanss samas päringus, sama kohtvõrgu aadress, sama Windowsi arvuti nimi.
 */
function known_computer(array $devices, string $client, array $current, string $email, bool $windows, string $name): ?string
{
    foreach ($devices as $id => $device) if (in_array($client, $device['clients'], true)) return (string)$id;
    $id = (string)($current['device'] ?? '');
    if ($id !== '' && ($current['email'] ?? '') === $email && ($current['expires'] ?? 0) > time() && empty($current['revoked']) && isset($devices[$id])) return $id;
    $ip = computer_address();
    if ($ip === '') return null;
    foreach ($devices as $id => $device) {
        // Aadress võib kohtvõrgus teisele arvutile minna: teise nimega Windowsi arvuti ei ole sama arvuti.
        if ($windows && $device['windows'] && $name !== '' && fold($device['name']) !== fold($name)) continue;
        if (in_array($ip, $device['ips'], true)) return (string)$id;
    }
    if ($windows && $name !== '') {
        foreach ($devices as $id => $device) if ($device['windows'] && fold($device['name']) === fold($name)) return (string)$id;
    }
    return null;
}

/** Kutsuv konto toiming hoiab auth_lock'i; seansilukk katab broneerimise, uuendamise ja vabastamise. */
function start_session(string $dir, array $user, array $body = [], bool $replace = false): void
{
    $lock = session_lock($dir);
    $email = (string)$user['email'];
    $current = read_current_session($dir);
    $provided = (string)($body['device_id'] ?? '');
    if ($provided !== '' && !preg_match('/^[a-f0-9]{32,64}$/D', $provided)) fail(400, 'Vigane seadme tunnus.');
    $browserId = (string)($_COOKIE[DEVICE_COOKIE] ?? '');
    if (!preg_match('/^[a-f0-9]{64}$/D', $browserId)) $browserId = '';
    if ($provided === '' && $browserId === '' && ($current['email'] ?? '') === $email && !empty($current['device'])) {
        $device = $current['device']; // vanem Windowsi klient taaskasutab seansi tunnust
        $client = (string)($current['client'] ?? $device);
    } else {
        if ($provided === '' && $browserId === '') $browserId = bin2hex(random_bytes(32));
        $device = $client = hash('sha256', $provided !== '' ? $provided : $browserId);
    }
    $label = clean_name($body['device_name'] ?? '');
    $limit = seat_limit($user);
    $devices = active_devices($dir, $email);
    if (!isset($devices[$device])) $device = known_computer($devices, $client, $current, $email, $provided !== '', $label) ?? $device;
    if (!$replace && $limit > 0 && !isset($devices[$device]) && count($devices) >= $limit) {
        fail(409, 'Kõik seadmekohad on kasutusel (' . count($devices) . '/' . $limit . '): ' . implode(', ', array_column($devices, 'name')) . '. Logi seal välja või palu administraatoril koht vabastada või juurde lisada.');
    }
    $windows = $provided !== '';
    $local = is_local_client($_SERVER['REMOTE_ADDR'] ?? '');
    $verified = $windows ? ($local ? time() : (int)($devices[$device]['local_verified'] ?? 0)) : 0;
    if ($windows && $verified + LICENSE_DAYS * 86400 <= time()) {
        fail(403, 'Selle Windowsi seadme litsents vajab kinnitamist ettevõtte võrgus.');
    }
    if ($replace) revoke_sessions($dir, $email);
    foreach (glob($dir . '/sessions/*.json') ?: [] as $file) if ((read_json($file, [])['expires'] ?? 0) <= time()) @unlink($file);
    foreach (glob($dir . '/attempts/*.json') ?: [] as $file) if (filemtime($file) < time() - 86400) @unlink($file);
    $token = bin2hex(random_bytes(32));
    $expires = time() + ($windows ? LICENSE_DAYS : SESSION_DAYS) * 86400;
    if ($provided === '' && $browserId !== '') {
        setcookie(DEVICE_COOKIE, $browserId, ['expires' => time() + 365 * 86400, 'path' => cookie_path(),
            'secure' => is_https(), 'httponly' => true, 'samesite' => 'Strict']);
    }
    // Sama kliendi eelmine seanss asendub uuega.
    $previous = (string)($_COOKIE[SESSION_COOKIE] ?? '');
    if (($current['email'] ?? '') === $email && empty($current['revoked']) && preg_match('/^[a-f0-9]{64}$/D', $previous)) @unlink(session_file($dir, $previous));
    write_json(session_file($dir, $token), ['email' => $email, 'device' => $device, 'client' => $client, 'ip' => computer_address(),
        'device_name' => $label !== '' ? $label : 'Brauser või varasem Windowsi klient', 'created' => time(), 'last' => time(), 'expires' => $expires,
        'windows' => $windows, 'local_verified' => $verified] + (is_mirror($dir) ? ['mirror_own' => true] : []));
    set_session_cookie($token, $expires);
    fclose($lock);
}

function revoke_sessions(string $dir, string $email, ?string $device = null, ?string $except = null, ?string $client = null): void
{
    foreach (glob($dir . '/sessions/*.json') ?: [] as $file) {
        if ($except !== null && basename($file) === hash('sha256', $except) . '.json') continue;
        $session = read_json($file, []);
        if (($session['email'] ?? '') !== $email || ($device !== null && ($session['device'] ?? '') !== $device)
            || ($client !== null && (string)($session['client'] ?? $session['device'] ?? '') !== $client)
            || ($session['expires'] ?? 0) <= time() || !empty($session['revoked'])) continue;
        $session['revoked'] = true;
        write_json($file, $session);
    }
}

// 1.32.0 (kasutaja 24.12.2026: "saadaks meilile ühekordse PIN-koodi kui on kasutaja lisatud … saaksin turvalisemaks tavakasutajad"):
// paroolita konto uues arvutis küsib e-postile saadetud koodi. Sees, kui settings.login_pin (omanik, Haldus → Seaded). Arvuti jääb
// kontole meelde (users.json → trusted); „Vabasta koht“ unustab selle. Kood: 6 numbrit, 10 min, 5 katset, failis ainult räsi.
// Kui kirja saata ei saa, annab koodi administraator (user_pin, 24 h).
const PIN_MINUTES = 10;
const PIN_TRIES = 5;

function pin_client(array $body): string
{
    $id = (string)($body['device_id'] ?? '');
    if ($id === '') $id = (string)($_COOKIE[DEVICE_COOKIE] ?? '');
    return preg_match('/^[a-f0-9]{32,64}$/D', $id) === 1 ? hash('sha256', $id) : '';
}

function pin_address(array $user): string
{
    foreach (['email', 'contact'] as $field) {
        $value = (string)($user[$field] ?? '');
        if (filter_var($value, FILTER_VALIDATE_EMAIL) !== false) return $value;
    }
    return '';
}

/** Uus kood; vana sama liigi kood kaotab kehtivuse. */
function pin_create(string $dir, string $key, int $minutes): string
{
    $pins = array_filter(read_json($dir . '/pins.json', []), fn($p) => ($p['until'] ?? 0) > time());
    $pin = str_pad((string)random_int(0, 999999), 6, '0', STR_PAD_LEFT);
    $pins[$key] = ['hash' => password_hash($pin, PASSWORD_DEFAULT), 'until' => time() + $minutes * 60, 'sent' => time(), 'tries' => 0];
    write_json($dir . '/pins.json', $pins);
    return $pin;
}

function pin_matches(string $dir, string $key, string $pin): bool
{
    $pins = read_json($dir . '/pins.json', []);
    $entry = $pins[$key] ?? null;
    if (!is_array($entry) || ($entry['until'] ?? 0) <= time() || ($entry['tries'] ?? 0) >= PIN_TRIES) return false;
    $ok = password_verify($pin, (string)$entry['hash']);
    if ($ok) unset($pins[$key]); else $pins[$key]['tries'] = (int)$entry['tries'] + 1;
    write_json($dir . '/pins.json', $pins);
    return $ok;
}

/** Kutsutakse auth_lock'i all enne start_session'it. Vastus 428 = programm küsib koodi. */
function require_login_pin(string $dir, array &$user, array $body, array $settings, $lock): void
{
    if (empty($settings['login_pin'])) return;
    $email = (string)$user['email'];
    $client = pin_client($body);
    if ($client !== '') {
        if (in_array($client, $user['trusted'] ?? [], true)) return;
        foreach (active_devices($dir, $email) as $device) if (in_array($client, $device['clients'], true)) return;
    }
    $own = fold($email) . '|' . $client;
    $given = fold($email) . '|admin';
    $pin = (string)preg_replace('/\s+/', '', (string)($body['pin'] ?? ''));
    $keys = ['n:' . fold($email), 'i:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
    if (locked_out($dir, $keys)) fail(429, 'Liiga palju valesid katseid. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
    if ($pin !== '') {
        if (preg_match('/^\d{6}$/D', $pin) !== 1 || (!pin_matches($dir, $own, $pin) && !pin_matches($dir, $given, $pin))) {
            record_failure($dir, $keys);
            fail(428, 'Kood on vale või aegunud. Uue koodi saamiseks jäta lahter tühjaks ja vajuta „Logi sisse“.');
        }
        clear_failures($dir, ['n:' . fold($email)]);
        if ($client !== '' && (string)($body['device_id'] ?? '') !== '') $user['trusted'] = array_slice(array_merge($user['trusted'] ?? [], [$client]), -10);
        audit($dir, $user, 'Uus arvuti kinnitatud koodiga: ' . (clean_name($body['device_name'] ?? '') ?: 'tundmatu'));
        return;
    }
    // Programm proovib käivitamisel ise sisse logida: siis kirja ei saadeta.
    if (($body['auto'] ?? false) === true) fail(428, 'See arvuti on uus: vajuta „Logi sisse“, siis saadame koodi sinu e-postile.');
    $address = pin_address($user);
    if ($address === '' || !mail_configured($settings)) fail(428, 'See arvuti on uus. Küsi administraatorilt sisselogimise koodi ja sisesta see siia.');
    $last = read_json($dir . '/pins.json', [])[$own] ?? [];
    $hidden = preg_replace('/^(.).*(@.*)$/u', '$1…$2', $address);
    if (($last['sent'] ?? 0) > time() - 60 && ($last['until'] ?? 0) > time()) fail(428, 'Kood on juba saadetud aadressile ' . $hidden . '. Uue saad minuti pärast.');
    $quota = ['m:' . fold($email)];
    if (locked_out($dir, $quota)) fail(429, 'Koode on saadetud liiga palju. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
    record_failure($dir, $quota);
    $pin = pin_create($dir, $own, PIN_MINUTES);
    $computer = clean_name($body['device_name'] ?? '') ?: 'tundmatu';
    // Kiri saadetakse pärast vastust (programm ootab ainult 6 s) ja ilma kontode lukuta.
    fclose($lock);
    register_shutdown_function(function () use ($dir, $settings, $address, $pin, $computer, $user) {
        if (function_exists('fastcgi_finish_request')) fastcgi_finish_request();
        $problem = smtp_send($settings['smtp'], $address, 'Lehemeistri sisselogimise kood: ' . $pin,
            'Kood: ' . $pin . "\r\n\r\nSee kehtib " . PIN_MINUTES . ' minutit. Arvuti: ' . $computer . ".\r\n\r\nKui sa ise sisse ei loginud, ära anna koodi kellelegi ja teata administraatorile.");
        if ($problem !== null) audit($dir, $user, 'Sisselogimise koodi ei saanud saata: ' . $problem);
    });
    fail(428, 'See arvuti on uus: saadame koodi aadressile ' . $hidden . '. Sisesta see siia (kehtib ' . PIN_MINUTES . ' minutit). Kui kirja ei tule, küsi kood administraatorilt.');
}

function end_sessions_of(string $dir, string $email, ?string $except = null): void
{
    $lock = session_lock($dir);
    revoke_sessions($dir, $email, null, $except);
    fclose($lock);
}

function read_current_session(string $dir): array
{
    $token = (string)($_COOKIE[SESSION_COOKIE] ?? '');
    return preg_match('/^[a-f0-9]{64}$/D', $token) ? read_json(session_file($dir, $token), []) : [];
}

/** Sisseloginud kasutaja. Seanss pikeneb kasutamisel, kuni seade on aktiivne. */
function current_user(string $dir): ?array
{
    $token = (string)($_COOKIE[SESSION_COOKIE] ?? '');
    if (!preg_match('/^[a-f0-9]{64}$/D', $token)) return null;
    $lock = session_lock($dir);
    try {
        $session = read_current_session($dir);
        if (($session['expires'] ?? 0) <= time() || !empty($session['revoked'])) return null;
        $users = load_users($dir);
        $index = find_user($users, (string)($session['email'] ?? ''));
        if ($index === null || !($users[$index]['active'] ?? true)) return null;
        $user = $users[$index];
        // Enne seadmekohtade kasutuselevõttu väljastatud tavakasutaja seanss vajab uuesti sisselogimist.
        if (seat_limit($user) > 0 && empty($session['device'])) return null;
        $now = time();
        $windows = !empty($session['windows']);
        $local = company_client($dir);
        $verified = (int)($session['local_verified'] ?? 0);
        if ($windows && !$local && $verified + LICENSE_DAYS * 86400 <= $now) return null;
        $renew = $windows && $local && $now - $verified >= 3600;
        $ip = computer_address();
        if ($renew || $now - (int)($session['last'] ?? 0) >= 300 || ($ip !== '' && $ip !== ($session['ip'] ?? ''))) {
            if ($ip !== '') $session['ip'] = $ip;
            if ($renew) $session['local_verified'] = $now;
            $session['last'] = $now;
            $session['expires'] = $now + ($windows ? LICENSE_DAYS : SESSION_DAYS) * 86400;
            write_json(session_file($dir, $token), $session);
            set_session_cookie($token, $session['expires']);
        }
        return $user;
    } finally {
        fclose($lock);
    }
}

function require_user(string $dir): array
{
    $user = current_user($dir);
    if ($user === null) fail(401, 'Logi sisse.');
    return $user;
}

function require_admin(string $dir): array
{
    $user = require_user($dir);
    if (($user['role'] ?? '') !== 'admin') fail(403, 'Ainult administraator.');
    return $user;
}

// ---------------------------------------------------------------- valed paroolid

function attempts_file(string $dir, string $key): string
{
    ensure_dir($dir . '/attempts');
    return $dir . '/attempts/' . hash('sha256', $key) . '.json';
}

function locked_out(string $dir, array $keys): bool
{
    foreach ($keys as $key) {
        $entry = read_json(attempts_file($dir, $key), []);
        if (($entry['until'] ?? 0) > time()) return true;
    }
    return false;
}

function record_failure(string $dir, array $keys): void
{
    foreach ($keys as $key) {
        $file = attempts_file($dir, $key);
        $entry = read_json($file, ['count' => 0, 'first' => time(), 'until' => 0]);
        if (time() - (int)($entry['first'] ?? 0) > LOCK_MINUTES * 60) $entry = ['count' => 0, 'first' => time(), 'until' => 0];
        $entry['count'] = (int)$entry['count'] + 1;
        if ($entry['count'] >= MAX_FAILURES) $entry['until'] = time() + LOCK_MINUTES * 60;
        write_json($file, $entry);
    }
}

/** Kas viimane vale katse pani luku peale (loendur jõudis just piirini): turvalogisse läheb üks rida luku kohta. */
function just_locked(string $dir, array $keys): bool
{
    foreach ($keys as $key) {
        $entry = read_json(attempts_file($dir, $key), []);
        if ((int)($entry['count'] ?? 0) === MAX_FAILURES && ($entry['until'] ?? 0) > time()) return true;
    }
    return false;
}

function clear_failures(string $dir, array $keys): void
{
    foreach ($keys as $key) @unlink(attempts_file($dir, $key));
}

// ---------------------------------------------------------------- kutsed

function load_invites(string $dir): array
{
    $invites = read_json($dir . '/invites.json', ['invites' => []])['invites'] ?? [];
    return array_values(array_filter($invites, fn($i) => ($i['expires'] ?? 0) > time()));
}

function save_invites(string $dir, array $invites): void
{
    write_json($dir . '/invites.json', ['invites' => array_values($invites)]);
}

function find_invite(array $invites, string $token): ?int
{
    if (!preg_match('/^[a-f0-9]{48}$/', $token)) return null;
    $hash = hash('sha256', $token);
    foreach ($invites as $i => $invite) if (hash_equals((string)($invite['hash'] ?? ''), $hash)) return $i;
    return null;
}

/** Uus kutse (või parooli taastamise link olemasolevale kasutajale). Sama e-posti vanad lingid kaovad. Tagastab lingi. */
function create_invite(string $dir, array $settings, string $email, string $name, string $role, string $by): array
{
    $base = base_url($settings);
    if ($base === '') fail(409, NO_BASE_URL);
    $users = load_users($dir);
    $existing = find_user($users, $email);
    $kind = $existing === null ? 'invite' : 'reset';
    if ($existing !== null) $role = $users[$existing]['role'] ?? 'user';
    $token = bin2hex(random_bytes(24));
    $invites = array_values(array_filter(load_invites($dir), fn($i) => ($i['email'] ?? '') !== $email));
    $invites[] = ['hash' => hash('sha256', $token), 'email' => $email, 'name' => $name, 'role' => $role, 'kind' => $kind,
        'created' => time(), 'expires' => time() + INVITE_DAYS * 86400, 'by' => $by];
    save_invites($dir, $invites);
    return ['link' => $base . '?kutse=' . $token, 'kind' => $kind];
}

function invite_mail(array $settings, string $email, string $link, string $kind, string $by): array
{
    if (!mail_configured($settings)) return ['mailed' => false, 'mail_error' => 'Kirjade saatmine on seadistamata: saada link ise.'];
    $subject = $kind === 'invite' ? 'Kutse: Lehemeister' : 'Lehemeister: uus parool';
    $text = $kind === 'invite'
        ? "Tere!\n\n" . $by . " lisas sind Lehemeistri kasutajaks.\nAva link ja pane endale parool (kehtib " . INVITE_DAYS . " päeva):\n\n" . $link . "\n\nKasutajanimi on sinu e-posti aadress: " . $email . "\n"
        : "Tere!\n\nLehemeistri parooli muutmise link (kehtib " . INVITE_DAYS . " päeva):\n\n" . $link . "\n\nKui sa ei palunud parooli muuta, ära tee midagi: vana parool jääb kehtima.\n";
    $error = smtp_send($settings['smtp'], $email, $subject, $text);
    return ['mailed' => $error === null, 'mail_error' => $error];
}

// ---------------------------------------------------------------- SMTP (ilma lisapakettideta)

function smtp_read($socket): array
{
    $lines = '';
    while (($line = fgets($socket, 1024)) !== false) {
        $lines .= $line;
        if (strlen($line) < 4 || $line[3] === ' ') break;
    }
    return [(int)substr($lines, 0, 3), trim($lines)];
}

function smtp_command($socket, string $command, array $expected, string $shown = ''): void
{
    if ($command !== '') fwrite($socket, $command . "\r\n");
    [$code, $text] = smtp_read($socket);
    if (!in_array($code, $expected, true)) throw new RuntimeException(($shown !== '' ? $shown : strtok($command, ' ')) . ': ' . ($text === '' ? 'server ei vastanud' : $text));
}

function encode_header(string $value): string
{
    return preg_match('/[^\x20-\x7E]/', $value) ? '=?UTF-8?B?' . base64_encode($value) . '?=' : $value;
}

/**
 * Saadab tekstikirja. Tagastab null (õnnestus) või veateate. Ebaõnnestunud kiri läheb ka Haldus → Vead alla
 * (kasutaja soov 15.12.2026: "logi on ka tühi"), parooli ennast kirjesse ei panda.
 */
function smtp_send(array $smtp, string $to, string $subject, string $text): ?string
{
    $error = smtp_try($smtp, $to, $subject, $text);
    if ($error !== null) {
        $user = (string)($smtp['user'] ?? '');
        $password = (string)($smtp['password'] ?? '');
        if (preg_match('/^Parool: 535/', $error)) {
            $error = 'E-posti server ei võtnud vastu kasutajat „' . $user . '“ koos salvestatud parooliga (535). Sisesta Haldus → Kasutajad → SMTP väljale „Parool“ uuesti selle postkasti parool (salvestatud parool on '
                . char_count($password) . ' märki pikk) ja vajuta „Salvesta“. Server vastas: ' . substr($error, strlen('Parool: '));
        }
        nas_error('Kirjade saatmine', 'Kiri: ' . $subject, $error,
            'Server: ' . ($smtp['host'] ?? '') . ':' . ($smtp['port'] ?? '') . ' (' . ($smtp['security'] ?? '') . ")\nKasutaja: " . $user . "\nSaatja: " . ($smtp['from_email'] ?? '') . "\nSaaja: " . $to
            . "\nParool salvestatud: " . ($password === '' ? 'ei' : 'jah, ' . char_count($password) . ' märki'));
    }
    return $error;
}

/** NAS-i enda viga Haldus → Vead alla (api.php kirjete kaust). */
function nas_error(string $task, string $context, string $message, string $details): void
{
    $data = $GLOBALS['data'] ?? null;
    if (!is_string($data) || !function_exists('error_folder')) return;
    try {
        $folder = error_folder($data);
        prune_errors($folder);
        $id = date('Ymd-His') . '-' . bin2hex(random_bytes(4));
        $record = ['id' => $id, 'time' => time(), 'received' => time(), 'user' => 'NAS', 'login' => '', 'source' => 'nas', 'computer' => '',
            'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? ''), 'version' => '', 'task' => $task, 'context' => $context, 'file' => '',
            'message' => $message, 'details' => $details, 'log' => ''] + (is_mirror(auth_dir($data)) ? ['mirror_own' => true] : []);
        @file_put_contents($folder . '/' . $id . '.json', json_encode($record, JSON_PRETTY_PRINT | JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_INVALID_UTF8_SUBSTITUTE), LOCK_EX);
    } catch (Throwable $e) {
    }
}

function smtp_try(array $smtp, string $to, string $subject, string $text): ?string
{
    $host = trim((string)($smtp['host'] ?? ''));
    $port = (int)($smtp['port'] ?? 587);
    $security = (string)($smtp['security'] ?? 'starttls');
    $user = (string)($smtp['user'] ?? '');
    $password = (string)($smtp['password'] ?? '');
    $from = (string)($smtp['from_email'] ?? '');
    $fromName = clean_name($smtp['from_name'] ?? 'Lehemeister');
    if ($host === '' || $from === '' || filter_var($from, FILTER_VALIDATE_EMAIL) === false || filter_var($to, FILTER_VALIDATE_EMAIL) === false) return 'SMTP seaded on puudulikud.';
    // Web Stationi PHP profiilis ei pruugi openssl olla (pakett ei nõua seda enam, et profiil kindlasti käivituks): siis link kopeeritakse käsitsi.
    if ($security !== 'none' && !extension_loaded('openssl')) return 'PHP openssl laiendus puudub (Web Station → PHP profiil → laiendused): krüpteeritud kirja ei saa saata. Kopeeri link ja saada see ise.';
    $context = stream_context_create(['ssl' => ['verify_peer' => true, 'verify_peer_name' => true, 'SNI_enabled' => true, 'peer_name' => $host]]);
    $address = ($security === 'ssl' ? 'ssl://' : 'tcp://') . $host . ':' . $port;
    $socket = @stream_socket_client($address, $errno, $errstr, 15, STREAM_CLIENT_CONNECT, $context);
    if ($socket === false) return 'Ei saanud ühendust ' . $host . ':' . $port . ' (' . $errstr . ').';
    stream_set_timeout($socket, 20);
    try {
        smtp_command($socket, '', [220], 'Tervitus');
        $hello = 'EHLO ' . (preg_replace('/[^A-Za-z0-9.\-]/', '', (string)($_SERVER['SERVER_NAME'] ?? 'lehemeister')) ?: 'lehemeister');
        smtp_command($socket, $hello, [250]);
        if ($security === 'starttls') {
            smtp_command($socket, 'STARTTLS', [220]);
            $method = STREAM_CRYPTO_METHOD_TLSv1_2_CLIENT | (defined('STREAM_CRYPTO_METHOD_TLSv1_3_CLIENT') ? STREAM_CRYPTO_METHOD_TLSv1_3_CLIENT : 0);
            if (stream_socket_enable_crypto($socket, true, $method) !== true) throw new RuntimeException('TLS ühendust ei saanud luua.');
            smtp_command($socket, $hello, [250]);
        }
        if ($user !== '') {
            smtp_command($socket, 'AUTH LOGIN', [334]);
            smtp_command($socket, base64_encode($user), [334], 'Kasutajanimi');
            smtp_command($socket, base64_encode($password), [235], 'Parool');
        }
        smtp_command($socket, 'MAIL FROM:<' . $from . '>', [250]);
        smtp_command($socket, 'RCPT TO:<' . $to . '>', [250, 251]);
        smtp_command($socket, 'DATA', [354]);
        $headers = [
            'From: ' . encode_header($fromName) . ' <' . $from . '>',
            'To: <' . $to . '>',
            'Subject: ' . encode_header($subject),
            'Date: ' . date('r'),
            'Message-ID: <' . bin2hex(random_bytes(12)) . '@lehemeister>',
            'MIME-Version: 1.0',
            'Content-Type: text/plain; charset=UTF-8',
            'Content-Transfer-Encoding: base64',
        ];
        $message = implode("\r\n", $headers) . "\r\n\r\n" . rtrim(chunk_split(base64_encode(str_replace("\n", "\r\n", $text)), 76, "\r\n")) . "\r\n.";
        smtp_command($socket, $message, [250], 'Kirja saatmine');
        fwrite($socket, "QUIT\r\n");
        return null;
    } catch (RuntimeException $e) {
        return $e->getMessage();
    } finally {
        fclose($socket);
    }
}

// ---------------------------------------------------------------- toimingud

/** Kasutajate toimingud: kui toiming on kasutajate oma, saadetakse vastus ja skript lõpeb; muidu naaseb (andmete toimingud). */
function handle_auth(string $action, string $data): void
{
    $dir = auth_dir($data);
    $settings = migrate_owner($dir, migrate_sketch($dir, migrate_chat($dir, migrate_service($dir, migrate_measure($dir)))));
    known_groups(load_groups($settings));
    $local = is_local_client($_SERVER['REMOTE_ADDR'] ?? '');
    switch ($action) {
        case 'auth_state':
            $user = current_user($dir);
            $session = read_current_session($dir);
            $all = load_users($dir);
            $isAdmin = $user !== null && ($user['role'] ?? '') === 'admin';
            reply(200, ['ok' => true, 'setup_needed' => count($all) === 0 && !is_mirror($dir), 'mirror_empty' => count($all) === 0 && is_mirror($dir), 'setup_allowed' => $local, 'user' => $user === null ? null : public_user($user),
                // 1.29.0: omanik. Aadressi näeb ainult administraator; sisselogimata lehele piisab teadmisest, kas omaniku konto on
                // olemas ja kas paketis on omaniku võti (siis saab ligipääsu taastada võtmega). claim = see administraator võib
                // oma konto aadressi omaniku aadressiks muuta (omanikku veel ei ole ja ta on ainus administraator).
                'owner' => ['exists' => owner_exists($all), 'key' => owner_public_key() !== '', 'email' => $isAdmin || count($all) === 0 ? OWNER_EMAIL : '',
                    'claim' => $isAdmin && !owner_exists($all) && admin_count($all) === 1 && (string)($user['hash'] ?? '') !== ''],
                'device_revoked' => $user === null && !empty($session['revoked']),
                // 1.31.0: varu-NAS-i aadress (programm küsib sealt, kui see NAS ei vasta) ja kas vastab varu-NAS ise.
                'backup' => $user !== null && (backup_config($dir)['last_ok'] ?? 0) > 0 ? (string)(backup_config($dir)['url'] ?? '') : '',
                // 1.34.0: varu-NAS-i tõendatud sertifikaat (SHA-256), kui aadress on IP või sertifikaat ei vasta nimele; muidu tühi.
                'backup_cert' => $user !== null ? (string)(backup_config($dir)['cert'] ?? '') : '', 'mirror' => is_mirror($dir),
                // 1.35.0: kas sellest võrgust saab siia sisse logida ja mitu varuserveris tehtud muudatust ootab põhi-NAS-i.
                'manage' => $local || ($settings['allow_remote'] ?? false) || (is_mirror($dir) && company_client($dir)), 'mirror_waiting' => $isAdmin ? sync_waiting($dir) : 0,
                'license' => ['windows' => !empty($session['windows']), 'local' => $local,
                    'local_verified' => (int)($session['local_verified'] ?? 0),
                    'notice_due' => !empty($session['windows']) && (int)($session['local_verified'] ?? 0) + LICENSE_NOTICE_DAYS * 86400 <= time(),
                    'notice_days' => LICENSE_NOTICE_DAYS, 'days' => LICENSE_DAYS],
                'mail' => mail_configured($settings), 'hidden' => effective_hidden($user, $settings), 'hidden_all' => hidden_features($settings),
                // Windowsi programm teab selle järgi, kas NAS tunneb Mõõdumeistri õigust (vana paketiga kehtib puhastaja oma).
                'features' => FEATURES,
                'groups' => $user === null ? [] : known_groups(),
                'register_allowed' => $local && !is_mirror($dir),
                'pending' => $isAdmin ? count(load_requests($dir)) : 0,
                // 1.39.0: home_main = see server on peaserver (kodune server täisõigustega); work_side = töö NAS, mille peaserver on mujal.
                'home_main' => is_home_main($dir), 'work_side' => $isAdmin && home_main_on(backup_config($dir)) && (int)(backup_config($dir)['last_ok'] ?? 0) > 0]);

        case 'register':
            // Konto taotlus: nimi + e-post, ainult kohtvõrgust. Administraator kinnitab (request_approve).
            require_post_header();
            if (!$local) fail(403, 'Kontot saab taotleda ainult ettevõtte võrgust.');
            $body = json_body();
            $name = clean_key($body['name'] ?? '');
            $email = clean_email($body['email'] ?? '');
            if (char_count($name) < 2) fail(400, 'Sisesta oma nimi.');
            if (is_owner_email($email) || is_owner_email($name)) fail(409, 'Selle e-postiga konto on juba olemas: logi sisse.');
            $keys = ['r:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
            if (locked_out($dir, $keys)) fail(429, 'Liiga palju taotlusi. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
            record_failure($dir, $keys);
            $lock = auth_lock($dir);
            $users = load_users($dir);
            if (count($users) === 0) fail(409, 'Administraatorit pole veel loodud.');
            if (login_taken($users, $name)) fail(409, 'Selle nimega kasutaja on juba olemas: logi sisse või vali teine nimi (nt koos perekonnanimega).');
            foreach ($users as $user) if (fold((string)($user['contact'] ?? '')) === fold($email)) fail(409, 'Selle e-postiga konto on juba olemas: logi sisse.');
            $requests = load_requests($dir);
            if (find_request($requests, $name) !== null || find_request($requests, $email) !== null) reply(200, ['ok' => true, 'already' => true, 'mailed' => false]);
            $requests[] = ['id' => bin2hex(random_bytes(8)), 'name' => $name, 'email' => $email, 'created' => time(), 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? ''),
                'source' => ($body['source'] ?? '') === 'windows' ? 'windows' : 'veeb', 'computer' => clean_name($body['computer'] ?? '')];
            save_requests($dir, $requests);
            flock($lock, LOCK_UN);
            $mailed = notify_admins($settings, $users, 'Lehemeister: ' . $name . ' ootab konto kinnitust',
                "Tere!\n\n" . $name . " (" . $email . ") taotles Lehemeistri kontot.\n\nKinnita või keeldu: " . (base_url($settings) !== '' ? base_url($settings) . '?haldus' : base_url_text($settings)) . "\n(Haldus -> Kasutajad -> Ootavad kinnitust, või Windowsi programmis kasutaja nupp.)\n");
            reply(200, ['ok' => true, 'already' => false, 'mailed' => $mailed]);

        case 'requests':
            require_admin($dir);
            reply(200, ['ok' => true, 'requests' => array_map('public_request', load_requests($dir))]);

        case 'request_approve':
        case 'request_reject':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $id = (string)($body['id'] ?? '');
            $lock = auth_lock($dir);
            $requests = load_requests($dir);
            $index = null;
            foreach ($requests as $i => $request) if ((string)($request['id'] ?? '') === $id) $index = $i;
            if ($index === null) fail(404, 'Taotlust ei ole (juba kinnitatud või tagasi lükatud).');
            $request = $requests[$index];
            array_splice($requests, $index, 1);
            if ($action === 'request_reject') {
                save_requests($dir, $requests);
                mirror_queue($dir, ['op' => 'request_done', 'id' => $id]);
                audit($dir, $admin, 'Konto taotlus tagasi lükatud: ' . (string)$request['name']);
                reply(200, ['ok' => true]);
            }
            $users = load_users($dir);
            if (login_taken($users, (string)$request['name'])) fail(409, 'Selle nimega kasutaja on vahepeal lisatud.');
            $hidden = team_hidden($body, $dir) ?? (is_array($body['hidden'] ?? null) ? array_values(array_intersect(FEATURES, array_map('strval', $body['hidden']))) : []);
            $users[] = ['email' => (string)$request['name'], 'name' => (string)$request['name'], 'contact' => (string)$request['email'], 'role' => 'user', 'active' => true,
                'hash' => '', 'hidden' => $hidden, 'team' => clean_team($body['team'] ?? ''), 'created' => time(), 'last_login' => 0];
            save_users($dir, $users);
            save_requests($dir, $requests);
            mirror_queue($dir, ['op' => 'request_done', 'id' => $id]);
            flock($lock, LOCK_UN);
            audit($dir, $admin, 'Konto taotlus kinnitatud: ' . (string)$request['name']);
            $mailed = false;
            if (mail_configured($settings)) {
                $mailed = smtp_send($settings['smtp'], (string)$request['email'], 'Lehemeister: konto on kinnitatud',
                    "Tere, " . $request['name'] . "!\n\nSinu Lehemeistri konto on kinnitatud. Logi sisse oma nimega (" . $request['name'] . "):\n\n" . base_url_text(work_settings($dir, $settings)) .
                    "\n\nWindowsi programmis sama nimega.\n") === null;
            }
            reply(200, ['ok' => true, 'user' => public_user(end($users)), 'mailed' => $mailed]);

        case 'setup':
            require_post_header();
            if (!$local) fail(403, 'Esimese administraatori saab luua ainult kohtvõrgust.');
            $body = json_body();
            $email = clean_email($body['email'] ?? '');
            $password = check_password($body['password'] ?? '');
            // 1.29.0: esimene administraator on omanik. Kui paketis on omaniku võti, siis ainult võtme allkirjaga (muidu saaks
            // tühjas paigalduses omaniku konto teha igaüks kohtvõrgust).
            if (!is_owner_email($email)) fail(403, 'Esimese administraatori konto saab luua ainult omanik.');
            if (count(load_users($dir)) > 0) fail(409, 'Administraator on juba olemas: logi sisse.');
            if (owner_public_key() !== '') require_owner_proof($dir, $body, 'setup');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            if (count($users) > 0) fail(409, 'Administraator on juba olemas: logi sisse.');
            $users[] = ['email' => OWNER_EMAIL, 'name' => clean_name($body['name'] ?? ''), 'role' => 'admin', 'active' => true,
                'hash' => password_hash($password, PASSWORD_DEFAULT), 'created' => time(), 'last_login' => time()];
            save_users($dir, $users);
            audit($dir, end($users), 'Omaniku konto loodud (esimene käivitus)');
            start_session($dir, end($users), $body);
            reply(200, ['ok' => true, 'user' => public_user(end($users))]);

        // 1.29.0: omaniku võti. Väljakutse saab küsida sisselogimata (taastamine); allkirja saab anda ainult võtme omanik.
        case 'owner_challenge':
            require_post_header();
            if (owner_public_key() === '') fail(409, 'Omaniku võti ei ole sellesse paketti sisse ehitatud.');
            $body = json_body();
            $purpose = ($body['purpose'] ?? '') === 'setup' ? 'setup' : 'recover';
            $keys = ['c:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
            if (locked_out($dir, $keys)) fail(429, 'Liiga palju katseid. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
            record_failure($dir, $keys);
            $lock = auth_lock($dir);
            reply(200, ['ok' => true, 'challenge' => owner_challenge_new($dir, $purpose), 'minutes' => OWNER_CHALLENGE_MINUTES]);

        case 'owner_recover':
            // Omanik taastab ligipääsu oma võtmega: konto saab uue parooli (kui kontot ei ole, luuakse see), teised seansid lõpevad.
            require_post_header();
            $body = json_body();
            $password = check_password($body['password'] ?? '');
            $lock = auth_lock($dir);
            require_owner_proof($dir, $body, 'recover');
            $users = load_users($dir);
            $index = find_user($users, OWNER_EMAIL);
            $name = clean_name($body['name'] ?? '');
            if ($index === null) {
                $users[] = ['email' => OWNER_EMAIL, 'name' => $name, 'role' => 'admin', 'active' => true,
                    'hash' => password_hash($password, PASSWORD_DEFAULT), 'created' => time(), 'last_login' => time()];
                $index = count($users) - 1;
            } else {
                $users[$index]['hash'] = password_hash($password, PASSWORD_DEFAULT);
                $users[$index]['role'] = 'admin';
                $users[$index]['active'] = true;
                $users[$index]['last_login'] = time();
                end_sessions_of($dir, OWNER_EMAIL);
            }
            save_users($dir, $users);
            save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => !is_owner_email((string)($i['email'] ?? '')))));
            clear_failures($dir, ['e:' . OWNER_EMAIL]);
            audit($dir, $users[$index], 'Omaniku ligipääs taastatud omaniku võtmega');
            start_session($dir, $users[$index], $body);
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'login':
            require_post_header();
            $body = json_body();
            // Nimi või e-post. Tavakasutaja (roll user) logib kohtvõrgust sisse ainult nimega, parooli pole vaja (kasutaja otsus
            // 15.12.2026); administraator alati parooliga. Väljastpoolt kohtvõrku ainult parooliga.
            $login = clean_key($body['email'] ?? '');
            $password = (string)($body['password'] ?? '');
            $keys = ['e:' . fold($login), 'i:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
            if (locked_out($dir, $keys)) fail(429, 'Liiga palju valesid katseid. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            // E-post + nimi (kasutaja soov 15.12.2026, Windowsi sisselogimine): tavakasutaja kohtvõrgust, parooli ei küsita.
            // Kasutaja leitakse e-posti järgi (konto võti või taotluse kontakt), nimi peab klappima. Administraator → „Admin“ parooliga.
            $pairName = clean_name($body['name'] ?? '');
            if ($pairName !== '' && $password === '' && strpos($login, '@') !== false) {
                $index = null;
                foreach ($users as $i => $candidate) {
                    if (fold((string)($candidate['email'] ?? '')) === fold($login) || fold((string)($candidate['contact'] ?? '')) === fold($login)) { $index = $i; break; }
                }
                if ($index === null && find_request(load_requests($dir), $login) !== null) fail(403, 'Sinu konto ootab administraatori kinnitust. Proovi pärast kinnitamist uuesti.');
                if ($index === null) { record_failure($dir, $keys); fail(401, 'Selle e-postiga kasutajat ei ole. Taotle kontot või küsi administraatorilt kutset.'); }
                if (!($users[$index]['active'] ?? true)) fail(403, 'Konto on välja lülitatud. Pöördu administraatori poole.');
                if (($users[$index]['role'] ?? 'user') === 'admin') fail(403, 'See on administraatori konto: vajuta üleval „Admin“ ja logi sisse parooliga.');
                // 1.13.32: parooliga konto (kutsega kasutaja) ei saa sisse ainult e-posti ja nimega. Sama teade mis allpool parooli nõudmisel;
                // katset ei loeta valeks parooliks (Windowsi programm proovib käivitamisel salvestatud e-posti ja nimega ise).
                if ((string)($users[$index]['hash'] ?? '') !== '') fail(401, 'Sellel kontol on parool: sisesta parool.');
                if (!$local) fail(403, 'Väljastpoolt kohtvõrku saab sisse ainult parooliga.');
                $stored = (string)($users[$index]['name'] ?? '');
                if ($stored !== '' && fold($stored) !== fold($pairName)) { record_failure($dir, $keys); fail(401, 'Nimi ei klapi selle e-postiga. Kirjuta nimi nii, nagu administraator selle kutses/kinnituses sisestas.'); }
                if ($stored === '') $users[$index]['name'] = $pairName;
                require_login_pin($dir, $users[$index], $body, $settings, $lock);
                start_session($dir, $users[$index], $body);
                $users[$index]['last_login'] = time();
                save_users($dir, $users);
                reply(200, ['ok' => true, 'user' => public_user($users[$index])]);
            }
            $index = find_login($users, $login);
            if ($index === null && find_request(load_requests($dir), $login) !== null) fail(403, 'Sinu konto ootab administraatori kinnitust. Proovi pärast kinnitamist uuesti.');
            if ($index === null || !($users[$index]['active'] ?? true)) {
                record_failure($dir, $keys);
                fail(401, $index === null ? 'Sellist kasutajat ei ole. Taotle kontot (nimi ja e-post) või küsi administraatorilt.' : 'Konto on välja lülitatud. Pöördu administraatori poole.');
            }
            $hash = (string)($users[$index]['hash'] ?? '');
            $isAdmin = ($users[$index]['role'] ?? 'user') === 'admin';
            // Parooliga konto (admin, kutsega kasutaja) nõuab alati parooli; ainult räsita tavakasutaja logib kohtvõrgust nimega.
            $accountKeys = ['e:' . fold((string)$users[$index]['email']), 'i:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
            if ($hash !== '' && locked_out($dir, $accountKeys)) fail(429, 'Liiga palju valesid katseid. Proovi ' . LOCK_MINUTES . ' minuti pärast uuesti.');
            if ($isAdmin || !$local || $hash !== '') {
                if ($hash === '') fail(403, $isAdmin ? 'Administraatoril peab olema parool: palu teiselt administraatorilt parooli link.' : 'Väljastpoolt kohtvõrku saab sisse ainult parooliga kasutaja.');
                if (!password_verify($password, $hash)) {
                    record_failure($dir, $accountKeys);
                    // 1.29.0: iga vale parool administraatori kontole läheb turvalogisse (tühja parooli ei loeta: see on vale vaade, mitte katse).
                    // Ridade arvu piirab lukk: kuni MAX_FAILURES katset LOCK_MINUTES minuti kohta aadressilt.
                    if ($isAdmin && $password !== '') audit($dir, null, 'Vale parool administraatori kontole ' . (string)$users[$index]['email']);
                    if (just_locked($dir, $accountKeys)) audit($dir, null, MAX_FAILURES . ' valet parooli kontole ' . (string)$users[$index]['email'] . ' – lukus ' . LOCK_MINUTES . ' minutit');
                    fail(401, $password === '' ? ($isAdmin ? 'Administraator: sisesta parool.' : 'Sellel kontol on parool: sisesta parool.') : 'Vale parool.');
                }
                if (password_needs_rehash($hash, PASSWORD_DEFAULT)) $users[$index]['hash'] = password_hash($password, PASSWORD_DEFAULT);
            }
            if ($hash === '') require_login_pin($dir, $users[$index], $body, $settings, $lock);
            // Paroolita sisselogimine ei nulli IP loendurit (muidu saaks paroolikatseid vahepeal lähtestada).
            if ($hash !== '') clear_failures($dir, $accountKeys);
            $users[$index]['last_login'] = time();
            start_session($dir, $users[$index], $body);
            save_users($dir, $users);
            // Windowsi programm saadab seadme tunnuse (device_id); brauser saadab ainult nime "Brauser".
            if ($isAdmin) audit($dir, $users[$index], 'Administraator logis sisse (' . ((string)($body['device_id'] ?? '') !== ''
                ? rtrim('Windowsi programm, ' . clean_name($body['device_name'] ?? ''), ', ') : 'brauser') . ')');
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'device_bind':
            // 1.13.89: uuendatud Windowsi programm seob kehtiva seansi selle arvutiga; e-posti, nime ega parooli uuesti ei küsita.
            require_post_header();
            $body = json_body();
            if ((string)($body['device_id'] ?? '') === '') fail(400, 'Seadme tunnus puudub.');
            $user = require_user($dir);
            $lock = auth_lock($dir);
            start_session($dir, $user, $body);
            reply(200, ['ok' => true, 'user' => public_user($user)]);

        case 'logout':
            require_post_header();
            $lock = session_lock($dir);
            $token = (string)($_COOKIE[SESSION_COOKIE] ?? '');
            $session = read_current_session($dir);
            if (!empty($session['device']) && empty($session['revoked'])) revoke_sessions($dir, $session['email'], $session['device'], null, (string)($session['client'] ?? $session['device']));
            if (preg_match('/^[a-f0-9]{64}$/D', $token)) @unlink(session_file($dir, $token));
            fclose($lock);
            set_session_cookie('', time() - 3600);
            reply(200, ['ok' => true]);

        case 'invite_info':
            $invites = load_invites($dir);
            $index = find_invite($invites, (string)($_GET['t'] ?? ''));
            if ($index !== null && !owner_invite_valid(load_users($dir), $invites[$index])) $index = null;
            if ($index === null) fail(404, 'Link on aegunud või juba kasutatud. Küsi administraatorilt uus.');
            reply(200, ['ok' => true, 'email' => $invites[$index]['email'], 'name' => $invites[$index]['name'] ?? '', 'kind' => $invites[$index]['kind'] ?? 'invite']);

        case 'accept':
            require_post_header();
            $body = json_body();
            $password = check_password($body['password'] ?? '');
            $lock = auth_lock($dir);
            $invites = load_invites($dir);
            $index = find_invite($invites, (string)($body['token'] ?? ''));
            if ($index === null) fail(404, 'Link on aegunud või juba kasutatud. Küsi administraatorilt uus.');
            $invite = $invites[$index];
            $users = load_users($dir);
            // 1.29.0: administraatori konto annab ainult omaniku tehtud link või konto enda e-postile saadetud parooli link.
            if (!owner_invite_valid($users, $invite)) {
                array_splice($invites, $index, 1);
                save_invites($dir, $invites);
                audit($dir, null, 'Keelatud: administraatori link, mida ei teinud omanik – ' . (string)$invite['email']);
                fail(404, 'Link on aegunud või juba kasutatud. Küsi administraatorilt uus.');
            }
            $existing = find_user($users, $invite['email']);
            $name = clean_name($body['name'] ?? ($invite['name'] ?? ''));
            if ($existing === null) {
                $users[] = ['email' => $invite['email'], 'name' => $name, 'role' => ($invite['role'] ?? 'user') === 'admin' ? 'admin' : 'user', 'active' => true,
                    'hash' => password_hash($password, PASSWORD_DEFAULT), 'created' => time(), 'last_login' => time()];
                $existing = count($users) - 1;
            } else {
                $users[$existing]['hash'] = password_hash($password, PASSWORD_DEFAULT);
                $users[$existing]['last_login'] = time();
                if ($name !== '') $users[$existing]['name'] = $name;
            }
            if (!($users[$existing]['active'] ?? true)) fail(403, 'Konto on välja lülitatud. Pöördu administraatori poole.');
            start_session($dir, $users[$existing], $body, true);
            save_users($dir, $users);
            array_splice($invites, $index, 1);
            save_invites($dir, $invites);
            // Peaserveris kasutatud link ei kehti enam ka töö NAS-is.
            mirror_queue($dir, ['op' => 'invite_delete', 'email' => (string)$invite['email']]);
            clear_failures($dir, ['e:' . $invite['email']]);
            audit($dir, $users[$existing], (($invite['kind'] ?? 'invite') === 'reset' ? 'Uus parool pandud lingiga' : 'Konto loodud kutsega')
                . (($users[$existing]['role'] ?? 'user') === 'admin' ? ' (administraator)' : ''));
            reply(200, ['ok' => true, 'user' => public_user($users[$existing])]);

        case 'forgot':
            // Vastus on alati sama (ei reeda, kas aadress on kasutaja). Kiri läheb ainult siis, kui SMTP on seadistatud.
            require_post_header();
            $body = json_body();
            $email = clean_email($body['email'] ?? '');
            $keys = ['f:' . $email, 'f:' . ($_SERVER['REMOTE_ADDR'] ?? '')];
            // 1.13.32: lingi aadress peab olema teada enne, kui kasutajat otsitakse (vastus ei sõltu sellest, kas aadress on kasutaja).
            if (mail_configured($settings) && base_url($settings) === '') fail(409, NO_BASE_URL);
            if (!locked_out($dir, $keys) && mail_configured($settings)) {
                record_failure($dir, $keys);
                $lock = auth_lock($dir);
                $users = load_users($dir);
                $index = find_user($users, $email);
                // 1.29.0: link läheb ainult konto enda aadressile (taasteaadresse enam ei ole).
                if ($index !== null && ($users[$index]['active'] ?? true)) {
                    $invite = create_invite($dir, $settings, $email, '', $users[$index]['role'] ?? 'user', 'parooli taastamine');
                    invite_mail($settings, $email, $invite['link'], 'reset', '');
                    if (($users[$index]['role'] ?? 'user') === 'admin') audit($dir, null, 'Parooli link saadetud administraatori aadressile ' . $email);
                } elseif ($index === null && is_owner_email($email) && count($users) > 0) {
                    // Omaniku kontot veel ei ole (nt vana paigaldus teise aadressiga): omanik saab selle luua lingiga oma aadressile.
                    $invite = create_invite($dir, $settings, OWNER_EMAIL, '', 'admin', 'omaniku taastamine');
                    invite_mail($settings, OWNER_EMAIL, $invite['link'], 'invite', 'Lehemeister');
                    audit($dir, null, 'Omaniku konto loomise link saadetud aadressile ' . OWNER_EMAIL);
                }
            }
            reply(200, ['ok' => true, 'mail' => mail_configured($settings)]);

        case 'change_password':
            require_post_header();
            $user = require_user($dir);
            $body = json_body();
            $new = check_password($body['new'] ?? '');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $user['email']);
            if (!password_verify((string)($body['old'] ?? ''), (string)($users[$index]['hash'] ?? ''))) fail(400, 'Praegune parool on vale.');
            $users[$index]['hash'] = password_hash($new, PASSWORD_DEFAULT);
            save_users($dir, $users);
            end_sessions_of($dir, $user['email'], (string)($_COOKIE[SESSION_COOKIE] ?? ''));
            audit($dir, $user, 'Parool muudetud');
            reply(200, ['ok' => true]);

        case 'users':
            require_admin($dir);
            $invites = array_map(fn($i) => ['email' => $i['email'], 'name' => $i['name'] ?? '', 'role' => $i['role'] ?? 'user', 'kind' => $i['kind'] ?? 'invite',
                'created' => $i['created'] ?? 0, 'expires' => $i['expires'] ?? 0], load_invites($dir));
            $users = [];
            $lock = session_lock($dir);
            foreach (load_users($dir) as $user) {
                $users[] = public_user($user) + ['devices' => array_map(fn($d) => array_diff_key($d, ['clients' => 1, 'ips' => 1]), array_values(active_devices($dir, $user['email'])))];
            }
            fclose($lock);
            reply(200, ['ok' => true, 'users' => $users, 'invites' => $invites, 'groups' => known_groups()]);

        case 'device_revoke':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $device = (string)($body['device'] ?? '');
            if (!preg_match('/^[a-f0-9]{64}$/D', $device)) fail(400, 'Vigane seadme tunnus.');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, clean_key($body['email'] ?? ''));
            if ($index === null) fail(404, 'Kasutajat ei ole.');
            require_manage($dir, $admin, $users[$index], 'seadmekoha vabastamine');
            $seatLock = session_lock($dir);
            $label = (string)(active_devices($dir, (string)$users[$index]['email'])[$device]['name'] ?? '');
            // Vabastatud arvuti on edaspidi jälle uus (küsib koodi, kui see on sees).
            $clients = active_devices($dir, (string)$users[$index]['email'])[$device]['clients'] ?? [];
            revoke_sessions($dir, $users[$index]['email'], $device);
            fclose($seatLock);
            $users[$index]['trusted'] = array_values(array_diff($users[$index]['trusted'] ?? [], $clients, [$device]));
            save_users($dir, $users);
            mirror_queue($dir, ['op' => 'revoke', 'email' => (string)$users[$index]['email'], 'device' => $device]);
            audit($dir, $admin, 'Seadmekoht vabastatud: ' . (string)$users[$index]['email'] . ($label !== '' ? ', ' . $label : ''));
            reply(200, ['ok' => true]);

        case 'invite':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_email($body['email'] ?? '');
            $role = ($body['role'] ?? 'user') === 'admin' ? 'admin' : 'user';
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index !== null && !($users[$index]['active'] ?? true)) fail(409, 'Konto on välja lülitatud: lülita see enne sisse.');
            // 1.29.0: administraatori kutse ja administraatori parooli link on ainult omaniku teha; omaniku konto luuakse taastamisega.
            $targetAdmin = $index !== null ? ($users[$index]['role'] ?? 'user') === 'admin' : $role === 'admin';
            if (($targetAdmin || is_owner_email($email)) && !is_owner($admin)) {
                audit($dir, $admin, 'Keelatud: administraatori kutse või parooli link – ' . $email);
                fail(403, 'Administraatori kutse ja parooli lingi saab teha ainult omanik.');
            }
            if (is_owner_email($email) && $index === null) fail(409, 'Omaniku konto luuakse taastamisega, mitte kutsega.');
            // Peaserveris tehtud link avab töö NAS-i (inimesed on seal); omaniku enda link jääb siia.
            $invite = create_invite($dir, is_owner_email($email) ? $settings : work_settings($dir, $settings), $email, clean_name($body['name'] ?? ''), $role, $admin['email']);
            if (!is_owner_email($email)) foreach (load_invites($dir) as $row) if (($row['email'] ?? '') === $email) mirror_queue($dir, ['op' => 'invite', 'invite' => $row]);
            flock($lock, LOCK_UN);
            audit($dir, $admin, ($invite['kind'] === 'reset' ? 'Parooli link tehtud: ' : 'Kutse tehtud: ') . $email . ($targetAdmin ? ' (administraator)' : ''));
            $by = trim(($admin['name'] ?? '') !== '' ? $admin['name'] : $admin['email']);
            $mail = ($body['send'] ?? true) ? invite_mail($settings, $email, $invite['link'], $invite['kind'], $by) : ['mailed' => false, 'mail_error' => null];
            reply(200, ['ok' => true, 'link' => $invite['link'], 'kind' => $invite['kind']] + $mail);

        case 'user_add':
            // Rühmad (kasutaja soov 15.12.2026): Kasutajad = nimi + e-post (logib sisse e-posti ja nimega, parooli pole);
            // Administraatorid = nimi + e-post + parool (admin paneb parooli ise, kutset pole vaja). E-postita = vana viis (ainult nimi).
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $name = clean_key($body['name'] ?? '');
            $role = ($body['role'] ?? 'user') === 'admin' ? 'admin' : 'user';
            $rawEmail = trim((string)($body['email'] ?? ''));
            if ($role === 'admin' && $rawEmail === '') fail(400, 'Administraatoril on vaja e-posti ja parooli.');
            $email = $rawEmail === '' ? '' : clean_email($rawEmail);
            // 1.29.0: administraatori lisab ainult omanik; omaniku aadressiga kontot nii ei tehta.
            if ($role === 'admin' && !is_owner($admin)) {
                audit($dir, $admin, 'Keelatud: administraatori lisamine – ' . $email);
                fail(403, 'Administraatori saab lisada ainult omanik.');
            }
            if (is_owner_email($email) || is_owner_email($name)) fail(409, 'See aadress on omaniku oma.');
            $hash = '';
            if ($role === 'admin') $hash = password_hash(check_password($body['password'] ?? ''), PASSWORD_DEFAULT);
            $lock = auth_lock($dir);
            $hidden = team_hidden($body, $dir);
            $users = load_users($dir);
            if ($email !== '') {
                foreach ($users as $other) {
                    if (fold((string)($other['email'] ?? '')) === $email || fold((string)($other['contact'] ?? '')) === $email) fail(409, 'Selle e-postiga kasutaja on juba olemas.');
                }
                $users[] = ['email' => $email, 'name' => $name, 'role' => $role, 'active' => true, 'hash' => $hash, 'created' => time(), 'last_login' => 0,
                    'team' => clean_team($body['team'] ?? '')];
            } else {
                if (login_taken($users, $name)) fail(409, 'Selle nimega kasutaja on juba olemas.');
                $users[] = ['email' => $name, 'name' => $name, 'role' => 'user', 'active' => true, 'hash' => '', 'created' => time(), 'last_login' => 0,
                    'team' => clean_team($body['team'] ?? '')];
            }
            if ($hidden !== null) $users[array_key_last($users)]['hidden'] = $hidden;
            save_users($dir, $users);
            audit($dir, $admin, 'Kasutaja lisatud: ' . (string)end($users)['email'] . ($role === 'admin' ? ' (administraator)' : ''));
            reply(200, ['ok' => true, 'user' => public_user(end($users))]);

        case 'user_features':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index === null) fail(404, 'Sellist kasutajat ei ole.');
            require_manage($dir, $admin, $users[$index], 'tööülesannete muutmine');
            $hidden = merge_hidden($body, own_hidden($users[$index]));
            $all = array_unique(array_merge(hidden_features($settings), $hidden));
            if (count(array_intersect(FEATURES, $all)) === count(FEATURES)) fail(400, 'Vähemalt üks tööülesanne peab kasutajale jääma.');
            $users[$index]['hidden'] = $hidden;
            save_users($dir, $users);
            audit($dir, $admin, 'Tööülesanded muudetud: ' . (string)$users[$index]['email']);
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'user_pin':
            // 1.32.0: administraator annab koodi ise (kiri ei tule kohale või kontol ei ole e-posti). Kehtib ühe korra, 24 tundi.
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, clean_key($body['email'] ?? ''));
            if ($index === null) fail(404, 'Sellist kasutajat ei ole.');
            require_manage($dir, $admin, $users[$index], 'sisselogimise koodi andmine');
            if (($users[$index]['role'] ?? 'user') === 'admin' || (string)($users[$index]['hash'] ?? '') !== '') fail(400, 'Kood on ainult paroolita kontole.');
            $key = fold((string)$users[$index]['email']) . '|admin';
            $pin = pin_create($dir, $key, 24 * 60);
            mirror_queue($dir, ['op' => 'pin', 'key' => $key, 'entry' => read_json($dir . '/pins.json', [])[$key] ?? []]);
            audit($dir, $admin, 'Sisselogimise kood antud: ' . (string)$users[$index]['email']);
            reply(200, ['ok' => true, 'pin' => $pin]);

        case 'user_operators':
            // 1.13.93 (kasutaja 22.12.2026): konto all töötajad, kes valivad sõnumi saatmisel oma nime.
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index === null) fail(404, 'Sellist kasutajat ei ole.');
            require_manage($dir, $admin, $users[$index], 'konto töötajate muutmine');
            $users[$index]['operators'] = operator_list($body['operators'] ?? []);
            save_users($dir, $users);
            audit($dir, $admin, 'Konto töötajad muudetud: ' . (string)$users[$index]['email']);
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'user_chat_only':
            // 1.19.0: „Näita ainult vestlusi“ – sellel kasutajal avaneb Lehemeister (Windows ja veeb) ainult vestlustega.
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index === null) fail(404, 'Sellist kasutajat ei ole.');
            require_manage($dir, $admin, $users[$index], 'ainult vestluste vaate muutmine');
            if (!empty($body['on'])) {
                if (($users[$index]['role'] ?? 'user') === 'admin') fail(400, 'Administraatorile ei saa ainult vestluste vaadet määrata: tal peab jääma Haldus.');
                if (in_array('chat', hidden_features($settings), true)) fail(400, 'Vestlused on kõigile välja lülitatud (Haldus → Seaded → Nähtavad tööülesanded). Lülita need enne sisse.');
                $users[$index]['chat_only'] = true;
            } else {
                unset($users[$index]['chat_only']);
            }
            save_users($dir, $users);
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'group_save':
            // Uus rühm või olemasoleva muutmine; members (kui on) = kõik selle rühma liikmed.
            // 1.38.0: feature + on = lülitab olemasoleval rühmal ühe tööülesande; olemasoleva rühma puhul jääb kõik, mida päringus ei ole
            // (tööülesanded, liikmed), nii nagu serveris praegu on – teise administraatori samaaegset muudatust ei kirjutata üle.
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $key = is_string($body['key'] ?? null) ? $body['key'] : '';
            $single = is_string($body['feature'] ?? null) ? $body['feature'] : null;
            if ($single !== null && ($key === '' || !in_array($single, FEATURES, true))) fail(400, 'Sellist rühma või tööülesannet ei ole.');
            // 1.16.0: vana veebileht ei tunne uut tööülesannet (chat, order, sketch) ega saada seda; "known" puudub.
            $known = is_array($body['known'] ?? null) ? array_filter($body['known'], 'is_string') : array_values(array_diff(FEATURES, ['chat', 'sketch']));
            $lock = auth_lock($dir);
            $settings = load_settings($dir);
            $groups = load_groups($settings);
            $index = null;
            foreach ($groups as $i => $group) if ($key !== '' && $group['key'] === $key) $index = $i;
            if ($key !== '' && $index === null) fail(404, 'Rühma ei ole (keegi kustutas selle vahepeal).');
            $old = $index === null ? null : $groups[$index];
            if ($single !== null) {
                [$name, $one, $color] = [$old['name'], $old['one'], $old['color']];
                $features = array_diff($old['features'], [$single]);
                if ((bool)($body['on'] ?? false)) $features[] = $single;
            } else {
                $name = clean_name($body['name'] ?? '');
                $one = clean_name($body['one'] ?? '');
                if (char_count($name) < 2 || char_count($name) > 60 || char_count($one) > 60) fail(400, 'Rühma nimi peab olema 2–60 märki.');
                if (preg_match('/[<>"]/', $name . $one)) fail(400, 'Nimes ei tohi olla märke < > ".');
                foreach ($groups as $i => $group) if ($i !== $index && fold($group['name']) === fold($name)) fail(409, 'Sellise nimega rühm on juba olemas.');
                $color = is_string($body['color'] ?? null) && preg_match('/^#[0-9a-fA-F]{6}$/D', $body['color']) === 1 ? strtolower($body['color']) : '#5b7a99';
                if (is_array($body['features'] ?? null)) {
                    $features = array_filter($body['features'], 'is_string');
                    // Kliendile tundmatu tööülesanne jääb rühmal nagu oli (uuel rühmal sisse).
                    foreach (array_diff(FEATURES, $known) as $unknown)
                        if ($old === null || in_array($unknown, $old['features'], true)) $features[] = $unknown;
                } else {
                    $features = $old === null ? [] : $old['features'];
                }
            }
            $features = array_values(array_intersect(FEATURES, $features));
            // Nime ja värvi saab muuta ka siis, kui rühma tööülesanded on praegu kõigile peidetud.
            if (($old === null || $features !== $old['features']) && count(array_diff(array_intersect($features, $known), hidden_features($settings))) === 0)
                fail(400, 'Vali rühmale vähemalt üks tööülesanne, mis ei ole Seadetes kõigile peidetud.');
            if ($index === null && count($groups) >= MAX_GROUPS) fail(409, 'Rühmi saab olla kuni ' . MAX_GROUPS . '.');
            $oldHidden = $old === null ? null : group_hidden($old);
            if ($index === null) $key = 'g' . bin2hex(random_bytes(5));
            $group = ['key' => $key, 'name' => $name, 'one' => $one !== '' ? $one : $name, 'color' => $color, 'features' => $features];
            if ($index === null) $groups[] = $group; else $groups[$index] = $group;
            $newHidden = group_hidden($group);
            $all = ($body['apply'] ?? 'follow') === 'all';
            $members = is_array($body['members'] ?? null) ? array_map('fold', array_filter($body['members'], 'is_string')) : null;
            $users = load_users($dir);
            $before = $users;
            $kept = 0;
            $locked = 0;
            // 1.38.0: "tööülesanded nagu rühmal" võrreldakse ainult tööülesannetes, mida klient tunneb. Haldus ei tunne tööülesannet
            // "service": rühma tõstetud inimesel oli see teisiti kui rühmal ja rühma muudatus ei jõudnud temani.
            $seen = fn(array $hidden): array => array_values(array_intersect($hidden, $known));
            foreach ($users as $i => $user) {
                $was = $old !== null && ($user['team'] ?? '') === $key;
                $is = $members === null ? $was : in_array(fold((string)$user['email']), $members, true);
                // 1.29.0: omaniku ja teise administraatori kontot rühma kaudu ei muudeta.
                if (!may_manage($admin, $user)) {
                    if ($was && $oldHidden !== $newHidden) $locked++;
                    continue;
                }
                if ($is && !$was) {
                    $users[$i]['team'] = $key;
                    $users[$i]['hidden'] = $newHidden;
                } elseif (!$is && $was) {
                    $users[$i]['team'] = '';
                } elseif ($is && $oldHidden !== $newHidden) {
                    // Kellele on tööülesanded eraldi valitud, sellel jäävad need alles (kui ei paluta kõigile panna).
                    if ($all || $seen(own_hidden($user)) === $seen($oldHidden)) $users[$i]['hidden'] = $newHidden;
                    elseif ($seen(own_hidden($user)) !== $seen($newHidden)) $kept++;
                } elseif ($is && $all) {
                    $users[$i]['hidden'] = $newHidden;
                }
            }
            $settings['groups'] = $groups;
            write_json($dir . '/settings.json', $settings);
            if ($users !== $before) save_users($dir, $users);
            audit($dir, $admin, $old === null ? 'Rühm lisatud: ' . $name : ($single === null ? 'Rühm muudetud: ' . $name
                : 'Rühma tööülesanne ' . ((bool)($body['on'] ?? false) ? 'sisse: ' : 'välja: ') . $name . ' – ' . (FEATURE_NAMES[$single] ?? $single)));
            reply(200, ['ok' => true, 'key' => $key, 'kept' => $kept, 'locked' => $locked, 'groups' => $groups]);

        case 'group_delete':
            // Liikmed jäävad alles (rühm määramata, tööülesanded samad).
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $key = is_string($body['key'] ?? null) ? $body['key'] : '';
            $lock = auth_lock($dir);
            $settings = load_settings($dir);
            $groups = array_values(array_filter(load_groups($settings), fn($g) => $g['key'] !== $key));
            $users = load_users($dir);
            $changed = false;
            foreach ($users as $i => $user) {
                if ($key === '' || ($user['team'] ?? '') !== $key) continue;
                $users[$i]['team'] = '';
                $changed = true;
            }
            if ($changed) save_users($dir, $users);
            $settings['groups'] = $groups;
            write_json($dir . '/settings.json', $settings);
            audit($dir, $admin, 'Rühm kustutatud: ' . $key);
            reply(200, ['ok' => true, 'groups' => $groups]);

        case 'invite_delete':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            $lock = auth_lock($dir);
            save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => ($i['email'] ?? '') !== $email)));
            mirror_queue($dir, ['op' => 'invite_delete', 'email' => $email]);
            audit($dir, $admin, 'Kutse või parooli link tühistatud: ' . $email);
            reply(200, ['ok' => true]);

        case 'user_update':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index === null) fail(404, 'Kasutajat ei ole.');
            $email = (string)$users[$index]['email'];
            $wasAdmin = seat_limit($users[$index]) === 0;
            // 1.29.0: omaniku kontot muudab ainult omanik, teist administraatorit ainult omanik; administraatori õiguse annab ja
            // võtab ainult omanik. Omaniku roll, aadress ja „aktiivne“ on kindlad.
            require_manage($dir, $admin, $users[$index], 'konto muutmine');
            $before = $users[$index];
            if (array_key_exists('role', $body) && ($body['role'] === 'admin') !== $wasAdmin && !is_owner($admin)) {
                audit($dir, $admin, 'Keelatud: administraatori õiguse muutmine – ' . $email);
                fail(403, 'Administraatori õiguse saab anda ja ära võtta ainult omanik.');
            }
            if (is_owner($users[$index])) {
                if ((array_key_exists('role', $body) && $body['role'] !== 'admin') || (array_key_exists('active', $body) && !(bool)$body['active']))
                    fail(400, 'Omaniku kontot ei saa välja lülitada ega tavakasutajaks muuta.');
                if (array_key_exists('new_email', $body) && !is_owner_email(trim((string)$body['new_email'])))
                    fail(400, 'Omaniku e-post on programmi sisse ehitatud ja seda ei saa muuta.');
            }
            if (array_key_exists('seat_limit', $body)) {
                $limit = filter_var($body['seat_limit'], FILTER_VALIDATE_INT, ['options' => ['min_range' => 1]]);
                if ($limit === false) fail(400, 'Seadmekohti peab olema vähemalt üks.');
                $seatLock = session_lock($dir);
                $used = count(active_devices($dir, $email));
                fclose($seatLock);
                if (!$wasAdmin && $limit < $used) fail(409, 'Vabasta enne vähendamist liigsed seadmekohad.');
                $users[$index]['seat_limit'] = $limit;
            }
            if (array_key_exists('role', $body) && $body['role'] === 'admin' && (string)($users[$index]['hash'] ?? '') === '')
                fail(409, 'Administraatoril peab olema parool: lisa administraator e-postiga (kutse), siis paneb ta ise parooli.');
            if (array_key_exists('role', $body)) $users[$index]['role'] = $body['role'] === 'admin' ? 'admin' : 'user';
            if (array_key_exists('active', $body)) $users[$index]['active'] = (bool)$body['active'];
            if (array_key_exists('team', $body)) {
                $hidden = team_hidden($body, $dir);
                $users[$index]['team'] = clean_team($body['team']);
                if ($hidden !== null) {
                    if (own_hidden($users[$index]) !== $hidden) audit($dir, $admin, 'Tööülesanded nagu rühmal: ' . $email);
                    $users[$index]['hidden'] = $hidden;
                }
            }
            // 1.13.65 (kasutaja 21.12.2026: "siin võiks saada muuta nime ja kõike muud"): nimi ja e-post. Nimi on paroolita kasutajal
            // ka sisselogimise osa (e-post + nimi), seepärast peab see teistest erinema. E-post on konto võti (või taotlusest tulnud
            // kasutajal kontakt): võtme muutmisel lõpetatakse vanad seansid ja jagatud painutused tõstetakse uuele aadressile.
            $oldName = (string)($users[$index]['name'] ?? '');
            if (array_key_exists('name', $body)) {
                $newName = clean_name($body['name']);
                if ($newName === '') fail(400, 'Nimi ei tohi olla tühi.');
                if (preg_match('/[<>"]/', $newName)) fail(400, 'Nimes ei tohi olla märke < > ".');
                foreach ($users as $i => $other) {
                    if ($i === $index) continue;
                    if (fold((string)($other['name'] ?? '')) === fold($newName) || fold((string)($other['email'] ?? '')) === fold($newName))
                        fail(409, 'Sellise nimega kasutaja on juba olemas: nimi peab olema erinev (sellega logitakse sisse).');
                }
                $users[$index]['name'] = $newName;
            }
            $newKey = null;
            if (array_key_exists('new_email', $body)) {
                $raw = trim((string)$body['new_email']);
                $keyIsEmail = strpos($email, '@') !== false;
                if ($raw === '') {
                    if ($keyIsEmail) fail(400, 'E-posti ei saa eemaldada: see on konto võti. Kustuta konto või sisesta uus aadress.');
                    $users[$index]['contact'] = '';
                } else {
                    $new = clean_email($raw);
                    foreach ($users as $i => $other) {
                        if ($i === $index) continue;
                        if (fold((string)($other['email'] ?? '')) === $new || fold((string)($other['contact'] ?? '')) === $new) fail(409, 'Selle e-postiga kasutaja on juba olemas.');
                    }
                    // 1.29.0: omaniku aadressi saab endale võtta ainult parooliga administraator ise, kui omaniku kontot veel ei ole
                    // ja ta on ainus administraator (vana paigaldus, kus administraator on teise aadressiga). Muidu taastamisega.
                    if (is_owner_email($new) && !is_owner($users[$index])) {
                        $self = fold($email) === fold((string)$admin['email']);
                        if (!$keyIsEmail || !$self || owner_exists($users) || admin_count($users) !== 1 || (string)($users[$index]['hash'] ?? '') === '') {
                            audit($dir, $admin, 'Keelatud: omaniku aadressi võtmine – ' . $email);
                            fail(403, 'See aadress on omaniku oma. Omaniku konto saab luua ainult omanik ise (taastamisega).');
                        }
                    }
                    if (!$keyIsEmail) $users[$index]['contact'] = $new;
                    elseif ($new !== fold($email)) { $users[$index]['email'] = $new; $newKey = $new; }
                }
            }
            if (admin_count($users) === 0) fail(409, 'Vähemalt üks aktiivne administraator peab jääma.');
            save_users($dir, $users);
            if ($newKey !== null) {
                mirror_queue($dir, ['op' => 'rename', 'from' => $email, 'to' => $newKey]);
                end_sessions_of($dir, $email);
                save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => fold((string)($i['email'] ?? '')) !== fold($email))));
                // Enda e-posti muutmisel jääb administraator sisse (uus seanss uue aadressiga).
                if (fold($email) === fold((string)$admin['email'])) start_session($dir, $users[$index]);
            }
            if ($newKey !== null || (string)($users[$index]['name'] ?? '') !== $oldName)
                move_user_shares(dirname($dir) . '/shares', $email, (string)$users[$index]['email'], (string)($users[$index]['name'] ?? ''));
            if (!$users[$index]['active'] || ($wasAdmin && seat_limit($users[$index]) > 0)) end_sessions_of($dir, (string)$users[$index]['email']);
            $changes = [];
            foreach (['role' => 'roll', 'active' => 'aktiivne', 'name' => 'nimi', 'email' => 'e-post', 'contact' => 'kontakt', 'team' => 'rühm', 'seat_limit' => 'seadmekohad'] as $field => $label) {
                $old = $before[$field] ?? null;
                $now = $users[$index][$field] ?? null;
                if ($old !== $now) $changes[] = $label . ' ' . json_encode($old, JSON_UNESCAPED_UNICODE) . ' → ' . json_encode($now, JSON_UNESCAPED_UNICODE);
            }
            if ($changes !== []) audit($dir, $admin, 'Konto muudetud: ' . $email . ' – ' . implode(', ', $changes));
            reply(200, ['ok' => true, 'user' => public_user($users[$index])]);

        case 'user_delete':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $email = clean_key($body['email'] ?? '');
            if (fold($email) === fold((string)$admin['email'])) fail(409, 'Iseennast ei saa kustutada.');
            $lock = auth_lock($dir);
            $users = load_users($dir);
            $index = find_user($users, $email);
            if ($index === null) reply(200, ['ok' => true]);
            $email = (string)$users[$index]['email'];
            // 1.29.0: omaniku kontot ei kustuta keegi; teise administraatori kustutab ainult omanik.
            if (is_owner($users[$index])) fail(409, 'Omaniku kontot ei saa kustutada.');
            require_manage($dir, $admin, $users[$index], 'konto kustutamine');
            update_topic_membership(dirname($dir), $email);
            remove_group_membership(dirname($dir) . '/shares', $email);
            array_splice($users, $index, 1);
            if (admin_count($users) === 0) fail(409, 'Vähemalt üks aktiivne administraator peab jääma.');
            save_users($dir, $users);
            end_sessions_of($dir, $email);
            save_invites($dir, array_values(array_filter(load_invites($dir), fn($i) => ($i['email'] ?? '') !== $email)));
            audit($dir, $admin, 'Konto kustutatud: ' . $email);
            reply(200, ['ok' => true]);

        case 'settings':
            $admin = require_admin($dir);
            $smtp = $settings['smtp'] ?? [];
            reply(200, ['ok' => true, 'smtp' => ['host' => $smtp['host'] ?? '', 'port' => (int)($smtp['port'] ?? 587), 'security' => $smtp['security'] ?? 'starttls',
                'user' => $smtp['user'] ?? '', 'password_set' => ($smtp['password'] ?? '') !== '', 'from_email' => $smtp['from_email'] ?? '', 'from_name' => $smtp['from_name'] ?? 'Lehemeister'],
                'allow_remote' => (bool)($settings['allow_remote'] ?? false), 'login_pin' => !empty($settings['login_pin']), 'public_download' => ($settings['public_download'] ?? true) !== false, 'public_url' => $settings['public_url'] ?? '', 'detected_url' => base_url(['public_url' => '']),
                // 1.29.0: owner = kirjade, ligipääsu ja uuenduste seadeid saab muuta (ainult omanik); owner_key = paketis on omaniku võti.
                'hidden' => hidden_features($settings), 'update_folder' => (string)($settings['update_folder'] ?? ''),
                'owner' => is_owner($admin), 'owner_key' => owner_public_key() !== '']);

        case 'settings_save':
            require_post_header();
            $admin = require_admin($dir);
            $body = json_body();
            $lock = auth_lock($dir);
            $settings = load_settings($dir);
            $guarded = function (array $set): array {
                $smtp = is_array($set['smtp'] ?? null) ? $set['smtp'] : [];
                return [[(string)($smtp['host'] ?? ''), (int)($smtp['port'] ?? 587), (string)($smtp['security'] ?? 'starttls'), (string)($smtp['user'] ?? ''),
                    (string)($smtp['password'] ?? ''), (string)($smtp['from_email'] ?? ''), (string)($smtp['from_name'] ?? 'Lehemeister')],
                    (bool)($set['allow_remote'] ?? false), (bool)($set['login_pin'] ?? false), ($set['public_download'] ?? true) !== false, (string)($set['public_url'] ?? ''), (string)($set['update_folder'] ?? '')];
            };
            $guardedBefore = $guarded($settings);
            $hiddenBefore = hidden_features($settings);
            if (isset($body['smtp']) && is_array($body['smtp'])) {
                $in = $body['smtp'];
                $old = $settings['smtp'] ?? [];
                $host = trim((string)($in['host'] ?? ''));
                if ($host !== '' && !preg_match('/^[A-Za-z0-9.\-]+$/', $host)) fail(400, 'Vigane SMTP server.');
                $from = trim((string)($in['from_email'] ?? ''));
                if ($from !== '') $from = clean_email($from);
                $security = in_array($in['security'] ?? '', ['starttls', 'ssl', 'none'], true) ? $in['security'] : 'starttls';
                $settings['smtp'] = ['host' => $host, 'port' => max(1, min(65535, (int)($in['port'] ?? 587))), 'security' => $security,
                    'user' => trim((string)($in['user'] ?? '')), 'password' => trim((string)($in['password'] ?? '')) !== '' ? trim((string)$in['password']) : ($old['password'] ?? ''),
                    'from_email' => $from, 'from_name' => clean_name($in['from_name'] ?? 'Lehemeister')];
                if (($in['clear_password'] ?? false) === true) $settings['smtp']['password'] = '';
            }
            if (array_key_exists('allow_remote', $body)) $settings['allow_remote'] = (bool)$body['allow_remote'];
            if (array_key_exists('public_download', $body)) $settings['public_download'] = $body['public_download'] === true;
            if (array_key_exists('login_pin', $body)) {
                if ($body['login_pin'] === true && empty($settings['login_pin']) && !mail_configured($settings)) fail(400, 'Kood uues arvutis vajab kirjade saatmist: täida enne SMTP seaded.');
                $settings['login_pin'] = $body['login_pin'] === true;
            }
            if (array_key_exists('update_folder', $body)) {
                // Windowsi programmi uuenduste kaust (võrgukaust, nt \\NAS\Lehemeister\Programm); tühi = vana server.
                $folder = trim((string)$body['update_folder']);
                if (!valid_update_folder($folder))
                    fail(400, 'Uuenduste kaust peab olema võrgukaust kujul \\\\NAS\\kaust\\alamkaust.');
                $settings['update_folder'] = rtrim($folder, '\\');
            }
            if (array_key_exists('hidden', $body) && is_array($body['hidden'])) {
                $hidden = merge_hidden($body, hidden_features($settings));
                if (count($hidden) === count(FEATURES)) fail(400, 'Vähemalt üks tööülesanne peab kasutajatele jääma.');
                $settings['hidden'] = $hidden;
            }
            if (array_key_exists('public_url', $body)) {
                $url = trim((string)$body['public_url']);
                if ($url !== '' && (filter_var($url, FILTER_VALIDATE_URL) === false || !preg_match('#^https?://#i', $url))) fail(400, 'Avalik aadress peab algama http:// või https://.');
                $settings['public_url'] = $url;
            }
            // 1.29.0: kirjade (SMTP), väljast ligipääsu, avaliku aadressi ja uuenduste kausta muudab ainult omanik (nendega saaks
            // parooli lingid ja programmi uuendused mujale suunata). Teine administraator võib sama vormi salvestada, kui need ei muutu.
            unset($settings['recovery']);
            $guardedChanged = $guarded($settings) !== $guardedBefore;
            if ($guardedChanged && !is_owner($admin)) {
                audit($dir, $admin, 'Keelatud: kirjade, ligipääsu või uuenduste seadete muutmine');
                fail(403, 'Kirjade, ligipääsu ja uuenduste seadeid saab muuta ainult omanik.');
            }
            write_json($dir . '/settings.json', $settings);
            $what = [];
            $guardedAfter = $guarded($settings);
            if ($guardedBefore[0] !== $guardedAfter[0]) $what[] = 'kirjade saatmine';
            if ($guardedBefore[1] !== $guardedAfter[1]) $what[] = 'ligipääs väljast ' . ($guardedAfter[1] ? 'lubatud' : 'keelatud');
            if ($guardedBefore[2] !== $guardedAfter[2]) $what[] = 'kood uues arvutis ' . ($guardedAfter[2] ? 'sisse lülitatud' : 'välja lülitatud');
            if ($guardedBefore[3] !== $guardedAfter[3]) $what[] = 'allalaadimine väljast ' . ($guardedAfter[3] ? 'lubatud' : 'keelatud');
            if ($guardedBefore[4] !== $guardedAfter[4]) $what[] = 'avalik aadress';
            if ($guardedBefore[5] !== $guardedAfter[5]) $what[] = 'uuenduste kaust';
            if ($hiddenBefore !== hidden_features($settings)) $what[] = 'tööülesanded kõigile';
            if ($what !== []) audit($dir, $admin, 'Seaded muudetud: ' . implode(', ', $what));
            reply(200, ['ok' => true]);

        // Täisvarukoopia (kasutaja 15.12.2026): DSM kustutab paketi eemaldamisel andmed, sh kasutajad. Admin laeb kontod koos andmebaasi
        // ZIP-iga alla ja saab need uues paigalduses tagasi panna. SMTP parooli ei väljastata (sisestatakse uuesti).
        case 'auth_export':
            // 1.29.0: kontod koos parooliräsidega laeb alla ja taastab ainult omanik.
            $admin = require_owner($dir, 'kontode varukoopia allalaadimine');
            audit($dir, $admin, 'Kontode varukoopia alla laaditud');
            $out = load_settings($dir);
            if (isset($out['smtp']) && is_array($out['smtp'])) $out['smtp']['password'] = '';
            // 1.13.32: ka kinnitust ootavad konto taotlused (requests.json).
            reply(200, ['ok' => true, 'users' => load_users($dir), 'invites' => load_invites($dir), 'settings' => $out, 'requests' => load_requests($dir)]);

        case 'auth_import':
            require_post_header();
            $admin = require_owner($dir, 'kontode taastamine varukoopiast');
            if (!$local) fail(403, 'Kasutajaid saab taastada ainult kohtvõrgust.');
            $body = json_body();
            $in = $body['users'] ?? null;
            if (!is_array($in) || count($in) === 0) fail(400, 'Varukoopias ei ole kasutajaid.');
            $clean = [];
            // 1.13.81: rühm tuleb varukoopiast kaasa (varem läks taastamisel kaduma); rühma nimekiri on varukoopia seadetes.
            if (is_array($body['settings'] ?? null)) known_groups(load_groups($body['settings']));
            foreach ($in as $user) {
                if (!is_array($user) || clean_key((string)($user['email'] ?? '')) === '') fail(400, 'Vigane kasutaja varukoopias.');
                $clean[] = ['email' => clean_key((string)$user['email']), 'name' => clean_name((string)($user['name'] ?? '')),
                    'role' => ($user['role'] ?? 'user') === 'admin' ? 'admin' : 'user', 'active' => (bool)($user['active'] ?? true),
                    'seat_limit' => max(1, (int)($user['seat_limit'] ?? 1)),
                    'hash' => (string)($user['hash'] ?? ''), 'created' => (int)($user['created'] ?? time()), 'last_login' => (int)($user['last_login'] ?? 0),
                    'hidden' => own_hidden($user), 'team' => clean_team(is_string($user['team'] ?? null) ? $user['team'] : ''),
                    // 1.13.32: kontakt-e-post (e-posti ja nimega sisselogimine leiab kasutaja selle järgi). Vanas varukoopias võib puududa.
                    'contact' => filter_var(strtolower(trim((string)($user['contact'] ?? ''))), FILTER_VALIDATE_EMAIL) !== false ? strtolower(trim((string)$user['contact'])) : ''];
                // 1.19.0: konto töötajad ja ainult vestluste režiim tulevad varukoopiast kaasa (enne jäid töötajate nimed taastamisel maha).
                $last = count($clean) - 1;
                if (count(operator_list($user['operators'] ?? [])) > 0) $clean[$last]['operators'] = operator_list($user['operators']);
                if (!empty($user['chat_only']) && $clean[$last]['role'] !== 'admin') $clean[$last]['chat_only'] = true;
            }
            $admins = array_filter($clean, fn($u) => $u['role'] === 'admin' && $u['active'] && $u['hash'] !== '');
            if (count($admins) === 0) fail(400, 'Varukoopias ei ole parooliga administraatorit.');
            // 1.29.0: omaniku konto peab pärast taastamist alles olema (üks, aktiivne, parooliga administraator).
            if (count(array_filter($clean, fn($u) => is_owner_email($u['email']))) !== 1 || count(array_filter($admins, fn($u) => is_owner($u))) !== 1)
                fail(400, 'Varukoopias ei ole omaniku kontot (' . OWNER_EMAIL . '). Taastamine jäi tegemata.');
            $lock = auth_lock($dir);
            $seatLock = session_lock($dir);
            save_users($dir, $clean);
            foreach ($clean as $user) {
                $limit = seat_limit($user);
                if ($limit === 0) continue;
                $devices = active_devices($dir, $user['email']);
                foreach (array_slice($devices, $limit) as $device) revoke_sessions($dir, $user['email'], $device['id']);
            }
            fclose($seatLock);
            if (isset($body['invites']) && is_array($body['invites'])) save_invites($dir, array_values(array_filter($body['invites'], 'is_array')));
            // 1.13.32: konto taotlused (vanas varukoopias välja ei ole: siis jäävad NAS-i taotlused puutumata).
            if (isset($body['requests']) && is_array($body['requests'])) {
                $requests = [];
                foreach ($body['requests'] as $request) {
                    if (!is_array($request)) continue;
                    $requestName = clean_name((string)($request['name'] ?? ''));
                    $requestEmail = strtolower(trim((string)($request['email'] ?? '')));
                    if ($requestName === '' || preg_match('/[<>"]/', $requestName) || filter_var($requestEmail, FILTER_VALIDATE_EMAIL) === false || login_taken($clean, $requestName)) continue;
                    $requestId = (string)($request['id'] ?? '');
                    $requests[] = ['id' => preg_match('/^[a-f0-9]{16}$/', $requestId) === 1 ? $requestId : bin2hex(random_bytes(8)), 'name' => $requestName, 'email' => $requestEmail,
                        'created' => (int)($request['created'] ?? time()), 'ip' => filter_var((string)($request['ip'] ?? ''), FILTER_VALIDATE_IP) !== false ? (string)$request['ip'] : '',
                        'source' => ($request['source'] ?? '') === 'windows' ? 'windows' : 'veeb', 'computer' => clean_name((string)($request['computer'] ?? ''))];
                }
                save_requests($dir, $requests);
            }
            if (isset($body['settings']) && is_array($body['settings'])) {
                $settings = load_settings($dir);
                $new = $body['settings'];
                if (isset($new['smtp']) && is_array($new['smtp'])) {
                    $new['smtp']['password'] = $settings['smtp']['password'] ?? '';
                }
                unset($new['recovery'], $settings['recovery']);
                $new['owner_split'] = true;
                if (!array_key_exists('groups', $new)) unset($settings['groups']);
                if (empty($new['measure_split'])) unset($settings['measure_split']); // vana varukoopia: õigused viiakse uuesti üle
                if (empty($new['service_split'])) unset($settings['service_split']);
                if (empty($new['chat_split'])) unset($settings['chat_split']);
                if (empty($new['order_split'])) unset($settings['order_split']);
                if (empty($new['sketch_split'])) unset($settings['sketch_split']);
                write_json($dir . '/settings.json', array_merge($settings, $new));
            }
            audit($dir, $admin, 'Kontod taastatud varukoopiast (' . count($clean) . ' kontot)');
            reply(200, ['ok' => true, 'count' => count($clean)]);

        case 'audit':
            // 1.29.0: turvalogi, uuemad eespool. Loeb ainult omanik; kustutamise toimingut ei ole.
            require_owner($dir, 'turvalogi lugemine');
            $limit = max(1, min(2000, (int)($_GET['limit'] ?? 500)));
            $rows = audit_rows($dir, $limit);
            if (is_home_main($dir)) {
                // 1.39.0: peaserveris on mõlema serveri read (töö NAS-i 300 viimast), väli place ütleb, kummas see juhtus.
                foreach ($rows as $i => $row) $rows[$i]['place'] = 'peaserver';
                foreach (read_json($dir . '/audit-too.json', []) as $row) if (is_array($row) && isset($row['t'], $row['text'])) $rows[] = ['place' => 'töö NAS'] + $row;
                usort($rows, fn($a, $b) => (int)$b['t'] <=> (int)$a['t']);
                $rows = array_slice($rows, 0, $limit);
            }
            reply(200, ['ok' => true, 'rows' => $rows]);

        case 'mail_test':
            require_post_header();
            $admin = require_admin($dir);
            if (!mail_configured($settings)) fail(400, 'Täida enne SMTP server ja saatja aadress ning salvesta.');
            $error = smtp_send($settings['smtp'], $admin['email'], 'Lehemeister: proovikiri', "Kirjade saatmine töötab.\n\nLehemeister NAS: " . base_url_text($settings) . "\n");
            if ($error !== null) fail(502, 'Kirja ei saanud saata: ' . $error);
            reply(200, ['ok' => true, 'to' => $admin['email']]);
    }
}
