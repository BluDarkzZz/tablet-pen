package dev.tabletusb.pen

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder

class InspectorWireTest {
    @Test fun historicalFrameAndSenderDump() {
        val buffer = ByteBuffer.allocate(RECORD_SIZE).order(ByteOrder.BIG_ENDIAN)
        buffer.putPenSample(Kind.DOWN, 25, 4294967298L, .5f, 1f, .25f, 1f, 0f, 4f,
            Math.PI.toFloat()/4, -Math.PI.toFloat()/2, 32, 4, true, PressureCurve.linear, 3)
        val frame = buffer.array()
        val batch = inspectorBatch(frame + frame)
        assertEquals(8 * RECORD_SIZE, batch.size)
        for (offset in listOf(0, 4 * RECORD_SIZE)) {
            assertArrayEquals(frame, batch.copyOfRange(offset, offset + RECORD_SIZE))
            assertEquals(8, batch[offset + RECORD_SIZE].toInt())
            assertEquals("0219000000000001000000023F0000003F8000003E8000003F490FDBBFC90FDB" +
                "3F800000000000004080000000000020040119324B0300003F490FDBBFC90FDB",
                String(batch, offset + 2 * RECORD_SIZE, 2 * RECORD_SIZE, Charsets.US_ASCII))
        }
        val shortcut = ByteArray(RECORD_SIZE).apply { this[0] = 7 }
        assertArrayEquals(shortcut, inspectorBatch(shortcut))
    }
}
