[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$WorldPath,
    [Parameter(Mandatory = $true)]
    [string]$EvidenceDirectory,
    [string]$OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $root 'artifacts\smoke-gui'
}
if (-not (Test-Path -LiteralPath $WorldPath -PathType Leaf)) {
    throw "World file not found: $WorldPath"
}

# This is a test-only compile. It is never copied into the public release package.
$guiProject = Join-Path $root 'src\Terramap.Gui\Terramap.Gui.csproj'
& dotnet publish $guiProject -c Release --self-contained false --no-restore -p:SmokeTests=true -t:Rebuild -o $OutputDirectory -m:1 -nodeReuse:false
if ($LASTEXITCODE -ne 0) { throw "Smoke-enabled GUI build failed ($LASTEXITCODE)." }

# A no-RID GUI publish omits the Windows native libraries; take the CLI/native
# companions from the already-published clean release. Never replace the
# smoke-enabled Terramap.Gui.* files.
$cleanRelease = Join-Path $root 'artifacts\gui'
$companions = @(
    'terrascope.exe', 'terrascope.dll', 'terrascope.deps.json', 'terrascope.runtimeconfig.json',
    'libSkiaSharp.dll', 'SDL2.dll', 'openal.dll'
)
foreach ($name in $companions) {
    $from = Join-Path $cleanRelease $name
    if (-not (Test-Path -LiteralPath $from -PathType Leaf)) {
        throw "Missing clean-release companion: $from"
    }
    Copy-Item -LiteralPath $from -Destination (Join-Path $OutputDirectory $name) -Force
}

New-Item -ItemType Directory -Path $EvidenceDirectory -Force | Out-Null
& (Join-Path $OutputDirectory 'Terramap.Gui.exe') --smoke $WorldPath $EvidenceDirectory --export-check
if ($LASTEXITCODE -ne 0) { throw "GUI smoke failed ($LASTEXITCODE)." }
Write-Host 'GUI SMOKE: PASS'
