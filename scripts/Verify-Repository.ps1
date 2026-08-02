param(
    [string]$ArchivePath = (Join-Path $PSScriptRoot '..\dist\PersonalCombatLog-0.1.1.0.zip'),

    [string]$RepositoryPath = (Join-Path $PSScriptRoot '..\repo.json')
)

$ErrorActionPreference = 'Stop'
$resolvedRepository = (Resolve-Path -LiteralPath $RepositoryPath).Path
$repository = @(Get-Content -LiteralPath $resolvedRepository -Raw | ConvertFrom-Json)

if ($repository.Count -ne 1) { throw "Expected exactly one repository entry, found $($repository.Count)." }

$entry = $repository[0]
$expectedDownloadUrl = 'https://raw.githubusercontent.com/kittenhaswares-ui/PersonalCombatLog/refs/heads/main/dist/PersonalCombatLog-0.1.1.0.zip'

if ($entry.InternalName -ne 'PersonalCombatLog.Plugin') { throw 'Unexpected InternalName in repo.json.' }
if ($entry.AssemblyVersion -ne '0.1.1.0') { throw 'Unexpected AssemblyVersion in repo.json.' }
if ($entry.TestingAssemblyVersion -ne $entry.AssemblyVersion) { throw 'TestingAssemblyVersion must match this testing-exclusive release.' }
if ([int]$entry.DalamudApiLevel -ne 15) { throw 'Unexpected DalamudApiLevel in repo.json.' }
if ([int]$entry.TestingDalamudApiLevel -ne 15) { throw 'Unexpected TestingDalamudApiLevel in repo.json.' }
if (-not [bool]$entry.IsTestingExclusive) { throw 'The current release must remain testing-exclusive.' }

foreach ($property in 'DownloadLinkInstall', 'DownloadLinkUpdate', 'DownloadLinkTesting') {
    if ($entry.$property -ne $expectedDownloadUrl) { throw "Unexpected $property in repo.json." }
}

$lastUpdate = 0L
if (-not [long]::TryParse([string]$entry.LastUpdate, [ref]$lastUpdate) -or $lastUpdate -le 0) {
    throw 'LastUpdate must be a positive Unix timestamp encoded as a string.'
}

$resolvedArchive = (Resolve-Path -LiteralPath $ArchivePath).Path
$hashPath = Join-Path (Split-Path -Parent $resolvedRepository) 'dist\latest.zip.sha256'
$latestArchivePath = Join-Path (Split-Path -Parent $resolvedRepository) 'dist\latest.zip'
$expectedHash = (Get-Content -LiteralPath $hashPath -Raw).Trim().ToLowerInvariant()
$actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $resolvedArchive).Hash.ToLowerInvariant()
$latestHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $latestArchivePath).Hash.ToLowerInvariant()
if ($actualHash -ne $expectedHash) { throw "Versioned repository ZIP SHA-256 mismatch: expected $expectedHash, got $actualHash." }
if ($latestHash -ne $expectedHash) { throw "dist/latest.zip SHA-256 mismatch: expected $expectedHash, got $latestHash." }

& (Join-Path $PSScriptRoot 'Verify-Release.ps1') -ArchivePath $resolvedArchive
Write-Host "Verified $resolvedRepository"
