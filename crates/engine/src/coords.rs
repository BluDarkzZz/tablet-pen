//! Physical-pixel coordinate mapping: monitor origin, inset, crop,
//! letterboxing, rotation, inclusive last pixels.

/// Axis-aligned source rectangle in physical pixels.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Rect {
    pub x: i32,
    pub y: i32,
    pub w: u32,
    pub h: u32,
}

impl Rect {
    pub fn contains(&self, px: i32, py: i32) -> bool {
        px >= self.x && py >= self.y && px < self.x + self.w as i32 && py < self.y + self.h as i32
    }
    /// Last inclusive pixel coordinate on each axis.
    pub fn last(&self) -> (i32, i32) {
        (self.x + self.w as i32 - 1, self.y + self.h as i32 - 1)
    }
}

/// Map a display pixel (in view coordinates) into source physical pixels.
/// `view` is the visible display rect; `source` is the captured monitor rect.
/// Returns None outside the view.
pub fn display_to_source(px: i32, py: i32, view: Rect, source: Rect) -> Option<(i32, i32)> {
    if !view.contains(px, py) {
        return None;
    }
    let fx = (px - view.x) as f64 / view.w.max(1) as f64;
    let fy = (py - view.y) as f64 / view.h.max(1) as f64;
    let sx = source.x + (fx * source.w as f64) as i32;
    let sy = source.y + (fy * source.h as f64) as i32;
    Some((sx, sy))
}

/// Letterbox (Fit) rect: largest rect inside `bounds` with `aspect` (w/h).
pub fn fit_rect(bounds: Rect, aspect: f64) -> Rect {
    let bw = bounds.w as f64;
    let bh = bounds.h as f64;
    let (w, h) = if bw / bh > aspect {
        (bh * aspect, bh)
    } else {
        (bw, bw / aspect)
    };
    let w = w.floor() as u32;
    let h = h.floor() as u32;
    let x = bounds.x + ((bounds.w - w) / 2) as i32;
    let y = bounds.y + ((bounds.h - h) / 2) as i32;
    Rect { x, y, w, h }
}

/// Fill (crop) rect: smallest rect inside `bounds` with `aspect`, centered.
pub fn fill_rect(bounds: Rect, aspect: f64) -> Rect {
    let bw = bounds.w as f64;
    let bh = bounds.h as f64;
    let (w, h) = if bw / bh > aspect {
        (bw, bw / aspect)
    } else {
        (bh * aspect, bh)
    };
    let w = w.ceil() as u32;
    let h = h.ceil() as u32;
    let x = bounds.x + ((bounds.w as i32 - w as i32) / 2).max(0);
    let y = bounds.y + ((bounds.h as i32 - h as i32) / 2).max(0);
    Rect { x, y, w, h }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn inclusive_last_pixel_maps() {
        let view = Rect {
            x: 0,
            y: 0,
            w: 10,
            h: 10,
        };
        let source = Rect {
            x: -100,
            y: -50,
            w: 1000,
            h: 500,
        };
        let (sx, sy) = display_to_source(9, 9, view, source).unwrap();
        assert_eq!((sx, sy), (900, 450));
        assert_eq!(display_to_source(10, 9, view, source), None);
        assert_eq!(view.last(), (9, 9));
    }

    #[test]
    fn signed_origin_offset() {
        let view = Rect {
            x: 5,
            y: 5,
            w: 10,
            h: 10,
        };
        let source = Rect {
            x: -2000,
            y: 0,
            w: 1920,
            h: 1080,
        };
        assert_eq!(display_to_source(5, 5, view, source), Some((-2000, 0)));
    }

    #[test]
    fn fit_letterboxes_wide_bounds() {
        let r = fit_rect(
            Rect {
                x: 0,
                y: 0,
                w: 1000,
                h: 500,
            },
            16.0 / 9.0,
        );
        assert_eq!(r.w, 888);
        assert_eq!(r.h, 500);
        assert_eq!(r.x, 56);
    }

    #[test]
    fn fill_crops_wide_bounds() {
        let r = fill_rect(
            Rect {
                x: 0,
                y: 0,
                w: 1000,
                h: 500,
            },
            16.0 / 9.0,
        );
        assert_eq!(r.w, 1000);
        assert_eq!(r.h, 563);
        assert!(r.h >= 500);
    }
}
