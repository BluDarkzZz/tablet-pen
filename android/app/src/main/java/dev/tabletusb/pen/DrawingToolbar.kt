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
import android.widget.LinearLayout
import kotlin.math.roundToInt

internal fun Context.dp(n: Int) = (n * resources.displayMetrics.density).roundToInt()
internal val accent = Color.rgb(105, 201, 255)
internal val ink = Color.rgb(246, 249, 255)
internal val secondaryInk = Color.rgb(198, 213, 235)

internal fun Context.control(label: String, flat: Boolean = false) = Button(this).apply {
    text = label
    styleControl(flat)
}

internal fun Button.styleControl(flat: Boolean = false) = with(context) {
    isAllCaps = false
    textSize = 14f
    typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    letterSpacing = -.01f
    setTextColor(ColorStateList(arrayOf(intArrayOf(-android.R.attr.state_enabled),
        intArrayOf(android.R.attr.state_selected), intArrayOf()), intArrayOf(0xffa6b6cd.toInt(), Color.WHITE, ink)))
    compoundDrawableTintList = ColorStateList.valueOf(ink)
    minWidth = dp(48)
    minimumWidth = minWidth
    minHeight = dp(48)
    minimumHeight = minHeight
    setPadding(dp(12), 0, dp(12), 0)
    fun layer(stroke: Int, vararg colors: Int) = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,colors).apply {
        cornerRadius = dp(28).toFloat()
        setStroke(dp(1),stroke)
    }
    val fill = android.graphics.drawable.StateListDrawable().apply {
        addState(intArrayOf(-android.R.attr.state_enabled),if (flat) layer(0,0,0) else layer(0x10ffffff,0x13edf6ff,0x0cedf6ff))
        addState(intArrayOf(android.R.attr.state_selected),layer(0x8ad6efff.toInt(),0xff259eff.toInt(),0xff0072ee.toInt(),0xff045fe0.toInt()))
        addState(intArrayOf(),if (flat) layer(0,0,0) else layer(0x20ffffff,0x24ebf6ff,0x0cdeebff,0x16edf5ff))
    }
    background = RippleDrawable(ColorStateList.valueOf(0x44accaff), fill, null)
    fun scaleTo(size: Float, millis: Long) = android.animation.ObjectAnimator.ofPropertyValuesHolder(this@styleControl,
        android.animation.PropertyValuesHolder.ofFloat(View.SCALE_X,size),
        android.animation.PropertyValuesHolder.ofFloat(View.SCALE_Y,size)).setDuration(millis)
    stateListAnimator = android.animation.StateListAnimator().apply {
        addState(intArrayOf(android.R.attr.state_pressed),scaleTo(.95f,65))
        addState(intArrayOf(),scaleTo(1f,140))
    }
}


