#requires -version 5.1
<#
    StatusFixer - shows the currently focused Windows app as your Discord status.

    Installs Vencord, adds the Vencord plugin, builds it and patches the Discord
    desktop app. The desktop plugin does not need a separate helper executable.
#>

param(
    [string]$InstallDir = "$env:LOCALAPPDATA\Vencord",
    [switch]$SkipDiscordPatch,
    [switch]$InstallWebHelper,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

function Say($msg) { Write-Host ""; Write-Host "==> $msg" -ForegroundColor Cyan }
function Ok($msg) { Write-Host "  [ok] $msg" -ForegroundColor Green }
function Warn($msg) { Write-Host "  [!] $msg" -ForegroundColor Yellow }
function Fail($msg) {
    Write-Host ""
    Write-Host "  [error] $msg" -ForegroundColor Red
    Write-Host ""
    if (-not $NoPause) { Read-Host "Press Enter to close" }
    exit 1
}

function Run($exe, [string[]]$arguments) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $exe @arguments | Out-Host
        return $LASTEXITCODE
    } catch {
        Write-Host "  $($_.Exception.Message)" -ForegroundColor Red
        return 1
    } finally { $ErrorActionPreference = $prev }
}

function Refresh-Path {
    $machine = [Environment]::GetEnvironmentVariable("Path", "Machine")
    $user = [Environment]::GetEnvironmentVariable("Path", "User")
    $env:Path = "$machine;$user"
}

function Resolve-Pnpm {
    Refresh-Path

    if (Get-Command corepack -ErrorAction SilentlyContinue) {
        return @{ Exe = "corepack"; Args = @("pnpm") }
    }

    $corepackCmd = Join-Path $env:ProgramFiles "nodejs\corepack.cmd"
    if (Test-Path $corepackCmd) {
        return @{ Exe = $corepackCmd; Args = @() }
    }

    if (Get-Command pnpm -ErrorAction SilentlyContinue) {
        return @{ Exe = "pnpm"; Args = @() }
    }

    if (Get-Command npx -ErrorAction SilentlyContinue) {
        return @{ Exe = "npx"; Args = @("--yes", "pnpm@12.15.0") }
    }

    Fail "pnpm was not found. Install Node.js LTS from https://nodejs.org/ and run the installer again."
}

function Download-File([string]$url, [string]$destination) {
    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($curl) {
        & $curl.Source -L --fail --retry 3 --connect-timeout 30 --max-time 1800 -o $destination $url
        if ($LASTEXITCODE -eq 0 -and (Test-Path $destination)) { return $true }
        Remove-Item $destination -Force -ErrorAction SilentlyContinue
    }

    try {
        Invoke-WebRequest -Uri $url -OutFile $destination -UseBasicParsing
        return (Test-Path $destination)
    } catch {
        return $false
    }
}

function Test-NodeOk {
    $cmd = Get-Command node -ErrorAction SilentlyContinue
    if (-not $cmd) { return $false }
    try {
        $ver = (& node -v) -replace "^v", ""
        return ([int]($ver.Split(".")[0]) -ge 22)
    } catch { return $false }
}

function Ensure-Tool($wingetId, $displayName, $command, $manualUrl) {
    Refresh-Path
    if (Get-Command $command -ErrorAction SilentlyContinue) {
        Ok "$displayName is already installed"
        return
    }

    if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
        Fail "$displayName was not found. Install it manually: $manualUrl - then run the installer again."
    }

    Say "Installing $displayName (a UAC prompt may appear - click Yes)"
    Run "winget" @("install", "--id", $wingetId, "-e", "--accept-source-agreements", "--accept-package-agreements") | Out-Null
    Refresh-Path

    if (-not (Get-Command $command -ErrorAction SilentlyContinue)) {
        Fail "$displayName still did not appear. Install it manually: $manualUrl - then run the installer again."
    }
    Ok "$displayName installed"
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

function Stop-StatusFixerHelper {
    $process = Get-Process StatusFixerHelper -ErrorAction SilentlyContinue
    if ($process) {
        $process | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 300
    }
}

