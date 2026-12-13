package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.View
import android.view.ViewGroup
import android.widget.*

internal fun showMirrorEditor(activity: Activity, initial: MirrorChoice, monitor: MonitorInfo, display: TabletDisplay,
    caps: MirrorCapabilities, surface: android.view.SurfaceView, currentCrop: PixelBox?, probe: (List<MirrorOffer>, (Boolean,String)->Unit)->Unit, apply: (MirrorChoice)->Unit): AlertDialog {
    val body = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL; setPadding(activity.dp(20),0,activity.dp(20),0) }
    fun label(text: String) = TextView(activity).apply { this.text = text }
    fun <T> spinner(title: String, items: List<T>, names: List<String>, selected: T): Spinner {
        body.addView(label(title))
        return Spinner(activity).apply {
            contentDescription = title
            adapter = ArrayAdapter(activity,android.R.layout.simple_spinner_dropdown_item,names)
            setSelection(items.indexOf(selected).coerceAtLeast(0)); body.addView(this)
        }
    }
    val preview=MonitorPreview(activity,monitor.size,currentCrop)
    body.addView(preview,-1,activity.dp(92))
    if(currentCrop!=null && surface.holder.surface.isValid) {
        val thumb=android.graphics.Bitmap.createBitmap(320,maxOf(1,(320.0*currentCrop.h/currentCrop.w).toInt().coerceAtMost(640)),android.graphics.Bitmap.Config.ARGB_8888)
        runCatching { android.view.PixelCopy.request(surface,thumb,{ result ->
            if(result==android.view.PixelCopy.SUCCESS){preview.thumb=thumb;preview.invalidate()}
        },Handler(Looper.getMainLooper())) }
    }
    val modes = Framing.entries.toList()
    val mode = spinner("Picture area",modes,listOf("Fit · whole monitor","Fill · centered crop","Region · monitor pixels"),initial.mode)
    val presets = Resolution.entries.toList()
    val preset = spinner("Mirror resolution",presets,presets.map { it.label },initial.resolution)
    val maxHz = if (monitor.codecs) display.maxHzMilli else display.hzMilli
    val rates = listOf(30,60,90,120).filter { it <= monitor.hz+1 && it*1000 <= maxHz+1000 }
    val rate = spinner("Frame rate",rates,rates.map { "$it FPS" },initial.fps)
    val codecs = CodecPreference.entries.toList()
    val codec = spinner("Video codec",codecs,codecs.map { it.label },initial.codec)
    codec.isEnabled = monitor.codecs
    body.addView(label("Video quality"))
    val qualityLabel = label(initial.quality.label)
    body.addView(qualityLabel)
    val quality = SeekBar(activity).apply {
        contentDescription = "Video quality"; max = VideoQuality.entries.lastIndex; progress = initial.quality.ordinal
        isEnabled = monitor.codecs; body.addView(this)
    }
    fun fields(names: List<String>, values: List<Int>): Pair<LinearLayout,List<EditText>> {
        val row = LinearLayout(activity)
        val boxes = names.zip(values).map { (name,value) ->
            val column = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL; addView(label(name)) }
            row.addView(column,LinearLayout.LayoutParams(0,-2,1f))
            EditText(activity).apply {
                contentDescription=name; inputType=InputType.TYPE_CLASS_NUMBER; setSingleLine(); setText(value.toString()); column.addView(this)
            }
        }
        body.addView(row)
        return row to boxes
    }
    val (customRow, custom) = fields(listOf("Max width","Max height"),listOf(initial.custom.w,initial.custom.h))
    val region = initial.region.takeIf { it.w > 0 && it.h > 0 } ?: PixelBox(0,0,monitor.size.w,monitor.size.h)
    val (regionRow, boxes) = fields(listOf("Left","Top","Width","Height"),listOf(region.x,region.y,region.w,region.h))
    val status = label(""); body.addView(status)
    val dialog = AlertDialog.Builder(activity).setTitle("Mirror settings").setView(ScrollView(activity).apply { addView(body) })
        .setNegativeButton("Cancel",null).setPositiveButton("Apply",null).create()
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
                status.text = "Checking PC encoder…"
                probe(offers) { ok, message ->
                    if (dialog.isShowing && generation == revision) {
                        status.text = message
                        verified = if (ok) draft else null
                        dialog.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled = ok
                    }
                }
            } catch (e: RuntimeException) { status.text = e.message }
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
    dialog.styleSheet()
    dialog.window?.setLayout(minOf(activity.resources.displayMetrics.widthPixels-activity.dp(16),activity.dp(490)),ViewGroup.LayoutParams.WRAP_CONTENT)
    return dialog
}

private class MonitorPreview(context:android.content.Context,val monitor:PixelSize,val current:PixelBox?):View(context) {
    var thumb:android.graphics.Bitmap?=null
    var crop=PixelBox(0,0,monitor.w,monitor.h)
    private val paint=android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG or android.graphics.Paint.FILTER_BITMAP_FLAG)
    override fun onDraw(c:android.graphics.Canvas) {
        val s=minOf((width-8f)/monitor.w,(height-8f)/monitor.h)
        c.save();c.translate((width-s*monitor.w)/2,(height-s*monitor.h)/2);c.scale(s,s)
        paint.style=android.graphics.Paint.Style.FILL;paint.color=0xff233340.toInt();c.drawRect(0f,0f,monitor.w.toFloat(),monitor.h.toFloat(),paint)
        if(current!=null) thumb?.let { c.drawBitmap(it,null,android.graphics.Rect(current.x,current.y,current.x+current.w,current.y+current.h),null) }
        paint.style=android.graphics.Paint.Style.STROKE;paint.strokeWidth=2f/s;paint.color=accent
        c.drawRect(crop.x.toFloat(),crop.y.toFloat(),(crop.x+crop.w).toFloat(),(crop.y+crop.h).toFloat(),paint);c.restore()
    }
}
