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
const VERSION: &str = "1.1.0";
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
&lt;Select Path=\"Application\"&gt;*[System[Provider[@Name='RasClient'] and (EventID=20225)]] and *[EventData[Data='Any VPN']]&lt;/Select&gt;\
&lt;/Query&gt;&lt;/QueryList&gt;";
    // Task Scheduler's RegisterTask gets this XML as a BSTR (UTF-16). A
    // declaration of encoding="UTF-8" makes COM reject it with "unable to
    // switch the encoding", so keep encoding="UTF-16" even though the staged
    // file itself is UTF-8 (PUSA reads it to a Rust String before COM).
    format!(
        r#"<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>Starts AnyVpnAutoReset.exe when Any VPN connects; the app exits when the VPN disconnects or closes.</Description>
  </RegistrationInfo>
  <Triggers>
    <EventTrigger>
      <Enabled>true</Enabled>
      <Subscription>{subscription}</Subscription>
    </EventTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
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
Any VPN (Microsoft Store) t\u{0259}tbiqind\u{0259}ki \"0:xx left - click to reset\" d\u{00FC}ym\u{0259}sini\r\n\
avtomatik basan tray proqram\u{0131}. Yaln\u{0131}z VPN ba\u{011F}lant\u{0131}s\u{0131} aktiv olanda i\u{015F}l\u{0259}yir.\r\n\r\n\
Nec\u{0259} i\u{015F}l\u{0259}yir?\r\n\
- \"Any VPN\" u\u{011F}urla qo\u{015F}ulanda (RasClient Event ID 20225) Windows Task Scheduler\r\n\
  \"AnyVpnAutoReset\" task-\u{0131} proqram\u{0131} avtomatik ba\u{015F}lad\u{0131}r.\r\n\
- Proqram say\u{011F}ac\u{0131} 20 saniy\u{0259}y\u{0259} d\u{00FC}\u{015F}\u{0259}nd\u{0259} reset d\u{00FC}ym\u{0259}sini \u{00F6}z\u{00FC} bas\u{0131}r.\r\n\
- VPN ba\u{011F}lant\u{0131}s\u{0131} k\u{0259}sil\u{0259}nd\u{0259} v\u{0259} ya Any VPN ba\u{011F}lananda proqram ~10 saniy\u{0259} sonra \u{00F6}z\u{00FC} \u{00E7}\u{0131}x\u{0131}r.\r\n\r\n\
Qura\u{015F}d\u{0131}rmadan sonra\r\n\
- \u{018F}g\u{0259}r Any VPN art\u{0131}q qo\u{015F}uludursa, proqram\u{0131}n d\u{0259}rhal i\u{015F}\u{0259} d\u{00FC}\u{015F}m\u{0259}si \u{00FC}\u{00E7}\u{00FC}n VPN ba\u{011F}lant\u{0131}s\u{0131}n\u{0131} bir d\u{0259}f\u{0259} k\u{0259}sib yenid\u{0259}n qo\u{015F}un\r\n\
  v\u{0259} ya Start menyusundan \"Any VPN Auto Reset\" q\u{0131}sayolunu a\u{00E7}\u{0131}n.\r\n\
- Jurnal: %LOCALAPPDATA%\\AnyVpnAutoReset\\auto-reset.log\r\n\
- Silm\u{0259}k \u{00FC}\u{00E7}\u{00FC}n: Windows Settings > Apps > Installed apps > Any VPN Auto Reset > Uninstall.\r\n\
  Uninstall h\u{0259}m proqram\u{0131}, h\u{0259}m Start menyu q\u{0131}sayolunu, h\u{0259}m d\u{0259} \"AnyVpnAutoReset\" task-\u{0131}n\u{0131} silir.\r\n";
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
