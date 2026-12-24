#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$StockExe = "$PSScriptRoot/../src/Apps/KeyAsio/bin/win64-stock/KeyASIO.exe",
    [string]$SatoriExe = "$PSScriptRoot/../src/Apps/KeyAsio/bin/win64-satori/KeyASIO.exe",
    [string]$OutputDirectory = "$PSScriptRoot/../artifacts/release/$Tag",
    [string]$Repository = 'Milkitic/KeyASIO.Net',
    [string]$IsccPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$notes = & "$PSScriptRoot/get-release-notes.ps1" -Tag $Tag -Repository $Repository
$version = $Tag.Substring(1)
$semver = [semver]$version
$fileVersion = "$($semver.Major).$($semver.Minor).$($semver.Patch).0"
if (!$IsccPath) {
    $IsccPath = @(
        "$env:ProgramFiles/Inno Setup 7/ISCC.exe"
        "${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe"
        "$env:LOCALAPPDATA/Programs/Inno Setup 7/ISCC.exe"
        "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe"
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (!$IsccPath) { throw 'Install Inno Setup 7 or 6.3+ or supply -IsccPath.' }

$inputs = [ordered]@{ stock = $StockExe; satori = $SatoriExe }
foreach ($exe in $inputs.Values) {
    if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or (Split-Path $exe -Leaf) -cne 'KeyASIO.exe' -or
        !(Get-Item -LiteralPath $exe).Length) { throw "Missing or invalid KeyASIO.exe at '$exe'." }
}
if ((Get-FileHash -LiteralPath $StockExe).Hash -eq (Get-FileHash -LiteralPath $SatoriExe).Hash) {
    throw 'The stock and Satori executables must be distinct.'
}

$output = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
foreach ($runtime in $inputs.Keys) {
    $source = (Get-Item -LiteralPath $inputs[$runtime]).FullName
    $name = "KeyAsio.Net-$Tag-win64-$runtime"
    $installer = Join-Path $output "$name-setup.exe"
    $archive = Join-Path $output "$name-portable.zip"
    Write-Host "Packaging $name"
    & $IsccPath /Q "/DAppSource=$source" "/DRuntime=$runtime" "/DAppVersion=$version" `
        "/DFileVersion=$fileVersion" "/O$output" "/F$name-setup" "$PSScriptRoot/../deploy/installer/KeyASIO.iss" | Out-Host
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installer -PathType Leaf)) {
        throw "Failed to compile $installer."
    }
    # The in-app updater reads the single executable from the matching portable ZIP.
    Compress-Archive -LiteralPath $source -DestinationPath $archive -Force
    foreach ($path in $installer, $archive) {
        if (!(Get-Item -LiteralPath $path).Length) { throw "Empty release asset '$path'." }
    }
}
Set-Content -LiteralPath (Join-Path $output 'release-notes.md') -Value $notes -Encoding utf8NoBOM -NoNewline
Write-Host "Release files written to $output"
