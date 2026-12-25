<?php
// Lehemeister NAS-i andmebaas (Synology Web Station, PHP 8.2).
// Arvutus käib brauseris; see skript ainult hoiab samu andmefaile, mis Windowsi programmil on kaustas
// %LOCALAPPDATA%\DxfSorter\Painutus (pingid ja tabelid, oma read, kinnitatud PL-id, reeglid, BySofti pakett).
// Kõik arvutid näevad samu faile. Salvestamisel kontrollitakse, et keegi teine ei muutnud faili vahepeal (sha),
// vana versioon läheb varukoopiaks. Ligipääs ainult kohtvõrgust (admin võib lubada ka väljast) ja ainult sisseloginud kasutajale
// (auth.php: kasutajad, kutsed, SMTP). POST-päringud kannavad päist X-Lehemeister: 1.
//
//   GET  api.php?a=ping                      -> {"ok":true,"auth":true,...}  (ilma sisselogimiseta)
//   varu-NAS (1.31.0, varu.php): omanik: backup_state, backup_setup, backup_push; põhi-NAS → varu-NAS: mirror_put
//   kasutajad: auth_state, setup, login, logout, invite_info, accept, forgot, change_password,
//              admin: users, invite, invite_delete, user_update, user_delete, settings, settings_save, mail_test (vt auth.php)
//              omanik (1.29.0): owner_challenge, owner_recover, audit; ainult omanik: auth_export, auth_import, release_put,
//              release_delete, release_folder_set, calc_put, calc_delete, kirjade/ligipääsu/uuenduste seaded (vt auth.php "omanik")
//   1.39.0: POST release_auto_set (JSON: on – uuem programm uuenduste kaustast võetakse ise kasutusele), POST suggestion_delete (JSON: id,
//              state = done või all = true), POST backup_home_main (JSON: on – kodune NAS on peaserver: seal tehtud muudatused jõuavad siia);
//              ping annab "release_pending": {"version","ready"}, kui kaustas ootab uuem programm
//
// Andmed (sisselogituna):
//   GET  api.php?a=ping                      -> {"ok":true,...}
//   GET  api.php?a=list                      -> {"files":[{"path","size","mtime","sha"}],"store":"<failihoidla tunnus>"}
//   GET  api.php?a=get&p=<tee>               -> faili baidid (päis X-Sha)
//   POST api.php?a=put&p=<tee>&base=<sha|new|any>&id=<üleslaadimine>&part=<n>&last=<0|1>   (keha = osa baidid, kuni 1 MB)
//   POST api.php?a=delete&p=<tee>&base=<sha>
//   GET  api.php?a=backups                   -> {"backups":[{"name","path","size","mtime"}]}
//   POST api.php?a=restore&b=<varukoopia>
//   POST api.php?a=error_report               (JSON: source, computer, version, task, context, file, message, details, log, time)
//   admin: GET errors[&user=&q=&days=&full=1], GET error_get&id=, POST errors_delete (JSON: id või all)
//   Jagatud painutused (21.12.2026): GET people, POST share_upload&id=&n=&name=&part=&last=, POST share_send (JSON),
//   GET share_list, share_unread, share_get&id=, share_download&id=&n=, POST share_delete (JSON: id), POST share_archive (JSON: id, archived), POST share_state (JSON: id, state = waiting/active/solved); admin: GET suggestions, POST suggestion_done
//   Vestlused (1.16.0, postkast + chat): GET share_live (tempel, kohal, kirjutab), POST share_typing, POST share_read (ids),
//   POST share_react (id, emoji), GET share_prefs, POST share_prefs_save (kinnitatud, vaigistatud, tärniga); share_send forward = edasta manustega.
//   Vigade logi (kasutaja soov 15.12.2026): Windowsi programm ja veeb saadavad vea kirjelduse (mitte joonist), admin näeb kasutaja kaupa.
//
// Windowsi programm NAS-is (kasutaja soov 19.12.2026: koht, kuhu administraator paneb Lehemeister.exe ja kust see alla laaditakse):
//   GET  api.php?a=ping                      -> ... "release": {"version","size","sha","time"} või null
//   GET  api.php?a=release_get               -> Lehemeister.exe (ilma sisselogimiseta nagu ping: paigaldaja ja programmi uuendus)
//   GET  api.php?a=installer                 -> Paigalda-Lehemeister.cmd selle NAS-i aadressiga (1.33.0); mõlemad ka väljast, kui settings.public_download
//   admin: POST release_put&id=&part=&last=  (osadena nagu put), POST release_delete
// Kalkulaator NAS-is (kasutaja soov 19.12.2026: Lehemeistri päise Kalkulaator-nupp toob programmi Calculaator NAS-ist kaasa):
//   ping -> "calculator": {"version","size","sha","time"} või null;  GET calc_get -> Calculaator.zip (ilma sisselogimiseta)
//   admin: POST calc_put&id=&part=&last=&v=<versioon failinimest>, POST calc_delete

declare(strict_types=1);

// Töötab ka PHP 7.4-ga (Synology Web Stationi paketi profiil võib olla PHP 7.4): PHP 8 stringifunktsioonid asendatakse.
if (!function_exists('str_contains')) { function str_contains(string $h, string $n): bool { return $n === '' || strpos($h, $n) !== false; } }
if (!function_exists('str_starts_with')) { function str_starts_with(string $h, string $n): bool { return strncmp($h, $n, strlen($n)) === 0; } }
if (!function_exists('str_ends_with')) { function str_ends_with(string $h, string $n): bool { return $n === '' || substr($h, -strlen($n)) === $n; } }

const API_VERSION = 2;
define('LEHEMEISTER_API', true);
const MAX_FILE = 300 * 1024 * 1024;
const MAX_PART = 2 * 1024 * 1024;
const KEEP_BACKUPS = 30;
const MAX_RELEASE = 600 * 1024 * 1024;
const RELEASE_EXE = 'Lehemeister.exe';
const CALC_ZIP = 'Calculaator.zip';

$data = getenv('LEHEMEISTER_DATA') ?: '/var/packages/lehemeister/var/data';

function reply(int $status, array $body): void
{
    http_response_code($status);
    header('Content-Type: application/json; charset=utf-8');
    header('Cache-Control: no-store');
    // 1.13.32: vastust ei tõlgendata muu tüübina ega näidata võõra lehe raamis.
    header('X-Content-Type-Options: nosniff');
    header('X-Frame-Options: SAMEORIGIN');
    $text = (string)json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_INVALID_UTF8_SUBSTITUTE);
    // Pärast vastust jätkub töö (release_auto_later): küsija peab teadma, kus vastus lõpeb, muidu jääb ta ootama.
    if (!empty($GLOBALS['reply_length'])) header('Content-Length: ' . strlen($text));
    echo $text;
    exit;
}

function fail(int $status, string $message): void
{
    reply($status, ['ok' => false, 'error' => $message]);
}

function is_local_client(string $ip): bool
{
    // DSM-i pöördproksi (nt HTTPS väljast) annab REMOTE_ADDR = 127.0.0.1: siis on klient väline, kui päises on edastatud aadress.
    if (($ip === '127.0.0.1' || $ip === '::1') && (($_SERVER['HTTP_X_FORWARDED_FOR'] ?? '') !== '' || ($_SERVER['HTTP_X_REAL_IP'] ?? '') !== '')) return false;
    if ($ip === '127.0.0.1' || $ip === '::1') return true;
    if (filter_var($ip, FILTER_VALIDATE_IP, FILTER_FLAG_IPV4)) {
        // Privaatvõrgud: filter keelab privaat- ja reserveeritud aadressid, seega "ei läbi" = kohtvõrk.
        return filter_var($ip, FILTER_VALIDATE_IP, FILTER_FLAG_NO_PRIV_RANGE | FILTER_FLAG_NO_RES_RANGE) === false;
    }
    if (filter_var($ip, FILTER_VALIDATE_IP, FILTER_FLAG_IPV6)) {
        $lower = strtolower($ip);
        return str_starts_with($lower, 'fe80:') || str_starts_with($lower, 'fc') || str_starts_with($lower, 'fd')
            || str_starts_with($lower, '::ffff:10.') || str_starts_with($lower, '::ffff:192.168.') || preg_match('/^::ffff:172\.(1[6-9]|2\d|3[01])\./', $lower) === 1;
    }
    return false;
}

function clean_path($path): string
{
    if (!is_string($path)) fail(400, 'Vigane failitee.');
    $path = str_replace('\\', '/', trim($path));
    // "__" on varukoopia nimes kausta eraldaja: sellist failinime ei lubata (muidu läheksid varukoopiad segamini).
    if (strpos($path, '__') !== false) fail(400, 'Vigane failitee (kaks alakriipsu järjest).');
    // Windowsi andmekausta nimed (ka Bystronicu failid: °, &, #, [ ], ', ä…): lubatud kõik peale Windowsi keelatud märkide ja juhtmärkide;
    // segment ei alga punktiga (peidetud failid, .backups), kuni 8 taset; kuni 220 baiti, sest varukoopia nimi (tee + aeg) peab mahtuma failinime 255 baidi piiri.
    $segment = '[^/\\\\:*?"<>|\x00-\x1F.][^/\\\\:*?"<>|\x00-\x1F]{0,150}';
    if ($path === '' || strlen($path) > 220 || preg_match('#^' . $segment . '(/' . $segment . '){0,7}$#u', $path) !== 1) fail(400, 'Vigane failitee: ' . $path);
    foreach (explode('/', $path) as $part) {
        if ($part === '.' || $part === '..' || str_ends_with($part, '.') || str_ends_with($part, ' ')) fail(400, 'Vigane failitee.');
    }
    return $path;
}

function ensure_dir(string $dir): void
{
    // 1.13.32: serveri failitee läheb ainult serveri logisse, mitte vastusesse.
    if (!is_dir($dir) && !@mkdir($dir, 0770, true) && !is_dir($dir)) {
        error_log('Lehemeister: kausta ei saanud luua: ' . $dir);
        fail(500, 'NAS-i andmekausta ei saanud luua (vaata serveri logi).');
    }
}

function sha_of(string $file): string
{
    return is_file($file) ? hash_file('sha256', $file) : '';
}

function list_files(string $root): array
{
    $files = [];
    if (!is_dir($root)) return $files;
    $iterator = new RecursiveIteratorIterator(new RecursiveDirectoryIterator($root, FilesystemIterator::SKIP_DOTS));
    foreach ($iterator as $item) {
        if (!$item->isFile()) continue;
        $relative = substr(str_replace('\\', '/', $item->getPathname()), strlen($root) + 1);
        if ($relative === '' || $relative[0] === '.' || str_contains($relative, '/.')) continue;
        $files[] = ['path' => $relative, 'size' => $item->getSize(), 'mtime' => $item->getMTime(), 'sha' => hash_file('sha256', $item->getPathname())];
    }
    usort($files, fn($a, $b) => strcmp($a['path'], $b['path']));
    return $files;
}

/**
 * Failihoidla tunnus (1.13.32): juhuslik, luuakse üks kord faili files/.store-id. Windowsi programm jätab selle meelde; kui tunnus on
 * teine (uus või tühi NAS, teine andmekaust), ei kustuta sünk arvutist ühtegi faili. Punktiga algav nimi ei ole loendis ega failiteena lubatud.
 * Tühi, kui faili ei saa kirjutada (siis käitub klient nagu vana serveriga).
 */
function store_id(string $data, string $root): string
{
    $file = $root . '/.store-id';
    $read = function () use ($file): string {
        $text = is_file($file) ? @file_get_contents($file) : false;
        $id = $text === false ? '' : trim($text);
        return preg_match('/^[a-f0-9]{32}$/', $id) === 1 ? $id : '';
    };
    $id = $read();
    if ($id !== '') return $id;
    $lock = @fopen($data . '/.lock', 'c');
    if ($lock === false || !flock($lock, LOCK_EX)) return '';
    $id = $read();
    if ($id === '') {
        $id = bin2hex(random_bytes(16));
        $temp = $file . '.' . bin2hex(random_bytes(4)) . '.tmp';
        if (@file_put_contents($temp, $id, LOCK_EX) === false || !@rename($temp, $file)) { @unlink($temp); $id = ''; }
        else @chmod($file, 0660);
    }
    flock($lock, LOCK_UN);
    fclose($lock);
    return $id;
}

function backup(string $root, string $relative): void
{
    $source = $root . '/' . $relative;
    if (!is_file($source)) return;
    $folder = $root . '/.backups';
    ensure_dir($folder);
    $name = str_replace('/', '__', $relative) . '@' . date('Ymd-His') . '-' . substr(bin2hex(random_bytes(3)), 0, 6);
    if (!copy($source, $folder . '/' . $name)) fail(500, 'Varukoopiat ei saanud teha.');
    $prefix = str_replace('/', '__', $relative) . '@';
    $old = array_values(array_filter(scandir($folder) ?: [], fn($f) => str_starts_with($f, $prefix)));
    sort($old);
    while (count($old) > KEEP_BACKUPS) @unlink($folder . '/' . array_shift($old));
}

// ---------------------------------------------------------------- Windowsi programm NAS-is

/** 1.13.33 (kasutaja 21.12.2026): administraatori valitud NAS-i kaust programmifailidele; tühi = andmekausta release/. */
function release_custom(string $data): string
{
    $file = rtrim($data, '/') . '/release-folder.txt';
    return is_file($file) ? trim((string)@file_get_contents($file)) : '';
}

/** 1.33.0 (kasutaja 24.12.2026: "/volume1/Lehemeister/Update … hoiab faile ja siit saaks uuendused"): vaikimisi kaust, kui see on olemas. */
const RELEASE_DEFAULT = '/volume1/Lehemeister/Update';

/** Kaust, kus programmifailid praegu on. Valitud kaust kehtib ainult siis, kui NAS lubab sinna kirjutada; muidu andmekaust. */
function release_path(string $data): string
{
    $custom = release_custom($data);
    if ($custom !== '' && @is_dir($custom) && @is_writable($custom)) return $custom;
    $own = rtrim($data, '/') . '/release';
    // Vaikimisi kaust ainult siis, kui omanik pole muud valinud ja paketi andmekaustas programmi (veel) ei ole.
    $default = getenv('LEHEMEISTER_UPDATE') ?: RELEASE_DEFAULT;
    if ($custom === '' && !is_file($own . '/release.json') && @is_dir($default) && @is_writable($default)) return $default;
    return $own;
}

function release_dir(string $data): string
{
    $dir = release_path($data);
    ensure_dir($dir);
    return $dir;
}

function release_folder_state(string $data): array
{
    $custom = release_custom($data);
    $active = release_path($data);
    $scan = release_scan($data);
    $auto = $scan['found'] !== null && release_auto($data);
    // Eemaldatud või nurjunud faili ise ei võeta, aga omanik saab selle nupust kasutusele võtta.
    $found = $scan['found'] ?? release_scan($data, true)['found'];
    return ['ok' => true, 'folder' => $custom, 'active' => $active === rtrim($data, '/') . '/release' ? '' : $active, 'usable' => $custom === '' || $active === $custom,
        'found' => (string)($found['version'] ?? ''), 'found_folder' => $found === null ? '' : dirname($found['file']), 'auto' => release_auto($data), 'coming' => $auto, 'folders' => $scan['folders'],
        'problem' => (string)(read_json(rtrim($data, '/') . '/release-seen.json', [])['problem'] ?? '')];
}

