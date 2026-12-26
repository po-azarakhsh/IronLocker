[CmdletBinding()]
param(
    [string]$Version = "latest",
    [switch]$SkipHashCheck
)
$ErrorActionPreference = "Stop"
$repo = "po-azarakhsh/IronLocker"
$folder = Join-Path $env:TEMP "IronLockSetup"
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$installer = Join-Path $folder "IronLock-Setup-x64.exe"
$sumsFile = Join-Path $folder "SHA256SUMS.txt"

if (Get-Command gh -ErrorAction SilentlyContinue) {
    $tag = if ($Version -eq "latest") { @() } else { @($Version) }
    gh release download @tag --repo $repo --pattern "IronLock-Setup-x64.exe" --pattern "SHA256SUMS.txt" --dir $folder --clobber
} else {
    $endpoint = if ($Version -eq "latest") {
        "https://api.github.com/repos/$repo/releases/latest"
    } else {
        "https://api.github.com/repos/$repo/releases/tags/$Version"
    }
    $headers = @{ "User-Agent" = "IronLock-Installer"; "Accept" = "application/vnd.github+json" }
    $release = Invoke-RestMethod -Uri $endpoint -Headers $headers
    $installerAsset = $release.assets | Where-Object { $_.name -eq "IronLock-Setup-x64.exe" } | Select-Object -First 1
    $sumsAsset = $release.assets | Where-Object { $_.name -eq "SHA256SUMS.txt" } | Select-Object -First 1
    if (-not $installerAsset) { throw "The release does not include IronLock-Setup-x64.exe." }
    Write-Host "Downloading IronLock $($release.tag_name)..."
    Invoke-WebRequest -Uri $installerAsset.browser_download_url -OutFile $installer -Headers $headers
    if ($sumsAsset) {
        Invoke-WebRequest -Uri $sumsAsset.browser_download_url -OutFile $sumsFile -Headers $headers
    }
}

if (-not (Test-Path -LiteralPath $installer)) { throw "The release does not include IronLock-Setup-x64.exe." }
if (-not $SkipHashCheck) {
    if (-not (Test-Path -LiteralPath $sumsFile)) { throw "The release does not include SHA256SUMS.txt." }
    $expected = (Get-Content -LiteralPath $sumsFile |
        Where-Object { $_ -match "IronLock-Setup-x64.exe" } | Select-Object -First 1).Split(" ")[0].Trim()
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $installer).Hash
    if (-not $expected -or $actual -ne $expected) {
        throw "SHA-256 mismatch. Expected $expected but got $actual."
    }
    Write-Host "SHA-256 matches $actual"
}
Write-Host "Starting the installer. Choose Full protection or This account only."
Start-Process -FilePath $installer -ArgumentList '/TASKS="tray,desktopicon"' -Wait
