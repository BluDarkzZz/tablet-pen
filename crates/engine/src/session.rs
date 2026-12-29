//! Session lifecycle: Idle -> Connecting -> Connected -> (Paused | Closed).
//! Pure-std; no transport dependencies. Drives connect/pause/resume/disconnect
//! boundaries and tracks reconnect counts for the recovery layer.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SessionState {
    Idle,
    Connecting,
    Connected,
    Paused,
    Closed,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SessionEvent {
    ConnectRequested,
    Connected,
    PauseRequested,
    ResumeRequested,
    DisconnectRequested,
    TransportLost,
    TransportRecovered,
    Closed,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum SessionError {
    InvalidTransition(SessionState, SessionEvent),
    AlreadyClosed,
}

/// A single streaming session for one monitor/transport pair.
#[derive(Debug, Clone)]
pub struct Session {
    pub id: u64,
    pub state: SessionState,
    pub reconnects: u32,
}

impl Session {
    pub fn new(id: u64) -> Self {
        Session {
            id,
            state: SessionState::Idle,
            reconnects: 0,
        }
    }

    /// Apply an event, returning the new state or an error for invalid
    /// transitions. Down/up-style boundaries (connect/close) are never
    /// coalesced; only motion-grade events coalesce in the input layer.
    pub fn transition(&mut self, event: SessionEvent) -> Result<SessionState, SessionError> {
        let next = match (self.state, event) {
            (SessionState::Idle, SessionEvent::ConnectRequested) => SessionState::Connecting,
            (SessionState::Connecting, SessionEvent::Connected) => SessionState::Connected,
            (SessionState::Connected, SessionEvent::PauseRequested) => SessionState::Paused,
            (SessionState::Paused, SessionEvent::ResumeRequested) => SessionState::Connected,
            (SessionState::Connected, SessionEvent::TransportLost) => SessionState::Connecting,
            (SessionState::Connecting, SessionEvent::TransportRecovered) => SessionState::Connected,
            (SessionState::Connected | SessionState::Paused, SessionEvent::DisconnectRequested) => {
                SessionState::Closed
            }
            (SessionState::Connected, SessionEvent::Closed) => SessionState::Closed,
            (SessionState::Paused, SessionEvent::Closed) => SessionState::Closed,
            (SessionState::Closed, _) => return Err(SessionError::AlreadyClosed),
            (s, e) => return Err(SessionError::InvalidTransition(s, e)),
        };
        if matches!(next, SessionState::Connecting)
            && matches!(self.state, SessionState::Connected | SessionState::Paused)
        {
            self.reconnects += 1;
        }
        self.state = next;
        Ok(next)
    }

    pub fn is_connected(&self) -> bool {
        self.state == SessionState::Connected
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn connect_then_pause_then_resume() {
        let mut s = Session::new(1);
        assert_eq!(
            s.transition(SessionEvent::ConnectRequested).unwrap(),
            SessionState::Connecting
        );
        assert_eq!(
            s.transition(SessionEvent::Connected).unwrap(),
            SessionState::Connected
        );
        assert_eq!(
            s.transition(SessionEvent::PauseRequested).unwrap(),
            SessionState::Paused
        );
        assert_eq!(
            s.transition(SessionEvent::ResumeRequested).unwrap(),
            SessionState::Connected
        );
        assert!(s.is_connected());
    }

    #[test]
    fn closed_session_rejects_events() {
        let mut s = Session::new(2);
        assert!(s.transition(SessionEvent::DisconnectRequested).is_err());
        s.transition(SessionEvent::ConnectRequested).unwrap();
        s.transition(SessionEvent::Connected).unwrap();
        assert_eq!(
            s.transition(SessionEvent::Closed).unwrap(),
            SessionState::Closed
        );
        assert!(s.transition(SessionEvent::ResumeRequested).is_err());
    }

    #[test]
    fn transport_lost_increments_reconnect() {
        let mut s = Session::new(3);
        s.transition(SessionEvent::ConnectRequested).unwrap();
        s.transition(SessionEvent::Connected).unwrap();
        s.transition(SessionEvent::TransportLost).unwrap();
        assert_eq!(s.state, SessionState::Connecting);
        assert_eq!(s.reconnects, 1);
        assert_eq!(
            s.transition(SessionEvent::TransportRecovered).unwrap(),
            SessionState::Connected
        );
    }
}
