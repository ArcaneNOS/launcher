#![windows_subsystem = "windows"]

use std::collections::HashMap;
use std::fs::OpenOptions;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::Duration;

use anyhow::{Context, Result};
use launcher_core::{
    AuthApi, AuthStateMachine, DeviceDescriptor, DownloadProgress, DownloadService, GameAction,
    GameManifest, GameState, GameStateMachine, HeartbeatClient, HeartbeatRequest, HttpAuthApi,
    LOCAL_OVERRIDE_EXECUTABLE, LatestNewsInfo, LauncherSettings, LocalizationService,
    ManifestApiClient, NewsApiClient, NewsCarousel, RememberedSession, SettingsStore,
    SocialLinksSettings, TEMPORARY_GAME_UPDATES_ENABLED, UpdateApiClient, decode_file, encode_file,
    verify_signed_manifest,
};
use launcher_platform_windows::{
    GameforgeEmulator, GameforgeLauncherSettings, LauncherPaths, MachineFingerprint,
    SingleInstanceGuard, fingerprint_machine, open_url, protect_bytes, unprotect_bytes,
};
use parking_lot::Mutex;
use slint::winit_030::{EventResult, WinitWindowAccessor, winit};
use tokio::runtime::Runtime;
use tokio::sync::watch;
use tracing::{info, warn};
use tracing_subscriber::FmtSubscriber;

slint::include_modules!();

#[derive(Debug, Clone, Default)]
struct CachedImage {
    width: u32,
    height: u32,
    rgba: Vec<u8>,
}

#[derive(Debug)]
struct AppModel {
    settings: LauncherSettings,
    localization: LocalizationService,
    social_links: SocialLinksSettings,
    auth: AuthStateMachine,
    game: GameStateMachine,
    news: NewsCarousel,
    news_images: HashMap<String, CachedImage>,
    machine: MachineFingerprint,
    download_status: String,
    download_progress: i32,
    update_banner: String,
    current_manifest: Option<GameManifest>,
    heartbeat_stop: Option<watch::Sender<bool>>,
    game_pipe_stop: Option<watch::Sender<bool>>,
    last_error: String,
}

#[derive(Clone)]
struct DesktopApp {
    runtime: Arc<Runtime>,
    state: Arc<Mutex<AppModel>>,
    paths: LauncherPaths,
    ui: slint::Weak<AppWindow>,
}

impl DesktopApp {
    fn new(
        runtime: Arc<Runtime>,
        ui: slint::Weak<AppWindow>,
        paths: LauncherPaths,
        settings: LauncherSettings,
        localization: LocalizationService,
        social_links: SocialLinksSettings,
        machine: MachineFingerprint,
    ) -> Self {
        let state = AppModel {
            settings,
            localization,
            social_links,
            auth: AuthStateMachine::default(),
            game: GameStateMachine::default(),
            news: NewsCarousel::default(),
            news_images: HashMap::new(),
            machine,
            download_status: String::from("Idle"),
            download_progress: 0,
            update_banner: String::new(),
            current_manifest: None,
            heartbeat_stop: None,
            game_pipe_stop: None,
            last_error: String::new(),
        };

        Self {
            runtime,
            state: Arc::new(Mutex::new(state)),
            paths,
            ui,
        }
    }

    fn bind_callbacks(&self, ui: &AppWindow) {
        let app = self.clone();
        ui.on_login_requested(move || {
            let Some(ui) = app.ui.upgrade() else {
                return;
            };
            app.login(
                ui.get_username().to_string(),
                ui.get_password().to_string(),
                ui.get_remember_me(),
                ui.get_auto_login(),
            );
        });

        let app = self.clone();
        ui.on_logout_requested(move || {
            app.logout();
        });

        let app = self.clone();
        ui.on_play_requested(move || {
            app.play();
        });

        let app = self.clone();
        ui.on_save_settings_requested(move || {
            let Some(ui) = app.ui.upgrade() else {
                return;
            };
            app.save_settings(
                ui.get_install_path().to_string(),
                ui.get_launcher_language().to_string(),
                ui.get_fullscreen_enabled(),
                ui.get_graphics_mode().to_string(),
                ui.get_screen_size().to_string(),
                ui.get_screen_bit_depth(),
                ui.get_sound_fx_enabled(),
                ui.get_sound_bgm_enabled(),
                ui.get_sound_3d_enabled(),
                ui.get_fps_limit_value().round() as i32,
            );
        });

        let app = self.clone();
        ui.on_open_settings_requested(move || {
            app.open_settings();
        });

        let app = self.clone();
        ui.on_reset_settings_requested(move || {
            app.reset_settings();
        });

        let app = self.clone();
        ui.on_close_settings_requested(move || {
            if let Some(ui) = app.ui.upgrade() {
                ui.set_settings_visible(false);
            }
        });

        let app = self.clone();
        ui.on_close_requested(move || {
            app.request_close();
        });

        let app = self.clone();
        ui.on_select_news(move |index| {
            app.select_news(index as usize);
        });

        let app = self.clone();
        ui.on_social_requested(move |kind| {
            app.open_social(kind.to_string());
        });

        let app = self.clone();
        let cursor_position = Arc::new(Mutex::new(None::<(f64, f64)>));
        let drag_cursor_position = cursor_position.clone();
        ui.window()
            .on_winit_window_event(move |window, event| match event {
                winit::event::WindowEvent::CursorMoved { position, .. } => {
                    *drag_cursor_position.lock() = Some((position.x, position.y));
                    EventResult::Propagate
                }
                winit::event::WindowEvent::CursorLeft { .. } => {
                    *drag_cursor_position.lock() = None;
                    EventResult::Propagate
                }
                winit::event::WindowEvent::MouseInput {
                    state: winit::event::ElementState::Pressed,
                    button: winit::event::MouseButton::Left,
                    ..
                } => {
                    let Some((x, y)) = *drag_cursor_position.lock() else {
                        return EventResult::Propagate;
                    };

                    if app.is_drag_hit_region(window, x, y) {
                        if let Err(error) = begin_native_window_drag(window) {
                            warn!("failed to begin native window drag: {error}");
                        }
                        EventResult::Propagate
                    } else {
                        EventResult::Propagate
                    }
                }
                _ => EventResult::Propagate,
            });

        let app = self.clone();
        ui.window().on_close_requested(move || {
            if app.can_close_launcher() {
                slint::CloseRequestResponse::HideWindow
            } else {
                app.update_error(String::from("Close the game before closing the launcher."));
                slint::CloseRequestResponse::KeepWindowShown
            }
        });
    }

