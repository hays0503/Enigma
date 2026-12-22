# Regenerates the golden ciphertexts used by Tests/CipherTests.cs (Golden array).
#
#   powershell -ExecutionPolicy Bypass -File Tests\Golden\make-golden.ps1
#   powershell -ExecutionPolicy Bypass -File Tests\Golden\make-golden.ps1 -Commits 0714129,8398154
#
# For each commit the cipher sources (EnigmaCipherEngine, MessagePreprocessor,
# PreprocessRules, DailyKeySchedule) are taken from git, compiled with
# GoldenGen.cs in a temporary folder and run; the "new GoldenMessage(...)" lines
# are printed to the console for pasting into CipherTests.cs. Nothing is written
# inside the mod folder. Same toolchain as run-tests.ps1 (ENIGMA_MONO / ENIGMA_MCS).
param(
    # 0714129: first daily-key release; 8398154: last release before umlauts were
    # spelled out and Gamma/thin c were limited to July 1943.
    [string[]]$Commits = @("0714129", "8398154")
)
$ErrorActionPreference = "Stop"

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)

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

$files = @("EnigmaCipherEngine", "MessagePreprocessor", "PreprocessRules", "DailyKeySchedule")
$work = Join-Path ([IO.Path]::GetTempPath()) ("enigma-golden-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)

# git writes UTF-8, while PowerShell 5.1 would decode its output with the console
# code page and garble the umlaut literals in the sources: read it directly.
function Read-GitBlob([string]$spec) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = "git"
    $info.Arguments = "-C `"$root`" show `"$spec`""
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.StandardOutputEncoding = $utf8
    $process = [System.Diagnostics.Process]::Start($info)
    $text = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "git show failed for $spec" }
    return $text
}

try {
    foreach ($commit in $Commits) {
        $dir = Join-Path $work $commit
        New-Item -ItemType Directory -Path $dir | Out-Null
        $sources = @((Join-Path $here "GoldenGen.cs"))
        foreach ($name in $files) {
            $text = Read-GitBlob "${commit}:Source/$name.cs"
            $path = Join-Path $dir "$name.cs"
            [IO.File]::WriteAllText($path, $text, $utf8)
            $sources += $path
        }
        $exe = Join-Path $dir "golden.exe"
        & $mono $mcs -target:exe -langversion:7.2 -codepage:utf8 -nowarn:1685,0649,0414 -out:$exe $sources | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Error "compilation failed for $commit"; exit 1 }
        & $mono $exe $commit
        if ($LASTEXITCODE -ne 0) { Write-Error "generator failed for $commit"; exit 1 }
    }
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
