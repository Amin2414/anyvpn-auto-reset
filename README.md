# Any VPN Auto Reset

Any VPN (Microsoft Store, `AnywaySoftInc.AnyVPN`) tətbiqindəki **"0:xx left - click to reset"**
düyməsini avtomatik basan kiçik Windows tray proqramı. Yalnız VPN bağlantısı aktiv olanda işləyir.

- **Installer:** [`dist/AnyVpnAutoReset_Setup.exe`](dist/AnyVpnAutoReset_Setup.exe)
- **Tələblər:** 64-bit Windows 10/11, .NET Framework 4.x (Windows ilə gəlir), Any VPN tətbiqi
- **Müəllif:** Amin İsmayılov (`M2026201206`, `M656a2`)

## Nə edir?

- **Avtomatik başlayır:** "Any VPN" uğurla qoşulanda Windows Task Scheduler
  `RasClient` Event ID **20225** (`Any VPN`) hadisəsi ilə exe-ni işə salır.
- Any VPN pəncərəsindəki `KeepFreeAliveButton` düyməsini UI Automation ilə tapır.
- Sayğac **20 saniyəyə** düşəndə düyməni proqramın özü üçün "klikləyir" (siçan hərlənmir, pəncərə ön plana çıxmır).
- Sayğac yenidən `1:00`-a qalxır; heç bir əl işi lazım olmur.
- Pəncərə **minimized** olanda da işləyir (CoreWindow HWND birbaşa tapılır).
- **Avtomatik dayanır:** VPN bağlantısı kəsiləndə (`Any VPN` şəbəkə interfeysi "Up" olmayanda)
  və ya Any VPN bağlananda ~10 saniyə sonra özü çıxır. Trey ikonu da yox olur.
- VPN bağlı deyilsə exe işləmir; Windows açılanda avtostart yoxdur.

## Quraşdırma (setup .exe)

Repo-dakı hazır installer:

```
dist\AnyVpnAutoReset_Setup.exe
```

Addımlar:

1. `AnyVpnAutoReset_Setup.exe`-ni işə salın.
2. UAC sorğusunda **Yes** seçin (task və `Program Files` altına yazmaq üçün admin lazımdır).
3. Təklif olunan qovluğu (`C:\Program Files\Any VPN Auto Reset`) qəbul edin və ya başqa yer seçin.
4. Setup proqramı, ikonu, `README.txt`-ni quraşdırır; `\AnyVpnAutoReset` scheduled task-ını yaradır
   və Start menyusuna **Any VPN Auto Reset** qısayolu əlavə edir.
5. Any VPN qoşulduqda proqram avtomatik işə düşür.

Qeydlər:

- **Əgər quraşdırma zamanı Any VPN artıq qoşulubsa**, həmin an üçün yeni `20225` hadisəsi yaranmır.
  Bu halda VPN bağlantısını bir dəfə kəsib yenidən qoşun və ya Start menyusundan
  **Any VPN Auto Reset** qısayolunu açın. Sonrakı bütün qoşulmalarda avtomatik başlayacaq.
- Səssiz quraşdırma: `AnyVpnAutoReset_Setup.exe /S` (yenə də UAC tələb edir).
  Konkret qovluq: `/D="D:\Apps\Any VPN Auto Reset"`. Səssiz rejimdə default qovluq
  `C:\Program Files\Any VPN Auto Reset`-dir.
- **Silmək:** Windows `Settings > Apps > Installed apps > Any VPN Auto Reset > Uninstall`
  (və ya quraşdırma qovluğundakı `Uninstall.exe`). Uninstaller proqramı, Start menyu qısayolunu,
  `_pusa` fayllarını və `AnyVpnAutoReset` scheduled task-ını silir.
- Jurnal (`%LOCALAPPDATA%\AnyVpnAutoReset\auto-reset.log`) uninstall-dan sonra da qalır;
  istəsəniz əl ilə silə bilərsiniz.
- Setup imzalanmayıb (PUSA stub): başqa PC-də SmartScreen çıxarsa **More info → Run anyway**;
  internetdən yüklənibsə faylın `Properties → Unblock` edin.
- Setup-un `Properties → Details` hissəsində PUSA stub-u olduğu üçün `PickUsSomeApp Setup`
  görünə bilər — normaldır.

### Setup-un tərkibi

