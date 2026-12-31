package com.precisiontrackpad.app.bluetooth

import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothManager
import android.bluetooth.BluetoothSocket
import android.content.Context
import android.os.Build
import android.os.Handler
import android.os.Looper
import com.precisiontrackpad.app.protocol.TrackpadProtocol
import java.io.IOException
import java.io.OutputStream
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

class BluetoothTrackpadClient(private val context: Context) {

    enum class State {
        DISCONNECTED,
        CONNECTING,
        CONNECTED
    }

    interface Listener {
        fun onStateChanged(state: State, deviceName: String?, message: String?)
    }

    var listener: Listener? = null

    private val mainHandler = Handler(Looper.getMainLooper())
    private val sendQueue = LinkedBlockingQueue<ByteArray>(256)
    private val running = AtomicBoolean(false)
    private val connected = AtomicBoolean(false)

    @Volatile
    private var currentState: State = State.DISCONNECTED

    @Volatile
    private var connectedDevice: BluetoothDevice? = null

    @Volatile
    private var socket: BluetoothSocket? = null

    @Volatile
    private var outputStream: OutputStream? = null

    private var connectThread: Thread? = null
    private var writerThread: Thread? = null
    private var readerThread: Thread? = null

    private fun adapter(): BluetoothAdapter? {
        val mgr = context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager
        return mgr?.adapter
    }

    fun isBluetoothEnabled(): Boolean {
        val a = adapter() ?: return false
        return try {
            a.isEnabled
        } catch (_: SecurityException) {
            false
        }
    }

    fun getState(): State = currentState

    fun isConnected(): Boolean = connected.get()

    @SuppressLint("MissingPermission")
    fun getPairedDevices(): List<BluetoothDevice> {
        val a = adapter() ?: return emptyList()
        return try {
            a.bondedDevices?.toList()?.sortedBy { it.name ?: it.address } ?: emptyList()
        } catch (_: SecurityException) {
            emptyList()
        }
    }

    @SuppressLint("MissingPermission")
    fun connectByAddress(address: String) {
        val a = adapter()
        if (a == null) {
            emitState(State.DISCONNECTED, null, "Bluetooth adapter unavailable")
            return
        }
        val dev = try {
            a.getRemoteDevice(address)
        } catch (_: IllegalArgumentException) {
            emitState(State.DISCONNECTED, null, "Invalid Bluetooth address")
            return
        }
        connect(dev)
    }

    @SuppressLint("MissingPermission")
    fun connect(device: BluetoothDevice) {
        disconnect(sendBye = false)

        val devName = try {
            device.name ?: device.address
        } catch (_: SecurityException) {
            device.address
        }

        running.set(true)
        connectedDevice = device
        emitState(State.CONNECTING, devName, "Connecting to $devName…")

        connectThread = Thread({
            var sock: BluetoothSocket? = null
            try {
                adapter()?.cancelDiscovery()
            } catch (_: Throwable) {
            }

            try {
                sock = tryOpenSocket(device, secure = true)
                if (sock == null && running.get()) {
                    sock = tryOpenSocket(device, secure = false)
                }
                if (sock == null) {
                    throw IOException("Could not reach Precision Trackpad Receiver on $devName. Make sure it is running on your laptop.")
                }
                if (!running.get()) {
                    try { sock.close() } catch (_: Throwable) {}
                    return@Thread
                }

                socket = sock
                outputStream = sock.outputStream
                connected.set(true)
                sendQueue.clear()

                startWriterThread()
                startReaderThread(sock, devName)

                sendRaw(TrackpadProtocol.hello(Build.MODEL ?: "Android"))
                emitState(State.CONNECTED, devName, "Connected via Bluetooth")
            } catch (ex: Exception) {
                try { sock?.close() } catch (_: Throwable) {}
                socket = null
                outputStream = null
                connected.set(false)
                running.set(false)
                emitState(State.DISCONNECTED, null, ex.message ?: "Connection failed")
            }
        }, "BtConnect").apply {
            isDaemon = true
            start()
        }
    }

    @SuppressLint("MissingPermission")
    private fun tryOpenSocket(device: BluetoothDevice, secure: Boolean): BluetoothSocket? {
        var s: BluetoothSocket? = null
        return try {
            s = if (secure) {
                device.createRfcommSocketToServiceRecord(TrackpadProtocol.SERVICE_UUID)
            } else {
                device.createInsecureRfcommSocketToServiceRecord(TrackpadProtocol.SERVICE_UUID)
            }
            s.connect()
            s
        } catch (_: Throwable) {
            try { s?.close() } catch (_: Throwable) {}
            null
        }
    }

