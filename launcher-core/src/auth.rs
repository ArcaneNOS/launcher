use std::path::{Path, PathBuf};
use std::sync::Arc;

use anyhow::{Context, Result, bail};
use async_trait::async_trait;
use base64::Engine;
use base64::engine::general_purpose::URL_SAFE_NO_PAD;
use chrono::{DateTime, Duration, TimeZone, Utc};
use serde::{Deserialize, Serialize};
use tokio::fs;

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct DeviceDescriptor {
    pub hwid: String,
    pub is_virtual_machine: bool,
    pub vm_type: Option<String>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct LoginRequest {
    pub username: String,
    pub password: String,
    pub device: DeviceDescriptor,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RefreshRequest {
    pub refresh_token: String,
    pub device: DeviceDescriptor,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct AuthTokens {
    pub access_token: String,
    pub refresh_token: String,
    pub access_expires_at: DateTime<Utc>,
    pub refresh_expires_at: Option<DateTime<Utc>>,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct AuthSession {
    pub account_name: String,
    pub account_id: Option<i64>,
    pub tokens: AuthTokens,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RememberedSession {
    pub account_name: String,
    pub account_id: Option<i64>,
    pub username_hint: String,
    pub refresh_token: String,
    pub refresh_expires_at: Option<DateTime<Utc>>,
    pub auto_login_enabled: bool,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct LoginResponse {
    pub access_token: String,
    pub refresh_token: String,
    pub account_name: String,
    pub account_id: Option<i64>,
    pub expires_at: Option<DateTime<Utc>>,
    pub refresh_expires_at: Option<DateTime<Utc>>,
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "PascalCase")]
struct LegacyLoginRequest<'a> {
    username: &'a str,
    password: &'a str,
    hwid: &'a str,
    is_virtual_machine: bool,
    vm_type: Option<&'a str>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
struct LegacyLoginResponse {
    success: bool,
    token: Option<String>,
    account_name: Option<String>,
    account_id: Option<i64>,
    error: Option<String>,
}

impl LegacyLoginResponse {
    fn into_login_response(self) -> Result<LoginResponse> {
        if !self.success {
            bail!(
                "{}",
                self.error
                    .unwrap_or_else(|| String::from("authentication failed"))
            );
        }

        let access_token = self.token.with_context(|| {
            self.error
                .unwrap_or_else(|| String::from("missing auth token"))
        })?;
        let expires_at =
            jwt_expiry(&access_token).unwrap_or_else(|_| Utc::now() + Duration::hours(12));

        Ok(LoginResponse {
            access_token: access_token.clone(),
            // The current localhost API returns a single game/session token.
            refresh_token: access_token,
            account_name: self.account_name.unwrap_or_default(),
            account_id: self.account_id,
            expires_at: Some(expires_at),
            refresh_expires_at: None,
        })
    }
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct RefreshResponse {
    pub access_token: String,
    pub refresh_token: Option<String>,
    pub expires_at: Option<DateTime<Utc>>,
    pub refresh_expires_at: Option<DateTime<Utc>>,
}

#[async_trait]
pub trait AuthApi: Send + Sync {
    async fn login(&self, request: LoginRequest) -> Result<LoginResponse>;
    async fn refresh(&self, request: RefreshRequest) -> Result<RefreshResponse>;
}

#[derive(Clone)]
pub struct HttpAuthApi {
    client: reqwest::Client,
    base_url: Arc<str>,
}

impl HttpAuthApi {
    pub fn new(base_url: impl Into<String>) -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(30))
            .build()
            .context("failed to build auth http client")?;
        Ok(Self {
            client,
            base_url: Arc::<str>::from(base_url.into()),
        })
    }

    fn login_url(&self) -> String {
        format!("{}/api/auth/login", self.base_url.trim_end_matches('/'))
    }

    fn refresh_url(&self) -> String {
        format!("{}/api/auth/refresh", self.base_url.trim_end_matches('/'))
    }
}

#[async_trait]
impl AuthApi for HttpAuthApi {
    async fn login(&self, request: LoginRequest) -> Result<LoginResponse> {
        let response = self
            .client
            .post(self.login_url())
            .json(&LegacyLoginRequest {
                username: &request.username,
                password: &request.password,
                hwid: &request.device.hwid,
                is_virtual_machine: request.device.is_virtual_machine,
                vm_type: request.device.vm_type.as_deref(),
            })
            .send()
            .await?;
        let status = response.status();
        let body = response.bytes().await?;

        if !status.is_success() {
            if let Ok(error_response) = serde_json::from_slice::<LegacyLoginResponse>(&body) {
                if let Some(error) = error_response.error {
                    bail!("{error}");
                }
            }

            bail!("authentication failed with status {status}");
        }

        serde_json::from_slice::<LegacyLoginResponse>(&body)
            .context("failed to parse auth response")?
            .into_login_response()
    }

    async fn refresh(&self, request: RefreshRequest) -> Result<RefreshResponse> {
        let response = self
            .client
            .post(self.refresh_url())
            .json(&request)
            .send()
            .await?;
        if !response.status().is_success() {
            bail!("refresh failed with status {}", response.status());
        }
        Ok(response.json().await?)
    }
}

#[derive(Debug, Clone)]
pub struct SessionStore {
    path: PathBuf,
}

impl SessionStore {
    pub fn new(path: impl Into<PathBuf>) -> Self {
        Self { path: path.into() }
    }

    pub fn path(&self) -> &Path {
        &self.path
    }

    pub async fn load(&self) -> Result<Option<RememberedSession>> {
        if !self.path.exists() {
            return Ok(None);
        }

        let bytes = fs::read(&self.path)
            .await
            .with_context(|| format!("failed to read session store {}", self.path.display()))?;
        Ok(Some(
            serde_json::from_slice(&bytes).context("failed to parse stored session")?,
        ))
    }

    pub async fn save(&self, session: &RememberedSession) -> Result<()> {
        if let Some(parent) = self.path.parent() {
            fs::create_dir_all(parent).await?;
        }
        let bytes = serde_json::to_vec_pretty(session).context("failed to serialize session")?;
        fs::write(&self.path, bytes)
            .await
            .with_context(|| format!("failed to write session store {}", self.path.display()))?;
        Ok(())
    }

    pub async fn clear(&self) -> Result<()> {
        if self.path.exists() {
            fs::remove_file(&self.path).await?;
        }
        Ok(())
    }
}

#[derive(Debug, Clone)]
pub struct AuthStateMachine {
    current: Option<AuthSession>,
    refresh_hint: Option<RememberedSession>,
    skew: Duration,
}

impl Default for AuthStateMachine {
    fn default() -> Self {
        Self {
            current: None,
            refresh_hint: None,
            skew: Duration::seconds(30),
        }
    }
}

impl AuthStateMachine {
    pub fn current(&self) -> Option<&AuthSession> {
        self.current.as_ref()
    }

    pub fn remembered(&self) -> Option<&RememberedSession> {
        self.refresh_hint.as_ref()
    }

    pub fn hydrate_remembered(&mut self, remembered: Option<RememberedSession>) {
        self.refresh_hint = remembered;
    }

    pub fn clear(&mut self) {
        self.current = None;
    }

    pub fn apply_login_response(
        &mut self,
        username_hint: &str,
        auto_login_enabled: bool,
        response: LoginResponse,
    ) -> Result<RememberedSession> {
        let access_expires_at = response
            .expires_at
            .or_else(|| jwt_expiry(&response.access_token).ok())
            .context("missing access token expiry")?;

        let session = AuthSession {
            account_name: response.account_name.clone(),
            account_id: response.account_id,
            tokens: AuthTokens {
                access_token: response.access_token,
                refresh_token: response.refresh_token.clone(),
                access_expires_at,
                refresh_expires_at: response.refresh_expires_at,
            },
        };

        let remembered = RememberedSession {
            account_name: response.account_name,
            account_id: response.account_id,
            username_hint: username_hint.to_owned(),
            refresh_token: response.refresh_token,
            refresh_expires_at: response.refresh_expires_at,
            auto_login_enabled,
        };

        self.current = Some(session);
        self.refresh_hint = Some(remembered.clone());
        Ok(remembered)
    }

    pub fn is_access_token_expired(&self) -> bool {
        self.current
            .as_ref()
            .map(|session| Utc::now() + self.skew >= session.tokens.access_expires_at)
            .unwrap_or(true)
    }

    pub fn can_attempt_auto_login(&self) -> bool {
        self.refresh_hint
            .as_ref()
            .map(|remembered| {
                remembered.auto_login_enabled
                    && remembered
                        .refresh_expires_at
                        .map(|expiry| Utc::now() < expiry)
                        .unwrap_or(true)
            })
            .unwrap_or(false)
    }

    pub async fn ensure_valid_access_token(
        &mut self,
        api: &dyn AuthApi,
        device: &DeviceDescriptor,
    ) -> Result<bool> {
        if !self.is_access_token_expired() {
            return Ok(true);
        }

        let Some(remembered) = self.refresh_hint.clone() else {
            return Ok(false);
        };

        if remembered
            .refresh_expires_at
            .map(|expiry| Utc::now() >= expiry)
            .unwrap_or(false)
        {
            return Ok(false);
        }

        let response = api
            .refresh(RefreshRequest {
                refresh_token: remembered.refresh_token.clone(),
                device: device.clone(),
            })
            .await?;

        let access_expires_at = response
            .expires_at
            .or_else(|| jwt_expiry(&response.access_token).ok())
            .context("missing refreshed access token expiry")?;

        let refresh_token = response
            .refresh_token
            .unwrap_or_else(|| remembered.refresh_token.clone());
        let updated_remembered = RememberedSession {
            refresh_token: refresh_token.clone(),
            refresh_expires_at: response
                .refresh_expires_at
                .or(remembered.refresh_expires_at),
            ..remembered
        };

        self.current = Some(AuthSession {
            account_name: updated_remembered.account_name.clone(),
            account_id: updated_remembered.account_id,
            tokens: AuthTokens {
                access_token: response.access_token,
                refresh_token,
                access_expires_at,
                refresh_expires_at: updated_remembered.refresh_expires_at,
            },
        });
        self.refresh_hint = Some(updated_remembered);
        Ok(true)
    }
}

pub fn jwt_expiry(token: &str) -> Result<DateTime<Utc>> {
    let payload = token
        .split('.')
        .nth(1)
        .context("missing jwt payload section")?;
    let payload = URL_SAFE_NO_PAD
        .decode(payload.as_bytes())
        .context("failed to base64url decode jwt payload")?;
    let json: serde_json::Value =
        serde_json::from_slice(&payload).context("failed to parse jwt payload")?;
    let exp = json
        .get("exp")
        .and_then(serde_json::Value::as_i64)
        .context("missing jwt exp claim")?;
    Utc.timestamp_opt(exp, 0)
        .single()
        .context("invalid jwt exp timestamp")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn jwt_with_exp(exp: i64) -> String {
        let header = URL_SAFE_NO_PAD.encode(br#"{"alg":"HS256","typ":"JWT"}"#);
        let payload = URL_SAFE_NO_PAD.encode(format!(r#"{{"exp":{exp}}}"#).as_bytes());
        format!("{header}.{payload}.signature")
    }

    #[test]
    fn parses_jwt_expiry() {
        let token = jwt_with_exp(1_893_456_000);
        let expiry = jwt_expiry(&token).unwrap();
        assert_eq!(expiry.timestamp(), 1_893_456_000);
    }

    #[test]
    fn remembers_session_without_password_storage() {
        let mut auth = AuthStateMachine::default();
        let response = LoginResponse {
            access_token: jwt_with_exp(Utc::now().timestamp() + 3600),
            refresh_token: String::from("refresh-token"),
            account_name: String::from("ArcaneUser"),
            account_id: Some(42),
            expires_at: None,
            refresh_expires_at: Some(Utc::now() + Duration::days(7)),
        };

        let remembered = auth
            .apply_login_response("arcane@example.com", true, response)
            .unwrap();
        assert_eq!(remembered.username_hint, "arcane@example.com");
        assert_eq!(remembered.refresh_token, "refresh-token");
        assert!(auth.current().is_some());
    }

    #[tokio::test]
    async fn http_login_uses_legacy_localhost_contract() {
        use serde_json::json;
        use wiremock::matchers::{body_json, method, path};
        use wiremock::{Mock, MockServer, ResponseTemplate};

        let server = MockServer::start().await;
        let token = jwt_with_exp(Utc::now().timestamp() + 3600);

        Mock::given(method("POST"))
            .and(path("/api/auth/login"))
            .and(body_json(json!({
                "Username": "admin",
                "Password": "secret",
                "Hwid": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                "IsVirtualMachine": false,
                "VmType": null
            })))
            .respond_with(ResponseTemplate::new(200).set_body_json(json!({
                "success": true,
                "token": token,
                "accountName": "admin",
                "accountId": 1,
                "error": null
            })))
            .mount(&server)
            .await;

        let api = HttpAuthApi::new(server.uri()).unwrap();
        let response = api
            .login(LoginRequest {
                username: String::from("admin"),
                password: String::from("secret"),
                device: DeviceDescriptor {
                    hwid: String::from(
                        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    ),
                    is_virtual_machine: false,
                    vm_type: None,
                },
            })
            .await
            .unwrap();

        assert_eq!(response.access_token, token);
        assert_eq!(response.account_name, "admin");
        assert_eq!(response.account_id, Some(1));
    }

    #[tokio::test]
    async fn http_login_surfaces_legacy_error_body() {
        use serde_json::json;
        use wiremock::matchers::{method, path};
        use wiremock::{Mock, MockServer, ResponseTemplate};

        let server = MockServer::start().await;
        Mock::given(method("POST"))
            .and(path("/api/auth/login"))
            .respond_with(ResponseTemplate::new(401).set_body_json(json!({
                "success": false,
                "token": null,
                "accountName": null,
                "accountId": 0,
                "error": "Invalid username or password"
            })))
            .mount(&server)
            .await;

        let api = HttpAuthApi::new(server.uri()).unwrap();
        let error = api
            .login(LoginRequest {
                username: String::from("admin"),
                password: String::from("wrong"),
                device: DeviceDescriptor {
                    hwid: String::from(
                        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    ),
                    is_virtual_machine: false,
                    vm_type: None,
                },
            })
            .await
            .unwrap_err();

        assert!(error.to_string().contains("Invalid username or password"));
    }

    #[test]
    fn legacy_opaque_token_can_start_session() {
        let response = LegacyLoginResponse {
            success: true,
            token: Some(String::from("opaque-localhost-token")),
            account_name: Some(String::from("admin")),
            account_id: Some(1),
            error: None,
        }
        .into_login_response()
        .unwrap();

        let mut auth = AuthStateMachine::default();
        let remembered = auth
            .apply_login_response("admin", true, response)
            .expect("opaque localhost token should be accepted");

        assert_eq!(remembered.refresh_token, "opaque-localhost-token");
        assert_eq!(
            auth.current().unwrap().tokens.access_token,
            "opaque-localhost-token"
        );
    }
}
