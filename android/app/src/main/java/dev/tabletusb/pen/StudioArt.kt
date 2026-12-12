package dev.tabletusb.pen

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.Shader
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

// The backdrop is removed from the drawing surface as soon as the mirror is ready.
internal class StudioBackdrop(context: Context) : View(context) {
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG)
    private val waves = Array(3) { Path() }
    private lateinit var wash: Shader
    private lateinit var glow: Shader

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        if (w < 1 || h < 1) return
        wash = LinearGradient(0f,0f,w.toFloat(),h.toFloat(),
            intArrayOf(0xff152844.toInt(),0xff0e1628.toInt(),0xff363366.toInt()),null,Shader.TileMode.CLAMP)
        glow = RadialGradient(w*.15f,h*.28f,maxOf(w,h)*.64f,0x804976e0.toInt(),Color.TRANSPARENT,Shader.TileMode.CLAMP)
        waves.forEachIndexed { i,path ->
            path.reset()
            path.moveTo(0f,h*(.48f+i*.09f))
            path.cubicTo(w*.42f,h*(1.4f-i*.08f),w*.63f,h*(.08f+i*.13f),w.toFloat(),h*(.32f+i*.13f))
            path.lineTo(w.toFloat(),h.toFloat())
            path.lineTo(0f,h.toFloat())
            path.close()
        }
    }
    override fun onDraw(canvas: Canvas) {
        brush.shader=wash
        canvas.drawPaint(brush)
        brush.shader=glow
        canvas.drawPaint(brush)
        brush.shader=null
        for (path in waves) {
            brush.style=Paint.Style.FILL
            brush.color=0x1287b5ff
            canvas.drawPath(path,brush)
            brush.style=Paint.Style.STROKE
            brush.color=0x32bce2ff
            brush.strokeWidth=resources.displayMetrics.density
            canvas.drawPath(path,brush)
        }
        brush.style=Paint.Style.FILL
    }
}

internal class TabletMark(context: Context) : View(context) {
    private val line=Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color=accent
        strokeCap=Paint.Cap.ROUND
        strokeJoin=Paint.Join.ROUND
        style=Paint.Style.STROKE
        strokeWidth=2.5f
    }
    private val ink=Path().apply {
        moveTo(15f,32f)
        cubicTo(22f,21f,17f,39f,30f,29f)
    }
    override fun onDraw(canvas: Canvas) {
        canvas.scale(width/64f,height/48f)
        canvas.drawRoundRect(5f,6f,56f,42f,7f,7f,line)
        canvas.drawPath(ink,line)
        canvas.rotate(40f,47f,18f)
        line.style=Paint.Style.FILL
        line.color=0xff2c3951.toInt()
        canvas.drawRoundRect(40f,-4f,54f,38f,6f,6f,line)
        line.color=Color.WHITE
        canvas.drawRoundRect(44f,-1f,50f,30f,3f,3f,line)
        canvas.drawCircle(47f,33f,1.6f,line)
        line.style=Paint.Style.STROKE
        line.color=accent
    }
}
