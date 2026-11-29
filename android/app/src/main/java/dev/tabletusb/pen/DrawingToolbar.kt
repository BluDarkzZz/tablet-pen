package dev.tabletusb.pen

import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.view.Gravity
import android.view.MotionEvent
import android.widget.Button
import android.widget.*
import android.view.View
import android.content.res.Configuration
import android.widget.LinearLayout
import kotlin.math.roundToInt

internal fun Context.dp(n: Int) = (n * resources.displayMetrics.density).roundToInt()
internal val accent = Color.rgb(142, 224, 207)

internal fun Context.glass() = GradientDrawable(GradientDrawable.Orientation.TL_BR,
    intArrayOf(0xef34495b.toInt(),0xec162632.toInt(),0xef243746.toInt())).apply {
    cornerRadius=dp(20).toFloat(); setStroke(dp(1),0xa08bbbc7.toInt())
}
internal fun Context.control(label: String) = Button(this).apply {
    text = label
    isAllCaps = false
    textSize = 14f
    typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    setTextColor(ColorStateList(arrayOf(intArrayOf(-android.R.attr.state_enabled),
        intArrayOf(android.R.attr.state_selected), intArrayOf()), intArrayOf(0xff929aa5.toInt(), Color.BLACK, Color.WHITE)))
    minWidth = dp(48)
    minimumWidth = minWidth
    minHeight = dp(48)
    minimumHeight = minHeight
    setPadding(dp(12), 0, dp(12), 0)
    val fill = GradientDrawable().apply {
        cornerRadius = dp(9).toFloat()
        setColor(ColorStateList(arrayOf(intArrayOf(android.R.attr.state_selected),
            intArrayOf()), intArrayOf(accent, 0xcc263947.toInt())))
    }
    background = RippleDrawable(ColorStateList.valueOf(0x448eE0cf), fill, null)
    stateListAnimator = null
}


