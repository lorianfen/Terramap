[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ReleaseDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$failures = New-Object 'System.Collections.Generic.List[string]'

function Add-GateFailure([string]$message) {
    $failures.Add($message)
}

$mainFiles = @(
    'Terramap.Core.dll',
    'Terramap.Rendering.dll',
    'Terramap.Gui.dll',
    'terrascope.dll'
)

# The gate checks a staged release directory before SHA256SUMS.txt / zip creation.
foreach ($name in $mainFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) {
        Add-GateFailure "required assembly missing: $name"
    }
}

# (a) No debug symbols may be staged.
$pdbFiles = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.pdb')
if ($pdbFiles.Count -gt 0) {
    Add-GateFailure "PDB files present: $($pdbFiles.Count)"
}

# (b) Dependency files must stay Windows x64 only.
$depsFiles = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.deps.json')
if ($depsFiles.Count -eq 0) {
    Add-GateFailure 'no .deps.json found'
}
$forbiddenRuntime = '(?i)(?<![a-z0-9])(linux(?:-x64)?|macos|osx(?:-x64)?|android|ios|arm64)(?![a-z0-9])'
foreach ($deps in $depsFiles) {
    $text = [IO.File]::ReadAllText($deps.FullName)
    if ([regex]::IsMatch($text, $forbiddenRuntime)) {
        Add-GateFailure "non-win-x64 dependency node in $($deps.Name)"
    }
    if ($text -notmatch '"runtimeTarget"') {
        Add-GateFailure "runtimeTarget missing in $($deps.Name)"
    }
}

# (c) Raw CLR string heaps: ASCII/latin-1 covers metadata and UTF-16LE covers literals.
# Patterns intentionally target our own release assemblies only (never third-party DLLs).
$forbiddenStrings = @(
    '[A-Za-z]:[/\\]Users[/\\]',
    'work[/\\]src[/\\]Terramap',
    'Terramap\.Tests',
    'Terramap\.Benchmarks',
    'ForSmoke',
    'RunStage\d+Smoke',
    'fullSmokeWorldPath',
    'smokePassed',
    '(?i)\bSmoke\b',
    '(?i)\bstage\b'
)
$latin1 = [Text.Encoding]::GetEncoding(28591)
$unicode = [Text.Encoding]::Unicode
foreach ($name in $mainFiles) {
    $path = Join-Path $root $name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    $bytes = [IO.File]::ReadAllBytes($path)
    $haystacks = @($latin1.GetString($bytes), $unicode.GetString($bytes))
    foreach ($pattern in $forbiddenStrings) {
        $hit = $false
        foreach ($haystack in $haystacks) {
            if ([regex]::IsMatch($haystack, $pattern)) { $hit = $true; break }
        }
        if ($hit) {
            Add-GateFailure "forbidden string '$pattern' in $name"
        }
    }
}

# (d) GUI must not enable the legacy BinaryFormatter switch; CLI is checked too for consistency.
foreach ($runtimeConfigName in @('Terramap.Gui.runtimeconfig.json', 'terrascope.runtimeconfig.json')) {
    $runtimeConfigPath = Join-Path $root $runtimeConfigName
    if (-not (Test-Path -LiteralPath $runtimeConfigPath -PathType Leaf)) {
        Add-GateFailure "runtimeconfig missing: $runtimeConfigName"
        continue
    }
    $json = Get-Content -LiteralPath $runtimeConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $actual = $json.runtimeOptions.configProperties.'System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization'
    if ($actual -ne $false) {
        Add-GateFailure "EnableUnsafeBinaryFormatterSerialization is not false in $runtimeConfigName"
    }
}

if ($failures.Count -gt 0) {
    Write-Host 'RELEASE GATE: FAIL'
    foreach ($failure in $failures) { Write-Host "  - $failure" }
    exit 1
}

Write-Host "RELEASE GATE: PASS ($root; $($depsFiles.Count) deps; $($mainFiles.Count) assemblies; 0 PDB)"
exit 0
