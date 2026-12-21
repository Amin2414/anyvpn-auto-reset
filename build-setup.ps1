# AnyVpnAutoReset.cs -> AnyVpnAutoReset.exe -> dist\AnyVpnAutoReset_Setup.exe
# Setup PUSA-nun (https://github.com/Amin2414/PUSA) native setup builder-i ile yigilir.
param(
    [string]$PusaRoot = 'D:\pusa-rs',
    [switch]$RebuildApp
)

$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe   = Join-Path $root 'AnyVpnAutoReset.exe'
$dist  = Join-Path $root 'dist'
$setup = Join-Path $dist 'AnyVpnAutoReset_Setup.exe'

if ($RebuildApp -or -not (Test-Path $exe)) {
    & (Join-Path $root 'build.ps1')
}

if (-not (Test-Path $exe)) {
    throw "Exe tapilmadi: $exe"
}

if (-not (Test-Path (Join-Path $PusaRoot 'Cargo.toml'))) {
    throw "PUSA repo tapilmadi: $PusaRoot (https://github.com/Amin2414/PUSA)"
}

$exampleSrc = Join-Path $root 'tools\make_anyvpn_setup.rs'
$exampleDst = Join-Path $PusaRoot 'examples\make_anyvpn_setup.rs'
if (-not (Test-Path $exampleSrc)) {
    throw "PUSA example tapilmadi: $exampleSrc"
}
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $exampleDst) | Out-Null
Copy-Item -LiteralPath $exampleSrc -Destination $exampleDst -Force

if (-not (Test-Path $dist)) {
    New-Item -ItemType Directory -Path $dist | Out-Null
}

Push-Location $PusaRoot
try {
    & cargo run --release --example make_anyvpn_setup -- $exe $setup
    if ($LASTEXITCODE -ne 0) {
        throw "PUSA setup yigilmadi (exit $LASTEXITCODE)"
    }
}
finally {
    Pop-Location
}

if (-not (Test-Path $setup)) {
    throw "Setup yaradilmadi: $setup"
}

Get-Item $setup | Select-Object FullName, Length, LastWriteTime | Format-List
