<#
.SYNOPSIS
  Builds KashmirExpertise and packages it for automatic updates (Velopack).

.EXAMPLE
  .\release.ps1 -Version 1.6.1                       # build only, into .\releases (nothing is uploaded)
  .\release.ps1 -Version 1.6.1 -Publish -Notes notes.md
  .\release.ps1 -Version 1.6.1 -Out C:\feed -PackId KashmirExpertise.UpdateTest -Title 'KE Update Test' -SkipTests
      # local test feed: install its Setup.exe with KE_UPDATE_FEED=C:\feed and BIZACCOUNTS_HOME=<scratch folder> set

.NOTES
  -Publish uploads to GitHub Releases of $Repo as the GitHub account $Account (gh must be logged in to it).
  Installed apps find the new version the next time they open.
  The pack id must stay "KashmirExpertise.App": Velopack installs to %LOCALAPPDATA%\<pack id>, and the books live in
  %LOCALAPPDATA%\KashmirExpertise, so the two folders must differ (uninstalling removes the install folder).
#>
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [switch] $Publish,
    [string] $Notes,
    [string] $Out = (Join-Path $PSScriptRoot 'releases'),
    [string] $PackId = 'KashmirExpertise.App',
    [string] $Title = 'KashmirExpertise',
    [switch] $SkipTests
)
$ErrorActionPreference = 'Stop'
$Repo = 'https://github.com/MalikMomin97/KashmirExpertise'
$Account = 'MalikMomin97'
$root = $PSScriptRoot
if ($PackId -eq 'KashmirExpertise') { throw 'Pack id KashmirExpertise would install into the books folder. Use KashmirExpertise.App.' }

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Check($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)." } }

Push-Location $root
try {
    if (-not $SkipTests) { Step 'Tests'; dotnet test --nologo -v q; Check 'dotnet test' }

    $stage = Join-Path ([IO.Path]::GetTempPath()) "ke-stage-$Version"
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', '-o', $stage, "-p:Version=$Version",
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=none', '-p:DebugSymbols=false', '-p:SatelliteResourceLanguages=en', '--nologo', '-v', 'q')

    Step "Publish app and OpenCode connector $Version"
    dotnet publish src/BizAccounts.App @common; Check 'publish app'
    dotnet publish src/BizAccounts.Mcp @common; Check 'publish MCP server'
    Move-Item (Join-Path $stage 'BizAccounts.App.exe') (Join-Path $stage 'KashmirExpertise.exe') -Force
    Copy-Item 'dist/Connect-OpenCode.cmd', 'dist/OpenCode Setup Guide.txt', 'docs/KashmirExpertise-User-Manual.pdf' $stage
    Get-ChildItem $stage -Filter *.pdb | Remove-Item

    dotnet tool restore | Out-Null
    New-Item -ItemType Directory -Force $Out | Out-Null
    $token = $null
    if ($Publish) {
        $token = (gh auth token --user $Account).Trim(); Check "gh auth token for $Account"
        Step 'Download the previous release (for small delta updates)'
        dotnet vpk download github --repoUrl $Repo --token $token -o $Out
        if ($LASTEXITCODE -ne 0) { Write-Host 'No previous release found; this one will be full-size only.' }
    }

    Step 'Package (Velopack)'
    $pack = @('pack', '-u', $PackId, '-v', $Version, '-p', $stage, '-e', 'KashmirExpertise.exe', '-o', $Out, '-r', 'win-x64',
        '--packTitle', $Title, '--packAuthors', 'Faizan', '-i', 'src/BizAccounts.App/Assets/app.ico')
    if ($Notes) { $pack += @('--releaseNotes', $Notes) }
    dotnet vpk @pack; Check 'vpk pack'

    # A friendlier installer name next to Velopack's own file names.
    $setup = Join-Path $Out "$PackId-win-Setup.exe"
    $friendly = Join-Path $Out 'KashmirExpertise-Setup.exe'
    Copy-Item $setup $friendly -Force

    if ($Publish) {
        Step "Upload to $Repo/releases as v$Version"
        dotnet vpk upload github --repoUrl $Repo --token $token -o $Out --publish --releaseName "KashmirExpertise $Version" --tag "v$Version"
        Check 'vpk upload'
        $env:GH_TOKEN = $token
        gh release upload "v$Version" $friendly --repo $Repo --clobber; Check 'upload KashmirExpertise-Setup.exe'
        if ($Notes) { gh release edit "v$Version" --repo $Repo --notes-file $Notes; Check 'release notes' }
        Remove-Item Env:GH_TOKEN
        Write-Host "`nPublished: $Repo/releases/tag/v$Version" -ForegroundColor Green
    } else {
        Write-Host "`nBuilt into $Out (not uploaded). Installer: $friendly" -ForegroundColor Green
    }
}
finally { Pop-Location }
