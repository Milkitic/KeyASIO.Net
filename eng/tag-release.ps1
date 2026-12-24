#Requires -Version 7.0
<#
.SYNOPSIS
    Previews the KeyASIO release for HEAD. Only -Push creates and pushes the tag.
.EXAMPLE
    ./eng/tag-release.ps1 -Tag v4.0.0-beta.1 -DryRun
#>
[CmdletBinding(DefaultParameterSetName = 'Preview')]
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(ParameterSetName = 'Preview')][switch]$DryRun,
    [Parameter(Mandatory, ParameterSetName = 'Publish')][switch]$Push,
    [string]$Remote = 'origin'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& "$PSScriptRoot/get-release-notes.ps1" -Tag $Tag
if (!$Push) { return }

$status = git -C $root status --porcelain
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect the working tree.' }
if ($status) { throw 'Commit the release changes before tagging so CI uses the same files as the preview.' }
$ref = "refs/tags/$Tag"
git -C $root tag -a $Tag -m "KeyASIO $Tag"
if ($LASTEXITCODE -ne 0) { throw "Could not create $Tag. Existing tags are never overwritten." }
git -C $root push -- $Remote "${ref}:$ref"
if ($LASTEXITCODE -ne 0) { throw "Created $Tag locally. Check the remote and retry with git push $Remote $ref." }
