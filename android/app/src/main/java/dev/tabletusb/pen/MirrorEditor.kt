package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.graphics.*
import android.graphics.drawable.BitmapDrawable
import android.graphics.drawable.GradientDrawable
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.InputType
import android.text.TextUtils
import android.text.TextWatcher
import android.view.Gravity
import android.view.PixelCopy
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup
import android.widget.*

private fun Context.menuChevron(): BitmapDrawable {
    val side = dp(16)
    val bitmap = Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888)
    val canvas = Canvas(bitmap)
    canvas.scale(side / 16f, side / 16f)
    val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = secondaryInk
        style = Paint.Style.STROKE
        strokeWidth = 1.8f
        strokeJoin = Paint.Join.ROUND
        strokeCap = Paint.Cap.ROUND
    }
    canvas.drawPath(Path().apply {
        moveTo(4f, 6f); lineTo(8f, 2f); lineTo(12f, 6f)
        moveTo(4f, 10f); lineTo(8f, 14f); lineTo(12f, 10f)
    }, paint)
    return BitmapDrawable(resources, bitmap)
}

internal fun showMirrorEditor(activity: Activity, initial: MirrorChoice, monitor: MonitorInfo, display: TabletDisplay,
    caps: MirrorCapabilities, surface: SurfaceView, currentCrop: PixelBox?, probe: (List<MirrorOffer>, (Boolean,String)->Unit)->Unit, apply: (MirrorChoice)->Unit): AlertDialog {
    val sheet = EditorSheet(activity)
    fun <T> LinearLayout.spinner(title: String, items: List<T>, names: List<String>, selected: T): Spinner {
        section(activity.editorText(title))
        val menu = Spinner(activity, Spinner.MODE_DROPDOWN).apply {
            contentDescription = title
            background = activity.editorWell(16)
            setPadding(0, 0, 0, 0)
            setPopupBackgroundDrawable(GradientDrawable(GradientDrawable.Orientation.TL_BR,
                intArrayOf(0xfb2a3853.toInt(), 0xfb101a32.toInt())).apply {
                cornerRadius = activity.dp(16).toFloat()
                setStroke(activity.dp(1), 0x47c4e5ff)
            })
            val chevron = activity.menuChevron()
            adapter = object : ArrayAdapter<String>(activity, android.R.layout.simple_spinner_dropdown_item, names) {
                private fun row(position: Int, recycled: View?, popup: Boolean): TextView {
                    val label = recycled as? TextView ?: activity.editorText("", 15f).apply {
                        minimumHeight = activity.dp(48)
                        setPadding(activity.dp(14), activity.dp(8), activity.dp(12), activity.dp(8))
                        setSingleLine()
                        ellipsize = TextUtils.TruncateAt.END
                        compoundDrawablePadding = activity.dp(6)
                    }
                    label.text = getItem(position)
                    label.setTextColor(if (popup && position == selectedItemPosition) accent else ink)
                    label.setCompoundDrawablesRelativeWithIntrinsicBounds(null, null, if (popup) null else chevron, null)
                    return label
                }
                override fun getView(position: Int, convertView: View?, parent: ViewGroup) =
                    row(position, convertView, false)
                override fun getDropDownView(position: Int, convertView: View?, parent: ViewGroup) =
                    row(position, convertView, true)
            }
            setSelection(items.indexOf(selected).coerceAtLeast(0))
        }
        section(menu, 6)
        return menu
    }
    val preview = MonitorPreview(activity, monitor.size, currentCrop)
    sheet.preview.section(preview, height = if (sheet.wide) 178 else 120)
    if (currentCrop != null && surface.holder.surface.isValid) {
        val height = (320.0 * currentCrop.h / currentCrop.w).toInt().coerceIn(1, 640)
        val thumb = Bitmap.createBitmap(320, height, Bitmap.Config.ARGB_8888)
        runCatching {
            PixelCopy.request(surface, thumb, { result ->
                if (result == PixelCopy.SUCCESS) {
                    preview.thumb = thumb
                    preview.invalidate()
                }
            }, Handler(Looper.getMainLooper()))
        }
    }
    val area = activity.editorColumn()
    sheet.preview.section(area, 12)
    val modes = Framing.entries.toList()
    val mode = area.spinner("Picture area",modes,listOf("Fit · whole monitor","Fill · centered crop","Region · monitor pixels"),initial.mode)
    fun LinearLayout.column(index: Int): LinearLayout = activity.editorColumn().also {
        addView(it, LinearLayout.LayoutParams(0, -2, 1f).apply { if (index > 0) marginStart = activity.dp(8) })
    }
    val format = LinearLayout(activity)
    sheet.controls.section(format)
    val presets = Resolution.entries.toList()
    val preset = format.column(0).spinner("Mirror resolution",presets,presets.map { it.label },initial.resolution)
    val maxHz = if (monitor.codecs) display.maxHzMilli else display.hzMilli
    val rates = listOf(30,60,90,120).filter { it <= monitor.hz+1 && it*1000 <= maxHz+1000 }
    val rate = format.column(1).spinner("Frame rate",rates,rates.map { "$it FPS" },initial.fps)
    fun LinearLayout.fields(names: List<String>, values: List<Int>): Pair<LinearLayout,List<EditText>> {
        val row = LinearLayout(activity)
        val boxes = names.zip(values).mapIndexed { index, (name,value) ->
            val column = row.column(index)
            column.section(activity.editorText(name, 13f))
            EditText(activity).apply {
                contentDescription = name
                inputType = InputType.TYPE_CLASS_NUMBER
                setSingleLine()
                textSize = 15f
                gravity = Gravity.CENTER
                setTextColor(ink)
                background = activity.editorWell(14)
                setPadding(activity.dp(4), 0, activity.dp(4), 0)
                setText(value.toString())
                column.section(this, 4, 48)
            }
        }
        section(row, 12)
        return row to boxes
    }
    val (customRow, custom) = sheet.controls.fields(listOf("Max width","Max height"),listOf(initial.custom.w,initial.custom.h))
    val region = initial.region.takeIf { it.w > 0 && it.h > 0 } ?: PixelBox(0,0,monitor.size.w,monitor.size.h)
    val (regionRow, boxes) = sheet.preview.fields(listOf("Left","Top","Width","Height"),listOf(region.x,region.y,region.w,region.h))
    val encoding = activity.editorColumn()
    sheet.controls.section(encoding, 12)
    val codecs = CodecPreference.entries.toList()
    val codec = encoding.spinner("Video codec",codecs,codecs.map { it.label },initial.codec)
    codec.isEnabled = monitor.codecs
    val qualityLabel = activity.editorText(initial.quality.label, 15f, accent)
    encoding.section(LinearLayout(activity).apply {
        addView(activity.editorText("Video quality"), LinearLayout.LayoutParams(0, -2, 1f))
        addView(qualityLabel)
    }, 14)
    val quality = activity.editorSlider().apply {
        contentDescription = "Video quality"; max = VideoQuality.entries.lastIndex; progress = initial.quality.ordinal
        isEnabled = monitor.codecs
    }
    encoding.section(quality, height = 48)
    if (!monitor.codecs) encoding.alpha = .55f
    val status = activity.editorText("", 13f).apply {
        accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        gravity = Gravity.CENTER
    }
    sheet.controls.section(status, 4)
    val dialog = sheet.dialog("Mirror settings").setPositiveButton("Apply", null).create()
    val handler = Handler(Looper.getMainLooper())
    var verified: MirrorChoice? = null
    var revision = 0
    fun changed() {
        val generation = ++revision
        verified = null
        dialog.getButton(AlertDialog.BUTTON_POSITIVE)?.isEnabled = false
        val resolution = presets[preset.selectedItemPosition]; val framing = modes[mode.selectedItemPosition]
        customRow.visibility = if (resolution == Resolution.Custom) View.VISIBLE else View.GONE
        regionRow.visibility = if (framing == Framing.Region) View.VISIBLE else View.GONE
        handler.removeCallbacksAndMessages(null)
        handler.postDelayed({
            if (!dialog.isShowing) return@postDelayed
            try {
                fun value(field: EditText) = field.text.toString().toIntOrNull() ?: throw IllegalArgumentException("Enter a whole number.")
                val draft = MirrorChoice(resolution,framing,rates.getOrNull(rate.selectedItemPosition) ?: error("No compatible frame rate."),
                    if (resolution == Resolution.Custom) PixelSize(value(custom[0]), value(custom[1])) else initial.custom,
                    if (framing == Framing.Region) PixelBox(value(boxes[0]),value(boxes[1]),value(boxes[2]),value(boxes[3])) else initial.region,
                    codecs[codec.selectedItemPosition],VideoQuality.entries[quality.progress])
                preview.crop=draft.crop(monitor.size,display.view);preview.invalidate()
                val offers = caps.offers(draft,monitor,display)
                status.setTextColor(secondaryInk)
                status.text = "Checking PC encoder…"
                probe(offers) { ok, message ->
                    if (dialog.isShowing && generation == revision) {
                        status.setTextColor(if (ok) 0xff7af3cf.toInt() else 0xffffbfab.toInt())
                        status.text = message
                        verified = if (ok) draft else null
                        dialog.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled = ok
                    }
                }
            } catch (e: RuntimeException) {
                status.setTextColor(0xffffbfab.toInt())
                status.text = e.message
            }
        },250)
    }
    dialog.setOnShowListener {
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener { verified?.let { choice -> dialog.dismiss(); apply(choice) } }
        val listener = object: AdapterView.OnItemSelectedListener {
            override fun onItemSelected(p: AdapterView<*>?, v: View?, pos: Int, id: Long) = changed()
            override fun onNothingSelected(p: AdapterView<*>?) = Unit
        }
        listOf(mode,preset,rate,codec).forEach { it.onItemSelectedListener = listener }
        quality.setOnSeekBarChangeListener(object: SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(bar: SeekBar, progress: Int, user: Boolean) {
                qualityLabel.text = VideoQuality.entries[progress].label
                changed()
            }
            override fun onStartTrackingTouch(bar: SeekBar) = Unit
            override fun onStopTrackingTouch(bar: SeekBar) = Unit
        })
        (custom+boxes).forEach { it.addTextChangedListener(object: TextWatcher {
            override fun afterTextChanged(s: Editable?) = changed()
            override fun beforeTextChanged(s: CharSequence?,start:Int,count:Int,after:Int) = Unit
            override fun onTextChanged(s: CharSequence?,start:Int,before:Int,count:Int) = Unit
        }) }
        changed()
    }
    dialog.setOnDismissListener { handler.removeCallbacksAndMessages(null) }
    dialog.show()
    sheet.style(dialog)
    return dialog
}

