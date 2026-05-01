use std::path::{Path, PathBuf};

use anyhow::{Context, Result, bail};
use chrono::{DateTime, Utc};
use ed25519_dalek::{Signature, Verifier, VerifyingKey};
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ChunkInfo {
    pub index: usize,
    pub offset: u64,
    pub size: u64,
    pub hash: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct FileEntry {
    pub path: String,
    pub hash: String,
    pub size: u64,
    #[serde(default)]
    pub download_url: Option<String>,
    #[serde(default)]
    pub chunks: Vec<ChunkInfo>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct GameManifest {
    pub version: String,
    pub files: Vec<FileEntry>,
    pub total_size: u64,
    pub release_date: DateTime<Utc>,
    pub patch_notes: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct SignedGameManifest {
    pub manifest: GameManifest,
    pub signature: String,
    pub key_id: String,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum ManifestDiffReason {
    Missing,
    HashMismatch { local_hash: String },
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ManifestDiff {
    pub file: FileEntry,
    pub local_path: PathBuf,
    pub reason: ManifestDiffReason,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct VerificationReport {
    pub verified_files: usize,
    pub missing_files: usize,
    pub mismatched_files: usize,
}

#[derive(Clone)]
pub struct ManifestApiClient {
    client: reqwest::Client,
    base_url: String,
}

impl ManifestApiClient {
    pub fn new(base_url: impl Into<String>) -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(30))
            .build()
            .context("failed to build manifest client")?;
        Ok(Self {
            client,
            base_url: base_url.into(),
        })
    }

    pub async fn fetch_signed_manifest(&self) -> Result<SignedGameManifest> {
        let url = format!(
            "{}/api/launcher/game-manifest",
            self.base_url.trim_end_matches('/')
        );
        let response = self.client.get(url).send().await?;
        if !response.status().is_success() {
            bail!("manifest request failed with status {}", response.status());
        }
        Ok(response.json().await?)
    }
}

pub fn verify_signed_manifest(
    signed_manifest: &SignedGameManifest,
    verifying_key_hex: &str,
) -> Result<()> {
    if verifying_key_hex.trim().is_empty() {
        return Ok(());
    }

    let key_bytes = hex::decode(verifying_key_hex).context("invalid verifying key hex")?;
    let key_bytes: [u8; 32] = key_bytes
        .try_into()
        .map_err(|_| anyhow::anyhow!("verifying key must be 32 bytes"))?;
    let verifying_key =
        VerifyingKey::from_bytes(&key_bytes).context("invalid verifying key bytes")?;

    let signature_bytes =
        hex::decode(&signed_manifest.signature).context("invalid signature hex")?;
    let signature = Signature::from_slice(&signature_bytes).context("invalid signature bytes")?;
    let payload = serde_json::to_vec(&signed_manifest.manifest)
        .context("failed to serialize manifest for verification")?;
    verifying_key
        .verify(&payload, &signature)
        .context("manifest signature verification failed")?;
    Ok(())
}

pub async fn compute_sha256(path: &Path) -> Result<String> {
    let bytes = tokio::fs::read(path)
        .await
        .with_context(|| format!("failed to read {}", path.display()))?;
    Ok(hex::encode(Sha256::digest(bytes)))
}

pub async fn diff_install(
    manifest: &GameManifest,
    install_path: &Path,
) -> Result<Vec<ManifestDiff>> {
    let mut diffs = Vec::new();
    for file in &manifest.files {
        let local_path = install_path.join(file.path.replace('/', "\\"));
        if !local_path.exists() {
            diffs.push(ManifestDiff {
                file: file.clone(),
                local_path,
                reason: ManifestDiffReason::Missing,
            });
            continue;
        }

        let local_hash = compute_sha256(&local_path).await?;
        if !local_hash.eq_ignore_ascii_case(&file.hash) {
            diffs.push(ManifestDiff {
                file: file.clone(),
                local_path,
                reason: ManifestDiffReason::HashMismatch { local_hash },
            });
        }
    }
    Ok(diffs)
}

pub async fn verify_install(
    manifest: &GameManifest,
    install_path: &Path,
) -> Result<VerificationReport> {
    let diffs = diff_install(manifest, install_path).await?;
    let missing_files = diffs
        .iter()
        .filter(|diff| matches!(diff.reason, ManifestDiffReason::Missing))
        .count();
    let mismatched_files = diffs
        .iter()
        .filter(|diff| matches!(diff.reason, ManifestDiffReason::HashMismatch { .. }))
        .count();
    Ok(VerificationReport {
        verified_files: manifest.files.len().saturating_sub(diffs.len()),
        missing_files,
        mismatched_files,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[tokio::test]
    async fn diffs_missing_and_mismatched_files() {
        let temp = tempfile::tempdir().unwrap();
        let file_path = temp.path().join("client.bin");
        tokio::fs::write(&file_path, b"current").await.unwrap();

        let manifest = GameManifest {
            version: String::from("1.0.0"),
            files: vec![
                FileEntry {
                    path: String::from("client.bin"),
                    hash: hex::encode(Sha256::digest(b"expected")),
                    size: 8,
                    download_url: None,
                    chunks: Vec::new(),
                },
                FileEntry {
                    path: String::from("missing.bin"),
                    hash: hex::encode(Sha256::digest(b"missing")),
                    size: 7,
                    download_url: None,
                    chunks: Vec::new(),
                },
            ],
            total_size: 15,
            release_date: Utc::now(),
            patch_notes: String::new(),
        };

        let diffs = diff_install(&manifest, temp.path()).await.unwrap();
        assert_eq!(diffs.len(), 2);
        assert!(
            diffs
                .iter()
                .any(|diff| matches!(diff.reason, ManifestDiffReason::Missing))
        );
        assert!(
            diffs
                .iter()
                .any(|diff| matches!(diff.reason, ManifestDiffReason::HashMismatch { .. }))
        );
    }
}
