//! Telemetry: latency percentiles, FPS, unique frames, drops, pacing.
//! Presentation is measured at display, not decoder submission.

#[derive(Debug, Clone, Default)]
pub struct Stats {
    pub samples_ms: Vec<f64>,
    pub frames_presented: u64,
    pub frames_unique: u64,
    pub frames_dropped: u64,
}

impl Stats {
    pub fn record_latency_ms(&mut self, ms: f64) {
        self.samples_ms.push(ms);
    }
    pub fn percentile(&self, p: f64) -> Option<f64> {
        if self.samples_ms.is_empty() {
            return None;
        }
        let mut sorted = self.samples_ms.clone();
        sorted.sort_by(|a, b| a.partial_cmp(b).unwrap_or(std::cmp::Ordering::Equal));
        let idx = ((p / 100.0) * (sorted.len() - 1) as f64).round() as usize;
        Some(sorted[idx])
    }
    pub fn median(&self) -> Option<f64> {
        self.percentile(50.0)
    }
    pub fn p95(&self) -> Option<f64> {
        self.percentile(95.0)
    }
    pub fn p99(&self) -> Option<f64> {
        self.percentile(99.0)
    }
    pub fn unique_ratio(&self) -> f64 {
        if self.frames_presented == 0 {
            return 0.0;
        }
        self.frames_unique as f64 / self.frames_presented as f64
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn percentiles_on_known_set() {
        let mut s = Stats::default();
        for v in [10.0, 20.0, 30.0, 40.0, 50.0] {
            s.record_latency_ms(v);
        }
        assert_eq!(s.median(), Some(30.0));
        assert_eq!(s.p95(), Some(50.0));
        assert_eq!(s.p99(), Some(50.0));
    }

    #[test]
    fn unique_ratio() {
        let mut s = Stats::default();
        s.frames_presented = 100;
        s.frames_unique = 90;
        s.frames_dropped = 10;
        assert_eq!(s.unique_ratio(), 0.9);
    }

    #[test]
    fn empty_stats_have_no_percentiles() {
        assert_eq!(Stats::default().median(), None);
    }
}