private class MonitorPreview(context: Context, monitor: PixelSize, current: PixelBox?) : View(context) {
    var thumb: Bitmap? = null
    var crop = PixelBox(0, 0, monitor.w, monitor.h)
    private val desktop = RectF(0f, 0f, monitor.w.toFloat(), monitor.h.toFloat())
    private val source = current?.let { Rect(it.x, it.y, it.x + it.w, it.y + it.h) }
    private val target = RectF()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val backdrop = LinearGradient(0f, 0f, desktop.right, desktop.bottom,
        intArrayOf(0xff17386b.toInt(), 0xff15659a.toInt(), 0xff5449a0.toInt()), null, Shader.TileMode.CLAMP)

    init { background = context.editorWell() }

    override fun onDraw(c: Canvas) {
        val pad = context.dp(12)
        val scale = minOf((width - 2 * pad) / desktop.width(), (height - 2 * pad) / desktop.height())
        if (scale <= 0f) return
        val unit = resources.displayMetrics.density / scale
        c.save()
        c.translate((width - scale * desktop.width()) / 2, (height - scale * desktop.height()) / 2)
        c.scale(scale, scale)
        // Map only the live frame to its source area. Uncaptured pixels retain
        // the grid when switching from a smaller region back to the full desktop.
        paint.style = Paint.Style.FILL
        paint.shader = backdrop
        c.drawRect(desktop, paint)
        paint.shader = null
        paint.color = 0x32daecff
        paint.strokeWidth = unit
        for (i in 1..5) {
            val x = desktop.width() * i / 6
            val y = desktop.height() * i / 6
            c.drawLine(x, 0f, x, desktop.bottom, paint)
            c.drawLine(0f, y, desktop.right, y, paint)
        }
        paint.color = Color.WHITE
        if (source != null) thumb?.let { c.drawBitmap(it, null, source, paint) }
        target.set(crop.x.toFloat(), crop.y.toFloat(), (crop.x + crop.w).toFloat(), (crop.y + crop.h).toFloat())
        c.save()
        c.clipOutRect(target)
        paint.color = 0x99041029.toInt()
        c.drawRect(desktop, paint)
        c.restore()
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 2 * unit
        paint.color = accent
        c.drawRect(target, paint)
        paint.style = Paint.Style.FILL
        paint.color = Color.WHITE
        c.drawCircle(target.left, target.top, 3 * unit, paint)
        c.drawCircle(target.left, target.bottom, 3 * unit, paint)
        c.drawCircle(target.right, target.top, 3 * unit, paint)
        c.drawCircle(target.right, target.bottom, 3 * unit, paint)
        c.restore()
    }
}