    fn initialize(&self) -> Result<()> {
        let settings_store = SettingsStore::new(&self.paths.settings_path);
        let mut loaded_settings = self
            .runtime
            .block_on(settings_store.load())
            .unwrap_or_default();
        if let Some(config_path) = loaded_settings.game_config_path() {
            if config_path.exists() {
                let _ = decode_file(&config_path, &mut loaded_settings);
                loaded_settings.apply_temporary_mode();
            }
        }
        let remembered = self
            .runtime
            .block_on(load_encrypted_session(&self.paths.session_path))?;

        {
            let mut state = self.state.lock();
            state.settings = loaded_settings.clone();
            if !loaded_settings.language.trim().is_empty() {
                let _ = state.localization.set_language(&loaded_settings.language);
            }
            state.game.set_cached_state(
                loaded_settings.cached_game_state,
                loaded_settings.cached_installed_version.clone(),
                loaded_settings.install_path.clone(),
            );
            state.auth.hydrate_remembered(remembered.clone());
        }

        if let Some(ui) = self.ui.upgrade() {
            if let Some(remembered) = remembered {
                ui.set_username(remembered.username_hint.into());
                ui.set_remember_me(true);
                ui.set_auto_login(remembered.auto_login_enabled);
            }
        }

        self.refresh_ui();
        self.spawn_startup_tasks();
        Ok(())
    }

    fn spawn_startup_tasks(&self) {
        let app = self.clone();
        self.runtime.spawn(async move {
            if let Err(error) = app.load_news().await {
                warn!("failed to load news: {error}");
            }
        });

        let app = self.clone();
        self.runtime.spawn(async move {
            if let Err(error) = app.check_for_launcher_updates().await {
                warn!("failed to check launcher updates: {error}");
            }
        });

        let app = self.clone();
        self.runtime.spawn(async move {
            if let Err(error) = app.reconcile_game_state().await {
                warn!("failed to reconcile game state: {error}");
            }
        });

        let app = self.clone();
        self.runtime.spawn(async move {
            if let Err(error) = app.try_auto_login().await {
                warn!("auto-login failed: {error}");
            }
        });
    }

    fn refresh_ui(&self) {
        let Some(ui) = self.ui.upgrade() else {
            return;
        };

        let state = self.state.lock();
        let logged_in = state.auth.current().is_some();
        let current_news = state.news.current().cloned().unwrap_or_default();
        let thumbnails = state.news.thumbnails();
        let thumb_1 = thumbnails
            .first()
            .map(|item| item.title.clone())
            .unwrap_or_default();
        let thumb_2 = thumbnails
            .get(1)
            .map(|item| item.title.clone())
            .unwrap_or_default();
        let thumb_3 = thumbnails
            .get(2)
            .map(|item| item.title.clone())
            .unwrap_or_default();
        let logged_in_username = state
            .auth
            .current()
            .map(|session| session.account_name.clone())
            .or_else(|| {
                state
                    .auth
                    .remembered()
                    .map(|remembered| remembered.account_name.clone())
            })
            .filter(|value| !value.trim().is_empty())
            .unwrap_or_else(|| String::from("Account"));
        let news_image = image_for_url(&state.news_images, &current_news.image);
        let news_image_visible = !current_news.image.trim().is_empty()
            && state.news_images.contains_key(current_news.image.trim());
        let thumb_1_visible = thumbnails.first().is_some();
        let thumb_2_visible = thumbnails.get(1).is_some();
        let thumb_3_visible = thumbnails.get(2).is_some();
        let thumb_1_image = thumbnails
            .first()
            .map(|item| image_for_url(&state.news_images, &item.image))
            .unwrap_or_default();
        let thumb_2_image = thumbnails
            .get(1)
            .map(|item| image_for_url(&state.news_images, &item.image))
            .unwrap_or_default();
        let thumb_3_image = thumbnails
            .get(2)
            .map(|item| image_for_url(&state.news_images, &item.image))
            .unwrap_or_default();
        let launcher_language = language_display_name(&state.settings.language);

        ui.set_app_title(state.localization.get("AppTitle").into());
        ui.set_show_login_screen(!logged_in);
        ui.window().set_size(if logged_in {
            slint::PhysicalSize::new(1100, 700)
        } else {
            slint::PhysicalSize::new(557, 620)
        });
        ui.set_logged_in_username(logged_in_username.into());
        ui.set_play_button_text(play_button_text(&state.game, logged_in).into());
        ui.set_play_button_variant(play_button_variant(&state.game).into());
        ui.set_play_enabled(play_button_enabled(&state.game, logged_in));
        ui.set_install_path(state.settings.install_path.clone().into());
        ui.set_launcher_language(launcher_language.into());
        ui.set_fullscreen_enabled(state.settings.full_screen);
        ui.set_graphics_mode(state.settings.graphics_mode.clone().into());
        ui.set_screen_size(state.settings.screen_size.clone().into());
        ui.set_screen_bit_depth(state.settings.screen_bit_depth);
        ui.set_sound_fx_enabled(state.settings.sound_fx_enabled);
        ui.set_sound_bgm_enabled(state.settings.sound_bgm_enabled);
        ui.set_sound_3d_enabled(state.settings.sound3d_enabled);
        ui.set_fps_limit_value(state.settings.fps_limit as f32);
        ui.set_news_title(current_news.title.into());
        ui.set_news_summary(current_news.summary.into());
        ui.set_news_body(current_news.text.into());
        ui.set_news_image(news_image);
        ui.set_news_image_visible(news_image_visible);
        ui.set_news_thumb_1_image(thumb_1_image);
        ui.set_news_thumb_2_image(thumb_2_image);
        ui.set_news_thumb_3_image(thumb_3_image);
        ui.set_news_thumb_1(thumb_1.into());
        ui.set_news_thumb_2(thumb_2.into());
        ui.set_news_thumb_3(thumb_3.into());
        ui.set_news_thumb_1_visible(thumb_1_visible);
        ui.set_news_thumb_2_visible(thumb_2_visible);
        ui.set_news_thumb_3_visible(thumb_3_visible);
        ui.set_download_status(
            download_status_for_game(&state.game, &state.download_status).into(),
        );
        ui.set_download_progress(state.download_progress);
        ui.set_update_banner(state.update_banner.clone().into());
        ui.set_error_message(state.last_error.clone().into());
    }

