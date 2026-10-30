[CmdletBinding()]
param([string]$ArtifactsPath = '')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Push-Location $projectRoot
try {
    if ([string]::IsNullOrWhiteSpace($ArtifactsPath)) {
        $ArtifactsPath = Join-Path $projectRoot '.artifacts'
    }
    $ArtifactsPath = [IO.Path]::GetFullPath($ArtifactsPath)
    & dotnet build KasapPOS.sln --configuration Release --artifacts-path $ArtifactsPath --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }
    & dotnet (Join-Path $ArtifactsPath 'bin/KasapPOS.Acceptance/release/KasapPOS.Acceptance.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Kabul kontrolleri başarısız.' }
} finally {
    Pop-Location
}
