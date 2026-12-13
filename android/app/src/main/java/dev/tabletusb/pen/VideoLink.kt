package dev.tabletusb.pen

import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.Surface
import java.io.BufferedInputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.IOException
import java.io.File
import java.net.Socket
import java.nio.ByteBuffer
import java.util.Locale
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.Executors
import kotlin.math.roundToInt

private fun videoHello(version: Int) = byteArrayOf(84, 86, 73, 68, 0, version.toByte(), 0, 0)
private const val MAX_FRAME = 4 * 1024 * 1024
private const val MAX_AGE_MS = 150
internal class VideoBacklog : IOException("Video is behind")

// Once a reference frame is skipped, resume at a fresh IDR. Leave codec selection to capability negotiation.
internal class FrameRecovery {
    private var waitingSince: Long? = null
    fun skipUntilKeyframe(nowMs: Long) {
        if (waitingSince == null) waitingSince = nowMs
    }
    fun accept(ageMs: Long, nowMs: Long, key: Boolean): Boolean {
        if (ageMs in -15L..MAX_AGE_MS.toLong() && (waitingSince == null || key)) {
            waitingSince = null
            return true
        }
        val since = waitingSince ?: nowMs.also { waitingSince = it }
        if (nowMs - since >= 2200) throw VideoBacklog()
        return false
    }
}

