#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$ChangelogDirectory = "$PSScriptRoot/../docs/Updates",
    [string]$Repository = 'Milkitic/KeyASIO.Net'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = 'v[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?'
if ($Tag -cnotmatch "^$version\z" -or !($Tag.Substring(1) -as [semver])) {
    throw "Expected a version tag such as v4.0.0 or v4.0.0-beta.1, got '$Tag'."
}

# Accept the existing Markdown notes and the structured six-section format.
$notes = @(Get-ChildItem -LiteralPath $ChangelogDirectory -File -Filter 'changelog-*' |
    Where-Object { $_.Extension -in '.md', '.json' -and $_.BaseName.EndsWith("...$Tag", [StringComparison]::Ordinal) })
if ($notes.Count -gt 1) { throw "Multiple changelogs end in '...$Tag'. Keep just one." }

$blocks = @(
    '[Forum page](https://osu.ppy.sh/community/forums/topics/1602658)'
    '## Windows x64'
    'Run the **setup.exe** for a Start menu entry and an optional desktop shortcut. For portable use, extract the **ZIP**. Choose **stock** for standard .NET or **satori** for the experimental Satori GC. Both installers update the same KeyASIO installation.'
)
if ($notes.Count -eq 1) {
    $file = $notes[0]
    if ($file.BaseName -cnotmatch "^changelog-(?<from>$version)\.\.\.$([regex]::Escape($Tag))\z") {
        throw "Invalid changelog name '$($file.Name)'."
    }
    $from = $Matches.from
    if ($from -ceq $Tag -or !($from.Substring(1) -as [semver])) { throw "Invalid previous tag '$from'." }
    $content = Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8
    if ([string]::IsNullOrWhiteSpace($content)) { throw "Empty changelog '$($file.Name)'." }
    if ($file.Extension -eq '.json') {
        if (!(Test-Json -Json $content -SchemaFile "$root/docs/Updates/changelog.schema.json" -ErrorAction Stop)) {
            throw "Invalid changelog '$($file.Name)'."
        }
        $data = $content | ConvertFrom-Json -AsHashtable
        $blocks += '## Release notes', '### Summary', $data.Summary.Trim()
        foreach ($key in 'Features', 'Enhancements', 'Performance', 'Fixes', 'Miscellaneous') {
            if ($data[$key].Count -eq 0) { continue }
            $blocks += "### $key"
            $items = foreach ($item in $data[$key]) { '- ' + ($item.Trim() -replace '\r?\n', "`n  ") }
            $blocks += $items -join "`n"
        }
    } else {
        # Historical Markdown already includes the forum and comparison links.
        $body = $content.Trim() -replace '^\[Forum page\]\([^)]+\)\s*', '' -replace '(?m)^\*\*Full Changelog\*\*:.*$', ''
        if (!$body.Trim()) { throw "Missing release notes in '$($file.Name)'." }
        $blocks += $body.Trim()
    }
} else {
    # A plain tag push also works when no hand-written changelog is available.
    $from = git -C $root describe --tags --abbrev=0 --match 'v[0-9]*' --exclude $Tag HEAD 2>$null
    $range = if ($from) { "$from..HEAD" } else { 'HEAD' }
    $changes = @(git -C $root log --no-merges -n 40 --format='- %s (%h)' $range)
    if ($LASTEXITCODE -ne 0) { throw 'Could not read release history.' }
    if ($changes.Count) { $blocks += '## Recent changes', ($changes -join "`n") }
}
if ($from) {
    $compare = [uri]::EscapeDataString($from) + '...' + [uri]::EscapeDataString($Tag)
    $blocks += "[Full changelog](https://github.com/$Repository/compare/$compare)"
}
($blocks -join "`n`n") + "`n"
