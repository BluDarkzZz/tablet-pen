package dev.tabletusb.pen

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.View
import android.graphics.Color
import android.view.Gravity
import android.view.SurfaceHolder
import android.view.SurfaceView
import org.json.JSONObject
import android.widget.*
import android.widget.FrameLayout
import android.widget.LinearLayout
import java.util.concurrent.Executors
import java.io.File
import kotlin.math.roundToInt
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager

class PenActivity : Activity(), SurfaceHolder.Callback {
    private lateinit var pad: PenPad
    private lateinit var toolbar: DrawingToolbar
    private lateinit var transport: DrawingTransport
    private lateinit var root: FrameLayout
    private lateinit var picture: SurfaceView
    private val videoThread = Executors.newSingleThreadExecutor()
    private var video: VideoLink? = null
    private var resumed = false
    private var penStarted = false
    private val finishPause = Runnable { if (!resumed) closeSession() }
    private var surfaceReady = false
    private var generation = 0
    private val caps = MirrorCapabilities()
    private val mirrorPrefs by lazy { getSharedPreferences("mirror",MODE_PRIVATE) }
    private var choice = MirrorChoice()
    private var confirmed: MirrorChoice? = null
    private var monitorInfo: MonitorInfo? = null
    private var image: MirrorImage? = null
    private var rendered = false
    private var serial = 0
    private var requestedId = 0
    private var probeId = 0
    private var probeReply: ((Boolean,String)->Unit)? = null
    private var remaining = emptyList<MirrorOffer>()
    private var editor: AlertDialog? = null
    private var mirrorEditor: AlertDialog? = null
    private var insets = android.graphics.Rect()
    private var previousDisplay: TabletDisplay? = null