    fn update_error(&self, message: impl Into<String>) {
        self.state.lock().last_error = message.into();
        self.refresh_ui();
    }

    fn clear_error(&self) {
        self.state.lock().last_error.clear();
        self.refresh_ui();
    }

    fn login(&self, username: String, password: String, remember_me: bool, auto_login: bool) {
        if username.trim().is_empty() || password.trim().is_empty() {
            self.update_error("Username and password are required.");
            return;
        }

        if let Some(ui) = self.ui.upgrade() {
            ui.set_is_logging_in(true);
        }
        self.clear_error();

        let app = self.clone();
        self.runtime.spawn(async move {
            let result = async {
                let settings = { app.state.lock().settings.clone() };
                let device = app.device_descriptor();
                let auth_api = HttpAuthApi::new(settings.auth_server_url.clone())?;
                let response = auth_api
                    .login(launcher_core::LoginRequest {
                        username: username.clone(),
                        password,
                        device,
                    })
                    .await;

                match response {
                    Ok(response) => {
                        let (remembered, settings_to_save) = {
                            let mut state = app.state.lock();
                            let remembered = state
                                .auth
                                .apply_login_response(&username, auto_login, response)
                                .context("failed to apply login response")?;
                            let selected_language = state.settings.language.clone();
                            state.settings.auto_login_enabled = auto_login;
                            state.settings.last_username = Some(username.clone());
                            if !selected_language.is_empty() {
                                let _ = state.localization.set_language(&selected_language);
                            }
                            (remembered, state.settings.clone())
                        };

                        if remember_me {
                            save_encrypted_session(&app.paths.session_path, &remembered).await?;
                        } else {
                            clear_session(&app.paths.session_path).await?;
                            app.state.lock().auth.hydrate_remembered(None);
                        }

                        SettingsStore::new(&app.paths.settings_path)
                            .save(&settings_to_save)
                            .await?;

                        app.start_heartbeat_loop();
                        app.clear_error();
                        app.refresh_ui();
                    }
                    Err(error) => {
                        app.update_error(format!("Login failed: {error}"));
                    }
                }

                Ok::<(), anyhow::Error>(())
            }
            .await;

            if let Err(error) = result {
                warn!("login task failed: {error}");
                app.update_error(format!("Login failed: {error}"));
            }

            app.finish_login_attempt();
        });
    }

    fn finish_login_attempt(&self) {
        let app = self.clone();
        let _ = slint::invoke_from_event_loop(move || {
            if let Some(ui) = app.ui.upgrade() {
                ui.set_is_logging_in(false);
                ui.set_password("".into());
            }
            app.refresh_ui();
        });
    }

    async fn try_auto_login(&self) -> Result<()> {
        let (can_auto_login, settings) = {
            let state = self.state.lock();
            (state.auth.can_attempt_auto_login(), state.settings.clone())
        };
        if !can_auto_login {
            return Ok(());
        }

        let auth_api = HttpAuthApi::new(settings.auth_server_url.clone())?;
        let device = self.device_descriptor();
        let mut auth = { self.state.lock().auth.clone() };
        let refreshed = auth.ensure_valid_access_token(&auth_api, &device).await?;
        self.state.lock().auth = auth;

        if refreshed {
            self.start_heartbeat_loop();
            self.refresh_ui();
        }
        Ok(())
    }

    fn logout(&self) {
        self.stop_heartbeat();
        self.stop_game_pipe();

        let remember_me = self
            .ui
            .upgrade()
            .map(|ui| ui.get_remember_me())
            .unwrap_or(false);
        {
            let mut state = self.state.lock();
            state.auth.clear();
            if !remember_me {
                state.auth.hydrate_remembered(None);
            }
            state.last_error.clear();
        }

        let app = self.clone();
        self.runtime.spawn(async move {
            if !remember_me {
                let _ = clear_session(&app.paths.session_path).await;
            }
        });

        self.refresh_ui();
    }

    fn open_settings(&self) {
        if let Some(ui) = self.ui.upgrade() {
            ui.set_settings_visible(true);
        }
        self.refresh_ui();
    }

    fn reset_settings(&self) {
        let app = self.clone();
        self.runtime.spawn(async move {
            {
                let mut state = app.state.lock();
                let defaults = LauncherSettings::default();
                state.settings.full_screen = defaults.full_screen;
                state.settings.graphics_mode = defaults.graphics_mode;
                state.settings.screen_size = defaults.screen_size;
                state.settings.screen_bit_depth = defaults.screen_bit_depth;
                state.settings.sound_fx_enabled = defaults.sound_fx_enabled;
                state.settings.sound_bgm_enabled = defaults.sound_bgm_enabled;
                state.settings.sound3d_enabled = defaults.sound3d_enabled;
                state.settings.fps_limit = defaults.fps_limit;
            }

            let settings = { app.state.lock().settings.clone() };
            persist_settings(&app.paths.settings_path, &settings).await?;
            app.refresh_ui();
            Ok::<(), anyhow::Error>(())
        });
    }

