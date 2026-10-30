[CmdletBinding()]
param(
    [string]$Version = "1.1.0",
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [string]$OutputRoot = "",
    [string]$InnoSetupPath = "",
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$scriptRoot = $PSScriptRoot
$repositoryRoot = Split-Path -Parent $scriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repositoryRoot "dist"
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)

$parsedVersion = $null
if (-not [version]::TryParse($Version, [ref]$parsedVersion)) {
    throw "Geçersiz sürüm: '$Version'. Örnek: 1.1.0"
}

function Resolve-InnoSetup {
    param([string]$ExplicitPath)

    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        $candidates.Add($ExplicitPath)
    }

    $command = Get-Command "iscc.exe" -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        $candidates.Add($command.Source)
    }

    $programFilesX86 = [Environment]::GetFolderPath("ProgramFilesX86")
    $programFiles = [Environment]::GetFolderPath("ProgramFiles")
    if ($programFilesX86) { $candidates.Add((Join-Path $programFilesX86 "Inno Setup 6\ISCC.exe")) }
    if ($programFiles) { $candidates.Add((Join-Path $programFiles "Inno Setup 6\ISCC.exe")) }
    if ($env:LOCALAPPDATA) { $candidates.Add((Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")) }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    return $null
}

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function New-ArtifactRecord([string]$Path) {
    $file = Get-Item -LiteralPath $Path
    return [ordered]@{
        name = $file.Name
        size = $file.Length
        sha256 = Get-Sha256 $file.FullName
    }
}

try {
    New-Item -ItemType Directory -Force -Path $OutputRoot | Out-Null

    Write-Host "KasapPOS sürüm yayını hazırlanıyor"
    Write-Host "  Sürüm    : $Version"
    Write-Host "  Çalışma  : $Runtime"
    Write-Host "  Çıktı    : $OutputRoot"

    $publishScript = Join-Path $scriptRoot "publish.ps1"
    & $publishScript -Version $Version -Runtime $Runtime -Configuration $Configuration -OutputRoot $OutputRoot

    $publishDirectory = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime"
    $zipPath = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime.zip"
    $zipHashPath = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime.sha256.txt"
    $setupPath = Join-Path $OutputRoot "KasapPOS-Setup-$Version.exe"
    $manifestPath = Join-Path $OutputRoot "KasapPOS-$Version-manifest.json"
    $sumsPath = Join-Path $OutputRoot "SHA256SUMS-$Version.txt"

    if (-not (Test-Path -LiteralPath $zipPath)) { throw "Yayın ZIP dosyası bulunamadı: $zipPath" }

    $setupBuilt = $false
    $setupSignature = $null

    if (-not $SkipInstaller) {
        $iscc = Resolve-InnoSetup $InnoSetupPath
        if ($null -eq $iscc) {
            throw "Inno Setup 6 (ISCC.exe) bulunamadı. Kurun veya -InnoSetupPath ile yolu verin. Yalnız ZIP üretmek için -SkipInstaller kullanın."
        }

        if (Test-Path -LiteralPath $setupPath) {
            Remove-Item -LiteralPath $setupPath -Force
        }

        $installerScript = Join-Path $repositoryRoot "installer\KasapPOS.iss"
        if (-not (Test-Path -LiteralPath $installerScript)) {
            throw "Kurulum tanımı bulunamadı: $installerScript"
        }

        Write-Host "Kurulum paketi derleniyor: $iscc"
        & $iscc "/DMyAppVersion=$Version" "/DSourceDir=$publishDirectory" $installerScript
        if ($LASTEXITCODE -ne 0) {
            throw "Inno Setup derlemesi başarısız oldu. Çıkış kodu: $LASTEXITCODE"
        }

        if (-not (Test-Path -LiteralPath $setupPath)) {
            throw "Kurulum dosyası oluşmadı: $setupPath"
        }

        $setupBuilt = $true
        $setupSignature = Get-AuthenticodeSignature -LiteralPath $setupPath
    }

    $exePath = Join-Path $publishDirectory "KasapPOS.WPF.exe"
    if (-not (Test-Path -LiteralPath $exePath)) { throw "Yayın EXE dosyası bulunamadı: $exePath" }

    $artifacts = New-Object System.Collections.Generic.List[object]
    $artifacts.Add((New-ArtifactRecord $zipPath))
    if ($setupBuilt) { $artifacts.Add((New-ArtifactRecord $setupPath)) }
    if (Test-Path -LiteralPath $zipHashPath) { $artifacts.Add((New-ArtifactRecord $zipHashPath)) }

    $signatureStatus = "NotSigned"
    $signerSubject = $null
    $signatureValid = $false
    if ($null -ne $setupSignature) {
        $signatureStatus = [string]$setupSignature.Status
        $signatureValid = $setupSignature.Status -eq [System.Management.Automation.SignatureStatus]::Valid
        if ($null -ne $setupSignature.SignerCertificate) {
            $signerSubject = $setupSignature.SignerCertificate.Subject
        }
    }

    $manifest = [ordered]@{
        product = "KasapPOS"
        version = $Version
        runtime = $Runtime
        configuration = $Configuration
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
        generatedBy = "scripts/build-release.ps1"
        executableVersion = (Get-Item -LiteralPath $exePath).VersionInfo.FileVersion
        dotnetSdk = (& dotnet --version)
        setupBuilt = $setupBuilt
        authenticode = [ordered]@{
            checked = $setupBuilt
            status = $signatureStatus
            valid = $signatureValid
            signer = $signerSubject
        }
        files = $artifacts
    }

    $manifestJson = $manifest | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText($manifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))

    $sumLines = New-Object System.Collections.Generic.List[string]
    foreach ($artifact in $artifacts) {
        $sumLines.Add(("{0}  {1}" -f $artifact.sha256, $artifact.name))
    }
    $sumLines | Set-Content -LiteralPath $sumsPath -Encoding ASCII

    Write-Host ""
    Write-Host "Sürüm yayını tamamlandı."
    Write-Host "  Klasör   : $publishDirectory"
    Write-Host "  ZIP      : $zipPath"
    if ($setupBuilt) { Write-Host "  Kurulum  : $setupPath" }
    Write-Host "  Manifest : $manifestPath"
    Write-Host "  Özet     : $sumsPath"
    if ($setupBuilt) {
        Write-Host ("  İmza     : {0}" -f $signatureStatus)
        if (-not $signatureValid) {
            Write-Host "  UYARI    : Kurulum Authenticode ile imzalı değil; SmartScreen uyarısı beklenir."
        }
    }
    Write-Host ""
    Write-Host "Doğrulamak için: ./scripts/verify-release.ps1 -Version $Version -Runtime $Runtime"
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}
