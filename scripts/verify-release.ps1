[CmdletBinding()]
param(
    [string]$Version = "1.1.0",
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [string]$OutputRoot = "",
    [switch]$RequireValidSignature
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem | Out-Null

$scriptRoot = $PSScriptRoot
$repositoryRoot = Split-Path -Parent $scriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repositoryRoot "dist"
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)

$checks = 0
$failures = 0
$temporaryInspectionDirectory = $null

function Check([bool]$Condition, [string]$Name, [string]$Detail = "") {
    $script:checks++
    if ($Condition) {
        Write-Host "PASS  $Name"
    }
    else {
        $script:failures++
        Write-Host "FAIL  $Name  $Detail"
    }
}

try {
    $manifestPath = Join-Path $OutputRoot "KasapPOS-$Version-manifest.json"
    $sumsPath = Join-Path $OutputRoot "SHA256SUMS-$Version.txt"
    $setupPath = Join-Path $OutputRoot "KasapPOS-Setup-$Version.exe"
    $zipPath = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime.zip"
    $publishDirectory = Join-Path $OutputRoot "KasapPOS-$Version-$Runtime"
    $exePath = Join-Path $publishDirectory "KasapPOS.WPF.exe"
    $versionFile = Join-Path $publishDirectory "SURUM.txt"

    # Delivered archives remain verifiable after the unpacked publish folder is removed.
    # Extract only metadata inputs into an owned temporary directory; never execute them.
    if (-not (Test-Path -LiteralPath $publishDirectory) -and (Test-Path -LiteralPath $zipPath)) {
        $temporaryInspectionDirectory = Join-Path ([IO.Path]::GetTempPath()) ("KasapPOS-verify-" + [guid]::NewGuid().ToString("N"))
        [IO.Directory]::CreateDirectory($temporaryInspectionDirectory) | Out-Null
        $exePath = Join-Path $temporaryInspectionDirectory "KasapPOS.WPF.exe"
        $versionFile = Join-Path $temporaryInspectionDirectory "SURUM.txt"
        $metadataArchive = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entryName in @("KasapPOS.WPF.exe", "SURUM.txt")) {
                $entry = $metadataArchive.GetEntry($entryName)
                if ($null -eq $entry) { throw "ZIP metadata dosyası eksik: $entryName" }
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $temporaryInspectionDirectory $entryName))
            }
        }
        finally { $metadataArchive.Dispose() }
    }

    Check (Test-Path -LiteralPath $manifestPath) "Sürüm manifesti bulundu" $manifestPath
    if (-not (Test-Path -LiteralPath $manifestPath)) { throw "Manifest bulunamadı." }

    $manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    Check ($manifest.product -eq "KasapPOS") "Manifest ürün adı KasapPOS" ([string]$manifest.product)
    Check ($manifest.version -eq $Version) "Manifest sürümü $Version" ([string]$manifest.version)
    Check ($manifest.runtime -eq $Runtime) "Manifest çalışma zamanı $Runtime" ([string]$manifest.runtime)

    Check (Test-Path -LiteralPath $zipPath) "Yayın ZIP dosyası bulundu" $zipPath
    Check (Test-Path -LiteralPath $setupPath) "Kurulum EXE dosyası bulundu" $setupPath
    Check (Test-Path -LiteralPath $exePath) "Yayın EXE dosyası bulundu" $exePath
    Check (Test-Path -LiteralPath $versionFile) "SURUM.txt bulundu" $versionFile

    if (Test-Path -LiteralPath $exePath) {
        $exeVersion = (Get-Item -LiteralPath $exePath).VersionInfo.FileVersion
        Check ($exeVersion -eq "$Version.0") "EXE dosya sürümü $Version.0" ([string]$exeVersion)
    }

    if (Test-Path -LiteralPath $versionFile) {
        $firstLine = (Get-Content -LiteralPath $versionFile -TotalCount 1)
        Check ($firstLine -eq "KasapPOS $Version") "SURUM.txt sürümü doğru" ([string]$firstLine)
    }

    $fileChecks = @($manifest.files)
    Check ($fileChecks.Count -ge 2) "Manifest en az ZIP ve kurulum kaydı içeriyor" ("Adet: " + $fileChecks.Count)
    foreach ($record in $fileChecks) {
        $artifactPath = Join-Path $OutputRoot $record.name
        $exists = Test-Path -LiteralPath $artifactPath
        Check $exists ("Artefakt bulundu: " + $record.name) $artifactPath
        if (-not $exists) { continue }

        $file = Get-Item -LiteralPath $artifactPath
        Check ($file.Length -eq [long]$record.size) ("Artefakt boyutu doğru: " + $record.name) ("Beklenen: $($record.size), gerçek: $($file.Length)")
        $hash = (Get-FileHash -LiteralPath $artifactPath -Algorithm SHA256).Hash
        Check ([string]::Equals($hash, [string]$record.sha256, [StringComparison]::OrdinalIgnoreCase)) ("SHA256 doğru: " + $record.name) ("Beklenen: $($record.sha256), gerçek: $hash")
    }

    if (Test-Path -LiteralPath $sumsPath) {
        $sumLines = Get-Content -LiteralPath $sumsPath | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        Check ($sumLines.Count -eq $fileChecks.Count) "SHA256 özet satır sayısı manifest ile aynı" ("Özet: $($sumLines.Count), manifest: $($fileChecks.Count)")
        foreach ($line in $sumLines) {
            $parts = $line -split "\s+", 2
            $sumHash = $parts[0]
            $sumName = $parts[1]
            $artifactPath = Join-Path $OutputRoot $sumName
            $exists = Test-Path -LiteralPath $artifactPath
            Check $exists ("Özet kaydındaki dosya bulundu: " + $sumName) $artifactPath
            if ($exists) {
                $actual = (Get-FileHash -LiteralPath $artifactPath -Algorithm SHA256).Hash
                Check ([string]::Equals($actual, $sumHash, [StringComparison]::OrdinalIgnoreCase)) ("Özet kaydı doğru: " + $sumName) ""
            }
        }
    }
    else {
        Check $false "SHA256SUMS-$Version.txt bulundu" $sumsPath
    }

    if (Test-Path -LiteralPath $zipPath) {
        $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            $entryNames = @($archive.Entries | ForEach-Object { $_.FullName })
            Check ($entryNames -contains "KasapPOS.WPF.exe") "ZIP içinde KasapPOS.WPF.exe var"
            Check ($entryNames -contains "KasapPOS.WPF.dll") "ZIP içinde KasapPOS.WPF.dll var"
            Check ($entryNames -contains "SURUM.txt") "ZIP içinde SURUM.txt var"
            Check (($archive.Entries | Measure-Object -Property Length -Sum).Sum -gt 10MB) "ZIP içeriği beklenen boyutta"
        }
        finally {
            $archive.Dispose()
        }
    }

    if (Test-Path -LiteralPath $setupPath) {
        $setupInfo = (Get-Item -LiteralPath $setupPath).VersionInfo
        $setupVersion = $setupInfo.FileVersion
        $setupProductVersion = $setupInfo.ProductVersion
        $setupVersionOk = $setupVersion -and $setupVersion.StartsWith($Version)
        if (-not $setupVersionOk) {
            $setupVersionOk = $setupProductVersion -and $setupProductVersion.StartsWith($Version)
        }
        Check ([bool]$setupVersionOk) "Kurulum dosyası sürümü $Version" ("Dosya: $setupVersion, ürün: $setupProductVersion")
        Check ((Get-Item -LiteralPath $setupPath).Length -gt 10MB) "Kurulum dosyası beklenen boyutta"

        $signature = Get-AuthenticodeSignature -LiteralPath $setupPath
        $recordedStatus = [string]$manifest.authenticode.status
        Check (([string]$signature.Status) -eq $recordedStatus) "Kurulum imza durumu manifest ile aynı" ("Manifest: $recordedStatus, gerçek: $($signature.Status)")
        if ($RequireValidSignature) {
            Check ($signature.Status -eq [System.Management.Automation.SignatureStatus]::Valid) "Kurulum geçerli Authenticode imzasına sahip" ([string]$signature.Status)
        }
        else {
            if ($signature.Status -eq [System.Management.Automation.SignatureStatus]::NotSigned) {
                Write-Host "WARN  Kurulum imzalı değil; SmartScreen uyarısı beklenir."
            }
        }
    }

    Write-Host ""
    Write-Host ("SONUÇ: {0} kontrol, {1} başarısız." -f $checks, $failures)
    if ($failures -gt 0) { exit 1 }
    Write-Host "Sürüm yayını doğrulandı: KasapPOS $Version ($Runtime)"
}
catch {
    Write-Error $_.Exception.Message
    exit 1
}
finally {
    if ($null -ne $temporaryInspectionDirectory) {
        foreach ($entryName in @("KasapPOS.WPF.exe", "SURUM.txt")) {
            Remove-Item -LiteralPath (Join-Path $temporaryInspectionDirectory $entryName) -Force -ErrorAction SilentlyContinue
        }
        Remove-Item -LiteralPath $temporaryInspectionDirectory -ErrorAction SilentlyContinue
    }
}