internal class VideoLink(
    private val transport: DrawingTransport,
    private val surface: Surface,
    private val logFile: File,
    private val monitor: (MonitorInfo?) -> Unit,
    private val geometry: (MirrorImage, Boolean) -> Unit,
    private val answer: (Int, Boolean, String) -> Unit,
    private val command: (org.json.JSONObject) -> Unit,
    private val report: (String) -> Unit
) : Runnable, AutoCloseable {
    @Volatile private var running = true
    @Volatile var usbConnected = false
        private set
    private var socket: java.io.Closeable? = null
    @Volatile private var commands: DataOutputStream? = null
    @Volatile private var requested: Pair<Int,MirrorOffer>? = null
    private val writer = Executors.newSingleThreadExecutor()

    @Volatile private var studio = false
    fun publish(json: org.json.JSONObject) {
        val output=commands ?: return
        if(!studio || !running) return
        val bytes=json.toString().toByteArray(Charsets.UTF_8)
        if(bytes.size !in 2..4096)return
        writer.execute {
            if(commands !== output || !running)return@execute
            try { output.write(ByteBuffer.allocate(5+bytes.size).put('S'.code.toByte()).putInt(bytes.size).put(bytes).array()) }
            catch (_:IOException){ synchronized(this){ if(commands === output) socket?.close() } }
        }
    }
    @Synchronized fun request(id: Int, offer: MirrorOffer, probe: Boolean) {
        if (!running) return
        val output = commands ?: return
        if (!probe) requested = id to offer
        writer.execute {
            if (!running || commands !== output) return@execute
            try {
                val packet = ByteBuffer.allocate(1+offer.fields.size*4).put(if (probe) 'P'.code.toByte() else 'R'.code.toByte())
                offer.fields.forEachIndexed { i,v -> packet.putInt(if (i == 0) id else v) }
                output.write(packet.array())
            } catch (_: IOException) { synchronized(this) { if (commands === output) socket?.close() } }
        }
    }

    @Synchronized private fun log(message: String) {
        Log.i("TabletVideo", message)
        try {
            if (logFile.length() > 24576) logFile.writeText("")
            logFile.appendText("${System.currentTimeMillis()} $message\n")
        } catch (_: IOException) { }
    }

    override fun run() {
        var wifiNext = false
        while (running && surface.isValid) {
            val wifi = wifiNext && transport.paired
            wifiNext = !wifi
            try {
                for (version in listOf(4,3,2)) {
                  transport.open(39872, wifi) { raw ->
                    synchronized(this) {
                        if (!running) throw IOException("Mirror stopped")
                        socket = raw
                    }
                }.use { peer ->
                    peer.receiveBufferSize = 128 * 1024
                    peer.soTimeout = 7000
                    if (peer is javax.net.ssl.SSLSocket) log("Wi-Fi mirror authenticated")
                    val hello = videoHello(version)
                    peer.getOutputStream().write(hello)
                    val echo = ByteArray(8)
                    try { DataInputStream(peer.getInputStream()).readFully(echo) }
                    catch (e: IOException) { if (version >= 3 && running) return@use else throw e }
                    check(echo.contentEquals(hello)) { "Video protocol mismatch" }
                    usbConnected = !wifi
                    wifiNext = wifi
                    receive(peer, version)
                }
                  if (!running || commands != null) break
                }
            } catch (e: Exception) {
                if (running) {
                    log("Mirror: ${e.message ?: e.javaClass.simpleName}")
                    report(if (e is javax.net.ssl.SSLHandshakeException) "Could not verify Wi-Fi pairing" else if (transport.paired) "Mirror waiting · USB or paired Wi-Fi" else "Mirror waiting · connect USB")
                }
            } finally {
                usbConnected = false
                synchronized(this) { socket = null; commands = null; requested = null }
                monitor(null)
            }
            if (running) Thread.sleep(450)
        }
    }

    private fun receive(peer: Socket, version: Int) {
        val output = peer.getOutputStream()
        val input = DataInputStream(BufferedInputStream(peer.getInputStream(), 32768))
        var bestRtt = Long.MAX_VALUE
        var offsetUs = 0L
        repeat(3) {
            val start = System.nanoTime() / 1000
            output.write('T'.code)
            val hostUs = input.readLong() * 1000
            val end = System.nanoTime() / 1000
            if (end - start < bestRtt) {
                bestRtt = end - start
                offsetUs = start + bestRtt / 2 - hostUs
            }
        }
        val desktopW = input.readInt()
        val desktopH = input.readInt()
        val hz = input.readInt()
        val initialHeight = input.readInt()
        require(desktopW in 2..65536 && desktopH in 2..65536 && hz in 1..2000)
        studio = version >= 4
        commands = DataOutputStream(output)
        monitor(MonitorInfo(PixelSize(desktopW,desktopH),hz,initialHeight,version >= 3))
        log("Desktop ${desktopW}x${desktopH} at $hz Hz, TVID v$version, clock RTT ${bestRtt} us")
        report("Starting mirror")
        peer.soTimeout = 30000 // The PC can try more than one hardware encoder at startup.
        var decoder: SurfaceDecoder? = null
        var gotKey = false
        var startupUntilNs = 0L
        var recovery = FrameRecovery()
        val wireless = peer is javax.net.ssl.SSLSocket
        var payload = ByteArray(64 * 1024)
        var nextStats = 0L
        var image: MirrorImage? = null
        try {
            while (running) {
                val type = input.readUnsignedByte()
                val hostMs = input.readLong()
                val size = input.readInt()
                require(type in 0..(if(studio) 7 else 6) && size in 1..MAX_FRAME)
                if (size > payload.size) payload = ByteArray(size)
                input.readFully(payload, 0, size)
                val receiveUs = System.nanoTime()/1000
                if (type == 7) {
                    require(size<=4096)
                    command(org.json.JSONObject(String(payload,0,size,Charsets.UTF_8)))
                    continue
                }
                if (type >= 4) {
                    val message = if (type == 4) "PC encoder ready" else String(payload,0,size,Charsets.UTF_8)
                    answer(hostMs.toInt(),type == 4,message)
                    continue
                }
                val pending = requested ?: continue
                if (type == 3) {
                    if (hostMs.toInt() != pending.first) continue
                    require(size == 13*4)
                    val b = ByteBuffer.wrap(payload,0,size)
                    val next = MirrorImage(pending.first,b.int,PixelSize(b.int,b.int),PixelBox(b.int,b.int,b.int,b.int),
                        PixelSize(b.int,b.int),b.int,b.int,Framing.entries[b.int])
                    require(b.int == pending.second.codec.tag && next.id in 1..65535 && next.desktop == PixelSize(desktopW,desktopH) &&
                        next.encoded == pending.second.size && next.crop.x >= 0 && next.crop.y >= 0 && next.crop.w >= 2 && next.crop.h >= 2 &&
                        next.crop.x.toLong()+next.crop.w <= desktopW && next.crop.y.toLong()+next.crop.h <= desktopH)
                    decoder?.close(); decoder = null
                    image = next; gotKey = false
                    geometry(next,false)
                    log("View ${next.id} ${next.mode} crop ${next.crop}, ${pending.second.codec} ${next.encoded.w}x${next.encoded.h} at ${next.fps} FPS, ${next.bitrate} bps")
                    continue
                }
                val current = image ?: continue
                if (current.revision != pending.first) continue
                if (type == 0) {
                    decoder?.close()
                    decoder = null
                    val config = ByteBuffer.wrap(payload, 0, size)
                    require(config.remaining() > 4)
                    val typeCodec = pending.second.codec
                    val split = if (typeCodec == VideoCodec.HEVC) size else config.int.also { require(it in 1 until config.remaining()) }
                    val sps = ByteArray(split).also { config.get(it) }
                    val pps = ByteArray(config.remaining()).also { config.get(it) }
                    decoder = try { SurfaceDecoder(surface, current, typeCodec, sps, pps, pending.second.decoder,version >= 3,
                        { geometry(current,true) }, report, ::log) } catch (e: Exception) {
                        decoder = null; image = null
                        val reason = "${pending.second.decoder} failed to start: ${e.message}"
                        log(reason); answer(current.revision,false,reason); continue
                    }
                    gotKey = false
                    recovery = FrameRecovery()
                    startupUntilNs = System.nanoTime() + 1_000_000_000L
                    peer.soTimeout = 6000
                    continue
                }
                val codec = decoder ?: throw IOException("Missing decoder configuration")
                val captureUs = hostMs * 1000 + offsetUs
                val age = (System.nanoTime() / 1000 - captureUs) / 1000
                val now = System.nanoTime()
                if (now > nextStats) {
                    log("Receive age ${age} ms, type $type, reference frame accepted $gotKey")
                    nextStats = now + 10_000_000_000L
                }
                // Decoder startup can outlast the first IDR. Prime its references, drop
                // stale output, and allow one second to catch up before resetting transport.
                if (now > startupUntilNs) {
                    try {
                        if (!recovery.accept(age, now / 1_000_000, type == 1)) continue
                    } catch (late: VideoBacklog) {
                        if (!wireless) throw IOException("USB stream behind. Retrying the same video profile.")
                        // Drain the old stream while the PC reconfigures the encoder.
                        // Keep the authenticated sockets and requested profile intact.
                        val reduced = pending.second.reduceWirelessRate() ?: throw late
                        log("Wi-Fi video behind. Retrying view ${current.id} at lower bitrate.")
                        image = null
                        geometry(current, false)
                        synchronized(this) {
                            if (requested === pending) request(current.revision, reduced, false)
                        }
                        continue
                    }
                } else if (age < -15) continue
                if (!gotKey && type != 1) continue
                val prefix = if (version >= 3) 12 else 0
                require(size > prefix)
                val meta = ByteBuffer.wrap(payload,0,prefix)
                val sentUs = if (version >= 3) meta.long*1000+offsetUs else receiveUs
                val sequence = if (version >= 3) meta.int else 0
                val queued = runCatching { codec.put(payload,prefix,size-prefix,captureUs,type == 1,sentUs,receiveUs,sequence) }
                if (queued.getOrDefault(false) == false) {
                    // A full input queue can clear while we wait for the next independently decodable frame.
                    if (queued.isSuccess) {
                        startupUntilNs = 0L
                        recovery.skipUntilKeyframe(now / 1_000_000)
                        log("Decoder busy. Waiting for the next keyframe.")
                        continue
                    }
                    image = null
                    val reason = queued.exceptionOrNull()?.message ?: "Refreshing decoder backlog"
                    log(reason); answer(current.revision,false,reason)
                    continue
                }
                gotKey = true
            }
        } finally { decoder?.close() }
    }

    @Synchronized override fun close() {
        running = false
        socket?.close()
        writer.shutdownNow()
    }
}

