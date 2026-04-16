use anyhow::{Result, bail};
use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize, Default)]
#[serde(rename_all = "camelCase")]
pub struct LatestNewsInfo {
    pub title: String,
    pub summary: String,
    pub text: String,
    pub image: String,
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct NewsArticleList {
    articles: Vec<LatestNewsInfo>,
}

#[derive(Clone)]
pub struct NewsApiClient {
    client: reqwest::Client,
    base_urls: Vec<String>,
}

impl NewsApiClient {
    pub fn new(base_urls: Vec<String>) -> Result<Self> {
        let client = reqwest::Client::builder()
            .timeout(std::time::Duration::from_secs(15))
            .build()?;
        Ok(Self { client, base_urls })
    }

    pub async fn get_latest_news(&self, limit: usize) -> Result<Vec<LatestNewsInfo>> {
        let limit = limit.clamp(1, 50);
        for base in &self.base_urls {
            let url = format!(
                "{}/api/news/articles?limit={limit}",
                base.trim_end_matches('/')
            );
            let response = self.client.get(url).send().await?;
            if !response.status().is_success() {
                continue;
            }
            let payload: NewsArticleList = response.json().await?;
            if !payload.articles.is_empty() {
                return Ok(payload.articles);
            }
        }

        bail!("no news endpoint returned articles")
    }
}

#[derive(Debug, Clone, Default)]
pub struct NewsCarousel {
    articles: Vec<LatestNewsInfo>,
    selected_index: Option<usize>,
    thumbnail_indices: Vec<usize>,
}

impl NewsCarousel {
    pub fn set_articles(&mut self, articles: Vec<LatestNewsInfo>) {
        self.articles = articles;
        self.selected_index = if self.articles.is_empty() {
            None
        } else {
            Some(0)
        };
        self.thumbnail_indices.clear();

        if let Some(selected_index) = self.selected_index {
            self.thumbnail_indices.extend(
                self.articles
                    .iter()
                    .enumerate()
                    .filter(|(index, article)| {
                        *index != selected_index && !article.image.trim().is_empty()
                    })
                    .map(|(index, _)| index)
                    .take(3),
            );
        }
    }

    pub fn current(&self) -> Option<&LatestNewsInfo> {
        self.selected_index
            .and_then(|index| self.articles.get(index))
    }

    pub fn thumbnails(&self) -> Vec<&LatestNewsInfo> {
        self.thumbnail_indices
            .iter()
            .filter_map(|index| self.articles.get(*index))
            .collect()
    }

    pub fn select_thumbnail(&mut self, slot: usize) -> bool {
        if slot >= self.thumbnail_indices.len() {
            return false;
        }

        let next_selected_index = self.thumbnail_indices.remove(slot);
        if let Some(previous_selected) = self.selected_index.take() {
            if self
                .articles
                .get(previous_selected)
                .map(|article| !article.image.trim().is_empty())
                .unwrap_or(false)
            {
                self.thumbnail_indices
                    .retain(|index| *index != previous_selected);
                self.thumbnail_indices.push(previous_selected);
            }
        }

        self.selected_index = Some(next_selected_index);
        while self.thumbnail_indices.len() > 3 {
            self.thumbnail_indices.remove(0);
        }
        true
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn selecting_thumbnail_promotes_article_to_primary_slot() {
        let mut carousel = NewsCarousel::default();
        carousel.set_articles(vec![
            LatestNewsInfo {
                title: String::from("Main"),
                image: String::from("a.png"),
                ..LatestNewsInfo::default()
            },
            LatestNewsInfo {
                title: String::from("One"),
                image: String::from("b.png"),
                ..LatestNewsInfo::default()
            },
            LatestNewsInfo {
                title: String::from("Two"),
                image: String::from("c.png"),
                ..LatestNewsInfo::default()
            },
            LatestNewsInfo {
                title: String::from("Three"),
                image: String::from("d.png"),
                ..LatestNewsInfo::default()
            },
        ]);

        assert_eq!(carousel.current().unwrap().title, "Main");
        assert!(carousel.select_thumbnail(1));
        assert_eq!(carousel.current().unwrap().title, "Two");
        assert_eq!(carousel.thumbnails().len(), 3);
        assert!(
            carousel
                .thumbnails()
                .iter()
                .any(|article| article.title == "Main")
        );
    }
}
