# AnyVpnAutoReset.exe-ni .NET Framework-in daxili C# kompilyatoru ilə yığır.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'AnyVpnAutoReset.cs'
$out  = Join-Path $root 'AnyVpnAutoReset.exe'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path $csc)) {
    throw "csc.exe tapılmadı: $csc"
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$refs = @(
    'System.dll',
    'System.Core.dll',
    'System.Drawing.dll',
    'System.Windows.Forms.dll',
    [System.Windows.Automation.AutomationElement].Assembly.Location,
    [System.Windows.Automation.AutomationPattern].Assembly.Location
)

$windowsBase = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll'
if (Test-Path $windowsBase) { $refs += $windowsBase }

$argsList = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/codepage:65001', "/out:$out")
foreach ($r in $refs) {
    $argsList += "/r:$r"
}
$argsList += $src

& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Kompilyasiya alınmadı (exit $LASTEXITCODE)"
}

Get-Item $out | Select-Object FullName, Length, LastWriteTime | Format-List
