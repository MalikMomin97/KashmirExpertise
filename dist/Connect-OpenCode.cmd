<# :
@echo off
rem Connects OpenCode to KashmirExpertise. Keep this file next to KashmirExpertise.Mcp.exe and double-click it.
setlocal
set "KE_SELF=%~f0"
set "KE_DIR=%~dp0"
set "KE_NAME=%~1"
set "KE_CONFIG=%~2"
powershell -NoProfile -ExecutionPolicy Bypass -Command "iex ([IO.File]::ReadAllText($env:KE_SELF))"
set "RC=%errorlevel%"
if "%~1"=="" pause
exit /b %RC%
#>
# ---- PowerShell part: adds KashmirExpertise to OpenCode's settings, keeping everything else ----
$ErrorActionPreference = 'Stop'
$name = if ($env:KE_NAME) { $env:KE_NAME } else { 'kashmir' }
$exe = Join-Path $env:KE_DIR 'KashmirExpertise.Mcp.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host 'KashmirExpertise.Mcp.exe was not found next to this file.'
    Write-Host 'Keep all the KashmirExpertise files together in one folder, then run this again.'
    exit 1
}
$exe = (Resolve-Path -LiteralPath $exe).Path
$cfg = if ($env:KE_CONFIG) { $env:KE_CONFIG } else { Join-Path $env:USERPROFILE '.config\opencode\opencode.json' }
New-Item -ItemType Directory -Force -Path (Split-Path $cfg) | Out-Null

$snippet = '"mcp": { "' + $name + '": { "type": "local", "command": ["' + $exe.Replace('\', '\\') + '"], "enabled": true } }'
$jsonc = [IO.Path]::ChangeExtension($cfg, '.jsonc')
if (-not (Test-Path -LiteralPath $cfg) -and (Test-Path -LiteralPath $jsonc)) {
    Write-Host "Your OpenCode settings are in $jsonc, which this file cannot change safely."
    Write-Host 'Open it in Notepad and add this inside the outer { }:'
    Write-Host $snippet
    exit 1
}

if (Test-Path -LiteralPath $cfg) {
    $text = [IO.File]::ReadAllText($cfg)
    try { $conf = if ($text.Trim()) { $text | ConvertFrom-Json } else { New-Object psobject } }
    catch {
        Write-Host "Could not read $cfg (it may contain comments). Nothing was changed."
        Write-Host 'Open it in Notepad and add this inside the outer { }:'
        Write-Host $snippet
        exit 1
    }
    $backup = "$cfg.backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
    Copy-Item -LiteralPath $cfg -Destination $backup
    Write-Host "Your previous OpenCode settings were saved as $backup"
} else {
    $conf = New-Object psobject
    $conf | Add-Member -NotePropertyName '$schema' -NotePropertyValue 'https://opencode.ai/config.json'
}

if (-not $conf.PSObject.Properties['mcp']) { $conf | Add-Member -NotePropertyName 'mcp' -NotePropertyValue (New-Object psobject) }
$entry = [pscustomobject]@{ type = 'local'; command = @($exe); enabled = $true }
$conf.mcp | Add-Member -NotePropertyName $name -NotePropertyValue $entry -Force
[IO.File]::WriteAllText($cfg, ($conf | ConvertTo-Json -Depth 50), (New-Object Text.UTF8Encoding $false))
Write-Host "OpenCode is now set to use KashmirExpertise ($exe)."
Write-Host "Settings file: $cfg"
Write-Host ''

if (Get-Command opencode -ErrorAction SilentlyContinue) {
    if ($env:KE_CONFIG) { $env:OPENCODE_CONFIG = $cfg }
    & opencode mcp list
    Write-Host ''
    Write-Host 'Look for: kashmir connected. Then type  opencode  and try:  add 200 in sales today, paid cash'
    Write-Host 'If OpenCode cannot answer at all, choose a working model with /models inside OpenCode.'
} else {
    Write-Host 'OpenCode is not installed yet. Install it (Command Prompt):  npm install -g opencode-ai'
    Write-Host 'then run:  opencode auth login   and run this file again to check the connection.'
}
exit 0
