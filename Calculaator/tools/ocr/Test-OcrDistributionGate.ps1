#requires -Version 7.0
[CmdletBinding()]
param([string]$RuntimeRoot=(Join-Path $PSScriptRoot '../../release/ocr-runtime/tesseract-5.5.3/win-x64'))
$ErrorActionPreference='Stop'
$RuntimeRoot=[IO.Path]::GetFullPath($RuntimeRoot)
$temp=Join-Path ([IO.Path]::GetTempPath()) ('ocr-distribution-negative-'+[guid]::NewGuid().ToString('N'))
Copy-Item -LiteralPath $RuntimeRoot -Destination $temp -Recurse
function Reject($label,$pattern){
    $rejected=$false
    try{& (Join-Path $PSScriptRoot 'Test-OcrRuntime.ps1') -RuntimeRoot $temp -SkipRecognition | Out-Null}
    catch{if($_.Exception.Message -match $pattern){$rejected=$true}else{throw}}
    if(!$rejected){throw "FAIL $label was accepted"}
    Write-Output "PASS distribution gate: $label rejected"
}
function Refresh-NoticeArchiveHash{
    $path=Join-Path $temp 'licenses/NOTICE-INDEX.json'
    $index=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    $index.archiveSha256=(Get-FileHash -LiteralPath (Join-Path $temp 'licenses/component-notices.zip') -Algorithm SHA256).Hash.ToLowerInvariant()
    $index | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $path -Encoding utf8
}
try {
    $noticeArchive=Join-Path $temp 'licenses/component-notices.zip'
    $noticeOriginal=Join-Path $RuntimeRoot 'licenses/component-notices.zip'
    $indexPath=Join-Path $temp 'licenses/NOTICE-INDEX.json'
    $indexOriginal=Join-Path $RuntimeRoot 'licenses/NOTICE-INDEX.json'
    Remove-Item -LiteralPath $noticeArchive -Force
    Reject 'missing portable full-path notice archive' '(?i)notice'
    Copy-Item -LiteralPath $noticeOriginal -Destination $noticeArchive
    # A complete marker must not suffice without the actual source bytes.
    $source=Join-Path $temp 'Sources/ocr-5.5.3-sources-notices.zip'
    $sourceOriginal=Join-Path $RuntimeRoot 'Sources/ocr-5.5.3-sources-notices.zip'
    Remove-Item -LiteralPath $source -Force
    Reject 'missing source delivery' '(?i)source'
    Copy-Item -LiteralPath $sourceOriginal -Destination $source
    $stream=[IO.File]::Open($source,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try{$first=$stream.ReadByte();$stream.Position=0;$stream.WriteByte(($first -bxor 1))}finally{$stream.Dispose()}
    Reject 'corrupt source delivery' '(?i)source'
    Copy-Item -LiteralPath $sourceOriginal -Destination $source -Force
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::Open($noticeArchive,[IO.Compression.ZipArchiveMode]::Update)
    try{
        $entry=$zip.Entries[0];$name=$entry.FullName
        $stream=$entry.Open();$body=[IO.MemoryStream]::new()
        try{$stream.CopyTo($body)}finally{$stream.Dispose()}
        $entry.Delete();$replacement=$zip.CreateEntry($name,[IO.Compression.CompressionLevel]::NoCompression);$stream=$replacement.Open()
        try{$bytes=$body.ToArray();$stream.Write($bytes,0,$bytes.Length);$stream.WriteByte(0)}finally{$stream.Dispose();$body.Dispose()}
    }finally{$zip.Dispose()}
    # Keep the outer archive hash consistent so this exercises entry verification,
    # rather than merely the earlier whole-file hash check.
    Refresh-NoticeArchiveHash
    Reject 'corrupt notice entry despite a consistent outer archive hash' 'full-path notice entry/index'
    Copy-Item -LiteralPath $noticeOriginal -Destination $noticeArchive -Force
    Copy-Item -LiteralPath $indexOriginal -Destination $indexPath -Force
    $zip=[IO.Compression.ZipFile]::Open($noticeArchive,[IO.Compression.ZipArchiveMode]::Update)
    try{$zip.Entries[0].Delete()}finally{$zip.Dispose()}
    Refresh-NoticeArchiveHash
    Reject 'missing notice entry despite a consistent outer archive hash' 'notices archive/index consistency'
    Copy-Item -LiteralPath $noticeOriginal -Destination $noticeArchive -Force
    Copy-Item -LiteralPath $indexOriginal -Destination $indexPath -Force
    $index=Get-Content -LiteralPath $indexPath -Raw | ConvertFrom-Json
    $index.notices[0].sha256=('0'*64)
    $index | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $indexPath -Encoding utf8
    Reject 'corrupt full-path/hash index' 'full-path notice entry/index'
    Copy-Item -LiteralPath $indexOriginal -Destination $indexPath -Force
    Remove-Item -LiteralPath (Join-Path $temp 'licenses/GPL-3.0.txt') -Force
    Reject 'missing readable GPL grant' 'readable grant missing or corrupt'
} finally {
    if([IO.Path]::GetFullPath($temp).StartsWith([IO.Path]::GetTempPath(),[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $temp -Recurse -Force}
}