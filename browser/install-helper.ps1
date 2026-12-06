#requires -version 5.1
<#
    Installs only the local helper used by the Discord Web (Chrome/Edge/Firefox)
    version. Discord desktop does not need this helper: its detection runs
    inside Discord itself.
#>

param(
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

function Say($msg) { Write-Host ""; Write-Host "==> $msg" -ForegroundColor Cyan }
function Ok($msg) { Write-Host "  [ok] $msg" -ForegroundColor Green }
function Fail($msg) {
    Write-Host ""
    Write-Host "  [error] $msg" -ForegroundColor Red
    Write-Host ""
    if (-not $NoPause) { Read-Host "Press Enter to close" }
    exit 1
}

function Find-CSharpCompiler {
    $candidates = @(
        (Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
        (Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe")
    )
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root "native\StatusFixerHelper.cs"
if (-not (Test-Path $source)) {
    Fail "native\StatusFixerHelper.cs was not found. Extract the whole repository."
}

$csc = Find-CSharpCompiler
if (-not $csc) {
    Fail "The .NET Framework C# compiler (csc.exe) was not found. Install .NET Framework 4.8 or run Windows Update."
}

Say "Stopping the old helper"
Get-Process StatusFixerHelper -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

$bin = Join-Path $env:LOCALAPPDATA "Vencord\bin"
New-Item -ItemType Directory -Force $bin | Out-Null
$exe = Join-Path $bin "StatusFixerHelper.exe"

Say "Compiling the web helper"
& $csc /nologo /target:exe /optimize+ "/out:$exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll $source | Out-Host
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $exe)) {
    Fail "Could not compile StatusFixerHelper.exe."
}
Ok "Web helper compiled: $exe"

try {
    $roamingBin = Join-Path $env:APPDATA "Vencord\bin"
    New-Item -ItemType Directory -Force $roamingBin | Out-Null
    Copy-Item $exe (Join-Path $roamingBin "StatusFixerHelper.exe") -Force
} catch { }

$startup = [Environment]::GetFolderPath([Environment+SpecialFolder]::Startup)
if ($startup) {
    $vbs = Join-Path $startup "StatusFixerHelper.vbs"
    $content = @"
Set sh = CreateObject("WScript.Shell")
sh.Run "$exe", 0, False
"@
    try {
        [System.IO.File]::WriteAllText($vbs, $content, (New-Object System.Text.UnicodeEncoding($false, $true)))
        Ok "Autostart installed: $vbs"
    } catch {
        Write-Host "  [!] Could not install autostart: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

Start-Process -FilePath $exe -WindowStyle Hidden
Start-Sleep -Seconds 1
Ok "Web helper started"

Write-Host ""
Write-Host "  Discord Web can now read the focused window." -ForegroundColor Green
Write-Host "  Stop it with browser\Stop-Helper.bat." -ForegroundColor White
Write-Host ""
if (-not $NoPause) { Read-Host "Press Enter to close" }
