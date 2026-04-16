use anyhow::{Result, bail};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct HeartbeatRequest {
    pub hwid: String,
    pub token: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct HeartbeatStatus {
    pub valid: bool,
    pub message: Option<String>,
}

#[derive(Clone)]
pub struct HeartbeatClient {
    client: reqwest::Client,
    base_url: String,
}

impl HeartbeatClient {
    pub fn new(base_url: impl Into<String>) -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(10))
            .build()?;
        Ok(Self {
            client,
            base_url: base_url.into(),
        })
    }

    pub async fn send(&self, request: &HeartbeatRequest) -> Result<HeartbeatStatus> {
        let url = format!(
            "{}/api/session/heartbeat",
            self.base_url.trim_end_matches('/')
        );
        let response = self.client.post(url).json(request).send().await?;
        if !response.status().is_success() {
            if response.status() == reqwest::StatusCode::UNAUTHORIZED
                || response.status() == reqwest::StatusCode::FORBIDDEN
            {
                return Ok(HeartbeatStatus {
                    valid: false,
                    message: Some(String::from("Session invalidated")),
                });
            }
            bail!("heartbeat failed with status {}", response.status());
        }

        Ok(response.json().await?)
    }
}
