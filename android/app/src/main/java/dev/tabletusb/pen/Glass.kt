package dev.tabletusb.pen

import android.content.Context
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.view.View
import android.view.ViewOutlineProvider

/**
 * Glass for the toolbar and connection panel. While the artwork is visible,
 * refract its filtered copies through three progressively softer lenses.
 * A live SurfaceView is never read back. The darker default tint keeps controls
 * legible even against an all-white canvas or when system blur is disabled.
 */
internal class Glass(
    context: Context,
    blurred: Boolean = false,
    radius: Int = 32,
    private val backdrop: StudioBackdrop? = null
) : GradientDrawable() {
    private val unit = context.resources.displayMetrics.density
    private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val lip = Paint(edge)
    private val shine = Paint(Paint.ANTI_ALIAS_FLAG)
    private val lens = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val box = RectF()
    private val lensBox = RectF()
    private val target = RectF()
    private val mask = Path()
    private val base = if (blurred) intArrayOf(0xcc293953.toInt(), 0xb50e172c.toInt(), 0xc51d2846.toInt())
        else intArrayOf(0xef2e3c57.toInt(), 0xe40b1122.toInt(), 0xef1c2741.toInt())
    private val transparent = intArrayOf(0x4334537f, 0x80081836.toInt(), 0x95111c3f.toInt())
    private var refracting = false

    init {
        cornerRadius = radius * unit
        orientation = Orientation.TL_BR
        colors = base
    }

    override fun onBoundsChange(bounds: Rect) {
        super.onBoundsChange(bounds)
        if (bounds.isEmpty) return
        val w = bounds.width().toFloat()
        val h = bounds.height().toFloat()
        val tile = Shader.TileMode.CLAMP
        edge.strokeWidth = 1.4f * unit
        edge.shader = LinearGradient(0f,0f,w,h,
            intArrayOf(0xf7ffffff.toInt(), 0x9cdaeeff.toInt(), 0x21b8d3ff, 0x64b7c9ff, 0xf3ffffff.toInt()),
            floatArrayOf(0f,.18f,.48f,.81f,1f),tile)
        lip.strokeWidth = 2.6f * unit
        lip.shader = LinearGradient(0f,0f,0f,h,
            intArrayOf(0x40f1fcff, 0x06ffffff, 0x05d8ecff, 0x1cabc4ff),
            floatArrayOf(0f,.25f,.84f,1f),tile)
        shine.shader = RadialGradient(.1f*w,-.26f*h,.95f*w,
            0x24cbf2ff,0x00caeaff,tile)
    }

    private fun refract(canvas: Canvas, host: View, art: StudioBackdrop, map: Bitmap, inset: Float, magnification: Float) {
        val rim = inset * unit
        val radius = cornerRadius - rim
        lensBox.set(bounds)
        lensBox.inset(rim,rim)
        mask.rewind()
        mask.addRoundRect(lensBox,radius,radius,Path.Direction.CW)
        canvas.save()
        canvas.clipPath(mask)
        val x = -host.left * magnification - bounds.width() * (magnification-1f) / 2
        val y = -host.top * magnification - bounds.height() * (magnification-1f) / 2
        target.set(x,y,x + art.width * magnification,y + art.height * magnification)
        canvas.drawBitmap(map,null,target,lens)
        canvas.restore()
    }

    override fun draw(canvas: Canvas) {
        val host = callback as? View
        val art = backdrop
        val showArt = art != null && art.visibility == View.VISIBLE && host != null
        if (showArt != refracting) {
            refracting = showArt
            colors = if (refracting) transparent else base
        }
        if (showArt) {
            refract(canvas,host,art,art.diffuse,0f,1.31f)
            refract(canvas,host,art,art.diffuse,2f,1.17f)
            refract(canvas,host,art,art.frost,5f,1.05f)
        }
        super.draw(canvas)
        box.set(bounds)
        canvas.drawRoundRect(box,cornerRadius,cornerRadius,shine)
        box.inset(1.9f*unit,1.9f*unit)
        val inner = cornerRadius - 1.9f*unit
        canvas.drawRoundRect(box,inner,inner,lip)
        box.set(bounds)
        box.inset(edge.strokeWidth/2,edge.strokeWidth/2)
        val outer = cornerRadius - edge.strokeWidth/2
        canvas.drawRoundRect(box,outer,outer,edge)
    }
}

internal fun View.glassSurface(backdrop: StudioBackdrop, radius: Int = 32) {
    background = Glass(context, radius = radius, backdrop = backdrop)
    outlineProvider = object : ViewOutlineProvider() {
        override fun getOutline(view: View, outline: Outline) {
            outline.setRoundRect(0, 0, view.width, view.height, context.dp(radius).toFloat())
            outline.alpha = .9f
        }
    }
    if (Build.VERSION.SDK_INT >= 28) {
        outlineAmbientShadowColor = 0xff030a22.toInt()
        outlineSpotShadowColor = 0xff030820.toInt()
    }
    elevation = context.dp(18).toFloat()
    addOnLayoutChangeListener { view,l,t,r,b,ol,ot,or,ob ->
        if (l != ol || t != ot || r != or || b != ob) view.invalidate()
    }
}
