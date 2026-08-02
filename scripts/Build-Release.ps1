param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist')
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $resolvedOutput | Out-Null

dotnet build (Join-Path $projectRoot 'PersonalCombatLog.slnx') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

dotnet run --project (Join-Path $projectRoot 'tests\PersonalCombatLog.Core.SelfTest\PersonalCombatLog.Core.SelfTest.csproj') -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Core self-tests failed.' }

$sourceZip = Join-Path $projectRoot 'src\PersonalCombatLog.Plugin\bin\Release\PersonalCombatLog.Plugin\latest.zip'
if (-not (Test-Path -LiteralPath $sourceZip -PathType Leaf)) { throw "Packager output not found: $sourceZip" }

$releaseName = 'PersonalCombatLog-0.1.0.0.zip'
$releaseZip = Join-Path $resolvedOutput $releaseName
Copy-Item -LiteralPath $sourceZip -Destination $releaseZip -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $resolvedOutput 'PersonalCombatLog-0.1.0.0-README.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\LIVE_TEST_MATRIX.md') -Destination (Join-Path $resolvedOutput 'PersonalCombatLog-0.1.0.0-LIVE-TEST.md') -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $resolvedOutput 'PersonalCombatLog-0.1.0.0-LICENSE.txt') -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
$releaseArchive = [System.IO.Compression.ZipFile]::Open($releaseZip, [System.IO.Compression.ZipArchiveMode]::Update)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $releaseArchive,
        (Join-Path $projectRoot 'LICENSE'),
        'LICENSE',
        [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $releaseArchive,
        (Join-Path $projectRoot 'README.md'),
        'README.md',
        [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $releaseArchive,
        (Join-Path $projectRoot 'docs\LIVE_TEST_MATRIX.md'),
        'LIVE_TEST_MATRIX.md',
        [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
finally {
    $releaseArchive.Dispose()
}

$hash = (Get-FileHash -LiteralPath $releaseZip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $resolvedOutput "$releaseName.sha256") -Value "$hash  $releaseName" -Encoding ascii

& (Join-Path $PSScriptRoot 'Verify-Release.ps1') -ArchivePath $releaseZip
if ($LASTEXITCODE -ne 0) { throw 'Release verification failed.' }

Write-Host "Release: $releaseZip"
Write-Host "SHA-256: $hash"
