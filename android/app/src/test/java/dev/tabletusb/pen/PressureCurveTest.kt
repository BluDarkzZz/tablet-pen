package dev.tabletusb.pen

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class PressureCurveTest {
    @Test fun mappingAndInvalidInputs() {
        val linear = PressureCurve.linear
        for (step in 0..1024) {
            val input = step / 1024f
            assertEquals(input, linear.map(input), 0.000001f)
        }
        assertEquals(0f, linear.map(Float.NaN), 0f)
        assertEquals(0f, linear.map(-1f), 0f)
        assertEquals(1f, linear.map(2f), 0f)
        assertEquals(.68f, PressureCurve.soft.map(.5f), 0f)
        assertEquals(.21f, PressureCurve.soft.map(.125f), 0.000001f)
        assertEquals(.32f, PressureCurve.firm.map(.5f), 0f)
    }

    @Test fun editsKeepEndpointsAndNeverReversePressure() {
        val draft = PressureCurve.firm.move(1, 90).move(3, 0)
        assertEquals(32, draft.level(1))
        assertEquals(32, draft.level(3))
        assertEquals(0f, draft.map(0f), 0f)
        assertEquals(1f, draft.map(1f), 0f)
        for (i in 1..100) assertTrue(draft.map(i / 100f) >= draft.map((i - 1) / 100f))
        assertEquals(14, PressureCurve.firm.level(1))
        assertEquals(draft.encode(), PressureCurve.decode(draft.encode()).encode())
    }

    @Test fun badSavedCurvesRecoverToLinear() {
        for (invalid in listOf(null, "", "20,70", "30,10,80", "-1,2,3", "40,55,101", "25,x,70")) {
            assertEquals(PressureCurve.linear.encode(), PressureCurve.decode(invalid).encode())
        }
    }
}