private class SurfaceDecoder(surface: Surface, private val image: MirrorImage, private val type: VideoCodec,
    sps: ByteArray, pps: ByteArray, decoderName: String, private val benchmark: Boolean,
    firstRendered: () -> Unit,
    private val report: (String) -> Unit, private val log: (String) -> Unit) : AutoCloseable {
    private val live = AtomicBoolean(true)
    @Volatile private var failure: Exception? = null
    @Volatile private var lastOutputNs = System.nanoTime()
    @Volatile private var priming = true
    @Volatile private var meanHandoffMs = 0.0
    private val codec: MediaCodec
    private val drain: Thread
    private data class Transit(val sent: Long, val received: Long)
    private val arrivals = android.util.LruCache<Long,Transit>(512)
    private val missed = java.util.concurrent.atomic.AtomicInteger()
    private val renderedFrames = java.util.concurrent.atomic.AtomicInteger()
    private var previousSequence = 0

    init {
        fun open(lowLatency: Boolean): MediaCodec {
            val decoder = MediaCodec.createByCodecName(decoderName)
            try {
                val format = MediaFormat.createVideoFormat(type.mime, image.encoded.w, image.encoded.h)
                format.setByteBuffer("csd-0", ByteBuffer.wrap(sps))
                if (pps.isNotEmpty()) format.setByteBuffer("csd-1", ByteBuffer.wrap(pps))
                format.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, MAX_FRAME)
                format.setInteger(MediaFormat.KEY_PRIORITY,0)
                if (benchmark) {
                    format.setInteger(MediaFormat.KEY_COLOR_STANDARD,MediaFormat.COLOR_STANDARD_BT709)
                    format.setInteger(MediaFormat.KEY_COLOR_RANGE,MediaFormat.COLOR_RANGE_LIMITED)
                    format.setInteger(MediaFormat.KEY_COLOR_TRANSFER,MediaFormat.COLOR_TRANSFER_SDR_VIDEO)
                }
                if (lowLatency && Build.VERSION.SDK_INT >= 30 &&
                    decoder.codecInfo.getCapabilitiesForType(type.mime)
                        .isFeatureSupported(MediaCodecInfo.CodecCapabilities.FEATURE_LowLatency))
                    format.setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
                if (lowLatency && Build.VERSION.SDK_INT >= 31) {
                    for (key in listOf("vendor.mtk.vdec.lowlatency.enable","vendor.qti-ext-dec-low-latency.enable"))
                        if (key in decoder.supportedVendorParameters) format.setInteger(key,1)
                }
                decoder.configure(format, surface, null, 0)
                decoder.start()
                decoder.setVideoScalingMode(MediaCodec.VIDEO_SCALING_MODE_SCALE_TO_FIT)
                return decoder
            } catch (e: Exception) {
                decoder.release()
                throw e
            }
        }
        codec = try { open(true) } catch (e: RuntimeException) { open(false) }
        log("Configured ${codec.name}")
        var startNs = 0L
        var frames = 0
        var lastLogNs = 0L
        codec.setOnFrameRenderedListener({ _, ptsUs, renderNs ->
            if (live.get() && ptsUs > 0 && renderNs > 0) {
                renderedFrames.incrementAndGet()
                if (startNs == 0L) { startNs = renderNs; firstRendered() }
                else {
                    frames++
                    val interval = renderNs - startNs
                    if (interval >= 500_000_000L) {
                        val fps = frames * 1e9 / interval
                        val message = String.format(Locale.ROOT, "%s · %d FPS · ~%.0f ms capture to surface", type.label, fps.roundToInt(), meanHandoffMs)
                        report(message)
                        if (renderNs - lastLogNs >= 10_000_000_000L) {
                            log("${codec.name}: $message")
                            lastLogNs = renderNs
                        }
                        startNs = renderNs
                        frames = 0
                    }
                }
            }
        }, Handler(Looper.getMainLooper()))
        drain = Thread(::drainOutput, "mirror-surface").also { it.start() }
    }

    fun put(bytes: ByteArray, offset: Int, size: Int, ptsUs: Long, key: Boolean, sentUs: Long, receivedUs: Long, sequence: Int): Boolean {
        failure?.let { throw it }
        if (System.nanoTime() - lastOutputNs > 3_000_000_000L)
            throw IOException("No decoder output for three seconds")
        val index = codec.dequeueInputBuffer(if (priming) 180_000 else 40_000)
        if (index < 0) return false
        val buffer = codec.getInputBuffer(index) ?: throw IOException("Missing decoder input buffer")
        buffer.clear()
        require(size <= buffer.capacity()) { "Encoded frame exceeds decoder input buffer" }
        buffer.put(bytes, offset, size)
        if (benchmark) {
            arrivals.put(ptsUs,Transit(sentUs,receivedUs))
            if (previousSequence != 0 && sequence > previousSequence) missed.addAndGet(sequence-previousSequence-1)
            previousSequence = sequence
        }
        codec.queueInputBuffer(index, 0, size, ptsUs, if (key) MediaCodec.BUFFER_FLAG_KEY_FRAME else 0)
        return true
    }

    private fun drainOutput() {
        val info = MediaCodec.BufferInfo()
        var lateSinceNs = 0L
        var seenOutput = false
        var start = System.nanoTime()
        var frames = 0
        var hostUs = 0L; var linkUs = 0L; var decodeUs = 0L
        var stale = 0
        try {
            while (live.get()) {
                val i = codec.dequeueOutputBuffer(info, 10000)
                if (i >= 0) {
                    val releaseNs = System.nanoTime()
                    lastOutputNs = releaseNs
                    val ageUs = releaseNs / 1000 - info.presentationTimeUs
                    if (!seenOutput) {
                        priming = false
                        log("First codec output, age ${ageUs / 1000} ms")
                        seenOutput = true
                    }
                    val fresh = ageUs < MAX_AGE_MS * 1000L
                    val arrival = if (benchmark) arrivals.remove(info.presentationTimeUs) else null
                    if (arrival != null) {
                        if (fresh) {
                            frames++
                            hostUs += arrival.sent - info.presentationTimeUs
                            linkUs += arrival.received - arrival.sent
                            decodeUs += releaseNs/1000 - arrival.received
                        } else stale++
                        if (frames > 0 && releaseNs-start >= 2_000_000_000L) {
                            val divisor = frames*1000.0
                            val rendered = renderedFrames.getAndSet(0)
                            val interval = releaseNs-start
                            log(String.format(Locale.ROOT,"Bench view=%d codec=%s size=%dx%d target=%d frames=%d fps=%.1f hostMs=%.1f linkMs=%.1f decodeMs=%.1f surfaceMs=%.1f dropped=%d rendered=%d windowMs=%d",
                                image.id,type.name,image.encoded.w,image.encoded.h,image.fps,frames,rendered*1e9/interval,
                                hostUs/divisor,linkUs/divisor,decodeUs/divisor,(hostUs+linkUs+decodeUs)/divisor,stale+missed.getAndSet(0),rendered,interval/1_000_000))
                            start=releaseNs; frames=0; hostUs=0; linkUs=0; decodeUs=0; stale=0
                        }
                    }
                    if (fresh) {
                        // Some codecs echo the requested surface timestamp in their rendered
                        // callback. Measure latency at the actual handoff and use callbacks for FPS.
                        val ms = (ageUs / 1000.0).coerceAtLeast(0.0)
                        meanHandoffMs = if (meanHandoffMs == 0.0) ms else 0.9 * meanHandoffMs + 0.1 * ms
                        codec.releaseOutputBuffer(i, releaseNs)
                    } else codec.releaseOutputBuffer(i, false)
                    if (fresh) lateSinceNs = 0L
                    else if (lateSinceNs == 0L) lateSinceNs = System.nanoTime()
                    else if (System.nanoTime() - lateSinceNs > 500_000_000L) {
                        throw IOException("Decoder remained behind the live frame")
                    }
                }
            }
        } catch (e: Exception) { failure = e }
    }

    override fun close() {
        live.set(false)
        drain.join()
        try { codec.stop() } finally { codec.release() }
    }
}
