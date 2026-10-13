#Requires -Version 5.1
<#
.SYNOPSIS
    Downloads the pinned Tesseract OCR training data into tools/tessdata/.

.DESCRIPTION
    OCR is on by default in uxc (specs/001-pxr-ux-to-html/research.md R-009). Recognised text becomes
    real HTML text, so the training data is an input to every compiled page rather than test tooling:
    different data can change the output, which would break the determinism guarantee (FR-185,
    SC-013). The data is therefore pinned in tools/tessdata-version.json, like the browser pinned in
    external/cssimg/tools/chrome-version.json. This script never resolves "latest".

    The training data is platform-independent, so one SHA-256 per file covers every platform.
    tools/tessdata/ is git-ignored; tools/tessdata-version.json is committed.

.PARAMETER Force
    Re-download even if the pinned data is already present and verified.

.PARAMETER RecordHash
    Compute each file's SHA-256 and write it back into tessdata-version.json. The upstream project
    publishes no checksums, so this project establishes its own on first fetch; later runs verify
    against it. Run this once and commit the result.

.EXAMPLE
    ./tools/fetch-tessdata.ps1
    ./tools/fetch-tessdata.ps1 -RecordHash
#>
[CmdletBinding()]
param(
    [switch] $Force,
    [switch] $RecordHash
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$configPath = Join-Path $toolsDir 'tessdata-version.json'
$dataDir = Join-Path $toolsDir 'tessdata'
$stampPath = Join-Path $dataDir '.pinned-version'

if (-not (Test-Path $configPath)) {
    throw "Pin file not found: $configPath"
}

$config = Get-Content $configPath -Raw | ConvertFrom-Json
$version = $config.version

function Get-Sha256([string] $path) {
    return (Get-FileHash -Path $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Save-RecordedHashes {
    # Edit only each "sha256" value in place. Re-serialising with ConvertTo-Json would reformat the
    # whole committed file differently on Windows PowerShell 5.1 and PowerShell 7 (indentation, line
    # endings), producing noisy, shell-dependent diffs. The text is written back as UTF-8 without a
    # byte-order mark, keeping its original line endings.
    $text = [System.IO.File]::ReadAllText($configPath)
    foreach ($file in $config.files) {
        $pattern = '("name"\s*:\s*"' + [regex]::Escape($file.name) + '"\s*,\s*"sha256"\s*:\s*")[0-9a-fA-F]*(")'
        $found = [regex]::Matches($text, $pattern)
        if ($found.Count -ne 1) {
            throw "Cannot record the hash for '$($file.name)': expected exactly one '""name"": ""$($file.name)"", ""sha256"": ...' entry in $configPath, found $($found.Count)."
        }
        $text = [regex]::Replace($text, $pattern, ('${1}' + $file.sha256 + '${2}'))
    }
    [System.IO.File]::WriteAllText($configPath, $text, (New-Object System.Text.UTF8Encoding($false)))
}

# --- Already present at the pinned version, with matching hashes? -----------
if ((Test-Path $stampPath) -and -not $Force -and -not $RecordHash) {
    $installed = (Get-Content $stampPath -Raw).Trim()
    $allPresentAndVerified = $installed -eq $version
    foreach ($file in $config.files) {
        $path = Join-Path $dataDir $file.name
        if (-not (Test-Path $path) -or [string]::IsNullOrWhiteSpace($file.sha256) -or (Get-Sha256 $path) -ne $file.sha256) {
            $allPresentAndVerified = $false
        }
    }

    if ($allPresentAndVerified) {
        Write-Host "Tesseract traineddata $version already present and verified."
        Write-Host "  $dataDir"
        exit 0
    }

    Write-Host "Installed data does not match the pinned version or hashes; re-downloading."
}

New-Item -ItemType Directory -Path $dataDir -Force | Out-Null

$previousProgress = $ProgressPreference
$ProgressPreference = 'SilentlyContinue'   # Restores sane throughput for large downloads.
try {
    foreach ($file in $config.files) {
        $url = "$($config.baseUrl)/$version/$($file.name)"
        $temp = Join-Path ([System.IO.Path]::GetTempPath()) "uxc-tessdata-$version-$($file.name)"

        Write-Host "Downloading $($file.name) ($($config.repository) $version)"
        Write-Host "  $url"
        Invoke-WebRequest -Uri $url -OutFile $temp -UseBasicParsing

        $actualHash = Get-Sha256 $temp
        $expectedHash = $file.sha256

        if ($RecordHash) {
            $file.sha256 = $actualHash
            Write-Host "Recorded SHA-256 for $($file.name): $actualHash"
        }
        elseif ([string]::IsNullOrWhiteSpace($expectedHash)) {
            Write-Warning "No SHA-256 recorded for '$($file.name)'. The download was NOT verified."
            Write-Warning "Run with -RecordHash once, then commit tools/tessdata-version.json."
        }
        elseif ($actualHash -ne $expectedHash) {
            Remove-Item $temp -Force
            throw "SHA-256 mismatch for $($file.name).`n  expected $expectedHash`n  actual   $actualHash`n" +
                  'The pinned training data changed. OCR output is not reproducible until this is resolved.'
        }
        else {
            Write-Host "SHA-256 verified: $actualHash"
        }

        Move-Item -Path $temp -Destination (Join-Path $dataDir $file.name) -Force
    }
}
finally {
    $ProgressPreference = $previousProgress
}

if ($RecordHash) {
    Save-RecordedHashes
}

[System.IO.File]::WriteAllText($stampPath, $version, (New-Object System.Text.UTF8Encoding($false)))

Write-Host ''
Write-Host "Tesseract traineddata $version ready."
Write-Host "  $dataDir"
