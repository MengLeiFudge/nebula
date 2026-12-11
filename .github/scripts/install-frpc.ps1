param(
    [Parameter(Mandatory = $true)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '0.65.0'
$archiveName = "frp_${version}_windows_amd64"
$expectedHash = '5885bff09604e719e429698f800f89379f3910f07490ca1f7d8a7f7a40970eda'
$work = Join-Path (Split-Path -Parent $Destination) ("frpc-" + [guid]::NewGuid().ToString('N'))
$archive = Join-Path $work "$archiveName.zip"

New-Item -ItemType Directory -Path $work -Force | Out-Null
try {
    $url = "https://github.com/fatedier/frp/releases/download/v$version/$archiveName.zip"
    Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing -TimeoutSec 45
    if ((Get-FileHash -Path $archive -Algorithm SHA256).Hash -ne $expectedHash) {
        throw "SHA256 mismatch for $archiveName.zip"
    }

    Expand-Archive -LiteralPath $archive -DestinationPath $work
    $source = Join-Path $work $archiveName
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    Copy-Item (Join-Path $source 'frpc.exe') -Destination $Destination -Force
    Copy-Item (Join-Path $source 'LICENSE') -Destination (Join-Path $Destination 'LICENSE-frp.txt') -Force
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
