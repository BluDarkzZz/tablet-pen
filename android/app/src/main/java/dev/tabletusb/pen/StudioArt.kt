package dev.tabletusb.pen

import android.content.Context
import android.graphics.*
import android.view.View

internal fun toolIcon(id: Int) = when (id) {
    0 -> R.drawable.tool_more
    1 -> R.drawable.tool_undo
    2 -> R.drawable.tool_redo
    3 -> R.drawable.tool_brush
    4 -> R.drawable.tool_eraser
    5 -> R.drawable.tool_smaller
    6 -> R.drawable.tool_larger
    11 -> R.drawable.tool_pen
    12 -> R.drawable.tool_eyedropper
    13 -> R.drawable.tool_selection
    else -> 0
}

// Reuse the same folded ribbon on the connection screen and the miniature tablet.
// These paths are never composited over live video.
private class Ribbon {
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG)
    private fun gradient(top: Float, bottom: Float, vararg colors: Long) =
        LinearGradient(0f,top,150f,bottom,colors.map { it.toInt() }.toIntArray(),null,Shader.TileMode.CLAMP)
    private val sky = gradient(-60f,630f,0xff85caff,0xffe0f4ff,0xfffafbff)
    private val glow = RadialGradient(870f,0f,570f,0xffceb9ff.toInt(),Color.TRANSPARENT,Shader.TileMode.CLAMP)
    private val folds = listOf(
        Path().apply { moveTo(-5f,40f); cubicTo(210f,590f,570f,670f,1005f,-85f) } to
            gradient(120f,555f,0xfff6fcff,0xff7ccaff,0xff2267f6,0xff4e2dd1),
        Path().apply { moveTo(-5f,74f); cubicTo(285f,695f,760f,451f,1005f,-30f) } to
            gradient(180f,500f,0xffc9f8ff,0xff4eacff,0xff1956ff,0xff262798),
        Path().apply { moveTo(-5f,145f); cubicTo(260f,717f,810f,358f,1005f,90f) } to
            gradient(195f,600f,0xffedfeff,0xff63d9ff,0xff336cf2,0xff5e31d5),
        Path().apply { moveTo(-5f,540f); cubicTo(255f,305f,695f,705f,1005f,215f) } to
            gradient(300f,610f,0xfff5fdff,0xffbba9ff,0xff6e62ff,0xff3e3ccf),
        Path().apply { moveTo(-5f,630f); cubicTo(285f,320f,690f,702f,1005f,338f) } to
            gradient(446f,635f,0xffe3dcff,0xff9c8bff,0xff4669ff)
    ).onEach { (path, _) -> path.lineTo(1005f,610f); path.lineTo(-5f,610f); path.close() }

    fun draw(canvas: Canvas, w: Float, h: Float) {
        canvas.save()
        canvas.scale(w/1000f,h/600f)
        brush.shader = sky
        canvas.drawPaint(brush)
        brush.shader = glow
        canvas.drawPaint(brush)
        for ((path, shader) in folds) {
            brush.shader = shader
            canvas.drawPath(path,brush)
            brush.shader = null
            brush.style = Paint.Style.STROKE
            brush.strokeWidth = 1.3f
            brush.color = 0xbaffffff.toInt()
            canvas.drawPath(path,brush)
            brush.style = Paint.Style.FILL
        }
        canvas.restore()
    }
}

internal class StudioBackdrop(context: Context) : View(context) {
    private val ribbon = Ribbon()
    override fun onDraw(canvas: Canvas) = ribbon.draw(canvas,width.toFloat(),height.toFloat())
}

internal class TabletMark(context: Context) : View(context) {
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG)
    private val ribbon = Ribbon()
    private val screen = Path().apply { addRoundRect(12f,12f,118f,83f,7f,7f,Path.Direction.CW) }
    private val pencil = LinearGradient(99f,0f,107f,0f, intArrayOf(0xffb8c6da.toInt(),Color.WHITE,0xffd2def1.toInt()),null,Shader.TileMode.CLAMP)
    private val tip = Path().apply { moveTo(99f,76f); lineTo(103f,88f); lineTo(107f,76f); close() }
    override fun onDraw(canvas: Canvas) {
        canvas.scale(width/144f,height/100f)
        brush.color = 0x181b2650
        canvas.drawRoundRect(7f,12f,123f,93f,13f,13f,brush)
        brush.color = 0xff7b8799.toInt()
        canvas.drawRoundRect(6f,6f,124f,89f,12f,12f,brush)
        brush.color = 0xff121725.toInt()
        canvas.drawRoundRect(7.5f,7.5f,122.5f,87.5f,11f,11f,brush)
        canvas.save()
        canvas.clipPath(screen)
        canvas.translate(12f,12f)
        ribbon.draw(canvas,106f,71f)
        canvas.restore()
        canvas.rotate(37f,103f,51f)
        brush.color = 0x350c2861
        canvas.drawRoundRect(100f,5f,109f,80f,4f,4f,brush)
        brush.color = Color.WHITE
        brush.shader = pencil
        canvas.drawRoundRect(99f,3f,107f,78f,4f,4f,brush)
        canvas.drawPath(tip,brush)
        brush.shader = null
        brush.color = 0xff687992.toInt()
        canvas.drawCircle(103f,87f,1f,brush)
    }
}
