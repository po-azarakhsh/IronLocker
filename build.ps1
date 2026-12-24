[CmdletBinding()]
param([switch]$SkipInstaller, [switch]$SkipSmoke, [switch]$DesktopOnly, [string]$Compiler)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
function Invoke-DotNetBuildStep {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed with exit code $LASTEXITCODE" }
}
try {
    Invoke-DotNetBuildStep restore IronLock.sln
    Invoke-DotNetBuildStep build IronLock.sln -c Release --no-restore
    Invoke-DotNetBuildStep test IronLock.sln -c Release --no-build
    $publish = Join-Path $PSScriptRoot 'artifacts\publish'
    $projects = 'IronLock.Service','IronLock.App'
    if ($DesktopOnly) {
        $service = Join-Path $publish 'IronLock.Service.exe'
        $installed = Join-Path $env:ProgramFiles 'IronLock\IronLock.Service.exe'
        if ((Get-FileHash -LiteralPath $service).Hash -ne (Get-FileHash -LiteralPath $installed).Hash) {
            throw 'Desktop-only builds require the matching published and installed service binaries.'
        }
        $projects = @('IronLock.App')
    }
    foreach ($project in $projects) {
        Invoke-DotNetBuildStep publish "src\$project\$project.csproj" -c Release -r win-x64 --self-contained true -o $publish -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=true -p:DebugType=None
        if (!(Test-Path -LiteralPath "$publish\$project.exe")) { throw "Missing $project.exe" }
    }
    if (!$SkipSmoke) {
        $check = Start-Process -FilePath "$publish\IronLock.App.exe" -ArgumentList '--self-test' -WindowStyle Hidden -PassThru -WorkingDirectory $PSScriptRoot
        if (!$check.WaitForExit(60000)) { $check.Kill(); throw 'Simulation timed out.' }
        if ($check.ExitCode -ne 0) { throw 'Simulation failed. Check self-test-failure.log.' }
        Write-Host 'Published desktop and service passed the simulation.'
    }
    if (!$SkipInstaller) {
        if (!$Compiler) {
            $Compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source)
            foreach ($folder in @("${env:ProgramFiles(x86)}",$env:ProgramFiles,"$env:LOCALAPPDATA\Programs")) {
                foreach ($version in 6,7) {
                    $candidate = Join-Path $folder "Inno Setup $version\ISCC.exe"
                    if (!$Compiler -and (Test-Path -LiteralPath $candidate)) { $Compiler = $candidate }
                }
            }
        }
        if (!$Compiler) { throw 'Inno Setup 6.3+ or 7 is required. Use -SkipInstaller to publish only.' }
        & $Compiler /Q 'installer\IronLock.iss'
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
        $checksums = foreach ($name in 'IronLock-Setup-x64.exe','publish/IronLock.Service.exe','publish/IronLock.App.exe') {
            $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path 'artifacts' $name)).Hash
            "$hash  $name"
        }
        Set-Content -LiteralPath 'artifacts\SHA256SUMS.txt' -Value $checksums -Encoding Ascii
        Get-FileHash -Algorithm SHA256 -LiteralPath 'artifacts\IronLock-Setup-x64.exe' | Format-List
    }
} finally {
    Pop-Location
}
