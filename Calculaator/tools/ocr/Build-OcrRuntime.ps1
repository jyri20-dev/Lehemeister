#requires -Version 7.0
[CmdletBinding()]
param([string]$RepositoryRoot = (Join-Path $PSScriptRoot '../..'), [switch]$ExtractOnly)
$ErrorActionPreference = 'Stop'
$RepositoryRoot = [IO.Path]::GetFullPath($RepositoryRoot)
$cache = Join-Path $RepositoryRoot 'release/ocr-cache'
$lockPath = Join-Path $PSScriptRoot 'ocr-runtime.lock.json'
$lock = Get-Content -LiteralPath $lockPath -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Force -Path $cache | Out-Null
foreach ($artifact in $lock.artifacts) {
    $target = Join-Path $cache $artifact.file
    if (!(Test-Path -LiteralPath $target)) {
        Invoke-WebRequest -Uri $artifact.url -OutFile "$target.partial"
        if ((Get-Item -LiteralPath "$target.partial").Length -ne $artifact.bytes -or (Get-FileHash -LiteralPath "$target.partial" -Algorithm SHA256).Hash.ToLowerInvariant() -ne $artifact.sha256) { throw "Downloaded artifact mismatch: $($artifact.id)" }
        Move-Item -LiteralPath "$target.partial" -Destination $target
    }
    if ((Get-Item -LiteralPath $target).Length -ne $artifact.bytes -or (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -ne $artifact.sha256) { throw "Cached artifact mismatch: $($artifact.id)" }
    Write-Output "Verified $($artifact.id): $($artifact.bytes) bytes $($artifact.sha256)"
}
if (!('OcrMsiStreams' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
public static class OcrMsiStreams {
 [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiOpenDatabase(string path,IntPtr mode,out uint db);
 [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiDatabaseOpenView(uint db,string query,out uint view);
 [DllImport("msi.dll")] static extern uint MsiViewExecute(uint view,uint record);
 [DllImport("msi.dll")] static extern uint MsiViewFetch(uint view,out uint record);
 [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern uint MsiRecordGetString(uint record,uint field,StringBuilder value,ref uint size);
 [DllImport("msi.dll")] static extern uint MsiRecordReadStream(uint record,uint field,byte[] data,ref uint size);
 [DllImport("msi.dll")] static extern uint MsiCloseHandle(uint handle);
 static void Check(uint code) { if(code!=0) throw new IOException("MSI read failed: "+code); }
 public static string[] Extract(string msi,string output) {
  uint db=0,view=0; var names=new System.Collections.Generic.List<string>();
  try { Check(MsiOpenDatabase(msi,IntPtr.Zero,out db)); Check(MsiDatabaseOpenView(db,"SELECT `Name`, `Data` FROM `_Streams`",out view)); Check(MsiViewExecute(view,0));
   uint record; uint result;
   while((result=MsiViewFetch(view,out record))==0) { try { uint count=1024;var name=new StringBuilder((int)count);Check(MsiRecordGetString(record,1,name,ref count));
    if(!name.ToString().EndsWith(".cab",StringComparison.OrdinalIgnoreCase)) continue;
    if(Path.GetFileName(name.ToString())!=name.ToString()) throw new IOException("Invalid cabinet name");
    string path=Path.Combine(output,name.ToString()); using(var stream=File.Create(path)) { var buffer=new byte[65536]; do { count=(uint)buffer.Length;Check(MsiRecordReadStream(record,2,buffer,ref count));stream.Write(buffer,0,(int)count); } while(count>0); } names.Add(path);
   } finally { MsiCloseHandle(record); } }
   if(result!=259) Check(result);return names.ToArray();
  } finally { if(view!=0) MsiCloseHandle(view);if(db!=0) MsiCloseHandle(db); }
 }
}
'@
}
$bootstrap = Join-Path $cache ('7zip-26.04-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $bootstrap | Out-Null
$cabinets = [OcrMsiStreams]::Extract((Join-Path $cache '7z2604-x64.msi'),$bootstrap)
if (!$cabinets.Count) { throw 'MSI contains no cabinet stream' }
foreach ($cabinet in $cabinets) {
    & (Join-Path $env:WINDIR 'System32/expand.exe') '-F:*' $cabinet $bootstrap | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Cabinet expansion failed' }
}
$seven = Get-ChildItem -LiteralPath $bootstrap -File | Where-Object { $_.Name -match '^_?7z\.exe$' } | Select-Object -First 1
$dll = Get-ChildItem -LiteralPath $bootstrap -File | Where-Object { $_.Name -match '^_?7z\.dll$' } | Select-Object -First 1
if (!$seven -or !$dll) { throw "7-Zip cabinet layout not recognized: $bootstrap" }
if ($seven.Name -ne '7z.exe') { Copy-Item -LiteralPath $seven.FullName -Destination (Join-Path $bootstrap '7z.exe') }
if ($dll.Name -ne '7z.dll') { Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $bootstrap '7z.dll') }
$sevenExe = Join-Path $bootstrap '7z.exe'
$capabilities = & $sevenExe i | Out-String
if ($LASTEXITCODE -ne 0 -or $capabilities -notmatch '7-Zip 26\.04' -or $capabilities -notmatch 'Nsis') { throw 'Full NSIS-capable 7-Zip 26.04 required' }
$payload = @(Get-ChildItem -LiteralPath $bootstrap -File | ForEach-Object { @{path=$_.Name;bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()} })
@{ version='26.04';source='7z2604-x64.msi';files=$payload;capabilities=$capabilities } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $bootstrap 'bootstrap-manifest.json') -Encoding utf8
$staging = Join-Path $cache ('tesseract-staging-' + [guid]::NewGuid().ToString('N'))
& $sevenExe x (Join-Path $cache 'tesseract-ocr-w64-setup-5.5.3.20260724.exe') "-o$staging" -y | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'NSIS extraction failed' }
Write-Output "Extracted only (no installer executed): $staging"
if ($ExtractOnly) { return }
$python = Join-Path $RepositoryRoot 'release/document-validation/runtime/Scripts/python.exe'
if (!(Test-Path -LiteralPath $python)) { throw 'Provision the isolated document-validation Python first (PE inspection uses only stdlib)' }
$runtime = Join-Path $RepositoryRoot 'release/ocr-runtime/tesseract-5.5.3/win-x64'
if (Test-Path -LiteralPath $runtime) { throw "Runtime already exists; retain it as evidence or move it explicitly before rebuilding: $runtime" }
New-Item -ItemType Directory -Path (Join-Path $runtime 'tessdata/configs'),(Join-Path $runtime 'licenses') -Force | Out-Null
$queue = [Collections.Generic.Queue[string]]::new(); $queue.Enqueue('tesseract.exe')
$visited = @{}; $dependencies = @()
while ($queue.Count -gt 0) {
    $name = $queue.Dequeue()
    if ($visited.ContainsKey($name.ToLowerInvariant())) { continue }
    $visited[$name.ToLowerInvariant()] = $true
    $source = Join-Path $staging $name
    if (!(Test-Path -LiteralPath $source)) { throw "Dependency missing from pinned installer: $name" }
    $entry = (& $python (Join-Path $PSScriptRoot 'inspect_pe.py') $source | Out-String | ConvertFrom-Json)[0]
    if ($LASTEXITCODE -ne 0 -or $entry.machine -ne 'AMD64') { throw "Not x64: $name" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $runtime $name)
    $dependencies += $entry
    foreach ($import in $entry.imports) {
        if (Test-Path -LiteralPath (Join-Path $staging $import)) { $queue.Enqueue($import) }
        elseif (!(Test-Path -LiteralPath (Join-Path $env:WINDIR "System32/$import")) -and $import -notmatch '^(api-ms-|ext-ms-)') { throw "Unresolved import $import in $name" }
    }
}
foreach ($language in @('eng','est')) { Copy-Item -LiteralPath (Join-Path $cache "$language.traineddata") -Destination (Join-Path $runtime "tessdata/$language.traineddata") }
Copy-Item -LiteralPath (Join-Path $staging 'tessdata/configs/tsv') -Destination (Join-Path $runtime 'tessdata/configs/tsv')
Copy-Item -LiteralPath (Join-Path $staging 'doc/LICENSE') -Destination (Join-Path $runtime 'licenses/Tesseract-Apache-2.0.txt')
$licenses = @(
 @{ files=@('tesseract.exe','libtesseract-5.dll','tessdata/eng.traineddata','tessdata/est.traineddata');license='Apache-2.0';source='https://github.com/tesseract-ocr/tesseract/blob/5.5.3/LICENSE';notice='licenses/Tesseract-Apache-2.0.txt';status='included' },
 @{ files=@($dependencies.file | Where-Object { $_ -notin @('tesseract.exe','libtesseract-5.dll') });license='per-component review required';source='pinned Windows installer DLL payload; no accompanying DLL license texts';status='blocked' }
)
@"
OFFLINE OCR RUNTIME 5.5.3 / win-x64
Tesseract and eng/est tessdata_fast models: Apache-2.0 (included).
The complete binary package is NOT licensed as Apache-2.0.
See runtime-manifest.json for the exact dependency closure and every binary hash.
REDISTRIBUTION BLOCKED: upstream installer contains third-party DLLs without their license/source bundles.
Per-component license texts, attribution and corresponding-source obligations must be resolved before desktop publication.
In particular inspect libjbig and LGPL/GCC runtime dependencies; do not waive this gate based on successful OCR.
This staging payload is for local validation only.
"@ | Set-Content -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.txt') -Encoding utf8
$files = @(Get-ChildItem -LiteralPath $runtime -Recurse -File | ForEach-Object { @{path=[IO.Path]::GetRelativePath($runtime,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()} })
@{schemaVersion=1;version=$lock.version;platform=$lock.platform;lockSha256=(Get-FileHash -LiteralPath $lockPath -Algorithm SHA256).Hash.ToLowerInvariant();bootstrapManifest=[IO.Path]::GetRelativePath($RepositoryRoot,(Join-Path $bootstrap 'bootstrap-manifest.json'));files=$files;dependencies=$dependencies;licenses=$licenses;licenseReview='blocked'} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $runtime 'runtime-manifest.json') -Encoding utf8
Write-Output "Staged local validation runtime: $runtime ($($dependencies.Count) PE images); redistribution remains BLOCKED pending DLL notices/source review"
& (Join-Path $PSScriptRoot 'Complete-OcrDistribution.ps1') -RuntimeRoot $runtime -SevenZip $sevenExe -Python $python
