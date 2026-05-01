use std::collections::BTreeMap;
use std::path::Path;
use std::process::{Child, Command, Stdio};

use anyhow::{Context, Result, bail};

pub fn launch_process(
    executable: &Path,
    working_directory: &Path,
    args: &[String],
    environment: &BTreeMap<String, String>,
) -> Result<Child> {
    if !executable.exists() {
        bail!("executable not found: {}", executable.display());
    }

    let mut command = Command::new(executable);
    command
        .current_dir(working_directory)
        .args(args)
        .stdin(Stdio::null())
        .stdout(Stdio::null())
        .stderr(Stdio::null());

    for (key, value) in environment {
        command.env(key, value);
    }

    command
        .spawn()
        .with_context(|| format!("failed to launch {}", executable.display()))
}
