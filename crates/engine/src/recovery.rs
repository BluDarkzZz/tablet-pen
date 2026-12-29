//! Connection recovery policy: backoff schedule, max attempts, failover state.
//! Pure-std; the transport layer drives actual reconnects.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RecoveryMode {
    /// Wait for the cable; do not fall back to Wi-Fi.
    UsbOnly,
    /// Stay wireless while charging; do not use USB.
    WifiOnly,
    /// Prefer healthy USB, fall back to paired Wi-Fi after sustained loss,
    /// return to validated USB when it reappears.
    Auto,
}

#[derive(Debug, Clone)]
pub struct RecoveryPolicy {
    pub mode: RecoveryMode,
    pub max_attempts: u32,
    pub initial_backoff_ms: u32,
    pub max_backoff_ms: u32,
}

impl Default for RecoveryPolicy {
    fn default() -> Self {
        RecoveryPolicy {
            mode: RecoveryMode::Auto,
            max_attempts: 8,
            initial_backoff_ms: 1000,
            max_backoff_ms: 30000,
        }
    }
}

/// Mutable recovery state advanced by the transport layer on each failure.
#[derive(Debug, Clone, Default)]
pub struct RecoveryState {
    pub attempts: u32,
    pub next_retry_ms: u32,
    pub last_error: Option<String>,
}

impl RecoveryState {
    pub fn next_backoff_ms(&self, policy: &RecoveryPolicy) -> u32 {
        // Exponential backoff: initial * 2^attempts, clamped to max.
        let exp = (policy.initial_backoff_ms as u64) * (2u64.pow(self.attempts.min(30)));
        let clamped = exp.min(policy.max_backoff_ms as u64);
        clamped as u32
    }

    pub fn record_failure(&mut self, policy: &RecoveryPolicy, error: String) {
        self.attempts += 1;
        self.last_error = Some(error);
        self.next_retry_ms = self.next_backoff_ms(policy);
    }

    pub fn record_success(&mut self) {
        self.attempts = 0;
        self.next_retry_ms = 0;
        self.last_error = None;
    }

    pub fn exhausted(&self, policy: &RecoveryPolicy) -> bool {
        self.attempts >= policy.max_attempts
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn backoff_grows_and_clamps() {
        let policy = RecoveryPolicy {
            initial_backoff_ms: 1000,
            max_backoff_ms: 4000,
            ..Default::default()
        };
        let mut st = RecoveryState::default();
        assert_eq!(st.next_backoff_ms(&policy), 1000);
        st.record_failure(&policy, "e1".into());
        assert_eq!(st.next_backoff_ms(&policy), 2000);
        st.record_failure(&policy, "e2".into());
        assert_eq!(st.next_backoff_ms(&policy), 4000); // clamped
        st.record_failure(&policy, "e3".into());
        assert_eq!(st.next_backoff_ms(&policy), 4000); // stays clamped
    }

    #[test]
    fn success_resets_state() {
        let policy = RecoveryPolicy::default();
        let mut st = RecoveryState::default();
        st.record_failure(&policy, "x".into());
        st.record_success();
        assert_eq!(st.attempts, 0);
        assert_eq!(st.next_retry_ms, 0);
        assert!(st.last_error.is_none());
        assert!(!st.exhausted(&policy));
    }

    #[test]
    fn exhaustion_after_max_attempts() {
        let policy = RecoveryPolicy {
            max_attempts: 3,
            ..Default::default()
        };
        let mut st = RecoveryState::default();
        for i in 0..2 {
            st.record_failure(&policy, format!("err{i}"));
            assert!(!st.exhausted(&policy));
        }
        st.record_failure(&policy, "err2".into());
        assert!(st.exhausted(&policy));
    }
}