/** Paki failinimi ja kirjefail: 'calc' = kalkulaatori ZIP, muu = Lehemeister.exe. */
function release_names(string $kind): array
{
    return $kind === 'calc' ? [CALC_ZIP, 'calculator.json'] : [RELEASE_EXE, 'release.json'];
}

/** Üles laaditud programmi kirje (version, size, sha, time, by) või null, kui programmi NAS-is ei ole. */
function release_info(string $data, string $kind = 'app'): ?array
{
    [$name, $record] = release_names($kind);
    $dir = release_path($data);
    $file = $dir . '/' . $name;
    if (!is_file($file) || !is_file($dir . '/' . $record)) return null;
    $text = @file_get_contents($dir . '/' . $record);
    $info = $text === false ? null : json_decode($text, true);
    if (!is_array($info) || !is_string($info['version'] ?? null) || !is_string($info['sha'] ?? null)) return null;
    if ((int)($info['size'] ?? -1) !== filesize($file)) return null;
    // 1.39.0: sama suurusega fail võidi kausta üle kirjutada; kontrollsumma enam ei klapiks.
    if (isset($info['mtime']) && (int)$info['mtime'] !== filemtime($file)) return null;
    return $info;
}

// ---- 1.39.0: uus Lehemeister.exe kaustast (kasutaja 25.12.2026: "kui klikkan uuenda, siis ei uuenda, kuigi tõstsin sinna kausta").
// Enne vaadati ainult ühte kausta: kui programm oli kunagi veebis üles laaditud, siis paketi andmekausta, mitte seda kausta, mida leht
// näitas; pealegi läks fail kasutusse alles nupust. Nüüd vaadatakse kõiki kaustu (omaniku valitud, /volume1/Lehemeister/Update ja paketi
// oma) koos esimese taseme alamkaustadega ning uuem versioon läheb kasutusse ise. Omanik saab selle välja lülitada (release_auto).
// Kes võib neisse kaustadesse kirjutada, saab programmi kõigisse arvutitesse panna: kausta õigused peavad DSM-is olema ainult omanikul.

/** Nii mitu sekundit peab fail muutumatu olema, enne kui see kasutusse läheb (pooleli kopeerimine). */
const RELEASE_SETTLE = 20;

function release_settle(): int
{
    $value = getenv('LEHEMEISTER_SETTLE');
    return $value === false || $value === '' ? RELEASE_SETTLE : max(0, (int)$value);
}

/** Kaustad, kust uut programmi otsitakse. */
function release_watch(string $data): array
{
    $dirs = [];
    foreach ([release_custom($data), getenv('LEHEMEISTER_UPDATE') ?: RELEASE_DEFAULT, release_path($data)] as $dir)
        if ($dir !== '' && !in_array($dir, $dirs, true)) $dirs[] = $dir;
    return $dirs;
}

function release_auto(string $data): bool
{
    return (load_settings(auth_dir($data))['release_auto'] ?? true) !== false;
}

/**
 * Kas EXE on terve. Kopeerimine võib seisma jääda (kaabel, arvuti magab) ja versioon on faili alguses: ka poolik fail näitab õiget
 * versiooni. Kontrollitakse, et kõik PE sektsioonid mahuvad faili ja et ühefaililise .NET-i programmi sisukord faili lõpus on olemas.
 */
function exe_whole(string $file, int $size): bool
{
    $handle = @fopen($file, 'rb');
    if ($handle === false) return false;
    $head = (string)fread($handle, 4096);
    $pe = strlen($head) === 4096 ? unpack('V', substr($head, 60, 4))[1] : -1;
    if ($pe < 1 || $pe > 3000 || substr($head, $pe, 4) !== "PE\0\0") { fclose($handle); return false; }
    $sections = unpack('v', substr($head, $pe + 6, 2))[1];
    $table = $pe + 24 + unpack('v', substr($head, $pe + 20, 2))[1];
    $end = 0;
    for ($i = 0; $i < min($sections, 40) && $table + $i * 40 + 24 <= 4096; $i++) {
        $s = unpack('Vsize/Vat', substr($head, $table + $i * 40 + 16, 8));
        $end = max($end, $s['size'] + $s['at']);
    }
    if ($end > $size) { fclose($handle); return false; }
    // .NET paneb programmi sisse 32-baidise tunnuse; selle ees 8 baidis on sisukorra koht faili lõpus.
    $mark = hex2bin('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae');
    $whole = true;
    $tail = '';
    fseek($handle, 0);
    for ($read = 0; $read < min($end, 64 * 1024 * 1024); $read += 1048576) {
        $block = $tail . (string)fread($handle, 1048576);
        $at = strpos($block, $mark);
        if ($at !== false && $at >= 8) {
            $where = unpack('P', substr($block, $at - 8, 8))[1];
            if ($where !== 0) {
                // Sisukord: põhiversioon (1, 2 või 6) ja lõpuni failis; tühjaks (nullidega) reserveeritud lõpp tähendab, et kopeerimine käib.
                $list = $where > 0 && $where + 12 <= $size && fseek($handle, $where) === 0 ? (string)fread($handle, 12) : '';
                $major = strlen($list) === 12 ? unpack('V', $list)[1] : 0;
                $whole = $major >= 1 && $major <= 20;
            }
            break;
        }
        $tail = substr($block, -40);
    }
    fclose($handle);
    return $whole;
}

/** Omaniku viimane otsus, milline programm kasutusel on: kontrollsumma ('' = eemaldatud) ja aeg. Kahe NAS-i vahel jääb kehtima hilisem otsus. */
function release_choice(string $data): array
{
    $info = release_info($data);
    $sha = (string)($info['sha'] ?? '');
    $record = read_json(rtrim($data, '/') . '/release-choice.json', []);
    $time = isset($record['sha']) && $record['sha'] === $sha ? (float)($record['time'] ?? 0) : (float)($info['time'] ?? 0);
    return ['sha' => $sha, 'version' => (string)($info['version'] ?? ''), 'time' => $time];
}

/** Otsuse aeg on alati eelmisest hilisem, ka siis, kui teise NAS-i kell on ees. */
function release_chosen(string $data, string $sha, ?float $time = null): void
{
    $file = rtrim($data, '/') . '/release-choice.json';
    write_json($file, ['sha' => $sha, 'time' => $time ?? max(microtime(true), (float)(read_json($file, [])['time'] ?? 0) + 0.001)]);
}

/**
 * Kaustas on uus fail, mis läheb kohe kasutusse või mida alles kopeeritakse: teise NAS-i versiooni seni peale ei kirjutata (varu.php).
 * Poolikuna seisma jäänud fail takistab seda kõige rohkem tund aega.
 */
function release_busy(string $data): bool
{
    $served = release_path($data) . '/' . RELEASE_EXE;
    if (release_auto($data) && release_scan($data)['found'] !== null) return true;
    if (!is_file($served) || release_info($data) !== null) return false;
    if ((release_scan($data, true)['found']['file'] ?? '') === $served) return true;
    return time() - (int)(read_json(rtrim($data, '/') . '/release-seen.json', [])['files'][$served]['since'] ?? time()) < 3600;
}

/** Praegu kaustades olevaid faile ei võeta ise kasutusele (omanik valis teise versiooni); uus fail (muu aeg või suurus) võetakse. */
function release_ignore_folders(string $data): void
{
    release_scan($data);
    $seen = read_json(rtrim($data, '/') . '/release-seen.json', []);
    foreach (array_keys(is_array($seen['files'] ?? null) ? $seen['files'] : []) as $path) $seen['files'][$path]['ignored'] = true;
    write_json(rtrim($data, '/') . '/release-seen.json', $seen);
}

function release_remove(string $data, ?float $time = null): void
{
    [$packName, $recordName] = release_names('app');
    $dir = release_dir($data);
    foreach ([$packName, 'eelmine-' . $packName, $recordName] as $name) @unlink($dir . '/' . $name);
    release_ignore_folders($data);
    release_chosen($data, '', $time);
}

/** Lehemeister.exe failid kaustas ja selle esimese taseme alamkaustades (nt Windows-1.39.0). */
function release_files(string $dir): array
{
    $files = [];
    foreach (array_slice(@scandir($dir) ?: [], 0, 400) as $name) {
        if (in_array($name[0], ['.', '@', '#'], true)) continue;
        $path = $dir . '/' . $name;
        if (strcasecmp($name, RELEASE_EXE) === 0 && is_file($path)) { $files[] = $path; continue; }
        if (!is_dir($path) || is_link($path)) continue;
        foreach (array_slice(@scandir($path) ?: [], 0, 2000) as $inner)
            if (strcasecmp($inner, RELEASE_EXE) === 0 && is_file($path . '/' . $inner)) $files[] = $path . '/' . $inner;
    }
    return $files;
}

/**
 * Vaatab kaustad läbi (kiire: faili versioon jäetakse meelde, kuni suurus ja aeg on samad). Tagastab:
 *   found   = parim fail, mis peaks kasutusse minema (file, version, size, mtime, since), või null;
 *   folders = iga kausta olek (folder, ok, version) halduse jaoks.
 */
function release_scan(string $data, bool $manual = false): array
{
    clearstatcache();
    $file = rtrim($data, '/') . '/release-seen.json';
    $before = read_json($file, []);
    $known = is_array($before['files'] ?? null) ? $before['files'] : [];
    $served = release_path($data) . '/' . RELEASE_EXE;
    $info = release_info($data);
    $record = read_json(dirname($served) . '/release.json', []);
    $current = is_file($served) ? (string)($record['version'] ?? '') : '';
    $seen = $folders = [];
    $best = null;
    foreach (release_watch($data) as $dir) {
        $state = ['folder' => $dir, 'own' => $dir === rtrim($data, '/') . '/release', 'ok' => @is_dir($dir) && @is_readable($dir), 'version' => '', 'note' => ''];
        foreach ($state['ok'] ? release_files($dir) : [] as $path) {
            $size = (int)@filesize($path);
            $time = (int)@filemtime($path);
            if (!@is_readable($path)) { $state['note'] = 'fail on olemas, aga NAS ei saa seda lugeda (kasutajal lehemeister ei ole õigust)'; continue; }
            $row = $known[$path] ?? null;
            if (!is_array($row) || ($row['size'] ?? -1) !== $size || ($row['mtime'] ?? -1) !== $time) $row = ['size' => $size, 'mtime' => $time, 'since' => time(), 'version' => ''];
            if ((string)$row['version'] === '') $row['version'] = $size > MAX_RELEASE ? '' : exe_version($path);
            if ((string)$row['version'] !== '' && empty($row['whole']) && time() - (int)($row['checked'] ?? 0) >= 15) { $row['whole'] = exe_whole($path, $size); $row['checked'] = time(); }
            $seen[$path] = $row;
            $version = (string)$row['version'];
            if ($version === '') { $state['note'] = 'fail on olemas, aga see ei ole Lehemeisteri programm või on alles poolik'; continue; }
            if (empty($row['whole'])) { $state['note'] = 'Lehemeister ' . $version . ' on alles poolik (kopeerimine käib või jäi seisma)'; continue; }
            if ($state['version'] === '' || version_compare($version, $state['version'], '>')) $state['version'] = $version;
            // Omaniku eemaldatud või nurjunud fail: ise uuesti ei võeta (nurjunut proovitakse tunni pärast), nupust võetakse.
            if (!$manual && (!empty($row['ignored']) || time() - (int)($row['failed'] ?? 0) < 3600)) continue;
            if ($path === $served) {
                // Kasutusel fail ise. Kausta üle kirjutatud fail (kirje enam ei vasta) võetakse kasutusele ka sama või vanema versiooniga.
                $changed = $info === null || (!isset($info['mtime']) && $time > (int)($info['time'] ?? 0) + 120);
                if (!$changed) continue;
            } elseif ($current !== '' && version_compare($version, $current, '<=')) {
                // Sama fail samas kaustas kirjutati uuesti (nt kopeerimine jäi vahepeal seisma): sama versioon võetakse uuesti.
                $renewed = $path === ($record['from'] ?? '') && $version === $current && ($size !== (int)$record['size'] || $time !== (int)($record['mtime'] ?? 0));
                if (!$renewed) continue;
            }
            if ($best === null || version_compare($version, $best['version'], '>')) $best = ['file' => $path] + $row;
        }
        $folders[] = $state;
    }
    if ($seen !== $known) @write_json($file, ['files' => $seen] + $before);
    return ['found' => $best, 'folders' => $folders];
}

function release_problem(string $data, string $text): void
{
    $file = rtrim($data, '/') . '/release-seen.json';
    $value = read_json($file, []);
    if (($value['problem'] ?? '') === $text) return;
    $value['problem'] = $text;
    write_json($file, $value);
}

/** Võtab leitud faili kasutusele: kopeerib (kui see on teises kaustas) ja kirjutab versiooni ning kontrollsumma. Null = ei õnnestunud. */
function release_failed(string $data, string $path): void
{
    $file = rtrim($data, '/') . '/release-seen.json';
    $seen = read_json($file, []);
    if (isset($seen['files'][$path])) { $seen['files'][$path]['failed'] = time(); write_json($file, $seen); }
}

function release_take(string $data, array $found, ?array $actor): ?array
{
    @set_time_limit(0);
    $gate = fopen($data . '/.release-lock', 'c');
    if ($gate === false || !flock($gate, LOCK_EX | LOCK_NB)) return null;
    $source = $found['file'];
    $dir = release_dir($data);
    $target = $dir . '/' . RELEASE_EXE;
    $same = function () use ($source, $found): bool { clearstatcache(); return @filesize($source) === $found['size'] && @filemtime($source) === $found['mtime']; };
    $work = $source;
    if ($source !== $target) {
        foreach (glob($dir . '/.uus-*.part') ?: [] as $stale) @unlink($stale);
        $work = $dir . '/.uus-' . bin2hex(random_bytes(4)) . '.part';
        if (!@copy($source, $work) || filesize($work) !== $found['size']) {
            @unlink($work);
            release_failed($data, $source);
            release_problem($data, 'Lehemeister ' . $found['version'] . ' on kaustas ' . dirname($source) . ', aga seda ei saanud kopeerida (kas kettal on ruumi?).');
            fclose($gate);
            return null;
        }
    }
    $sha = strtoupper((string)hash_file('sha256', $work));
    if (!$same() || $sha === '') { if ($work !== $source) @unlink($work); fclose($gate); return null; }
    $lock = fopen($data . '/.lock', 'c');
    flock($lock, LOCK_EX);
    $previous = read_json($dir . '/release.json', []);
    if ($work !== $source) {
        if (is_file($target)) @rename($target, $dir . '/eelmine-' . RELEASE_EXE);
        if (!@rename($work, $target)) { @unlink($work); release_failed($data, $source); release_problem($data, 'Uut programmi ei saanud salvestada kausta ' . $dir . '.'); fclose($lock); fclose($gate); return null; }
        @chmod($target, 0660);
        @touch($target, $found['mtime']);
    }
    clearstatcache();
    $by = $actor === null ? 'kaust ' . dirname($source) : (string)(($actor['name'] ?? '') !== '' ? $actor['name'] : $actor['email']);
    $info = ['version' => $found['version'], 'size' => filesize($target), 'mtime' => filemtime($target), 'sha' => $sha, 'time' => time(), 'by' => $by, 'from' => $source, 'previous' => (string)($previous['version'] ?? '')];
    write_json($dir . '/release.json', $info);
    release_chosen($data, $sha);
    release_problem($data, '');
    audit(auth_dir($data), $actor, 'Windowsi programm võetud ' . ($actor === null ? 'ise ' : '') . 'kasutusele kaustast ' . dirname($source) . ': versioon ' . $found['version'] . ', SHA-256 ' . $sha);
    fclose($lock);
    fclose($gate);
    return $info;
}

