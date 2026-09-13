# Compiles DecryptionRegistry.cs against the test stubs and runs the save-file
# regression tests. No Unity project is needed - just the Unity-bundled Mono.
#
#   powershell -ExecutionPolicy Bypass -File Tests\run-tests.ps1
#
# Exit code 0 = all tests passed. Override the toolchain with the environment
# variables ENIGMA_MONO / ENIGMA_MCS if Unity lives elsewhere.
$ErrorActionPreference = "Stop"

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here

$mono = $env:ENIGMA_MONO
if (-not $mono) { $mono = "C:\Program Files\Unity 2021.3.33f1\Editor\Data\MonoBleedingEdge\bin\mono.exe" }
$mcs = $env:ENIGMA_MCS
if (-not $mcs) { $mcs = "C:\Program Files\Unity 2021.3.33f1\Editor\Data\MonoBleedingEdge\lib\mono\4.5\mcs.exe" }

foreach ($tool in @($mono, $mcs)) {
    if (-not (Test-Path -LiteralPath $tool)) {
        Write-Error "toolchain not found: $tool  (set ENIGMA_MONO / ENIGMA_MCS)"
        exit 2
    }
}

$out = Join-Path $here "SaveFileTests.exe"
$sources = @(
    (Join-Path $root "Source\DecryptionRegistry.cs"),
    (Join-Path $here "Stubs.cs"),
    (Join-Path $here "TestHarness.cs"),
    (Join-Path $here "SaveFileTests.cs"),
    (Join-Path $here "RegistryTests.cs")
)

& $mono $mcs -target:exe -langversion:7.2 -nowarn:1685 -out:$out $sources
if ($LASTEXITCODE -ne 0) {
    Write-Error "compilation failed (exit $LASTEXITCODE)"
    exit 1
}

& $mono $out
exit $LASTEXITCODE
