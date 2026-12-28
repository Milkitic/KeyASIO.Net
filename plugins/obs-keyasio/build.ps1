param(
    [switch]$SkipIfNoCompiler
)

$ErrorActionPreference = 'Stop'

$pluginRoot = $PSScriptRoot
$buildDir = Join-Path $pluginRoot 'build'
$outDll = Join-Path $buildDir 'obs-keyasio.dll'
$objFile = Join-Path $buildDir 'obs_keyasio.obj'
$srcFile = Join-Path $pluginRoot 'src\obs_keyasio.c'
$incDir = Join-Path $pluginRoot 'include'

New-Item -ItemType Directory -Force -Path $buildDir | Out-Null

function Import-MsvcEnvironment {
    if (Get-Command cl.exe -ErrorAction SilentlyContinue) {
        return $true
    }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere)) {
        return $false
    }

    $installPath = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $installPath) {
        $installPath = & $vswhere -all -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
    }
    if (-not $installPath) {
        return $false
    }

    $vcvars = Join-Path $installPath 'VC\Auxiliary\Build\vcvars64.bat'
    if (-not (Test-Path -LiteralPath $vcvars)) {
        return $false
    }

    $envDump = cmd.exe /c "call `"$vcvars`" >nul 2>&1 && set"
    if ($LASTEXITCODE -ne 0) {
        return $false
    }

    foreach ($line in $envDump) {
        $idx = $line.IndexOf('=')
        if ($idx -gt 0) {
            $name = $line.Substring(0, $idx)
            $value = $line.Substring($idx + 1)
            [Environment]::SetEnvironmentVariable($name, $value, 'Process')
        }
    }

    return [bool](Get-Command cl.exe -ErrorAction SilentlyContinue)
}

if (-not (Import-MsvcEnvironment)) {
    if ($SkipIfNoCompiler) {
        Write-Warning "MSVC x64 compiler (cl.exe) not found; skipping obs-keyasio.dll build."
        exit 0
    }
    throw "MSVC x64 compiler (cl.exe) not found. Install Visual Studio C++ Build Tools (x64)."
}

Write-Host "Building obs-keyasio.dll..."
& cl.exe /nologo /LD /O2 /MT /std:c11 /W4 /WX /utf-8 "/I$incDir" "/Fo:$objFile" "/Fe:$outDll" $srcFile kernel32.lib /link /NOLOGO /DYNAMICBASE /NXCOMPAT /OPT:REF /OPT:ICF
if ($LASTEXITCODE -ne 0) {
    throw "cl.exe failed with exit code $LASTEXITCODE"
}

$info = Get-Item -LiteralPath $outDll
Write-Host ("Built {0} ({1:N0} bytes)" -f $info.FullName, $info.Length)
