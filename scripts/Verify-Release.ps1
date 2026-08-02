param(
    [Parameter(Mandatory = $true)]
    [string]$ArchivePath
)

$ErrorActionPreference = 'Stop'
$resolvedArchive = (Resolve-Path -LiteralPath $ArchivePath).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem

$archive = [System.IO.Compression.ZipFile]::OpenRead($resolvedArchive)
try {
    $entryNames = @($archive.Entries | ForEach-Object { $_.FullName })
    $required = @(
        'PersonalCombatLog.Plugin.dll',
        'PersonalCombatLog.Core.dll',
        'PersonalCombatLog.Plugin.json',
        'LICENSE',
        'README.md',
        'LIVE_TEST_MATRIX.md'
    )

    foreach ($name in $required) {
        if ($entryNames -notcontains $name) { throw "Required release entry missing: $name" }
    }

    $allowed = @(
        'PersonalCombatLog.Plugin.dll',
        'PersonalCombatLog.Plugin.deps.json',
        'PersonalCombatLog.Plugin.json',
        'PersonalCombatLog.Core.dll',
        'PersonalCombatLog.Core.pdb',
        'LICENSE',
        'README.md',
        'LIVE_TEST_MATRIX.md'
    )
    $unsafePaths = @($entryNames | Where-Object {
        $_ -match '(^|/)\.\.(/|$)' -or $_ -match '^[/\\]' -or $_ -match '\\'
    })
    if ($unsafePaths.Count -gt 0) { throw "Unsafe archive path: $($unsafePaths -join ', ')" }

    $unexpected = @($entryNames | Where-Object { $allowed -notcontains $_ })
    if ($unexpected.Count -gt 0) { throw "Unexpected release entry: $($unexpected -join ', ')" }

    $forbidden = @($entryNames | Where-Object {
        $_ -match '(^|/)Dalamud\.dll$' -or
        $_ -match '(^|/)FFXIVClientStructs\.dll$' -or
        $_ -match '(^|/)Lumina(\.Excel)?\.dll$'
    })
    if ($forbidden.Count -gt 0) { throw "Framework assemblies must not be bundled: $($forbidden -join ', ')" }

    $manifestEntry = $archive.Entries | Where-Object { $_.FullName -eq 'PersonalCombatLog.Plugin.json' } | Select-Object -First 1
    $reader = [System.IO.StreamReader]::new($manifestEntry.Open())
    try { $manifest = ($reader.ReadToEnd() | ConvertFrom-Json) }
    finally { $reader.Dispose() }

    if ($manifest.InternalName -ne 'PersonalCombatLog.Plugin') { throw 'Unexpected InternalName in manifest.' }
    if ($manifest.AssemblyVersion -ne '0.1.0.0') { throw 'Unexpected AssemblyVersion in manifest.' }
    if ([int]$manifest.DalamudApiLevel -ne 15) { throw 'Unexpected DalamudApiLevel in manifest.' }

    $pluginAssemblyEntry = $archive.Entries | Where-Object { $_.FullName -eq 'PersonalCombatLog.Plugin.dll' } | Select-Object -First 1
    $pluginAssemblyStream = $pluginAssemblyEntry.Open()
    $seekableAssemblyStream = [System.IO.MemoryStream]::new()
    try {
        $pluginAssemblyStream.CopyTo($seekableAssemblyStream)
        $seekableAssemblyStream.Position = 0
        $peReader = [System.Reflection.PortableExecutable.PEReader]::new($seekableAssemblyStream)
        try {
            if (-not $peReader.HasMetadata) { throw 'Plugin DLL has no managed metadata.' }
            $metadataReader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($peReader)
            $actualAssemblyVersion = $metadataReader.GetAssemblyDefinition().Version.ToString()
            if ($actualAssemblyVersion -ne $manifest.AssemblyVersion) {
                throw "Plugin DLL version $actualAssemblyVersion does not match manifest version $($manifest.AssemblyVersion)."
            }
        }
        finally {
            $peReader.Dispose()
        }
    }
    finally {
        $seekableAssemblyStream.Dispose()
        $pluginAssemblyStream.Dispose()
    }

    Write-Host "Verified $resolvedArchive"
    Write-Host "Entries: $($entryNames -join ', ')"
}
finally {
    $archive.Dispose()
}
