# Any VPN Auto Reset

Any VPN (Microsoft Store, `AnywaySoftInc.AnyVPN`) tətbiqindəki **"0:xx left - click to reset"**
düyməsini avtomatik basan kiçik Windows tray proqramı. Yalnız VPN bağlantısı aktiv olanda işləyir.

- **Installer:** [`dist/AnyVpnAutoReset_Setup.exe`](dist/AnyVpnAutoReset_Setup.exe)
- **Versiya:** 1.2.0
- **Tələblər:** 64-bit Windows 10 (build 18362+) / Windows 11, .NET Framework 4.x (Windows ilə gəlir),
  Microsoft Store-dan Any VPN (`AnywaySoftInc.AnyVPN`) quraşdırılmış olmalıdır
- **Müəllif:** Amin İsmayılov (`M2026201206`, `M656a2`)

## Nə edir?

- **Avtomatik başlayır:**
  - Any VPN uğurla qoşulanda (`Application` logunda `RasClient` Event ID **20225**) Windows Task
    Scheduler `AnyVpnAutoReset` task-ı proqramı işə salır.
  - Setup task-ı qeydiyyatdan keçirən kimi (**RegistrationTrigger**) proqramı dərhal işə salır.
    Buna görə **Any VPN quraşdırma zamanı artıq qoşulubsa belə**, proqram dərhal işləməyə başlayır;
    yenidən qoşulmağı gözləmək lazım deyil.
- **Düymənin basılması:** Any VPN pəncərəsindəki `KeepFreeAliveButton` düyməsi UI Automation ilə
  tapılır və sayğac **20 saniyəyə** düşəndə `InvokePattern` ilə basılır. Pəncərə **minimized** olanda
  da işləyir (CoreWindow HWND birbaşa tapılır, `IsOffscreen` düyməni bloklamır).
- Sayğac yenidən `1:00`-a qalxır; heç bir əl işi lazım olmur.
- **VPN bağlantısının təyini:**
  - Adında və ya təsvirində `Any VPN` olan aktiv (`Up`) şəbəkə interfeysi varsa, VPN bağlıdır.
  - Ehtiyat: `VpnGui` prosesi işləyirsə və PPP tipli aktiv interfeys varsa (PPPoE internet
    bağlantısı deyil), VPN bağlıdır.
  - Ehtiyat: reset düyməsinin mətni görünürsə (`... left - click to reset`), VPN bağlıdır.
  - Bu ehtiyat yollar başqa PC-də interfeys adı gözlənilmədən fərqli olsa belə işləməyi təmin edir.
- **Avtomatik dayanır:** VPN bağlantısı kəsiləndə (`Any VPN` interfeysi `Up` olmayanda) və ya Any VPN
  bağlananda ~10 saniyə sonra proqram özü çıxır; tray ikonu da yox olur.
- VPN bağlı deyilsə exe işləmir; Windows açılanda avtostart (Run açarı) yoxdur.

## Quraşdırma (setup .exe)

Repo-dakı hazır installer: `dist\AnyVpnAutoReset_Setup.exe` (release səhifəsindən də yükləmək olar).

1. `AnyVpnAutoReset_Setup.exe`-ni işə salın.
2. UAC sorğusunda **Yes** seçin (task və `Program Files` altına yazmaq üçün admin lazımdır).
3. Təklif olunan qovluğu (`C:\Program Files\Any VPN Auto Reset`) qəbul edin və ya başqa yer seçin.
4. Setup proqramı, ikonu, `README.txt`-ni quraşdırır; `AnyVpnAutoReset` task-ını **bütün istifadəçilər
   üçün** (`BUILTIN\Users`) yaradır və Start menyusuna **Any VPN Auto Reset** qısayolunu əlavə edir.
5. Task qeydiyyatdan keçən kimi proqram işə düşür. Any VPN qoşulubsa, dərhal reset düyməsini izləməyə
   başlayır; qoşulu deyilsə ~10 saniyə sonra özü çıxır və növbəti qoşulmada `20225` hadisəsi ilə
   yenidən başlayır.

Qeydlər:

- UAC-ı hansı hesabın təsdiqlədiyindən asılı olmayaraq task **qoşulmuş istifadəçi sessiyasında**
  işləyir: task-ın principal-ı `GroupId = S-1-5-32-545` (`BUILTIN\Users`), `LeastPrivilege`-dir.
  Bu, v1.1.0-dakı əsas problem idi (task UAC-ı təsdiqləyən admin hesabına bağlanırdı və standart
  istifadəçi VPN qoşanda işləmirdi).
- Əgər proqram nədənsə dərhal işə düşmədisə: Any VPN bağlantısını bir dəfə kəsib yenidən qoşun və ya
  Start menyusundan **Any VPN Auto Reset** qısayolunu açın.
