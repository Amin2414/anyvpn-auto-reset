//! Build `AnyVpnAutoReset_Setup.exe` from the compiled `AnyVpnAutoReset.exe`
//! using PUSA's native setup builder (https://github.com/Amin2414/PUSA).
//!
//! `build-setup.ps1` copies this file into `<PUSA>\examples\make_anyvpn_setup.rs`
//! and runs:
//!
//! ```text
//! cargo run --release --example make_anyvpn_setup -- path\to\AnyVpnAutoReset.exe dist\AnyVpnAutoReset_Setup.exe
//! ```
//!
//! The setup installs the tray app, its icon and README, registers the
//! `AnyVpnAutoReset` scheduled task (RasClient Event ID 20225 for "Any VPN")
//! and creates a Start Menu shortcut. The uninstaller removes the task, the
//! shortcut and the install folder.

use std::fs;
use std::path::{Path, PathBuf};
use std::sync::Arc;

use pusa::capture::TaskInfo;
use pusa::core;
use pusa::setup::{self, SetupOptions, Shortcut};

const APP_NAME: &str = "Any VPN Auto Reset";
const VERSION: &str = "1.2.0";
const EXE_NAME: &str = "AnyVpnAutoReset.exe";
const ICON_NAME: &str = "AnyVpnAutoReset.ico";
const TASK_NAME: &str = "AnyVpnAutoReset";
const TASK_FILE: &str = "AnyVpnAutoReset.xml";

fn main() {
    let root = PathBuf::from(env!("CARGO_MANIFEST_DIR"));
    let mut args = std::env::args().skip(1);
    let default_dir = root
        .parent()
        .map(|p| p.join("anyvpn-auto-reset"))
        .unwrap_or_else(|| root.join("anyvpn-auto-reset"));
    let src = args
        .next()
        .map(PathBuf::from)
        .unwrap_or_else(|| default_dir.join(EXE_NAME));
    let out = args
        .next()
        .map(PathBuf::from)
        .unwrap_or_else(|| default_dir.join("dist").join("AnyVpnAutoReset_Setup.exe"));

    if let Err(e) = run(&root, &src, &out) {
        eprintln!("error: {e}");
        std::process::exit(1);
    }
}

