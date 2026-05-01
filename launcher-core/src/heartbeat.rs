use anyhow::{Result, bail};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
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

#[cfg(test)]
mod tests {
    use super::*;

    #[tokio::test]
    async fn heartbeat_uses_legacy_localhost_contract() {
        use serde_json::json;
        use wiremock::matchers::{body_json, method, path};
        use wiremock::{Mock, MockServer, ResponseTemplate};

        let server = MockServer::start().await;
        Mock::given(method("POST"))
            .and(path("/api/session/heartbeat"))
            .and(body_json(json!({
                "Hwid": "machine-id",
                "Token": "session-token"
            })))
            .respond_with(ResponseTemplate::new(200).set_body_json(json!({
                "valid": true,
                "message": null
            })))
            .mount(&server)
            .await;

        let client = HeartbeatClient::new(server.uri()).unwrap();
        let status = client
            .send(&HeartbeatRequest {
                hwid: String::from("machine-id"),
                token: String::from("session-token"),
            })
            .await
            .unwrap();

        assert!(status.valid);
    }
}
