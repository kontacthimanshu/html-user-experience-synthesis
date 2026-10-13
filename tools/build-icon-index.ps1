<#
.SYNOPSIS
    Rebuilds vendor/bootstrap-icons/raster-index.json (tasks.md T160).

.DESCRIPTION
    One-time tool: rasterises every vendored Bootstrap Icons glyph in the pinned browser (tools/Uxc.Tools.IconIndex) and writes
    the raster index that IconSubstitution compares icon crops against. Run it after updating vendor/bootstrap-icons, and
    commit the result. The output is deterministic.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& dotnet run --project (Join-Path $root 'tools/Uxc.Tools.IconIndex') -c Release -- $root
if ($LASTEXITCODE -ne 0) { throw "uxc-icon-index failed with exit code $LASTEXITCODE" }