/** Kaustas on uuem programm: pärast vastuse saatmist oodatakse, kuni fail on muutumatu, ja võetakse see kasutusele. */
function release_auto_later(string $data): void
{
    $early = function_exists('fastcgi_finish_request');
    if (!$early) $GLOBALS['reply_length'] = true;
    register_shutdown_function(function () use ($data, $early) {
        if ($early) fastcgi_finish_request();
        else { while (ob_get_level() > 0) @ob_end_flush(); flush(); }
        ignore_user_abort(true);
        $wait = fopen($data . '/.release-wait', 'c');
        if ($wait === false || !flock($wait, LOCK_EX | LOCK_NB)) return; // teine päring juba ootab
        @set_time_limit(900);
        for ($i = 0; $i < 3; $i++) {
            $found = release_scan($data)['found'];
            if ($found === null) break;
            $left = $found['since'] + release_settle() - time();
            if ($left > 0) { sleep(min(60, $left)); continue; }
            release_take($data, $found, null);
            break;
        }
        fclose($wait);
    });
}

/** Kas programmi võib alla laadida ilma sisselogimiseta ka väljastpoolt kohtvõrku (Haldus → Seaded → Ligipääs; vaikimisi jah). */
function public_download(string $data): bool
{
    return (load_settings(auth_dir($data))['public_download'] ?? true) !== false;
}

/** Paigaldusfail, mis laadib programmi samast NAS-ist, kust see fail ise alla laaditi. */
function installer_text(): string
{
    $text = str_replace("\r\n", "\n", (string)@file_get_contents(__DIR__ . '/Paigalda-Lehemeister.cmd'));
    $host = (string)($_SERVER['HTTP_HOST'] ?? '');
    $path = rtrim(str_replace('\\', '/', dirname((string)($_SERVER['SCRIPT_NAME'] ?? '/'))), '/') . '/api.php';
    // Host-päis läheb käivitatavasse faili: lubatud on ainult hostinimi ja port.
    if (preg_match('/^[A-Za-z0-9](?:[A-Za-z0-9.\-]{0,251}[A-Za-z0-9])?(?::\d{1,5})?$/D', $host) === 1 && preg_match('#^[A-Za-z0-9/_.\-]+$#D', $path) === 1) {
        $text = (string)preg_replace('/^\$nas = \'[^\']*\'$/m', '$nas = \'' . (is_https() ? 'https' : 'http') . '://' . $host . $path . '\'', $text, 1);
    }
    // 1.34.0: IP-aadressiga varuserver – paigaldusfail usaldab ainult seda ühte sertifikaati.
    $config = is_https() ? backup_config(auth_dir($GLOBALS['data'])) : [];
    if (preg_match('/^[A-F0-9]{64}$/D', (string)($config['own_cert'] ?? '')) === 1) $text = (string)preg_replace('/^\$cert = \'\'$/m', '$cert = \'' . $config['own_cert'] . '\'', $text, 1);
    return str_replace("\n", "\r\n", $text);
}

/** Kas fail on ZIP, mille sisukorras on Calculaator.exe (kalkulaatori valmis kaust kokku pakituna). */
function is_calculator_zip(string $file): bool
{
    $handle = @fopen($file, 'rb');
    if ($handle === false) return false;
    $start = (string)fread($handle, 4);
    $size = filesize($file);
    $span = (int)min($size, 4 * 1024 * 1024);
    fseek($handle, $size - $span);
    $tail = (string)fread($handle, $span);
    fclose($handle);
    // Sisukord (central directory) on ZIP-i lõpus; failinimed on seal lahtise tekstina.
    return $start === "PK\x03\x04" && strpos($tail, "PK\x01\x02") !== false && stripos($tail, 'Calculaator.exe') !== false;
}

/**
 * Windowsi EXE-faili versioon kujul 1.13.17 (sama, mida näitab Explorer ja loeb programmi uuendus: PE-faili versiooniressurss RT_VERSION);
 * tühi, kui fail ei ole Windowsi programm või versiooni ei leitud. Ressurss loetakse PE ressursitabeli kaudu, mitte baidijada otsides:
 * ühefailises programmis on enne ka .NET-i enda versiooniplokke (19.12.2026: esimene leid oli 8.0.x, õige 1.13.16 alles hiljem).
 */
function exe_version(string $file): string
{
    $handle = @fopen($file, 'rb');
    if ($handle === false) return '';
    $read = function (int $offset, int $length) use ($handle): string {
        if ($offset < 0 || $length <= 0 || $length > 1048576 || fseek($handle, $offset) !== 0) return '';
        $data = fread($handle, $length);
        return $data === false ? '' : $data;
    };
    $version = '';
    $head = $read(0, 64);
    $pe = strlen($head) === 64 && substr($head, 0, 2) === 'MZ' ? unpack('V', substr($head, 60, 4))[1] : -1;
    $coff = $pe > 0 ? $read($pe, 24) : '';
    if (strlen($coff) === 24 && substr($coff, 0, 4) === "PE\0\0") {
        $sections = unpack('v', substr($coff, 6, 2))[1];
        $optional = unpack('v', substr($coff, 20, 2))[1];
        $table = $read($pe + 24 + $optional, min($sections, 96) * 40);
        for ($i = 0; $i + 40 <= strlen($table) && $version === ''; $i += 40) {
            if (rtrim(substr($table, $i, 8), "\0") !== '.rsrc') continue;
            $s = unpack('Vvsize/Vva/Vrsize/Vrptr', substr($table, $i + 8, 16));
            // Kataloog: tüüp 16 (RT_VERSION) -> esimene nimi -> esimene keel -> andmekirje (RVA, suurus).
            $entry = function (int $directory, ?int $id) use ($read, $s): int {
                $header = $read($s['rptr'] + $directory, 16);
                if (strlen($header) !== 16) return -1;
                $count = unpack('vnamed/vids', substr($header, 12, 4));
                $rows = $read($s['rptr'] + $directory + 16, min($count['named'] + $count['ids'], 512) * 8);
                for ($k = 0; $k + 8 <= strlen($rows); $k += 8) {
                    $row = unpack('Vid/Voffset', substr($rows, $k, 8));
                    if ($id === null || $row['id'] === $id) return $row['offset'];
                }
                return -1;
            };
            $type = $entry(0, 16);
            $name = $type >= 0 && ($type & 0x80000000) ? $entry($type & 0x7FFFFFFF, null) : -1;
            $language = $name >= 0 && ($name & 0x80000000) ? $entry($name & 0x7FFFFFFF, null) : -1;
            if ($language < 0 || ($language & 0x80000000)) break;
            $data = $read($s['rptr'] + $language, 8);
            if (strlen($data) !== 8) break;
            $where = unpack('Vrva/Vsize', $data);
            $block = $read($s['rptr'] + $where['rva'] - $s['va'], min($where['size'], 65536));
            $at = strpos($block, "\xBD\x04\xEF\xFE");
            if ($at === false || $at + 16 > strlen($block)) break;
            $parts = unpack('Vstruct/Vms/Vls', substr($block, $at + 4, 12));
            $major = $parts['ms'] >> 16; $minor = $parts['ms'] & 0xFFFF; $build = $parts['ls'] >> 16; $revision = $parts['ls'] & 0xFFFF;
            if ($major >= 1) $version = $major . '.' . $minor . '.' . $build . ($revision !== 0 ? '.' . $revision : '');
        }
    }
    fclose($handle);
    return $version;
}

const KEEP_ERROR_DAYS = 90;
const KEEP_ERRORS = 5000;

function error_folder(string $data): string
{
    $folder = rtrim($data, '/') . '/errors';
    ensure_dir($folder);
    return $folder;
}

