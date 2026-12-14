package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.graphics.drawable.StateListDrawable
import android.text.SpannableString
import android.text.style.ForegroundColorSpan
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.SeekBar
import kotlin.math.roundToInt

private fun Context.segmented(buttons: List<Button>) = LinearLayout(this).apply {
    val inset = dp(3)
    setPadding(inset, inset, inset, inset)
    background = editorWell(28)
    for (button in buttons) {
        val lens = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(0xb843aaff.toInt(), 0x9c2569ea.toInt(), 0xb14378ef.toInt())).apply {
            cornerRadius = dp(24).toFloat()
            setStroke(dp(1), 0x80cef3ff.toInt())
        }
        val fill = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_selected), lens)
            addState(intArrayOf(android.R.attr.state_focused), editorWell(24))
        }
        button.background = RippleDrawable(ColorStateList.valueOf(0x50ffffff), fill, null)
        button.setTextColor(ink)
        button.setPadding(dp(4), 0, dp(4), 0)
        addView(button, LinearLayout.LayoutParams(0, -2, 1f))
    }
}

internal fun showPressureEditor(activity: Activity, initial: PressureCurve, apply: (PressureCurve) -> Unit): AlertDialog {
    var draft = initial
    var point = 2
    val sheet = EditorSheet(activity)
    val graph = CurveGraph(activity)
    val selected = activity.editorText("", 15f, ink)
    val slider = activity.editorSlider().apply { max = 100 }
    val hint = "Draw here with the pen to test pressure"
    val output = activity.editorText(hint, 13f).apply { gravity = Gravity.CENTER }
    val preview = PressurePreview(activity, { draft }) { raw, mapped ->
        output.text = "Pen ${(raw * 100).roundToInt()}%   →   Output ${(mapped * 100).roundToInt()}%"
    }
    val profiles = listOf("Soft" to PressureCurve.soft, "Linear" to PressureCurve.linear, "Firm" to PressureCurve.firm)
    val presets = profiles.map { (name, _) -> activity.control(name) }
    val selectors = listOf(1, 2, 3).map { index ->
        activity.control("${index * 25}%").apply { contentDescription = "Edit ${index * 25}% pen input" }
    }
    fun render() {
        graph.curve = draft
        graph.selected = point
        graph.invalidate()
        val prefix = "At ${point * 25}% pen input, send "
        val percent = "${draft.level(point)}%"
        selected.text = SpannableString("$prefix$percent pressure").apply {
            setSpan(ForegroundColorSpan(accent), prefix.length, prefix.length + percent.length, 0)
        }
        slider.progress = draft.level(point)
        slider.contentDescription = "Output at ${point * 25}% pen input"
        presets.forEachIndexed { i, button ->
            button.isSelected = (1..3).all { profiles[i].second.level(it) == draft.level(it) }
        }
        selectors.forEachIndexed { i, button -> button.isSelected = i + 1 == point }
    }
    fun change(next: PressureCurve) {
        draft = next
        preview.clear()
        output.text = hint
        render()
    }
    graph.adjust = { index, percent ->
        point = index
        change(draft.move(index, percent))
    }
    presets.forEachIndexed { i, button -> button.setOnClickListener { change(profiles[i].second) } }
    selectors.forEachIndexed { i, button ->
        button.setOnClickListener { point = i + 1; render() }
    }
    slider.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
        override fun onProgressChanged(bar: SeekBar, progress: Int, fromUser: Boolean) {
            if (fromUser) change(draft.move(point, progress))
        }
        override fun onStartTrackingTouch(bar: SeekBar) = Unit
        override fun onStopTrackingTouch(bar: SeekBar) = Unit
    })
    sheet.preview.section(activity.segmented(presets))
    sheet.preview.section(graph, 14, if (sheet.wide) 216 else 172)
    sheet.controls.section(activity.editorText("Pen input"))
    sheet.controls.section(activity.segmented(selectors), 6)
    sheet.controls.section(selected, 14)
    sheet.controls.section(slider, height = 48)
    sheet.controls.section(preview, 6, 88)
    sheet.controls.section(output, 6)
    render()
    val dialog = sheet.dialog("Pressure curve")
        .setPositiveButton("Apply") { _, _ -> apply(draft) }.show()
    sheet.style(dialog)
    return dialog
}

private class CurveGraph(context: Context) : View(context) {
    var curve = PressureCurve.linear
    var selected = 2
    var adjust: (Int, Int) -> Unit = { _, _ -> }
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG)
    private val density = resources.displayMetrics.density
    private val left get() = 20 * density
    private val right get() = width - 20 * density
    private val top get() = 34 * density
    private val bottom get() = height - 34 * density
    private fun x(i: Int) = left + (right - left) * i / 4
    private fun y(percent: Int) = bottom - (bottom - top) * percent / 100
    private var drag = 0
    private val path = Path()
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 3f * density
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val guide = DashPathEffect(floatArrayOf(4 * density, 5 * density), 0f)

    init { background = context.editorWell() }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        fill.shader = LinearGradient(0f, top, 0f, bottom, 0x8871dfff.toInt(), 0x126e88ff, Shader.TileMode.CLAMP)
        stroke.shader = LinearGradient(left, bottom, right, top, 0xff9f92ff.toInt(), 0xff54f4ff.toInt(), Shader.TileMode.CLAMP)
    }

    override fun onDraw(c: Canvas) {
        ink.textSize = 12 * density
        ink.color = secondaryInk
        c.drawText("Output ↑", left, 21 * density, ink)
        val axis = "Pen input →"
        c.drawText(axis, right - ink.measureText(axis), height - 12 * density, ink)
        ink.strokeWidth = density
        ink.color = 0x2ec7dcff
        for (i in 0..4) {
            c.drawLine(x(i), top, x(i), bottom, ink)
            c.drawLine(left, y(i * 25), right, y(i * 25), ink)
        }
        ink.pathEffect = guide
        ink.color = 0x76e5edff
        c.drawLine(left, bottom, right, top, ink)
        ink.pathEffect = null
        path.rewind()
        path.moveTo(left, bottom)
        for (i in 1..4) path.lineTo(x(i), y(curve.level(i)))
        c.drawPath(path, stroke)
        path.lineTo(right, bottom)
        path.close()
        c.drawPath(path, fill)
        for (i in 1..3) {
            val x = x(i)
            val y = y(curve.level(i))
            if (i == selected) {
                ink.color = 0x4469c9ff
                c.drawCircle(x, y, 14 * density, ink)
            }
            ink.color = Color.WHITE
            c.drawCircle(x, y, density * if (i == selected) 8 else 5, ink)
            ink.color = if (i == selected) 0xff238ff6.toInt() else 0xff395481.toInt()
            c.drawCircle(x, y, density * if (i == selected) 4 else 3, ink)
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
    private val dots = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0x4ec7dcff }

    init {
        background = context.editorWell()
        clipToOutline = true
    }

    fun clear() {
        drawing = false
        bitmap?.eraseColor(Color.TRANSPARENT)
        val gap = context.dp(16)
        for (y in gap until height step gap) for (x in gap until width step gap) {
            paper?.drawCircle(x.toFloat(), y.toFloat(), resources.displayMetrics.density, dots)
        }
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
