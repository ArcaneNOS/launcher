use anyhow::{Context, Result};
use serde::{Deserialize, Serialize};

const DEFAULT_SOCIAL_LINKS: &str = include_str!("../../Launcher.Infrastructure/social_links.json");

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default, rename_all = "camelCase")]
pub struct SocialLinksSettings {
    pub facebook: String,
    pub twitch: String,
    pub discord: String,
    pub website: String,
}

impl Default for SocialLinksSettings {
    fn default() -> Self {
        Self {
            facebook: String::from("https://www.facebook.com/"),
            twitch: String::from("https://www.twitch.tv/"),
            discord: String::from("https://discord.com/"),
            website: String::from("https://mythictale.com/"),
        }
    }
}

impl SocialLinksSettings {
    pub fn load_embedded() -> Result<Self> {
        serde_json::from_str(DEFAULT_SOCIAL_LINKS)
            .context("failed to parse embedded social link settings")
    }
}
