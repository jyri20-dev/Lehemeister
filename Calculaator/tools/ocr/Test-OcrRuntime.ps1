#requires -Version 7.0
[CmdletBinding()]
param([string]$RuntimeRoot = (Join-Path $PSScriptRoot '../../release/ocr-runtime/tesseract-5.5.3/win-x64'), [switch]$SkipRecognition, [switch]$LocalValidationOnly)
$ErrorActionPreference = 'Stop'
$RuntimeRoot = [IO.Path]::GetFullPath($RuntimeRoot)
$manifestPath = Join-Path $RuntimeRoot 'runtime-manifest.json'
if (!(Test-Path -LiteralPath $manifestPath)) { throw "OCR runtime manifest missing: $manifestPath" }
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$locked = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ocr-runtime.lock.json') -Raw | ConvertFrom-Json
if ($manifest.version -ne $locked.version -or $manifest.platform -ne $locked.platform) { throw 'Unexpected OCR runtime version/platform' }
foreach($entryPoint in $locked.nativeEntryPoints.PSObject.Properties){
    $path=Join-Path $RuntimeRoot $entryPoint.Name
    if(!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entryPoint.Value){throw "Pinned OCR executable/DLL mismatch: $($entryPoint.Name)"}
}
if(!$LocalValidationOnly){
    $sourceLock=$locked.distributionBundle
    $source=Join-Path $RuntimeRoot ('Sources/'+$sourceLock.file)
    if(!(Test-Path -LiteralPath $source)){throw 'OCR source/notices delivery missing'}
    if((Get-Item -LiteralPath $source).Length -ne $sourceLock.bytes -or (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sourceLock.sha256){throw 'OCR source/notices delivery hash/size mismatch'}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($source)
    function Read-ZipJson($archive,$name){
        $entry=$archive.GetEntry($name);if(!$entry){throw "OCR source/notices ZIP entry missing: $name"}
        $reader=[IO.StreamReader]::new($entry.Open(),[Text.Encoding]::UTF8)
        try{return ($reader.ReadToEnd() | ConvertFrom-Json)}finally{$reader.Dispose()}
    }
    function Hash-ZipEntry($entry){
        $stream=$entry.Open();$sha=[Security.Cryptography.SHA256]::Create()
        try{return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','').ToLowerInvariant()}finally{$sha.Dispose();$stream.Dispose()}
    }
    $noticeZip=$null
    try{
        $content=Read-ZipJson $zip 'content-manifest.json'
        $provenance=Read-ZipJson $zip 'manifest.json'
        $noticePath=Join-Path $RuntimeRoot 'licenses/component-notices.zip'
        $noticeIndexPath=Join-Path $RuntimeRoot 'licenses/NOTICE-INDEX.json'
        if(!(Test-Path -LiteralPath $noticePath) -or !(Test-Path -LiteralPath $noticeIndexPath)){throw 'Portable OCR full-path notices archive/index missing'}
        $noticeZip=[IO.Compression.ZipFile]::OpenRead($noticePath)
        $noticeIndex=Get-Content -LiteralPath $noticeIndexPath -Raw | ConvertFrom-Json
        if($noticeZip.Entries.Count -ne $sourceLock.notices -or $noticeIndex.notices.Count -ne $sourceLock.notices -or $noticeIndex.readableGrants.Count -ne 6 -or $noticeIndex.archive -ne 'component-notices.zip' -or $noticeIndex.sourceBundleSha256 -ne $sourceLock.sha256 -or $noticeIndex.archiveSha256 -ne (Get-FileHash -LiteralPath $noticePath -Algorithm SHA256).Hash.ToLowerInvariant()){throw 'OCR notices archive/index consistency failure'}
        if($provenance.nativeDlls.Count -ne $sourceLock.nativeDlls -or $provenance.sourceInputs.Count -ne $sourceLock.sourceInputs){throw 'OCR source/native provenance inventory mismatch'}
        foreach($dll in $provenance.nativeDlls){
            $path=Join-Path $RuntimeRoot $dll.file
            if(!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dll.sha256){throw "Native DLL/source provenance mismatch: $($dll.file)"}
        }
        $notices=0;$sources=0
        foreach($row in $content){
            $entry=$zip.GetEntry($row.path)
            if(!$entry -or $entry.Length -ne $row.size -or (Hash-ZipEntry $entry) -ne $row.sha256){throw "OCR source/notices ZIP content mismatch: $($row.path)"}
            $relative=$null
            if($row.path.StartsWith('notices/')){
                $notices++
                $notice=$noticeZip.GetEntry($row.path)
                $indexed=@($noticeIndex.notices | Where-Object {$_.path -ceq $row.path})
                if(!$notice -or $notice.Length -ne $row.size -or (Hash-ZipEntry $notice) -ne $row.sha256 -or $indexed.Count -ne 1 -or $indexed[0].size -ne $row.size -or $indexed[0].sha256 -ne $row.sha256){throw "OCR full-path notice entry/index missing or corrupt: $($row.path)"}
            }
            elseif($row.path.StartsWith('sources/')){$sources++}
            elseif($row.path -eq 'SOURCE-INDEX.md'){$relative='Sources/SOURCE-INDEX.md'}
            elseif($row.path -eq 'manifest.json'){$relative='Sources/native-provenance.json'}
            if($relative){
                $path=[IO.Path]::GetFullPath((Join-Path $RuntimeRoot $relative))
                if(!$path.StartsWith($RuntimeRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe source/notices path'}
                if(!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $row.size -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $row.sha256){throw "OCR extracted source/notices missing or corrupt: $relative"}
            }
        }
        if($notices -ne $sourceLock.notices -or $sources -ne $sourceLock.sourceInputs){throw 'OCR source/notices delivery count mismatch'}
        foreach($grant in $noticeIndex.readableGrants){
            $entry=$zip.GetEntry($grant.sourcePath)
            $path=[IO.Path]::GetFullPath((Join-Path $RuntimeRoot $grant.path))
            if(!$path.StartsWith($RuntimeRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe readable grant path'}
            if(!$entry -or $entry.Length -ne $grant.size -or (Hash-ZipEntry $entry) -ne $grant.sha256 -or !(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $grant.size -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $grant.sha256){throw "OCR readable grant missing or corrupt: $($grant.path)"}
        }
        if((Get-FileHash -LiteralPath (Join-Path $RuntimeRoot 'Sources/SOURCE-INDEX.md') -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sourceLock.sourceIndexSha256){throw 'OCR source/rebuild index mismatch'}
    }finally{if($noticeZip){$noticeZip.Dispose()};$zip.Dispose()}
}
foreach ($model in @($locked.artifacts | Where-Object { $_.id -in @('eng','est') })) {
    $path = Join-Path $RuntimeRoot "tessdata/$($model.file)"
    if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $model.bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $model.sha256) { throw "Pinned model hash/size mismatch: $($model.id)" }
}
foreach ($file in $manifest.files) {
    $path = [IO.Path]::GetFullPath((Join-Path $RuntimeRoot $file.path))
    if (!$path.StartsWith($RuntimeRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest path escapes runtime' }
    if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -ne $file.bytes -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $file.sha256) { throw "OCR payload hash/size mismatch: $($file.path)" }
}
if (!(Test-Path -LiteralPath (Join-Path $RuntimeRoot 'THIRD-PARTY-NOTICES.txt'))) { throw 'OCR notices missing' }
if (!$manifest.dependencies -or !$manifest.licenses) { throw 'OCR dependency/license inventory missing' }
if ($manifest.licenseReview -ne 'complete') {
    if (!$LocalValidationOnly) { throw 'OCR dependency/license review incomplete; package acceptance blocked' }
    Write-Warning 'LOCAL VALIDATION ONLY: redistribution/package acceptance remains blocked'
}
foreach ($dependency in $manifest.dependencies) {
    if ($dependency.machine -ne 'AMD64') { throw "Non-x64 image: $($dependency.file)" }
    foreach ($dll in $dependency.imports) {
        if (!(Test-Path -LiteralPath (Join-Path $RuntimeRoot $dll)) -and !(Test-Path -LiteralPath (Join-Path $env:WINDIR "System32/$dll")) -and $dll -notmatch '^(api-ms-|ext-ms-)') { throw "Unresolved DLL dependency $dll in $($dependency.file)" }
    }
}
$exe = Join-Path $RuntimeRoot 'tesseract.exe'
$version = & $exe --version 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or $version -notmatch 'tesseract v?5\.5\.3') { throw "Incorrect OCR version: $version" }
$langs = & $exe --list-langs --tessdata-dir (Join-Path $RuntimeRoot 'tessdata') 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or $langs -notmatch '(?m)^eng\s*$' -or $langs -notmatch '(?m)^est\s*$') { throw "Locked OCR languages unavailable: $langs" }
if (!$SkipRecognition) {
    Add-Type -AssemblyName System.Drawing
    $temp = Join-Path ([IO.Path]::GetTempPath()) ('OCR täpid (test) & ' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        $testRuntime = Join-Path $temp 'Mudelid õä (eng+est) & mootor'
        Copy-Item -LiteralPath $RuntimeRoot -Destination $testRuntime -Recurse
        $testExe = Join-Path $testRuntime 'tesseract.exe'
        $image = Join-Path $temp 'Paksus õ (3) & kogus.png'
        $bitmap = [Drawing.Bitmap]::new(1500,400)
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $font = [Drawing.Font]::new('Arial',52)
        try { $graphics.Clear([Drawing.Color]::White); $graphics.DrawString('Paksus 3 mm / Kogus 2 tk',$font,[Drawing.Brushes]::Black,30,120); $bitmap.Save($image,[Drawing.Imaging.ImageFormat]::Png) }
        finally { $font.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
        $tsv = & $testExe $image stdout --tessdata-dir (Join-Path $testRuntime 'tessdata') -l eng+est --oem 1 --psm 11 tsv 2> (Join-Path $temp 'stderr.txt')
        if ($LASTEXITCODE -ne 0) { throw 'Synthetic OCR failed' }
        $words = @($tsv | ConvertFrom-Csv -Delimiter "`t" | Where-Object { $_.level -eq '5' -and $_.text.Trim() })
        if (!($words | Where-Object { $_.text -eq '3' }) -or !($words | Where-Object { $_.text -eq '2' }) -or !($words | Where-Object { [int]$_.width -gt 0 -and [int]$_.height -gt 0 })) { throw 'Synthetic OCR did not find 3/2 and word boxes' }
        Write-Output "PASS synthetic OCR: $($words.text -join ' ')"
    } finally { if ([IO.Path]::GetFullPath($temp).StartsWith([IO.Path]::GetTempPath(),[StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $temp -Recurse -Force } }
}
if ($LocalValidationOnly) { Write-Output "PASS local OCR validation: $($manifest.files.Count) files, $($manifest.dependencies.Count) x64 images; package acceptance NOT established" }
else { Write-Output "PASS OCR runtime: $($manifest.files.Count) verified files, $($manifest.dependencies.Count) x64 images, eng+est, Tesseract 5.5.3, notices" }
