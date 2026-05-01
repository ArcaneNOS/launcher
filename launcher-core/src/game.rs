use std::path::{Path, PathBuf};

use anyhow::Result;
use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};

use crate::{
    GameManifest, GameState, ManifestDiffReason, TEMPORARY_GAME_UPDATES_ENABLED,
    VerificationReport, diff_install,
};

pub const DEFAULT_GAME_EXECUTABLE: &str = "NostaleClientX.exe";
pub const LOCAL_OVERRIDE_EXECUTABLE: &str = "localhost.exe";

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GameInfo {
    pub installed_size: u64,
    pub installed_version: String,
    pub install_path: String,
    pub last_played: Option<DateTime<Utc>>,
    pub latest_version: String,
    pub name: String,
    pub state: GameState,
}

impl Default for GameInfo {
    fn default() -> Self {
        Self {
            installed_size: 0,
            installed_version: String::new(),
            install_path: String::new(),
            last_played: None,
            latest_version: String::new(),
            name: String::from("Arcane"),
            state: GameState::NotInstalled,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum GameAction {
    Install,
    Update,
    Launch,
    Repair,
    None,
}

#[derive(Debug, Clone, Default)]
pub struct GameStateMachine {
    info: GameInfo,
}

impl GameStateMachine {
    pub fn info(&self) -> &GameInfo {
        &self.info
    }

    pub fn set_cached_state(
        &mut self,
        state: GameState,
        installed_version: String,
        install_path: String,
    ) {
        self.info.state = state;
        self.info.installed_version = installed_version;
        self.info.install_path = install_path;
    }

    pub async fn reconcile_with_manifest(
        &mut self,
        manifest: &GameManifest,
        install_path: impl Into<PathBuf>,
    ) -> Result<GameInfo> {
        let install_path = install_path.into();
        if !TEMPORARY_GAME_UPDATES_ENABLED {
            return self.reconcile_local_install(install_path).await;
        }

        let local_manifest_path = install_path.join("manifest.json");
        let default_executable = install_path.join(DEFAULT_GAME_EXECUTABLE);
        let local_override_executable = install_path.join(LOCAL_OVERRIDE_EXECUTABLE);

        self.info.latest_version = manifest.version.clone();
        self.info.install_path = install_path.display().to_string();

        if !local_manifest_path.exists()
            || (!default_executable.exists() && !local_override_executable.exists())
        {
            self.info.state = GameState::NotInstalled;
            self.info.installed_version.clear();
            return Ok(self.info.clone());
        }

        let local_json = tokio::fs::read_to_string(&local_manifest_path).await?;
        let local_manifest: GameManifest = serde_json::from_str(&local_json)?;
        self.info.installed_version = local_manifest.version;

        self.info.state = if self.info.installed_version != self.info.latest_version {
            GameState::UpdateAvailable
        } else {
            GameState::Ready
        };

        Ok(self.info.clone())
    }

    pub async fn reconcile_local_install(
        &mut self,
        install_path: impl Into<PathBuf>,
    ) -> Result<GameInfo> {
        let install_path = install_path.into();
        let local_manifest_path = install_path.join("manifest.json");
        let default_executable = install_path.join(DEFAULT_GAME_EXECUTABLE);
        let local_override_executable = install_path.join(LOCAL_OVERRIDE_EXECUTABLE);

        self.info.install_path = install_path.display().to_string();

        if !default_executable.exists() && !local_override_executable.exists() {
            self.info.state = GameState::NotInstalled;
            self.info.installed_version.clear();
            return Ok(self.info.clone());
        }

        if local_manifest_path.exists() {
            if let Ok(local_json) = tokio::fs::read_to_string(&local_manifest_path).await {
                if let Ok(local_manifest) = serde_json::from_str::<GameManifest>(&local_json) {
                    self.info.installed_version = local_manifest.version;
                }
            }
        }

        self.info.state = GameState::Ready;
        Ok(self.info.clone())
    }

    pub async fn verify_integrity(
        &mut self,
        manifest: &GameManifest,
        install_path: &Path,
    ) -> Result<VerificationReport> {
        let diffs = diff_install(manifest, install_path).await?;
        if diffs.is_empty() {
            self.info.state = GameState::Ready;
            return Ok(VerificationReport {
                verified_files: manifest.files.len(),
                missing_files: 0,
                mismatched_files: 0,
            });
        }

        let missing_files = diffs
            .iter()
            .filter(|diff| matches!(diff.reason, ManifestDiffReason::Missing))
            .count();
        let mismatched_files = diffs.len() - missing_files;
        self.info.state = GameState::Error;
        Ok(VerificationReport {
            verified_files: manifest.files.len().saturating_sub(diffs.len()),
            missing_files,
            mismatched_files,
        })
    }

    pub fn set_downloading(&mut self) {
        self.info.state = GameState::Downloading;
    }

    pub fn set_repairing(&mut self) {
        self.info.state = GameState::Repairing;
    }

    pub fn mark_download_complete(&mut self, manifest: &GameManifest) {
        self.info.state = GameState::Ready;
        self.info.installed_version = manifest.version.clone();
    }

    pub fn mark_download_failed(&mut self) {
        self.info.state = GameState::Error;
    }

    pub fn mark_game_started(&mut self) {
        self.info.state = GameState::Running;
        self.info.last_played = Some(Utc::now());
    }

    pub fn mark_game_exited(&mut self) {
        self.info.state = GameState::Ready;
    }

    pub fn requested_action(&self, logged_in: bool) -> GameAction {
        match self.info.state {
            GameState::NotInstalled => GameAction::Install,
            GameState::UpdateAvailable if !TEMPORARY_GAME_UPDATES_ENABLED && logged_in => {
                GameAction::Launch
            }
            GameState::UpdateAvailable if !TEMPORARY_GAME_UPDATES_ENABLED => GameAction::None,
            GameState::UpdateAvailable => GameAction::Update,
            GameState::Ready if logged_in => GameAction::Launch,
            GameState::Error => GameAction::Repair,
            _ => GameAction::None,
        }
    }

    pub fn can_close_launcher(&self) -> bool {
        self.info.state != GameState::Running
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ready_state_requires_login_before_launch() {
        let mut game = GameStateMachine::default();
        game.set_cached_state(
            GameState::Ready,
            String::from("1.0.0"),
            String::from(r"C:\Arcane"),
        );
        assert_eq!(game.requested_action(false), GameAction::None);
        assert_eq!(game.requested_action(true), GameAction::Launch);
    }

    #[test]
    fn update_available_state_launches_when_updates_are_temporarily_disabled() {
        let mut game = GameStateMachine::default();
        game.set_cached_state(
            GameState::UpdateAvailable,
            String::from("1.0.0"),
            String::from(r"C:\Arcane"),
        );

        assert_eq!(game.requested_action(false), GameAction::None);
        assert_eq!(game.requested_action(true), GameAction::Launch);
    }

    #[tokio::test]
    async fn reconcile_does_not_report_update_when_updates_are_temporarily_disabled() {
        let temp = tempfile::tempdir().unwrap();
        tokio::fs::write(temp.path().join("NostaleClientX.exe"), b"exe")
            .await
            .unwrap();
        tokio::fs::write(
            temp.path().join("manifest.json"),
            serde_json::to_vec(&GameManifest {
                version: String::from("1.0.0"),
                files: Vec::new(),
                total_size: 0,
                release_date: Utc::now(),
                patch_notes: String::new(),
            })
            .unwrap(),
        )
        .await
        .unwrap();

        let remote_manifest = GameManifest {
            version: String::from("2.0.0"),
            files: Vec::new(),
            total_size: 0,
            release_date: Utc::now(),
            patch_notes: String::new(),
        };
        let mut game = GameStateMachine::default();

        let info = game
            .reconcile_with_manifest(&remote_manifest, temp.path())
            .await
            .unwrap();

        assert_eq!(info.state, GameState::Ready);
        assert_eq!(info.installed_version, "1.0.0");
    }

    #[tokio::test]
    async fn local_reconcile_ignores_unreadable_manifest_when_executable_exists() {
        let temp = tempfile::tempdir().unwrap();
        tokio::fs::write(temp.path().join("NostaleClientX.exe"), b"exe")
            .await
            .unwrap();
        tokio::fs::write(temp.path().join("manifest.json"), [0xff, 0xfe, 0x00, 0x00])
            .await
            .unwrap();

        let mut game = GameStateMachine::default();
        let info = game.reconcile_local_install(temp.path()).await.unwrap();

        assert_eq!(info.state, GameState::Ready);
    }

    #[tokio::test]
    async fn local_reconcile_accepts_localhost_override_as_installed_game() {
        let temp = tempfile::tempdir().unwrap();
        tokio::fs::write(temp.path().join("localhost.exe"), b"exe")
            .await
            .unwrap();

        let mut game = GameStateMachine::default();
        let info = game.reconcile_local_install(temp.path()).await.unwrap();

        assert_eq!(info.state, GameState::Ready);
    }
}