    fn save_settings(
        &self,
        install_path: String,
        launcher_language: String,
        full_screen: bool,
        graphics_mode: String,
        screen_size: String,
        screen_bit_depth: i32,
        sound_fx_enabled: bool,
        sound_bgm_enabled: bool,
        sound_3d_enabled: bool,
        fps_limit: i32,
    ) {
        let app = self.clone();
        self.runtime.spawn(async move {
            {
                let mut state = app.state.lock();
                state.settings.install_path = install_path.trim().to_owned();
                state.settings.language = language_code_from_display_name(&launcher_language);
                state.settings.full_screen = full_screen;
                state.settings.graphics_mode = graphics_mode.trim().to_owned();
                state.settings.screen_size = screen_size.trim().to_owned();
                state.settings.screen_bit_depth = if screen_bit_depth <= 16 { 16 } else { 32 };
                state.settings.sound_fx_enabled = sound_fx_enabled;
                state.settings.sound_bgm_enabled = sound_bgm_enabled;
                state.settings.sound3d_enabled = sound_3d_enabled;
                state.settings.fps_limit = fps_limit.clamp(30, 200);
                state.settings.apply_temporary_mode();
                let selected_language = state.settings.language.clone();
                let _ = state.localization.set_language(&selected_language);
            }

            let settings = { app.state.lock().settings.clone() };
            persist_settings(&app.paths.settings_path, &settings).await?;
            if let Some(ui) = app.ui.upgrade() {
                ui.set_settings_visible(false);
            }
            app.refresh_ui();
            Ok::<(), anyhow::Error>(())
        });
    }

    fn request_close(&self) {
        if !self.can_close_launcher() {
            self.update_error(String::from("Close the game before closing the launcher."));
            return;
        }

        if let Some(ui) = self.ui.upgrade() {
            let _ = ui.hide();
        }
    }

    fn is_drag_hit_region(&self, window: &slint::Window, x: f64, y: f64) -> bool {
        #[derive(Clone, Copy)]
        struct DragExclusionRect {
            x: f64,
            y: f64,
            width: f64,
            height: f64,
        }

        impl DragExclusionRect {
            fn contains_scaled(
                self,
                point_x: f64,
                point_y: f64,
                width_scale: f64,
                height_scale: f64,
            ) -> bool {
                let min_x = self.x * width_scale;
                let min_y = self.y * height_scale;
                let max_x = (self.x + self.width) * width_scale;
                let max_y = (self.y + self.height) * height_scale;

                point_x >= min_x && point_x <= max_x && point_y >= min_y && point_y <= max_y
            }
        }

        let Some(ui) = self.ui.upgrade() else {
            return false;
        };

        if ui.get_settings_visible() {
            return false;
        }

        let show_login_screen = ui.get_show_login_screen();
        let Some((width, height)) = window.with_winit_window(|winit_window| {
            let size = winit_window.inner_size();
            (size.width as f64, size.height as f64)
        }) else {
            return false;
        };

        if width <= 0.0 || height <= 0.0 {
            return false;
        }

        let (base_width, base_height, mut exclusions) = if show_login_screen {
            (
                557.0,
                620.0,
                vec![
                    DragExclusionRect {
                        x: 517.0,
                        y: 16.0,
                        width: 22.0,
                        height: 22.0,
                    },
                    DragExclusionRect {
                        x: 58.0,
                        y: 221.0,
                        width: 441.0,
                        height: 38.0,
                    },
                    DragExclusionRect {
                        x: 58.0,
                        y: 270.0,
                        width: 441.0,
                        height: 38.0,
                    },
                    DragExclusionRect {
                        x: 58.0,
                        y: 322.0,
                        width: 150.0,
                        height: 18.0,
                    },
                    DragExclusionRect {
                        x: 377.0,
                        y: 322.0,
                        width: 122.0,
                        height: 18.0,
                    },
                    DragExclusionRect {
                        x: 77.0,
                        y: 392.0,
                        width: 200.0,
                        height: 61.0,
                    },
                    DragExclusionRect {
                        x: 285.0,
                        y: 392.0,
                        width: 200.0,
                        height: 61.0,
                    },
                    DragExclusionRect {
                        x: 258.0,
                        y: 542.0,
                        width: 9.0,
                        height: 15.0,
                    },
                    DragExclusionRect {
                        x: 279.0,
                        y: 542.0,
                        width: 14.0,
                        height: 15.0,
                    },
                    DragExclusionRect {
                        x: 305.0,
                        y: 542.0,
                        width: 15.0,
                        height: 15.0,
                    },
                ],
            )
        } else {
            let mut exclusions = vec![
                DragExclusionRect {
                    x: 69.0,
                    y: 65.0,
                    width: 14.0,
                    height: 14.0,
                },
                DragExclusionRect {
                    x: 93.0,
                    y: 65.0,
                    width: 14.0,
                    height: 14.0,
                },
                DragExclusionRect {
                    x: 118.0,
                    y: 64.0,
                    width: 15.0,
                    height: 15.0,
                },
                DragExclusionRect {
                    x: 841.0,
                    y: 64.0,
                    width: 18.0,
                    height: 18.0,
                },
                DragExclusionRect {
                    x: 873.0,
                    y: 54.0,
                    width: 134.0,
                    height: 37.0,
                },
                DragExclusionRect {
                    x: 1030.0,
                    y: 61.0,
                    width: 22.0,
                    height: 22.0,
                },
                DragExclusionRect {
                    x: 457.0,
                    y: 564.0,
                    width: 186.0,
                    height: 54.0,
                },
            ];

            if ui.get_news_thumb_1_visible() {
                exclusions.push(DragExclusionRect {
                    x: 711.0,
                    y: 337.0,
                    width: 105.0,
                    height: 57.0,
                });
            }

            if ui.get_news_thumb_2_visible() {
                exclusions.push(DragExclusionRect {
                    x: 822.0,
                    y: 337.0,
                    width: 105.0,
                    height: 57.0,
                });
            }

            if ui.get_news_thumb_3_visible() {
                exclusions.push(DragExclusionRect {
                    x: 934.0,
                    y: 337.0,
                    width: 105.0,
                    height: 57.0,
                });
            }

            if ui.get_account_menu_open() {
                exclusions.push(DragExclusionRect {
                    x: 780.0,
                    y: 96.0,
                    width: 220.0,
                    height: 131.0,
                });
            }

            (1100.0, 700.0, exclusions)
        };

        let width_scale = width / base_width;
        let height_scale = height / base_height;

        !exclusions
            .drain(..)
            .any(|rect| rect.contains_scaled(x, y, width_scale, height_scale))
    }

    fn can_close_launcher(&self) -> bool {
        self.state.lock().game.can_close_launcher()
    }