function Install-Helper {
    $source = Join-Path $PSScriptRoot "native\StatusFixerHelper.cs"
    if (-not (Test-Path $source)) {
        Fail "native\StatusFixerHelper.cs was not found next to install.ps1. Extract the whole archive."
    }

    $csc = Find-CSharpCompiler
    if (-not $csc) {
        Fail "The .NET Framework C# compiler (csc.exe) was not found. Install .NET Framework 4.8 or run Windows Update, then try again."
    }

    Stop-StatusFixerHelper

    $bin = Join-Path $InstallDir "bin"
    New-Item -ItemType Directory -Force $bin | Out-Null
    $exe = Join-Path $bin "StatusFixerHelper.exe"

    Say "Compiling the web helper"
    $code = Run $csc @(
        "/nologo",
        "/target:exe",
        "/optimize+",
        "/out:$exe",
        "/r:System.dll",
        "/r:System.Core.dll",
        "/r:System.Drawing.dll",
        "/r:System.Web.Extensions.dll",
        $source
    )
    if ($code -ne 0 -or -not (Test-Path $exe)) {
        Fail "Could not compile StatusFixerHelper.exe."
    }
    Ok "Web helper compiled"

    # Keep a copy in the roaming Vencord folder too, because Discord may use
    # %APPDATA%\Vencord as its data directory on some setups.
    try {
        $roamingBin = Join-Path $env:APPDATA "Vencord\bin"
        New-Item -ItemType Directory -Force $roamingBin | Out-Null
        Copy-Item $exe (Join-Path $roamingBin "StatusFixerHelper.exe") -Force
    } catch { }
}