    private lateinit var card: LinearLayout
    private lateinit var backdrop: StudioBackdrop
    private lateinit var stateTitle: TextView
    private lateinit var stateHint: TextView
    private lateinit var stateAction: Button
    private var lastMetric = ""
    private var activeCodec = ""
    private var lastUiReport = 0L
    private var pausedPen = false
    private var remoteDraft = 0
    private var authFailed = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 27) setTurnScreenOn(true)
        else @Suppress("DEPRECATION") window.addFlags(WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val prefs = getSharedPreferences("drawing", MODE_PRIVATE)
        choice = MirrorChoice.load(mirrorPrefs.getString("choice",null))
        transport = DrawingTransport(applicationContext)
        pad = PenPad(this, transport, PressureCurve.decode(prefs.getString("pressure", null)), {
            if(::card.isInitialized){ connectionCard(); publish() }
        }) {
            toolbar.setAvailable(it,pad.profile)
        }
        pad.showStats=prefs.getBoolean("showStats",false)
        toolbar = DrawingToolbar(this,pad::shortcut,::wifiSettings,::mirrorSettings,::pressureSettings,::publish,
            ::touchSettings) { pad.showStats=it }
        root = FrameLayout(this).apply { setBackgroundColor(Color.BLACK) }
        picture = SurfaceView(this)
        root.addView(picture, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER))
        backdrop=StudioBackdrop(this)
        root.addView(backdrop,FrameLayout.LayoutParams(-1,-1))
        root.addView(pad, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER))
        picture.holder.addCallback(this)
        root.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ ->
            positionTools()
            val width = minOf(root.width - dp(32),dp(420))
            if (width > 0 && card.layoutParams.width != width)
                card.layoutParams = card.layoutParams.apply { this.width = width }
            displayChanged()
        }
        pad.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> enablePen() }
        root.addView(toolbar,FrameLayout.LayoutParams(-2,-2,Gravity.LEFT or Gravity.CENTER_VERTICAL))
        card=LinearLayout(this).apply {
            orientation=LinearLayout.VERTICAL; glassSurface(); gravity=Gravity.CENTER_HORIZONTAL
            setPadding(dp(30),dp(24),dp(30),dp(26))
            addView(TabletMark(context),LinearLayout.LayoutParams(dp(122),dp(85)).apply { bottomMargin=dp(14) })
        }
        fun cardText(size:Float,color:Int)=TextView(this).also {
            it.textSize=size;it.setTextColor(color);it.gravity=Gravity.CENTER
            card.addView(it,LinearLayout.LayoutParams(-1,-2).apply { bottomMargin=dp(8) })
        }
        stateTitle=cardText(24f,ink).apply { typeface=android.graphics.Typeface.DEFAULT_BOLD; letterSpacing=-.024f }
        stateHint=cardText(16f,0xff515d72.toInt()).apply { setLineSpacing(0f,1.1f) }
        stateAction=control(getString(R.string.setup)).apply { isSelected=true }
        card.addView(stateAction,LinearLayout.LayoutParams(-1,dp(48)).apply {topMargin=dp(10)})
        root.addView(card,FrameLayout.LayoutParams(minOf(resources.displayMetrics.widthPixels-dp(32),dp(420)),-2,Gravity.CENTER))
        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            isMotionEventSplittingEnabled = true
            addView(root, LinearLayout.LayoutParams(-1, 0, 1f))

        }
        if (Build.VERSION.SDK_INT >= 30) {
            window.setDecorFitsSystemWindows(false)
            container.setOnApplyWindowInsetsListener { v, wi ->
                val safe = wi.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
                insets.set(safe.left,safe.top,safe.right,safe.bottom)
                v.setPadding(safe.left,safe.top,safe.right,safe.bottom)
                wi
            }
        }
        setContentView(container)
        connectionCard()
        fullscreen()
    }

    override fun onResume() {
        super.onResume()
        resumed = true
        root.removeCallbacks(finishPause)
        if (!penStarted) { pad.connect(); penStarted = true }
        startVideo()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        // The tray launches this singleTop activity after restoring both USB tunnels.
        if (intent.getBooleanExtra("preferUsb",false) && !usbReady()) {
            closeSession()
            if (resumed) { pad.connect(); penStarted = true; startVideo() }
        }
    }

    private fun usbReady() = pad.penStatus.startsWith("USB") && video?.usbConnected == true

    private fun restartLinks() {
        toolbar.release()
        pad.cancelPen()
        stopVideo()
        pad.disconnect()
        pad.connect()
        startVideo()
    }

    private fun wifiSettings() {
        val dialog = AlertDialog.Builder(this).setTitle("Wi-Fi pairing")
            .setPositiveButton("Close", null)
        if (transport.paired) {
            dialog.setMessage("Open Tablet Pen on the paired PC on this Wi-Fi network. Choose Auto, USB only or Wi-Fi only under Device on Windows.")
            dialog.setNegativeButton("Forget PC") { _, _ -> transport.forget(); restartLinks() }
        } else {
            dialog.setMessage("Connect USB and choose Pair Wi-Fi over USB in the Windows companion.")
        }
        dialog.show().styleSheet()
    }

    private fun touchSettings() {
        pad.cancelPen()
        editor = showTouchSheet(this, pad.touchMode,
            pad.penStatus.endsWith("pen ready") && !pad.directAvailable, ::setTouchMode)
    }

    private fun setTouchMode(mode: TouchMode) {
        pad.touchMode = mode
        getSharedPreferences("drawing", MODE_PRIVATE).edit().putString("touchMode",mode.name).apply()
        toolbar.showMode(mode)
        publish()
    }

    override fun onPause() {
        resumed = false
        toolbar.release()
        pad.cancelPen()
        // A singleTop USB launch delivers pause → new intent → resume even when
        // the mirror never leaves the screen. End input immediately but let that
        // lifecycle round trip finish before disposing a working pair of sockets.
        if (usbReady()) root.postDelayed(finishPause,250) else closeSession()
        super.onPause()
    }

    private fun closeSession() {
        root.removeCallbacks(finishPause)
        if (video != null) stopVideo()
        if (penStarted) { pad.disconnect(); penStarted = false }
    }

    override fun onStop() {
        closeSession()
        super.onStop()
    }

    override fun onDestroy() {
        closeSession()
        picture.holder.removeCallback(this)
        videoThread.shutdown()
        super.onDestroy()
    }

    override fun surfaceCreated(holder: SurfaceHolder) {
        surfaceReady = true
        startVideo()
    }
    override fun surfaceDestroyed(holder: SurfaceHolder) {
        surfaceReady = false
        stopVideo()
    }
    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit

    private fun startVideo() {
        if (!resumed || !surfaceReady || video != null) return
        val current = ++generation
        fun ui(action: ()->Unit) = runOnUiThread { if (current == generation) action() }
        video = VideoLink(transport, picture.holder.surface, File(cacheDir, "mirror.log"), { monitor -> ui {
            monitorInfo = monitor; previousDisplay = null; lastMetric=""; confirmed=null; remoteDraft++
            image = null; rendered = false; pad.useView(0)
            mirrorEditor?.dismiss(); connectionCard()
            if (monitor != null) {
                if (!mirrorPrefs.contains("choice") && monitor.initialHeight == 720) choice = MirrorChoice(Resolution.HD)
                displayChanged()
            }
        } }, { next, ready -> ui {
            if (next.revision == requestedId) {
                image = next; rendered = ready
                if (!ready) { pad.useView(0); connectionCard() }
                fit(next)
                if (ready) {
                    confirmed = choice
                    mirrorPrefs.edit().putString("choice",choice.save()).apply()
                    enablePen(); connectionCard(); publish()
                }
            }
        } }, { id, ok, message -> ui {
            if (id == probeId) { val reply = probeReply; probeReply = null; reply?.invoke(ok,message) }
            else if (id == requestedId && !ok) {
                rendered=false; pad.useView(0); pad.videoStatus(message)
                if (remaining.isNotEmpty()) sendOffer(remaining)
                else {
                    val retry = confirmed?.takeIf { it != choice } ?: when {
                        choice.codec != CodecPreference.Auto -> choice.copy(codec=CodecPreference.Auto)
                        else -> MirrorChoice(Resolution.HD, fps=30)
                    }
                    root.postDelayed({ if (current == generation && requestedId == id) request(retry) },1500)
                }
            }
        } }, { cmd -> ui { remote(cmd) } }, { text -> ui {
            pad.videoStatus(text)
            if(text.contains("FPS")) {
                lastMetric=text
                val now=android.os.SystemClock.elapsedRealtime()
                if(now-lastUiReport>=1500){lastUiReport=now;publish()}
            } else if(text.contains("verify")) {authFailed=true;connectionCard()}
        } })
        videoThread.execute(video!!)
    }

    private fun stopVideo() {
        generation++
        monitorInfo=null; image=null; rendered=false; previousDisplay=null; editor?.dismiss(); pad.useView(0)
        video?.close()
        video = null
    }

    @Suppress("DEPRECATION")
    private fun tabletDisplay(): TabletDisplay {
        val display = windowManager.defaultDisplay
        val screen = android.graphics.Point().also { display.getRealSize(it) }
        val mode = display.mode
        val maxHz = display.supportedModes.filter { it.physicalWidth == mode.physicalWidth && it.physicalHeight == mode.physicalHeight }
            .maxOfOrNull { it.refreshRate } ?: display.refreshRate
        return TabletDisplay(PixelSize(screen.x,screen.y),resources.displayMetrics.densityDpi,
            (display.refreshRate*1000).roundToInt(),display.rotation,insets.left,insets.top,insets.right,insets.bottom,
            PixelSize(root.width,root.height),(maxHz*1000).roundToInt())
    }
    private fun displayChanged() {
        if (root.width < 2 || root.height < 2 || monitorInfo == null) return
        val display = tabletDisplay()
        positionTools()
        // Modern negotiation uses supported display modes. A touch can temporarily
        // raise the panel refresh without changing either the view or the FPS target.
        val previous = previousDisplay
        if (display == previous || (monitorInfo?.codecs == true && previous?.copy(hzMilli=display.hzMilli) == display)) return
        if (editor?.isShowing == true && previousDisplay?.let {
            it.screen == display.screen && it.rotation == display.rotation && it.density == display.density
        } == true) return
        previousDisplay = display
        mirrorEditor?.dismiss(); request(choice)
    }
    private fun request(next: MirrorChoice) {
        val monitor = monitorInfo ?: return
        val display = tabletDisplay()
        val offers = runCatching { caps.offers(next,monitor,display) }.getOrElse {
            runCatching { caps.offers(next.copy(codec=CodecPreference.Auto),monitor,display) }.getOrElse {
                runCatching { caps.offers(MirrorChoice(Resolution.HD, fps=30),monitor,display) }.getOrElse { err ->
                    pad.videoStatus(err.message ?: "Unsupported video mode"); return
                }
            }
        }
        sendOffer(offers)
    }
    @Suppress("DEPRECATION")
    private fun preferRefresh(fps: Int) {
        val display = windowManager.defaultDisplay
        val active = display.mode
        val preferred = display.supportedModes.filter {
            it.physicalWidth == active.physicalWidth && it.physicalHeight == active.physicalHeight && it.refreshRate >= fps-0.5f
        }.minByOrNull { it.refreshRate }
        val attributes = window.attributes
        if (attributes.preferredDisplayModeId != (preferred?.modeId ?: 0) || attributes.preferredRefreshRate != fps.toFloat()) {
            attributes.preferredDisplayModeId = preferred?.modeId ?: 0
            attributes.preferredRefreshRate = fps.toFloat()
            window.attributes = attributes
        }
        val surface = picture.holder.surface
        if (surface.isValid && Build.VERSION.SDK_INT >= 31)
            surface.setFrameRate(fps.toFloat(),android.view.Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE,
                android.view.Surface.CHANGE_FRAME_RATE_ALWAYS)
        else if (surface.isValid && Build.VERSION.SDK_INT >= 30)
            surface.setFrameRate(fps.toFloat(),android.view.Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE)
    }
    private fun sendOffer(offers: List<MirrorOffer>) {
        val offer = offers.first()
        activeCodec=offer.codec.name
        preferRefresh(offer.choice.fps)
        remaining = offers.drop(1)
        choice=offer.choice; requestedId=++serial; rendered=false; image=null
        pad.useView(0); pad.videoStatus("Configuring ${offer.codec.label}")
        connectionCard(); publish(); video?.request(requestedId,offer,false)
    }
    private fun probe(offers: List<MirrorOffer>, callback: (Boolean,String)->Unit) {
        val offer = offers.first()
        probeId=++serial
        probeReply={ ok,message ->
            if (ok) callback(true,"${offer.codec.label} · ${offer.size.w} × ${offer.size.h} · ${offer.choice.fps} FPS")
            else {
                val rest = offers.dropWhile { it.codec == offer.codec && it.size == offer.size }
                if (rest.isEmpty()) callback(false,message) else probe(rest,callback)
            }
        }
        video?.request(probeId,offer,true)
    }
    private fun mirrorSettings() {
        pad.cancelPen()
        val monitor = monitorInfo
        if (monitor == null) {
            AlertDialog.Builder(this).setTitle("Mirror settings").setMessage("Connect the mirror to check available resolutions.")
                .setPositiveButton("Close",null).show(); return
        }
        remoteDraft++
        editor = showMirrorEditor(this,choice,monitor,tabletDisplay(),caps,picture,image?.crop,::probe,::request)
        mirrorEditor = editor
    }
    private fun positionTools() {
        if(!::toolbar.isInitialized || root.height<1)return
        toolbar.configure(root.height>root.width,root.height,(root.height+pad.height)/2)
    }
    private fun connectionCard() {
        val ready=rendered && pad.viewId!=0 && pad.penStatus.endsWith("pen ready")
        card.visibility=if(ready && !pausedPen) View.GONE else View.VISIBLE
        backdrop.visibility=if(rendered) View.GONE else View.VISIBLE
        if(ready) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if(card.visibility==View.GONE) {authFailed=false;return}
        val debugOff=!transport.paired && android.provider.Settings.Global.getInt(contentResolver,android.provider.Settings.Global.ADB_ENABLED,1)==0
        stateTitle.text=when {
            pausedPen && ready -> getString(R.string.paused)
            authFailed -> getString(R.string.wifi_error)
            debugOff -> getString(R.string.debug_off)
            monitorInfo!=null -> getString(R.string.connecting)
            pad.penStatus.endsWith("pen ready") -> "Waiting for the mirror"
            else -> getString(R.string.wait_tablet)
        }
        stateHint.text=when {
            pausedPen && ready -> "Resume pen from the Windows tray."
            authFailed -> "Pair again over USB from Device on the PC."
            monitorInfo!=null -> "Your drawing surface will appear here."
            pad.penStatus.endsWith("pen ready") -> "Your pen is connected. Check the display settings on Windows."
            transport.paired -> getString(R.string.wifi_hint)
            else -> getString(R.string.usb_hint)
        }
        stateAction.visibility=if(pausedPen && ready || monitorInfo!=null) View.GONE else View.VISIBLE
        stateAction.text=if(debugOff) "Developer options" else if(pad.penStatus.endsWith("pen ready")) getString(R.string.retry) else getString(R.string.setup)
        stateAction.setOnClickListener {
            if(debugOff) runCatching {startActivity(Intent(android.provider.Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS))}
                .onFailure { wifiSettings() }
            else if(pad.penStatus.endsWith("pen ready")) restartLinks() else
                AlertDialog.Builder(this).setTitle(R.string.setup).setMessage(
                    "On Windows, open Tablet Pen. Connect and unlock this tablet, enable USB debugging, and allow this PC. For Wi-Fi, pair once over USB and open both apps on the same network.")
                    .setPositiveButton("Close",null).show().styleSheet()
        }
    }
    private fun pressureSettings() {
        pad.cancelPen();remoteDraft++
        editor=showPressureEditor(this,pad.curve,::setCurve)
    }
    private fun setCurve(next:PressureCurve) {
        pad.cancelPen();pad.curve=next
        getSharedPreferences("drawing",MODE_PRIVATE).edit().putString("pressure",next.encode()).apply()
        publish()
    }
    private fun publish() {
        val current=confirmed ?: return
        val frame=image ?: return
        val model=Build.MODEL.take(60)
        video?.publish(JSONObject().put("kind","state").put("model",model).put("view",frame.id)
            .put("ready",rendered && pad.viewId==frame.id).put("choice",current.save()).put("curve",pad.curve.encode())
            .put("right",toolbar.right).put("latch",toolbar.latch).put("codec",activeCodec).put("width",frame.encoded.w)
            .put("height",frame.encoded.h).put("bitrate",frame.bitrate).put("metric",lastMetric.take(120))
            .put("touch",pad.touchMode.label).put("pen",pad.penStatus.take(80)))
    }
    private fun remote(cmd:JSONObject) {
        val op=cmd.optString("op")
        if(op=="pause") {pausedPen=cmd.optBoolean("value");pad.paused=pausedPen;toolbar.setAvailable(pad.canShortcut,pad.profile);connectionCard();return}
        if(op=="retry"){request(choice);return}
        val id=cmd.optInt("id")
        fun reply(ok:Boolean,message:String) {
            video?.publish(JSONObject().put("kind","reply").put("id",id).put("ok",ok).put("message",message.take(180)))
        }
        val current=confirmed
        if(editor?.isShowing==true || current==null || !rendered || cmd.optInt("view")!=image?.id) {
            reply(false,"The tablet view changed or its editor is open. Try again.");return
        }
        when(op) {
            "touch" -> {
                val mode = TouchMode.entries.firstOrNull { it.label == cmd.optString("mode") }
                if (mode == null || pad.touchMode.label != cmd.optString("base") ||
                    mode == TouchMode.Direct && !pad.directAvailable) {
                    reply(false,"Check the current touch setting and connection.")
                    return
                }
                setTouchMode(mode)
                reply(true,"Touch controls saved.")
            }
            "probe","apply" -> {
                val raw=cmd.optString("choice")
                val next=MirrorChoice.load(raw)
                if(next.save()!=raw || current.save()!=cmd.optString("base")) {reply(false,"Profile changed. Review your edits.");return}
                val epoch=++remoteDraft
                val offers=runCatching {caps.offers(next,monitorInfo ?: return,tabletDisplay())}.getOrElse {reply(false,it.message ?: "Unsupported mode");return}
                probe(offers){ok,message ->
                    if(epoch!=remoteDraft || cmd.optInt("view")!=image?.id || editor?.isShowing==true){reply(false,"Review the current tablet settings.")}
                    else {reply(ok,message);if(ok && op=="apply") request(next)}
                }
            }
            "curve" -> {
                val raw=cmd.optString("curve");val next=PressureCurve.decode(raw)
                if(next.encode()!=raw || pad.curve.encode()!=cmd.optString("base")){reply(false,"Pressure curve changed. Review the values.");return}
                setCurve(next);reply(true,"Pressure curve saved.")
            }
            "rail" -> { if(cmd.optString("base")!="${toolbar.right},${toolbar.latch}"){reply(false,"Toolbar settings changed.");return}
                toolbar.setOptions(cmd.getBoolean("right"),cmd.getBoolean("latch"));reply(true,"Toolbar saved.") }
        }
    }
    private fun viewSize(next: MirrorImage) = fitInside(PixelSize(next.crop.w,next.crop.h),PixelSize(root.width,root.height))
    private fun enablePen() {
        val next = image ?: return
        if (!rendered || next.revision != requestedId || root.width < 2 || root.height < 2) return
        val size = viewSize(next)
        positionTools()
        if (pad.width == size.w && pad.height == size.h && picture.width == size.w && picture.height == size.h && pad.viewId != next.id) {
            pad.useView(next.id); connectionCard(); publish()
            val at = IntArray(2).also { pad.getLocationOnScreen(it) }
            android.util.Log.i("TabletVideo","Aligned view ${next.id} ${next.mode} tablet ${at[0]},${at[1]},${pad.width},${pad.height} source ${next.crop.x},${next.crop.y},${next.crop.w},${next.crop.h} encoded ${next.encoded.w}x${next.encoded.h}")
        }
    }
    private fun fit(next: MirrorImage) {
        if (root.width < 2 || root.height < 2) return
        val (w,h) = viewSize(next)
        if (pad.layoutParams.width == w && pad.layoutParams.height == h) return
        pad.cancelPen()
        // Identical integer bounds make the first and last image pixels the pen endpoints.
        picture.layoutParams = FrameLayout.LayoutParams(w, h, Gravity.CENTER)
        pad.layoutParams = FrameLayout.LayoutParams(w, h, Gravity.CENTER)
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            fullscreen()
            if (::root.isInitialized) root.post { if (hasWindowFocus()) displayChanged() }
        } else if (::toolbar.isInitialized) {
            pad.cancelPen()
            toolbar.release()
        }
    }

    @Suppress("DEPRECATION")
    private fun fullscreen() {
        if (Build.VERSION.SDK_INT >= 30) {
            window.insetsController?.let {
                it.systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                it.hide(WindowInsets.Type.systemBars())
            }
        } else {
            window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_FULLSCREEN or
                View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
        }
    }
}