    fn select_news(&self, index: usize) {
        let mut state = self.state.lock();
        state.news.select_thumbnail(index);
        drop(state);
        self.refresh_ui();
    }

    fn open_social(&self, kind: String) {
        let url = {
            let state = self.state.lock();
            match kind.as_str() {
                "facebook" => state.social_links.facebook.clone(),
                "twitch" => state.social_links.twitch.clone(),
                "discord" => state.social_links.discord.clone(),
                "website" => state.social_links.website.clone(),
                _ => return,
            }
        };
        if let Err(error) = open_url(&url) {
            self.update_error(format!("Failed to open link: {error}"));
        }
    }

    async fn load_news(&self) -> Result<()> {
        let settings = { self.state.lock().settings.clone() };
        let client = NewsApiClient::new(vec![settings.news_api_url, settings.auth_server_url])?;
        let articles = client
            .get_latest_news(4)
            .await
            .unwrap_or_else(|_| fallback_news_articles());
        let images = fetch_news_images(&articles).await;

        {
            let mut state = self.state.lock();
            state.news.set_articles(articles);
            state.news_images = images;
        }
        self.refresh_ui();
        Ok(())
    }

    async fn check_for_launcher_updates(&self) -> Result<()> {
        let settings = { self.state.lock().settings.clone() };
        if !settings.auto_update {
            return Ok(());
        }

        let client = UpdateApiClient::new(settings.api_base_url.clone())?;
        let current_version = env!("CARGO_PKG_VERSION");
        if let Ok(release) = client.fetch_latest_release().await {
            if release.version != current_version {
                self.state.lock().update_banner = format!("Update available: {}", release.version);
                self.refresh_ui();
            }
        }
        Ok(())
    }

    async fn reconcile_game_state(&self) -> Result<()> {
        let settings = { self.state.lock().settings.clone() };
        if !TEMPORARY_GAME_UPDATES_ENABLED {
            let mut game = { self.state.lock().game.clone() };
            game.reconcile_local_install(PathBuf::from(&settings.install_path))
                .await?;

            {
                let mut state = self.state.lock();
                state.current_manifest = None;
                state.game = game;
                state.settings.cached_game_state = state.game.info().state;
                state.settings.cached_installed_version =
                    state.game.info().installed_version.clone();
            }

            let settings = { self.state.lock().settings.clone() };
            SettingsStore::new(&self.paths.settings_path)
                .save(&settings)
                .await?;
            self.refresh_ui();
            return Ok(());
        }

        let manifest_client = ManifestApiClient::new(settings.api_base_url.clone())?;
        let signed_manifest = match manifest_client.fetch_signed_manifest().await {
            Ok(manifest) => manifest,
            Err(error) => {
                warn!("manifest fetch failed during reconcile: {error}");
                self.refresh_ui();
                return Ok(());
            }
        };
        verify_signed_manifest(&signed_manifest, &settings.pinned_signing_public_key)?;

        let mut game = { self.state.lock().game.clone() };
        game.reconcile_with_manifest(
            &signed_manifest.manifest,
            PathBuf::from(&settings.install_path),
        )
        .await?;

        {
            let mut state = self.state.lock();
            state.current_manifest = Some(signed_manifest.manifest.clone());
            state.game = game;
            state.settings.cached_game_state = state.game.info().state;
            state.settings.cached_installed_version = state.game.info().installed_version.clone();
        }

        let settings = { self.state.lock().settings.clone() };
        SettingsStore::new(&self.paths.settings_path)
            .save(&settings)
            .await?;
        self.refresh_ui();
        Ok(())
    }

    fn play(&self) {
        let app = self.clone();
        self.runtime.spawn(async move {
            let (action, logged_in) = {
                let state = app.state.lock();
                (
                    state.game.requested_action(state.auth.current().is_some()),
                    state.auth.current().is_some(),
                )
            };

            match action {
                GameAction::Install | GameAction::Update | GameAction::Repair => {
                    if let Err(error) = app.install_or_update_game().await {
                        app.update_error(format!("Game operation failed: {error}"));
                    }
                }
                GameAction::Launch if logged_in => {
                    if let Err(error) = app.launch_game().await {
                        app.update_error(format!("Failed to launch game: {error}"));
                    }
                }
                GameAction::None => {}
                _ => {
                    app.update_error("Please log in before launching the game.");
                }
            }
        });
    }

    async fn install_or_update_game(&self) -> Result<()> {
        let settings = { self.state.lock().settings.clone() };
        let manifest_client = ManifestApiClient::new(settings.api_base_url.clone())?;
        let signed_manifest = manifest_client.fetch_signed_manifest().await?;
        verify_signed_manifest(&signed_manifest, &settings.pinned_signing_public_key)?;

        {
            let mut state = self.state.lock();
            state.current_manifest = Some(signed_manifest.manifest.clone());
            state.download_status = String::from("Preparing download...");
            state.download_progress = 0;
            state.game.set_downloading();
        }
        self.refresh_ui();

        let install_path = PathBuf::from(&settings.install_path);
        tokio::fs::create_dir_all(&install_path)
            .await
            .with_context(|| format!("failed to create {}", install_path.display()))?;

        let download_service = DownloadService::new()?;
        let app = self.clone();
        download_service
            .sync_manifest(
                &signed_manifest.manifest,
                &install_path,
                move |progress: DownloadProgress| {
                    let app = app.clone();
                    let _ = slint::invoke_from_event_loop(move || {
                        {
                            let mut state = app.state.lock();
                            state.download_status = format!(
                                "Downloading {} ({:.1} KB/s)",
                                progress.file_name,
                                progress.speed_bytes_per_second / 1024.0
                            );
                            state.download_progress = if progress.total_bytes == 0 {
                                0
                            } else {
                                ((progress.bytes_downloaded.saturating_mul(100))
                                    / progress.total_bytes) as i32
                            };
                        }
                        app.refresh_ui();
                    });
                },
            )
            .await?;

        let manifest_path = install_path.join("manifest.json");
        tokio::fs::write(
            &manifest_path,
            serde_json::to_vec_pretty(&signed_manifest.manifest)?,
        )
        .await
        .with_context(|| format!("failed to write {}", manifest_path.display()))?;

        {
            let mut state = self.state.lock();
            state.game.mark_download_complete(&signed_manifest.manifest);
            state.download_status = String::from("Game ready");
            state.download_progress = 100;
            state.settings.cached_game_state = state.game.info().state;
            state.settings.cached_installed_version = state.game.info().installed_version.clone();
        }

        let settings = { self.state.lock().settings.clone() };
        SettingsStore::new(&self.paths.settings_path)
            .save(&settings)
            .await?;
        self.refresh_ui();
        Ok(())
    }

