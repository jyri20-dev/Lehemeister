#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$RuntimeRoot,
    [Parameter(Mandatory=$true)][string]$SevenZip,
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$CacheRoot=(Join-Path $PSScriptRoot '../../release/ocr-cache/distribution')
)
$ErrorActionPreference='Stop'
$RuntimeRoot=[IO.Path]::GetFullPath($RuntimeRoot)
$CacheRoot=[IO.Path]::GetFullPath($CacheRoot)
$runtimeLock=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ocr-runtime.lock.json') -Raw | ConvertFrom-Json
$distribution=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ocr-distribution-bundle-inputs.json') -Raw | ConvertFrom-Json
$bundleLock=$runtimeLock.distributionBundle
New-Item -ItemType Directory -Path $CacheRoot -Force | Out-Null
$bundle=Join-Path $CacheRoot $bundleLock.file
if(!(Test-Path -LiteralPath $bundle)){
    & $Python (Join-Path $PSScriptRoot 'ocr-reconstruct-source-bundle.py') --seven-zip $SevenZip --cache $CacheRoot --output $bundle
    if($LASTEXITCODE -ne 0){throw 'Pinned source/notices reconstruction failed'}
}
if((Get-Item -LiteralPath $bundle).Length -ne $bundleLock.bytes -or (Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash.ToLowerInvariant() -ne $bundleLock.sha256){throw 'Pinned source/notices bundle hash/size mismatch'}
foreach($dll in $distribution.nativeDlls){
    if((Get-FileHash -LiteralPath (Join-Path $RuntimeRoot $dll.file) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dll.sha256){throw "Native DLL does not match source provenance: $($dll.file)"}
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sources=Join-Path $RuntimeRoot 'Sources'
New-Item -ItemType Directory -Path $sources -Force | Out-Null
Copy-Item -LiteralPath $bundle -Destination (Join-Path $sources $bundleLock.file) -Force
$zip=[IO.Compression.ZipFile]::OpenRead($bundle)
try{
    foreach($entry in $zip.Entries){
        $relative=$null
        if($entry.FullName -eq 'SOURCE-INDEX.md'){$relative='Sources/SOURCE-INDEX.md'}
        elseif($entry.FullName -eq 'manifest.json'){$relative='Sources/native-provenance.json'}
        elseif($entry.FullName -eq 'content-manifest.json'){$relative='Sources/content-manifest.json'}
        if(!$relative -or $entry.FullName.EndsWith('/')){continue}
        $target=[IO.Path]::GetFullPath((Join-Path $RuntimeRoot $relative))
        if(!$target.StartsWith($RuntimeRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe notice path'}
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($target)) -Force | Out-Null
        $reader=$entry.Open();$writer=[IO.File]::Create($target)
        try{$reader.CopyTo($writer)}finally{$writer.Dispose();$reader.Dispose()}
    }
}finally{$zip.Dispose()}
& $Python (Join-Path $PSScriptRoot 'stage_notices.py') --runtime-root $RuntimeRoot
if($LASTEXITCODE -ne 0){throw 'Portable full-path notice staging failed'}
$looseNotices=[IO.Path]::GetFullPath((Join-Path $RuntimeRoot 'licenses/components/notices'))
if(!$looseNotices.StartsWith($RuntimeRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe generated notice cleanup path'}
if(Test-Path -LiteralPath $looseNotices){Remove-Item -LiteralPath $looseNotices -Recurse -Force}
# Component-level library grants supersede broader binary-package/tool labels.
# All original texts are delivered, including alternative grants and source headers.
$libraryGrants=@{
    'libjbig-0.dll'='GPL-2.0-or-later'
    'libintl-8.dll'='LGPL-2.1-or-later'
    'libiconv-2.dll'='LGPL-2.1-or-later'
    'libidn2-0.dll'='LGPL-3.0-or-later OR GPL-2.0-or-later'
    'libunistring-5.dll'='LGPL-3.0-or-later OR GPL-3.0-or-later'
    'libgcc_s_seh-1.dll'='GPL-3.0-or-later WITH GCC-exception-3.1'
    'libstdc++-6.dll'='GPL-3.0-or-later WITH GCC-exception-3.1'
    'liblz4.dll'='BSD-2-Clause'
    'liblzma-5.dll'='0BSD'
    'libjpeg-8.dll'='IJG AND BSD-3-Clause AND Zlib'
    'libpng16-16.dll'='libpng license (complete text included)'
    'libbz2-1.dll'='bzip2 license (complete text included)'
    'libb2-1.dll'='CC0-1.0'
}
$licenses=@(@{files=@('tesseract.exe','libtesseract-5.dll','tessdata/eng.traineddata','tessdata/est.traineddata');license='Apache-2.0';notice='licenses/Tesseract-Apache-2.0.txt';sourceBundle='Sources/'+$bundleLock.file})
foreach($dll in $distribution.nativeDlls){
    $grant=$libraryGrants[$dll.file]
    if(!$grant){$grant=$dll.packageLicenseDeclarations -join ' / '}
    if(!$grant){throw "No component grant classification for $($dll.file)"}
    $licenses+=@{files=@($dll.file);license=$grant;originalPackageDeclarations=$dll.packageLicenseDeclarations;sourceBundle='Sources/'+$bundleLock.file;noticeArchive='licenses/component-notices.zip';noticeIndex='licenses/NOTICE-INDEX.json';provenance='Sources/native-provenance.json'}
}
@"
OFFLINE OCR RUNTIME 5.5.3 / win-x64 — COMPONENT NOTICES AND SOURCE DELIVERY

The native OCR combination includes GPL-covered JBIG-KIT. Its verified GPL-2.0-or-later
grant permits the GPLv3 distribution route used for this native combination, while
retaining Apache-2.0, LGPL, GCC Runtime Library Exception, BSD, MIT and other grants.
Tesseract and the eng/est models retain Apache-2.0 notices. This notice does not
assign a blanket license to the separate calculator application.

Full corresponding source archives, recipes, patches, GPLv3, LGPL and GCC exception
texts accompany these binaries in Sources/$($bundleLock.file).
SHA-256: $($bundleLock.sha256)
Sources/SOURCE-INDEX.md maps components to exact archives and explains rebuilding.
Full-path original notices are preserved in licenses/component-notices.zip;
licenses/NOTICE-INDEX.json maps each original path/hash and readable grant files.
Key GPL/LGPL/GCC-exception/Apache texts are also readable at short licenses/ paths.
Sources/native-provenance.json maps every DLL hash to exact binary/source packages.
runtime-manifest.json records each component grant, payload hash and import closure.

Recipients retain the modification, rebuilding and other rights granted by these
component licenses. Published-build hash checks do not prohibit recipient changes,
replace source delivery, or impose a blanket reverse-engineering restriction.

The two GCC runtime DLLs byte-match Debian GCC 14 POSIX packages. The tagged upstream
installer recipe names Ubuntu/win32 replacements, so source provenance is established
but a bit-for-bit clean-room rebuild of that entire published installer is not claimed.
Detached signatures are preserved where supplied; they were not separately verified
against an independently trusted keyring during this audit.
"@ | Set-Content -LiteralPath (Join-Path $RuntimeRoot 'THIRD-PARTY-NOTICES.txt') -Encoding utf8
$manifestPath=Join-Path $RuntimeRoot 'runtime-manifest.json'
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$manifest.licenses=$licenses
$manifest.licenseReview='complete'
$manifest.lockSha256=(Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'ocr-runtime.lock.json') -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest | Add-Member -MemberType NoteProperty -Name distribution -Value @{route='GPLv3 native OCR combination; original component grants retained';sourceBundle='Sources/'+$bundleLock.file;sourceBundleSha256=$bundleLock.sha256;sourceInputs=$bundleLock.sourceInputs;notices=$bundleLock.notices;nativeDlls=$bundleLock.nativeDlls;sourceIndex='Sources/SOURCE-INDEX.md';nativeProvenance='Sources/native-provenance.json';noticeArchive='licenses/component-notices.zip';noticeIndex='licenses/NOTICE-INDEX.json'} -Force
$manifest.files=@(Get-ChildItem -LiteralPath $RuntimeRoot -Recurse -File | Where-Object {$_.FullName -ne $manifestPath} | Sort-Object FullName | ForEach-Object {
    @{path=[IO.Path]::GetRelativePath($RuntimeRoot,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
})
$manifest | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $manifestPath -Encoding utf8
& (Join-Path $PSScriptRoot 'Test-OcrRuntime.ps1') -RuntimeRoot $RuntimeRoot -SkipRecognition
Write-Output "Staged full source delivery and original notices: $($bundleLock.bytes) bytes / $($bundleLock.notices) notices / $($bundleLock.nativeDlls) native provenance matches"
