package dev.tabletusb.pen

import android.os.SystemClock
import android.util.Log
import java.io.DataInputStream
import java.io.IOException
import java.net.Socket
import java.util.concurrent.LinkedBlockingDeque
import java.util.concurrent.TimeUnit

internal enum class Kind(val code: Int) {
    HEARTBEAT(0), HOVER(1), DOWN(2), MOVE(3), UP(4), LEAVE(5), CANCEL(6)
}

internal const val RECORD_SIZE = 64
private const val PORT = 39871
private val HELLO = byteArrayOf(0x54, 0x50, 0x45, 0x4e, 0, 4, 0, RECORD_SIZE.toByte())
private val HEARTBEAT = ByteArray(RECORD_SIZE)
private val CONTROLS_REQUEST = HEARTBEAT.copyOf().apply { "TPK1".toByteArray(Charsets.US_ASCII).copyInto(this,8) }
private val TOUCH_REQUEST = HEARTBEAT.copyOf().apply { "TPT1".toByteArray(Charsets.US_ASCII).copyInto(this,8) }
private val TRACE_HEADER = ByteArray(RECORD_SIZE).apply { this[0] = 8 }

// Coalesce only pending motion from the same view and the same contacts.
// A mask change represents a physical press/release, even during a move.
internal fun replaceableMotion(a: ByteArray, b: ByteArray): Boolean {
    if (a.size != RECORD_SIZE || b.size != RECORD_SIZE || a[0] != b[0]) return false
    return when (a[0].toInt()) {
        9, 10 -> a[1].toInt() == 1 && b[1].toInt() == 1 && a[2] == b[2] &&
            a[3] == b[3] && a[20] == b[20]
        Kind.HOVER.code -> a[1] == b[1] && a[54] == b[54] && a[55] == b[55]
        else -> false
    }
}

// Copy the bytes that the socket writer actually sends, including historical samples.
internal fun inspectorBatch(samples: ByteArray): ByteArray {
    val digits = "0123456789ABCDEF"
    val output = java.io.ByteArrayOutputStream(samples.size * 4)
    for (offset in samples.indices step RECORD_SIZE) {
        output.write(samples, offset, RECORD_SIZE)
        if (samples[offset].toInt() !in 1..6) continue
        output.write(TRACE_HEADER)
        for (i in offset until offset + RECORD_SIZE) {
            val value = samples[i].toInt() and 255
            output.write(digits[value ushr 4].code)
            output.write(digits[value and 15].code)
        }
    }
    return output.toByteArray()
}