    async fn launch_game(&self) -> Result<()> {
        let settings = { self.state.lock().settings.clone() };
        let auth_api = HttpAuthApi::new(settings.auth_server_url.clone())?;
        let device = self.device_descriptor();
        let mut auth = { self.state.lock().auth.clone() };
        if !auth.ensure_valid_access_token(&auth_api, &device).await? {
            let mut state = self.state.lock();
            state.auth.clear();
            state.last_error = String::from("Session expired. Please log in again.");
            drop(state);
            self.refresh_ui();
            return Ok(());
        }
        self.state.lock().auth = auth;

        let session = {
            let state = self.state.lock();
            state
                .auth
                .current()
                .cloned()
                .context("missing authenticated session")?
        };

        let install_path = PathBuf::from(&settings.install_path);
        let emulator = GameforgeEmulator::new(
            gameforge_settings_for_install_path(&install_path),
            session.account_name.clone(),
            session.tokens.access_token.clone(),
            install_path,
            settings.normalized_game_language(),
        );

        let pipe_stop = emulator.spawn_pipe_server().await?;
        let mut child = emulator.launch_game()?;

        {
            let mut state = self.state.lock();
            state.game_pipe_stop = Some(pipe_stop.clone());
            state.game.mark_game_started();
            state.download_status = String::from("Game running");
        }
        self.refresh_ui();

        let app = self.clone();
        std::thread::spawn(move || {
            let _ = child.wait();
            let _ = pipe_stop.send(true);
            let _ = slint::invoke_from_event_loop(move || {
                {
                    let mut state = app.state.lock();
                    state.game.mark_game_exited();
                    state.download_status = String::from("Game ready");
                }
                app.refresh_ui();
            });
        });

        Ok(())
    }

    fn start_heartbeat_loop(&self) {
        self.stop_heartbeat();

        let (stop_tx, mut stop_rx) = watch::channel(false);
        self.state.lock().heartbeat_stop = Some(stop_tx);

        let app = self.clone();
        self.runtime.spawn(async move {
            let settings = { app.state.lock().settings.clone() };
            let client = match HeartbeatClient::new(settings.auth_server_url.clone()) {
                Ok(client) => client,
                Err(error) => {
                    warn!("failed to create heartbeat client: {error}");
                    return;
                }
            };

            loop {
                tokio::select! {
                    changed = stop_rx.changed() => {
                        if changed.is_ok() && *stop_rx.borrow() {
                            break;
                        }
                    }
                    _ = tokio::time::sleep(Duration::from_secs(30)) => {
                        let request = {
                            let state = app.state.lock();
                            let Some(session) = state.auth.current() else {
                                break;
                            };
                            HeartbeatRequest {
                                hwid: state.machine.hwid.clone(),
                                token: session.tokens.access_token.clone(),
                            }
                        };

                        match client.send(&request).await {
                            Ok(status) if status.valid => {}
                            Ok(status) => {
                                let message = status.message.unwrap_or_else(|| String::from("Session invalidated."));
                                app.handle_session_invalidated(message);
                                break;
                            }
                            Err(error) => {
                                warn!("heartbeat error: {error}");
                            }
                        }
                    }
                }
            }
        });
    }

    fn handle_session_invalidated(&self, message: String) {
        self.stop_heartbeat();
        {
            let mut state = self.state.lock();
            state.auth.clear();
            state.last_error = message;
        }
        self.refresh_ui();
    }

    fn stop_heartbeat(&self) {
        if let Some(stop) = self.state.lock().heartbeat_stop.take() {
            let _ = stop.send(true);
        }
    }

    fn stop_game_pipe(&self) {
        if let Some(stop) = self.state.lock().game_pipe_stop.take() {
            let _ = stop.send(true);
        }
    }

    fn device_descriptor(&self) -> DeviceDescriptor {
        let machine = self.state.lock().machine.clone();
        DeviceDescriptor {
            hwid: machine.hwid,
            is_virtual_machine: machine.is_virtual_machine,
            vm_type: machine.vm_type,
        }
    }
}

fn load_or_default_settings(paths: &LauncherPaths) -> Result<LauncherSettings> {
    let runtime = Runtime::new()?;
    let mut settings = runtime
        .block_on(SettingsStore::new(&paths.settings_path).load())
        .unwrap_or_default();
    if let Some(config_path) = settings.game_config_path() {
        if config_path.exists() {
            let _ = decode_file(&config_path, &mut settings);
            settings.apply_temporary_mode();
        }
    }
    Ok(settings)
}

fn begin_native_window_drag(window: &slint::Window) -> Result<()> {
    window
        .with_winit_window(|winit_window| winit_window.drag_window())
        .transpose()
        .map_err(|error| anyhow::anyhow!("failed to start native window drag: {error}"))?
        .context("failed to access the winit window for dragging")?;
    Ok(())
}

async fn save_encrypted_session(path: &std::path::Path, session: &RememberedSession) -> Result<()> {
    if let Some(parent) = path.parent() {
        tokio::fs::create_dir_all(parent).await?;
    }
    let json = serde_json::to_vec(session)?;
    let encrypted = protect_bytes(&json)?;
    tokio::fs::write(path, encrypted).await?;
    Ok(())
}

async fn load_encrypted_session(path: &std::path::Path) -> Result<Option<RememberedSession>> {
    if !path.exists() {
        return Ok(None);
    }
    let encrypted = tokio::fs::read(path).await?;
    let json = unprotect_bytes(&encrypted)?;
    Ok(Some(serde_json::from_slice(&json)?))
}

async fn clear_session(path: &std::path::Path) -> Result<()> {
    if path.exists() {
        tokio::fs::remove_file(path).await?;
    }
    Ok(())
}

