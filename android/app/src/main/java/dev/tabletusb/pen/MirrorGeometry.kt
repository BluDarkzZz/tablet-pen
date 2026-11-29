package dev.tabletusb.pen

import kotlin.math.min
import kotlin.math.roundToInt

internal data class PixelSize(val w: Int, val h: Int)
internal data class PixelBox(val x: Int, val y: Int, val w: Int, val h: Int)
internal enum class Framing { Fit, Fill, Region }
internal enum class VideoCodec(val label: String, val mime: String, val tag: Int) {
    HEVC("H.265 (HEVC)", "video/hevc", 0x48564331),
    AVC("H.264 (AVC)", "video/avc", 0x41564331)
}
internal enum class CodecPreference(val label: String) {
    Auto("Auto · prefer HEVC"), HEVC(VideoCodec.HEVC.label), AVC(VideoCodec.AVC.label)
}
internal enum class VideoQuality(val label: String) { Economy("Economy"), Standard("Standard"), High("High") }
internal enum class Resolution(val label: String) {
    Auto("Auto"), Native("Native"), HD("720p"), FullHD("1080p"), QHD("1440p"), UHD("4K"), Custom("Custom")
}
internal data class MirrorChoice(val resolution: Resolution = Resolution.Auto, val mode: Framing = Framing.Fit,
    val fps: Int = 60, val custom: PixelSize = PixelSize(1280,720), val region: PixelBox = PixelBox(0,0,0,0),
    val codec: CodecPreference = CodecPreference.Auto, val quality: VideoQuality = VideoQuality.Standard) {
    fun save() = listOf(resolution.name, mode.name, fps, custom.w, custom.h, region.x, region.y, region.w, region.h, codec.name, quality.name).joinToString(",")
    companion object {
        fun load(value: String?) = runCatching {
            val v = value!!.split(',')
            MirrorChoice(Resolution.valueOf(v[0]), Framing.valueOf(v[1]), v[2].toInt(), PixelSize(v[3].toInt(),v[4].toInt()),
                PixelBox(v[5].toInt(),v[6].toInt(),v[7].toInt(),v[8].toInt()),
                v.getOrNull(9)?.let(CodecPreference::valueOf) ?: CodecPreference.Auto,
                v.getOrNull(10)?.let(VideoQuality::valueOf) ?: VideoQuality.Standard)
        }.getOrDefault(MirrorChoice())
    }
}

internal fun fitInside(image: PixelSize, bounds: PixelSize): PixelSize {
    val scale = min(bounds.w.toDouble()/image.w, bounds.h.toDouble()/image.h)
    return PixelSize((image.w*scale).roundToInt().coerceAtLeast(1), (image.h*scale).roundToInt().coerceAtLeast(1))
}

internal fun MirrorChoice.crop(desktop: PixelSize, view: PixelSize): PixelBox = when (mode) {
    Framing.Fit -> PixelBox(0,0,desktop.w,desktop.h)
    Framing.Fill -> {
        val size = fitInside(view, desktop)
        val w = size.w.coerceAtLeast(2); val h = size.h.coerceAtLeast(2)
        PixelBox((desktop.w-w)/2,(desktop.h-h)/2,w,h)
    }
    Framing.Region -> {
        val box = if (region.w == 0 && region.h == 0) PixelBox(0,0,desktop.w,desktop.h) else region
        require(box.x >= 0 && box.y >= 0 && box.w >= 2 && box.h >= 2 &&
            box.x.toLong()+box.w <= desktop.w && box.y.toLong()+box.h <= desktop.h) { "Region must fit inside the monitor." }
        box
    }
}

internal fun MirrorChoice.streamSize(crop: PixelBox, view: PixelSize, alignW: Int, alignH: Int): PixelSize {
    val source = PixelSize(crop.w, crop.h)
    val target = when (resolution) {
        Resolution.Auto -> PixelSize(min(view.w,crop.w),min(view.h,crop.h))
        Resolution.Native -> source
        Resolution.Custom -> custom.also { require(it.w in 2..8192 && it.h in 2..8192) { "Enter a size between 2 and 8192 pixels." } }
        else -> {
            val h = when (resolution) { Resolution.HD -> 720; Resolution.FullHD -> 1080; Resolution.QHD -> 1440; else -> 2160 }
            val w = h*16/9
            if (crop.w >= crop.h) PixelSize(w,h) else PixelSize(h,w)
        }
    }
    val desired = fitInside(source,target)
    val aw = maxOf(2,alignW); val ah = maxOf(2,alignH)
    return PixelSize(desired.w/aw*aw, desired.h/ah*ah)
}
