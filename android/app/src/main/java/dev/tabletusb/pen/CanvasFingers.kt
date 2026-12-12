package dev.tabletusb.pen

import android.view.MotionEvent
import java.nio.ByteBuffer

internal fun fingerFrame(action: Int, view: Int, ax: Float = 0f, ay: Float = 0f, bx: Float = 0f, by: Float = 0f): ByteArray =
    ByteBuffer.allocate(RECORD_SIZE).put(9).put(action.toByte()).putShort(view.toShort())
        .putFloat(ax).putFloat(ay).putFloat(bx).putFloat(by).array()

internal class CanvasFingers(private val send: (ByteArray) -> Boolean) {
    private var first = -1
    private var second = -1
    private var view = 0
    fun finish(cancel: Boolean = true) {
        if (first >= 0) send(fingerFrame(if (cancel) 3 else 2,view))
        first = -1
        second = -1
    }

    fun handle(e: MotionEvent, width: Int, height: Int, viewId: Int) {
        val start = e.actionMasked == MotionEvent.ACTION_POINTER_DOWN && e.pointerCount == 2
        if (e.pointerCount != 2 || width < 2 || height < 2 || viewId == 0 ||
            (0..1).any { e.getToolType(it) != MotionEvent.TOOL_TYPE_FINGER }) { finish(); return }
        if (e.actionMasked == MotionEvent.ACTION_POINTER_UP) { finish(false); return }
        if (!start && (first < 0 || e.actionMasked != MotionEvent.ACTION_MOVE)) return
        val a = if (start) 0 else e.findPointerIndex(first)
        val b = if (start) 1 else e.findPointerIndex(second)
        if (a < 0 || b < 0) { finish(); return }
        val ax=e.getX(a)/(width-1); val ay=e.getY(a)/(height-1)
        val bx=e.getX(b)/(width-1); val by=e.getY(b)/(height-1)
        if (ax !in 0f..1f || ay !in 0f..1f || bx !in 0f..1f || by !in 0f..1f) { finish(); return }
        if (send(fingerFrame(if (start) 0 else 1, viewId, ax, ay, bx, by))) {
            first=e.getPointerId(a); second=e.getPointerId(b); view=viewId
        } else finish()
    }
}
