use std::path::{Path, PathBuf};

use anyhow::Result;
use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};

use crate::{GameManifest, GameState, ManifestDiffReason, VerificationReport, diff_install};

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
        let local_manifest_path = install_path.join("manifest.json");
        let local_executable = install_path.join("NostaleClientX.exe");

        self.info.latest_version = manifest.version.clone();
        self.info.install_path = install_path.display().to_string();

        if !local_manifest_path.exists() || !local_executable.exists() {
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
}
