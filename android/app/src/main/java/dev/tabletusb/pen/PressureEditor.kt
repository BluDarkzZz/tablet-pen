package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import kotlin.math.min
import kotlin.math.roundToInt

internal fun showPressureEditor(activity: Activity, initial: PressureCurve, apply: (PressureCurve) -> Unit): AlertDialog {
    var draft = initial
    var point = 2
    val content = LinearLayout(activity).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(activity.dp(20), activity.dp(6), activity.dp(20), 0)
    }
    fun label(text: String) = TextView(activity).apply { this.text = text; textSize = 15f }
    val presets = LinearLayout(activity)
    val graph = CurveGraph(activity)
    val selected = label("")
    val slider = SeekBar(activity).apply { max = 100 }
    val output = label("Draw here with the pen to test pressure")
    val preview = PressurePreview(activity, { draft }) { raw, mapped ->
        output.text = "Pen ${(raw * 100).roundToInt()}%   →   Output ${(mapped * 100).roundToInt()}%"
    }
    val selectors = listOf(1, 2, 3).map { index ->
        activity.control("${index * 25}%").apply { contentDescription = "Edit ${index * 25}% pen input" }
    }
    fun render() {
        graph.curve = draft
        graph.selected = point
        graph.invalidate()
        selected.text = "At ${point * 25}% pen input, send ${draft.level(point)}% pressure"
        slider.progress = draft.level(point)
        slider.contentDescription = "Output at ${point * 25}% pen input"
        selectors.forEachIndexed { i, button -> button.isSelected = i + 1 == point }
    }
    fun change(next: PressureCurve) {
        draft = next
        preview.clear()
        output.text = "Draw here with the pen to test pressure"
        render()
    }
    graph.adjust = { index, percent ->
        point = index
        change(draft.move(index, percent))
    }
    fun addEqual(row: LinearLayout, button: View) =
        row.addView(button, LinearLayout.LayoutParams(0, activity.dp(48), 1f).apply { marginEnd = activity.dp(4) })
    listOf("Soft" to PressureCurve.soft, "Linear" to PressureCurve.linear, "Firm" to PressureCurve.firm)
        .forEach { (name, curve) ->
            addEqual(presets, activity.control(name).apply { setOnClickListener { change(curve) } })
        }
    val anchors = LinearLayout(activity)
    selectors.forEachIndexed { i, button ->
        button.setOnClickListener { point = i + 1; render() }
        addEqual(anchors, button)
    }
    slider.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
        override fun onProgressChanged(bar: SeekBar, progress: Int, fromUser: Boolean) {
            if (fromUser) change(draft.move(point, progress))
        }
        override fun onStartTrackingTouch(bar: SeekBar) = Unit
        override fun onStopTrackingTouch(bar: SeekBar) = Unit
    })
    content.addView(presets)
    content.addView(graph, -1, activity.dp(146))
    content.addView(anchors)
    content.addView(selected)
    content.addView(slider, -1, activity.dp(44))
    content.addView(output)
    content.addView(preview, -1, activity.dp(74))
    render()
    val dialog = AlertDialog.Builder(activity).setTitle("Pressure curve")
        .setView(ScrollView(activity).apply { addView(content) })
        .setNegativeButton("Cancel", null)
        .setPositiveButton("Apply") { _, _ -> apply(draft) }.show()
    dialog.styleSheet()
    dialog.window?.setLayout(min(activity.resources.displayMetrics.widthPixels - activity.dp(12), activity.dp(520)),
        ViewGroup.LayoutParams.WRAP_CONTENT)
    return dialog
}

