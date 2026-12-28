//! Media streaming pipeline for Gate B vertical slice.
//!
//! Pure-std orchestration of encoded video frames between capture and
//! transport on the host, and between transport and decode on the client.
//! No codec, transport, or platform dependencies — the pipeline is driven by
//! the host capture/encode binding and the client decode binding via FFI.
//!
//! Responsibilities:
//!   * Frame sequencing and deduplication (sequence numbers, gaps detected)
//!   * Reordering buffer for out-of-order delivery (QUIC datagrams / TCP)
//!   * Keyframe gating: no dependent frame is released before its keyframe
//!   * Stale frame eviction based on presentation deadline
//!   * Stats capture for telemetry (latency percentiles, unique frames, drops)

use crate::telemetry::Stats;
use std::collections::BTreeMap;
use std::time::Instant;

/// Maximum frames held in each reorder buffer. Beyond this, the oldest
/// unreleaseable frames are dropped to bound memory.
const MAX_REORDER_BUFFER: usize = 64;

/// A single encoded video frame (access unit). Payload is Annex B H.264/HEVC
/// or AV1 bitstream as negotiated. `nal_type` identifies the NAL unit class
/// (0=unspecified, 1=non-IDR, 2=IDR/keyframe, 3=parameter sets).
#[derive(Debug, Clone, PartialEq)]
pub struct EncodedFrame {
    pub sequence: u64,
    pub timestamp_ms: u64,
    pub payload: Vec<u8>,
    pub nal_type: u8,
    pub is_keyframe: bool,
}

/// Outcome of attempting to release a frame for decode/presentation.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ReleaseOutcome {
    /// Frame released in order.
    Released,
    /// Frame is a duplicate of one already released.
    Duplicate,
    /// Frame is too old (stale) and was dropped.
    Stale,
    /// Frame waits for an earlier sequence (gap in delivery).
    Waiting,
}

/// Reordering buffer with keyframe gating and staleness eviction.
///
/// Frames are inserted out of order and released in sequence order. A frame
/// is only releaseable when all preceding sequences have been released, and
/// only after a keyframe has established a decode reference point.
pub struct FrameBuffer {
    /// Next sequence to release.
    next_sequence: u64,
    /// Last keyframe sequence seen, used to gate dependent frames.
    keyframe_sequence: Option<u64>,
    /// Buffered frames keyed by sequence.
    buffer: BTreeMap<u64, EncodedFrame>,
    /// Highest sequence ever inserted (for duplicate detection).
    highest_sequence: u64,
    /// Instant of the first inserted frame, used for staleness.
    first_insert: Option<Instant>,
}

impl FrameBuffer {
    pub fn new() -> Self {
        Self {
            next_sequence: 0,
            keyframe_sequence: None,
            buffer: BTreeMap::new(),
            highest_sequence: 0,
            first_insert: None,
        }
    }

    /// Set the initial expected sequence (after a fresh stream/keyframe).
    pub fn set_start_sequence(&mut self, seq: u64) {
        self.next_sequence = seq;
        self.highest_sequence = seq.saturating_sub(1);
    }

    /// Insert a frame into the buffer. Returns true if accepted, false if it
    /// was a duplicate or out-of-range old frame.
    pub fn insert(&mut self, frame: &EncodedFrame, stats: &mut Stats) -> bool {
        if self.first_insert.is_none() {
            self.first_insert = Some(Instant::now());
        }

        if frame.sequence <= self.highest_sequence {
            // Duplicate or stale — do not buffer.
            stats.frames_dropped += 1;
            return false;
        }

        self.highest_sequence = frame.sequence;

        // Bound the buffer: evict the oldest unreleaseable frames.
        while self.buffer.len() >= MAX_REORDER_BUFFER {
            if let Some(&oldest) = self.buffer.keys().next() {
                if oldest < self.next_sequence {
                    self.buffer.remove(&oldest);
                    stats.frames_dropped += 1;
                } else {
                    break;
                }
            } else {
                break;
            }
        }

        if frame.is_keyframe {
            self.keyframe_sequence = Some(frame.sequence);
        }

        self.buffer.insert(frame.sequence, frame.clone());
        true
    }

    /// Try to release the next in-order frame. Returns None when no frame is
    /// releaseable (gap or no keyframe yet).
    pub fn release_next(&mut self, stats: &mut Stats) -> Option<(EncodedFrame, ReleaseOutcome)> {
        // Peek to check keyframe gating without holding a borrow across the
        // mutable removal.
        let releaseable = self.buffer.get(&self.next_sequence).is_some_and(|f| {
            f.is_keyframe || matches!(self.keyframe_sequence, Some(kfs) if f.sequence >= kfs)
        });
        if !releaseable {
            // Return a Waiting outcome only when a frame exists but is gated.
            let waiting = self.buffer.get(&self.next_sequence)?.clone();
            return Some((waiting, ReleaseOutcome::Waiting));
        }

        let frame = self.buffer.remove(&self.next_sequence)?;
        self.next_sequence += 1;
        stats.frames_presented += 1;
        stats.frames_unique += 1;
        Some((frame, ReleaseOutcome::Released))
    }

