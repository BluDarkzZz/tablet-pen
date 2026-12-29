//! Persisted preferences: stable names, legacy parsing, upgrade behavior.
//! Names mirror legacy keys; parsing never panics on unknown values.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TouchMode {
    Touch,
    Gestures,
    Pen,
}

impl TouchMode {
    pub fn parse(s: &str) -> Self {
        match s {
            "touch" => TouchMode::Touch,
            "gestures" => TouchMode::Gestures,
            "pen" => TouchMode::Pen,
            // legacy fallback: canvasGestures=true => Gestures
            _ => TouchMode::Touch,
        }
    }
    pub fn as_str(&self) -> &'static str {
        match self {
            TouchMode::Touch => "touch",
            TouchMode::Gestures => "gestures",
            TouchMode::Pen => "pen",
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Settings {
    pub touch_mode: TouchMode,
    pub fit_mode: bool, // true = Fit (letterbox), false = Fill (crop)
    pub wireless_enabled: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Settings {
            touch_mode: TouchMode::Touch,
            fit_mode: true,
            wireless_enabled: false,
        }
    }
}

/// Parse legacy preference map; unknown keys ignored, missing keys default.
pub fn parse_legacy(map: &std::collections::HashMap<String, String>) -> Settings {
    let touch_mode = if let Some(v) = map.get("touchMode") {
        TouchMode::parse(v)
    } else if map
        .get("canvasGestures")
        .map(|v| v == "true")
        .unwrap_or(false)
    {
        TouchMode::Gestures
    } else {
        TouchMode::Touch
    };
    Settings {
        touch_mode,
        fit_mode: map.get("fitMode").map(|v| v != "fill").unwrap_or(true),
        wireless_enabled: map
            .get("wirelessEnabled")
            .map(|v| v == "true")
            .unwrap_or(false),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    #[test]
    fn legacy_canvas_gestures_fallback() {
        let mut m = HashMap::new();
        m.insert("canvasGestures".into(), "true".into());
        assert_eq!(parse_legacy(&m).touch_mode, TouchMode::Gestures);
        m.insert("touchMode".into(), "pen".into());
        assert_eq!(parse_legacy(&m).touch_mode, TouchMode::Pen);
    }

    #[test]
    fn unknown_touch_mode_defaults_to_touch() {
        assert_eq!(TouchMode::parse("bogus"), TouchMode::Touch);
        assert_eq!(TouchMode::parse("pen").as_str(), "pen");
    }

    #[test]
    fn defaults_when_empty() {
        assert_eq!(parse_legacy(&HashMap::new()), Settings::default());
    }
}