fn task_xml(default_install_dir: &str) -> String {
    let exe = format!(
        "{}\\{}",
        default_install_dir.trim_end_matches(['\\', '/']),
        EXE_NAME
    );
    let subscription = "&lt;QueryList&gt;&lt;Query Id=\"0\" Path=\"Application\"&gt;\
&lt;Select Path=\"Application\"&gt;*[System[Provider[@Name='RasClient'] and (EventID=20225)]]&lt;/Select&gt;\
&lt;/Query&gt;&lt;/QueryList&gt;";
    // Triggers:
    // - RegistrationTrigger: when the setup (re)registers the task, start the
    //   app right away. This covers installing while Any VPN is already
    //   connected (no new 20225 event would fire otherwise).
    // - EventTrigger: RasClient EventID 20225 in the Application log. The name
    //   is NOT filtered in XPath on purpose; the app itself verifies whether
    //   Any VPN is the active connection, so a connection-name/localization
    //   difference on another PC cannot stop the trigger from firing.
    //
    // Principal: BUILTIN\Users group (S-1-5-32-545) with InteractiveToken
    // semantics (LogonType is implied by GroupId; specifying InteractiveToken
    // next to GroupId is rejected by Task Scheduler). The task therefore runs
    // in the session of whichever user is logged on, no matter which account
    // approved the UAC prompt during setup. PUSA's RegisterTask inherits the
    // group principal from the XML.
    //
    // Task Scheduler's RegisterTask gets this XML as a BSTR (UTF-16). A
    // declaration of encoding="UTF-8" makes COM reject it with "unable to
    // switch the encoding", so keep encoding="UTF-16" even though the staged
    // file itself is UTF-8 (PUSA reads it to a Rust String before COM).
    format!(
        r#"<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Starts AnyVpnAutoReset.exe when Any VPN connects or right after installation; the app exits when the VPN disconnects or closes.</Description>
  </RegistrationInfo>
  <Triggers>
    <RegistrationTrigger>
      <Enabled>true</Enabled>
    </RegistrationTrigger>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>{subscription}</Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <GroupId>S-1-5-32-545</GroupId>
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
      <Command>{exe}</Command>
      <WorkingDirectory>{default_install_dir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
"#,
        subscription = subscription,
        exe = exe,
        default_install_dir = default_install_dir.trim_end_matches(['\\', '/']),
    )
}

fn run(root: &Path, src: &Path, out: &Path) -> Result<(), String> {
    if !src.is_file() {
        return Err(format!(
            "compiled app not found: {}\nBuild AnyVpnAutoReset.cs first (build.ps1).",
            src.display()
        ));
    }

    let payload = root.join("work").join("anyvpn_setup").join("payload");
    let _ = fs::remove_dir_all(&payload);
    core::ensure_dir(&payload);

    fs::copy(src, payload.join(EXE_NAME))
        .map_err(|e| format!("cannot stage {}: {e}", src.display()))?;

    let icon_src = src
        .parent()
        .map(|p| p.join(ICON_NAME))
        .unwrap_or_else(|| PathBuf::from(ICON_NAME));
    let (icon_rel, icon_source) = if icon_src.is_file() {
        fs::copy(&icon_src, payload.join(ICON_NAME))
            .map_err(|e| format!("cannot stage {}: {e}", icon_src.display()))?;
        (Some(ICON_NAME.to_string()), Some(icon_src))
    } else {
        (None, None)
    };

    let default_dir = {
        let base = std::env::var("ProgramW6432")
            .or_else(|_| std::env::var("ProgramFiles"))
            .unwrap_or_else(|_| r"C:\Program Files".to_string());
        format!(
            "{}\\{}",
            base.trim_end_matches(['\\', '/']),
            APP_NAME
        )
    };

    let tasks_dir = payload.join("_pusa").join("tasks");
    core::ensure_dir(&tasks_dir);
    fs::write(tasks_dir.join(TASK_FILE), task_xml(&default_dir))
        .map_err(|e| format!("cannot write task XML: {e}"))?;

    let readme = "\
Any VPN Auto Reset\r\n\
==================\r\n\r\n\
Any VPN (Microsoft Store) tətbiqindəki \"0:xx left - click to reset\" düyməsini\r\n\
avtomatik basan tray proqramı. Yalnız VPN bağlantısı aktiv olanda işləyir.\r\n\r\n\
Necə işləyir?\r\n\
- \"Any VPN\" uğurla qoşulanda (RasClient Event ID 20225) Windows Task Scheduler\r\n\
  \"AnyVpnAutoReset\" task-ı proqramı avtomatik başladır.\r\n\
- Setup task-ı qeydiyyatdan keçirən kimi proqramı işə salır; ona görə Any VPN\r\n\
  qurasdırma zamanı artıq qoşulubsa, proqram dərhal işləməyə başlayır.\r\n\
- Proqram sayğacı 20 saniyəyə düşəndə reset düyməsini özü basır.\r\n\
- VPN bağlantısı kəsiləndə və ya Any VPN bağlananda proqram ~10 saniyə sonra özü çıxır.\r\n\
- Task bütün istifadəçilər üçün (BUILTIN\\Users) qeydiyyatdan keçir; hansı hesab\r\n\
  UAC-u təsdiqlədiyindən asılı olmayaraq işləyir.\r\n\r\n\
Qurasdırmadan sonra\r\n\
- Əgər proqram dərhal işə düşmədisə, Any VPN bağlantısını bir dəfə kəsib yenidən qoşun\r\n\
  və ya Start menyusundan \"Any VPN Auto Reset\" qısayolunu açın.\r\n\
- Jurnal: %LOCALAPPDATA%\\AnyVpnAutoReset\\auto-reset.log\r\n\
- Silmək üçün: Windows Settings > Apps > Installed apps > Any VPN Auto Reset > Uninstall.\r\n\
  Uninstall həm proqramı, həm Start menyu qısayolunu, həm də \"AnyVpnAutoReset\" task-ını silir.\r\n";
    fs::write(payload.join("README.txt"), readme)
        .map_err(|e| format!("cannot write payload README: {e}"))?;

    let log: core::Log = Arc::new(|line: &str| println!("{line}"));
    let opts = SetupOptions {
        app_name: APP_NAME.to_string(),
        publisher: "Amin \u{0130}smay\u{0131}lov".to_string(),
        version: VERSION.to_string(),
        scope: "admin".to_string(),
        payload_dir: Some(payload),
        main_exe_rel: Some(EXE_NAME.to_string()),
        icon_rel,
        icon_source,
        uninstall_key: Some(APP_NAME.to_string()),
        shortcuts: vec![Shortcut {
            kind: "startmenu".to_string(),
            name: APP_NAME.to_string(),
            target_rel: String::new(),
            args: String::new(),
        }],
        tasks: vec![TaskInfo {
            name: TASK_NAME.to_string(),
            path: "\\".to_string(),
            file: TASK_FILE.to_string(),
        }],
        out_exe: out.to_path_buf(),
        ..Default::default()
    };
    setup::build_setup(opts, &log)?;
    println!("Any VPN Auto Reset setup written to {}", out.display());
    Ok(())
}
