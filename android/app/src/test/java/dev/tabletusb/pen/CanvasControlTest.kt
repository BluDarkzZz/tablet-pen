package dev.tabletusb.pen

import java.io.IOException
import org.junit.Assert.*
import org.junit.Test

class CanvasControlTest {
    @Test fun touchFixtureAndInspector() {
        val f=fingerFrame(0,0x1234,.25f,.5f,.75f,1f)
        assertEquals(64,f.size)
        assertEquals("090012343e8000003f0000003f4000003f800000",f.take(20).joinToString(""){"%02x".format(it)})
        assertTrue(f.drop(20).all { it==0.toByte() })
        assertArrayEquals(f,inspectorBatch(f))
    }

    @Test fun recoverJitterAtFreshKeyframe() {
        val frames=WirelessFrames()
        assertTrue(frames.accept(30,0,true))
        assertFalse(frames.accept(290,100,false))
        assertFalse(frames.accept(32,130,false))
        assertFalse(frames.accept(180,170,true))
        assertTrue(frames.accept(36,620,true))
        assertTrue(frames.accept(28,630,false))
        frames.skipUntilKeyframe(640)
        assertFalse(frames.accept(31,650,false))
        assertTrue(frames.accept(33,1130,true))
        assertFalse(frames.accept(300,4000,false))
        assertThrows(IOException::class.java) { frames.accept(300,6200,false) }
    }
}
