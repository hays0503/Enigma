# Compiles DecryptionRegistry.cs and the cipher core against the test stubs and
# runs the save-file, registry and cipher tests. No Unity project is needed - just the Unity-bundled Mono.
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

# The desk is worked by mouse; the keyboard only writes letters and marks (see Docs/DESIGN_PRINCIPLES.md).
# A new key, or a hint naming a removed one, has to be a decision and not a slip.
$allowedKeys = @("A", "Escape", "F2", "Backspace", "LeftShift", "RightShift", "Space",
    "Period", "KeypadPeriod", "Slash", "Minus", "KeypadMinus",
    "F12", "LeftControl", "RightControl")   # Ctrl+F12: hidden diagnostics
$removedNames = '\b(F[4-9]|F1[0-2]|Enter|Delete|Del|Entf|PgUp|PgDn|Bild|Pos1|Home|Tab|Num|Backspace|R\u00fccktaste)\b|(Ctrl|Strg|Umschalt)\+'
$slips = @()
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root "Source") -Recurse -Filter *.cs) {
    $number = 0
    foreach ($line in [IO.File]::ReadAllLines($file.FullName)) {
        $number++
        foreach ($m in [regex]::Matches($line, 'KeyCode\.(\w+)')) {
            if ($allowedKeys -cnotcontains $m.Groups[1].Value) { $slips += "$($file.Name):$number key $($m.Groups[1].Value)" }
        }
        if ($line.Length -gt 2000 -or $line -match '^\s*//') { continue }
        foreach ($m in [regex]::Matches($line, '"((?:[^"\\]|\\.)*)"')) {
            $text = $m.Groups[1].Value -creplace '\\[nrt]', ' '
            if ($text -cmatch '^F\d$' -or $text -cmatch '\{\d:F\d') { continue }   # number formats
            if ($text -cmatch $removedNames) { $slips += "$($file.Name):$number hint '$($Matches[0])'" }
        }
    }
}
if ($slips.Count) {
    $slips | ForEach-Object { Write-Host "FAIL $_" }
    Write-Error "keys outside the allowed list"
    exit 1
}

$out = Join-Path $here "SaveFileTests.exe"
$sources = @(
    (Join-Path $root "Source\DecryptionJson.cs"),
    (Join-Path $root "Source\DecryptionRegistry.cs"),
    (Join-Path $root "Source\DecryptionStore.cs"),
    (Join-Path $root "Source\DeskRadiogram.cs"),
    (Join-Path $root "Source\IndicatorNotes.cs"),
    (Join-Path $root "Source\DeskWorkflow.cs"),
    (Join-Path $root "Source\Funkraum\DeskSetup.cs"),
    (Join-Path $root "Source\Funkraum\MachineSetup.cs"),
    (Join-Path $root "Source\Funkraum\PairGuide.cs"),
    (Join-Path $root "Source\Funkraum\ManualReception.cs"),
    (Join-Path $root "Source\NavalBook.cs"),
    (Join-Path $root "Source\NavalSchedule.cs"),
    (Join-Path $root "Source\Transmission.cs"),
    (Join-Path $root "Source\Heading.cs"),
    (Join-Path $root "Source\NavalIndicator.cs"),
    (Join-Path $root "Source\Radiotelegraph.cs"),
    (Join-Path $root "Source\EnigmaCipherEngine.cs"),
    (Join-Path $root "Source\DailyKeySchedule.cs"),
    (Join-Path $root "Source\MessagePreprocessor.cs"),
    (Join-Path $root "Source\PreprocessRules.cs"),
    (Join-Path $root "Source\EnigmaLog.cs"),
    (Join-Path $here "Stubs.cs"),
    (Join-Path $here "TestHarness.cs"),
    (Join-Path $here "SaveFileTests.cs"),
    (Join-Path $here "RegistryTests.cs"),
    (Join-Path $here "CipherTests.cs"),
    (Join-Path $root "Source\Funkraum\KeyEnvelope.cs"),
    (Join-Path $here "NavalScheduleTests.cs"),
    (Join-Path $here "DispatchTests.cs"),
    (Join-Path $here "KeyEnvelopeTests.cs"),
    (Join-Path $here "IndicatorNotesTests.cs"),
    (Join-Path $here "DeskWorkflowTests.cs")
)

try {
    & $mono $mcs -target:exe -langversion:7.2 -nowarn:1685 -out:$out $sources
    if ($LASTEXITCODE -ne 0) {
        Write-Error "compilation failed (exit $LASTEXITCODE)"
        exit 1
    }

    & $mono $out
    exit $LASTEXITCODE
}
finally {
    Remove-Item -LiteralPath $out -ErrorAction SilentlyContinue
}