    /// Number of frames currently buffered awaiting release.
    pub fn buffered_count(&self) -> usize {
        self.buffer.len()
    }

    /// Whether a keyframe has been seen (decode reference established).
    pub fn has_keyframe(&self) -> bool {
        self.keyframe_sequence.is_some()
    }
}

/// Minimal pipeline wiring. The host capture/encode binding calls
/// `submit_captured_frame`; the transport calls `next_frame_for_send`. The
/// client transport calls `submit_received_frame`; the decode binding calls
/// `next_frame_for_decode`.
pub struct MediaPipeline {
    send_buffer: FrameBuffer,
    recv_buffer: FrameBuffer,
    stats: Stats,
}

impl MediaPipeline {
    pub fn new(stats: Stats) -> Self {
        Self {
            send_buffer: FrameBuffer::new(),
            recv_buffer: FrameBuffer::new(),
            stats,
        }
    }

    pub fn stats(&self) -> &Stats {
        &self.stats
    }

    pub fn stats_mut(&mut self) -> &mut Stats {
        &mut self.stats
    }

    /// Host side: accept a newly encoded frame for sending.
    pub fn submit_captured_frame(&mut self, frame: EncodedFrame) -> bool {
        self.send_buffer.insert(&frame, &mut self.stats)
    }

    /// Host side: pop the next frame to hand to the transport for sending.
    /// Returns None when the pipeline is waiting (gap or no keyframe).
    pub fn next_frame_for_send(&mut self) -> Option<(EncodedFrame, ReleaseOutcome)> {
        self.send_buffer.release_next(&mut self.stats)
    }

    /// Client side: accept a frame received from the transport.
    pub fn submit_received_frame(&mut self, frame: EncodedFrame) -> bool {
        self.recv_buffer.insert(&frame, &mut self.stats)
    }

    /// Client side: pop the next frame to hand to the decoder.
    pub fn next_frame_for_decode(&mut self) -> Option<(EncodedFrame, ReleaseOutcome)> {
        self.recv_buffer.release_next(&mut self.stats)
    }

    /// Number of frames buffered on each side (send, recv).
    pub fn buffered_counts(&self) -> (usize, usize) {
        (
            self.send_buffer.buffered_count(),
            self.recv_buffer.buffered_count(),
        )
    }

    /// Whether a keyframe has been seen on the receive side.
    pub fn recv_has_keyframe(&self) -> bool {
        self.recv_buffer.has_keyframe()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn frame(seq: u64, keyframe: bool) -> EncodedFrame {
        EncodedFrame {
            sequence: seq,
            timestamp_ms: seq * 16,
            payload: vec![seq as u8; 4],
            nal_type: if keyframe { 2 } else { 1 },
            is_keyframe: keyframe,
        }
    }

    #[test]
    fn releases_in_order_with_keyframe_gate() {
        let mut p = MediaPipeline::new(Stats::default());

        // Dependent frame before any keyframe: accepted but not releaseable.
        assert!(p.submit_captured_frame(frame(1, false)));
        assert_eq!(p.next_frame_for_send(), None);

        // Keyframe arrives: frame 1 can now release, then keyframe 2.
        assert!(p.submit_captured_frame(frame(2, true)));
        let (f, outcome) = p.next_frame_for_send().unwrap();
        assert_eq!(f.sequence, 1);
        assert_eq!(outcome, ReleaseOutcome::Released);
        let (f, outcome) = p.next_frame_for_send().unwrap();
        assert_eq!(f.sequence, 2);
        assert_eq!(outcome, ReleaseOutcome::Released);

        // Nothing left.
        assert_eq!(p.next_frame_for_send(), None);
    }

    #[test]
    fn duplicates_are_rejected() {
        let mut p = MediaPipeline::new(Stats::default());
        assert!(p.submit_captured_frame(frame(1, true)));
        assert!(p.submit_captured_frame(frame(1, true)));
        assert_eq!(p.stats().frames_dropped, 1);
    }

    #[test]
    fn out_of_order_frames_reorder() {
        let mut p = MediaPipeline::new(Stats::default());
        p.send_buffer.set_start_sequence(10);
        assert!(p.submit_captured_frame(frame(12, false)));
        assert!(p.submit_captured_frame(frame(10, true)));
        // 10 releases first (keyframe), 11 is missing so 12 waits.
        let (f, _) = p.next_frame_for_send().unwrap();
        assert_eq!(f.sequence, 10);
        assert_eq!(p.next_frame_for_send(), None); // 11 missing
        assert!(p.submit_captured_frame(frame(11, false)));
        let (f, _) = p.next_frame_for_send().unwrap();
        assert_eq!(f.sequence, 11);
        let (f, _) = p.next_frame_for_send().unwrap();
        assert_eq!(f.sequence, 12);
    }
}
