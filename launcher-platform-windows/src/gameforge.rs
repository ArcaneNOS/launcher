use std::collections::BTreeMap;
use std::path::PathBuf;
use std::sync::Arc;

use anyhow::{Context, Result, bail};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::windows::named_pipe::ServerOptions;
use tokio::sync::watch;
use tracing::{debug, info, warn};
use uuid::Uuid;

use crate::launch_process;

#[derive(Debug, Clone)]
pub struct GameforgeLauncherSettings {
    pub pipe_name: String,
    pub client_application_id: String,
    pub pipe_ready_timeout_ms: u64,
    pub kill_gameforge_client: bool,
    pub game_executable: String,
}

impl Default for GameforgeLauncherSettings {
    fn default() -> Self {
        Self {
            pipe_name: String::from("GameforgeClientJSONRPC"),
            client_application_id: String::from("d3b2a0c1-f0d0-4888-ae0b-1c5e1febdafb"),
            pipe_ready_timeout_ms: 5_000,
            kill_gameforge_client: true,
            game_executable: String::from("NostaleClientX.exe"),
        }
    }
}

#[derive(Debug, Clone)]
pub struct GameforgeEmulator {
    settings: Arc<GameforgeLauncherSettings>,
    account_name: Arc<str>,
    token: Arc<str>,
    install_path: PathBuf,
    game_language: i32,
    session_id: Arc<str>,
}

impl GameforgeEmulator {
    pub fn new(
        settings: GameforgeLauncherSettings,
        account_name: impl Into<String>,
        token: impl Into<String>,
        install_path: impl Into<PathBuf>,
        game_language: i32,
    ) -> Self {
        Self {
            settings: Arc::new(settings),
            account_name: Arc::<str>::from(account_name.into()),
            token: Arc::<str>::from(token.into()),
            install_path: install_path.into(),
            game_language,
            session_id: Arc::<str>::from(Uuid::new_v4().to_string()),
        }
    }

    pub fn session_id(&self) -> &str {
        &self.session_id
    }

    pub async fn spawn_pipe_server(&self) -> Result<watch::Sender<bool>> {
        let pipe_name = format!(r"\\.\pipe\{}", self.settings.pipe_name);
        let account_name = self.account_name.clone();
        let token = self.token.clone();
        let session_id = self.session_id.clone();
        let (shutdown_tx, mut shutdown_rx) = watch::channel(false);
        let (ready_tx, ready_rx) =
            tokio::sync::oneshot::channel::<std::result::Result<(), String>>();

        tokio::spawn(async move {
            let mut ready_tx = Some(ready_tx);
            loop {
                let server = match ServerOptions::new().create(&pipe_name) {
                    Ok(server) => {
                        if let Some(ready_tx) = ready_tx.take() {
                            let _ = ready_tx.send(Ok(()));
                        }
                        server
                    }
                    Err(error) => {
                        if let Some(ready_tx) = ready_tx.take() {
                            let _ = ready_tx.send(Err(error.to_string()));
                        }
                        warn!("failed to create named pipe server: {error}");
                        break;
                    }
                };

                tokio::select! {
                    changed = shutdown_rx.changed() => {
                        if changed.is_ok() && *shutdown_rx.borrow() {
                            break;
                        }
                    }
                    connection = server.connect() => {
                        if let Err(error) = connection {
                            warn!("pipe connect failed: {error}");
                            continue;
                        }
                        let mut server = server;
                        let mut buffer = vec![0u8; 4096];
                        loop {
                            let bytes_read = match server.read(&mut buffer).await {
                                Ok(bytes_read) => bytes_read,
                                Err(error) => {
                                    warn!("pipe read failed: {error}");
                                    break;
                                }
                            };
                            if bytes_read == 0 {
                                break;
                            }

                            let request = String::from_utf8_lossy(&buffer[..bytes_read]).into_owned();
                            debug!("gameforge request: {request}");
                            let response = process_json_rpc_request(&request, &account_name, &token, &session_id);
                            if response.is_empty() {
                                continue;
                            }

                            if let Err(error) = server.write_all(response.as_bytes()).await {
                                warn!("pipe write failed: {error}");
                                break;
                            }
                        }
                    }
                }
            }
        });

        match ready_rx.await {
            Ok(Ok(())) => {}
            Ok(Err(error)) => bail!("failed to create named pipe server: {error}"),
            Err(_) => bail!("named pipe server stopped before becoming ready"),
        }

        Ok(shutdown_tx)
    }