    private fun startWriterThread() {
        writerThread = Thread({
            val batch = ArrayList<ByteArray>(16)
            while (running.get() && connected.get()) {
                try {
                    val first = sendQueue.poll(1500, TimeUnit.MILLISECONDS)
                    val out = outputStream ?: break
                    if (first == null) {
                        // Keepalive ping during idle
                        val ping = TrackpadProtocol.ping((System.currentTimeMillis() and 0x7FFFFFFF).toInt())
                        out.write(ping)
                        out.flush()
                        continue
                    }

                    batch.clear()
                    batch.add(first)
                    sendQueue.drainTo(batch, 15)
                    for (i in 0 until batch.size) {
                        out.write(batch[i])
                    }
                    out.flush()
                } catch (_: Exception) {
                    if (running.get()) {
                        handleDrop("Bluetooth connection lost")
                    }
                    break
                }
            }
        }, "BtWriter").apply {
            isDaemon = true
            start()
        }
    }

    private fun startReaderThread(sock: BluetoothSocket, devName: String) {
        readerThread = Thread({
            val buf = ByteArray(256)
            try {
                val input = sock.inputStream
                while (running.get() && connected.get()) {
                    val n = input.read(buf)
                    if (n < 0) break
                }
            } catch (_: Exception) {
            } finally {
                if (running.get() && connected.get()) {
                    handleDrop("Disconnected from $devName")
                }
            }
        }, "BtReader").apply {
            isDaemon = true
            start()
        }
    }

    private fun handleDrop(reason: String) {
        if (!connected.getAndSet(false)) return
        running.set(false)
        closeQuietly()
        emitState(State.DISCONNECTED, null, reason)
    }

    fun disconnect(sendBye: Boolean = true) {
        val wasConnected = connected.get()
        running.set(false)
        if (sendBye && wasConnected) {
            try {
                outputStream?.write(TrackpadProtocol.disconnect())
                outputStream?.flush()
            } catch (_: Throwable) {
            }
        }
        connected.set(false)
        sendQueue.clear()
        closeQuietly()
        if (currentState != State.DISCONNECTED) {
            emitState(State.DISCONNECTED, null, "Disconnected")
        }
    }

    private fun closeQuietly() {
        try { outputStream?.close() } catch (_: Throwable) {}
        try { socket?.close() } catch (_: Throwable) {}
        outputStream = null
        socket = null
    }

    fun sendRaw(frame: ByteArray) {
        if (!connected.get()) return
        if (!sendQueue.offer(frame)) {
            // Queue saturated: drop oldest packet if it is a high-frequency move/scroll
            val head = sendQueue.peek()
            if (head != null && head.size >= 2 &&
                (head[1] == TrackpadProtocol.MSG_MOVE || head[1] == TrackpadProtocol.MSG_SCROLL)
            ) {
                sendQueue.poll()
            }
            sendQueue.offer(frame)
        }
    }

    fun sendMove(quarterPxX: Short, quarterPxY: Short) {
        sendRaw(TrackpadProtocol.move(quarterPxX, quarterPxY))
    }

    fun sendButton(button: Byte, action: Byte) {
        sendRaw(TrackpadProtocol.button(button, action))
    }

    fun sendScroll(dx: Short, dy: Short) {
        sendRaw(TrackpadProtocol.scroll(dx, dy))
    }

    fun sendZoom(delta: Short, isEnd: Boolean = false) {
        sendRaw(TrackpadProtocol.zoom(delta, isEnd))
    }

    fun sendGesture(gestureId: Byte, phase: Byte = TrackpadProtocol.PHASE_INSTANT, param: Short = 0) {
        sendRaw(TrackpadProtocol.gesture(gestureId, phase, param))
    }

    fun sendKey(vk: Int, mods: Byte = 0, action: Byte = 2) {
        sendRaw(TrackpadProtocol.key(vk, mods, action))
    }

    fun sendText(text: String) {
        for (chunk in TrackpadProtocol.textChunks(text)) {
            sendRaw(chunk)
        }
    }

    fun sendMedia(cmd: Byte) {
        sendRaw(TrackpadProtocol.media(cmd))
    }

    private fun emitState(state: State, deviceName: String?, message: String?) {
        currentState = state
        mainHandler.post {
            listener?.onStateChanged(state, deviceName, message)
        }
    }
}
