package dev.tabletusb.pen

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.os.Build
import android.view.MotionEvent
import android.view.View
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI

internal class PenPad(context: Context, private val transport: DrawingTransport, var curve: PressureCurve, private val stateChanged: (String) -> Unit, val shortcutFocus: (Boolean) -> Unit) : View(context) {
    private var link: PenLink? = null
    private val fingers = CanvasFingers { link?.touch(it) == true }
    var touchMode = TouchMode.load(context.getSharedPreferences("drawing", Context.MODE_PRIVATE))
        set(value) { if (value != field) fingers.finish(); field = value }
    var directAvailable = false
        private set
    var profile = 0
        private set
    private var generation = 0
    private var contactId = -1
    var viewId = 0
        private set
    fun useView(id: Int) {
        if (viewId == id) return
        cancelPen()
        viewId = id
    }
    private var outside = false
    private var suppressStroke = false
    private var statusText = "Connecting to PC"
    private var kritaFocused = false
    var showStats = false
        set(value) { field=value; invalidate() }
    var paused = false
        set(value) { if(field!=value) cancelPen(); field=value }
    val penStatus get() = statusText
    val canShortcut get() = kritaFocused && !paused
    private var mirrorText = "Connecting to mirror"
    private val scale = resources.displayMetrics.density
    private val label = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.LTGRAY
        textSize = 14 * scale
        setShadowLayer(3 * scale, 0f, 1f, Color.BLACK)
    }

    fun connect() {
        val current = ++generation
        statusText = "Connecting to PC"
        invalidate()
        link = PenLink(transport, { status ->
            post {
                if (generation == current && statusText != status) {
                    statusText = status
                    stateChanged(status)
                    if(showStats) invalidate()
                }
            }
        }, { supported -> post {
            if (generation == current) {
                if (!supported) fingers.finish()
                directAvailable = supported
                shortcutFocus(canShortcut)
            }
        } }, { focused -> post {
            if (generation == current) {
                if (profile != focused && touchMode == TouchMode.Gestures) fingers.finish()
                profile = focused
                kritaFocused = focused != 0
                shortcutFocus(kritaFocused && !paused)
                if(showStats) invalidate()
            }
        } }).also { it.start() }
    }

    fun disconnect() {
        fingers.finish()
        generation++
        link?.close()
        link = null
        directAvailable = false
        kritaFocused = false
        profile = 0
        statusText = "Waiting for USB"; stateChanged(statusText)
        shortcutFocus(false)
        contactId = -1
    }

    fun shortcut(key: Int, action: Int) = link?.shortcut(key, action) == true

    fun cancelPen() {
        fingers.finish()
        cancelStylus()
    }

    private fun cancelStylus() {
        link?.send(ByteArray(RECORD_SIZE).apply { this[0] = Kind.CANCEL.code.toByte() })
        contactId = -1
        suppressStroke = true
    }

    fun videoStatus(text: String) {
        if (mirrorText != text) { mirrorText = text; if(showStats) invalidate() }
    }

    override fun onDraw(canvas: Canvas) {
        if(!showStats)return
        canvas.drawText(mirrorText, 12 * scale, 22 * scale, label)
        val hint = if (statusText.endsWith("pen ready") && !kritaFocused) "$statusText · Focus Clip Studio Paint or Krita for shortcuts" else statusText
        if (hint.isNotEmpty()) canvas.drawText(hint, 12 * scale, 41 * scale, label)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean = handle(event)
    override fun onHoverEvent(event: MotionEvent): Boolean = handle(event)
    override fun onGenericMotionEvent(event: MotionEvent): Boolean =
        handle(event) || super.onGenericMotionEvent(event)

    private fun handle(e: MotionEvent): Boolean {
        val action = e.actionMasked
        val index = (0 until e.pointerCount).firstOrNull {
            e.getToolType(it) == MotionEvent.TOOL_TYPE_STYLUS || e.getToolType(it) == MotionEvent.TOOL_TYPE_ERASER
        }
        if (action == MotionEvent.ACTION_CANCEL) {
            // A canceled palm must not end a separate in-progress stroke.
            if (index == null || e.pointerCount > 1) fingers.finish()
            if (index != null) cancelStylus()
            return true
        }
        if (!hasWindowFocus()) return true
        if (action !in actions) return false
        if (index == null || e.pointerCount > 1) {
            val enabled = when (touchMode) {
                TouchMode.Direct -> directAvailable
                TouchMode.Gestures -> profile in 4..5
                TouchMode.Off -> false
            }
            if (enabled && !paused && viewId != 0) {
                if (action == MotionEvent.ACTION_DOWN) requestUnbufferedDispatch(e)
                fingers.handle(e,width,height,viewId,touchMode)
            }
        }
        if (index == null) return true
        val id = e.getPointerId(index)
        val inContact = id == contactId
        val kind = when (action) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN ->
                if (index == e.actionIndex) Kind.DOWN else return true
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP ->
                if (index != e.actionIndex) return true
                else if (Build.VERSION.SDK_INT >= 33 && (e.flags and MotionEvent.FLAG_CANCELED) != 0)
                    Kind.CANCEL else Kind.UP
            MotionEvent.ACTION_HOVER_ENTER, MotionEvent.ACTION_HOVER_MOVE -> Kind.HOVER
            MotionEvent.ACTION_HOVER_EXIT -> Kind.LEAVE
            MotionEvent.ACTION_BUTTON_PRESS, MotionEvent.ACTION_BUTTON_RELEASE -> if (inContact) Kind.MOVE else Kind.HOVER
            else -> Kind.MOVE
        }
        if (kind == Kind.DOWN || action == MotionEvent.ACTION_HOVER_ENTER) requestUnbufferedDispatch(e)
        contactId = when (kind) {
            Kind.DOWN -> id
            Kind.UP, Kind.CANCEL, Kind.HOVER, Kind.LEAVE -> -1
            else -> contactId
        }
        val connection = link ?: return true
        if (paused || !connection.ready || viewId == 0 || width < 2 || height < 2) return true
        val historyKind = if (inContact) Kind.MOVE else Kind.HOVER
        val b = ByteBuffer.allocate((1 + e.historySize) * RECORD_SIZE).order(ByteOrder.BIG_ENDIAN)
        val device = e.device
        fun range(axis: Int) = device?.getMotionRange(axis, e.source)
            ?: device?.getMotionRange(axis, android.view.InputDevice.SOURCE_STYLUS)
            ?: device?.getMotionRange(axis)
        val pRange = e.pressureRange()
        val hasPressure = pRange != null && pRange.range > 0
        val axes = (if (range(MotionEvent.AXIS_TILT) != null) 1 else 0) or
            (if (range(MotionEvent.AXIS_ORIENTATION) != null) 2 else 0)
        val hasTilt = axes == 3
        var flags = if (e.getToolType(index) == MotionEvent.TOOL_TYPE_ERASER) 1 else 0
        if ((e.buttonState and MotionEvent.BUTTON_STYLUS_PRIMARY) != 0) flags = flags or 2
        if ((e.buttonState and MotionEvent.BUTTON_STYLUS_SECONDARY) != 0) flags = flags or 4
        if (hasPressure) flags = flags or 8
        if (hasTilt) flags = flags or 16
        for (h in 0..e.historySize) {
            val current = h == e.historySize
            fun axis(a: Int) = if (current) e.getAxisValue(a, index) else e.getHistoricalAxisValue(a, index, h)
            val sampleKind = if (current) kind else historyKind
            val x = axis(MotionEvent.AXIS_X)
            val y = axis(MotionEvent.AXIS_Y)
            if (x < 0 || y < 0 || x >= width || y >= height) {
                if (!outside) {
                    val start = b.position()
                    b.put(Kind.CANCEL.code.toByte())
                    b.position(start + RECORD_SIZE)
                }
                outside = true
                suppressStroke = true
                continue
            }
            outside = false
            if (sampleKind == Kind.DOWN || sampleKind == Kind.HOVER) suppressStroke = false
            if (suppressStroke && (sampleKind == Kind.MOVE || sampleKind == Kind.UP)) continue
            val raw = axis(MotionEvent.AXIS_PRESSURE)
            val tilt = axis(MotionEvent.AXIS_TILT)
            val direction = axis(MotionEvent.AXIS_ORIENTATION)
            val pressure = if (hasPressure) curve.map((raw - pRange.min) / pRange.range) else 0f
            b.putPenSample(sampleKind, flags, if (current) e.eventTime else e.getHistoricalEventTime(h),
                x / (width - 1), y / (height - 1), pressure, raw, pRange?.min ?: 0f, pRange?.max ?: 0f,
                tilt, direction, e.buttonState, e.getToolType(index), !current, curve, axes, viewId)
        }
        if (b.position() > 0) connection.send(if (b.position() == b.capacity()) b.array() else b.array().copyOf(b.position()))
        return true
    }

    private companion object {
        val actions = setOf(MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN,
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP, MotionEvent.ACTION_MOVE,
            MotionEvent.ACTION_HOVER_ENTER, MotionEvent.ACTION_HOVER_MOVE, MotionEvent.ACTION_HOVER_EXIT,
            MotionEvent.ACTION_BUTTON_PRESS, MotionEvent.ACTION_BUTTON_RELEASE)
    }
}

