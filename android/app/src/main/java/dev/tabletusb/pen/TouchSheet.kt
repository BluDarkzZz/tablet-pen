package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.view.Gravity
import android.view.View
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

internal fun AlertDialog.Builder.sheetTitle(value: String): AlertDialog.Builder =
    setCustomTitle(TextView(context).apply {
        text = value
        textSize = 25f
        setTextColor(ink)
        typeface = Typeface.DEFAULT_BOLD
        letterSpacing = -.025f
        if (android.os.Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
        setPadding(context.dp(24),context.dp(22),context.dp(24),context.dp(12))
    })

internal fun AlertDialog.styleSheet() {
    val sheet = window ?: return
    sheet.setDimAmount(.42f)
    sheet.setBackgroundDrawable(Glass(context))
    if (android.os.Build.VERSION.SDK_INT >= 31) {
        val manager = sheet.windowManager
        val observer = java.util.function.Consumer<Boolean> { enabled ->
            sheet.setBackgroundBlurRadius(if (enabled) context.dp(28).coerceAtMost(80) else 0)
            sheet.setBackgroundDrawable(Glass(context,enabled))
        }
        manager.addCrossWindowBlurEnabledListener(observer)
        sheet.decorView.addOnAttachStateChangeListener(object: View.OnAttachStateChangeListener {
            override fun onViewAttachedToWindow(v: View) = Unit
            override fun onViewDetachedFromWindow(v: View) {
                manager.removeCrossWindowBlurEnabledListener(observer)
                v.removeOnAttachStateChangeListener(this)
            }
        })
    }
    findViewById<TextView>(android.R.id.message)?.apply {
        setTextColor(secondaryInk)
        textSize = 16f
        setLineSpacing(0f,1.12f)
    }
    for (which in listOf(AlertDialog.BUTTON_POSITIVE,AlertDialog.BUTTON_NEGATIVE,AlertDialog.BUTTON_NEUTRAL)) {
        getButton(which)?.takeIf { it.visibility == View.VISIBLE }?.apply {
            styleControl()
            textSize = 16f
            isSelected = which == AlertDialog.BUTTON_POSITIVE
            setPadding(context.dp(22),0,context.dp(22),0)
            (layoutParams as? android.view.ViewGroup.MarginLayoutParams)?.setMargins(
                context.dp(4),0,context.dp(4),0)
            (parent as? View)?.setPadding(context.dp(12),context.dp(12),context.dp(12),context.dp(16))
            requestLayout()
        }
    }
}

internal fun showTouchSheet(activity: Activity, mode: TouchMode, legacy: Boolean, select: (TouchMode) -> Unit): AlertDialog =
    with(activity) {
        val stack = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(22),dp(18),dp(22),dp(16))
        }
        val dialog = AlertDialog.Builder(this)
            .setView(ScrollView(this).apply { addView(stack) }).create()
        fun label(value:String, size:Float, tint:Int, bold:Boolean=false) = TextView(this).apply {
            text = value
            textSize = size
            setTextColor(tint)
            if (bold) typeface = Typeface.create("sans-serif-medium",0)
            setLineSpacing(0f,1.08f)
        }
        val title = LinearLayout(this).apply { gravity=Gravity.CENTER_VERTICAL }
        title.addView(label("Touch controls",25f,ink,true).apply {
            letterSpacing=-.025f
            typeface=Typeface.DEFAULT_BOLD
        },LinearLayout.LayoutParams(0,-2,1f))
        title.addView(control("").apply {
            contentDescription="Close"
            setCompoundDrawablesWithIntrinsicBounds(R.drawable.tool_close,0,0,0)
            setOnClickListener { dialog.dismiss() }
        },dp(48),dp(48))
        stack.addView(title)
        for (option in TouchMode.entries) {
            val chosen = option == mode
            val disabled = legacy && option == TouchMode.Direct
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                val tint = if (chosen) intArrayOf(0x613188e3,0x40257cc7) else intArrayOf(0x1ef5faff,0x0ef5faff)
                background = RippleDrawable(ColorStateList.valueOf(0x33ffffff),
                    GradientDrawable(GradientDrawable.Orientation.TL_BR,tint).apply {
                        cornerRadius = dp(22).toFloat()
                        setStroke(dp(1), if (chosen) accent else 0x22ffffff)
                    },null)
                setPadding(dp(16),dp(16),dp(12),dp(16))
                isSelected = chosen
                isEnabled = !disabled
                if (!disabled) setOnClickListener { select(option); dialog.dismiss() }
            }
            row.addView(ImageView(this).apply {
                setImageResource(when (option) {
                    TouchMode.Direct -> R.drawable.tool_touch
                    TouchMode.Gestures -> R.drawable.tool_gestures
                    TouchMode.Off -> R.drawable.tool_pen
                })
                setColorFilter(if (chosen) accent else secondaryInk)
            },LinearLayout.LayoutParams(dp(26),dp(26)).apply { marginEnd=dp(14) })
            val text = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                addView(label(option.label,17f,if(chosen) accent else ink,true))
                val detail = if(disabled) "Update the Windows companion to use direct touch." else option.detail
                addView(label(detail,15f,secondaryInk).apply {setPadding(0,dp(3),0,0)})
            }
            row.addView(text,LinearLayout.LayoutParams(0,-2,1f))
            if (chosen) row.addView(ImageView(this).apply {
                background = GradientDrawable().apply { shape=GradientDrawable.OVAL; setColor(accent) }
                setImageResource(R.drawable.tool_check)
                setColorFilter(0xff06152c.toInt())
                setPadding(dp(2),dp(2),dp(2),dp(2))
            },LinearLayout.LayoutParams(dp(24),dp(24)).apply { marginStart=dp(8) })
            stack.addView(row,LinearLayout.LayoutParams(-1,-2).apply { topMargin=dp(10) })
        }
        stack.addView(label("The pen works in every mode.",14f,secondaryInk).apply {
            gravity = Gravity.CENTER
            setPadding(0,dp(14),0,dp(4))
        })
        dialog.show()
        dialog.styleSheet()
        dialog.window?.setLayout(minOf(resources.displayMetrics.widthPixels-dp(28),dp(462)),-2)
        dialog
    }
