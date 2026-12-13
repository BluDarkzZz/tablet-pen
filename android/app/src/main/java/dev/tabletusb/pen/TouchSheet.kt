package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

internal fun AlertDialog.styleSheet() {
    val sheet = window ?: return
    sheet.setDimAmount(.20f)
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
    for (which in listOf(AlertDialog.BUTTON_POSITIVE,AlertDialog.BUTTON_NEGATIVE)) {
        getButton(which)?.apply { isAllCaps = false; textSize = 16f }
    }
}

internal fun showTouchSheet(activity: Activity, mode: TouchMode, legacy: Boolean, select: (TouchMode) -> Unit): AlertDialog =
    with(activity) {
        val stack = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20),dp(18),dp(20),dp(14))
        }
        val dialog = AlertDialog.Builder(this)
            .setView(ScrollView(this).apply { addView(stack) }).create()
        fun label(value:String, size:Float, tint:Int, bold:Boolean=false) = TextView(this).apply {
            text = value
            textSize = size
            setTextColor(tint)
            if (bold) typeface = Typeface.create("sans-serif-medium",0)
        }
        val title = LinearLayout(this).apply { gravity=Gravity.CENTER_VERTICAL }
        title.addView(label("Touch controls",22f,ink,true),LinearLayout.LayoutParams(0,-2,1f))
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
                background = GradientDrawable().apply {
                    cornerRadius = dp(18).toFloat()
                    setColor(if(chosen) 0xdae2efff.toInt() else 0xb0ffffff.toInt())
                    if(chosen) setStroke(dp(1),accent)
                }
                setPadding(dp(15),dp(13),dp(12),dp(13))
                isSelected = chosen
                if (!disabled) setOnClickListener { select(option); dialog.dismiss() }
            }
            val text = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                addView(label(option.label,17f,if(chosen) accent else ink,true))
                val detail = if(disabled) "Update the Windows companion to use direct touch." else option.detail
                addView(label(detail,14f,0xff505e70.toInt()).apply {setPadding(0,dp(3),0,0)})
            }
            row.addView(text,LinearLayout.LayoutParams(0,-2,1f))
            row.addView(label(if (chosen) "✓" else "",22f,accent,true).apply {
                gravity=Gravity.CENTER
                importantForAccessibility=View.IMPORTANT_FOR_ACCESSIBILITY_NO
            },dp(32),-2)
            stack.addView(row,LinearLayout.LayoutParams(-1,-2).apply { topMargin=dp(10) })
        }
        stack.addView(label("The pen works in every mode.",14f,0xff566278.toInt()).apply {
            gravity = Gravity.CENTER
            setPadding(0,dp(14),0,dp(4))
        })
        dialog.show()
        dialog.styleSheet()
        dialog.window?.setLayout(minOf(resources.displayMetrics.widthPixels-dp(28),dp(424)),-2)
        dialog
    }
