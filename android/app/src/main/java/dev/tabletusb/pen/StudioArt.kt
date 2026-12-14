package dev.tabletusb.pen

import android.content.Context
import android.graphics.*
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.TextView

internal fun toolIcon(id: Int) = when (id) {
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

private val clamp = Shader.TileMode.CLAMP

/** A tinted strip bent between two cubic Bézier curves. All geometry is static. */
private class Fold(top: FloatArray, bottom: FloatArray, vararg tints: Long) {
    private val samples = 96
    private val points = FloatArray(4 * (samples + 1))
    private val pigment = Bitmap.createBitmap(2,256,Bitmap.Config.ARGB_8888)
    private val rim = Path().apply {
        moveTo(top[0],top[1])
        cubicTo(top[2],top[3],top[4],top[5],top[6],top[7])
    }
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 1.65f
        color = tints.first().toInt()
    }
    init {
        Canvas(pigment).drawPaint(Paint().apply {
            shader = LinearGradient(0f,0f,0f,256f,tints.map { it.toInt() }.toIntArray(),null,clamp)
        })
        fun curve(c: FloatArray, t: Float, i: Int): Float {
            val u = 1f - t
            return u*u*u*c[i] + 3*u*u*t*c[i+2] + 3*u*t*t*c[i+4] + t*t*t*c[i+6]
        }
        for (i in 0..samples) {
            val t = i.toFloat() / samples
            val row = 2 * (samples+1)
            points[2*i] = curve(top,t,0)
            points[2*i+1] = curve(top,t,1)
            points[row+2*i] = curve(bottom,t,0)
            points[row+2*i+1] = curve(bottom,t,1)
        }
    }
    fun draw(canvas: Canvas, paint: Paint) {
        canvas.drawBitmapMesh(pigment,samples,1,points,0,null,0,paint)
        canvas.drawPath(rim,line)
    }
}

