#requires -Version 7.0
<#
Proves that PDF reading in the packaged import runtime works on a PC without the Microsoft Visual C++
Redistributable installed. Since PyMuPDF was replaced (December 2026) no app-local msvcp140.dll is shipped:
nothing in the runtime needs one (numpy carries its own hashed copy; vcruntime140 ships with CPython).
1. python.exe is present in import-runtime/Scripts.
2. PE closure: every msvcp*/vcruntime*/concrt*/vccorlib*/vcomp* import (normal and delay-load) of every
   .exe/.dll/.pyd under the runtime resolves app-locally (Scripts, next to python.exe, the importing file's folder
   or a wheel's own *.libs folder). A new dependency on the system's msvcp140.dll fails here.
3. Load probe: PDFium and pdfminer.six open a PDF, with PATH holding System32 only, and no msvcp140.dll
   from outside the runtime is loaded in that process.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeRoot
)
$ErrorActionPreference = 'Stop'
$RuntimeRoot = [IO.Path]::GetFullPath($RuntimeRoot)
$scripts = Join-Path $RuntimeRoot 'Scripts'
if (!(Test-Path -LiteralPath (Join-Path $scripts 'python.exe') -PathType Leaf)) { throw 'DOCUMENT_PACKAGE_VCRUNTIME_MISSING: python.exe' }

function Get-PeImports([string]$Path) {
    $data = [IO.File]::ReadAllBytes($Path)
    if ($data.Length -lt 64 -or $data[0] -ne 0x4D -or $data[1] -ne 0x5A) { return @() }
    $pe = [BitConverter]::ToInt32($data, 0x3c)
    if ($pe -lt 0 -or $pe + 24 -gt $data.Length -or [BitConverter]::ToUInt32($data, $pe) -ne 0x4550) { return @() }
    $magic = [BitConverter]::ToUInt16($data, $pe + 24)
    $directories = $pe + 24 + $(if ($magic -eq 0x20b) { 112 } else { 96 })
    $sections = @()
    $first = $pe + 24 + [BitConverter]::ToUInt16($data, $pe + 20)
    for ($i = 0; $i -lt [BitConverter]::ToUInt16($data, $pe + 6); $i++) {
        $s = $first + 40 * $i
        $sections += , @([BitConverter]::ToUInt32($data, $s + 12), [Math]::Max([BitConverter]::ToUInt32($data, $s + 8), [BitConverter]::ToUInt32($data, $s + 16)), [BitConverter]::ToUInt32($data, $s + 20))
    }
    function Offset([uint32]$Rva) {
        foreach ($section in $sections) { if ($Rva -ge $section[0] -and $Rva -lt $section[0] + $section[1]) { return [int]($section[2] + $Rva - $section[0]) } }
        throw "Invalid PE RVA in $Path"
    }
    function Name([int]$At) { $end = [Array]::IndexOf($data, [byte]0, $At); [Text.Encoding]::ASCII.GetString($data, $At, $end - $At) }
    $names = [Collections.Generic.List[string]]::new()
    # Data directory 1 = imports (20-byte descriptors, name at +12); 13 = delay-load imports (32 bytes, name at +4).
    foreach ($table in @(@(1, 20, 12), @(13, 32, 4))) {
        $rva = [BitConverter]::ToUInt32($data, $directories + 8 * $table[0])
        if ($rva -eq 0) { continue }
        $p = Offset $rva
        while ($p + $table[1] -le $data.Length -and ($data[$p..($p + $table[1] - 1)] | Where-Object { $_ -ne 0 })) {
            $names.Add((Name (Offset ([BitConverter]::ToUInt32($data, $p + $table[2])))).ToLowerInvariant())
            $p += $table[1]
        }
    }
    return $names
}

