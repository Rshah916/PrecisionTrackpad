package com.precisiontrackpad.app.protocol

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID

object TrackpadProtocol {
    val SERVICE_UUID: UUID = UUID.fromString("7a4c2f10-9b3e-4d85-a16c-2e5f8b0c4d91")
    const val MAGIC: Byte = 0xAA.toByte()
    const val VERSION: Byte = 1

    const val MSG_HELLO: Byte = 0x01
    const val MSG_ACK: Byte = 0x02
    const val MSG_PING: Byte = 0x03
    const val MSG_PONG: Byte = 0x04

    const val MSG_MOVE: Byte = 0x10
    const val MSG_BUTTON: Byte = 0x11
    const val MSG_SCROLL: Byte = 0x12
    const val MSG_ZOOM: Byte = 0x13
    const val MSG_GESTURE: Byte = 0x14
    const val MSG_KEY: Byte = 0x15
    const val MSG_TEXT: Byte = 0x16
    const val MSG_MEDIA: Byte = 0x17
    const val MSG_DISCONNECT: Byte = 0x18

    const val BTN_LEFT: Byte = 0
    const val BTN_RIGHT: Byte = 1
    const val BTN_MIDDLE: Byte = 2
    const val BTN_BACK: Byte = 3
    const val BTN_FORWARD: Byte = 4

    const val BTN_UP: Byte = 0
    const val BTN_DOWN: Byte = 1
    const val BTN_CLICK: Byte = 2
    const val BTN_DOUBLE_CLICK: Byte = 3

    const val PHASE_INSTANT: Byte = 0
    const val PHASE_BEGIN: Byte = 1
    const val PHASE_UPDATE: Byte = 2
    const val PHASE_END: Byte = 3

    const val GEST_TAP_1: Byte = 0x01
    const val GEST_TAP_2: Byte = 0x02
    const val GEST_TAP_3: Byte = 0x03
    const val GEST_TAP_4: Byte = 0x04
    const val GEST_SWIPE_3_UP: Byte = 0x05
    const val GEST_SWIPE_3_DOWN: Byte = 0x06
    const val GEST_SWIPE_3_LEFT: Byte = 0x07
    const val GEST_SWIPE_3_RIGHT: Byte = 0x08
    const val GEST_SWIPE_4_UP: Byte = 0x09
    const val GEST_SWIPE_4_DOWN: Byte = 0x0A
    const val GEST_SWIPE_4_LEFT: Byte = 0x0B
    const val GEST_SWIPE_4_RIGHT: Byte = 0x0C
    const val GEST_EDGE_LEFT: Byte = 0x0D
    const val GEST_EDGE_RIGHT: Byte = 0x0E
    const val GEST_EDGE_TOP: Byte = 0x0F

    const val MEDIA_PLAY_PAUSE: Byte = 1
    const val MEDIA_NEXT: Byte = 2
    const val MEDIA_PREV: Byte = 3
    const val MEDIA_STOP: Byte = 4
    const val MEDIA_VOL_UP: Byte = 5
    const val MEDIA_VOL_DOWN: Byte = 6
    const val MEDIA_MUTE: Byte = 7
    const val MEDIA_SCREENSHOT: Byte = 8
    const val MEDIA_LOCK: Byte = 9
    const val MEDIA_TASK_VIEW: Byte = 10
    const val MEDIA_DESKTOP: Byte = 11
    const val MEDIA_EMOJI: Byte = 12
    const val MEDIA_ESCAPE: Byte = 13
    const val MEDIA_ENTER: Byte = 14
    const val MEDIA_BACKSPACE: Byte = 15

    // Common Windows Virtual-Key codes for keyboard drawer
    const val VK_BACK: Int = 0x08
    const val VK_TAB: Int = 0x09
    const val VK_RETURN: Int = 0x0D
    const val VK_ESCAPE: Int = 0x1B
    const val VK_SPACE: Int = 0x20
    const val VK_LEFT: Int = 0x25
    const val VK_UP: Int = 0x26
    const val VK_RIGHT: Int = 0x27
    const val VK_DOWN: Int = 0x28
    const val VK_DELETE: Int = 0x2E
    const val VK_A: Int = 0x41
    const val VK_C: Int = 0x43
    const val VK_D: Int = 0x44
    const val VK_F: Int = 0x46
    const val VK_T: Int = 0x54
    const val VK_V: Int = 0x56
    const val VK_W: Int = 0x57
    const val VK_X: Int = 0x58
    const val VK_Y: Int = 0x59
    const val VK_Z: Int = 0x5A