private class Aurora {
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG or Paint.DITHER_FLAG)
    private val night = LinearGradient(270f,-50f,1040f,1010f,
        intArrayOf(0xff030a21.toInt(),0xff092961.toInt(),0xff0e174e.toInt(),0xff020720.toInt()),null,clamp)
    private val blue = RadialGradient(178f,595f,735f,0xff0063dc.toInt(),0x00122249,clamp)
    private val violet = RadialGradient(1290f,477f,570f,0xff4c28bc.toInt(),0x00382484,clamp)
    private val sky = RadialGradient(310f,400f,435f,0x650feaff,0x0006aeff,clamp)
    private val lilac = RadialGradient(1210f,780f,443f,0x6ca158ff,0x00755aff,clamp)
    private val pearl = RadialGradient(200f,347f,330f,0x59c4feff,0x0016adff,clamp)
    private val iris = RadialGradient(1310f,393f,290f,0x659b52ff,0x003c13ba,clamp)
    private val folds: List<Fold>

    init {
        val curl = floatArrayOf(-60f,133f,418f,738f,721f,437f,1210f,-136f)
        val curlEdge = floatArrayOf(-60f,142f,411f,755f,741f,443f,1260f,-135f)
        val swell = floatArrayOf(-60f,193f,342f,867f,881f,418f,1460f,-160f)
        val horizon = floatArrayOf(-60f,788f,402f,1005f,744f,391f,1510f,92f)
        val surf = floatArrayOf(-60f,817f,462f,1056f,779f,392f,1510f,100f)
        val wave = floatArrayOf(-60f,1290f,690f,108f,992f,914f,1510f,193f)
        val waveEdge = floatArrayOf(-60f,1290f,695f,124f,1020f,951f,1510f,198f)
        val trough = floatArrayOf(100f,1110f,579f,177f,1128f,1095f,1510f,332f)
        folds = listOf(
            Fold(floatArrayOf(-60f,-427f,402f,491f,663f,284f,1085f,-180f),curl,
                0x001447af,0x062768bc,0x103284f8,0x3f48abff,0x9982eeff),
            Fold(curl,curlEdge,0xe0faffff,0x979bfcff,0x50417dff,0x100067ff),
            Fold(curlEdge,swell,0x5657dfff,0x600c9aff,0x8e035aff,0xbd002bcd,0xc506178c),
            Fold(swell,floatArrayOf(-60f,623f,411f,879f,1070f,356f,1550f,-112f),
                0x991347f6,0xc42285ff,0x923a7bff,0x300c58db,0x0011359f),
            Fold(floatArrayOf(-60f,453f,255f,931f,925f,278f,1510f,-163f),horizon,
                0x000c82e2,0x403a57ff,0x8c2031cb,0xc5071174,0xbf180f7a),
            Fold(horizon,surf,0xd1b2c8ff,0x82147bff,0x2c4334fc),
            Fold(surf,floatArrayOf(-60f,1000f,449f,1263f,858f,571f,1510f,177f),
                0x698acbff,0xb4448eff,0xc4323dd5,0x3d241db5,0x0010105e),
            Fold(floatArrayOf(-60f,1090f,647f,97f,935f,833f,1510f,100f),wave,
                0x00331bab,0x2b4a58ff,0x807abaff,0xccb4deff),
            Fold(wave,waveEdge,0xffefffff,0xa177d2ff,0x954741ff),
            Fold(waveEdge,trough,0xec3e4dff,0xeb1922b6,0xec150d63,0xf0090b37,0xff020720),
            Fold(trough,floatArrayOf(108f,1117f,585f,180f,1128f,1105f,1510f,334f),
                0xf8d7d6ff,0xc8a7bbff,0x767869ff),
            Fold(trough,floatArrayOf(230f,1133f,661f,197f,1216f,1321f,1510f,357f),
                0x952b78ff,0x90564aff,0x632d2bd5,0x042f2677),
            Fold(floatArrayOf(526f,1090f,795f,344f,1205f,1002f,1510f,452f),
                floatArrayOf(732f,1140f,866f,532f,1262f,1282f,1510f,488f),
                0x86b894ff,0x907c43ff,0xb4381caf,0x351d217c,0x00112777)
        )
    }

    fun draw(canvas: Canvas, w: Float, h: Float) {
        canvas.save()
        canvas.scale(w/1440f,h/940f)
        brush.shader = night
        canvas.drawPaint(brush)
        brush.shader = blue
        canvas.drawPaint(brush)
        brush.shader = violet
        canvas.drawPaint(brush)
        brush.shader = null
        folds.forEach { it.draw(canvas,brush) }
        brush.shader = sky
        canvas.drawPaint(brush)
        brush.shader = lilac
        canvas.drawPaint(brush)
        brush.shader = pearl
        canvas.drawPaint(brush)
        brush.shader = iris
        canvas.drawPaint(brush)
        canvas.restore()
    }
}

internal class StudioBackdrop(context: Context) : FrameLayout(context) {
    private val art = Aurora()
    val diffuse = Bitmap.createBitmap(156,102,Bitmap.Config.ARGB_8888).also {
        art.draw(Canvas(it),it.width.toFloat(),it.height.toFloat())
    }
    val frost = frostedMap(diffuse)

    private val brand = TextView(context).apply {
        text = context.getString(R.string.app_name)
        typeface = Typeface.DEFAULT_BOLD
        textSize = 23f
        letterSpacing = -.025f
        gravity = Gravity.CENTER_VERTICAL
        setTextColor(ink)
        setCompoundDrawablesWithIntrinsicBounds(R.drawable.brand_tile,0,0,0)
        compoundDrawablePadding = context.dp(12)
        setPadding(context.dp(24),context.dp(24),0,0)
    }
    private var branding = true

    init {
        setWillNotDraw(false)
        addView(brand,-2,-2)
    }

    fun showBrand(enabled: Boolean) {
        branding = enabled
        brand.visibility = if (enabled && height >= context.dp(600)) View.VISIBLE else View.INVISIBLE
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w,h,oldw,oldh)
        showBrand(branding)
    }

    override fun onDraw(canvas: Canvas) = art.draw(canvas,width.toFloat(),height.toFloat())
}