$checked = 0
$resolved = [Collections.Generic.SortedSet[string]]::new()
# delvewheel wheels (numpy) carry their own hashed copies in site-packages/<name>.libs, added with os.add_dll_directory.
$libs = @(Get-ChildItem -LiteralPath $RuntimeRoot -Recurse -Directory -Filter '*.libs' | ForEach-Object FullName)
foreach ($module in Get-ChildItem -LiteralPath $RuntimeRoot -Recurse -File | Where-Object { $_.Extension -in '.exe', '.dll', '.pyd' }) {
    $checked++
    foreach ($import in Get-PeImports $module.FullName) {
        if ($import -notmatch '^(msvcp|vcruntime|concrt|vccorlib|vcomp)\d') { continue }
        if (!(Test-Path -LiteralPath (Join-Path $scripts $import) -PathType Leaf) -and
            !(Test-Path -LiteralPath (Join-Path $module.DirectoryName $import) -PathType Leaf) -and
            !($libs | Where-Object { Test-Path -LiteralPath (Join-Path $_ $import) -PathType Leaf })) {
            throw "DOCUMENT_PACKAGE_VCRUNTIME_UNRESOLVED: $import ($([IO.Path]::GetRelativePath($RuntimeRoot, $module.FullName)))"
        }
        [void]$resolved.Add($import)
    }
}

# 3. Load probe: PDFium and pdfminer.six open a PDF; a msvcp140.dll loaded in that process must come from the
#    runtime itself, so the PC's own (or missing) VC++ Redistributable is not used. PATH holds System32 only.
$probe = @'
import ctypes, ctypes.wintypes as w, io, sys
import pypdfium2 as pdfium
from pdfminer.pdfparser import PDFParser
from pdfminer.pdfdocument import PDFDocument
from pdfminer.pdfpage import PDFPage
d = pdfium.PdfDocument.new(); d.new_page(100, 100); b = io.BytesIO(); d.save(b)
assert len(pdfium.PdfDocument(b.getvalue())) == 1
assert len(list(PDFPage.create_pages(PDFDocument(PDFParser(io.BytesIO(b.getvalue())))))) == 1
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.GetModuleHandleW.restype = w.HMODULE; k.GetModuleHandleW.argtypes = [w.LPCWSTR]
k.GetModuleFileNameW.argtypes = [w.HMODULE, w.LPWSTR, w.DWORD]
for name in sys.argv[1:]:
    h = k.GetModuleHandleW(name); b = ctypes.create_unicode_buffer(32768)
    print(name + '=' + (b.value if h and k.GetModuleFileNameW(h, b, 32768) else ''))
'@
$saved = @{ PATH = $env:PATH; PYTHONHOME = $env:PYTHONHOME; PYTHONPATH = $env:PYTHONPATH }
try {
    $env:PATH = Join-Path $env:SystemRoot 'System32'; $env:PYTHONHOME = $null; $env:PYTHONPATH = $null
    $loaded = & (Join-Path $scripts 'python.exe') -I -c $probe 'msvcp140.dll' 2>&1
    $code = $LASTEXITCODE
} finally { foreach ($k in $saved.Keys) { Set-Item -Path "env:$k" -Value $saved[$k] } }
if ($code -ne 0) { throw "DOCUMENT_PACKAGE_VCRUNTIME_LOAD: PDFium/pdfminer.six did not open a PDF (exit $code): $($loaded -join ' ')" }
$line = @($loaded | Where-Object { "$_".StartsWith('msvcp140.dll=') })[0]
$path = if ($line) { "$line".Substring('msvcp140.dll='.Length) } else { '' }
if ($path -and ![IO.Path]::GetFullPath($path).StartsWith($RuntimeRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw "DOCUMENT_PACKAGE_VCRUNTIME_LOAD: msvcp140.dll loaded from '$path', outside the runtime"
}
Write-Output "PASS VC++ runtime: $checked PE files, imports resolved app-locally: $([string]::Join(', ', $resolved)); PDFium and pdfminer.six opened a PDF without the system msvcp140.dll"
