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
        reply(200, ['ok' => true, 'store' => 'nas', 'version' => API_VERSION, 'auth' => true, 'time' => time()]);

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

    default:
        fail(400, 'Tundmatu toiming.');
}
