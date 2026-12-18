//! Opt-in launch for the text-only TAMU Windows package. Never attach to
//! an existing brain, even if another launcher left an owner token.

use std::ffi::OsStr;
use std::net::TcpListener;
use std::path::Path;
use std::process::Command;

use freefall_client_core::owner;
use freefall_client_core::protocol::{DEFAULT_BRAIN_URL, SessionCreated};
use freefall_client_core::runner::Args;

use crate::brain::{self, Ensured, StartedBrain};

const SELECTOR: &str = "FREEFALL_WINDOWS_TAMU_MODEL";
const GEMMA: &str = "tamu:google/gemma-4-31B-it";
const ORNITH: &str = "tamu:ornith-ai/Ornith-1.5-397B";

#[derive(Clone, Copy)]
pub(super) struct Gateway(&'static str);

impl Gateway {
    pub(super) fn selected(args: &Args) -> Result<Option<Self>, String> {
        let Some(model) = std::env::var_os(SELECTOR) else {
            return Ok(None);
        };
        Self::parse(args, &model, std::env::var("TAMU_API_KEY").ok().as_deref()).map(Some)
    }

    fn parse(args: &Args, model: &OsStr, key: Option<&str>) -> Result<Self, String> {
        let provider = match model.to_str() {
            Some("gemma") => GEMMA,
            Some("ornith") => ORNITH,
            _ => return Err(format!("{SELECTOR} must be gemma or ornith")),
        };
        if !key.is_some_and(|key| !key.is_empty() && key.bytes().all(|b| b.is_ascii_graphic())) {
            return Err("TAMU_API_KEY is required. Use the key without spaces or line breaks.".into());
        }
        if args.fake || args.yes || args.brain != DEFAULT_BRAIN_URL {
            return Err("The TAMU Gateway launcher does not accept --fake, --yes or a custom --brain.".into());
        }
        if args.text.is_some() && args.private.as_deref().is_none_or(|app| app.trim().is_empty()) {
            return Err("TAMU Gateway tasks require --private APP.".into());
        }
        Ok(Self(provider))
    }

    fn configure(self, cmd: &mut Command, config: &Path, names: impl Iterator<Item = std::ffi::OsString>) {
        // Keep only the two FREEFALL_ values set by brain::command. A shell
        // override must not change safety, routing or the dedicated config.
        for name in names {
            let upper = name.to_string_lossy().to_ascii_uppercase();
            if upper.starts_with("FREEFALL_") && !matches!(upper.as_str(), owner::TOKEN_ENV | "FREEFALL_EXIT_WITH_APP")
            {
                cmd.env_remove(name);
            }
        }
        // TAMU_API_KEY is inherited, never part of the command line.
        cmd.arg("--config").arg(config).args([
            "--app-provider",
            self.0,
            "--decider",
            "local",
            "--stt",
            "off",
            "--pointer",
            "off",
        ]);
    }

    pub(super) fn start(self, exe: &Path) -> Result<Ensured, String> {
        let python = brain::bundled_python(exe).ok_or("The TAMU Gateway package needs its bundled Python brain.")?;
        let root = exe
            .parent()
            .and_then(Path::parent)
            .ok_or("Missing TAMU Gateway package folder")?;
        let config = root.join("tamu.toml");
        if !config.is_file() {
            return Err("The TAMU Gateway package is missing tamu.toml.".into());
        }
        // The OS selects an unused loopback port. If another process claims
        // it before bind, the session will fail the fresh owner proof.
        let addr = TcpListener::bind("127.0.0.1:0")
            .and_then(|listener| listener.local_addr())
            .map_err(|e| format!("Cannot allocate a local port for the TAMU Gateway brain: {e}"))?;
        let token = owner::random_hex()?;
        let mut cmd = brain::command(&python, addr, &token);
        self.configure(&mut cmd, &config, std::env::vars_os().map(|(name, _)| name));
        eprintln!("Starting the bundled TAMU Gateway brain on {addr}. It stops when this run ends.");
        let started = StartedBrain::start(cmd, addr, brain::START_WAIT)?;
        Ok(Ensured {
            started: Some(started),
            url: owner::url(addr),
            owner_token: Some(token),
        })
    }

    pub(super) fn verify(self, session: &SessionCreated) -> Result<(), String> {
        if session.provider.as_deref() != Some(self.0)
            || session.decider.as_deref() != Some("local")
            || session.stt.as_deref() != Some("off")
        {
            return Err(
                "The brain did not confirm the selected TAMU model, local safety check and disabled speech. \
                        No screen was sent."
                    .into(),
            );
        }
        println!("Verified planner: {}", self.0);
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use freefall_client_core::runner;

    fn args(words: &[&str]) -> Args {
        runner::parse_args(&words.iter().map(|s| s.to_string()).collect::<Vec<_>>()).unwrap()
    }

    #[test]
    fn only_a_named_model_and_private_tasks_or_a_connection_check_are_allowed() {
        let bare = args(&[]);
        for (model, spec) in [("gemma", GEMMA), ("ornith", ORNITH)] {
            let select = |a: &Args| Gateway::parse(a, OsStr::new(model), Some("fixture"));
            assert_eq!(select(&bare).unwrap().0, spec);
            for mode in ["dry-run", "background", "guide"] {
                let private = args(&["--private", "Notepad", "--mode", mode, "--text", "hi"]);
                assert_eq!(select(&private).unwrap().0, spec);
            }
            for refused in [
                args(&["--text", "hi"]),
                args(&["--private", " ", "--text", "hi"]),
                args(&["--yes", "--private", "Notepad", "--text", "hi"]),
                args(&["--fake"]),
                args(&["--brain", "ws://127.0.0.1:8042/v1/session"]),
            ] {
                assert!(select(&refused).is_err());
            }
        }
        for invalid in ["", "other", "gemma ", "GEMMA"] {
            assert!(Gateway::parse(&bare, OsStr::new(invalid), Some("fixture")).is_err());
        }
        for invalid in [None, Some(""), Some("  "), Some("malformed\nkey")] {
            assert!(Gateway::parse(&bare, OsStr::new("gemma"), invalid).is_err());
        }
    }

    #[test]
    fn only_the_bundled_brain_with_dedicated_config_can_start() {
        let err = Gateway(GEMMA).start(Path::new("freefall-windows.exe")).err().unwrap();
        assert!(err.contains("bundled Python"));
    }

    #[test]
    fn the_command_pins_the_profile_and_drops_inherited_overrides() {
        let token = "a".repeat(64);
        let mut cmd = brain::command(Path::new("python.exe"), "127.0.0.1:8899".parse().unwrap(), &token);
        let remove = [
            SELECTOR,
            owner::BRAIN_ENV,
            "FREEFALL_CONFIRMATIONS",
            "freefall_risk_check",
            "FREEFALL_PROVIDER",
            "FREEFALL_TAMU_BASE_URL",
        ];
        let names = remove
            .into_iter()
            .chain([owner::TOKEN_ENV, "FREEFALL_EXIT_WITH_APP", "TAMU_API_KEY"]);
        Gateway(ORNITH).configure(&mut cmd, Path::new("package dir/tamu.toml"), names.map(Into::into));
        let args: Vec<_> = cmd.get_args().map(|s| s.to_str().unwrap()).collect();
        assert!(args.ends_with(&[
            "--config",
            "package dir/tamu.toml",
            "--app-provider",
            ORNITH,
            "--decider",
            "local",
            "--stt",
            "off",
            "--pointer",
            "off",
        ]));
        let envs: Vec<_> = cmd.get_envs().collect();
        for name in remove {
            assert!(envs.contains(&(OsStr::new(name), None)), "{name}");
        }
        assert!(envs.contains(&(OsStr::new(owner::TOKEN_ENV), Some(OsStr::new(&token)))));
        assert!(envs.contains(&(OsStr::new("FREEFALL_EXIT_WITH_APP"), Some(OsStr::new("1")))));
        assert!(!envs.iter().any(|(k, _)| *k == OsStr::new("TAMU_API_KEY")));
    }

    #[test]
    fn a_stale_or_incomplete_brain_profile_is_refused() {
        let selected = Gateway(GEMMA);
        let mut session = SessionCreated {
            session: "s".into(),
            brain: "fixture".into(),
            provider: Some(GEMMA.into()),
            decider: Some("local".into()),
            stt: Some("off".into()),
            voice_local: Some(false),
            owner_proof: None, // checked independently by Client::start
        };
        assert!(selected.verify(&session).is_ok());
        assert!(Gateway(ORNITH).verify(&session).is_err());
        session.stt = None;
        assert!(selected.verify(&session).is_err());
        session.stt = Some("off".into());
        session.decider = Some("openai:other".into());
        assert!(selected.verify(&session).is_err());
        session.decider = Some("local".into());
        session.provider = None;
        assert!(selected.verify(&session).is_err());
    }
}
