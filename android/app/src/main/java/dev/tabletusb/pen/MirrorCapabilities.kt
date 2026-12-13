package dev.tabletusb.pen

import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.os.Build

internal data class TabletDisplay(val screen: PixelSize, val density: Int, val hzMilli: Int, val rotation: Int,
    val left: Int, val top: Int, val right: Int, val bottom: Int, val view: PixelSize, val maxHzMilli: Int)
internal data class MonitorInfo(val size: PixelSize, val hz: Int, val initialHeight: Int, val codecs: Boolean)
internal data class MirrorOffer(val choice: MirrorChoice, val codec: VideoCodec, val decoder: String, val size: PixelSize, val fields: IntArray)

// Lower only the wire bitrate for this connection. Leave the saved quality, FPS,
// codec and view geometry alone, including on return to USB.
internal fun MirrorOffer.reduceWirelessRate(): MirrorOffer? {
    if (fields.size != 30 || fields[27] <= 0) return null
    return copy(fields = fields.copyOf().apply { this[27]-- })
}
internal data class MirrorImage(val revision: Int, val id: Int, val desktop: PixelSize, val crop: PixelBox,
    val encoded: PixelSize, val fps: Int, val bitrate: Int, val mode: Framing)

internal class MirrorCapabilities {
    private data class Decoder(val codec: VideoCodec, val name: String, val hardware: Boolean, val caps: MediaCodecInfo.CodecCapabilities)
    private val decoders by lazy {
        val infos = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filter {
            !it.isEncoder && (Build.VERSION.SDK_INT < 29 || !it.isAlias)
        }
        VideoCodec.entries.flatMap { type ->
            infos.filter { type.mime in it.supportedTypes }.mapNotNull { info -> runCatching {
                Decoder(type,info.name, if (Build.VERSION.SDK_INT >= 29) info.isHardwareAccelerated else
                    !(info.name.startsWith("OMX.google.") || info.name.startsWith("c2.android.")), info.getCapabilitiesForType(type.mime))
            }.getOrNull() }.sortedByDescending { it.hardware }
        }
    }

    fun offers(choice: MirrorChoice, monitor: MonitorInfo, display: TabletDisplay): List<MirrorOffer> {
        require(choice.fps in listOf(30,60,90,120) && choice.fps <= monitor.hz+1 &&
            choice.fps*1000 <= (if (monitor.codecs) display.maxHzMilli else display.hzMilli)+1000) { "Frame rate exceeds the display refresh rate." }
        val crop = choice.crop(monitor.size,display.view)
        val offers = mutableListOf<MirrorOffer>()
        for (decoder in decoders) {
            if (decoder.codec == VideoCodec.HEVC && (!monitor.codecs || !decoder.hardware || choice.codec == CodecPreference.AVC)) continue
            if (monitor.codecs && decoder.codec == VideoCodec.AVC && choice.codec == CodecPreference.HEVC) continue
            val caps = decoder.caps.videoCapabilities ?: continue
            val size = choice.streamSize(crop,display.view,caps.widthAlignment,caps.heightAlignment)
            if (!caps.isSizeSupported(size.w,size.h) || !caps.areSizeAndRateSupported(size.w,size.h,choice.fps.toDouble())) continue
            val lowLatency = Build.VERSION.SDK_INT >= 30 && decoder.caps.isFeatureSupported(MediaCodecInfo.CodecCapabilities.FEATURE_LowLatency)
            val fields = intArrayOf(0,display.screen.w,display.screen.h,display.density,display.hzMilli,display.rotation,
                display.left,display.top,display.right,display.bottom,display.view.w,display.view.h,choice.mode.ordinal,
                crop.x,crop.y,crop.w,crop.h,size.w,size.h,choice.fps,caps.widthAlignment,caps.heightAlignment,
                caps.supportedWidths.upper,caps.supportedHeights.upper,if(decoder.hardware) 1 else 0,if(lowLatency) 1 else 0)
            val extra = if (monitor.codecs) intArrayOf(decoder.codec.tag,choice.quality.ordinal,
                caps.getSupportedFrameRatesFor(size.w,size.h).upper.toInt().coerceAtLeast(choice.fps),display.maxHzMilli) else intArrayOf()
            offers.add(MirrorOffer(choice,decoder.codec,decoder.name,size,fields + extra))
        }
        require(offers.isNotEmpty()) { "No compatible tablet decoder for this codec, size and frame rate." }
        return offers
    }
}
