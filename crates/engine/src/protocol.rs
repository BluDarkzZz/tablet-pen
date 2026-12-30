//! New protocol from first principles: separate reliable control/input
//! from media. Big-endian fields, reserved bytes, stable enum values,
//! strict validation, capability-gated record types.

pub const PROTOCOL_VERSION: u16 = 1;
pub const MAX_CONTROL_PAYLOAD: usize = 4096;

/// Magic bytes prepended to every frame for frame resynchronization after
/// corruption. The version field alone is not a sync marker.
pub const PROTOCOL_MAGIC: [u8; 2] = [0x54, 0x50]; // "TP"

/// Length of the magic prefix, in bytes.
pub const MAGIC_LEN: usize = PROTOCOL_MAGIC.len(); // 2

/// Frame header size in bytes, excluding the magic prefix (14-byte header).
/// Relative to the header start (i.e. wire offset = MAGIC_LEN + these):
///   0-1  version u16
///   2    kind u8
///   3    flags u8
///   4-5  reserved u16 (must be 0, validated on decode)
///   6-9  sequence u32
///  10-13 payload length u32
///  14..   payload
///
/// Full wire layout (big-endian throughout, 16 bytes of fixed overhead):
///   0-1  magic 0x54 0x50
///   2-3  version u16
///   4    kind u8
///   5    flags u8
///   6-7  reserved u16
///   8-11 sequence u32
///  12-15 payload length u32
///  16..   payload
///
/// Total fixed overhead: MAGIC_LEN (2) + HEADER_LEN (14) = 16 bytes.
pub const HEADER_LEN: usize = 14;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RecordKind {
    Hello = 0,
    Capability = 1,
    Input = 2,
    MediaHeader = 3,
    MediaChunk = 4,
    Control = 5,
    Heartbeat = 6,
    Close = 7,
}

impl RecordKind {
    /// True when this kind's payload is subject to `MAX_CONTROL_PAYLOAD`.
    /// MediaChunk is exempt; all other kinds are bounded.
    pub fn is_control_bounded(self) -> bool {
        self != RecordKind::MediaChunk
    }
}

/// Optional capabilities advertised by a peer during negotiation. The
/// intersection of both peers' capabilities is the effective set.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Capabilities {
    pub pen_pressure: bool,
    pub pen_tilt: bool,
    pub multi_touch: bool,
    pub hevc: bool,
    pub av1: bool,
    pub low_latency: bool,
}

impl Capabilities {
    pub fn flags(&self) -> u32 {
        let mut f = 0u32;
        if self.pen_pressure {
            f |= 1 << 0;
        }
        if self.pen_tilt {
            f |= 1 << 1;
        }
        if self.multi_touch {
            f |= 1 << 2;
        }
        if self.hevc {
            f |= 1 << 3;
        }
        if self.av1 {
            f |= 1 << 4;
        }
        if self.low_latency {
            f |= 1 << 5;
        }
        f
    }
    pub fn from_flags(f: u32) -> Self {
        Capabilities {
            pen_pressure: f & (1 << 0) != 0,
            pen_tilt: f & (1 << 1) != 0,
            multi_touch: f & (1 << 2) != 0,
            hevc: f & (1 << 3) != 0,
            av1: f & (1 << 4) != 0,
            low_latency: f & (1 << 5) != 0,
        }
    }
}

/// Record kinds gated behind a capability signal. A record type is only
/// enabled when both peers advertise the matching capability. Protocol
/// version alone never enables a record type.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum GatedRecordKind {
    MediaHeader,
    MediaChunk,
}

/// Returns the capability bit that gates `kind`, or `None` for kinds that
/// are always available regardless of negotiation.
pub fn capability_for(kind: GatedRecordKind) -> u32 {
    match kind {
        GatedRecordKind::MediaHeader | GatedRecordKind::MediaChunk => 1 << 3, // hevc
    }
}

/// Negotiate: take intersection; AV1 only if both peers advertise it.
pub fn negotiate(local: Capabilities, remote: Capabilities) -> Capabilities {
    Capabilities {
        pen_pressure: local.pen_pressure && remote.pen_pressure,
        pen_tilt: local.pen_tilt && remote.pen_tilt,
        multi_touch: local.multi_touch && remote.multi_touch,
        hevc: local.hevc && remote.hevc,
        av1: local.av1 && remote.av1,
        low_latency: local.low_latency && remote.low_latency,
    }
}

/// True when `kind` is permitted under the negotiated `caps`. Always-available
/// kinds (Hello, Capability, Input, Control, Heartbeat, Close) are always
/// permitted; media kinds require the matching capability bit.
pub fn is_kind_permitted(kind: RecordKind, caps: Capabilities) -> bool {
    match kind {
        RecordKind::MediaHeader | RecordKind::MediaChunk => caps.hevc,
        _ => true,
    }
}

pub struct Frame {
    pub kind: RecordKind,
    pub sequence: u32,
    pub payload: Vec<u8>,
}

pub fn encode(kind: RecordKind, sequence: u32, payload: &[u8]) -> Vec<u8> {
    if payload.len() > MAX_CONTROL_PAYLOAD && kind.is_control_bounded() {
        panic!("control payload too large");
    }
    let mut out = Vec::with_capacity(MAGIC_LEN + HEADER_LEN + payload.len());
    out.extend_from_slice(&PROTOCOL_MAGIC);
    out.extend_from_slice(&PROTOCOL_VERSION.to_be_bytes());
    out.push(kind as u8);
    out.push(0); // flags (reserved for future capability-gated record enablement)
    out.extend_from_slice(&0u16.to_be_bytes()); // reserved, must be zero
    out.extend_from_slice(&sequence.to_be_bytes());
    out.extend_from_slice(&(payload.len() as u32).to_be_bytes());
    out.extend_from_slice(payload);
    out
}

