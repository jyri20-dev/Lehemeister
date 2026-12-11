param(
    [Parameter(Mandatory = $true)][string]$BuildDirectory,
    [string]$Share = '\\192.168.0.6\MONITOR Client Setup\Programmid\Lehemeister'
)

$ErrorActionPreference = 'Stop'
$build = (Resolve-Path -LiteralPath $BuildDirectory).Path
$exe = Join-Path $build 'Lehemeister.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Vali Build-Exe.ps1 loodud Windowsi paketi kaust.' }
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$version = [Version]::new($info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart)
if ($version.Major -lt 1) { throw 'EXE versiooni ei õnnestunud lugeda.' }
$versionName = $version.ToString(3)
if ($version.Revision -ne 0) { $versionName = $version.ToString() }
if (-not (Test-Path -LiteralPath $Share -PathType Container)) { throw "Uuenduste serverikaust pole kättesaadav: $Share" }

$versions = Join-Path $Share 'versioonid'
$null = [IO.Directory]::CreateDirectory($versions)
$manifest = Join-Path $Share 'uuendus.json'
$upload = Join-Path $versions ('.upload-' + [Guid]::NewGuid().ToString('N'))
$target = Join-Path $versions $versionName
$pending = Join-Path $Share ('.manifest-' + [Guid]::NewGuid().ToString('N'))
$lockPath = Join-Path $Share '.avaldamine.lock'
$lock = [IO.FileStream]::new($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose)
$created = $false
$published = $false
try {
    if ([IO.File]::Exists($manifest)) {
        $previous = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json
        $old = [Version]$previous.Version
        $old = [Version]::new($old.Major, $old.Minor, [Math]::Max(0, $old.Build), [Math]::Max(0, $old.Revision))
        if ($version -le $old) { throw "Uue EXE versioon peab olema suurem kui avaldatud $old." }
    }
    if (Test-Path -LiteralPath $target) { throw "Versiooni kaust on juba olemas: $target" }
    $null = [IO.Directory]::CreateDirectory($upload)
    Get-ChildItem -LiteralPath $build -Force | Where-Object { $_.Name -ne 'Logi' -and $_.Extension -ne '.pdb' } | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $upload -Recurse
    }
    $files = @(Get-ChildItem -LiteralPath $upload -File -Recurse -Force | ForEach-Object {
        $relative = $_.FullName.Substring($upload.Length + 1).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        $source = Join-Path $build ($_.FullName.Substring($upload.Length + 1))
        if ($hash -ne (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash) { throw "Koopia kontroll ebaõnnestus: $relative" }
        [ordered]@{ Path = $relative; Sha256 = $hash }
    })
    $json = [ordered]@{ Version = $versionName; Files = $files } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText($pending, $json, [Text.UTF8Encoding]::new($false))
    [IO.Directory]::Move($upload, $target)
    $created = $true
    if ([IO.File]::Exists($manifest)) { [IO.File]::Replace($pending, $manifest, [NullString]::Value) }
    else { [IO.File]::Move($pending, $manifest) }
    $published = $true
    Write-Host "Avaldatud Lehemeister $versionName. Uuenduste faililoend: $manifest"
} finally {
    if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
    if ([IO.Directory]::Exists($upload)) { [IO.Directory]::Delete($upload, $true) }
    if ($created -and -not $published) { [IO.Directory]::Delete($target, $true) }
    $lock.Dispose()
}