async fn persist_settings(path: &std::path::Path, settings: &LauncherSettings) -> Result<()> {
    SettingsStore::new(path).save(settings).await?;
    if let Some(config_path) = settings.game_config_path() {
        if config_path.exists() {
            encode_file(&config_path, settings)?;
        }
    }
    Ok(())
}

fn fallback_news_articles() -> Vec<LatestNewsInfo> {
    vec![
        LatestNewsInfo {
            title: String::from("Arcane Is Open"),
            summary: String::from(
                "The launcher is connected to your local Arcane install and ready to play.",
            ),
            text: String::from(
                "Log in, press Play, and the launcher will start the local client from C:/Arcane using the localhost game executable.",
            ),
            image: String::from("embedded://news/arcane-open"),
        },
        LatestNewsInfo {
            title: String::from("Local Client Build"),
            summary: String::from(
                "This build temporarily bypasses live game downloads and launcher updates.",
            ),
            text: String::from(
                "The install directory is locked to C:/Arcane while the local test flow is active, so settings stay consistent between launches.",
            ),
            image: String::from("embedded://news/local-client"),
        },
        LatestNewsInfo {
            title: String::from("Community Links"),
            summary: String::from(
                "Use the launcher header links to reach Arcane channels quickly.",
            ),
            text: String::from(
                "Facebook, Twitch, Discord, and the website link remain available from the home screen and account dropdown.",
            ),
            image: String::from("embedded://news/community"),
        },
        LatestNewsInfo {
            title: String::from("Settings Ready"),
            summary: String::from("Video, sound, language, and FPS options are saved locally."),
            text: String::from(
                "Client preferences are written back to the launcher settings and Config.dat when the file is available.",
            ),
            image: String::from("embedded://news/settings"),
        },
    ]
}

fn embedded_news_image(url: &str) -> Option<Result<CachedImage>> {
    let bytes = match url {
        "embedded://news/arcane-open" => {
            include_bytes!("../../images/launcher/bg_launcher.png").as_slice()
        }
        "embedded://news/local-client" => {
            include_bytes!("../../images/login/bg_login.png").as_slice()
        }
        "embedded://news/community" => include_bytes!("../../images/logo.png").as_slice(),
        "embedded://news/settings" => {
            include_bytes!("../../images/login/bottom_left_element.png").as_slice()
        }
        _ => return None,
    };

    Some(decode_cached_image(bytes))
}

fn decode_cached_image(bytes: &[u8]) -> Result<CachedImage> {
    let decoded = image::load_from_memory(bytes)?.to_rgba8();
    Ok(CachedImage {
        width: decoded.width(),
        height: decoded.height(),
        rgba: decoded.into_raw(),
    })
}

async fn fetch_news_images(articles: &[LatestNewsInfo]) -> HashMap<String, CachedImage> {
    let mut images = HashMap::new();
    for article in articles {
        let url = article.image.trim();
        if url.is_empty() || images.contains_key(url) {
            continue;
        }
        if let Some(image) = embedded_news_image(url) {
            if let Ok(image) = image {
                images.insert(url.to_owned(), image);
            }
            continue;
        }
        if let Ok(image) = fetch_remote_image(url).await {
            images.insert(url.to_owned(), image);
        }
    }
    images
}

async fn fetch_remote_image(url: &str) -> Result<CachedImage> {
    let bytes = reqwest::get(url).await?.error_for_status()?.bytes().await?;
    decode_cached_image(&bytes)
}

fn image_for_url(cache: &HashMap<String, CachedImage>, url: &str) -> slint::Image {
    cache
        .get(url.trim())
        .map(|image| {
            let buffer = slint::SharedPixelBuffer::<slint::Rgba8Pixel>::clone_from_slice(
                &image.rgba,
                image.width,
                image.height,
            );
            slint::Image::from_rgba8(buffer)
        })
        .unwrap_or_default()
}

fn gameforge_settings_for_install_path(install_path: &Path) -> GameforgeLauncherSettings {
    let mut settings = GameforgeLauncherSettings::default();
    if !TEMPORARY_GAME_UPDATES_ENABLED && install_path.join(LOCAL_OVERRIDE_EXECUTABLE).exists() {
        settings.game_executable = String::from(LOCAL_OVERRIDE_EXECUTABLE);
    }
    settings
}

fn language_display_name(code: &str) -> &'static str {
    match code.trim().to_ascii_lowercase().as_str() {
        "en" => "English",
        "fr" => "French",
        "de" => "German",
        "es" => "Spanish",
        "it" => "Italian",
        "pl" => "Polish",
        "cs" => "Czech",
        "tr" => "Turkish",
        _ => "System",
    }
}

fn language_code_from_display_name(name: &str) -> String {
    match name.trim().to_ascii_lowercase().as_str() {
        "english" => String::from("en"),
        "french" => String::from("fr"),
        "german" => String::from("de"),
        "spanish" => String::from("es"),
        "italian" => String::from("it"),
        "polish" => String::from("pl"),
        "czech" => String::from("cs"),
        "turkish" => String::from("tr"),
        _ => String::new(),
    }
}

fn play_button_variant(game: &GameStateMachine) -> &'static str {
    match game.info().state {
        GameState::Ready | GameState::Running => "start",
        GameState::UpdateAvailable if !TEMPORARY_GAME_UPDATES_ENABLED => "start",
        GameState::Downloading | GameState::Installing => "downloading",
        _ => "download",
    }
}

fn play_button_text(game: &GameStateMachine, logged_in: bool) -> String {
    match game.requested_action(logged_in) {
        GameAction::Install => String::from("Download"),
        GameAction::Update => String::from("Update"),
        GameAction::Launch => String::from("Play"),
        GameAction::Repair => String::from("Repair"),
        GameAction::None => match game.info().state {
            launcher_core::GameState::Downloading => String::from("Downloading"),
            launcher_core::GameState::Installing => String::from("Updating"),
            launcher_core::GameState::Running => String::from("Running"),
            launcher_core::GameState::Repairing => String::from("Repairing"),
            launcher_core::GameState::Ready => String::from("Play"),
            launcher_core::GameState::UpdateAvailable if !TEMPORARY_GAME_UPDATES_ENABLED => {
                String::from("Play")
            }
            _ => String::from("Play"),
        },
    }
}

