#requires -Version 7.0
<#
Checks an actual desktop publish directory. This is a package gate, not a substitute
for Python unit tests, installed-runtime/host checks or the document UI workflow.
Negative cases remove files only from a unique private copy under ScratchRoot.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageRoot,
    [switch]$CheckNegativeCases,
    [string]$ScratchRoot = (Join-Path $PSScriptRoot '../release/document-validation/package-negative')
)
$ErrorActionPreference = 'Stop'
$PackageRoot = [IO.Path]::GetFullPath($PackageRoot)
$modules = @('document_analysis.py', 'document_contours.py', 'document_contracts.py',
    'document_coordinates.py', 'document_measurements.py', 'document_pdf.py', 'document_source.py')
$ocrRelative = 'ImportTools/Ocr/tesseract-5.5.3/win-x64'
$ocrVerifier = Join-Path $PSScriptRoot '../tools/ocr/Test-OcrRuntime.ps1'
# No VC++ Redistributable install on the PC: Test-VcRuntime.ps1 proves every C++ runtime import resolves app-locally.
$vcVerifier = Join-Path $PSScriptRoot '../tools/ocr/Test-VcRuntime.ps1'

function Assert-DocumentRegistration([string]$Root) {
    foreach ($relative in @('Calculaator.exe', 'Calculaator.dll', 'Calculaator.deps.json',
        'Calculaator.runtimeconfig.json', 'Setup-Import.cmd', 'ImportTools/worker.py',
        'ImportTools/requirements.txt') + @($modules | ForEach-Object { 'ImportTools/' + $_ })) {
        $file = Join-Path $Root $relative
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
            throw "DOCUMENT_PACKAGE_MISSING: $relative"
        }
    }
    # Reject an absent payload before any OCR process starts; the strict gate below
    # then proves actual hashes, source/notices, DLL closure, languages and recognition.
    foreach ($relative in @('runtime-manifest.json', 'tesseract.exe',
        'tessdata/eng.traineddata', 'tessdata/est.traineddata')) {
        if (!(Test-Path -LiteralPath (Join-Path $Root ($ocrRelative + '/' + $relative)) -PathType Leaf)) {
            throw "DOCUMENT_PACKAGE_OCR_MISSING: $relative"
        }
    }
    if (!(Test-Path -LiteralPath (Join-Path $Root 'import-runtime/Scripts/python.exe') -PathType Leaf)) {
        throw "DOCUMENT_PACKAGE_VCRUNTIME_MISSING: python.exe"
    }
}

Assert-DocumentRegistration $PackageRoot
if ($CheckNegativeCases) {
    $scratch = [IO.Path]::GetFullPath($ScratchRoot)
    New-Item -ItemType Directory -Path $scratch -Force | Out-Null
    $copy = Join-Path $scratch ('document-package-' + [guid]::NewGuid().ToString('N'))
    if ($PackageRoot.StartsWith($scratch + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        $scratch.Equals($PackageRoot, [StringComparison]::OrdinalIgnoreCase) -or
        $scratch.StartsWith($PackageRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Negative-case scratch and package directories must be separate'
    }
    Copy-Item -LiteralPath $PackageRoot -Destination $copy -Recurse
    try {
        foreach ($case in @(
            @('ImportTools/document_analysis.py', 'DOCUMENT_PACKAGE_MISSING: ImportTools/document_analysis.py'),
            @(($ocrRelative + '/tessdata/est.traineddata'), 'DOCUMENT_PACKAGE_OCR_MISSING: tessdata/est.traineddata'),
            @('import-runtime/Scripts/python.exe', 'DOCUMENT_PACKAGE_VCRUNTIME_MISSING: python.exe')
        )) {
            $target = Join-Path $copy $case[0]
            Remove-Item -LiteralPath $target -Force
            $rejected = $false
            try { Assert-DocumentRegistration $copy }
            catch {
                if ($_.Exception.Message -ceq $case[1]) { $rejected = $true }
                else { throw }
            }
            if (!$rejected) { throw "Missing-file regression accepted: $($case[0])" }
            Write-Output "PASS negative package gate: $($case[0]) rejected"
            Copy-Item -LiteralPath (Join-Path $PackageRoot $case[0]) -Destination $target
        }
    }
    finally {
        $resolvedCopy = [IO.Path]::GetFullPath($copy)
        if (!$resolvedCopy.StartsWith($scratch + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Refusing cleanup outside package-negative scratch'
        }
        Remove-Item -LiteralPath $resolvedCopy -Recurse -Force
    }
}
& $ocrVerifier -RuntimeRoot (Join-Path $PackageRoot $ocrRelative)
& $vcVerifier -RuntimeRoot (Join-Path $PackageRoot 'import-runtime')
Write-Output "PASS document package registration: worker, $($modules.Count) v2 modules, strict pinned OCR payload, VC++ runtime imports resolved"
