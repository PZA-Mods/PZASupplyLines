# PZA's Supply Lines for Meitou: build the code mod and stage its install folder. Author: PZA. Licence: GPLv3 or later.
#
#   .\build.ps1            build Release against the engine submodule (engine\, the group's MeitouClientSandbox), stage out\PZASupplyLines\
#                          (SupplyLines.Meitou.dll, PZA.SupplyLines.Core.dll, SupplyLines.Net.dll, meitou.json, PZASupplyLines.mod)
#   .\build.ps1 -Check     also run the test suite (SupplyLines.Tests; the 300-place timing test is left out: it is flaky on a busy machine)
#   .\build.ps1 -Fuzz      also run the fuzz harness (tests\fuzz)
#   -MeitouDir <dir>       accepted for the release tool; the mod compiles against the engine source, so it is not used to compile.
#                          The release tool checks the staged DLL binds on every unpacked Meitou release instead (refcheck).
#
# It installs nothing. out\ is git-ignored.
param(
    [switch]$Check,
    [switch]$Fuzz,
    [string]$MeitouDir = "",
    [string]$NetMeitouDir = "",
    [string]$RunOn = ""
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$proj = Join-Path $root "SupplyLines.Meitou\SupplyLines.Meitou.csproj"

& dotnet build $proj -c Release -nologo "-p:ApiCompatValidateAssemblies=false"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
# the multiplayer part (SupplyLines.Net.dll), built against a 0.27.1 nightly: see SupplyLines.Net\SupplyLines.Net.csproj
$netArgs = @("build", (Join-Path $root "SupplyLines.Net\SupplyLines.Net.csproj"), "-c", "Release", "-nologo")
if ($NetMeitouDir) {
    $nd = [System.IO.Path]::GetFullPath($NetMeitouDir).TrimEnd('\', '/') + "\"
    $netArgs += "-p:MeitouNetDir=$nd"
}
& dotnet @netArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet build of SupplyLines.Net failed ($LASTEXITCODE)" }

$bin = Join-Path $root "SupplyLines.Meitou\bin\Release\net11.0"
$stage = Join-Path $here "out\PZASupplyLines"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
foreach ($f in "SupplyLines.Meitou.dll", "PZA.SupplyLines.Core.dll") { Copy-Item (Join-Path $bin $f) $stage -Force }
Copy-Item (Join-Path $root "SupplyLines.Net\bin\Release\net11.0\SupplyLines.Net.dll") $stage -Force
Copy-Item (Join-Path $root "SupplyLines.Meitou\meitou.json") $stage -Force

# the data mod Meitou lists the folder by: an FCS mod file with no records, author PZA (same layout as PZA's other Meitou mods)
function Write-FcsString([System.IO.BinaryWriter]$w, [string]$s) {
    $b = [System.Text.Encoding]::ASCII.GetBytes($s); $w.Write([int]$b.Length); $w.Write($b)
}
$fs = [System.IO.File]::Create((Join-Path $stage "PZASupplyLines.mod"))
$w = New-Object System.IO.BinaryWriter($fs)
try {
    $w.Write([int]16); $w.Write([int]1)
    Write-FcsString $w "PZA"
    Write-FcsString $w "PZA's Supply Lines for Meitou (code mod pza.supplylines): goods, caravans and prices between the towns. Holds no records. GPLv3."
    Write-FcsString $w ""; Write-FcsString $w ""
    $w.Write([int]0); $w.Write([int]0)
} finally { $w.Close() }

Write-Host "staged $stage :"
Get-ChildItem $stage -Recurse -File | ForEach-Object { Write-Host ("  {0,-28} {1,8} bytes" -f $_.FullName.Substring($stage.Length + 1), $_.Length) }

if ($Check) {
    & dotnet test (Join-Path $root "SupplyLines.Tests") -c Release -nologo "-p:ApiCompatValidateAssemblies=false" --filter "FullyQualifiedName!~Hourly_step_on_300_places"
    if ($LASTEXITCODE -ne 0) { throw "tests failed ($LASTEXITCODE)" }
}
if ($Fuzz) {
    & dotnet run --project (Join-Path $root "tests\fuzz") -c Release
    if ($LASTEXITCODE -ne 0) { throw "fuzz failed ($LASTEXITCODE)" }
}
