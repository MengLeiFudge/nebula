param(
    [string]$DspCoreBridgePath = ''
)

$ErrorActionPreference = 'Stop'

$releaseFolder = Join-Path 'dist' 'release'
$nebulaFolder = Join-Path $releaseFolder 'nebula-NebulaMultiplayerMod'

# NebulaAPI ships alongside the main plugin. NebulaModel embeds the language catalogs.
# Install DSPModCompat or a legacy compatibility pack separately if another mod needs it.
foreach ($file in 'NebulaAPI.dll', 'NebulaPatcher.dll', 'NebulaModel.dll', 'NebulaNetwork.dll', 'NebulaWorld.dll', 'nebulabundle') {
    if (-not (Test-Path -LiteralPath (Join-Path $nebulaFolder $file) -PathType Leaf)) {
        throw "Missing $file in $nebulaFolder. Build Nebula.sln with .remoteBuild first."
    }
}

$pluginInfo = Get-Content -Raw 'NebulaPatcher\PluginInfo.cs'
$pluginName = [regex]::Match($pluginInfo, 'PLUGIN_NAME = "(.*)";').Groups[1].Value
$pluginVersion = (Get-Content -Raw 'version.json' | ConvertFrom-Json).version
if (-not $pluginName -or -not $pluginVersion) {
    throw 'Unable to read plugin metadata'
}

$changelog = Get-Content -Raw 'CHANGELOG.md' -Encoding utf8
$versionMatches = [regex]::Matches($changelog, '(?m)^\s*(\d+\.\d+(?:\.\d+)?(?:\.\d+)?):')
if ($versionMatches.Count -lt 2 -or $versionMatches[0].Groups[1].Value -ne $pluginVersion) {
    throw "CHANGELOG.md latest version does not match version.json ($pluginVersion)"
}
$bodyStart = $versionMatches[0].Index + $versionMatches[0].Length
$bodyLength = $versionMatches[1].Index - $bodyStart
$releaseBody = $changelog.Substring($bodyStart, $bodyLength).Trim()
Set-Content -LiteralPath (Join-Path $releaseFolder 'BODY.md') `
    -Value "# Alpha Version $pluginVersion`n`n### Changes`n$releaseBody" -Encoding utf8

$manifest = [ordered]@{
    name = $pluginName
    description = 'Multiplayer for Dyson Sphere Program with bundled NebulaAPI, seven built-in translations, and automatic DSPCore soft-multiplayer bridge.'
    version_number = $pluginVersion
    dependencies = @('xiaoye97-BepInEx-5.4.17')
    website_url = 'https://github.com/NebulaModTeam/nebula'
}
$manifestPath = Join-Path $nebulaFolder 'manifest.json'
[IO.File]::WriteAllText((Join-Path $PWD $manifestPath), ($manifest | ConvertTo-Json -Depth 10))

Copy-Item -LiteralPath 'thunderstore_icon.png' -Destination (Join-Path $nebulaFolder 'icon.png') -Force
Copy-Item -LiteralPath 'README.md' -Destination (Join-Path $nebulaFolder 'README.md') -Force
Copy-Item -LiteralPath 'CHANGELOG.md' -Destination (Join-Path $nebulaFolder 'CHANGELOG.md') -Force
Copy-Item -LiteralPath 'LICENSE' -Destination (Join-Path $nebulaFolder 'nebula.LICENSE') -Force
Copy-Item -Path 'Licenses\*' -Destination $nebulaFolder -Recurse -Force

if ([string]::IsNullOrWhiteSpace($DspCoreBridgePath)) {
    $candidate = Join-Path (Split-Path -Parent $PWD) 'DSPCore\DSPCore.NebulaAdapter\bin\Release\DSPCore.NebulaAdapter.dll'
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
        $DspCoreBridgePath = $candidate
    }
}
if (-not [string]::IsNullOrWhiteSpace($DspCoreBridgePath) -and (Test-Path -LiteralPath $DspCoreBridgePath -PathType Leaf)) {
    $bridgesDir = Join-Path $nebulaFolder 'bridges'
    New-Item -ItemType Directory -Force -Path $bridgesDir | Out-Null
    Copy-Item -LiteralPath $DspCoreBridgePath -Destination (Join-Path $bridgesDir 'DSPCore.NebulaAdapter.bridge') -Force
    Write-Host "Bundled embedded DSPCore bridge from $DspCoreBridgePath"
}

$nebulaArchive = Join-Path $releaseFolder 'nebula-thunderstore.zip'
Compress-Archive -Path (Join-Path $nebulaFolder '*') -DestinationPath $nebulaArchive -Force
