use std::path::{Path, PathBuf};

use anyhow::{Context, Result};
use serde::{Deserialize, Serialize};
use tokio::fs;

pub const TEMPORARY_GAME_INSTALL_PATH: &str = r"C:\Arcane";
pub const TEMPORARY_LAUNCHER_UPDATES_ENABLED: bool = false;
pub const TEMPORARY_GAME_UPDATES_ENABLED: bool = false;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub enum LauncherTheme {
    Light,
    #[default]
    Dark,
    System,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub enum GameState {
    #[default]
    NotInstalled,
    UpdateAvailable,
    Downloading,
    Installing,
    Ready,
    Running,
    Repairing,
    Error,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct LauncherSettings {
    pub install_path: String,
    pub theme: LauncherTheme,
    pub language: String,
    pub auto_update: bool,
    pub minimize_to_tray: bool,
    pub max_download_speed_bytes_per_second: u64,
    pub parallel_downloads: u8,
    pub cached_game_state: GameState,
    pub cached_installed_version: String,
    pub auto_login_enabled: bool,
    pub last_username: Option<String>,
    pub api_base_url: String,
    pub auth_server_url: String,
    pub news_api_url: String,
    pub launcher_update_url: String,
    pub game_language: i32,
    pub full_screen: bool,
    pub graphics_mode: String,
    pub screen_size: String,
    pub screen_bit_depth: i32,
    pub sound_fx_enabled: bool,
    pub sound_bgm_enabled: bool,
    pub sound3d_enabled: bool,
    pub fps_limit: i32,
    pub pinned_signing_public_key: String,
}

impl Default for LauncherSettings {
    fn default() -> Self {
        let default_api_base = String::from("http://100.123.171.42:6000");
        Self {
            install_path: String::from(TEMPORARY_GAME_INSTALL_PATH),
            theme: LauncherTheme::Dark,
            language: String::new(),
            auto_update: TEMPORARY_LAUNCHER_UPDATES_ENABLED,
            minimize_to_tray: true,
            max_download_speed_bytes_per_second: 0,
            parallel_downloads: 4,
            cached_game_state: GameState::NotInstalled,
            cached_installed_version: String::new(),
            auto_login_enabled: false,
            last_username: None,
            api_base_url: default_api_base.clone(),
            auth_server_url: default_api_base.clone(),
            news_api_url: default_api_base.clone(),
            launcher_update_url: format!("{default_api_base}/api/launcher/releases/latest"),
            game_language: 0,
            full_screen: false,
            graphics_mode: String::from("DirectX"),
            screen_size: String::from("1024x768"),
            screen_bit_depth: 32,
            sound_fx_enabled: true,
            sound_bgm_enabled: true,
            sound3d_enabled: true,
            fps_limit: 90,
            pinned_signing_public_key: String::new(),
        }
    }
}

impl LauncherSettings {
    pub fn apply_temporary_mode(&mut self) {
        self.install_path = String::from(TEMPORARY_GAME_INSTALL_PATH);
        self.auto_update = TEMPORARY_LAUNCHER_UPDATES_ENABLED;
    }

    pub fn normalized_parallel_downloads(&self) -> usize {
        self.parallel_downloads.clamp(1, 8) as usize
    }

    pub fn normalized_game_language(&self) -> i32 {
        self.game_language.clamp(0, 7)
    }

    pub fn game_config_path(&self) -> Option<PathBuf> {
        if self.install_path.trim().is_empty() {
            None
        } else {
            Some(PathBuf::from(&self.install_path).join("Config.dat"))
        }
    }
}

#[derive(Debug, Clone)]
pub struct SettingsStore {
    path: PathBuf,
}

impl SettingsStore {
    pub fn new(path: impl Into<PathBuf>) -> Self {
        Self { path: path.into() }
    }

    pub fn path(&self) -> &Path {
        &self.path
    }

    pub async fn load(&self) -> Result<LauncherSettings> {
        if !self.path.exists() {
            return Ok(LauncherSettings::default());
        }

        let json = fs::read_to_string(&self.path)
            .await
            .with_context(|| format!("failed to read settings file {}", self.path.display()))?;
        let mut settings = serde_json::from_str::<LauncherSettings>(&json)
            .with_context(|| format!("failed to parse settings file {}", self.path.display()))?;
        settings.apply_temporary_mode();
        Ok(settings)
    }

    pub async fn save(&self, settings: &LauncherSettings) -> Result<()> {
        if let Some(parent) = self.path.parent() {
            fs::create_dir_all(parent).await.with_context(|| {
                format!("failed to create settings directory {}", parent.display())
            })?;
        }

        let mut settings_to_save = settings.clone();
        settings_to_save.apply_temporary_mode();
        let json = serde_json::to_string_pretty(&settings_to_save)
            .context("failed to serialize settings")?;
        fs::write(&self.path, json)
            .await
            .with_context(|| format!("failed to write settings file {}", self.path.display()))?;
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[tokio::test]
    async fn settings_round_trip() {
        let temp = tempfile::tempdir().unwrap();
        let path = temp.path().join("settings.json");
        let store = SettingsStore::new(&path);

        let settings = LauncherSettings {
            language: String::from("fr"),
            auto_login_enabled: true,
            fps_limit: 144,
            ..LauncherSettings::default()
        };

        store.save(&settings).await.unwrap();
        let loaded = store.load().await.unwrap();

        assert_eq!(loaded.language, "fr");
        assert!(loaded.auto_login_enabled);
        assert_eq!(loaded.fps_limit, 144);
    }

    #[test]
    fn temporary_mode_defaults_to_arcane_with_updates_disabled() {
        let settings = LauncherSettings::default();

        assert_eq!(settings.install_path, r"C:\Arcane");
        assert!(!settings.auto_update);
    }

    #[tokio::test]
    async fn temporary_mode_overrides_persisted_install_path_and_auto_update() {
        let temp = tempfile::tempdir().unwrap();
        let path = temp.path().join("settings.json");
        let store = SettingsStore::new(&path);

        let settings = LauncherSettings {
            install_path: String::from(r"D:\OtherGame"),
            auto_update: true,
            ..LauncherSettings::default()
        };

        let json = serde_json::to_string_pretty(&settings).unwrap();
        fs::write(&path, json).await.unwrap();

        let loaded = store.load().await.unwrap();

        assert_eq!(loaded.install_path, r"C:\Arcane");
        assert!(!loaded.auto_update);
    }
}
