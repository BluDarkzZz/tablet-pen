package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.graphics.Typeface
import android.graphics.drawable.ClipDrawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.LayerDrawable
import android.os.Build
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView

// Keep both the preview and its controls visible in landscape. On narrow
// displays they share one scroll area, leaving the dialog actions in reach.
internal class EditorSheet(private val activity: Activity) {
    private val metrics = activity.resources.displayMetrics
    val wide = metrics.widthPixels / metrics.density >= 672
    val preview = activity.editorColumn()
    val controls = activity.editorColumn()
    private val content = ScrollView(activity).apply {
        addView(LinearLayout(context).apply {
            val inset = context.dp(22)
            setPadding(inset, context.dp(10), inset, context.dp(10))
            if (wide) {
                addView(preview, LinearLayout.LayoutParams(0, -2, 1f))
                addView(controls, LinearLayout.LayoutParams(0, -2, 1f).apply { marginStart = inset })
            } else {
                orientation = LinearLayout.VERTICAL
                addView(preview, -1, -2)
                section(controls, 14)
            }
        })
    }

    fun dialog(title: String): AlertDialog.Builder {
        val heading = activity.editorText(title, 25f, ink).apply {
            typeface = Typeface.DEFAULT_BOLD
            letterSpacing = -.025f
            setPadding(context.dp(22), context.dp(18), context.dp(22), context.dp(6))
            if (Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
        }
        return AlertDialog.Builder(activity).setCustomTitle(heading).setView(content)
            .setNegativeButton("Cancel", null)
    }

    fun style(dialog: AlertDialog) {
        dialog.styleSheet()
        val maxWidth = activity.dp(if (wide) 752 else 520)
        dialog.window?.setLayout(minOf(metrics.widthPixels - activity.dp(24), maxWidth), -2)
    }
}

internal fun Context.editorColumn() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

internal fun LinearLayout.section(view: View, gap: Int = 0, height: Int = -2) {
    addView(view, LinearLayout.LayoutParams(-1, if (height < 0) height else context.dp(height)).apply {
        topMargin = context.dp(gap)
    })
}

internal fun Context.editorText(value: String, size: Float = 14f, tint: Int = secondaryInk) =
    TextView(this).apply {
        text = value
        textSize = size
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        setTextColor(tint)
        gravity = Gravity.CENTER_VERTICAL
    }

internal fun Context.editorWell(radius: Int = 18) =
    GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(0x66050f25, 0x38314774)).apply {
        cornerRadius = dp(radius).toFloat()
        setStroke(dp(1), 0x28e4f4ff)
    }

internal fun Context.editorSlider() = SeekBar(this).apply {
    fun track(start: Int, end: Int) =
        GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT, intArrayOf(start, end)).apply {
            cornerRadius = dp(4).toFloat()
        }
    val rail = track(0x4ab7cdee, 0x38d1e4ff)
    val active = ClipDrawable(track(0xff378aff.toInt(), accent), Gravity.LEFT, ClipDrawable.HORIZONTAL)
    progressDrawable = LayerDrawable(arrayOf(rail, active)).apply {
        setId(0, android.R.id.background)
        setId(1, android.R.id.progress)
        for (i in 0..1) {
            setLayerGravity(i, Gravity.FILL_HORIZONTAL or Gravity.CENTER_VERTICAL)
            setLayerHeight(i, dp(7))
        }
    }
    thumbTintList = null
    thumb = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
        intArrayOf(0xffffffff.toInt(), 0xffe3ecff.toInt())).apply {
        setSize(dp(28), dp(20))
        cornerRadius = dp(12).toFloat()
        setStroke(dp(1), 0xc9ffffff.toInt())
    }
    splitTrack = false
    setPadding(dp(15), 0, dp(15), 0)
}