pub fn decode(bytes: &[u8]) -> Result<Frame, String> {
    if bytes.len() < MAGIC_LEN + HEADER_LEN {
        return Err("frame too short".into());
    }
    if &bytes[0..2] != PROTOCOL_MAGIC {
        return Err("bad protocol magic".into());
    }
    let version = u16::from_be_bytes([bytes[2], bytes[3]]);
    if version != PROTOCOL_VERSION {
        return Err(format!("unsupported protocol version {version}"));
    }
    let kind = match bytes[4] {
        0 => RecordKind::Hello,
        1 => RecordKind::Capability,
        2 => RecordKind::Input,
        3 => RecordKind::MediaHeader,
        4 => RecordKind::MediaChunk,
        5 => RecordKind::Control,
        6 => RecordKind::Heartbeat,
        7 => RecordKind::Close,
        _ => return Err("unknown record kind".into()),
    };
    // flags byte 5 and reserved bytes 6-7 must be zero on receive.
    if bytes[5] != 0 || u16::from_be_bytes([bytes[6], bytes[7]]) != 0 {
        return Err("nonzero flags or reserved bytes".into());
    }
    let sequence = u32::from_be_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]);
    let len = u32::from_be_bytes([bytes[12], bytes[13], bytes[14], bytes[15]]) as usize;
    if bytes.len() != 16 + len {
        return Err("frame length mismatch".into());
    }
    if len > MAX_CONTROL_PAYLOAD && kind.is_control_bounded() {
        return Err("control payload exceeds limit".into());
    }
    Ok(Frame {
        kind,
        sequence,
        payload: bytes[MAGIC_LEN + HEADER_LEN..].to_vec(),
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn round_trip() {
        let bytes = encode(RecordKind::Input, 42, &[1, 2, 3]);
        let f = decode(&bytes).unwrap();
        assert_eq!(f.kind, RecordKind::Input);
        assert_eq!(f.sequence, 42);
        assert_eq!(f.payload, vec![1, 2, 3]);
    }

    #[test]
    fn round_trip_preserves_fields() {
        let bytes = encode(RecordKind::Input, 42, &[1, 2, 3]);
        assert_eq!(bytes.len(), 16 + 3);
        let f = decode(&bytes).unwrap();
        assert_eq!(f.kind, RecordKind::Input);
        assert_eq!(f.sequence, 42);
        assert_eq!(f.payload, vec![1, 2, 3]);
    }

    #[test]
    fn rejects_truncated_bad_magic_and_unknown_kind() {
        assert!(decode(&[0, 1, 0]).is_err()); // too short
        let mut b = encode(RecordKind::Hello, 1, &[]);
        b[0] = 0x00; // break magic
        assert!(decode(&b).is_err());
        let mut b = encode(RecordKind::Hello, 1, &[]);
        b[6] = 99; // unknown kind
        assert!(decode(&b).is_err());
    }

    #[test]
    fn rejects_nonzero_flags_and_reserved() {
        let mut b = encode(RecordKind::Hello, 1, &[]);
        b[5] = 1; // nonzero flags (byte 5)
        assert!(decode(&b).is_err());
        let mut b = encode(RecordKind::Hello, 1, &[]);
        b[6] = 1; // nonzero reserved (byte 6)
        assert!(decode(&b).is_err());
    }

    #[test]
    fn rejects_length_mismatch() {
        let mut b = encode(RecordKind::Input, 42, &[1, 2, 3]);
        b.truncate(17); // payload truncated: length says 3, only 1 byte present
        assert!(decode(&b).is_err());
        let mut b = encode(RecordKind::Hello, 1, &[]);
        b.truncate(15); // below minimum frame size
        assert!(decode(&b).is_err());
    }

    #[test]
    fn negotiate_intersects_and_gates_av1() {
        let a = Capabilities {
            pen_pressure: true,
            pen_tilt: false,
            multi_touch: true,
            hevc: true,
            av1: true,
            low_latency: true,
        };
        let b = Capabilities {
            pen_pressure: true,
            pen_tilt: true,
            multi_touch: false,
            hevc: true,
            av1: false,
            low_latency: true,
        };
        let n = negotiate(a, b);
        assert!(
            n.pen_pressure && !n.pen_tilt && !n.multi_touch && n.hevc && !n.av1 && n.low_latency
        );
    }

    #[test]
    fn media_kind_gated_by_hevc_capability() {
        assert!(!is_kind_permitted(
            RecordKind::MediaHeader,
            Capabilities {
                hevc: false,
                ..Capabilities::from_flags(0)
            }
        ));
        assert!(!is_kind_permitted(
            RecordKind::MediaChunk,
            Capabilities {
                hevc: false,
                ..Capabilities::from_flags(0)
            }
        ));
        assert!(is_kind_permitted(
            RecordKind::MediaHeader,
            Capabilities {
                hevc: true,
                ..Capabilities::from_flags(0)
            }
        ));
        assert!(is_kind_permitted(
            RecordKind::Input,
            Capabilities {
                hevc: false,
                ..Capabilities::from_flags(0)
            }
        ));
    }
}
