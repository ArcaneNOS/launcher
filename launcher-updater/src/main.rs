use std::env;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::time::{Duration, Instant};

use anyhow::{Context, Result, bail};
use launcher_core::compute_sha256;
use tokio::io::AsyncWriteExt;
use tracing::info;
use tracing_subscriber::FmtSubscriber;

#[tokio::main]
async fn main() -> Result<()> {
    let subscriber = FmtSubscriber::builder()
        .with_ansi(false)
        .with_target(false)
        .finish();
    let _ = tracing::subscriber::set_global_default(subscriber);

    let args = parse_args(env::args().skip(1).collect());
    let package = args
        .get("package")
        .cloned()
        .context("missing --package <path-or-url>")?;
    let target = PathBuf::from(
        args.get("target")
            .cloned()
            .context("missing --target <path>")?,
    );
    let restart = args.get("restart").cloned();
    let expected_sha256 = args.get("sha256").cloned();

    let package_path = if package.starts_with("http://") || package.starts_with("https://") {
        download_package(&package).await?
    } else {
        PathBuf::from(package)
    };

    if let Some(expected_sha256) = expected_sha256 {
        let actual = compute_sha256(&package_path).await?;
        if !actual.eq_ignore_ascii_case(&expected_sha256) {
            bail!(
                "package hash mismatch for {}: expected {}, got {}",
                package_path.display(),
                expected_sha256,
                actual
            );
        }
    }

    wait_for_target_release(&target, Duration::from_secs(30))?;
    apply_update(&package_path, &target).await?;

    if let Some(restart_target) = restart {
        let _ = Command::new(restart_target).spawn();
    }

    info!("update applied to {}", target.display());
    Ok(())
}

fn parse_args(args: Vec<String>) -> std::collections::BTreeMap<String, String> {
    let mut parsed = std::collections::BTreeMap::new();
    let mut index = 0usize;
    while index < args.len() {
        let key = args[index].trim_start_matches('-').to_owned();
        if index + 1 < args.len() && !args[index + 1].starts_with("--") {
            parsed.insert(key, args[index + 1].clone());
            index += 2;
        } else {
            parsed.insert(key, String::new());
            index += 1;
        }
    }
    parsed
}

async fn download_package(url: &str) -> Result<PathBuf> {
    let response = reqwest::get(url).await?;
    if !response.status().is_success() {
        bail!(
            "failed to download package from {}: {}",
            url,
            response.status()
        );
    }

    let temp_dir = env::temp_dir().join("arcane-launcher-updater");
    tokio::fs::create_dir_all(&temp_dir).await?;
    let package_path = temp_dir.join("ArcaneLauncher.exe");
    let bytes = response.bytes().await?;
    let mut file = tokio::fs::File::create(&package_path).await?;
    file.write_all(&bytes).await?;
    file.flush().await?;
    Ok(package_path)
}

fn wait_for_target_release(target: &Path, timeout: Duration) -> Result<()> {
    let started = Instant::now();
    while started.elapsed() < timeout {
        match std::fs::OpenOptions::new().write(true).open(target) {
            Ok(file) => {
                drop(file);
                return Ok(());
            }
            Err(_) => std::thread::sleep(Duration::from_millis(250)),
        }
    }
    bail!("target {} remained locked", target.display())
}

async fn apply_update(package_path: &Path, target: &Path) -> Result<()> {
    if let Some(parent) = target.parent() {
        tokio::fs::create_dir_all(parent).await?;
    }

    let backup = target.with_extension("old.exe");
    if target.exists() {
        if backup.exists() {
            let _ = tokio::fs::remove_file(&backup).await;
        }
        tokio::fs::rename(target, &backup)
            .await
            .with_context(|| format!("failed to back up {}", target.display()))?;
    }

    tokio::fs::copy(package_path, target)
        .await
        .with_context(|| {
            format!(
                "failed to copy {} to {}",
                package_path.display(),
                target.display()
            )
        })?;
    Ok(())
}
