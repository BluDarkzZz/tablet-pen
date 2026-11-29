package dev.tabletusb.pen

// Three editable output percentages at 25%, 50% and 75% input. Endpoints are fixed.
internal class PressureCurve private constructor(private val levels: List<Int>) {
    fun level(point: Int) = levels[point]

    fun move(point: Int, output: Int): PressureCurve {
        require(point in 1..3)
        val next = levels.toMutableList()
        next[point] = output.coerceIn(levels[point - 1], levels[point + 1])
        return PressureCurve(next)
    }

    fun map(raw: Float): Float {
        if (!raw.isFinite()) return 0f
        val position = raw.coerceIn(0f, 1f) * 4
        val left = position.toInt().coerceAtMost(3)
        return (levels[left] + (levels[left + 1] - levels[left]) * (position - left)) / 100f
    }

    fun encode() = levels.subList(1, 4).joinToString(",")

    companion object {
        val linear = PressureCurve(listOf(0, 25, 50, 75, 100))
        val soft = PressureCurve(listOf(0, 42, 68, 86, 100))
        val firm = PressureCurve(listOf(0, 14, 32, 58, 100))

        fun decode(value: String?): PressureCurve {
            val points = value?.split(',')?.map { it.toIntOrNull() ?: return linear } ?: return linear
            if (points.size != 3 || points.any { it !in 0..100 } || points != points.sorted()) return linear
            return PressureCurve(listOf(0) + points + 100)
        }
    }
}
