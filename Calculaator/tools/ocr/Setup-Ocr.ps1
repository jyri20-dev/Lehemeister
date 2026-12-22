#requires -Version 5.1
# Paigaldab tekstituvastuse (Tesseract OCR 5.5.3, eesti ja inglise keel) selle kasutaja arvutisse.
# Lehemeister kaivitab selle ise, kui "Pildist / PDF-ist" vajab tekstituvastust. PowerShell 7 ega administraatori oigusi ei ole vaja.
# Failid laetakse ametlikest allikatest; suurus ja SHA-256 kontrollitakse ocr-runtime.lock.json jargi. Installerit ei kaivitata,
# see pakitakse ainult lahti (sama viis nagu Build-OcrRuntime.ps1).
[CmdletBinding()]
param([string]$Target = (Join-Path $env:LOCALAPPDATA 'Calculaator\ocr\tesseract-5.5.3\win-x64'))
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$work = Join-Path ([IO.Path]::GetTempPath()) ('lehemeister-ocr-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    $lock = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ocr-runtime.lock.json') -Raw | ConvertFrom-Json
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    foreach ($artifact in $lock.artifacts) {
        $file = Join-Path $work $artifact.file
        Write-Output "Laen alla: $($artifact.file) ($([math]::Round($artifact.bytes / 1MB, 1)) MB)"
        Invoke-WebRequest -UseBasicParsing -Uri $artifact.url -OutFile $file
        if ((Get-Item -LiteralPath $file).Length -ne $artifact.bytes -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $artifact.sha256) {
            throw "Allalaetud fail ei ole oodatud fail: $($artifact.file)"
        }
    }
    Write-Output 'Pakin lahti...'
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
    $bootstrap = Join-Path $work '7zip'
    New-Item -ItemType Directory -Path $bootstrap | Out-Null
    $cabinets = [OcrMsiStreams]::Extract((Join-Path $work '7z2604-x64.msi'), $bootstrap)
    if (!$cabinets.Count) { throw '7-Zipi paketi lahtipakkimine ebaonnestus.' }
    foreach ($cabinet in $cabinets) {
        & (Join-Path $env:WINDIR 'System32\expand.exe') '-F:*' $cabinet $bootstrap | Out-Null
        if ($LASTEXITCODE -ne 0) { throw '7-Zipi paketi lahtipakkimine ebaonnestus (expand).' }
    }
    foreach ($name in @('7z.exe', '7z.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $bootstrap $name))) { Copy-Item -LiteralPath (Join-Path $bootstrap "_$name") -Destination (Join-Path $bootstrap $name) }
    }
    $payload = Join-Path $work 'tesseract'
    & (Join-Path $bootstrap '7z.exe') x (Join-Path $work 'tesseract-ocr-w64-setup-5.5.3.20260724.exe') "-o$payload" -y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Tesseracti lahtipakkimine ebaonnestus.' }

    $staging = "$Target.uus"
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
    New-Item -ItemType Directory -Force -Path (Join-Path $staging 'tessdata\configs'), (Join-Path $staging 'licenses') | Out-Null
    Copy-Item -LiteralPath (Join-Path $payload 'tesseract.exe') -Destination $staging
    Get-ChildItem -LiteralPath $payload -Filter '*.dll' -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $staging }
    foreach ($language in @('eng', 'est')) { Copy-Item -LiteralPath (Join-Path $work "$language.traineddata") -Destination (Join-Path $staging 'tessdata') }
    Copy-Item -LiteralPath (Join-Path $payload 'tessdata\configs\tsv') -Destination (Join-Path $staging 'tessdata\configs')
    Copy-Item -LiteralPath (Join-Path $payload 'doc\LICENSE') -Destination (Join-Path $staging 'licenses\Tesseract-Apache-2.0.txt')
    foreach ($entry in $lock.nativeEntryPoints.PSObject.Properties) {
        if ((Get-FileHash -LiteralPath (Join-Path $staging $entry.Name) -Algorithm SHA256).Hash.ToLowerInvariant() -ne $entry.Value) { throw "Kontroll ebaonnestus: $($entry.Name)" }
    }
    $languages = & (Join-Path $staging 'tesseract.exe') '--tessdata-dir' (Join-Path $staging 'tessdata') '--list-langs'
    if ($LASTEXITCODE -ne 0 -or ($languages -notcontains 'est') -or ($languages -notcontains 'eng')) { throw 'Tesseract ei kaivitunud.' }

    if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Recurse -Force }
    Move-Item -LiteralPath $staging -Destination $Target
    Write-Output "Tekstituvastus on paigaldatud: $Target"
    exit 0
} catch {
    Write-Output "Tekstituvastuse paigaldamine ebaonnestus: $($_.Exception.Message)"
    exit 1
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