- Səssiz quraşdırma: `AnyVpnAutoReset_Setup.exe /S` (yenə də UAC tələb edir).
  Konkret qovluq: `/D="D:\Apps\Any VPN Auto Reset"`.
- **Silmək:** Windows `Settings > Apps > Installed apps > Any VPN Auto Reset > Uninstall` (və ya
  quraşdırma qovluğundakı `Uninstall.exe`). Uninstaller proqramı, Start menyu qısayolunu, `_pusa`
  fayllarını və `AnyVpnAutoReset` task-ını silir.
- Jurnal (`%LOCALAPPDATA%\AnyVpnAutoReset\auto-reset.log`) uninstall-dan sonra da qalır; istəsəniz əl
  ilə silə bilərsiniz.
- Setup imzalanmayıb (PUSA stub): başqa PC-də SmartScreen çıxarsa **More info → Run anyway**; internetdən
  yüklənibsə faylın `Properties → Unblock` edin. Setup-un `Properties → Details` hissəsində PUSA stub-u
  olduğu üçün `PickUsSomeApp Setup` görünə bilər - normaldır.

### Task-ın quruluşu

- `Triggers`:
  - `RegistrationTrigger` — task setup tərəfindən qeydiyyatdan keçirilən/yenilənən kimi proqramı işə salır.
  - `EventTrigger` — `Application` logu, `RasClient` Event ID `20225` (XPath-də bağlantı adı filtri yoxdur;
    proqram özü yoxlayır ki, aktiv bağlantı Any VPN-dir).
- `Principal`: `GroupId=S-1-5-32-545` (`BUILTIN\Users`), `RunLevel=LeastPrivilege`. `LogonType` XML-də
  göstərilmir; `GroupId` ilə birlikdə Task Scheduler onu `Group` (interaktiv istifadəçi sessiyası) kimi
  qəbul edir. Task hansı hesabın UAC-ı təsdiqlədiyindən asılı deyil.
- `Action`: `<qovluq>\AnyVpnAutoReset.exe` (quraşdırma qovluğuna uyğun yenilənir).
- `MultipleInstancesPolicy=IgnoreNew`, `ExecutionTimeLimit=PT0S` (limitsiz).

## Diaqnostika (başqa PC-də işləmirsə)

Proqram hər başlamada və vəziyyət dəyişəndə jurnala yazır. Əvvəlcə bu fayla baxın:

```powershell
Get-Content "$env:LOCALAPPDATA\AnyVpnAutoReset\auto-reset.log" -Tail 60
```

Jurnal yoxdursa, deməli proqram heç başlamayıb — task-ı və setup jurnalını yoxlayın:

```powershell
Get-ScheduledTask -TaskName AnyVpnAutoReset | Format-List TaskName, State
(Get-ScheduledTask -TaskName AnyVpnAutoReset).Principal | Format-List UserId, GroupId, LogonType, RunLevel
(Get-ScheduledTask -TaskName AnyVpnAutoReset).Triggers | Format-List
Get-ScheduledTaskInfo -TaskName AnyVpnAutoReset | Format-List LastRunTime, LastTaskResult, NumberOfMissedRuns
Export-ScheduledTask -TaskName AnyVpnAutoReset
Get-Content "$env:TEMP\PUSA_Setup.log" -Tail 80
```

Digər faydalı yoxlamalar (VPN qoşulu olanda):

```powershell
Get-AppxPackage -Name '*AnyVPN*' | Select-Object Name, Version, Status, InstallLocation
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='RasClient'; Id=20225} -MaxEvents 3 |
  Format-List TimeCreated, Message
Get-NetAdapter -IncludeHidden | Where-Object Status -eq 'Up' | Format-Table Name, InterfaceDescription, Status
winver
```

Jurnal nümunəsi (v1.2.0):

```
2026-12-24 11:27:16  === AnyVpnAutoReset başladı (PID 3780, istifadəçi Amin, Microsoft Windows NT 6.2.9200.0, sessiya 1) ===
2026-12-24 11:27:16  Exe: C:\Program Files\Any VPN Auto Reset\AnyVpnAutoReset.exe
2026-12-24 11:27:17  VPN bağlantısı yoxdur [aktiv interfeyslər: Wi-Fi [Intel(R) Wireless-AC 9462]=Wireless80211, ...]
2026-12-24 11:27:27  === VPN bağlantısı kəsildi - proqram dayandırılır ===
2026-12-24 11:27:27  === AnyVpnAutoReset dayandı ===
```