/** Blur just the small, static artwork map once. No SurfaceView or window pixels are sampled. */
private fun frostedMap(source: Bitmap): Bitmap {
    val w = source.width / 2
    val h = source.height / 2
    val small = Bitmap.createScaledBitmap(source,w,h,true)
    val pixels = IntArray(w*h)
    val temp = IntArray(w*h)
    small.getPixels(pixels,0,w,0,0,w,h)
    fun blur(input: IntArray, output: IntArray, width: Int, height: Int) {
        for (y in 0 until height) for (x in 0 until width) {
            var red = 0
            var green = 0
            var blue = 0
            for (k in -4..4) {
                val color = input[y*width+(x+k).coerceIn(0,width-1)]
                val weight = 5-kotlin.math.abs(k)
                red += weight*Color.red(color)
                green += weight*Color.green(color)
                blue += weight*Color.blue(color)
            }
            output[x*height+y] = Color.rgb(red/25,green/25,blue/25)
        }
    }
    blur(pixels,temp,w,h)
    blur(temp,pixels,h,w)
    return Bitmap.createBitmap(pixels,w,h,Bitmap.Config.ARGB_8888)
}

internal class TabletMark(context: Context) : View(context) {
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG or Paint.DITHER_FLAG)
    private val art = Aurora()
    private val screen = Path().apply { addRoundRect(24f,23f,188f,125f,10f,10f,Path.Direction.CW) }
    private val shadow = RadialGradient(103f,150f,100f,0xa3020828.toInt(),0x00020828,clamp)
    private val metal = LinearGradient(28f,12f,146f,132f,
        intArrayOf(Color.WHITE,0xff9fafd0.toInt(),0xffe3fdff.toInt(),0xff727fa3.toInt(),Color.WHITE),null,clamp)
    private val pencil = LinearGradient(144f,0f,157f,0f,
        intArrayOf(0xffa7b6db.toInt(),0xffe3f5ff.toInt(),Color.WHITE,0xfff5faff.toInt(),0xff91a4d0.toInt()),null,clamp)
    private val tip = Path().apply { moveTo(144f,73f); lineTo(149f,87f); quadTo(150.5f,89f,152f,87f); lineTo(157f,73f); close() }
    private val flourish = Path().apply {
        moveTo(42f,92f)
        cubicTo(85f,94f,114f,28f,87f,54f)
        cubicTo(63f,78f,72f,119f,103f,79f)
        cubicTo(123f,51f,95f,102f,115f,83f)
        cubicTo(134f,63f,117f,92f,132f,85f)
        quadTo(140f,81f,153f,83f)
    }
    override fun onDraw(canvas: Canvas) {
        canvas.scale(width/232f,height/156f)
        canvas.save()
        canvas.scale(1f,.13f,103f,141f)
        brush.shader = shadow
        canvas.drawPaint(brush)
        canvas.restore()
        canvas.save()
        canvas.rotate(-6f,106f,74f)
        brush.shader = metal
        canvas.drawRoundRect(16f,15f,196f,134f,17f,17f,brush)
        brush.shader = null
        brush.color = 0xff0a0e1b.toInt()
        canvas.drawRoundRect(17.5f,16.5f,194.5f,131.5f,15.5f,15.5f,brush)
        canvas.save()
        canvas.clipPath(screen)
        canvas.translate(24f,23f)
        art.draw(canvas,164f,102f)
        canvas.restore()
        brush.style = Paint.Style.STROKE
        brush.strokeCap = Paint.Cap.ROUND
        brush.strokeWidth = 3.8f
        brush.color = Color.WHITE
        canvas.drawPath(flourish,brush)
        brush.style = Paint.Style.FILL
        canvas.restore()
        canvas.rotate(43f,151f,88f)
        brush.color = 0x58011c6b
        canvas.drawRoundRect(149f,-12f,162f,74f,6.5f,6.5f,brush)
        brush.color = Color.WHITE
        brush.shader = pencil
        canvas.drawRoundRect(144f,-19f,157f,75f,6.5f,6.5f,brush)
        canvas.drawPath(tip,brush)
        brush.shader = null
        brush.color = 0x667182ac
        canvas.drawRect(144f,69f,157f,70f,brush)
        brush.color = 0xff91a1bc.toInt()
        canvas.drawCircle(150.5f,87f,1.3f,brush)
    }
}