    pub fn launch_game(&self) -> Result<std::process::Child> {
        let executable = self.install_path.join(&self.settings.game_executable);
        let args = vec![String::from("gf"), self.game_language.to_string()];
        let env = BTreeMap::from([
            (
                String::from("_TNT_CLIENT_APPLICATION_ID"),
                self.settings.client_application_id.clone(),
            ),
            (String::from("_TNT_SESSION_ID"), self.session_id.to_string()),
        ]);
        info!("launching game at {}", executable.display());
        launch_process(&executable, &self.install_path, &args, &env)
            .with_context(|| format!("failed to launch game from {}", self.install_path.display()))
    }
}

fn process_json_rpc_request(
    request: &str,
    account_name: &str,
    token: &str,
    session_id: &str,
) -> String {
    let Ok(value) = serde_json::from_str::<serde_json::Value>(request) else {
        return String::new();
    };

    let id = value.get("id").cloned().unwrap_or(serde_json::Value::Null);
    let jsonrpc = value
        .get("jsonrpc")
        .and_then(serde_json::Value::as_str)
        .unwrap_or("2.0");
    let method = value
        .get("method")
        .and_then(serde_json::Value::as_str)
        .unwrap_or_default();
    let result = match method {
        "ClientLibrary.isClientRunning" => serde_json::Value::String(String::from("true")),
        "ClientLibrary.initSession" => serde_json::Value::String(
            value
                .get("params")
                .and_then(|params| params.get("sessionId"))
                .and_then(serde_json::Value::as_str)
                .unwrap_or(session_id)
                .to_owned(),
        ),
        "ClientLibrary.queryAuthorizationCode" => serde_json::Value::String(token.to_owned()),
        "ClientLibrary.queryGameAccountName" => serde_json::Value::String(account_name.to_owned()),
        _ => return String::new(),
    };

    serde_json::json!({
        "id": id,
        "jsonrpc": jsonrpc,
        "result": result,
    })
    .to_string()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn responds_to_gameforge_methods() {
        let request = r#"{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryGameAccountName"}"#;
        let response = process_json_rpc_request(request, "Player", "token", "session-id");
        assert!(response.contains("Player"));
    }

    #[tokio::test]
    async fn pipe_server_accepts_client_immediately_after_spawn_returns() {
        use tokio::io::{AsyncReadExt, AsyncWriteExt};
        use tokio::net::windows::named_pipe::ClientOptions;

        let pipe_name = format!("ArcaneLauncherTest{}", Uuid::new_v4().simple());
        let settings = GameforgeLauncherSettings {
            pipe_name: pipe_name.clone(),
            ..GameforgeLauncherSettings::default()
        };
        let emulator = GameforgeEmulator::new(settings, "Player", "token", ".", 0);
        let shutdown = emulator.spawn_pipe_server().await.unwrap();

        let pipe_path = format!(r"\\.\pipe\{pipe_name}");
        let mut client = ClientOptions::new().open(pipe_path).unwrap();
        client
            .write_all(
                br#"{"id":1,"jsonrpc":"2.0","method":"ClientLibrary.queryAuthorizationCode"}"#,
            )
            .await
            .unwrap();

        let mut response = vec![0; 512];
        let bytes_read = client.read(&mut response).await.unwrap();
        let response = String::from_utf8_lossy(&response[..bytes_read]);

        assert!(response.contains("token"));

        let _ = shutdown.send(true);
    }
}