internal class PenLink(private val transport: DrawingTransport, private val status: (String) -> Unit,
                       private val touchSupport: (Boolean) -> Unit, private val focus: (Int) -> Unit) : AutoCloseable {
    private data class Batch(val bytes: ByteArray, val queuedAt: Long = SystemClock.elapsedRealtime())
    private class Connection(val socket: Socket) {
        val queue = LinkedBlockingDeque<Batch>(64)
        @Volatile var profile = 0
        @Volatile var direct = false
        @Volatile var inspect = false
    }

    @Volatile private var running = true
    @Volatile private var active: Connection? = null
    private var pendingSocket: java.io.Closeable? = null
    private val thread = Thread(::run, "usb-pen-writer")

    fun start() = thread.start()
    val ready: Boolean get() = active != null

    fun send(bytes: ByteArray) {
        val connection = active ?: return
        enqueue(connection, bytes)
    }

    fun shortcut(key: Int, action: Int): Boolean {
        val connection = active ?: return false
        if (connection.profile == 0 || (key > 10 && connection.profile != 4)) return false
        return enqueue(connection, ByteArray(RECORD_SIZE).apply {
            this[0] = 7
            this[1] = key.toByte()
            this[2] = action.toByte()
        })
    }

    fun touch(bytes: ByteArray): Boolean {
        val connection = active ?: return false
        return (if (bytes[0].toInt() == 10) connection.direct else connection.profile in 4..5) && enqueue(connection, bytes)
    }

    private fun enqueue(connection: Connection, bytes: ByteArray): Boolean {
        val tail = connection.queue.peekLast()
        if (!connection.inspect && tail != null && replaceableMotion(tail.bytes,bytes))
            connection.queue.removeLastOccurrence(tail)
        // Never block Android's event dispatcher or silently drop a down/up boundary.
        if (connection.queue.offer(Batch(bytes))) return true
        // The registered socket is the underlying TCP socket, including on TLS sessions.
        // Closing it avoids a TLS close-notify write on Android's UI thread.
        synchronized(this) { if (active === connection) pendingSocket?.close() }
        return false
    }

    private fun run() {
        var lastError = ""
        var wifiNext = false
        while (running) {
            val wifi = wifiNext && transport.paired
            wifiNext = !wifi
            try {
                transport.open(PORT, wifi) { raw ->
                    synchronized(this) {
                        if (!running) throw IOException("Pen stopped")
                        pendingSocket = raw
                    }
                }.use { socket ->
                    socket.soTimeout = 2000
                    val output = socket.getOutputStream()
                    output.write(HELLO)
                    val reply = ByteArray(HELLO.size)
                    DataInputStream(socket.getInputStream()).readFully(reply)
                    if (!reply.contentEquals(HELLO)) throw IOException("PC protocol version mismatch")
                    output.write(CONTROLS_REQUEST)
                    output.write(TOUCH_REQUEST)
                    val connection = Connection(socket)
                    active = connection
                    wifiNext = wifi
                    lastError = ""
                    val path = if (socket is javax.net.ssl.SSLSocket) "Wi-Fi" else "USB"
                    status("$path · pen ready")
                    Log.i("TabletPen", "$path pen connected")
                    socket.soTimeout = 0
                    val reader = Thread({
                        try {
                            val input = socket.getInputStream()
                            while (running) {
                                when (val state = input.read()) {
                                    0, 1, 4, 5 -> { connection.profile = state; focus(state) }
                                    2, 3 -> connection.inspect = state == 2
                                    6 -> { connection.direct = true; touchSupport(true) }
                                    else -> break
                                }
                            }
                        } catch (_: IOException) {
                            // Closing either direction ends the entire input session.
                        } finally { socket.close() }
                    }, "drawing-shortcut-status").also { it.start() }
                    try {
                        while (running) {
                            val batch = connection.queue.poll(400, TimeUnit.MILLISECONDS)
                            val delay = if (batch != null) SystemClock.elapsedRealtime() - batch.queuedAt else 0
                            if (delay > 250) throw IOException("Pen backlog exceeded its latency limit")
                            if (delay > 100 && batch != null && (batch.bytes.indices step RECORD_SIZE).all {
                                batch.bytes[it].toInt() == Kind.HOVER.code || batch.bytes[it].toInt() == Kind.MOVE.code
                            }) continue
                            val bytes = batch?.bytes ?: HEARTBEAT
                            output.write(if (batch != null && connection.inspect) inspectorBatch(bytes) else bytes)
                            if (bytes[0].toInt() in 9..10 && bytes[1].toInt() == 0)
                                Log.d("TabletPen", "Touch start on $path, writer queue ${delay} ms")
                        }
                    } finally {
                        socket.close()
                        reader.join()
                        touchSupport(false)
                        focus(0)
                    }
                }
            } catch (e: InterruptedException) {
                return
            } catch (e: Exception) {
                if (running) {
                    val message = e.message ?: e.javaClass.simpleName
                    if (message != lastError) Log.i("TabletPen", "Pen link: $message")
                    lastError = message
                    status(if (transport.paired) "Waiting for USB or paired Wi-Fi" else "Waiting for USB")
                }
            } finally {
                active = null
                synchronized(this) { pendingSocket = null }
            }
            if (running) {
                try { Thread.sleep(700) } catch (_: InterruptedException) { return }
            }
        }
    }

    override fun close() {
        synchronized(this) {
            running = false
            pendingSocket?.close()
        }
        active = null
        thread.interrupt()
    }
}
