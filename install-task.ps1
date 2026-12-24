# AnyVpnAutoReset üçün Task Scheduler qurulumu (dev aləti, cari istifadəçi):
# - "Any VPN" qoşulanda (RasClient Event ID 20225) exe işə düşür.
# - Task yenidən qeydiyyatdan keçəndə (RegistrationTrigger) exe dərhal işə düşür.
# - Exe özü bağlantı kəsiləndə / Any VPN bağlananda dayanır.
# - Köhnə logon avtostart (HKCU Run) silinir.
# Qeyd: setup-də task BUILTIN\Users qrupu üçün qeydiyyatdan keçir; bu skript
# yalnız lokal test üçün task-ı cari istifadəçiyə bağlayır.

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe  = Join-Path $root 'AnyVpnAutoReset.exe'
if (-not (Test-Path $exe)) {
    throw "Əvvəlcə build.ps1 ilə exe yığın: $exe"
}

$taskName = 'AnyVpnAutoReset'
$user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name

$subscription = @'
<QueryList>
  <Query Id="0" Path="Application">
    <Select Path="Application">*[System[Provider[@Name='RasClient'] and (EventID=20225)]]</Select>
  </Query>
</QueryList>
'@

$userEsc = [System.Security.SecurityElement]::Escape($user)
$exeEsc  = [System.Security.SecurityElement]::Escape($exe)
$wdEsc   = [System.Security.SecurityElement]::Escape($root)
$subEsc  = [System.Security.SecurityElement]::Escape($subscription.Trim())

$xml = @"
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Starts AnyVpnAutoReset.exe automatically when Any VPN connects; exits when disconnected or closed.</Description>
  </RegistrationInfo>
  <Triggers>
    <RegistrationTrigger>
      <Enabled>true</Enabled>
    </RegistrationTrigger>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>$subEsc</Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>$userEsc</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>$exeEsc</Command>
      <WorkingDirectory>$wdEsc</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"@

$xmlPath = Join-Path $env:TEMP 'AnyVpnAutoReset.task.xml'
Set-Content -LiteralPath $xmlPath -Value $xml -Encoding Unicode

& schtasks.exe /Create /TN $taskName /XML $xmlPath /F | Out-Host
$code = $LASTEXITCODE
Remove-Item -LiteralPath $xmlPath -Force -ErrorAction SilentlyContinue
if ($code -ne 0) {
    throw "schtasks /Create alınmadı (exit $code)"
}

# Köhnə logon avtostart-ı sil
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AnyVpnAutoReset' -ErrorAction SilentlyContinue

$task = Get-ScheduledTask -TaskName $taskName
"Task: $($task.TaskName)  State=$($task.State)"
"Trigger: $($task.Triggers[0].CimClass.CimClassName)  Enabled=$($task.Triggers[0].Enabled)"
"Action: $($task.Actions[0].Execute)"
"Principal: $($task.Principal.UserId)  LogonType=$($task.Principal.LogonType)"