private class CurveGraph(context: Context) : View(context) {
    var curve = PressureCurve.linear
    var selected = 2
    var adjust: (Int, Int) -> Unit = { _, _ -> }
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG)
    private val density = resources.displayMetrics.density
    private val left get() = 24 * density
    private val right get() = width - 16 * density
    private val top get() = 23 * density
    private val bottom get() = height - 23 * density
    private fun x(i: Int) = left + (right - left) * i / 4
    private fun y(percent: Int) = bottom - (bottom - top) * percent / 100
    private var drag = 0

    override fun onDraw(c: Canvas) {
        ink.textSize = 12 * density
        ink.color = 0xff627188.toInt()
        c.drawText("Output ↑", left, 15 * density, ink)
        val axis = "Pen input →"
        c.drawText(axis, right - ink.measureText(axis), height - 4 * density, ink)
        ink.strokeWidth = density
        ink.color = 0x42627188
        for (i in 0..4) {
            c.drawLine(x(i), top, x(i), bottom, ink)
            c.drawLine(left, y(i * 25), right, y(i * 25), ink)
        }
        ink.color = accent
        ink.strokeWidth = 2.5f * density
        for (i in 1..4) c.drawLine(x(i - 1), y(curve.level(i - 1)), x(i), y(curve.level(i)), ink)
        for (i in 1..3) {
            ink.color = if (i == selected) Color.WHITE else accent
            c.drawCircle(x(i), y(curve.level(i)), density * if (i == selected) 6 else 4, ink)
        }
    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent.requestDisallowInterceptTouchEvent(true)
                drag = ((e.x - left) / (right - left) * 4).roundToInt().coerceIn(1, 3)
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                parent.requestDisallowInterceptTouchEvent(false)
                drag = 0
                return true
            }
        }
        if (drag != 0) adjust(drag, ((bottom - e.y) / (bottom - top) * 100).roundToInt())
        return true
    }
}

private class PressurePreview(context: Context, private val curve: () -> PressureCurve,
    private val report: (Float, Float) -> Unit) : View(context) {
    private var bitmap: Bitmap? = null
    private var paper: Canvas? = null
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = accent; strokeCap = Paint.Cap.ROUND }
    private var previousX = 0f
    private var previousY = 0f
    private var drawing = false

    fun clear() {
        drawing = false
        bitmap?.eraseColor(0xff20262e.toInt())
        invalidate()
    }
    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        if (w <= 0 || h <= 0) return
        bitmap = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        paper = Canvas(bitmap!!)
        clear()
    }
    override fun onDraw(c: Canvas) { bitmap?.let { c.drawBitmap(it, 0f, 0f, null) } }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        val i = (0 until e.pointerCount).firstOrNull {
            e.getToolType(it) == MotionEvent.TOOL_TYPE_STYLUS || e.getToolType(it) == MotionEvent.TOOL_TYPE_ERASER
        } ?: return true
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN, MotionEvent.ACTION_POINTER_DOWN -> if (i == e.actionIndex) {
                drawing = false
                parent.requestDisallowInterceptTouchEvent(true)
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP, MotionEvent.ACTION_CANCEL -> {
                if (i == e.actionIndex || e.actionMasked == MotionEvent.ACTION_CANCEL) {
                    drawing = false
                    parent.requestDisallowInterceptTouchEvent(false)
                }
                return true
            }
        }
        val range = e.pressureRange() ?: return true
        if (range.range <= 0) return true
        for (h in 0..e.historySize) {
            val current = h == e.historySize
            val raw = if (current) e.getPressure(i) else e.getHistoricalPressure(i, h)
            val p = ((raw - range.min) / range.range).coerceIn(0f, 1f)
            if (!p.isFinite()) continue
            val mapped = curve().map(p)
            val x = if (current) e.getX(i) else e.getHistoricalX(i, h)
            val y = if (current) e.getY(i) else e.getHistoricalY(i, h)
            ink.strokeWidth = (1f + 18 * mapped) * resources.displayMetrics.density
            if (drawing) paper?.drawLine(previousX, previousY, x, y, ink) else paper?.drawPoint(x, y, ink)
            drawing = true
            previousX = x
            previousY = y
            if (current) report(p, mapped)
        }
        invalidate()
        return true
    }
}