VPN qoşulu olanda jurnalda `Any VPN pəncərəsi tapıldı: HWND=0x... PID=... başlıq="Any VPN"`,
`VPN bağlantısı aktivdir (...)` və `RESET (0:20 left - click to reset)` kimi sətirlər olur.

Nəyi göndərmək lazımdır: yuxarıdakı jurnalın son 60 sətri, `Export-ScheduledTask` çıxışı,
`Get-ScheduledTaskInfo`, `%TEMP%\PUSA_Setup.log`-un son sətirləri, Windows versiyası (`winver`) və
`Get-AppxPackage -Name '*AnyVPN*'` çıxışı.

## Tray idarəetməsi

VPN bağlı olanda sistem tepsisində (system tray) **yaşıl dairə + ağ quş** ikonu görünür.

- İkonun üzərinə gələndə: status (məs. `İzlənir: 0:xx left - click to reset` və ya son reset vaxtı)
- Sağ klik:
  - status sətri
  - `Son reset: HH:mm:ss`
  - `Jurnalı aç` — `%LOCALAPPDATA%\AnyVpnAutoReset\auto-reset.log`
  - `Çıxış` — proqramı dayandırır (növbəti qoşulmada yenidən başlayır)
- İkona iki dəfə klikləmək jurnalı açır.

## Task-ı əl ilə idarə etmək

```powershell
Start-ScheduledTask -TaskName AnyVpnAutoReset
Get-ScheduledTask -TaskName AnyVpnAutoReset | Get-ScheduledTaskInfo
Stop-ScheduledTask -TaskName AnyVpnAutoReset   # və ya tray → Çıxış
```

Qeyd: task setup tərəfindən admin hüququ ilə yaradıldığı üçün `Start-ScheduledTask` /
`Stop-ScheduledTask` adi (admin olmayan) PowerShell-də `Access is denied` verə bilər; bu əmrləri
**admin PowerShell**-də işlədin. Adi istifadəçi üçün əsas idarəetmə yolu tray menyusudur
(`Çıxış`) və proqramı əl ilə başlamaq üçün Start menyu qısayoludur.

## Layihə strukturu

```
D:\anyvpn-auto-reset\
  AnyVpnAutoReset.cs           mənbə kodu (C# 5, .NET Framework 4.x)
  AnyVpnAutoReset.exe          hazır tray proqramı
  AnyVpnAutoReset.ico          proqram ikonu
  dist\
    AnyVpnAutoReset_Setup.exe  quraşdırma faylı (PUSA setup)
  tools\
    make_anyvpn_setup.rs       PUSA setup builder example
  build.ps1                    exe-ni yığır (`csc.exe`, UTF-8 mənbə)
  build-setup.ps1              PUSA ilə setup yığır
  install-task.ps1             dev helper: task-ı cari istifadəçi üçün qeydiyyatdan keçirir
  README.md                    bu təlimat
```

## Mənbədən yığma

```powershell
# 1) C# exe-ni yığmaq (Framework64 csc.exe, /codepage:65001)
powershell -NoProfile -ExecutionPolicy Bypass -File D:\anyvpn-auto-reset\build.ps1

# 2) PUSA ilə setup .exe yığmaq
#    PUSA repo-su lazımdır: https://github.com/Amin2414/PUSA (>= 0.3.32)
#    default yol D:\pusa-rs; başqa yol üçün -PusaRoot verin
powershell -NoProfile -ExecutionPolicy Bypass -File D:\anyvpn-auto-reset\build-setup.ps1
```

`build-setup.ps1` əvvəlcədən yığılmış `AnyVpnAutoReset.exe`-ni götürür (`-RebuildApp` ilə yenidən
yığır), `tools\make_anyvpn_setup.rs`-i PUSA-nın `examples` qovluğuna köçürür və
`cargo run --release --example make_anyvpn_setup -- <exe> <setup>` ilə
`dist\AnyVpnAutoReset_Setup.exe` yaradır. Setup-un öz jurnalı: `%TEMP%\PUSA_Setup.log`.

Qeyd: PUSA-nın işçi qovluğunda commit olunmamış dəyişikliklər varsa və kompilyasiya alınmırsa,
`-PusaRoot` ilə təmiz PUSA 0.3.32 checkout/worktree göstərin (məs. `git worktree add <yol> 04eaede`).

## Niyə binary patch deyil?

Any VPN UWP (.NET Native) tətbiqidir və `C:\Program Files\WindowsApps\...` altında imzalı paket kimi
qorunur. `VpnGui.dll`-i dəyişmək paket imzasını pozur, tətbiq işə düşmür / Store yeniləmələri ilə
konflikt yaradır. Ona görə də düymə UI Automation ilə proqramın özü tərəfindən basılır - təhlükəsiz və
yeniləmələrə davamlı üsuldur.