internal class DrawingToolbar(
    context: Context, private val send: (Int, Int) -> Boolean, private val wifi: () -> Unit,
    private val mirror: () -> Unit, private val edit: () -> Unit, private val changed: () -> Unit,
    private val touchSettings: () -> Unit, private val stats: (Boolean) -> Unit
) : LinearLayout(context) {
    private val prefs = context.getSharedPreferences("drawing", Context.MODE_PRIVATE)
    var latch = prefs.getBoolean("latch", false)
        private set
    var right = prefs.getBoolean("rightRail", false)
        private set
    private var available = false
    private var profile = 0
    private var expanded = false
    private var more = false
    private var pressing = false
    private val buttons = mutableMapOf<Int,Button>()
    private val held = mutableSetOf<Int>()
    private val hideLater = Runnable { if (!pressing && held.isEmpty()) fold() }
    private var portrait = false
    private var belowCard = false
    private var usableHeight = 0
    private val handle = context.control("Tools",flat=true)
    private val touch = context.control("Touch")
    fun showMode(mode: TouchMode) {
        val on = mode == TouchMode.Direct
        touch.text = if (expanded) when(mode) {
            TouchMode.Direct -> "Touch on"
            TouchMode.Gestures -> "Gestures only"
            TouchMode.Off -> "Touch off"
        } else when(mode) {
            TouchMode.Direct -> "Touch on"
            TouchMode.Gestures -> "Touch"
            TouchMode.Off -> "Touch off"
        }
        touch.isSelected = on
        touch.contentDescription = "Touch controls, ${mode.label}"
        val icon = context.getDrawable(R.drawable.tool_touch)?.mutate()
        touch.compoundDrawableTintList=ColorStateList.valueOf(if (on) Color.WHITE else accent)
        if (expanded) touch.setCompoundDrawablesWithIntrinsicBounds(icon,null,null,null)
        else touch.setCompoundDrawablesWithIntrinsicBounds(null,icon,null,null)
    }
    private var yStart = 0f
    private var offset = prefs.getFloat("railHeight",.5f)
    private var pictureBottom = 0

    init {
        gravity=Gravity.CENTER
        isClickable = true
        setPadding(context.dp(6),context.dp(6),context.dp(6),context.dp(6))
        touch.setOnClickListener { release(); touchSettings() }
        handle.setOnClickListener {
            if (expanded) fold() else {
                expanded=true; more=false; rebuild()
                pivotX=if (right) context.dp(216).toFloat() else 0f
                scaleX=.89f; scaleY=.92f; alpha=.7f
                animate().scaleX(1f).scaleY(1f).alpha(1f).setDuration(175)
                    .setInterpolator(android.view.animation.DecelerateInterpolator()).start()
            }
        }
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
    fun configure(isPortrait: Boolean, heightPx: Int, bottom: Int, dock: Boolean) {
        val resize=portrait!=isPortrait || usableHeight!=heightPx || dock!=belowCard
        belowCard=dock
        portrait=isPortrait; usableHeight=heightPx; pictureBottom=bottom
        if(resize) rebuild() else place()
    }
    private fun place() {
        val p=parent as? FrameLayout ?: return
        val lp=layoutParams as FrameLayout.LayoutParams
        val margin=context.dp(14)
        val edge=if(right) Gravity.RIGHT else Gravity.LEFT
        val gravity=Gravity.TOP or edge
        val top=if(belowCard && !expanded) p.height-height-margin
            else if(portrait && p.height-pictureBottom>=height+2*margin) pictureBottom+margin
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
    fun fold() {
        animate().cancel()
        alpha=1f; scaleX=1f; scaleY=1f
        expanded=false; more=false; release(); rebuild()
    }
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
        orientation=if(belowCard && !expanded) HORIZONTAL else VERTICAL
        handle.text=if(expanded) (if(profile==4) "Clip Studio Paint" else if (profile==5) "Krita" else "Tools") else "Tools"
        handle.contentDescription=context.getString(if(expanded) R.string.hide_tools else R.string.tools)
        handle.textSize=if(expanded) 16f else 12f
        handle.gravity=if(expanded) Gravity.START or Gravity.CENTER_VERTICAL else Gravity.CENTER
        handle.typeface=if(expanded) Typeface.DEFAULT_BOLD else Typeface.create("sans-serif-medium",0)
        val gap = if(expanded) 0 else context.dp(5)
        handle.setPadding(if(expanded) context.dp(10) else 0,gap,if(expanded) context.dp(10) else 0,gap)
        handle.compoundDrawablePadding=context.dp(3)
        if(expanded) handle.setCompoundDrawablesWithIntrinsicBounds(0,0,R.drawable.tool_close,0)
        else handle.setCompoundDrawablesWithIntrinsicBounds(0,R.drawable.tool_tools,0,0)
        val panelWidth = if(expanded) 204 else 64
        addView(handle,context.dp(panelWidth),context.dp(if(expanded)48 else 54))
        touch.textSize = if(expanded) 14f else 12f
        touch.compoundDrawablePadding = context.dp(if (expanded) 10 else 3)
        touch.gravity = if(expanded) Gravity.START or Gravity.CENTER_VERTICAL else Gravity.CENTER
        val inset = if (expanded) context.dp(14) else 0
        touch.setPadding(inset,gap,inset,gap)
        showMode(TouchMode.load(prefs))
        addView(touch,LayoutParams(context.dp(panelWidth),context.dp(if(expanded)48 else 54)).apply {
            if (orientation==HORIZONTAL) leftMargin=context.dp(4) else topMargin=context.dp(4)
        })
        if(expanded) {
            val list=GridLayout(context).apply {
                orientation=GridLayout.HORIZONTAL;columnCount=2
            }
            val scroll=ScrollView(context)
            scroll.isVerticalScrollBarEnabled=false
            scroll.addView(list)
            val extent=(usableHeight-context.dp(140)).coerceAtLeast(context.dp(60))
            addView(scroll,-2,-2)
            fun item(name:String,icon:Int?=null,action:()->Unit):Button {
                val b=context.control(name,flat=icon!=null)
                b.textSize=if(icon==null)15f else 12f
                b.setPadding(context.dp(3),0,context.dp(3),0)
                if(icon!=null){
                    b.setCompoundDrawablesWithIntrinsicBounds(0,icon,0,0)
                    b.compoundDrawableTintList = ColorStateList(arrayOf(intArrayOf(-android.R.attr.state_enabled),intArrayOf()),
                        intArrayOf(0xffaab6ce.toInt(),ink))
                    b.compoundDrawablePadding=context.dp(2)
                    b.setPadding(context.dp(2),context.dp(5),context.dp(2),context.dp(3))
                }
                list.addView(b,GridLayout.LayoutParams().apply {width=context.dp(96);height=context.dp(56)
                    setGravity(Gravity.CENTER)
                    setMargins(context.dp(3),context.dp(3),context.dp(3),context.dp(3))})
                b.setOnClickListener { action(); schedule() }; return b
            }
            fun shortcut(id:Int,name:String) {
                val b=item(name,toolIcon(id).takeUnless {it==0}){ if(id !in 7..10){release();send(id,0)} else if(latch) setHeld(id,id !in held) else send(id,1).also { if(it) send(id,2) } }
                b.isEnabled=available; b.isSelected=id in held; buttons[id]=b
                if(id in 7..10) b.setOnTouchListener { _,e ->
                    if(latch) false else {
                        when(e.actionMasked){ MotionEvent.ACTION_DOWN -> setHeld(id,true)
                            MotionEvent.ACTION_UP,MotionEvent.ACTION_CANCEL -> setHeld(id,false) }
                        true
                    }
                }
            }
            if(!more && profile == 0) {
                shortcut(1,"Undo"); shortcut(2,"Redo")
                item("Mirror",R.drawable.tool_mirror){mirror()}; item("Pressure",R.drawable.tool_pressure){edit()}
                item("Wi-Fi",R.drawable.tool_wifi){wifi()}; item(context.getString(R.string.more),R.drawable.tool_more) {more=true;rebuild()}
                list.addView(TextView(context).apply {
                    text="Focus Clip Studio Paint or Krita for shortcuts."
                    textSize=13f; gravity=Gravity.CENTER; setTextColor(secondaryInk)
                }, GridLayout.LayoutParams().apply { columnSpec=GridLayout.spec(0,2); setGravity(Gravity.CENTER); width=context.dp(200);height=context.dp(62) })
            } else if(!more) {
                shortcut(1,"Undo"); shortcut(2,"Redo")
                if(profile==4) shortcut(11,"Pen")
                shortcut(3,"Brush"); shortcut(4,"Eraser")
                if(profile==4) {shortcut(12,"Pick color");shortcut(13,"Select")}
                shortcut(5,"Size −"); shortcut(6,"Size +")
                item(context.getString(R.string.more),R.drawable.tool_more) {more=true; rebuild()}
            } else {
                item("Back",R.drawable.tool_back){release();more=false;rebuild()}
                item("Mirror",R.drawable.tool_mirror){release();mirror()}; item("Pressure",R.drawable.tool_pressure){release();edit()}
                listOf("Space","Ctrl","Shift","Alt").forEachIndexed { i,n->shortcut(i+7,n) }
                item(if(latch) "Latch" else "Hold",if(latch) R.drawable.tool_lock else R.drawable.tool_hold){setOptions(right,!latch)}
                item("Stats",R.drawable.tool_stats){val next=!prefs.getBoolean("showStats",false);prefs.edit().putBoolean("showStats",next).apply();stats(next)}
                item("Side",R.drawable.tool_side){setOptions(!right,latch)}
                item("Wi-Fi",R.drawable.tool_wifi){release();wifi()}
            }
            scroll.layoutParams=scroll.layoutParams.apply {
                height=minOf(extent,context.dp(((list.childCount+1)/2)*62))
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
    fun setAvailable(value:Boolean, newProfile:Int) {
        if(profile!=newProfile){
            release()
            profile=newProfile
            available=value
            rebuild()
        }
        available=value
        if(!value) release()
        buttons.values.forEach {it.isEnabled=value}
    }
    override fun onDetachedFromWindow() { removeCallbacks(hideLater);release();super.onDetachedFromWindow() }
}
