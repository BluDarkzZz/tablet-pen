//! Pen / touch input: independent lifetimes, coalescing, pressure curve.
//! Down/up boundaries are never dropped; only pending motion coalesces.

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PenKind {
    Hover,
    Down,
    Move,
    Up,
    Leave,
    Cancel,
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct PenEvent {
    pub kind: PenKind,
    pub x: i32,
    pub y: i32,
    pub pressure: f32,
    pub tilt_x: f32,
    pub tilt_y: f32,
    pub eraser: bool,
}

/// Coalesce pending motion only; boundaries pass through untouched.
pub fn coalesce(events: &[PenEvent]) -> Vec<PenEvent> {
    let mut out: Vec<PenEvent> = Vec::new();
    for e in events {
        if e.kind == PenKind::Move && matches!(out.last(), Some(last) if last.kind == PenKind::Move)
        {
            out.pop();
        }
        out.push(*e);
    }
    out
}

/// Map raw pressure 0..1 through a piecewise-linear curve with knots.
/// Preserves 0 and 1; monotonic if knots are ascending.
pub fn apply_pressure_curve(raw: f32, knots: &[(f32, f32)]) -> f32 {
    if raw <= 0.0 {
        return 0.0;
    }
    if raw >= 1.0 {
        return 1.0;
    }
    if knots.is_empty() {
        return raw;
    }
    let mut prev = (0.0f32, 0.0f32);
    for &(x, y) in knots {
        if raw <= x {
            let t = if x == prev.0 {
                0.0
            } else {
                (raw - prev.0) / (x - prev.0)
            };
            return prev.1 + t * (y - prev.1);
        }
        prev = (x, y);
    }
    // Beyond last knot: extrapolate flat to 1 at 1.0
    let t = (raw - prev.0) / (1.0 - prev.0);
    prev.1 + t * (1.0 - prev.1)
}

/// Release all session-owned contacts on shared interruption.
pub fn release_all(events: &[PenEvent]) -> Vec<PenEvent> {
    let mut out = Vec::new();
    for e in events {
        if e.kind == PenKind::Down || e.kind == PenKind::Move {
            out.push(PenEvent {
                kind: PenKind::Cancel,
                x: e.x,
                y: e.y,
                pressure: 0.0,
                tilt_x: 0.0,
                tilt_y: 0.0,
                eraser: e.eraser,
            });
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ev(k: PenKind, x: i32) -> PenEvent {
        PenEvent {
            kind: k,
            x,
            y: 0,
            pressure: 0.5,
            tilt_x: 0.0,
            tilt_y: 0.0,
            eraser: false,
        }
    }

    #[test]
    fn coalesce_keeps_boundaries() {
        let input = vec![
            ev(PenKind::Down, 0),
            ev(PenKind::Move, 1),
            ev(PenKind::Move, 2),
            ev(PenKind::Move, 3),
            ev(PenKind::Up, 3),
        ];
        let out = coalesce(&input);
        assert_eq!(out.len(), 3);
        assert_eq!(out[0].kind, PenKind::Down);
        assert_eq!(out[2].kind, PenKind::Up);
        assert_eq!(out[1].x, 3);
    }

    #[test]
    fn pressure_curve_endpoints_and_midpoint() {
        assert_eq!(apply_pressure_curve(0.0, &[(0.5, 0.25)]), 0.0);
        assert_eq!(apply_pressure_curve(1.0, &[(0.5, 0.25)]), 1.0);
        assert_eq!(apply_pressure_curve(0.25, &[(0.5, 0.25)]), 0.125);
        assert_eq!(apply_pressure_curve(0.75, &[(0.5, 0.25)]), 0.625);
    }

    #[test]
    fn release_all_cancels_active_contacts() {
        let input = vec![
            ev(PenKind::Down, 1),
            ev(PenKind::Move, 2),
            ev(PenKind::Up, 2),
        ];
        let out = release_all(&input);
        assert_eq!(out.len(), 2);
        assert!(out.iter().all(|e| e.kind == PenKind::Cancel));
    }
}
