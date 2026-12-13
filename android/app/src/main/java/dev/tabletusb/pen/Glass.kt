package dev.tabletusb.pen

import android.content.Context
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.view.View
import android.view.ViewOutlineProvider

// Size the shaders only to the control. No capture or blur pass over live video.
internal class Glass(context: Context, blurred: Boolean = false) : GradientDrawable(
    Orientation.TL_BR,
    if (blurred) intArrayOf(0xdfffffff.toInt(),0xaff5faff.toInt(),0xc7e4f0ff.toInt())
    else intArrayOf(0xf3ffffff.toInt(),0xccf0f6ff.toInt(),0xe1e0ecfa.toInt(),0xeeffffff.toInt())
) {
    private val unit = context.resources.displayMetrics.density
    private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val inside = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val innerBox = RectF()
    private val outerBox = RectF()

    init { cornerRadius = 30f*unit }

    override fun onBoundsChange(bounds: Rect) {
        super.onBoundsChange(bounds)
        if (bounds.isEmpty) return
        outerBox.set(bounds)
        outerBox.inset(.85f*unit,.85f*unit)
        innerBox.set(bounds)
        innerBox.inset(2.6f*unit,2.6f*unit)
        val tile = Shader.TileMode.CLAMP
        edge.strokeWidth = 1.7f*unit
        edge.shader = LinearGradient(0f,0f,bounds.width().toFloat(),bounds.height().toFloat(),
            intArrayOf(Color.WHITE,0x8dffffff.toInt(),0x206587af,0xafffffff.toInt(),Color.WHITE),
            floatArrayOf(0f,.28f,.52f,.78f,1f),tile)
        inside.strokeWidth = 3f*unit
        inside.shader = LinearGradient(0f,0f,0f,bounds.height().toFloat(),
            intArrayOf(0xadffffff.toInt(),Color.TRANSPARENT,0x050e3374,0x184a6991),null,tile)
    }

    override fun draw(canvas: Canvas) {
        super.draw(canvas)
        val outer = cornerRadius - .85f*unit
        val inner = cornerRadius - 2.6f*unit
        canvas.drawRoundRect(innerBox,inner,inner,inside)
        canvas.drawRoundRect(outerBox,outer,outer,edge)
    }
}

internal fun View.glassSurface() {
    background = Glass(context)
    outlineProvider = object : ViewOutlineProvider() {
        override fun getOutline(view: View, outline: Outline) {
            outline.setRoundRect(0,0,view.width,view.height,context.dp(30).toFloat())
            outline.alpha = .65f
        }
    }
    if (Build.VERSION.SDK_INT >= 28) {
        outlineAmbientShadowColor = 0xff31466b.toInt()
        outlineSpotShadowColor = 0xff193875.toInt()
    }
    elevation = context.dp(14).toFloat()
}