    const val MOD_CTRL: Byte = 0x01
    const val MOD_SHIFT: Byte = 0x02
    const val MOD_ALT: Byte = 0x04
    const val MOD_WIN: Byte = 0x08

    fun encode(type: Byte, payload: ByteArray = ByteArray(0)): ByteArray {
        val len = payload.size.coerceAtMost(255)
        val frame = ByteArray(len + 4)
        frame[0] = MAGIC
        frame[1] = type
        frame[2] = len.toByte()
        if (len > 0) {
            System.arraycopy(payload, 0, frame, 3, len)
        }
        var cs = (type.toInt() xor len) and 0xFF
        for (i in 0 until len) {
            cs = cs xor (payload[i].toInt() and 0xFF)
        }
        frame[3 + len] = cs.toByte()
        return frame
    }

    fun hello(deviceName: String): ByteArray {
        val nameBytes = deviceName.toByteArray(Charsets.UTF_8)
        val trimmedLen = nameBytes.size.coerceAtMost(48)
        val payload = ByteArray(2 + trimmedLen)
        payload[0] = VERSION
        payload[1] = 0x01
        if (trimmedLen > 0) {
            System.arraycopy(nameBytes, 0, payload, 2, trimmedLen)
        }
        return encode(MSG_HELLO, payload)
    }

    fun ping(timestampMs: Int): ByteArray {
        val bb = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN)
        bb.putInt(timestampMs)
        return encode(MSG_PING, bb.array())
    }

    fun move(quarterPxX: Short, quarterPxY: Short): ByteArray {
        val bb = ByteBuffer.allocate(5).order(ByteOrder.LITTLE_ENDIAN)
        bb.putShort(quarterPxX)
        bb.putShort(quarterPxY)
        bb.put(0)
        return encode(MSG_MOVE, bb.array())
    }

    fun button(button: Byte, action: Byte): ByteArray {
        return encode(MSG_BUTTON, byteArrayOf(button, action))
    }

    fun scroll(dx: Short, dy: Short): ByteArray {
        val bb = ByteBuffer.allocate(5).order(ByteOrder.LITTLE_ENDIAN)
        bb.putShort(dx)
        bb.putShort(dy)
        bb.put(0)
        return encode(MSG_SCROLL, bb.array())
    }

    fun zoom(delta: Short, isEnd: Boolean = false): ByteArray {
        val bb = ByteBuffer.allocate(3).order(ByteOrder.LITTLE_ENDIAN)
        bb.putShort(delta)
        bb.put(if (isEnd) 1 else 0)
        return encode(MSG_ZOOM, bb.array())
    }

    fun gesture(gestureId: Byte, phase: Byte = PHASE_INSTANT, param: Short = 0): ByteArray {
        val bb = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN)
        bb.put(gestureId)
        bb.put(phase)
        bb.putShort(param)
        return encode(MSG_GESTURE, bb.array())
    }

    fun key(vk: Int, mods: Byte = 0, action: Byte = 2): ByteArray {
        val bb = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN)
        bb.putShort(vk.toShort())
        bb.put(mods)
        bb.put(action)
        return encode(MSG_KEY, bb.array())
    }

    fun textChunks(text: String): List<ByteArray> {
        val all = text.toByteArray(Charsets.UTF_8)
        if (all.isEmpty()) return emptyList()
        val result = ArrayList<ByteArray>()
        var offset = 0
        while (offset < all.size) {
            var end = (offset + 200).coerceAtMost(all.size)
            // Don't split multi-byte UTF-8 sequences
            if (end < all.size) {
                while (end > offset && (all[end].toInt() and 0xC0) == 0x80) {
                    end--
                }
            }
            val chunk = all.copyOfRange(offset, end)
            result.add(encode(MSG_TEXT, chunk))
            offset = end
        }
        return result
    }

    fun media(cmd: Byte): ByteArray = encode(MSG_MEDIA, byteArrayOf(cmd))

    fun disconnect(): ByteArray = encode(MSG_DISCONNECT)
}
