package dev.tabletusb.pen

import java.io.IOException
import org.junit.Assert.*
import org.junit.Test

class CanvasControlTest {
    @Test fun coalescingKeepsEveryContactBoundary() {
        val a = fingerFrame(1,12,.2f,.1f,mask=1)
        assertTrue(replaceableMotion(a,fingerFrame(1,12,.5f,.4f,mask=1)))
        assertFalse(replaceableMotion(a,fingerFrame(1,12,mask=3)))
        assertFalse(replaceableMotion(a,fingerFrame(1,13,mask=1)))
        assertFalse(replaceableMotion(a,fingerFrame(2,12,mask=0)))
        assertFalse(replaceableMotion(fingerFrame(0,12,mask=1),a))
        assertFalse(replaceableMotion(a,fingerFrame(1,12)))
    }
    @Test fun directTouchTracksIdsAndCancels() {
        val packets = mutableListOf<ByteArray>()
        val fingers = CanvasFingers { packets.add(it) }
        val a = Finger(5,.2f,.3f)
        val b = Finger(7,.6f,.8f)
        fun send(down: Boolean, vararg contacts: Finger) =
            fingers.update(contacts.toList(), down, 365, TouchMode.Direct)
        send(true,a)
        send(true,b,a)
        send(false,b)
        send(false,b.copy(x=.9f))
        fingers.finish()
        send(false,b)
        send(false)
        assertEquals(listOf(1,3,2,2,0), packets.map { it[20].toInt() })
        assertEquals(listOf(0,1,1,1,3), packets.map { it[1].toInt() })
        assertArrayEquals(fingerFrame(1,365,0f,0f,.9f,.8f,2),packets[3])
        assertTrue(packets.all { it[0].toInt()==10 })
        send(true,a)
        send(false)
        assertArrayEquals(fingerFrame(2,365,mask=0),packets.last())
    }

    @Test fun penMotionDoesNotRepeatStationaryFingersOrDropARelease() {
        val sent = mutableListOf<ByteArray>()
        val contacts = CanvasFingers { sent.add(it) }
        val a = Finger(8,.22f,.34f)
        val b = Finger(1,.41f,.76f)
        fun input(down: Boolean, vararg points: Finger) =
            contacts.update(points.toList(),down,4,TouchMode.Direct)
        input(true,a)
        repeat(100) { input(false,a) }
        input(true,b,a)
        input(false,a,b)
        input(false,b)
        input(false,b.copy(y=.5f))
        input(false)
        input(true,a)
        contacts.finish()
        assertEquals(listOf(0,1,1,1,2,0,3), sent.map { it[1].toInt() })
        assertEquals(listOf(1,3,2,2,0,1,0), sent.map { it[20].toInt() })
        val move = ByteArray(RECORD_SIZE).apply { this[0] = Kind.MOVE.code.toByte() }
        assertFalse(replaceableMotion(sent[2],move))
        assertFalse(replaceableMotion(move,sent[2]))
    }

    @Test fun modesAndStaleContacts() {
        val packets = mutableListOf<ByteArray>()
        val fingers = CanvasFingers { packets.add(it) }
        val a = Finger(2,.2f,.3f)
        val b = Finger(9,.6f,.8f)
        fingers.update(listOf(a),true,19,TouchMode.Gestures)
        fingers.update(listOf(a,b),true,19,TouchMode.Off)
        assertTrue(packets.isEmpty())
        fingers.update(listOf(a,b),true,19,TouchMode.Gestures)
        fingers.update(listOf(b),false,19,TouchMode.Gestures)
        assertEquals(listOf(9,9),packets.map { it[0].toInt() })
        fingers.update(listOf(a),true,19,TouchMode.Direct)
        fingers.update(listOf(a),false,20,TouchMode.Direct)
        assertArrayEquals(fingerFrame(3,19,mask=0),packets.last())
        fingers.update(listOf(a),true,20,TouchMode.Direct)
        fingers.update(listOf(a),true,20,TouchMode.Off)
        assertArrayEquals(fingerFrame(3,20,mask=0),packets.last())
    }

    @Test fun touchFixtureAndInspector() {
        val f=fingerFrame(0,0x1234,.25f,.5f,.75f,1f)
        assertEquals(64,f.size)
        assertEquals("090012343e8000003f0000003f4000003f800000",f.take(20).joinToString(""){"%02x".format(it)})
        assertTrue(f.drop(20).all { it==0.toByte() })
        assertArrayEquals(f,inspectorBatch(f))
    }

    @Test fun recoverJitterAtFreshKeyframe() {
        val frames=FrameRecovery()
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

    @Test fun wirelessFallbackPreservesProfileAndView() {
        val choice = MirrorChoice(Resolution.QHD, Framing.Fill, 120, quality = VideoQuality.High)
        val original = MirrorOffer(choice,VideoCodec.HEVC,"test",PixelSize(2560,1440),IntArray(30).apply { this[27]=2 })
        val reduced = original.reduceWirelessRate()!!
        assertEquals(2, original.fields[27])
        assertEquals(1, reduced.fields[27])
        val economy = reduced.reduceWirelessRate()!!
        assertEquals(0, economy.fields[27])
        assertEquals(choice, economy.choice)
        assertNull(economy.reduceWirelessRate())
    }
}
