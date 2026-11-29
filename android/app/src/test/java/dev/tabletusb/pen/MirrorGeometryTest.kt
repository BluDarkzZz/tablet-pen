package dev.tabletusb.pen

import org.junit.Assert.*
import org.junit.Test

class MirrorGeometryTest {
    @Test fun fitFillRegionAndAlignedStreamRemainIndependent() {
        val desktops = listOf(PixelSize(1920,1080),PixelSize(2560,1440),PixelSize(3840,2160),PixelSize(3440,1440),PixelSize(1080,1920))
        val views = listOf(PixelSize(2800,1700),PixelSize(1600,1000),PixelSize(1024,768),PixelSize(900,600),PixelSize(800,1280))
        for (desktop in desktops) for (view in views) for (mode in Framing.entries) {
            val choice = MirrorChoice(Resolution.HD,mode,60,region=PixelBox(91,73,800,600))
            val crop = choice.crop(desktop,view)
            assertTrue(crop.x >= 0 && crop.x+crop.w <= desktop.w && crop.y >= 0 && crop.y+crop.h <= desktop.h)
            if (mode == Framing.Fit) assertEquals(PixelBox(0,0,desktop.w,desktop.h),crop)
            if (mode == Framing.Region) assertEquals(choice.region,crop)
            val shown = fitInside(PixelSize(crop.w,crop.h),view)
            assertTrue(shown.w <= view.w && shown.h <= view.h)
            if (mode == Framing.Fill) assertTrue(kotlin.math.abs(view.w-shown.w) <= 1 && kotlin.math.abs(view.h-shown.h) <= 1)
            val encoded = choice.streamSize(crop,view,16,8)
            assertEquals(0,encoded.w%16); assertEquals(0,encoded.h%8)
            assertEquals(choice,MirrorChoice.load(choice.save()))
        }
        val region = MirrorChoice(mode=Framing.Region,region=PixelBox(1900,0,300,300))
        assertThrows(IllegalArgumentException::class.java) { region.crop(desktops[0],views[0]) }
    }
}
