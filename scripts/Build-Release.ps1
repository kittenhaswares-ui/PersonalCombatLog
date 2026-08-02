param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist')
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
$version = '0.1.1.0'
New-Item -ItemType Directory -Force -Path $resolvedOutput | Out-Null

& (Join-Path $PSScriptRoot 'Verify-PvPCapture.ps1')

dotnet build (Join-Path $projectRoot 'PersonalCombatLog.slnx') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

dotnet run --project (Join-Path $projectRoot 'tests\PersonalCombatLog.Core.SelfTest\PersonalCombatLog.Core.SelfTest.csproj') -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Core self-tests failed.' }

$sourceZip = Join-Path $projectRoot 'src\PersonalCombatLog.Plugin\bin\Release\PersonalCombatLog.Plugin\latest.zip'
if (-not (Test-Path -LiteralPath $sourceZip -PathType Leaf)) { throw "Packager output not found: $sourceZip" }

$releaseName = "PersonalCombatLog-$version.zip"
$releaseZip = Join-Path $resolvedOutput $releaseName
Copy-Item -LiteralPath $sourceZip -Destination $releaseZip -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $resolvedOutput "PersonalCombatLog-$version-README.md") -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\LIVE_TEST_MATRIX.md') -Destination (Join-Path $resolvedOutput "PersonalCombatLog-$version-LIVE-TEST.md") -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $resolvedOutput "PersonalCombatLog-$version-LICENSE.txt") -Force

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

$repositoryDist = Join-Path $projectRoot 'dist'
New-Item -ItemType Directory -Force -Path $repositoryDist | Out-Null
$repositoryReleaseZip = Join-Path $repositoryDist $releaseName
if ([System.IO.Path]::GetFullPath($releaseZip) -ne [System.IO.Path]::GetFullPath($repositoryReleaseZip)) {
    Copy-Item -LiteralPath $releaseZip -Destination $repositoryReleaseZip -Force
}
Copy-Item -LiteralPath $releaseZip -Destination (Join-Path $repositoryDist 'latest.zip') -Force
Set-Content -LiteralPath (Join-Path $repositoryDist 'latest.zip.sha256') -Value $hash -Encoding ascii

& (Join-Path $PSScriptRoot 'Verify-Release.ps1') -ArchivePath $releaseZip
if ($LASTEXITCODE -ne 0) { throw 'Release verification failed.' }
& (Join-Path $PSScriptRoot 'Verify-Repository.ps1') -ArchivePath $repositoryReleaseZip

Write-Host "Release: $releaseZip"
Write-Host "SHA-256: $hash"
