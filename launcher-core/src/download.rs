use std::path::Path;
use std::time::Instant;

use anyhow::{Context, Result, bail};
use futures::StreamExt;
use serde::{Deserialize, Serialize};
use tokio::io::AsyncWriteExt;

use crate::{GameManifest, compute_sha256, diff_install};

#[derive(Debug, Clone, PartialEq, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct DownloadProgress {
    pub file_name: String,
    pub bytes_downloaded: u64,
    pub total_bytes: u64,
    pub speed_bytes_per_second: f64,
    pub estimated_time_remaining_seconds: Option<u64>,
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct DownloadOutcome {
    pub downloaded_files: usize,
    pub skipped_files: usize,
    pub total_bytes: u64,
}

#[derive(Clone)]
pub struct DownloadService {
    client: reqwest::Client,
}

impl DownloadService {
    pub fn new() -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(120))
            .build()
            .context("failed to build download client")?;
        Ok(Self { client })
    }

    pub async fn sync_manifest<F>(
        &self,
        manifest: &GameManifest,
        install_path: &Path,
        mut on_progress: F,
    ) -> Result<DownloadOutcome>
    where
        F: FnMut(DownloadProgress) + Send,
    {
        let mut outcome = DownloadOutcome::default();
        let diffs = diff_install(manifest, install_path).await?;
        outcome.skipped_files = manifest.files.len().saturating_sub(diffs.len());
        outcome.total_bytes = diffs.iter().map(|diff| diff.file.size).sum();

        let mut downloaded_bytes = 0u64;
        for diff in diffs {
            let Some(url) = diff.file.download_url.as_deref() else {
                bail!(
                    "manifest entry {} is missing a download URL",
                    diff.file.path
                );
            };

            if let Some(parent) = diff.local_path.parent() {
                tokio::fs::create_dir_all(parent)
                    .await
                    .with_context(|| format!("failed to create {}", parent.display()))?;
            }

            let mut file = tokio::fs::File::create(&diff.local_path)
                .await
                .with_context(|| format!("failed to create {}", diff.local_path.display()))?;
            let started = Instant::now();

            let response = self.client.get(url).send().await?;
            if !response.status().is_success() {
                bail!(
                    "download failed for {} with status {}",
                    diff.file.path,
                    response.status()
                );
            }

            let mut file_downloaded = 0u64;
            let mut stream = response.bytes_stream();
            while let Some(chunk) = stream.next().await {
                let chunk = chunk?;
                file.write_all(&chunk).await?;
                file_downloaded += chunk.len() as u64;
                let elapsed = started.elapsed().as_secs_f64().max(0.001);
                let speed = file_downloaded as f64 / elapsed;
                let remaining_bytes = outcome
                    .total_bytes
                    .saturating_sub(downloaded_bytes + file_downloaded);
                let remaining = if speed > 0.0 {
                    Some((remaining_bytes as f64 / speed).ceil() as u64)
                } else {
                    None
                };

                on_progress(DownloadProgress {
                    file_name: diff.file.path.clone(),
                    bytes_downloaded: downloaded_bytes + file_downloaded,
                    total_bytes: outcome.total_bytes,
                    speed_bytes_per_second: speed,
                    estimated_time_remaining_seconds: remaining,
                });
            }

            file.flush().await?;

            let hash = compute_sha256(&diff.local_path).await?;
            if !hash.eq_ignore_ascii_case(&diff.file.hash) {
                bail!("download hash mismatch for {}", diff.file.path);
            }

            downloaded_bytes += file_downloaded;
            outcome.downloaded_files += 1;
        }

        Ok(outcome)
    }
}
