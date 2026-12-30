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
$shabby = Join-Path $here "shabby"                          # worn textures (tools\shabby\make_shabby.py), git-ignored; a test build only
if (Test-Path $shabby) { Copy-Item $shabby $stage -Recurse -Force }

# the data mod Meitou lists the folder by (FCS mod file type 16, author PZA): one record since 0.13.0, the stolen route the Shinobi Thieves
# sell. A MAP_ITEM without towns, in no vendor list: the code mod puts it on the shelves and reads it. Its looks are the game's own map item.
function Write-FcsString([System.IO.BinaryWriter]$w, [string]$s) {
    $b = [System.Text.Encoding]::UTF8.GetBytes($s); $w.Write([int]$b.Length); $w.Write($b)
}
function Write-FcsTable([System.IO.BinaryWriter]$w, $table, [scriptblock]$value) {
    $w.Write([int]$table.Count); foreach ($k in $table.Keys) { Write-FcsString $w $k; & $value $table[$k] }
}
$fs = [System.IO.File]::Create((Join-Path $stage "PZASupplyLines.mod"))
$w = New-Object System.IO.BinaryWriter($fs)
try {
    $w.Write([int]16); $w.Write([int]2)
    Write-FcsString $w "PZA"
    Write-FcsString $w "PZA's Supply Lines for Meitou (code mod pza.supplylines): goods, caravans and prices between the towns. Holds one item, the stolen caravan route. GPLv3."
    Write-FcsString $w "gamedata.base,rebirth.mod"; Write-FcsString $w ""
    $w.Write([int]2); $w.Write([int]1)                          # next id, records
    $w.Write([int]0); $w.Write([int]102); $w.Write([int]1)      # record: size (unread), type MAP_ITEM, id
    Write-FcsString $w "Stolen Caravan Route"; Write-FcsString $w "1-PZASupplyLines.mod"
    $w.Write([uint32]0x10)                                    # a new record, saved once
    Write-FcsTable $w ([ordered]@{ "artifact" = 0; "auto icon image" = 0; "has collision" = 1; "trade item" = 0 }) { param($v) $w.Write([byte]$v) }
    Write-FcsTable $w ([ordered]@{ "charges" = 1; "icon offset H" = 0; "icon offset pitch" = 90; "icon offset roll" = 0; "icon offset V" = 0;
        "icon offset yaw" = 90; "icon zoom" = 2; "profitability" = 0.2; "quality" = 1; "weight kg" = 0 }) { param($v) $w.Write([single]$v) }
    Write-FcsTable $w ([ordered]@{ "inventory footprint height" = 2; "inventory footprint width" = 2; "inventory sound" = 2; "stackable" = 1;
        "unlock count" = 1; "value" = 3000 }) { param($v) $w.Write([int]$v) }
    $w.Write([int]0); $w.Write([int]0)                          # vec3, vec4
    Write-FcsTable $w ([ordered]@{ "description" = "The road, the day and the guard rota of a caravan far too rich to travel quietly, copied out by a thief with a steady hand. Worth nothing once it arrives. Pick it up and its route is marked on your World Map (the paper is used up)." }) { param($v) Write-FcsString $w $v }
    Write-FcsTable $w ([ordered]@{ "ground mesh" = ""; "icon" = ".\data\items\icons\mapitem2.png"; "mesh" = ".\data\items\meshes\Item_Map.mesh";
        "physics file" = ".\data\items\meshes\Item_Generic.xml" }) { param($v) Write-FcsString $w $v }
    $w.Write([int]1); Write-FcsString $w "material"; $w.Write([int]1)
    Write-FcsString $w "45548-changes_otto.mod"; $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    $w.Write([int]0)                                            # instances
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
