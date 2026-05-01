use std::path::PathBuf;

use anyhow::{Context, Result};

#[derive(Debug, Clone)]
pub struct LauncherPaths {
    pub local_data_root: PathBuf,
    pub settings_path: PathBuf,
    pub session_path: PathBuf,
    pub log_path: PathBuf,
    pub emulator_log_path: PathBuf,
}

impl LauncherPaths {
    pub fn discover(product_root: &str) -> Result<Self> {
        let local_app_data = std::env::var("LOCALAPPDATA")
            .map(PathBuf::from)
            .or_else(|_| {
                dirs::data_local_dir().context("failed to resolve local application data directory")
            })?;
        let local_data_root = local_app_data.join("Arcane").join(product_root);
        Ok(Self {
            settings_path: local_data_root.join("settings.json"),
            session_path: local_data_root.join("session.bin"),
            log_path: local_data_root.join("launcher.log"),
            emulator_log_path: local_data_root.join("gf_emulator.log"),
            local_data_root,
        })
    }

    pub fn ensure_parent_directories(&self) -> Result<()> {
        std::fs::create_dir_all(&self.local_data_root)
            .with_context(|| format!("failed to create {}", self.local_data_root.display()))?;
        Ok(())
    }
}
