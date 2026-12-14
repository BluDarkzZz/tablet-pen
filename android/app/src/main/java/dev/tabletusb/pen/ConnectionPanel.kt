package dev.tabletusb.pen

import android.content.Context
import android.graphics.Typeface
import android.os.Build
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

/** A scrollable fallback keeps the action reachable in split screen and at large type sizes. */
internal class ConnectionPanel(context: Context, backdrop: StudioBackdrop) : ScrollView(context) {
    private var viewportWidth = 0
    private var viewportHeight = 0
    private val artwork = TabletMark(context)
    private val stack = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        gravity = Gravity.CENTER_HORIZONTAL
    }
    val title = TextView(context).apply {
        gravity = Gravity.CENTER
        setTextColor(ink)
        typeface = Typeface.DEFAULT_BOLD
        letterSpacing = -.03f
        if (Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true
    }
    val hint = TextView(context).apply {
        gravity = Gravity.CENTER
        setLineSpacing(0f,1.12f)
        setTextColor(secondaryInk)
    }
    val action = context.control(context.getString(R.string.setup)).apply {
        isSelected = true
        textSize = 17f
        minimumHeight = context.dp(54)
        setPadding(context.dp(14),context.dp(8),context.dp(14),context.dp(8))
    }

    init {
        glassSurface(backdrop,42)
        isVerticalScrollBarEnabled = false
        clipToOutline = true
        addView(stack)
        stack.addView(artwork,LinearLayout.LayoutParams(context.dp(214),context.dp(144)).apply {
            bottomMargin = context.dp(12)
        })
        stack.addView(title,-1,-2)
        stack.addView(hint,LinearLayout.LayoutParams(-1,-2).apply { topMargin=context.dp(8) })
        stack.addView(action,LinearLayout.LayoutParams(-1,-2).apply { topMargin=context.dp(24) })
        layoutParams = FrameLayout.LayoutParams(-2,-2,Gravity.CENTER)
        resize(resources.displayMetrics.widthPixels,resources.displayMetrics.heightPixels)
        alpha = 0f
        translationY = context.dp(14).toFloat()
        animate().translationY(0f).alpha(1f).setDuration(320)
            .setInterpolator(android.view.animation.DecelerateInterpolator()).start()
    }

    fun resize(w: Int, h: Int) = with(context) {
        if (w == viewportWidth && h == viewportHeight) return@with
        viewportWidth = w
        viewportHeight = h
        val narrow = w < dp(568)
        val margin = if (narrow) dp(16) else dp(106)
        val available = (w - 2*margin).coerceAtLeast(dp(100))
        val frame = layoutParams as FrameLayout.LayoutParams
        frame.width = minOf(available,dp(464))
        frame.topMargin = if (h >= dp(600)) dp(94) else dp(12)
        frame.bottomMargin = if (narrow) dp(102) else frame.topMargin
        layoutParams = frame
        val compact = h - frame.topMargin - frame.bottomMargin < dp(420) || frame.width < dp(410)
        val side = dp(if (compact) 22 else 30)
        stack.setPadding(side,dp(24),side,side)
        artwork.visibility = if (h - frame.topMargin - frame.bottomMargin < dp(365)) View.GONE else View.VISIBLE
        title.textSize = if (compact) 26f else 32f
        hint.textSize = if (compact) 16f else 17f
    }
}
