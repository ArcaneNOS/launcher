use anyhow::{Result, bail};
use chrono::{DateTime, Utc};
use ed25519_dalek::{Signature, Verifier, VerifyingKey};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct LauncherRelease {
    pub version: String,
    pub published_at: DateTime<Utc>,
    pub download_url: String,
    pub package_sha256: String,
    pub package_size: u64,
    pub signature: String,
}

#[derive(Clone)]
pub struct UpdateApiClient {
    client: reqwest::Client,
    base_url: String,
}

impl UpdateApiClient {
    pub fn new(base_url: impl Into<String>) -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(30))
            .build()?;
        Ok(Self {
            client,
            base_url: base_url.into(),
        })
    }

    pub async fn fetch_latest_release(&self) -> Result<LauncherRelease> {
        let url = format!(
            "{}/api/launcher/releases/latest",
            self.base_url.trim_end_matches('/')
        );
        let response = self.client.get(url).send().await?;
        if !response.status().is_success() {
            bail!(
                "release metadata request failed with status {}",
                response.status()
            );
        }
        Ok(response.json().await?)
    }
}

pub fn verify_release_signature(release: &LauncherRelease, verifying_key_hex: &str) -> Result<()> {
    if verifying_key_hex.trim().is_empty() {
        return Ok(());
    }

    let key_bytes = hex::decode(verifying_key_hex)?;
    let key_bytes: [u8; 32] = key_bytes
        .try_into()
        .map_err(|_| anyhow::anyhow!("verifying key must be 32 bytes"))?;
    let verifying_key = VerifyingKey::from_bytes(&key_bytes)?;
    let payload = serde_json::to_vec(&(
        &release.version,
        &release.published_at,
        &release.download_url,
        &release.package_sha256,
        release.package_size,
    ))?;
    let signature_bytes = hex::decode(&release.signature)?;
    let signature = Signature::from_slice(&signature_bytes)?;
    verifying_key.verify(&payload, &signature)?;
    Ok(())
}