internal class DrawingToolbar(
    context: Context, private val send: (Int, Int) -> Boolean, private val wifi: () -> Unit,
    private val mirror: () -> Unit, private val edit: () -> Unit, private val changed: () -> Unit,
    private val stats: (Boolean) -> Unit
) : LinearLayout(context) {
    private val prefs = context.getSharedPreferences("drawing", Context.MODE_PRIVATE)
    var latch = prefs.getBoolean("latch", false)
        private set
    var right = prefs.getBoolean("rightRail", false)
        private set
    private var available = false
    private var expanded = false
    private var more = false
    private var pressing = false
    private val buttons = mutableMapOf<Int,Button>()
    private val held = mutableSetOf<Int>()
    private val hideLater = Runnable { if (!pressing && held.isEmpty()) fold() }
    private var portrait = false
    private var usableHeight = 0
    private val handle = context.control("Tools")
    private var yStart = 0f
    private var offset = prefs.getFloat("railHeight",.5f)
    private var pictureBottom = 0

    init {
        gravity=Gravity.CENTER; background=context.glass(); elevation=context.dp(3).toFloat()
        setPadding(context.dp(3),context.dp(3),context.dp(3),context.dp(3))
        handle.setOnClickListener { if (expanded) fold() else { expanded=true; more=false; rebuild() } }
        var sx=0f; var sy=0f; var dragged=false
        handle.setOnTouchListener { v,e ->
            when(e.actionMasked) {
                MotionEvent.ACTION_DOWN -> { sx=e.rawX; sy=e.rawY; dragged=false; yStart=y }
                MotionEvent.ACTION_MOVE -> if (kotlin.math.abs(e.rawX-sx)+kotlin.math.abs(e.rawY-sy)>context.dp(10)) {
                    dragged=true
                    val host=parent as? View
                    if(host!=null) {
                        val at=IntArray(2); host.getLocationOnScreen(at)
                        right=e.rawX-at[0] > host.width/2
                        offset=((yStart+e.rawY-sy)/(host.height-height).coerceAtLeast(1)).coerceIn(0f,1f)
                        place()
                    }
                }
                MotionEvent.ACTION_UP -> if(dragged) {
                    prefs.edit().putBoolean("rightRail",right).putFloat("railHeight",offset).apply(); changed()
                } else v.performClick()
            }
            true
        }
        rebuild()
    }
    fun configure(isPortrait: Boolean, heightPx: Int, bottom: Int) {
        val resize=portrait!=isPortrait || usableHeight!=heightPx
        portrait=isPortrait; usableHeight=heightPx; pictureBottom=bottom
        if(resize) rebuild() else place()
    }
    private fun place() {
        val p=parent as? FrameLayout ?: return
        val lp=layoutParams as FrameLayout.LayoutParams
        val margin=context.dp(6)
        val edge=if(right) Gravity.RIGHT else Gravity.LEFT
        val gravity=Gravity.TOP or edge
        val top=if(portrait && p.height-pictureBottom>=height+2*margin) pictureBottom+margin
            else ((p.height-height)*offset).toInt().coerceIn(margin,maxOf(margin,p.height-height-margin))
        if(lp.gravity!=gravity || lp.topMargin!=top || lp.leftMargin!=margin || lp.rightMargin!=margin) {
            lp.gravity=gravity; lp.topMargin=top; lp.leftMargin=margin; lp.rightMargin=margin; layoutParams=lp
        }
    }
    override fun onSizeChanged(w:Int,h:Int,ow:Int,oh:Int) { super.onSizeChanged(w,h,ow,oh); post(::place) }
    private fun schedule() {
        removeCallbacks(hideLater)
        if(expanded && held.isEmpty() && !pressing) postDelayed(hideLater,7000)
    }
    fun fold() { expanded=false; more=false; release(); rebuild() }
    override fun dispatchTouchEvent(e: MotionEvent): Boolean {
        val tool=e.getToolType(e.actionIndex)
        if(tool==MotionEvent.TOOL_TYPE_STYLUS || tool==MotionEvent.TOOL_TYPE_ERASER) return false
        when(e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {pressing=true; removeCallbacks(hideLater)}
            MotionEvent.ACTION_UP,MotionEvent.ACTION_CANCEL -> {pressing=false; schedule()}
        }
        return super.dispatchTouchEvent(e)
    }
    override fun dispatchHoverEvent(e: MotionEvent): Boolean =
        if(e.getToolType(0) in listOf(MotionEvent.TOOL_TYPE_STYLUS,MotionEvent.TOOL_TYPE_ERASER)) false else super.dispatchHoverEvent(e)
    private fun rebuild() {
        removeAllViews(); buttons.clear()
        orientation=if(portrait) HORIZONTAL else VERTICAL
        handle.text=if(expanded) "‹" else "≡"
        handle.contentDescription=context.getString(if(expanded) R.string.hide_tools else R.string.tools)
        handle.setPadding(0,0,0,0); addView(handle,context.dp(48),context.dp(48))
        if(expanded) {
            val list=LinearLayout(context).also { it.orientation=orientation }
            val scroll=if(portrait) HorizontalScrollView(context) else ScrollView(context)
            scroll.isVerticalScrollBarEnabled=false; scroll.isHorizontalScrollBarEnabled=false
            scroll.addView(list)
            val extent=if(portrait) minOf(context.resources.displayMetrics.widthPixels-context.dp(72),context.dp(520))
                else minOf((usableHeight-context.dp(74)).coerceAtLeast(context.dp(60)),context.dp(if(more) 550 else 350))
            addView(scroll,if(portrait) extent else -2,if(portrait) -2 else extent)
            fun item(name:String,action:()->Unit):Button {
                val b=context.control(name)
                b.textSize=13f; b.setPadding(context.dp(5),0,context.dp(5),0)
                list.addView(b,LayoutParams(context.dp(64),context.dp(48)).apply {setMargins(1,1,1,1)})
                b.setOnClickListener { action(); schedule() }; return b
            }
            fun shortcut(id:Int,name:String) {
                val b=item(name){ if(id<=6){release();send(id,0)} else if(latch) setHeld(id,id !in held) else send(id,1).also { if(it) send(id,2) } }
                b.isEnabled=available; b.isSelected=id in held; buttons[id]=b
                if(id>=7) b.setOnTouchListener { _,e ->
                    if(latch) false else {
                        when(e.actionMasked){ MotionEvent.ACTION_DOWN -> setHeld(id,true)
                            MotionEvent.ACTION_UP,MotionEvent.ACTION_CANCEL -> setHeld(id,false) }
                        true
                    }
                }
            }
            if(!more) {
                listOf("Undo","Redo","Brush","Eraser","Size −","Size +").forEachIndexed { i,n -> shortcut(i+1,n) }
                item(context.getString(R.string.more)) {more=true; rebuild()}
            } else {
                item("Back"){release();more=false;rebuild()}
                item("Mirror"){release();mirror()}; item("Pressure"){release();edit()}
                listOf("Space","Ctrl","Shift","Alt").forEachIndexed { i,n->shortcut(i+7,n) }
                item(if(latch) "Latch" else "Hold"){setOptions(right,!latch)}
                item("Stats"){val next=!prefs.getBoolean("showStats",false);prefs.edit().putBoolean("showStats",next).apply();stats(next)}
                item("Side"){setOptions(!right,latch)}
                item("Wi-Fi"){release();wifi()}
            }
        }
        post(::place); schedule()
    }
    fun setOptions(onRight:Boolean,latched:Boolean) {
        release(); right=onRight;latch=latched
        prefs.edit().putBoolean("rightRail",right).putBoolean("latch",latch).apply();rebuild();changed()
    }
    private fun setHeld(id:Int,down:Boolean) {
        if((id in held)==down)return
        if(down){if(send(id,1)) held.add(id)} else {held.remove(id);send(id,2)}
        buttons[id]?.isSelected=id in held
        schedule()
    }
    fun release() { held.toList().forEach {setHeld(it,false)} }
    fun setAvailable(value:Boolean) {
        available=value
        if(!value) release()
        buttons.values.forEach {it.isEnabled=value}
    }
    override fun onDetachedFromWindow() { removeCallbacks(hideLater);release();super.onDetachedFromWindow() }
}
