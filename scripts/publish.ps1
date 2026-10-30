[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"

$scriptRoot = $PSScriptRoot
$repositoryRoot = Split-Path -Parent $scriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repositoryRoot "dist"
}

$parsedVersion = $null
if (-not [version]::TryParse($Version, [ref]$parsedVersion)) {
    throw "Geçersiz sürüm: '$Version'. Örnek: 1.0.0"
}

$fileVersion = "{0}.{1}.{2}.{3}" -f `
    $parsedVersion.Major, `
    $parsedVersion.Minor, `
    [Math]::Max($parsedVersion.Build, 0), `
    [Math]::Max($parsedVersion.Revision, 0)
$projectPath = Join-Path $repositoryRoot "KasapPOS.WPF\KasapPOS.WPF.csproj"
if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "WPF projesi bulunamadı: $projectPath"
}

$publishDirectory = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime"
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$publishDirectory = [IO.Path]::GetFullPath($publishDirectory)
$expectedPrefix = $OutputRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $publishDirectory.StartsWith($expectedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Yayın klasörü belirtilen çıktı dizininin dışında olamaz: $publishDirectory"
}
if (Test-Path -LiteralPath $publishDirectory) {
    if ((Get-Item -LiteralPath $publishDirectory).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Bağlantı/junction olan yayın klasörü otomatik temizlenmez: $publishDirectory"
    }
    Remove-Item -LiteralPath $publishDirectory -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $publishDirectory | Out-Null

Write-Host "KasapPOS yayınlanıyor..."
Write-Host "  Sürüm    : $Version"
Write-Host "  Çalışma  : $Runtime (self-contained)"
Write-Host "  Hedef    : $publishDirectory"

& dotnet publish $projectPath `
    --configuration $Configuration `
    --runtime $Runtime `
    --self-contained true `
    --output $publishDirectory `
    -p:Version=$Version `
    -p:AssemblyVersion=$fileVersion `
    -p:FileVersion=$fileVersion `
    -p:InformationalVersion=$Version `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:GenerateDocumentationFile=false

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish başarısız oldu. Çıkış kodu: $LASTEXITCODE"
}

Get-ChildItem -LiteralPath $publishDirectory -Filter "*.pdb" -File -Recurse |
    Remove-Item -Force -ErrorAction SilentlyContinue

$versionFile = Join-Path $publishDirectory "SURUM.txt"
@(
    "KasapPOS $Version"
    "Çalışma zamanı: $Runtime"
    "Yayın tarihi: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    "Veritabanı: %LOCALAPPDATA%\KasapPOS\kasappos.db"
    "Yedekler: %LOCALAPPDATA%\KasapPOS\Yedekler"
) | Set-Content -LiteralPath $versionFile -Encoding UTF8

$zipPath = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime.zip"
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Compress-Archive -Path (Join-Path $publishDirectory "*") -DestinationPath $zipPath -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
$hashFile = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime.sha256.txt"
"$hash  $(Split-Path -Leaf $zipPath)" | Set-Content -LiteralPath $hashFile -Encoding ASCII

Write-Host ""
Write-Host "Yayın tamamlandı."
Write-Host "  Klasör : $publishDirectory"
Write-Host "  ZIP    : $zipPath"
Write-Host "  SHA256 : $hash"
Write-Host "  Özet   : $hashFile"
Write-Host ""
Write-Host "Kurulum dosyası için Inno Setup 6 kuruluysa:"
Write-Host "  iscc.exe installer\KasapPOS.iss /DMyAppVersion=$Version /DSourceDir=`"$publishDirectory`""