internal fun ByteBuffer.putPenSample(kind: Kind, flags: Int, time: Long, x: Float, y: Float,
    pressure: Float, raw: Float, min: Float, max: Float, tilt: Float, direction: Float,
    buttons: Int, tool: Int, historical: Boolean, curve: PressureCurve, axes: Int, viewId: Int = 0) {
    fun finite(value: Float, low: Float, high: Float) = if (value.isFinite()) value.coerceIn(low, high) else 0f
    put(kind.code.toByte()).put(flags.toByte()).putShort(0).putLong(time)
    putFloat(finite(x, 0f, 1f)).putFloat(finite(y, 0f, 1f)).putFloat(pressure)
    putFloat(finite(tilt, 0f, (PI / 2).toFloat())).putFloat(finite(direction, -PI.toFloat(), PI.toFloat()))
    putFloat(raw).putFloat(min).putFloat(max).putInt(buttons)
    put(tool.toByte()).put(if (historical) 1 else 0)
    for (point in 1..3) put(curve.level(point).toByte())
    put(axes.toByte()).putShort(viewId.toShort()).putFloat(tilt).putFloat(direction)
}

internal fun MotionEvent.pressureRange() = device?.let {
    it.getMotionRange(MotionEvent.AXIS_PRESSURE, source)
        ?: it.getMotionRange(MotionEvent.AXIS_PRESSURE, android.view.InputDevice.SOURCE_STYLUS)
        ?: it.getMotionRange(MotionEvent.AXIS_PRESSURE)
}
