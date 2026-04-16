use std::collections::BTreeMap;
use std::path::Path;

use anyhow::{Context, Result, bail};

use crate::LauncherSettings;

const DIRECTX_GRAPHICS_MODE: &str = "DirectX";
const OPENGL_GRAPHICS_MODE: &str = "OpenGL";
const DEFAULT_SCREEN_SIZE: &str = "1024x768";
const MIN_CHUNKS_REQUIRED: usize = 9;
const FPS_PRESETS: [i32; 7] = [30, 60, 75, 90, 120, 144, 200];

fn screen_size_by_code() -> BTreeMap<i32, &'static str> {
    BTreeMap::from([
        (1, "1024x768"),
        (2, "1280x1024"),
        (3, "1280x800"),
        (4, "1440x900"),
        (5, "1024x700"),
        (6, "1680x1050"),
    ])
}

fn code_by_screen_size() -> BTreeMap<&'static str, i32> {
    BTreeMap::from([
        ("1024x768", 1),
        ("1280x1024", 2),
        ("1280x800", 3),
        ("1440x900", 4),
        ("1024x700", 5),
        ("1680x1050", 6),
    ])
}

pub fn decode_from_bytes(bytes: &[u8], settings: &mut LauncherSettings) -> Result<()> {
    let chunks = read_chunks(bytes);
    if chunks.len() < MIN_CHUNKS_REQUIRED {
        bail!("Config.dat is invalid (too short)");
    }

    let resolution_chunk = normalize_chunk(chunks[0].as_str());
    let mut screen_code = parse_low_byte(&resolution_chunk);
    if screen_code == 0 {
        screen_code = 1;
    }

    settings.full_screen = resolution_chunk.starts_with("01");
    settings.screen_size = screen_size_by_code()
        .get(&screen_code)
        .copied()
        .unwrap_or(DEFAULT_SCREEN_SIZE)
        .to_string();
    settings.screen_bit_depth = if normalize_chunk(chunks[1].as_str()).starts_with("01") {
        32
    } else {
        16
    };

    let sound_chunk = normalize_chunk(chunks[6].as_str());
    settings.sound_fx_enabled = sound_chunk == "0100" || sound_chunk == "0101";
    settings.sound_bgm_enabled = sound_chunk == "0001" || sound_chunk == "0101";
    settings.sound3d_enabled = normalize_chunk(chunks[7].as_str()) == "0100";

    let graphics_chunk = normalize_chunk(chunks[8].as_str());
    settings.graphics_mode = if graphics_chunk.starts_with("01") {
        String::from(OPENGL_GRAPHICS_MODE)
    } else {
        String::from(DIRECTX_GRAPHICS_MODE)
    };

    let mut fps_level = parse_low_byte(&graphics_chunk);
    if !(1..=FPS_PRESETS.len() as i32).contains(&fps_level) {
        fps_level = 4;
    }
    settings.fps_limit = FPS_PRESETS[(fps_level - 1) as usize];
    Ok(())
}

pub fn encode_to_bytes(existing_bytes: &[u8], settings: &LauncherSettings) -> Result<Vec<u8>> {
    let mut chunks = read_chunks(existing_bytes);
    if chunks.len() < MIN_CHUNKS_REQUIRED {
        bail!("Config.dat is invalid (too short)");
    }

    let size_code = code_by_screen_size()
        .get(settings.screen_size.as_str())
        .copied()
        .unwrap_or(1);
    chunks[0] = format!(
        "{}{size_code:02x}",
        if settings.full_screen { "01" } else { "00" }
    );
    chunks[1] = if settings.screen_bit_depth == 32 {
        String::from("0100")
    } else {
        String::from("0000")
    };
    chunks[6] = match (settings.sound_fx_enabled, settings.sound_bgm_enabled) {
        (true, true) => String::from("0101"),
        (true, false) => String::from("0100"),
        (false, true) => String::from("0001"),
        (false, false) => String::from("0000"),
    };
    chunks[7] = if settings.sound3d_enabled {
        String::from("0100")
    } else {
        String::from("0000")
    };

    let fps_level = closest_fps_level(settings.fps_limit);
    let prefix = if settings
        .graphics_mode
        .eq_ignore_ascii_case(OPENGL_GRAPHICS_MODE)
    {
        "01"
    } else {
        "00"
    };
    chunks[8] = format!("{prefix}{fps_level:02x}");

    let hex = chunks
        .iter()
        .map(|chunk| normalize_chunk(chunk))
        .collect::<String>();
    Ok(hex::decode(hex).context("failed to decode config hex output")?)
}

pub fn decode_file(path: &Path, settings: &mut LauncherSettings) -> Result<()> {
    let bytes =
        std::fs::read(path).with_context(|| format!("failed to read {}", path.display()))?;
    decode_from_bytes(&bytes, settings)
}

pub fn encode_file(path: &Path, settings: &LauncherSettings) -> Result<()> {
    let current =
        std::fs::read(path).with_context(|| format!("failed to read {}", path.display()))?;
    let updated = encode_to_bytes(&current, settings)?;
    std::fs::write(path, updated).with_context(|| format!("failed to write {}", path.display()))?;
    Ok(())
}

fn read_chunks(bytes: &[u8]) -> Vec<String> {
    let mut chunks = Vec::with_capacity(bytes.len() / 2);
    for pair in bytes.chunks_exact(2) {
        chunks.push(format!("{:02x}{:02x}", pair[0], pair[1]));
    }
    chunks
}

fn normalize_chunk(raw: &str) -> String {
    let raw = raw.trim().to_ascii_lowercase();
    if raw.len() == 4 && raw.chars().all(|ch| ch.is_ascii_hexdigit()) {
        raw
    } else {
        String::from("0000")
    }
}

fn parse_low_byte(chunk: &str) -> i32 {
    if chunk.len() != 4 {
        return 0;
    }
    i32::from_str_radix(&chunk[2..], 16).unwrap_or(0)
}

fn closest_fps_level(fps: i32) -> i32 {
    let mut best_level = 1;
    let mut best_distance = i32::MAX;
    for (index, preset) in FPS_PRESETS.iter().enumerate() {
        let distance = (fps - preset).abs();
        if distance < best_distance {
            best_distance = distance;
            best_level = index as i32 + 1;
        }
    }
    best_level
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn config_dat_round_trip_preserves_core_settings() {
        let existing = vec![
            0x00, 0x01, 0x01, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x01, 0x01, 0x00, 0x00, 0x04,
        ];
        let mut settings = LauncherSettings::default();
        decode_from_bytes(&existing, &mut settings).unwrap();
        settings.full_screen = true;
        settings.graphics_mode = String::from("OpenGL");
        settings.screen_size = String::from("1680x1050");
        settings.screen_bit_depth = 16;
        settings.sound_fx_enabled = false;
        settings.sound_bgm_enabled = true;
        settings.sound3d_enabled = false;
        settings.fps_limit = 144;

        let encoded = encode_to_bytes(&existing, &settings).unwrap();
        let mut decoded = LauncherSettings::default();
        decode_from_bytes(&encoded, &mut decoded).unwrap();

        assert!(decoded.full_screen);
        assert_eq!(decoded.graphics_mode, "OpenGL");
        assert_eq!(decoded.screen_size, "1680x1050");
        assert_eq!(decoded.screen_bit_depth, 16);
        assert!(!decoded.sound_fx_enabled);
        assert!(decoded.sound_bgm_enabled);
        assert!(!decoded.sound3d_enabled);
        assert_eq!(decoded.fps_limit, 144);
    }
}