- `AnyVpnAutoReset.exe` — tray proqramı
- `AnyVpnAutoReset.ico` — qısayol və Apps & features ikonu
- `README.txt` — istifadəçi təlimatı
- `_pusa\tasks\AnyVpnAutoReset.xml` — Task Scheduler task-ı:
  - Trigger: `Application` log → `RasClient` Event ID `20225` → `EventData` içində `Any VPN`
  - Action: `<qovluq>\AnyVpnAutoReset.exe` (quraşdırma qovluğuna uyğun yenilənir)
  - Interactive, ən aşağı icazələrlə (`LeastPrivilege`)
  - Task XML-də istifadəçi SID-i yoxdur; Windows onu quraşdıran istifadəçiyə bağlayır,
    ona görə başqa PC-də işləyir.

## Task-ı əl ilə idarə etmək

```powershell
Start-ScheduledTask -TaskName AnyVpnAutoReset
Get-ScheduledTask -TaskName AnyVpnAutoReset | Get-ScheduledTaskInfo
Stop-ScheduledTask -TaskName AnyVpnAutoReset   # və ya tray → Çıxış
```

## Tray idarəetməsi

VPN bağlı olanda sistem tepsisində (system tray) **yaşıl dairə + ağ quş** ikonu görünür.

- İkonun üzərinə gələndə: son reset vaxtı
- Sağ klik:
  - `İzlənir: 0:xx left - click to reset` / status
  - `Son reset: HH:mm:ss`
  - `Jurnalı aç` — `%LOCALAPPDATA%\AnyVpnAutoReset\auto-reset.log`
  - `Çıxış` — proqramı dayandır (növbəti qoşulmada yenidən başlayacaq)
- İkona iki dəfə klikləmək jurnalı açır.

## Jurnal

`%LOCALAPPDATA%\AnyVpnAutoReset\auto-reset.log`

Nümunə:

```
2026-12-21 11:38:57  === AnyVpnAutoReset basladi (PID 13284) ===
2026-12-21 11:38:57  VPN baglantisi aktivdir
2026-12-21 11:38:57  UI aktivdir - reset düyməsi izlənir
2026-12-21 11:39:18  RESET  (0:19 left - click to reset)
2026-12-21 11:40:00  VPN baglantisi yoxdur
2026-12-21 11:40:10  === VPN baglantisi kəsildi - proqram dayandırılır ===
2026-12-21 11:40:10  === AnyVpnAutoReset dayandı ===
```

## Layihə strukturu

```
D:\anyvpn-auto-reset\
  AnyVpnAutoReset.cs           mənbə kodu
  AnyVpnAutoReset.exe          hazır tray proqramı
  AnyVpnAutoReset.ico          proqram ikonu
  dist\
    AnyVpnAutoReset_Setup.exe  başqa PC-lər üçün setup
  tools\
    make_anyvpn_setup.rs       PUSA setup builder example
  build.ps1                    exe-ni yığma skripti (csc.exe)
  build-setup.ps1              PUSA ilə setup yığma skripti
  install-task.ps1             Task Scheduler task-ını yaratma/yeniləmə skripti
  README.md                    bu təlimat
```

## Mənbədən yığma

```powershell
# 1) C# exe-ni yığmaq
powershell -NoProfile -ExecutionPolicy Bypass -File D:\anyvpn-auto-reset\build.ps1

# 2) PUSA ilə setup .exe yığmaq
#    PUSA repo-si lazımdır: https://github.com/Amin2414/PUSA
#    (default yol D:\pusa-rs; başqa yol üçün -PusaRoot verin)
powershell -NoProfile -ExecutionPolicy Bypass -File D:\anyvpn-auto-reset\build-setup.ps1

# 3) Task-ı yalnız skriptlə yeniləmək (dev/test; task-ı D:\anyvpn-auto-reset\AnyVpnAutoReset.exe-yə yönləndirir)
powershell -NoProfile -ExecutionPolicy Bypass -File D:\anyvpn-auto-reset\install-task.ps1
```

`build-setup.ps1` əvvəlcədən yığılmış `AnyVpnAutoReset.exe`-ni götürür, `tools\make_anyvpn_setup.rs`-i
PUSA-nın `examples` qovluğuna köçürür və `cargo run --release --example make_anyvpn_setup` ilə
`dist\AnyVpnAutoReset_Setup.exe` yaradır. Setup-un öz jurnalı: `%TEMP%\PUSA_Setup.log`.

## Niyə binary patch deyil?

Any VPN UWP (.NET Native) tətbiqidir və `C:\Program Files\WindowsApps\...` altında
imzalı paket kimi qorunur. `VpnGui.dll`-i dəyişmək paket imzasını pozur və tətbiq
işə düşmür / Store yeniləmələri ilə konflikt yaradır. Ona görə də düymə UI Automation
ilə proqramın özü tərəfindən basılır — təhlükəsiz və yeniləmələrə davamlı üsul.