fn play_button_enabled(game: &GameStateMachine, logged_in: bool) -> bool {
    !matches!(
        game.info().state,
        launcher_core::GameState::Downloading
            | launcher_core::GameState::Installing
            | launcher_core::GameState::Running
            | launcher_core::GameState::Repairing
    ) && !matches!(game.requested_action(logged_in), GameAction::None)
}

fn download_status_for_game(game: &GameStateMachine, current_status: &str) -> String {
    match game.info().state {
        launcher_core::GameState::Ready | launcher_core::GameState::UpdateAvailable
            if !TEMPORARY_GAME_UPDATES_ENABLED =>
        {
            String::from("Ready")
        }
        launcher_core::GameState::Running => String::from("Game running"),
        launcher_core::GameState::Downloading | launcher_core::GameState::Installing => {
            current_status.to_owned()
        }
        launcher_core::GameState::NotInstalled if !TEMPORARY_GAME_UPDATES_ENABLED => {
            String::from("Waiting for C:/Arcane")
        }
        _ => current_status.to_owned(),
    }
}

fn configure_logging(paths: &LauncherPaths) -> Result<()> {
    paths.ensure_parent_directories()?;
    let file = OpenOptions::new()
        .create(true)
        .append(true)
        .open(&paths.log_path)
        .with_context(|| format!("failed to open {}", paths.log_path.display()))?;
    let subscriber = FmtSubscriber::builder()
        .with_ansi(false)
        .with_writer(file)
        .with_target(false)
        .finish();
    let _ = tracing::subscriber::set_global_default(subscriber);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn update_available_button_is_presented_as_play() {
        let mut game = GameStateMachine::default();
        game.set_cached_state(
            GameState::UpdateAvailable,
            String::from("1.0.0"),
            String::from(r"C:\Arcane"),
        );

        assert_eq!(play_button_text(&game, false), "Play");
        assert_eq!(play_button_text(&game, true), "Play");
        assert_eq!(play_button_variant(&game), "start");
        assert!(!play_button_enabled(&game, false));
        assert!(play_button_enabled(&game, true));
    }

    #[test]
    fn ready_button_is_labeled_play() {
        let mut game = GameStateMachine::default();
        game.set_cached_state(
            GameState::Ready,
            String::from("1.0.0"),
            String::from(r"C:\Arcane"),
        );

        assert_eq!(play_button_text(&game, false), "Play");
        assert_eq!(play_button_text(&game, true), "Play");
    }

    #[test]
    fn fallback_news_articles_are_real_sample_content() {
        let articles = fallback_news_articles();

        assert!(articles.len() >= 4);
        assert!(
            articles
                .iter()
                .all(|article| !article.title.trim().is_empty())
        );
        assert!(
            articles
                .iter()
                .all(|article| !article.image.trim().is_empty())
        );
        assert!(
            !articles
                .iter()
                .any(|article| article.title == "Launcher ready")
        );
    }

    #[test]
    fn embedded_sample_news_images_decode() {
        for article in fallback_news_articles() {
            let image = embedded_news_image(article.image.trim())
                .expect("sample news image must be bundled")
                .expect("sample news image must decode");

            assert!(image.width > 0);
            assert!(image.height > 0);
            assert!(!image.rgba.is_empty());
        }
    }

    #[test]
    fn temporary_launch_prefers_localhost_override_when_present() {
        let temp = tempfile::tempdir().unwrap();
        std::fs::write(temp.path().join("localhost.exe"), b"exe").unwrap();
        std::fs::write(temp.path().join("NostaleClientX.exe"), b"exe").unwrap();
        std::fs::write(temp.path().join("manifest.json"), b"{}").unwrap();

        let settings = gameforge_settings_for_install_path(temp.path());

        assert_eq!(settings.game_executable, "localhost.exe");
    }

    #[test]
    fn ready_local_install_status_is_ready_not_idle() {
        let mut game = GameStateMachine::default();
        game.set_cached_state(
            GameState::Ready,
            String::from("1.0.0"),
            String::from(r"C:\Arcane"),
        );

        assert_eq!(download_status_for_game(&game, "Idle"), "Ready");
    }

    #[test]
    fn download_progress_bar_markup_is_hidden() {
        let slint = include_str!("../ui/app.slint");
        let marker = "source: @image-url(\"../../images/launcher/progressbar_background.png\")";
        let marker_index = slint.find(marker).expect("progress bar background marker");
        let progress_block_start = slint[..marker_index]
            .rfind("Rectangle {")
            .expect("progress bar rectangle");
        let progress_block = &slint[progress_block_start..marker_index];

        assert!(progress_block.contains("visible: false;"));
    }

    #[test]
    fn login_completion_is_dispatched_on_event_loop() {
        let source = include_str!("main.rs");
        let production_source = source
            .split("#[cfg(test)]")
            .next()
            .expect("production source before test module");

        assert!(production_source.contains("fn finish_login_attempt"));
        assert!(production_source.contains("slint::invoke_from_event_loop"));
    }
}

fn main() -> Result<()> {
    slint::BackendSelector::new()
        .backend_name("winit".into())
        .select()
        .context("failed to select the winit backend")?;

    let paths = LauncherPaths::discover("LauncherRust")?;
    configure_logging(&paths)?;

    let _single_instance = match SingleInstanceGuard::acquire(r"Global\ArcaneLauncher")? {
        Some(guard) => guard,
        None => return Ok(()),
    };

    let settings = load_or_default_settings(&paths)?;
    let localization = LocalizationService::load_embedded()?;
    let social_links = SocialLinksSettings::load_embedded()?;
    let machine = fingerprint_machine().unwrap_or_default();
    let runtime = Arc::new(Runtime::new()?);

    let ui = AppWindow::new()?;
    let app = DesktopApp::new(
        runtime,
        ui.as_weak(),
        paths,
        settings,
        localization,
        social_links,
        machine,
    );
    app.bind_callbacks(&ui);
    app.initialize()?;
    info!("Arcane Launcher Rust started");
    ui.run()?;
    Ok(())
}
