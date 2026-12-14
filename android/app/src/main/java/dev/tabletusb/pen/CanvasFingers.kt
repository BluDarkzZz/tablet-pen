package dev.tabletusb.pen

import android.content.SharedPreferences
import android.os.Build
import android.view.MotionEvent
import java.nio.ByteBuffer

internal enum class TouchMode(val label: String, val detail: String) {
    Direct("Touch", "Use fingers and pen together. Tap, drag, scroll or pinch to zoom."),
    Gestures("Gestures", "Use two fingers alongside the pen in Clip Studio Paint or Krita. Ignore single touches."),
    Off("Pen only", "Ignore fingers on the mirror. The tablet controls still work.");

    companion object {
        fun load(prefs: SharedPreferences): TouchMode =
            entries.firstOrNull { it.name == prefs.getString("touchMode", null) }
                ?: if (prefs.getBoolean("canvasGestures", true)) Gestures else Off
    }
}

// Type 9 is the original two-contact drawing gesture. Type 10 carries a stable
// bit per active finger, so adding/lifting a finger keeps the other contact alive.
internal fun fingerFrame(action: Int, view: Int, ax: Float = 0f, ay: Float = 0f, bx: Float = 0f, by: Float = 0f,
                         mask: Int? = null): ByteArray =
    ByteBuffer.allocate(RECORD_SIZE).put(if (mask == null) 9 else 10).put(action.toByte()).putShort(view.toShort())
        .putFloat(ax).putFloat(ay).putFloat(bx).putFloat(by).put((mask ?: 0).toByte()).array()

internal data class Finger(val id: Int, val x: Float, val y: Float)

internal class CanvasFingers(private val send: (ByteArray) -> Boolean) {
    private var first = -1
    private var second = -1
    private var view = 0
    private var direct = false
    private var lastA: Finger? = null
    private var lastB: Finger? = null
    private val active get() = first >= 0 || second >= 0

    fun finish(cancel: Boolean = true) {
        if (active) send(fingerFrame(if (cancel) 3 else 2, view, mask = if (direct) 0 else null))
        first = -1
        second = -1
        lastA = null
        lastB = null
    }

    fun handle(e: MotionEvent, width: Int, height: Int, viewId: Int, mode: TouchMode) {
        // Android may deliver the stylus in a separate stream or in the same
        // packet as both fingers. Only finger transitions change touch slots.
        val action = e.actionMasked
        if (action == MotionEvent.ACTION_CANCEL) {
            if ((0 until e.pointerCount).any { e.getToolType(it) == MotionEvent.TOOL_TYPE_FINGER }) finish()
            return
        }
        val fingerDown = action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_POINTER_DOWN
        val fingerUp = action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP
        if (fingerDown || fingerUp) {
            if (e.getToolType(e.actionIndex) != MotionEvent.TOOL_TYPE_FINGER) return
            if (Build.VERSION.SDK_INT >= 33 && (e.flags and MotionEvent.FLAG_CANCELED) != 0) return finish()
        } else if (action != MotionEvent.ACTION_MOVE || !active) return
        if (width < 2 || height < 2 || viewId == 0) return finish()
        val lifted = if (fingerUp) e.actionIndex else -1
        val points = ArrayList<Finger>(2)
        for (i in 0 until e.pointerCount) {
            if (e.getToolType(i) != MotionEvent.TOOL_TYPE_FINGER) continue
            if (i == lifted) continue
            if (points.size == 2) return finish()
            val x = e.getX(i)
            val y = e.getY(i)
            if (!(x >= 0 && x < width && y >= 0 && y < height)) return finish()
            points.add(Finger(e.getPointerId(i), (x/(width-1)).coerceAtMost(1f), (y/(height-1)).coerceAtMost(1f)))
        }
        if (points.isEmpty() && !fingerUp) return
        update(points, fingerDown, viewId, mode)
    }

    internal fun update(points: List<Finger>, down: Boolean, viewId: Int, mode: TouchMode) {
        if (mode == TouchMode.Off || viewId == 0 || points.size > 2) return finish()
        val full = mode == TouchMode.Direct
        if (active && (viewId != view || full != direct)) return finish()
        if (points.isEmpty() || (!full && points.size < 2)) return finish(false)
        val start = !active
        if (start) {
            // Ignore moves and second fingers after cancellation until a fresh start.
            if (!down || points.size != (if (full) 1 else 2)) return
            direct = full
            view = viewId
            first = points.first().id
            second = points.getOrNull(1)?.id ?: -1
        } else if (down) {
            val added = points.singleOrNull { it.id != first && it.id != second } ?: return finish()
            if (points.size != 2) return finish()
            if (first < 0) first = added.id else if (second < 0) second = added.id else return finish()
        }
        val a = points.find { it.id == first }
        val b = points.find { it.id == second }
        val mask = (if (a == null) 0 else 1) or (if (b == null) 0 else 2)
        if (mask.countOneBits() != points.size) return finish()
        // A pen move can repeat both unchanged fingers at the stylus sample rate.
        if (!start && a == lastA && b == lastB) return
        lastA = a
        lastB = b
        if (a == null) first = -1
        if (b == null) second = -1
        if (!send(fingerFrame(if (start) 0 else 1, view, a?.x ?: 0f, a?.y ?: 0f, b?.x ?: 0f, b?.y ?: 0f,
                if (full) mask else null))) finish()
    }
}
