<?php
// Lehemeister NAS-i andmebaas (Synology Web Station, PHP 8.2).
// Arvutus käib brauseris; see skript ainult hoiab samu andmefaile, mis Windowsi programmil on kaustas
// %LOCALAPPDATA%\DxfSorter\Painutus (pingid ja tabelid, oma read, kinnitatud PL-id, reeglid, BySofti pakett).
// Kõik arvutid näevad samu faile. Salvestamisel kontrollitakse, et keegi teine ei muutnud faili vahepeal (sha),
// vana versioon läheb varukoopiaks. Ligipääs ainult kohtvõrgust (admin võib lubada ka väljast) ja ainult sisseloginud kasutajale
// (auth.php: kasutajad, kutsed, SMTP). POST-päringud kannavad päist X-Lehemeister: 1.
//
//   GET  api.php?a=ping                      -> {"ok":true,"auth":true,...}  (ilma sisselogimiseta)
//   kasutajad: auth_state, setup, login, logout, invite_info, accept, forgot, change_password,
//              admin: users, invite, invite_delete, user_update, user_delete, settings, settings_save, mail_test (vt auth.php)
//
// Andmed (sisselogituna):
//   GET  api.php?a=ping                      -> {"ok":true,...}
//   GET  api.php?a=list                      -> {"files":[{"path","size","mtime","sha"}]}
//   GET  api.php?a=get&p=<tee>               -> faili baidid (päis X-Sha)
//   POST api.php?a=put&p=<tee>&base=<sha|new|any>&id=<üleslaadimine>&part=<n>&last=<0|1>   (keha = osa baidid, kuni 1 MB)
//   POST api.php?a=delete&p=<tee>&base=<sha>
//   GET  api.php?a=backups                   -> {"backups":[{"name","path","size","mtime"}]}
//   POST api.php?a=restore&b=<varukoopia>
//   POST api.php?a=error_report               (JSON: source, computer, version, task, context, file, message, details, log, time)
//   admin: GET errors[&user=&q=&days=], GET error_get&id=, POST errors_delete (JSON: id või all)
//   Vigade logi (kasutaja soov 15.12.2026): Windowsi programm ja veeb saadavad vea kirjelduse (mitte joonist), admin näeb kasutaja kaupa.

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

$data = getenv('LEHEMEISTER_DATA') ?: '/var/packages/lehemeister/var/data';

function reply(int $status, array $body): void
{
    http_response_code($status);
    header('Content-Type: application/json; charset=utf-8');
    header('Cache-Control: no-store');
    echo json_encode($body, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES);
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
    if (!is_dir($dir) && !mkdir($dir, 0770, true) && !is_dir($dir)) fail(500, 'Kausta ei saanud luua: ' . $dir);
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

function error_text(array $in, string $key, int $max): string
{
    $value = $in[$key] ?? '';
    if (!is_string($value)) return '';
    $value = str_replace("\0", '', $value);
    return strlen($value) > $max ? substr($value, 0, $max) . '…' : $value;
}

function read_error(string $file): ?array
{
    $text = @file_get_contents($file);
    $value = $text === false ? null : json_decode($text, true);
    return is_array($value) ? $value : null;
}

require __DIR__ . '/auth.php';

if (!is_local_client($_SERVER['REMOTE_ADDR'] ?? '') && !(load_settings(auth_dir($data))['allow_remote'] ?? false)) fail(403, 'Andmebaas on kättesaadav ainult kohtvõrgust.');

$root = rtrim($data, '/') . '/files';
ensure_dir($root);
$action = (string)($_GET['a'] ?? 'ping');
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';

if ($action !== 'ping') {
    handle_auth($action, $data);
    // Andmed ainult sisseloginud kasutajale; muutmine ainult Lehemeistri lehelt.
    $user = require_user(auth_dir($data));
    if ($method === 'POST') require_post_header();
}

switch ($action) {
    case 'ping':
        // update_folder: Windowsi programmi uuenduste kaust (Haldus → Seaded, kasutaja soov 16.12.2026: uuendused NAS-ist).
        reply(200, ['ok' => true, 'store' => 'nas', 'version' => API_VERSION, 'auth' => true, 'time' => time(),
            'update_folder' => (string)(load_settings(auth_dir($data))['update_folder'] ?? ''), 'license_days' => LICENSE_DAYS]);

    case 'list':
        reply(200, ['ok' => true, 'files' => list_files($root)]);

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
        if ($part === 0) { @unlink($temp); $expected = 0; }
        if ($part !== $expected) fail(409, 'Üleslaadimise osad on vales järjekorras.');
        if (file_put_contents($temp, $body, FILE_APPEND | LOCK_EX) === false) fail(500, 'Osa ei saanud salvestada.');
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
        $items = [];
        $users = [];
        foreach (array_reverse(error_names($folder)) as $name) {
            if (strcmp($name, $limit) < 0) break;
            $record = read_error($folder . '/' . $name);
            if ($record === null) continue;
            $users[(string)($record['user'] ?? '')] = true;
            if ($who !== '' && strtolower((string)($record['user'] ?? '')) !== $who && strtolower((string)($record['login'] ?? '')) !== $who) continue;
            if ($query !== '' && strpos(strtolower(($record['file'] ?? '') . ' ' . ($record['message'] ?? '') . ' ' . ($record['context'] ?? '') . ' ' . ($record['task'] ?? '')), $query) === false) continue;
            unset($record['log']);
            $record['details'] = error_text($record, 'details', 400);
            if (count($items) < 1000) $items[] = $record;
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
        $in = json_decode((string)file_get_contents('php://input'), true);
        $folder = error_folder($data);
        if (is_array($in) && ($in['all'] ?? false) === true) {
            foreach (error_names($folder) as $name) @unlink($folder . '/' . $name);
        } else {
            $id = is_array($in) ? (string)($in['id'] ?? '') : '';
            if (preg_match('/^\d{8}-\d{6}-[a-f0-9]{8}$/', $id) !== 1) fail(400, 'Vigane tunnus.');
            @unlink($folder . '/' . $id . '.json');
        }
        reply(200, ['ok' => true]);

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
        $record = ['computer' => $computer, 'user' => $name !== '' ? $name : (string)$user['email'], 'login' => (string)$user['email'],
            'version' => error_text($in, 'version', 60), 'windows' => error_text($in, 'windows', 120), 'ip' => (string)($_SERVER['REMOTE_ADDR'] ?? ''),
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
        reply(200, ['ok' => true]);

    default:
        fail(400, 'Tundmatu toiming.');
}