function error_names(string $folder): array
{
    $names = array_values(array_filter(scandir($folder) ?: [], fn($f) => preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}\.json$/', $f) === 1));
    sort($names);
    return $names;
}

/** Üle 90 päeva vanad ja üle 5000 kirje (vanimad) kustutatakse. */
function prune_errors(string $folder): void
{
    $names = error_names($folder);
    $limit = date('Ymd-His', time() - KEEP_ERROR_DAYS * 86400);
    while (count($names) > 0 && (strcmp($names[0], $limit) < 0 || count($names) > KEEP_ERRORS)) @unlink($folder . '/' . array_shift($names));
}

/** Kustutab kirjed; tagastab, mitu neist oli olemas. */
function delete_errors(string $data, array $ids): int
{
    $count = 0;
    foreach ($ids as $id) if (is_file(error_folder($data) . '/' . $id . '.json') && @unlink(error_folder($data) . '/' . $id . '.json')) $count++;
    return $count;
}

function error_text(array $in, string $key, int $max): string
{
    $value = $in[$key] ?? '';
    if (!is_string($value)) return '';
    $value = str_replace("\0", '', $value);
    return strlen($value) > $max ? cut_utf8($value, $max) . '…' : $value;
}

/** 1.16.0: lõikab baitide kaupa, aga mitte mitmebaidise tähe (õ, ä, kirillitsa) keskelt: poolik täht rikkus kogu faili. */
function cut_utf8(string $value, int $max): string
{
    if (strlen($value) <= $max) return $value;
    while ($max > 0 && (ord($value[$max]) & 0xC0) === 0x80) $max--;
    return substr($value, 0, $max);
}

function read_error(string $file): ?array
{
    $text = @file_get_contents($file);
    $value = $text === false ? null : json_decode($text, true);
    return is_array($value) ? $value : null;
}

// ---- Jagatud painutused (kasutaja soov 21.12.2026: "edasta painutus" teisele kasutajale küsimusega, tema vaatab, muudab,
// kommenteerib ja saadab tagasi; või parandusettepanek programmeerijale). NAS on vahejaam: üks kaust sõnumi kohta
// (shares/<id>/message.json + files/<n>-<nimi>), saaja ja saatja näevad, administraator näeb ettepanekuid (Haldus → Ettepanekud).
const KEEP_SHARE_DAYS = 365;
const MAX_SHARE_FILE = 100 * 1024 * 1024;
const MAX_SHARE_FILES = 4;
const MAX_DRAWING_FILES = 10;
const SHARE_PREVIEW_FILE = 'eelvaade.png';
// 1.16.0 (kasutaja 22.12.2026: "postkast + chat"): reaktsioonid, kohalolek, „kirjutab“ ja loendi pikkus.
const SHARE_REACTIONS = ['👍', '❤️', '😂', '😮', '😢', '🙏', '✅'];
const SHARE_ONLINE_SECONDS = 90;
const SHARE_TYPING_SECONDS = 7;
const SHARE_LIST_LIMIT = 300;
const SHARE_LIST_MAX = 1000;

function check_share_file_limit(array $files, bool $drawing): void
{
    if (!$drawing) {
        if (count($files) > MAX_SHARE_FILES) fail(400, 'Ühes painutuse sõnumis saab olla kuni neli manust.');
        return;
    }
    $previews = count(array_filter($files, fn($file) => fold($file['name']) === SHARE_PREVIEW_FILE));
    if ($previews > 1 || count($files) - $previews > MAX_DRAWING_FILES) {
        fail(400, 'Jooniseküsimusele saab lisada kuni 10 faili ja ühe märgitud eelvaate.');
    }
}

function share_folder(string $data): string
{
    $folder = rtrim($data, '/') . '/shares';
    ensure_dir($folder);
    return $folder;
}

function share_id($value): string
{
    $id = (string)$value;
    if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/', $id) !== 1) fail(400, 'Vigane sõnumi tunnus.');
    return $id;
}

function share_file_name($value): string
{
    $name = basename(str_replace('\\', '/', (string)$value));
    $name = preg_replace('/[^\p{L}\p{N} ._\-()+]/u', '_', $name) ?? '';
    $name = trim($name, " .");
    if ($name === '' || strlen($name) > 180) fail(400, 'Vigane failinimi.');
    return $name;
}

// 1.18.0 (kasutaja 23.12.2026: vestluses peab saama saata mis tahes faile – tekst, ZIP, kaust ZIP-ina): faili liiki ei piirata,
// välja arvatud programmid ja skriptid, mis saaja arvutis topeltklõpsuga käivituksid. Sama loend on Windowsi programmis ja
// veebilehel (DxfSorter.Core ChatBoard.BlockedExtensions). Sellise faili saab saata ZIP-i pakituna.
const SHARE_BLOCKED_EXT = ['exe', 'com', 'bat', 'cmd', 'scr', 'pif', 'msi', 'msp', 'msix', 'appx', 'ps1', 'psm1', 'vbs', 'vbe', 'js', 'jse',
    'wsf', 'wsh', 'hta', 'lnk', 'url', 'reg', 'dll', 'sys', 'cpl', 'msc', 'jar', 'application', 'gadget', 'php', 'phtml', 'phar'];

function share_blocked_name(string $name): bool
{
    return in_array(strtolower(pathinfo(rtrim($name, ' .'), PATHINFO_EXTENSION)), SHARE_BLOCKED_EXT, true);
}

function share_owner_file(string $dir): string { return $dir . '/owner.txt'; }

function read_share(string $dir): ?array
{
    $text = @file_get_contents($dir . '/message.json');
    $value = $text === false ? null : json_decode($text, true);
    return is_array($value) ? $value : null;
}

function same_email(string $a, string $b): bool { return fold($a) !== '' && fold($a) === fold($b); }

function share_topic_file(): string
{
    global $data;
    return rtrim($data, '/') . '/share-topics.json';
}

function share_topics(): array
{
    static $topics;
    return $topics ??= read_json(share_topic_file(), [
        'general' => ['id' => 'general', 'name' => 'Üldine', 'parent' => '', 'everyone' => true, 'members' => [], 'closed' => false],
    ]);
}

function topic_allows(string $id, array $user, bool $writing = false): bool
{
    $topics = share_topics();
    $email = fold((string)($user['email'] ?? ''));
    // Kanal ja alamteema lubavad mõlemad ligipääsu. Vana või tundmatu ID jääb suletuks.
    for ($depth = 0; $depth < 2; $depth++) {
        $topic = $topics[$id] ?? null;
        if ($topic === null || ($writing && ($topic['closed'] ?? false))) return false;
        if (!($topic['everyone'] ?? false) && !in_array($email, $topic['members'] ?? [], true)) return false;
        $id = (string)($topic['parent'] ?? '');
        if ($id === '') return true;
    }
    return false;
}

function share_is_group(array $message): bool
{
    return !empty($message['group_members']);
}

/** Vestluse võti vaataja vaatest (sama reegel mis klientides): kanal, rühm või teine inimene. */
function share_conversation_key(array $message, array $user): string
{
    if (($message['topic'] ?? '') !== '') return 'c:' . $message['topic'];
    if (share_is_group($message)) {
        $members = array_map('fold', $message['group_members']);
        sort($members, SORT_STRING);
        return 'g:' . implode(',', $members);
    }
    $from = fold((string)($message['from']['email'] ?? ''));
    return 'u:' . ($from === fold((string)($user['email'] ?? '')) ? fold((string)($message['to']['email'] ?? '')) : $from);
}

function share_thread_members(string $folder, string $thread): array
{
    $keys = [];
    foreach (share_messages($folder) as $message) {
        if (($message['thread'] ?? $message['id']) !== $thread || !share_is_group($message)) continue;
        foreach ($message['group_members'] as $member) $keys[$member] = true;
    }
    return array_keys($keys);
}

function channel_read_path(array $message, array $user): string
{
    global $data;
    return rtrim($data, '/') . '/shares/' . $message['id'] . '/read-' . hash('sha256', fold((string)$user['email']));
}

function share_is_read(array $message, array $user): bool
{
    if (($message['topic'] ?? '') === '' && !share_is_group($message)) return (bool)($message['read'] ?? false);
    return is_file(channel_read_path($message, $user));
}

function share_is_unread(array $message, array $user): bool
{
    if (share_hidden($message, $user) || share_archived($message, $user)) return false;
    $incoming = ($message['topic'] ?? '') !== '' || share_is_group($message)
        ? !same_email((string)($message['from']['email'] ?? ''), (string)$user['email'])
        : same_email((string)($message['to']['email'] ?? ''), (string)$user['email']);
    return $incoming && !share_is_read($message, $user);
}

function share_visible(array $message, array $user): bool
{
    $topic = (string)($message['topic'] ?? '');
    if ($topic !== '') return topic_allows($topic, $user);
    if (share_is_group($message)) return in_array(fold((string)($user['email'] ?? '')), $message['group_members'], true);
    $me = (string)($user['email'] ?? '');
    return same_email((string)($message['from']['email'] ?? ''), $me) || same_email((string)($message['to']['email'] ?? ''), $me);
}

/** 1.13.57: kasutaja kustutas sõnumi oma postkastist (teise osapoole postkastis jääb alles). */
function share_hidden(array $message, array $user): bool
{
    foreach ($message['hidden'] ?? [] as $email) if (same_email((string)$email, (string)($user['email'] ?? ''))) return true;
    return false;
}

/** 1.13.59: kasutaja arhiveeris sõnumi (kaob saabunute ja saadetute alt ega loe uute hulka, jääb NAS-i). */
function share_archived(array $message, array $user): bool
{
    foreach ($message['archived_by'] ?? [] as $email) if (same_email((string)$email, (string)($user['email'] ?? ''))) return true;
    return false;
}

/** Saadetud operaatori nimi konto nimekirjast; tundmatu nimi jäetakse ära. */
function share_operator(array $user, $wanted): string
{
    if (!is_string($wanted) || trim($wanted) === '') return '';
    foreach (operator_list($user['operators'] ?? []) as $name) if (fold($name) === fold(trim($wanted))) return $name;
    return '';
}

function public_share(array $message, array $user): array
{
    $message['kind'] = ($message['job']['kind'] ?? '') === 'drawing' ? 'drawing' : 'bend';
    if ($message['kind'] === 'drawing' && ($message['job']['marked_file'] ?? '') !== '') {
        $message['marked_file'] = $message['job']['marked_file'];
        $message['marked_page'] = (int)($message['job']['marked_page'] ?? 1);
    }
    share_job_info($message);
    unset($message['job']);
    return share_decorate($message, $user);
}

/**
 * 1.16.0: vestlusakna jaoks vajalik info seadistusest. plain = vestlusaknast saadetud tavasõnum; bend = Painutuse seadistuse
 * lühiinfo kaardile (rühmas ja kanalil märgib server liigi "drawing", seetõttu sisu järgi).
 */
function share_job_info(array &$message): void
{
    $job = $message['job'] ?? null;
    if (!is_array($job)) return;
    if (!empty($job['plain'])) $message['plain'] = true;
    if (!is_array($job['rows'] ?? null) || $job['rows'] === []) return;
    $bend = [];
    foreach (['summary', 'verdict', 'reason', 'tools'] as $key) {
        $value = $job[$key] ?? '';
        $bend[$key] = is_string($value) ? cut_utf8($value, 600) : '';
    }
    $message['bend'] = $bend;
}

/** Kasutajale näidatavad väljad: loetud, arhiveeritud, minu oma, reaktsioonid ja (oma sõnumil) kes on näinud. */
function share_decorate(array $message, array $user): array
{
    $me = fold((string)($user['email'] ?? ''));
    $message['mine'] = same_email((string)($message['from']['email'] ?? ''), (string)($user['email'] ?? ''));
    $reactions = [];
    foreach (is_array($message['reactions'] ?? null) ? $message['reactions'] : [] as $email => $emoji) {
        if (!in_array($emoji, SHARE_REACTIONS, true)) continue;
        $key = fold((string)$email);
        $reactions[] = ['emoji' => $emoji, 'name' => share_names()['email'][$key] ?? '', 'mine' => $key === $me];
    }
    $message['reactions'] = $reactions;
    if ($message['mine']) $message['seen'] = share_seen($message, $user);
    $message['read'] = share_is_read($message, $user);
    $message['archived'] = share_archived($message, $user);
    unset($message['read_by'], $message['archived_by'], $message['hidden']);
    return $message;
}

/** Kasutajate nimed aadressi (fold) ja lugemismärgi räsi järgi; kord päringu kohta. */
function share_names(): array
{
    static $names;
    if ($names !== null) return $names;
    global $data;
    $names = ['email' => [], 'hash' => []];
    foreach (load_users(auth_dir($data)) as $person) {
        $email = fold((string)($person['email'] ?? ''));
        if ($email === '') continue;
        $name = (string)($person['name'] ?? '') !== '' ? (string)$person['name'] : (string)$person['email'];
        $names['email'][$email] = $name;
        $names['hash'][hash('sha256', $email)] = $name;
    }
    return $names;
}

/** Kes on minu sõnumit näinud: otsesõnumil saaja, rühmas ja kanalil lugemismärkide järgi. */
function share_seen(array $message, array $user): array
{
    global $data;
    if (($message['topic'] ?? '') === '' && !share_is_group($message)) {
        if (!($message['read'] ?? false)) return [];
        $to = fold((string)($message['to']['email'] ?? ''));
        return [share_names()['email'][$to] ?? (string)($message['to']['name'] ?? '')];
    }
    $seen = [];
    $me = hash('sha256', fold((string)($user['email'] ?? '')));
    foreach (glob(share_folder($data) . '/' . $message['id'] . '/read-*') ?: [] as $file) {
        $hash = substr(basename($file), 5);
        if ($hash !== $me && isset(share_names()['hash'][$hash])) $seen[] = share_names()['hash'][$hash];
    }
    sort($seen);
    return $seen;
}

/**
 * Muudatuse tempel: avatud vestlusaken laadib loendi uuesti ainult siis, kui see muutub. Loetuks märkimised ja eelistused on eraldi
 * templis (.reads), sest neid on palju ja klient võib nende järel harvemini uuesti laadida (NAS-i koormus).
 */
function share_stamp(string $folder, string $kind = '.stamp'): string
{
    clearstatcache(true, $folder . '/' . $kind);
    $value = is_file($folder . '/' . $kind) ? (string)@file_get_contents($folder . '/' . $kind) : '';
    return $value === '' ? '0' : $value;
}

function share_touch(string $folder, string $kind = '.stamp'): void
{
    @file_put_contents($folder . '/' . $kind, sprintf('%.6f', microtime(true)) . '-' . bin2hex(random_bytes(3)), LOCK_EX);
}

/** Loe, muuda ja kirjuta lukuga (lugemine, reaktsioon ja olek ei kirjuta üksteist üle). Null, kui sõnumit pole. */
function share_edit(string $dir, callable $change): ?array
{
    if (!is_file($dir . '/message.json')) return null;
    $lock = fopen($dir . '/.lock', 'c');
    if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Sõnumit ei saanud muutmiseks lukustada.');
    try {
        $message = read_share($dir);
        if ($message === null) return null;
        $changed = $change($message);
        if ($changed !== $message) write_json($dir . '/message.json', $changed);
        return $changed;
    } finally {
        fclose($lock);
    }
}

/** Märgib saabunud sõnumi selle kasutaja jaoks loetuks. True, kui midagi muutus. */
function share_mark_read(array $message, array $user): bool
{
    global $data;
    if (!share_is_unread($message, $user)) return false;
    if (($message['topic'] ?? '') !== '' || share_is_group($message)) {
        if (file_put_contents(channel_read_path($message, $user), '1', LOCK_EX) === false) fail(500, 'Lugemisolekut ei saanud salvestada.');
    } else {
        share_edit(share_folder($data) . '/' . $message['id'], function (array $m) {
            $m['read'] = true;
            $m['read_time'] = time();
            return $m;
        });
    }
    return true;
}

/** Kas mõlemad osalised on sõnumi oma postkastist kustutanud. */
function share_all_hidden(array $message): bool
{
    if (($message['topic'] ?? '') !== '' || share_is_group($message)) return false;
    foreach ([(string)($message['from']['email'] ?? ''), (string)($message['to']['email'] ?? '')] as $party)
        if (!share_hidden($message, ['email' => $party])) return false;
    return true;
}

/** Kustutab sõnumi koos joonistega. */
function share_remove(string $dir): void
{
    foreach (glob($dir . '/files/*') ?: [] as $file) @unlink($file);
    @rmdir($dir . '/files');
    foreach (glob($dir . '/*') ?: [] as $file) @unlink($file);
    @unlink($dir . '/.lock');
    @rmdir($dir);
}

/** Parandusettepanekud (kuni 500 uuemat). $user = kelle silmadega (peaserverisse saatmisel mitte kellegi). */
function suggestion_list(string $data, array $user = ['email' => '', 'role' => 'admin']): array
{
    $items = [];
    foreach (share_messages(share_folder($data)) as $message) {
        if (!($message['suggestion'] ?? false)) continue;
        if (count($items) < 500) $items[] = public_share($message, $user);
    }
    return $items;
}

function suggestion_mark(string $data, string $id, bool $done, string $note): bool
{
    if (is_home_main(auth_dir($data))) {
        $file = rtrim($data, '/') . '/suggestions.json';
        $rows = read_json($file, []);
        $hit = false;
        foreach ($rows as $i => $row) if (($row['id'] ?? '') === $id) { $rows[$i]['done'] = $done; $rows[$i]['done_note'] = $note; $hit = true; }
        if ($hit) write_json($file, $rows);
        return $hit;
    }
    $dir = share_folder($data) . '/' . $id;
    $message = read_share($dir);
    if ($message === null || !($message['suggestion'] ?? false) || ($message['topic'] ?? '') !== '') return false;
    share_edit($dir, function (array $m) use ($done, $note) {
        $m['done'] = $done;
        $m['done_note'] = $note;
        $m['done_time'] = time();
        return $m;
    });
    share_touch(share_folder($data));
    return true;
}

/** Võtab sõnumilt ettepaneku märgi; kui mõlemad osalised on sõnumi juba kustutanud, kaob see koos joonistega. */
function suggestion_remove(string $data, string $id): bool
{
    if (is_home_main(auth_dir($data))) {
        $file = rtrim($data, '/') . '/suggestions.json';
        $rows = read_json($file, []);
        $kept = array_values(array_filter($rows, fn($row) => ($row['id'] ?? '') !== $id));
        if (count($kept) === count($rows)) return false;
        write_json($file, $kept);
        return true;
    }
    $dir = share_folder($data) . '/' . $id;
    $message = read_share($dir);
    if ($message === null || !($message['suggestion'] ?? false)) return false;
    $message = share_edit($dir, function (array $m) { $m['suggestion'] = false; return $m; });
    if ($message !== null && share_all_hidden($message)) share_remove($dir);
    share_touch(share_folder($data));
    return true;
}

/** Kohalolek: avatud vestlusaken ja programmi märgutuli (kord minutis) värskendavad. */
function share_presence(string $folder, array $user): void
{
    $email = fold((string)($user['email'] ?? ''));
    $file = $folder . '/presence/' . hash('sha256', $email) . '.json';
    clearstatcache(true, $file);
    if (is_file($file) && (int)filemtime($file) > time() - 20) return;
    ensure_dir($folder . '/presence');
    @file_put_contents($file, json_encode(['email' => $email]), LOCK_EX);
}

function share_online(string $folder): array
{
    $online = [];
    foreach (glob($folder . '/presence/*.json') ?: [] as $file) {
        clearstatcache(true, $file);
        if ((int)@filemtime($file) < time() - SHARE_ONLINE_SECONDS) continue;
        $value = json_decode((string)@file_get_contents($file), true);
        if (is_string($value['email'] ?? null)) $online[] = $value['email'];
    }
    return $online;
}

/** Kes kirjutab vestlustes, kus ma olen; võti on vaataja vaatest (u:aadress, g:liikmed, c:kanal). */
function share_typing_for(string $folder, array $user): array
{
    $me = fold((string)($user['email'] ?? ''));
    $list = [];
    foreach (glob($folder . '/typing/*.json') ?: [] as $file) {
        $entry = json_decode((string)@file_get_contents($file), true);
        if (!is_array($entry) || (int)($entry['until'] ?? 0) < time() || (string)($entry['from'] ?? '') === $me) continue;
        if (($entry['topic'] ?? '') !== '') {
            if (!topic_allows((string)$entry['topic'], $user)) continue;
            $key = 'c:' . $entry['topic'];
        } elseif (is_array($entry['members'] ?? null)) {
            if (!in_array($me, $entry['members'], true)) continue;
            $key = 'g:' . implode(',', $entry['members']);
        } else {
            if ((string)($entry['to'] ?? '') !== $me) continue;
            $key = 'u:' . $entry['from'];
        }
        $list[] = ['key' => $key, 'name' => share_names()['email'][$entry['from']] ?? ''];
    }
    return $list;
}

function share_prefs_file(string $folder, string $email): string { return $folder . '/prefs/' . hash('sha256', fold($email)) . '.json'; }

/** Kasutaja vestluste eelistused: kinnitatud ja vaigistatud vestlused, tärniga sõnumid. */
function share_prefs(string $folder, array $user): array
{
    $prefs = read_json(share_prefs_file($folder, (string)($user['email'] ?? '')), []);
    return ['conversations' => is_array($prefs['conversations'] ?? null) ? $prefs['conversations'] : [],
        'stars' => is_array($prefs['stars'] ?? null) ? array_values($prefs['stars']) : []];
}

function share_prefs_public(array $prefs): array
{
    return ['conversations' => (object)$prefs['conversations'], 'stars' => $prefs['stars']];
}

/** Üle aasta vanad sõnumid kustutatakse koos failidega. */
function prune_shares(string $folder): void
{
    $limit = date('Ymd-His', time() - KEEP_SHARE_DAYS * 86400);
    foreach (scandir($folder) ?: [] as $name) {
        if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/', $name) !== 1 || strcmp($name, $limit) >= 0) continue;
        $dir = $folder . '/' . $name;
        foreach (glob($dir . '/files/*') ?: [] as $file) @unlink($file);
        @rmdir($dir . '/files');
        foreach (glob($dir . '/*') ?: [] as $file) @unlink($file);
        @unlink($dir . '/.lock');
        @rmdir($dir);
    }
}

function share_messages(string $folder): array
{
    $items = [];
    foreach (array_reverse(scandir($folder) ?: []) as $name) {
        if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/', $name) !== 1) continue;
        $message = read_share($folder . '/' . $name);
        if ($message !== null) $items[] = $message;
    }
    return $items;
}

require __DIR__ . '/auth.php';
require __DIR__ . '/varu.php';

// 1.31.0: varu-NAS vastab väljast ainult seansi kontrollile ja põhi-NAS-ile; muu kehtib „allow_remote“ järgi.
$mirrorOpen = in_array((string)($_GET['a'] ?? ''), ['auth_state', 'mirror_put'], true) && is_mirror(auth_dir($data));
// 1.33.0 (kasutaja 24.12.2026: "igalt poolt … ei ole vaja eraldi parooli, et sealt see alla laeks"): programmi allalaadimine on avatud.
// 1.35.0: varuserveri haldus avaneb kodusest võrgust ja ettevõtte võrgust (sama avalik aadress, kust põhi-NAS ühendust võtab).
$mirrorOpen = $mirrorOpen || (is_mirror(auth_dir($data)) && company_client(auth_dir($data)));
$outside = !is_local_client($_SERVER['REMOTE_ADDR'] ?? '');
$mirrorOpen = $mirrorOpen || (in_array((string)($_GET['a'] ?? 'ping'), ['ping', 'release_get', 'installer'], true) && public_download($data));
if (!$mirrorOpen && !is_local_client($_SERVER['REMOTE_ADDR'] ?? '') && !(load_settings(auth_dir($data))['allow_remote'] ?? false)) fail(403, 'Andmebaas on kättesaadav ainult kohtvõrgust.');

$root = rtrim($data, '/') . '/files';
ensure_dir($root);
$action = (string)($_GET['a'] ?? 'ping');
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';

handle_backup($action, $data);
if ($action !== 'ping') backup_tick($data);

// release_get on nagu ping ilma sisselogimiseta: paigaldaja (Paigalda-Lehemeister.cmd) ja programmi uuendus laadivad EXE enne sisselogimist.
if ($action !== 'ping' && $action !== 'release_get' && $action !== 'calc_get' && $action !== 'installer') {
    handle_auth($action, $data);
    // Andmed ainult sisseloginud kasutajale; muutmine ainult Lehemeistri lehelt.
    $user = require_user(auth_dir($data));
    if ($method === 'POST') require_post_header();
}

switch ($action) {
    case 'ping':
        // update_folder: Windowsi programmi uuenduste kaust (Haldus → Seaded, kasutaja soov 16.12.2026: uuendused NAS-ist).
        // release_pending (1.39.0): kaustas on uuem programm, mis läheb kohe kasutusse; programm küsib mõne sekundi pärast uuesti.
        $fresh = release_auto($data) ? release_scan($data)['found'] : null;
        if ($fresh !== null) release_auto_later($data);
        reply(200, ['ok' => true, 'store' => 'nas', 'version' => API_VERSION, 'auth' => true, 'time' => time(),
            'update_folder' => $outside ? '' : (string)(load_settings(auth_dir($data))['update_folder'] ?? ''), 'license_days' => LICENSE_DAYS,
            'release_pending' => (string)($fresh['version'] ?? ''),
            'release' => (function () use ($data) {
                $info = release_info($data);
                return $info === null ? null : ['version' => $info['version'], 'size' => (int)$info['size'], 'sha' => $info['sha'], 'time' => (int)($info['time'] ?? 0)];
            })(),
            'calculator' => (function () use ($data) {
                $info = release_info($data, 'calc');
                return $info === null ? null : ['version' => $info['version'], 'size' => (int)$info['size'], 'sha' => $info['sha'], 'time' => (int)($info['time'] ?? 0)];
            })()]);

    case 'installer':
        $text = installer_text();
        if ($text === '') fail(404, 'Paigaldusfaili ei ole paketis.');
        header('Content-Type: application/octet-stream');
        header('Content-Disposition: attachment; filename="Paigalda-Lehemeister.cmd"');
        header('Cache-Control: no-store');
        header('Content-Length: ' . strlen($text));
        echo $text;
        exit;

    // Windowsi programm NAS-ist (kasutaja soov 19.12.2026). Kohtvõrgu piirang kehtib nagu kogu api-l.
    case 'release_get':
    case 'calc_get':
        $kind = $action === 'calc_get' ? 'calc' : 'app';
        [$packName] = release_names($kind);
        $info = release_info($data, $kind);
        if ($info === null) fail(404, ($kind === 'calc' ? 'Kalkulaatorit' : 'Windowsi programmi') . ' ei ole NAS-i üles laaditud (Haldus → Kasutajad → Seaded).');
        $file = release_dir($data) . '/' . $packName;
        while (ob_get_level() > 0) ob_end_clean();
        @set_time_limit(0);
        header('Content-Type: application/octet-stream');
        header('Content-Disposition: attachment; filename="' . $packName . '"');
        header('Cache-Control: no-store');
        header('X-Sha: ' . $info['sha']);
        header('X-Version: ' . $info['version']);
        header('Content-Length: ' . filesize($file));
        readfile($file);
        exit;

    case 'release_put':
    case 'calc_put':
        $kind = $action === 'calc_put' ? 'calc' : 'app';
        [$packName, $recordName] = release_names($kind);
        require_post_header();
        // 1.29.0: programmi, mille kõik arvutid NAS-ist alla laadivad, paneb NAS-i ainult omanik.
        $admin = require_owner(auth_dir($data), $kind === 'calc' ? 'kalkulaatori üleslaadimine' : 'Windowsi programmi üleslaadimine');
        $id = preg_replace('/[^A-Za-z0-9]/', '', (string)($_GET['id'] ?? ''));
        $part = (int)($_GET['part'] ?? 0);
        $last = ($_GET['last'] ?? '1') === '1';
        if ($id === '' || strlen($id) > 40) fail(400, 'Üleslaadimise tunnus puudub.');
        $body = file_get_contents('php://input');
        if ($body === false || strlen($body) > MAX_PART) fail(413, 'Osa on liiga suur.');
        $uploads = $data . '/uploads';
        ensure_dir($uploads);
        $temp = $uploads . '/release-' . $kind . $id . '.part';
        $counter = $uploads . '/release-' . $kind . $id . '.n';
        $expected = is_file($counter) ? (int)file_get_contents($counter) : 0;
        if ($part === 0) {
            // Pooleli jäänud vanad üleslaadimised (üle ööpäeva) ei jää ketast täitma.
            foreach (glob($uploads . '/release-*') ?: [] as $stale) if (filemtime($stale) < time() - 86400) @unlink($stale);
            @unlink($temp);
            $expected = 0;
        }
        if ($part !== $expected) fail(409, 'Üleslaadimise osad on vales järjekorras.');
        if (file_put_contents($temp, $body, FILE_APPEND | LOCK_EX) === false) fail(500, 'Osa ei saanud salvestada.');
        clearstatcache(true, $temp);
        if (filesize($temp) > MAX_RELEASE) { @unlink($temp); @unlink($counter); fail(413, 'Fail on liiga suur.'); }
        file_put_contents($counter, (string)($part + 1));
        if (!$last) reply(200, ['ok' => true, 'part' => $part]);
        @unlink($counter);
        if ($kind === 'calc') {
            // Versioon tuleb failinimest (nt Calculaator-2.7.29.zip); ZIP-i seest NAS seda ei loe. Ilma numbrita on versiooniks üleslaadimise kuupäev.
            if (!is_calculator_zip($temp)) { @unlink($temp); fail(400, 'See ei ole kalkulaatori pakk: vaja on ZIP-faili, mille sees on Calculaator.exe (kaust valmis\\Calculaator kokku pakituna).'); }
            $version = preg_match('/^\d+(\.\d+){1,3}$/', (string)($_GET['v'] ?? '')) ? (string)$_GET['v'] : date('Y.m.d');
        } else {
            $version = exe_version($temp);
            if ($version === '') { @unlink($temp); fail(400, 'See ei ole Lehemeister.exe (Windowsi programmi versiooni ei leitud). Vali Build-Exe loodud kaustast Lehemeister.exe.'); }
            if (!exe_whole($temp, (int)filesize($temp))) { @unlink($temp); fail(400, 'Lehemeister.exe on poolik (faili lõpp puudub). Ehita või kopeeri see uuesti.'); }
        }
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        $dir = release_dir($data);
        $target = $dir . '/' . $packName;
        $previous = release_info($data, $kind);
        // Lehemeister.exe eelmine fail jääb varuks; kalkulaatori pakk on suur ja asendatakse.
        if (is_file($target)) { if ($kind === 'calc') @unlink($target); else @rename($target, $dir . '/eelmine-' . $packName); }
        if (!rename($temp, $target)) fail(500, 'Programmi ei saanud salvestada.');
        @chmod($target, 0660);
        clearstatcache();
        $info = ['version' => $version, 'size' => filesize($target), 'mtime' => filemtime($target), 'sha' => strtoupper(hash_file('sha256', $target)), 'time' => time(),
            'by' => (string)(($admin['name'] ?? '') !== '' ? $admin['name'] : $admin['email']), 'previous' => $previous === null ? '' : (string)$previous['version']];
        write_json($dir . '/' . $recordName, $info);
        if ($kind === 'app') {
            // Käsitsi üles laaditud versioon jääb kasutusse ka siis, kui kaustas on uuem.
            release_ignore_folders($data);
            release_chosen($data, $info['sha']);
        }
        audit(auth_dir($data), $admin, ($kind === 'calc' ? 'Kalkulaator' : 'Windowsi programm') . ' pandud NAS-i: versioon ' . $version . ', SHA-256 ' . $info['sha']);
        reply(200, ['ok' => true, 'release' => $info]);

    case 'release_delete':
    case 'calc_delete':
        [$packName, $recordName] = release_names($action === 'calc_delete' ? 'calc' : 'app');
        require_post_header();
        $admin = require_owner(auth_dir($data), 'programmi kustutamine NAS-ist');
        // 1.39.0: kaustades olevat faili ei võeta kohe ise uuesti kasutusele; uus fail (muu aeg või suurus) võetakse.
        if ($action === 'release_delete') release_remove($data);
        else {
            $dir = release_dir($data);
            foreach ([$packName, 'eelmine-' . $packName, $recordName] as $name) @unlink($dir . '/' . $name);
        }
        audit(auth_dir($data), $admin, ($action === 'calc_delete' ? 'Kalkulaator' : 'Windowsi programm') . ' kustutatud NAS-ist');
        reply(200, ['ok' => true]);

    // 1.33.0: kausta kopeeritud Lehemeister.exe võetakse kasutusele (versioon ja kontrollsumma loetakse failist).
    case 'release_adopt':
        require_post_header();
        $admin = require_owner(auth_dir($data), 'Windowsi programmi kasutuselevõtt');
        $found = release_scan($data, true)['found'];
        if ($found === null) fail(404, 'Kaustas ei ole uut Lehemeister.exe faili.');
        $info = release_take($data, $found, $admin);
        if ($info === null) fail(409, 'Faili alles kopeeritakse või seda ei saanud lugeda. Proovi mõne sekundi pärast uuesti.');
        reply(200, ['ok' => true, 'release' => $info]);

    // 1.39.0: kas kausta pandud uuem programm läheb ise kasutusse.
    case 'release_auto_set':
        require_post_header();
        $admin = require_owner(auth_dir($data), 'uuenduste ise kasutusele võtmine');
        $lock = auth_lock(auth_dir($data));
        $settings = load_settings(auth_dir($data));
        $settings['release_auto'] = (json_body()['on'] ?? true) === true;
        write_json(auth_dir($data) . '/settings.json', $settings);
        fclose($lock);
        audit(auth_dir($data), $admin, 'Kausta pandud uus programm läheb ise kasutusele: ' . ($settings['release_auto'] ? 'jah' : 'ei'));
        reply(200, release_folder_state($data));

    // 1.13.33: programmifailide kaust NAS-is; 1.13.38: suvalises jagatud kaustas (paketi PHP open_basedir lubab /volume1–4, õigused annab DSM).
    case 'release_folder':
        require_admin(auth_dir($data));
        reply(200, release_folder_state($data));

    case 'release_folder_set':
        require_post_header();
        $admin = require_owner(auth_dir($data), 'programmifailide kausta muutmine');
        $body = json_decode((string)file_get_contents('php://input'), true);
        $folder = rtrim(str_replace('\\', '/', trim((string)(is_array($body) ? ($body['folder'] ?? '') : ''))), '/');
        if ($folder !== '') {
            // 1.13.38 (kasutaja 21.12.2026): suvaline jagatud kaust (nt /volume1/Lehemeister/Update), mitte ainult "Lehemeister".
            // Kirjutada saab ainult sinna, kuhu DSM annab paketi kasutajale "lehemeister" õiguse (proovikirjutus allpool).
            if (strlen($folder) > 200 || !preg_match('#^/volume\d+/[^/\x00-\x1f:*?"<>|@\#]+(/[^/\x00-\x1f:*?"<>|]+)+$#', $folder) || preg_match('#/\.\.?(/|$)#', $folder)) {
                fail(400, 'Kaust peab olema NAS-i jagatud kausta sees (vähemalt üks alamkaust), nt /volume1/Lehemeister/Update.');
            }
            if (!@is_dir($folder)) @mkdir($folder, 0775, true);
            $probe = $folder . '/.lehemeister-proov';
            if (!@is_dir($folder) || @file_put_contents($probe, 'x') === false) {
                fail(400, 'NAS ei luba Lehemeistril sellesse kausta kirjutada. DSM-is: Juhtpaneel → Jagatud kaust → vali jagatud kaust (tee teine osa, nt Lehemeister) → Muuda → Õigused → rippmenüüst „Süsteemi sisekasutaja“ → kasutajale "lehemeister" lugemis- ja kirjutusõigus. Kui NAS-i pakett on vanem kui 1.13.38, paigalda enne uus pakett. Kaust jäi muutmata.');
            }
            @unlink($probe);
        }
        @set_time_limit(0);
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        $old = release_path($data);
        $new = $folder === '' ? rtrim($data, '/') . '/release' : $folder;
        ensure_dir($new);
        if ($old !== $new) {
            // Enne kopeeritakse kõik failid uude kausta ja kontrollitakse suurust; vanad kustutatakse alles pärast seadistuse salvestamist.
            $names = [RELEASE_EXE, 'eelmine-' . RELEASE_EXE, 'release.json', CALC_ZIP, 'calculator.json'];
            $moved = [];
            foreach ($names as $name) {
                if (!is_file($old . '/' . $name)) continue;
                if (!@copy($old . '/' . $name, $new . '/' . $name) || filesize($new . '/' . $name) !== filesize($old . '/' . $name)) {
                    foreach ($moved as $done) @unlink($new . '/' . $done);
                    @unlink($new . '/' . $name);
                    fail(500, 'Programmifaile ei saanud uude kausta kopeerida (kas kettal on ruumi?). Kaust jäi muutmata.');
                }
                @chmod($new . '/' . $name, 0664);
                @touch($new . '/' . $name, (int)filemtime($old . '/' . $name));
                $moved[] = $name;
            }
        }
        $setting = rtrim($data, '/') . '/release-folder.txt';
        if ($folder === '') @unlink($setting);
        elseif (file_put_contents($setting, $folder, LOCK_EX) === false) fail(500, 'Kausta seadistust ei saanud salvestada.');
        if ($old !== $new) foreach ($moved as $name) @unlink($old . '/' . $name);
        audit(auth_dir($data), $admin, 'Programmifailide kaust NAS-is muudetud: ' . ($folder === '' ? '(vaikimisi)' : $folder));
        reply(200, release_folder_state($data));

    case 'list':
        // store: failihoidla tunnus (1.13.32), vt store_id.
        reply(200, ['ok' => true, 'files' => list_files($root), 'store' => store_id($data, $root)]);

    case 'get':
        $relative = clean_path($_GET['p'] ?? null);
        $file = $root . '/' . $relative;
        if (!is_file($file)) fail(404, 'Faili ei ole: ' . $relative);
        header('Content-Type: application/octet-stream');
        header('Cache-Control: no-store');
        header('X-Sha: ' . sha_of($file));
        header('Content-Length: ' . filesize($file));
        readfile($file);
        exit;

    case 'put':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $relative = clean_path($_GET['p'] ?? null);
        $id = preg_replace('/[^A-Za-z0-9]/', '', (string)($_GET['id'] ?? ''));
        $part = (int)($_GET['part'] ?? 0);
        $last = ($_GET['last'] ?? '1') === '1';
        $base = (string)($_GET['base'] ?? '');
        if ($id === '' || strlen($id) > 40) fail(400, 'Üleslaadimise tunnus puudub.');
        $body = file_get_contents('php://input');
        if ($body === false || strlen($body) > MAX_PART) fail(413, 'Osa on liiga suur.');
        $uploads = $data . '/uploads';
        ensure_dir($uploads);
        $temp = $uploads . '/' . $id . '.part';
        $counter = $uploads . '/' . $id . '.n';
        $expected = is_file($counter) ? (int)file_get_contents($counter) : 0;
        if ($part === 0) {
            // 1.13.32: pooleli jäänud vanad üleslaadimised (üle ööpäeva) ei jää ketast täitma.
            foreach (array_merge(glob($uploads . '/*.part') ?: [], glob($uploads . '/*.n') ?: []) as $stale) if ((int)@filemtime($stale) < time() - 86400) @unlink($stale);
            @unlink($temp);
            $expected = 0;
        }
        if ($part !== $expected) fail(409, 'Üleslaadimise osad on vales järjekorras.');
        if (file_put_contents($temp, $body, FILE_APPEND | LOCK_EX) === false) fail(500, 'Osa ei saanud salvestada.');
        clearstatcache(true, $temp);
        if (filesize($temp) > MAX_FILE) { @unlink($temp); @unlink($counter); fail(413, 'Fail on liiga suur.'); }
        file_put_contents($counter, (string)($part + 1));
        if (!$last) reply(200, ['ok' => true, 'part' => $part]);
        @unlink($counter);
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        $target = $root . '/' . $relative;
        $current = sha_of($target);
        if ($base === 'new' && $current !== '') { @unlink($temp); fail(409, 'Fail on vahepeal NAS-is tekkinud: ' . $relative); }
        if ($base !== 'new' && $base !== 'any' && $current !== $base) { @unlink($temp); fail(409, 'Faili muudeti vahepeal teises arvutis: ' . $relative); }
        ensure_dir(dirname($target));
        backup($root, $relative);
        if (!rename($temp, $target)) fail(500, 'Faili ei saanud salvestada.');
        @chmod($target, 0660);
        reply(200, ['ok' => true, 'path' => $relative, 'sha' => sha_of($target), 'size' => filesize($target)]);

    case 'delete':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $relative = clean_path($_GET['p'] ?? null);
        $base = (string)($_GET['base'] ?? '');
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        $target = $root . '/' . $relative;
        if (!is_file($target)) reply(200, ['ok' => true]);
        if ($base !== 'any' && sha_of($target) !== $base) fail(409, 'Faili muudeti vahepeal teises arvutis: ' . $relative);
        backup($root, $relative);
        if (!unlink($target)) fail(500, 'Faili ei saanud kustutada.');
        reply(200, ['ok' => true]);

    case 'backups':
        $folder = $root . '/.backups';
        $items = [];
        foreach (is_dir($folder) ? (scandir($folder) ?: []) : [] as $name) {
            if ($name === '.' || $name === '..' || !str_contains($name, '@')) continue;
            $items[] = ['name' => $name, 'path' => str_replace('__', '/', substr($name, 0, strrpos($name, '@'))),
                'size' => filesize($folder . '/' . $name), 'mtime' => filemtime($folder . '/' . $name)];
        }
        usort($items, fn($a, $b) => $b['mtime'] <=> $a['mtime']);
        reply(200, ['ok' => true, 'backups' => $items]);

    case 'restore':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        // 1.13.32: varukoopia taastamine kirjutab ühise faili üle, ainult administraator (veebis Haldus → Andmebaas).
        // 'delete' jääb tavakasutajale: Windowsi sünk (NasDataSync) kustutab NAS-ist faili, mille kasutaja oma arvutis kustutas.
        $admin = require_admin(auth_dir($data));
        $name = basename((string)($_GET['b'] ?? ''));
        $source = $root . '/.backups/' . $name;
        if ($name === '' || !str_contains($name, '@') || !is_file($source)) fail(404, 'Varukoopiat ei ole.');
        $relative = clean_path(str_replace('__', '/', substr($name, 0, strrpos($name, '@'))));
        $lock = fopen($data . '/.lock', 'c');
        flock($lock, LOCK_EX);
        $target = $root . '/' . $relative;
        ensure_dir(dirname($target));
        backup($root, $relative);
        if (!copy($source, $target)) fail(500, 'Varukoopiat ei saanud taastada.');
        audit(auth_dir($data), $admin, 'Andmebaasi fail taastatud varukoopiast: ' . $relative);
        reply(200, ['ok' => true, 'path' => $relative, 'sha' => sha_of($target)]);

    case 'error_report':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $raw = file_get_contents('php://input');
        if ($raw === false || strlen($raw) > 400 * 1024) fail(413, 'Kirje on liiga suur.');
        $in = json_decode($raw, true);
        if (!is_array($in)) fail(400, 'Vigane kirje.');
        $folder = error_folder($data);
        prune_errors($folder);
        $time = (int)($in['time'] ?? 0);
        if ($time <= 0 || $time > time() + 600) $time = time();
        $id = date('Ymd-His', $time) . '-' . bin2hex(random_bytes(4));
        $source = ($in['source'] ?? '') === 'veeb' ? 'veeb' : 'windows';
        $name = (string)($user['name'] ?? '');
        $record = ['id' => $id, 'time' => $time, 'received' => time(), 'user' => $name !== '' ? $name : (string)$user['email'], 'login' => (string)$user['email'],
            'source' => $source, 'computer' => error_text($in, 'computer', 100), 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? ''),
            'version' => error_text($in, 'version', 60), 'task' => error_text($in, 'task', 60), 'context' => error_text($in, 'context', 300),
            'file' => error_text($in, 'file', 400), 'message' => error_text($in, 'message', 2000), 'details' => error_text($in, 'details', 64 * 1024),
            'log' => error_text($in, 'log', 128 * 1024), 'kind' => in_array($in['kind'] ?? '', ['logi', 'info'], true) ? $in['kind'] : 'viga'];
        $json = json_encode($record, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_INVALID_UTF8_SUBSTITUTE);
        if ($json === false || file_put_contents($folder . '/' . $id . '.json', $json, LOCK_EX) === false) fail(500, 'Kirjet ei saanud salvestada.');
        reply(200, ['ok' => true, 'id' => $id]);

    case 'errors':
        require_admin(auth_dir($data));
        $folder = error_folder($data);
        $days = max(1, min(KEEP_ERROR_DAYS, (int)($_GET['days'] ?? 30)));
        $limit = date('Ymd-His', time() - $days * 86400);
        $who = strtolower(trim((string)($_GET['user'] ?? '')));
        $query = strtolower(trim((string)($_GET['q'] ?? '')));
        // full=1 (1.13.65): eksport koos üksikasjade ja logiga, et vigu saaks tervikuna analüüsiks edasi anda.
        $full = ($_GET['full'] ?? '') === '1';
        $max = $full ? 300 : 1000;
        $items = [];
        $users = [];
        foreach (array_reverse(error_names($folder)) as $name) {
            if (strcmp($name, $limit) < 0) break;
            $record = read_error($folder . '/' . $name);
            if ($record === null) continue;
            $users[(string)($record['user'] ?? '')] = true;
            if ($who !== '' && strtolower((string)($record['user'] ?? '')) !== $who && strtolower((string)($record['login'] ?? '')) !== $who) continue;
            if ($query !== '' && strpos(strtolower(($record['file'] ?? '') . ' ' . ($record['message'] ?? '') . ' ' . ($record['context'] ?? '') . ' ' . ($record['task'] ?? '')), $query) === false) continue;
            if (!$full) {
                unset($record['log']);
                $record['details'] = error_text($record, 'details', 400);
            }
            if (count($items) < $max) $items[] = $record;
        }
        $names = array_map('strval', array_keys($users));
        sort($names);
        reply(200, ['ok' => true, 'errors' => $items, 'users' => $names, 'days' => $days]);

    case 'error_get':
        require_admin(auth_dir($data));
        $id = (string)($_GET['id'] ?? '');
        if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/', $id) !== 1) fail(400, 'Vigane tunnus.');
        $record = read_error(error_folder($data) . '/' . $id . '.json');
        if ($record === null) fail(404, 'Kirjet ei ole.');
        reply(200, ['ok' => true, 'error' => $record]);

    case 'errors_delete':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        require_admin(auth_dir($data));
        // 1.39.0 (kasutaja 25.12.2026: "neid võiks saada kustutada, sama ka logidega"): ids = valitud või tabelis olevad kirjed korraga.
        $admin = require_admin(auth_dir($data));
        $in = json_body();
        $all = ($in['all'] ?? false) === true;
        $ids = $all ? array_map(fn($n) => basename($n, '.json'), error_names(error_folder($data))) : (is_array($in['ids'] ?? null) ? $in['ids'] : [(string)($in['id'] ?? '')]);
        $ids = array_slice(array_values(array_filter($ids, 'is_string')), 0, KEEP_ERRORS);
        foreach ($ids as $id) if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/D', $id) !== 1) fail(400, 'Vigane tunnus.');
        if ($ids === [] && !$all) fail(400, 'Vali kirjed, mida kustutada.');
        $count = delete_errors($data, $ids);
        mirror_queue(auth_dir($data), ['op' => 'errors_delete', 'ids' => $ids]);
        if ($count > 0) audit(auth_dir($data), $admin, 'Vigade logist kustutatud ' . $count . ' kirjet');
        reply(200, ['ok' => true, 'count' => $count]);

    // ---- Jagatud painutused ----
    case 'people':
        // Saajate valik: aktiivsed kasutajad (nimi ja e-post), mitte paroolid ega õigused.
        $list = [];
        foreach (load_users(auth_dir($data)) as $person) {
            if (!($person['active'] ?? true) || (string)($person['email'] ?? '') === '') continue;
            // 1.17.0: konto all töötajate nimed, et saatja saaks sõnumi ühele neist adresseerida ("Kellele").
            $list[] = ['email' => (string)$person['email'], 'name' => (string)($person['name'] ?? ''), 'admin' => ($person['role'] ?? 'user') === 'admin',
                'operators' => operator_list($person['operators'] ?? [])];
        }
        usort($list, fn($a, $b) => strcasecmp($a['name'] !== '' ? $a['name'] : $a['email'], $b['name'] !== '' ? $b['name'] : $b['email']));
        reply(200, ['ok' => true, 'people' => $list, 'me' => (string)$user['email']]);

    case 'share_topics':
        $items = [];
        foreach (share_topics() as $id => $topic) {
            if (!topic_allows($id, $user)) continue;
            $items[] = ['id' => $id, 'name' => $topic['name'], 'parent' => $topic['parent'],
                'closed' => !topic_allows($id, $user, true)];
        }
        reply(200, ['ok' => true, 'topics' => $items, 'group_chat' => true, 'chat' => 2]);

    case 'share_topics_admin':
        require_admin(auth_dir($data));
        reply(200, ['ok' => true, 'topics' => array_values(share_topics())]);

    case 'share_topic_save':
        require_post_header();
        $admin = require_admin(auth_dir($data));
        $in = json_body();
        $name = trim(error_text($in, 'name', 90));
        if ($name === '') fail(400, 'Sisesta kanali või alamteema nimi.');
        ensure_dir($data);
        $lock = fopen(share_topic_file() . '.lock', 'c');
        if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Teemasid ei saanud salvestamiseks lukustada.');
        $topics = share_topics();
        $id = (string)($in['id'] ?? '');
        if ($id !== '' && !isset($topics[$id])) fail(404, 'Teemat ei leitud.');
        if ($id === '') $id = bin2hex(random_bytes(6));
        $parent = (string)($in['parent'] ?? '');
        if ($parent !== '' && ($parent === $id || !isset($topics[$parent]) || $topics[$parent]['parent'] !== '')) {
            fail(400, 'Alamteema jaoks vali ülemise taseme kanal.');
        }
        if (isset($topics[$id]) && $topics[$id]['parent'] !== $parent) {
            fail(400, 'Olemasoleva teema kanal jääb samaks, et vestluse nähtavus ei muutuks ootamatult.');
        }
        foreach ($topics as $otherId => $other) {
            if ($otherId !== $id && $other['parent'] === $parent && fold($other['name']) === fold($name)) {
                fail(409, 'Selle nimega teema on siin juba olemas.');
            }
        }
        $accounts = load_users(auth_dir($data));
        $members = [];
        foreach (is_array($in['members'] ?? null) ? $in['members'] : [] as $member) {
            if (!is_string($member)) continue;
            $email = fold($member);
            if (find_user($accounts, $email) !== null) $members[] = $email;
        }
        $topics[$id] = ['id' => $id, 'name' => $name, 'parent' => $parent,
            'everyone' => ($in['everyone'] ?? false) === true, 'members' => array_values(array_unique($members)),
            'closed' => ($in['closed'] ?? false) === true];
        write_json(share_topic_file(), $topics);
        share_touch(share_folder($data));
        // 1.29.0: kanali liikmete muutmine jätab jälje (administraator saab end piiratud kanalisse lisada).
        audit(auth_dir($data), $admin, 'Vestluskanal salvestatud: ' . $name . ($topics[$id]['everyone'] ? ' (kõik kasutajad)' : ' (' . count($topics[$id]['members']) . ' liiget)')
            . ($topics[$id]['closed'] ? ', suletud' : ''));
        reply(200, ['ok' => true, 'topic' => $topics[$id]]);

    case 'share_upload':
        // Fail saadetakse osadena. Sõnumi saatmisel kontrollitakse manuste arvu sõnumi liigi järgi.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $id = share_id($_GET['id'] ?? '');
        $n = (int)($_GET['n'] ?? 0);
        if ($n < 0 || $n > MAX_DRAWING_FILES) fail(400, 'Liiga palju faile.');
        $name = share_file_name($_GET['name'] ?? '');
        if (share_blocked_name($name)) fail(400, 'Programme ja skripte ei saa saata. Paki fail ZIP-i.');
        $part = (int)($_GET['part'] ?? 0);
        $last = ($_GET['last'] ?? '1') === '1';
        $body = file_get_contents('php://input');
        if ($body === false || strlen($body) > MAX_PART) fail(413, 'Osa on liiga suur.');
        $folder = share_folder($data);
        $dir = $folder . '/' . $id;
        if (is_file($dir . '/message.json')) {
            // 1.16.0: kadunud vastusega saatmise kordamine: sõnum on juba olemas, faili uuesti ei kirjutata.
            $sent = read_share($dir);
            if ($sent !== null && same_email((string)($sent['from']['email'] ?? ''), (string)$user['email'])) reply(200, ['ok' => true, 'part' => $part, 'duplicate' => true]);
            fail(409, 'Sõnum on juba saadetud.');
        }
        ensure_dir($dir . '/files');
        $owner = share_owner_file($dir);
        if (!is_file($owner)) file_put_contents($owner, (string)$user['email'], LOCK_EX);
        if (!same_email((string)file_get_contents($owner), (string)$user['email'])) fail(403, 'See sõnum ei ole sinu oma.');
        $target = $dir . '/files/' . $n . '-' . $name;
        $counter = $target . '.n';
        $expected = is_file($counter) ? (int)file_get_contents($counter) : 0;
        if ($part === 0) { @unlink($target); $expected = 0; }
        if ($part !== $expected) fail(409, 'Üleslaadimise osad on vales järjekorras.');
        if (file_put_contents($target, $body, FILE_APPEND | LOCK_EX) === false) fail(500, 'Osa ei saanud salvestada.');
        clearstatcache(true, $target);
        if (filesize($target) > MAX_SHARE_FILE) { @unlink($target); @unlink($counter); fail(413, 'Fail on liiga suur (üle 100 MB).'); }
        if ($last) @unlink($counter); else file_put_contents($counter, (string)($part + 1));
        reply(200, ['ok' => true, 'part' => $part]);

    case 'share_send':
        // Sõnum: saaja, pealkiri, küsimus, Painutuse seadistus (job) ja eelnevalt üles laaditud failid. suggestion = ka programmeerijale.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $raw = file_get_contents('php://input');
        if ($raw === false || strlen($raw) > 2 * 1024 * 1024) fail(413, 'Sõnum on liiga suur.');
        $in = json_decode($raw, true);
        if (!is_array($in)) fail(400, 'Vigane sõnum.');
        $id = share_id($in['id'] ?? '');
        $folder = share_folder($data);
        prune_shares($folder);
        $dir = $folder . '/' . $id;
        if (is_file($dir . '/message.json')) {
            $sent = read_share($dir);
            if ($sent !== null && same_email((string)($sent['from']['email'] ?? ''), (string)$user['email']))
                reply(200, ['ok' => true, 'id' => $id, 'thread' => (string)($sent['thread'] ?? $id), 'duplicate' => true]);
            fail(409, 'Sõnum on juba saadetud.');
        }
        $owner = share_owner_file($dir);
        if (is_file($owner) && !same_email((string)file_get_contents($owner), (string)$user['email'])) fail(403, 'See sõnum ei ole sinu oma.');
        $files = [];
        foreach (glob($dir . '/files/*') ?: [] as $file) {
            if (str_ends_with($file, '.n')) fail(409, 'Manuse üleslaadimine pole lõpetatud.');
            $base = basename($file);
            $files[] = ['n' => (int)strtok($base, '-'), 'name' => substr($base, strpos($base, '-') + 1), 'size' => filesize($file)];
        }
        usort($files, fn($a, $b) => $a['n'] <=> $b['n']);
        $replyTo = (string)($in['reply_to'] ?? '');
        $topic = (string)($in['topic'] ?? '');
        $thread = $id;
        $previous = null;
        if ($replyTo !== '') {
            $previous = read_share($folder . '/' . share_id($replyTo));
            if ($previous === null || !share_visible($previous, $user)) fail(404, 'Vastatavat sõnumit ei ole.');
            $thread = (string)($previous['thread'] ?? $replyTo);
            $topic = (string)($previous['topic'] ?? '');
        }
        $group = [];
        $toOperator = '';
        if ($topic !== '') {
            if (!topic_allows($topic, $user, true)) fail(403, 'Sellesse teemasse ei saa sõnumit saata.');
            $to = ['email' => '', 'name' => share_topics()[$topic]['name']];
        } else {
            $users = load_users(auth_dir($data));
            $me = fold((string)$user['email']);
            $recipients = [];
            foreach (is_array($in['recipients'] ?? null) ? $in['recipients'] : [] as $recipient) {
                if (!is_string($recipient)) fail(400, 'Vigane saaja.');
                $email = fold($recipient);
                if ($email === $me) continue;
                $index = find_user($users, $email);
                if ($index === null || !($users[$index]['active'] ?? true)) fail(400, 'Üks saaja ei ole aktiivne NAS-i kasutaja.');
                $recipients[$email] = true;
            }
            $existing = [];
            if ($previous !== null) {
                // Vastused samas vestluses kontrollivad liikmete nimekirja ühe lukuga.
                $locks = $folder . '/group-locks';
                ensure_dir($locks);
                $groupLock = fopen($locks . '/' . $thread, 'c');
                if ($groupLock === false || !flock($groupLock, LOCK_EX)) fail(500, 'Vestlust ei saanud saatmiseks lukustada.');
                $existing = share_thread_members($folder, $thread);
            }
            // group: rühmavestluses on alles vaid üks teine aktiivne liige, uus teema jääb ikka rühma.
            if (count($recipients) > 1 || $existing !== [] || (($in['group'] ?? false) === true && count($recipients) === 1)) {
                $activeEmails = array_column(array_filter($users, fn($account) => $account['active'] ?? true), 'email');
                if ($existing === [] && $previous !== null) {
                    $existing = [(string)($previous['from']['email'] ?? ''), (string)($previous['to']['email'] ?? '')];
                }
                $group = array_merge([$me], array_keys($recipients));
                $missing = array_diff(array_intersect(array_map('fold', $existing), array_map('fold', $activeEmails)), $group);
                if ($missing !== [] || count($group) < 2) fail(409, 'Vestluse osalejad muutusid. Ava vastus uuesti ja kontrolli saajate nimekirja.');
                $to = ['email' => '', 'name' => 'Rühmavestlus · ' . count($group) . ' osalejat'];
            } else {
                $email = array_key_first($recipients) ?? clean_key($in['to'] ?? '');
                $index = find_user($users, $email);
                if ($index === null || !($users[$index]['active'] ?? true)) fail(400, 'Saajat ei ole NAS-i kasutajate hulgas.');
                $to = $users[$index];
                // 1.17.0 (kasutaja 23.12.2026: "ma võiks kirja saada ka talle eraldi saata"): otsesõnum ühele selle konto töötajale.
                $toOperator = share_operator($to, $in['to_operator'] ?? '');
            }
        }
        $job = $in['job'] ?? null;
        // 1.16.0: vestlusaknast saadetud tavasõnum ei ole Painutuse seadistus (vanas programmis ilma "Ava programmis" nuputa).
        if (is_array($job) && !empty($job['plain'])) $job['kind'] = 'drawing';
        if ($topic !== '' || $group !== [] || ($previous['job']['kind'] ?? '') === 'drawing') {
            if (!is_array($job)) $job = [];
            $job['kind'] = 'drawing';
        }
        // Vastus võib kasutada eelmise sõnumi manuseid. Uus samanimeline manus asendab eelmise.
        $reuse = (string)($in['reuse_files'] ?? '');
        $copies = [];
        if ($reuse !== '') {
            $uploaded = array_map(fn($f) => fold((string)$f['name']), $files);
            $next = $files === [] ? 0 : max(array_column($files, 'n')) + 1;
            $source = $folder . '/' . share_id($reuse);
            $original = read_share($source);
            if ($original === null || !share_visible($original, $user)) fail(404, 'Joonisega sõnumit ei ole.');
            // Edastamine (forward) võib manused teise vestlusesse viia: saatja näeb algset sõnumit niikuinii.
            if (($in['forward'] ?? false) !== true && (string)($original['topic'] ?? '') !== $topic) fail(400, 'Teise vestluse manuseid ei saa siia automaatselt kopeerida.');
            foreach ($original['files'] ?? [] as $item) {
                $name = share_file_name($item['name'] ?? '');
                if (in_array(fold($name), $uploaded, true)) continue;
                $from = $source . '/files/' . (int)$item['n'] . '-' . $name;
                $size = @filesize($from);
                if ($size === false) fail(500, 'Eelmise sõnumi manust ei leitud.');
                $copies[] = ['from' => $from, 'to' => $dir . '/files/' . $next . '-' . $name];
                $files[] = ['n' => $next++, 'name' => $name, 'size' => $size];
            }
        }
        check_share_file_limit($files, ($job['kind'] ?? '') === 'drawing');
        if (($job['kind'] ?? '') === 'drawing' && is_string($job['marked_file'] ?? null) && trim($job['marked_file']) !== '') {
            $marked = share_file_name($job['marked_file']);
            $attached = array_column($files, 'name');
            if ($marked !== SHARE_PREVIEW_FILE && in_array($marked, $attached, true) && in_array(SHARE_PREVIEW_FILE, $attached, true)) {
                $job['marked_file'] = $marked;
                $job['marked_page'] = max(1, (int)($job['marked_page'] ?? 1));
            } else {
                unset($job['marked_file'], $job['marked_page']);
            }
        }
        if ($copies !== []) {
            ensure_dir($dir . '/files');
            $copied = [];
            foreach ($copies as $copy) {
                if (!@copy($copy['from'], $copy['to'])) {
                    @unlink($copy['to']);
                    foreach ($copied as $path) @unlink($path);
                    fail(500, 'Eelmise sõnumi manust ei saanud kopeerida.');
                }
                $copied[] = $copy['to'];
            }
        }
        // 1.13.93: konto all töötaja nimi (ainult administraatori lisatud nimede hulgast); sõnumil „painutaja · Tõnu“.
        $operator = share_operator($user, $in['operator'] ?? '');
        $from = ['email' => (string)$user['email'], 'name' => (string)($user['name'] ?? '')];
        if ($operator !== '') $from = ['email' => $from['email'], 'name' => ($from['name'] !== '' ? $from['name'] : $from['email']) . ' · ' . $operator, 'operator' => $operator];
        $message = ['id' => $id, 'thread' => $thread, 'reply_to' => $replyTo, 'topic' => $topic, 'time' => time(),
            'from' => $from,
            'to' => ['email' => (string)$to['email'], 'name' => (string)($to['name'] ?? '')] + ($toOperator === '' ? [] : ['operator' => $toOperator]),
            'title' => error_text($in, 'title', 200), 'question' => error_text($in, 'question', 8000),
            'suggestion' => $topic === '' && $group === [] && ($in['suggestion'] ?? false) === true, 'version' => error_text($in, 'version', 40),
            'computer' => error_text($in, 'computer', 100), 'files' => $files, 'read' => false,
            'job' => is_array($job) ? $job : null];
        if ($group !== []) $message['group_members'] = $group;
        ensure_dir($dir);
        write_json($dir . '/message.json', $message);
        @unlink($folder . '/typing/' . hash('sha256', fold((string)$user['email'])) . '.json');
        share_touch($folder);
        reply(200, ['ok' => true, 'id' => $id, 'thread' => $thread]);

    case 'share_list':
        // Minu saabunud ja saadetud sõnumid (uuemad eespool, vaikimisi kuni 300), ilma Painutuse seadistuseta.
        $limit = max(1, min(SHARE_LIST_MAX, (int)($_GET['limit'] ?? SHARE_LIST_LIMIT)));
        $items = [];
        $unread = 0;
        foreach (share_messages(share_folder($data)) as $message) {
            if (($_GET['channels'] ?? '') !== '1' && (($message['topic'] ?? '') !== '' || share_is_group($message))) continue;
            if (!share_visible($message, $user) || share_hidden($message, $user)) continue;
            if (share_is_unread($message, $user)) $unread++;
            if (count($items) < $limit) $items[] = public_share($message, $user);
        }
        reply(200, ['ok' => true, 'messages' => $items, 'unread' => $unread]);

    case 'share_unread':
        // Märgutuli (iga minuti järel): lugemata saabunud sõnumite arv ja viimase pealkiri.
        share_presence(share_folder($data), $user);
        $muted = [];
        foreach (share_prefs(share_folder($data), $user)['conversations'] as $key => $flags) if (!empty($flags['muted'])) $muted[$key] = true;
        $unread = 0;
        $latest = null;
        foreach (share_messages(share_folder($data)) as $message) {
            if (($_GET['channels'] ?? '') !== '1' && (($message['topic'] ?? '') !== '' || share_is_group($message))) continue;
            if (!share_visible($message, $user) || !share_is_unread($message, $user)) continue;
            $unread++;
            // Vaigistatud vestlus loeb küll lugemata hulka, aga ei tekita teadet. Uusim serveri aja järgi (tunnus on saatja kellaga).
            if (($latest === null || (int)($message['time'] ?? 0) > $latest['time']) && !isset($muted[share_conversation_key($message, $user)])) {
                $latest = ['id' => $message['id'], 'title' => $message['title'] ?? '', 'from' => $message['from']['name'] ?? '',
                    'to_operator' => (string)($message['to']['operator'] ?? ''), 'time' => (int)($message['time'] ?? 0)];
            }
        }
        reply(200, ['ok' => true, 'unread' => $unread, 'latest' => $latest]);

    case 'share_get':
        $id = share_id($_GET['id'] ?? '');
        $dir = share_folder($data) . '/' . $id;
        $message = read_share($dir);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        $admin = ($user['role'] ?? 'user') === 'admin';
        if (!share_visible($message, $user) && !($admin && ($message['topic'] ?? '') === '' && ($message['suggestion'] ?? false))) fail(403, 'See sõnum ei ole sulle.');
        $changed = share_mark_read($message, $user);
        if ($changed) $message = read_share($dir) ?? $message;
        if (($_GET['thread'] ?? '') === '1' && (($message['topic'] ?? '') !== '' || share_is_group($message))) {
            foreach (share_messages(share_folder($data)) as $entry) {
                if (($entry['thread'] ?? $entry['id']) !== ($message['thread'] ?? $id)
                    || (($entry['topic'] ?? '') === '' && !share_is_group($entry))
                    || !share_visible($entry, $user)) continue;
                if (share_mark_read($entry, $user)) $changed = true;
            }
        }
        if ($changed) share_touch(share_folder($data), '.reads');
        if (($message['topic'] ?? '') === '' && share_visible($message, $user)) {
            $message['thread_members'] = share_thread_members(share_folder($data), (string)($message['thread'] ?? $message['id']));
        }
        $message['kind'] = ($message['job']['kind'] ?? '') === 'drawing' ? 'drawing' : 'bend';
        share_job_info($message);
        reply(200, ['ok' => true, 'message' => share_decorate($message, $user)]);

    case 'share_delete':
        // 1.13.57 (kasutaja 21.12.2026: "siin võiks saada kustutada"): sõnum kaob kasutaja postkastist. Kui mõlemad on kustutanud ja
        // see ei ole pooleli parandusettepanek, kustutatakse sõnum koos joonistega NAS-ist.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_decode((string)file_get_contents('php://input'), true);
        $id = share_id(is_array($in) ? ($in['id'] ?? '') : '');
        $dir = share_folder($data) . '/' . $id;
        $message = read_share($dir);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        if (!share_visible($message, $user)) fail(403, 'See sõnum ei ole sulle.');
        $message = share_edit($dir, function (array $m) use ($user) {
            if (!share_hidden($m, $user)) $m['hidden'][] = (string)$user['email'];
            return $m;
        });
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        share_touch(share_folder($data));
        if (share_all_hidden($message) && (!($message['suggestion'] ?? false) || ($message['done'] ?? false))) {
            share_remove($dir);
            reply(200, ['ok' => true, 'removed' => true]);
        }
        reply(200, ['ok' => true, 'removed' => false]);

    case 'share_state':
        // 1.13.64 (kasutaja 21.12.2026: "nupp nähtud/lahendatud; roheline lahendatud, punane pooleli, kollane ootel"): kogu vestluse olek.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_decode((string)file_get_contents('php://input'), true);
        $id = share_id(is_array($in) ? ($in['id'] ?? '') : '');
        $state = (string)($in['state'] ?? '');
        if (!in_array($state, ['waiting', 'active', 'solved'], true)) fail(400, 'Tundmatu olek.');
        $folder = share_folder($data);
        $message = read_share($folder . '/' . $id);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        if (!share_visible($message, $user)) fail(403, 'See sõnum ei ole sulle.');
        $thread = (string)($message['thread'] ?? $id);
        $changed = 0;
        $operator = share_operator($user, $in['operator'] ?? '');
        $by = (string)($user['name'] ?? $user['email']) . ($operator === '' ? '' : ' · ' . $operator);
        foreach (share_messages($folder) as $item) {
            if ((string)($item['thread'] ?? $item['id']) !== $thread || !share_visible($item, $user)) continue;
            share_edit($folder . '/' . share_id($item['id']), function (array $m) use ($state, $by) {
                $m['state'] = $state;
                $m['state_by'] = $by;
                $m['state_time'] = time();
                return $m;
            });
            $changed++;
        }
        share_touch($folder);
        reply(200, ['ok' => true, 'state' => $state, 'changed' => $changed]);

    case 'share_archive':
        // 1.13.59 (kasutaja 21.12.2026: "saan arhiveerida, siis kaob eest, aga jääb kuskile mällu"): kasutaja kaupa, teisel jääb nagu oli.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_decode((string)file_get_contents('php://input'), true);
        $id = share_id(is_array($in) ? ($in['id'] ?? '') : '');
        $dir = share_folder($data) . '/' . $id;
        $message = read_share($dir);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        if (!share_visible($message, $user)) fail(403, 'See sõnum ei ole sulle.');
        $archive = ($in['archived'] ?? true) === true;
        share_edit($dir, function (array $m) use ($user, $archive) {
            $keep = [];
            foreach ($m['archived_by'] ?? [] as $email) if (!same_email((string)$email, (string)$user['email'])) $keep[] = $email;
            if ($archive) $keep[] = (string)$user['email'];
            $m['archived_by'] = $keep;
            return $m;
        });
        share_touch(share_folder($data));
        reply(200, ['ok' => true, 'archived' => $archive]);

    case 'share_download':
        $id = share_id($_GET['id'] ?? '');
        $dir = share_folder($data) . '/' . $id;
        $message = read_share($dir);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        $admin = ($user['role'] ?? 'user') === 'admin';
        if (!share_visible($message, $user) && !($admin && ($message['topic'] ?? '') === '' && ($message['suggestion'] ?? false))) fail(403, 'See sõnum ei ole sulle.');
        $n = (int)($_GET['n'] ?? -1);
        $entry = null;
        foreach ($message['files'] ?? [] as $item) if ((int)($item['n'] ?? -1) === $n) $entry = $item;
        if ($entry === null) fail(404, 'Faili ei ole.');
        $file = $dir . '/files/' . $n . '-' . share_file_name($entry['name'] ?? '');
        if (!is_file($file)) fail(404, 'Faili ei ole.');
        header('Content-Type: application/octet-stream');
        header('Cache-Control: no-store');
        header('Content-Length: ' . filesize($file));
        readfile($file);
        exit;

    case 'suggestions':
        // Haldus → Ettepanekud: sõnumid, mille saatja märkis parandusettepanekuks programmeerijale.
        // Peaserveris on töö NAS-i saadetud loend (vestlusi ennast sinna ei saadeta).
        require_admin(auth_dir($data));
        reply(200, ['ok' => true, 'suggestions' => is_home_main(auth_dir($data)) ? read_json(rtrim($data, '/') . '/suggestions.json', []) : suggestion_list($data, $user)]);

    case 'suggestion_done':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        require_admin(auth_dir($data));
        $in = json_body();
        $id = share_id($in['id'] ?? '');
        $done = ($in['done'] ?? true) === true;
        $note = error_text($in, 'note', 2000);
        if (!suggestion_mark($data, $id, $done, $note)) fail(404, 'Ettepanekut ei ole.');
        mirror_queue(auth_dir($data), ['op' => 'suggestion_done', 'id' => $id, 'done' => $done, 'note' => $note]);
        reply(200, ['ok' => true]);

    case 'suggestion_delete':
        // 1.39.0: ettepanek kaob halduse loendist. Saatja ja saaja vestluses jääb sõnum alles, kuni nad selle ise kustutavad.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $admin = require_admin(auth_dir($data));
        $in = json_body();
        $ids = array_values(array_unique(array_map('share_id', array_slice(array_filter(is_array($in['ids'] ?? null) ? $in['ids'] : [], 'is_string'), 0, 500))));
        if ($ids === []) fail(400, 'Vali ettepanekud, mida kustutada.');
        $count = 0;
        foreach ($ids as $id) if (suggestion_remove($data, $id)) $count++;
        mirror_queue(auth_dir($data), ['op' => 'suggestion_delete', 'ids' => $ids]);
        if ($count > 0) audit(auth_dir($data), $admin, 'Ettepanekuid kustutatud: ' . $count);
        reply(200, ['ok' => true, 'count' => $count]);

    case 'share_live':
        // 1.16.0: kerge küsimine avatud vestlusaknast (iga paari sekundi järel): kas midagi muutus, kes on kohal ja kes kirjutab.
        $folder = share_folder($data);
        share_presence($folder, $user);
        reply(200, ['ok' => true, 'stamp' => share_stamp($folder), 'reads' => share_stamp($folder, '.reads'), 'online' => share_online($folder),
            'typing' => share_typing_for($folder, $user)]);

    case 'share_typing':
        // „kirjutab…“: kehtib mõne sekundi ja on nähtav ainult selle vestluse osalistele.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_body();
        $me = fold((string)$user['email']);
        $entry = ['from' => $me, 'until' => time() + SHARE_TYPING_SECONDS];
        $topic = (string)($in['topic'] ?? '');
        if ($topic !== '') {
            if (!topic_allows($topic, $user, true)) fail(403, 'Sellesse teemasse ei saa sõnumit saata.');
            $entry['topic'] = $topic;
        } elseif (is_array($in['members'] ?? null)) {
            $members = [$me];
            foreach ($in['members'] as $member) if (is_string($member) && fold($member) !== '') $members[] = fold($member);
            $members = array_values(array_unique($members));
            if (count($members) > 200) fail(400, 'Liiga palju osalejaid.');
            sort($members, SORT_STRING);
            $entry['members'] = $members;
        } else {
            $entry['to'] = fold((string)($in['to'] ?? ''));
            if ($entry['to'] === '') fail(400, 'Puudub saaja.');
        }
        $dir = share_folder($data) . '/typing';
        ensure_dir($dir);
        if (($in['stop'] ?? false) === true) @unlink($dir . '/' . hash('sha256', $me) . '.json');
        else write_json($dir . '/' . hash('sha256', $me) . '.json', $entry);
        reply(200, ['ok' => true]);

    case 'share_read':
        // Vestluse avamisel kõik näidatud lugemata sõnumid loetuks ühe päringuga.
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_body();
        $folder = share_folder($data);
        $marked = 0;
        foreach (array_slice(is_array($in['ids'] ?? null) ? $in['ids'] : [], 0, 500) as $raw) {
            $message = read_share($folder . '/' . share_id($raw));
            if ($message !== null && share_visible($message, $user) && share_mark_read($message, $user)) $marked++;
        }
        if ($marked > 0) share_touch($folder, '.reads');
        reply(200, ['ok' => true, 'marked' => $marked]);

    case 'share_react':
        // Reaktsioon sõnumile (üks kasutaja kohta; tühi = eemalda).
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_body();
        $id = share_id($in['id'] ?? '');
        $emoji = (string)($in['emoji'] ?? '');
        if ($emoji !== '' && !in_array($emoji, SHARE_REACTIONS, true)) fail(400, 'Tundmatu reaktsioon.');
        $folder = share_folder($data);
        $message = read_share($folder . '/' . $id);
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        if (!share_visible($message, $user)) fail(403, 'See sõnum ei ole sulle.');
        $me = fold((string)$user['email']);
        $message = share_edit($folder . '/' . $id, function (array $m) use ($me, $emoji) {
            $reactions = is_array($m['reactions'] ?? null) ? $m['reactions'] : [];
            if ($emoji === '') unset($reactions[$me]); else $reactions[$me] = $emoji;
            if ($reactions === []) unset($m['reactions']); else $m['reactions'] = $reactions;
            return $m;
        });
        if ($message === null) fail(404, 'Sõnumit ei ole.');
        share_touch($folder);
        reply(200, ['ok' => true, 'message' => public_share($message, $user)]);

    case 'share_prefs':
        reply(200, ['ok' => true, 'prefs' => share_prefs_public(share_prefs(share_folder($data), $user))]);

    case 'share_prefs_save':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_body();
        $folder = share_folder($data);
        ensure_dir($folder . '/prefs');
        $file = share_prefs_file($folder, (string)$user['email']);
        $lock = fopen($file . '.lock', 'c');
        if ($lock === false || !flock($lock, LOCK_EX)) fail(500, 'Eelistusi ei saanud salvestada.');
        $prefs = share_prefs($folder, $user);
        if (array_key_exists('key', $in)) {
            $key = is_string($in['key']) ? $in['key'] : '';
            if ($key === '' || strlen($key) > 4000) fail(400, 'Vigane vestlus.');
            $entry = is_array($prefs['conversations'][$key] ?? null) ? $prefs['conversations'][$key] : [];
            foreach (['pinned', 'muted'] as $flag) if (array_key_exists($flag, $in)) $entry[$flag] = $in[$flag] === true;
            $entry = array_filter($entry);
            if ($entry === []) unset($prefs['conversations'][$key]); else $prefs['conversations'][$key] = $entry;
            if (count($prefs['conversations']) > 1000) fail(400, 'Liiga palju kinnitatud või vaigistatud vestlusi.');
        }
        if (array_key_exists('star', $in)) {
            $star = share_id($in['star']);
            $prefs['stars'] = array_values(array_diff($prefs['stars'], [$star]));
            if (($in['on'] ?? true) === true) $prefs['stars'][] = $star;
            $prefs['stars'] = array_slice($prefs['stars'], -1000);
        }
        write_json($file, $prefs);
        fclose($lock);
        share_touch($folder, '.reads'); // teised seadmed näevad kinnitamist ja tärni
        reply(200, ['ok' => true, 'prefs' => share_prefs_public($prefs)]);

    // Arvutid (kasutaja soov 16.12.2026: halduses ülevaade): Windowsi programm teatab käivitamisel ja iga tunni järel
    // arvuti, kasutaja, versiooni ja andmebaasi sünkroonimise oleku. Üks fail arvuti + kasutaja kohta.
    case 'client_hello':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        $in = json_decode((string)file_get_contents('php://input'), true);
        if (!is_array($in)) fail(400, 'Vigane kirje.');
        $folder = rtrim($data, '/') . '/clients';
        ensure_dir($folder);
        $computer = error_text($in, 'computer', 100);
        $file = $folder . '/' . hash('sha1', strtolower($computer) . '|' . strtolower((string)$user['email'])) . '.json';
        $old = read_json($file, []);
        $name = (string)($user['name'] ?? '');
        $session = read_current_session(auth_dir($data));
        $record = ['computer' => $computer, 'user' => $name !== '' ? $name : (string)$user['email'], 'login' => (string)$user['email'],
            'version' => error_text($in, 'version', 60), 'windows' => error_text($in, 'windows', 120), 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? ''),
            'device_id' => (string)($session['device'] ?? ''), 'local_verified' => (int)($session['local_verified'] ?? 0),
            'sync' => error_text($in, 'sync', 300), 'first' => (int)($old['first'] ?? time()), 'last' => time(),
            'starts' => (int)($old['starts'] ?? 0) + (($in['start'] ?? false) === true ? 1 : 0)];
        write_json($file, $record);
        reply(200, ['ok' => true]);

    case 'clients':
        require_admin(auth_dir($data));
        $folder = rtrim($data, '/') . '/clients';
        $items = [];
        foreach (is_dir($folder) ? (glob($folder . '/*.json') ?: []) : [] as $file) {
            $record = read_json($file, []);
            if (!isset($record['computer'])) continue;
            $record['id'] = basename($file, '.json');
            $items[] = $record;
        }
        usort($items, function ($a, $b) { return (int)($b['last'] ?? 0) <=> (int)($a['last'] ?? 0); });
        reply(200, ['ok' => true, 'clients' => $items, 'license_days' => LICENSE_DAYS]);

    case 'client_delete':
        if ($method !== 'POST') fail(405, 'Kasuta POST-i.');
        require_admin(auth_dir($data));
        $in = json_decode((string)file_get_contents('php://input'), true);
        $id = is_array($in) ? (string)($in['id'] ?? '') : '';
        if (preg_match('/^[a-f0-9]{40}$/', $id) !== 1) fail(400, 'Vigane tunnus.');
        @unlink(rtrim($data, '/') . '/clients/' . $id . '.json');
        mirror_queue(auth_dir($data), ['op' => 'client_delete', 'id' => $id]);
        reply(200, ['ok' => true]);

    default:
        fail(400, 'Tundmatu toiming.');
}
