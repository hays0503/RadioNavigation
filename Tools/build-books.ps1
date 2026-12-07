<#
.SYNOPSIS
    Compiles declarative 3D books under Books/<id>/ into localized page textures,
    TOC UV metadata, and 3D hardcover PBR textures.
#>
[CmdletBinding()]
param(
    [string]$Book = "elektra-sonne",
    [string[]]$Lang = @()
)

$ErrorActionPreference = "Stop"
$script = Join-Path $PSScriptRoot "build_books.py"
$argsList = @($script, "--book", $Book)
if ($Lang.Count -gt 0) {
    $argsList += "--lang"
    $argsList += $Lang
}
& python @argsList
if ($LASTEXITCODE -ne 0) {
    throw "build_books.py failed with exit code $LASTEXITCODE"
}