function Install-HelperStartup {
    $exe = Join-Path $InstallDir "bin\StatusFixerHelper.exe"
    if (-not (Test-Path $exe)) { return }

    $startup = [Environment]::GetFolderPath([Environment+SpecialFolder]::Startup)
    if (-not $startup) { return }

    $vbs = Join-Path $startup "StatusFixerHelper.vbs"
    $content = @"
Set sh = CreateObject("WScript.Shell")
sh.Run "$exe", 0, False
"@

    try {
        [System.IO.File]::WriteAllText($vbs, $content, (New-Object System.Text.UnicodeEncoding($false, $true)))
        Start-Process -FilePath "wscript.exe" -ArgumentList "`"$vbs`"" -WindowStyle Hidden
        Ok "Web helper autostart installed (Discord Web only)"
    } catch {
        Warn "Could not install the web helper autostart: $($_.Exception.Message)"
    }
}

function Install-Plugin {
    $pluginSource = Join-Path $PSScriptRoot "plugins"
    foreach ($file in @("statusFixer.tsx", "statusFixer.native.ts", "statusFixer.types.ts", "statusFixer.icons.ts", "statusFixer.powershell.ts")) {
        if (-not (Test-Path (Join-Path $pluginSource $file))) {
            Fail "plugins\$file was not found next to install.ps1. Extract the whole archive."
        }
    }

    $pluginDir = Join-Path $InstallDir "src\userplugins\statusFixer"
    New-Item -ItemType Directory -Force $pluginDir | Out-Null
    Copy-Item (Join-Path $pluginSource "statusFixer.tsx") (Join-Path $pluginDir "index.tsx") -Force
    Copy-Item (Join-Path $pluginSource "statusFixer.native.ts") (Join-Path $pluginDir "native.ts") -Force
    Copy-Item (Join-Path $pluginSource "statusFixer.types.ts") (Join-Path $pluginDir "types.ts") -Force
    Copy-Item (Join-Path $pluginSource "statusFixer.icons.ts") (Join-Path $pluginDir "icons.ts") -Force
    Copy-Item (Join-Path $pluginSource "statusFixer.powershell.ts") (Join-Path $pluginDir "powershell.ts") -Force
    Ok "StatusFixer plugin installed"
}

Write-Host ""
Write-Host "  ==========================================" -ForegroundColor Magenta
Write-Host "   StatusFixer for Discord - setup" -ForegroundColor Magenta
Write-Host "  ==========================================" -ForegroundColor Magenta

Say "Checking Node.js"
Ensure-Tool "OpenJS.NodeJS.LTS" "Node.js" "node" "https://nodejs.org/ (LTS version)"
if (-not (Test-NodeOk)) { Fail "Node.js 22 or newer is required. Install the LTS build from https://nodejs.org/ and run the installer again." }
Ok "Node.js: $(& node -v)"

Say "Checking Git"
Ensure-Tool "Git.Git" "Git" "git" "https://git-scm.com/download/win"
Ok "Git: $(& git --version)"

Say "Downloading Vencord into $InstallDir"
if (Test-Path (Join-Path $InstallDir "package.json")) {
    Push-Location $InstallDir
    try {
        $code = Run "git" @("pull", "--ff-only")
        if ($code -eq 0) { Ok "Vencord updated" } else { Warn "Update failed, using the existing copy" }
    } finally { Pop-Location }
} else {
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    New-Item -ItemType Directory -Force (Split-Path $InstallDir) | Out-Null
    $code = Run "git" @("clone", "--depth", "1", "https://github.com/Vendicated/Vencord", $InstallDir)
    if ($code -ne 0) { Fail "Could not download Vencord. Check your internet connection and run the installer again." }
    Ok "Vencord downloaded"
}

Install-Plugin

$env:COREPACK_ENABLE_DOWNLOAD_PROMPT = "0"
$pnpm = Resolve-Pnpm
Push-Location $InstallDir
try {
    Say "Installing dependencies (1-2 minutes)"
    $code = Run $pnpm.Exe ($pnpm.Args + @("install", "--frozen-lockfile"))
    if ($code -ne 0) { Fail "pnpm install failed." }

    Say "Building Vencord"
    $code = Run $pnpm.Exe ($pnpm.Args + @("build"))
    if ($code -ne 0) { Fail "The build failed." }
    Ok "Built"
} finally { Pop-Location }

Say "Closing Discord"
Get-Process Discord -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 3

if ($InstallWebHelper) {
    Install-Helper
    Install-HelperStartup
} else {
    Ok "Skipping StatusFixerHelper.exe (desktop detection now runs inside Discord)"
    if (Get-Process StatusFixerHelper -ErrorAction SilentlyContinue) {
        Warn "An old web helper is still running. It is only needed for Discord Web; stop it with browser\Stop-Helper.bat."
    }
}

if ($SkipDiscordPatch) {
    Warn "Skipping the Discord patch (-SkipDiscordPatch)"
} else {
    $installer = Join-Path $env:TEMP "VencordInstallerCli.exe"
    if (-not (Test-Path $installer)) {
        Say "Downloading the Vencord installer"
        Invoke-WebRequest -Uri "https://github.com/Vencord/Installer/releases/latest/download/VencordInstallerCli.exe" -OutFile $installer -UseBasicParsing
    }

    Say "Patching Discord (takes one second)"
    $env:VENCORD_USER_DATA_DIR = $InstallDir
    $env:VENCORD_DEV_INSTALL = "1"
    $code = Run $installer @("-install", "-branch", "auto")
    if ($code -ne 0) { Fail "The Vencord installer failed." }
}

Say "Starting Discord"
$updater = Join-Path $env:LOCALAPPDATA "Discord\Update.exe"
if (Test-Path $updater) {
    Start-Process $updater -ArgumentList "--processStart", "Discord.exe"
} else {
    Warn "Discord was not found in the default location - start it manually."
}

Write-Host ""
Write-Host "  Done!" -ForegroundColor Green
Write-Host ""
Write-Host "  What it does:" -ForegroundColor White
Write-Host "   - shows the app whose window is focused right now" -ForegroundColor White
Write-Host "   - uses the app's real, padded icon (uploaded once to a public host)" -ForegroundColor White
Write-Host "   - an app with its own Rich Presence (for example VS Code) wins while it is focused" -ForegroundColor White
Write-Host "   - background games no longer replace the app you are actually using" -ForegroundColor White
Write-Host ""
Write-Host "  Settings: Discord Settings -> Vencord -> Plugins -> StatusFixer" -ForegroundColor White
if ($InstallWebHelper) {
    Write-Host "  Web helper: $InstallDir\bin\StatusFixerHelper.exe (also used by the Chrome version)" -ForegroundColor White
} else {
    Write-Host "  Native detection: runs inside Discord, no separate helper or local server" -ForegroundColor White
    Write-Host "  Browser helper:   run browser\Install-Helper.bat only if you use Discord Web" -ForegroundColor White
}
Write-Host ""
Write-Host "  Important: keep Activity Status enabled in Discord, otherwise nobody can see the status." -ForegroundColor Yellow
Write-Host "  If the status stops working after a Discord update, run Install.bat again." -ForegroundColor Yellow
Write-Host ""
if (-not $NoPause) { Read-Host "Press Enter to close" }
