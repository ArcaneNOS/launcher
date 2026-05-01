use std::collections::BTreeMap;

use anyhow::{Result, bail};

const EN_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/en.json");
const DE_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/de.json");
const FR_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/fr.json");
const ES_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/es.json");
const IT_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/it.json");
const PL_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/pl.json");
const CS_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/cs.json");
const TR_JSON: &str = include_str!("../../Launcher.Infrastructure/Resources/Localization/tr.json");

#[derive(Debug, Clone)]
pub struct LocalizationService {
    translations: BTreeMap<String, BTreeMap<String, String>>,
    current_language: String,
}

impl LocalizationService {
    pub fn load_embedded() -> Result<Self> {
        let mut translations = BTreeMap::new();
        translations.insert(String::from("en"), parse_translation_json(EN_JSON)?);
        translations.insert(String::from("de"), parse_translation_json(DE_JSON)?);
        translations.insert(String::from("fr"), parse_translation_json(FR_JSON)?);
        translations.insert(String::from("es"), parse_translation_json(ES_JSON)?);
        translations.insert(String::from("it"), parse_translation_json(IT_JSON)?);
        translations.insert(String::from("pl"), parse_translation_json(PL_JSON)?);
        translations.insert(String::from("cs"), parse_translation_json(CS_JSON)?);
        translations.insert(String::from("tr"), parse_translation_json(TR_JSON)?);

        Ok(Self {
            translations,
            current_language: String::from("en"),
        })
    }

    pub fn available_languages(&self) -> impl Iterator<Item = &str> {
        self.translations.keys().map(String::as_str)
    }

    pub fn set_language(&mut self, language: &str) -> Result<()> {
        if !self.translations.contains_key(language) {
            bail!("unknown language code: {language}");
        }
        self.current_language = language.to_owned();
        Ok(())
    }

    pub fn current_language(&self) -> &str {
        &self.current_language
    }

    pub fn get(&self, key: &str) -> String {
        self.translations
            .get(&self.current_language)
            .and_then(|map| map.get(key))
            .cloned()
            .or_else(|| {
                self.translations
                    .get("en")
                    .and_then(|map| map.get(key))
                    .cloned()
            })
            .unwrap_or_else(|| format!("[{key}]"))
    }

    pub fn format(&self, key: &str, args: &[&str]) -> String {
        let mut value = self.get(key);
        for arg in args {
            value = value.replacen("{}", arg, 1);
        }
        value
    }
}

fn parse_translation_json(raw: &str) -> Result<BTreeMap<String, String>> {
    let raw = raw.trim_start_matches('\u{feff}');
    Ok(serde_json::from_str(raw)?)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn falls_back_to_embedded_translation() {
        let mut localization = LocalizationService::load_embedded().unwrap();
        localization.set_language("fr").unwrap();
        assert!(!localization.get("AppTitle").is_empty());
    }
}
