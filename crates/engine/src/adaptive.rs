//! Adaptive quality presets and current streaming targets.
//! Pure-std telemetry model; the adaptation controller (hysteresis, jitter,
//! bitrate step-down) lives in the transport/adaptation layer and consumes
//! these presets and targets.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Codec {
    Avc,
    Hevc,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum QualityPreset {
    /// Fully automatic, capability-detected codec and quality.
    Auto,
    /// Minimal latency, lowest bitrate, capped frame rate.
    UltraLowLatency,
    /// Optimized for drawing: fine lines and text clarity.
    Drawing,
    /// Maximum visual quality within the transport budget.
    MaxQuality,
    /// Balanced for productivity / text work.
    Productivity,
    /// Reduced bitrate and frame rate to save battery.
    BatterySaver,
}

impl Default for QualityPreset {
    fn default() -> Self {
        QualityPreset::Auto
    }
}

/// Current negotiated streaming target. Published to both peers during
/// capability negotiation and updated by the adaptive controller.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct StreamingTarget {
    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub bitrate_bps: u32,
    pub codec: Codec,
}

impl Default for StreamingTarget {
    fn default() -> Self {
        StreamingTarget {
            width: 1280,
            height: 720,
            fps: 60,
            bitrate_bps: 6_000_000,
            codec: Codec::Hevc,
        }
    }
}

/// Preset defaults. These represent actual engineering differences in
/// bitrate, resolution cap, and frame-rate target — not marketing labels.
impl QualityPreset {
    pub fn default_target(&self) -> StreamingTarget {
        match self {
            QualityPreset::Auto => StreamingTarget {
                width: 1920,
                height: 1080,
                fps: 120,
                bitrate_bps: 10_000_000,
                codec: Codec::Hevc,
            },
            QualityPreset::UltraLowLatency => StreamingTarget {
                width: 1280,
                height: 720,
                fps: 60,
                bitrate_bps: 4_000_000,
                codec: Codec::Avc,
            },
            QualityPreset::Drawing => StreamingTarget {
                width: 1920,
                height: 1080,
                fps: 120,
                bitrate_bps: 12_000_000,
                codec: Codec::Hevc,
            },
            QualityPreset::MaxQuality => StreamingTarget {
                width: 3840,
                height: 2160,
                fps: 60,
                bitrate_bps: 25_000_000,
                codec: Codec::Hevc,
            },
            QualityPreset::Productivity => StreamingTarget {
                width: 1920,
                height: 1080,
                fps: 30,
                bitrate_bps: 3_000_000,
                codec: Codec::Avc,
            },
            QualityPreset::BatterySaver => StreamingTarget {
                width: 1280,
                height: 720,
                fps: 30,
                bitrate_bps: 2_000_000,
                codec: Codec::Avc,
            },
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn presets_have_distinct_targets() {
        let drawing = QualityPreset::Drawing.default_target();
        let saver = QualityPreset::BatterySaver.default_target();
        assert_ne!(drawing.bitrate_bps, saver.bitrate_bps);
        assert_ne!(drawing.fps, saver.fps);
        assert_eq!(drawing.codec, Codec::Hevc);
        assert_eq!(saver.codec, Codec::Avc);
    }

    #[test]
    fn default_target_is_1080p120() {
        let t = QualityPreset::default().default_target();
        assert_eq!(t.width, 1920);
        assert_eq!(t.height, 1080);
        assert_eq!(t.fps, 120);
    }
}
