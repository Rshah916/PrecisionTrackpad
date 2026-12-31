package com.precisiontrackpad.app.input

import android.os.Handler
import android.os.Looper
import android.view.MotionEvent
import com.precisiontrackpad.app.protocol.TrackpadProtocol
import com.precisiontrackpad.app.settings.AppSettings
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.roundToInt

class MultiTouchGestureEngine(
    private val settings: AppSettings,
    private val density: Float,
    private val sink: EventSink
) {
    interface EventSink {
        fun onMove(quarterPxX: Short, quarterPxY: Short)
        fun onButton(button: Byte, action: Byte)
        fun onScroll(dx: Short, dy: Short)
        fun onZoom(delta: Short, isEnd: Boolean)
        fun onGesture(gestureId: Byte, phase: Byte, param: Short)
        fun onHaptic(kind: HapticKind)
        fun onHudHint(label: String)
        fun onClickpadZoneChanged(leftDown: Boolean, rightDown: Boolean)
    }

    enum class HapticKind { TAP, CLICK, GESTURE }

    private enum class Mode {
        IDLE,
        ONE_FINGER_MOVE,
        ONE_FINGER_DRAG,
        TWO_FINGER_PENDING,
        TWO_FINGER_SCROLL,
        TWO_FINGER_ZOOM,
        THREE_FINGER_PENDING,
        THREE_FINGER_ALTTAB,
        THREE_FINGER_DRAG,
        THREE_FINGER_DONE,
        FOUR_FINGER_PENDING,
        FOUR_FINGER_DONE,
        EDGE_SWIPE_PENDING,
        EDGE_SWIPE_DONE,
        CLICKPAD_BUTTON_HOLD
    }

    private val tapSlop = 12f * density
    private val swipeThreshold = 44f * density
    private val altTabStepPx = 56f * density
    private val pinchActivatePx = 18f * density
    private val edgeZonePx = 16f * density
    private val tapTimeoutMs = 240L
    private val doubleTapWindowMs = 280L

    var clickpadSplitRatio = 0.82f
    private var mode = Mode.IDLE
    private var viewWidth = 1000f
    private var viewHeight = 1600f

    private var maxPointerCount = 0
    private var gestureStartTime = 0L
    private var startX = 0f
    private var startY = 0f
    private var lastX = 0f
    private var lastY = 0f
    private var lastSpan = 0f
    private var startSpan = 0f
    private var edgeSide = 0 // 1=left, 2=right, 3=top

    // Fractional carries so slow sub-pixel movement is never dropped
    private var moveCarryX = 0f
    private var moveCarryY = 0f

    // Double-tap-and-drag state
    private var lastSingleTapUpTime = 0L
    private var lastSingleTapX = 0f
    private var lastSingleTapY = 0f
    private var dragButtonHeld = false

    // Clickpad bottom button zone state
    private var clickpadPointerId = -1
    private var clickpadButton: Byte = TrackpadProtocol.BTN_LEFT
    private var secondFingerPointerId = -1
    private var secondFingerLastX = 0f
    private var secondFingerLastY = 0f

    // Continuous 3-finger Alt+Tab tracking
    private var altTabAccumX = 0f

    // Two-finger momentum / inertia scrolling
    private val handler = Handler(Looper.getMainLooper())
    private var scrollVelX = 0f
    private var scrollVelY = 0f
    private var lastScrollEventTime = 0L
    private var inertiaRunning = false

    private val inertiaTick = object : Runnable {
        override fun run() {
            if (!inertiaRunning) return
            scrollVelX *= 0.90f
            scrollVelY *= 0.90f
            if (abs(scrollVelX) < 1.2f && abs(scrollVelY) < 1.2f) {
                stopInertia()
                return
            }
            sink.onScroll(
                scrollVelX.roundToInt().coerceIn(-600, 600).toShort(),
                scrollVelY.roundToInt().coerceIn(-600, 600).toShort()
            )
            handler.postDelayed(this, 16L)
        }
    }

    fun setViewSize(w: Int, h: Int) {
        viewWidth = w.coerceAtLeast(1).toFloat()
        viewHeight = h.coerceAtLeast(1).toFloat()
    }

    fun cancelAll() {
        stopInertia()
        releaseDragIfHeld()
        if (mode == Mode.THREE_FINGER_ALTTAB) {
            sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_RIGHT, TrackpadProtocol.PHASE_END, 0)
        }
        clickpadPointerId = -1
        secondFingerPointerId = -1
        sink.onClickpadZoneChanged(leftDown = false, rightDown = false)
        mode = Mode.IDLE
    }

    fun onTouchEvent(event: MotionEvent) {
        val action = event.actionMasked
        val count = event.pointerCount

        if (action == MotionEvent.ACTION_DOWN) {
            stopInertia()
            maxPointerCount = 1
            gestureStartTime = event.eventTime
            val x = event.x
            val y = event.y
            startX = x
            startY = y
            lastX = x
            lastY = y
            moveCarryX = 0f
            moveCarryY = 0f

            // 1. Check bottom ClickPad physical button zones
            if (settings.showClickpadButtons && y >= viewHeight * clickpadSplitRatio) {
                clickpadPointerId = event.getPointerId(0)
                clickpadButton = if (x < viewWidth * 0.5f) TrackpadProtocol.BTN_LEFT else TrackpadProtocol.BTN_RIGHT
                mode = Mode.CLICKPAD_BUTTON_HOLD
                sink.onButton(clickpadButton, TrackpadProtocol.BTN_DOWN)
                sink.onHaptic(HapticKind.CLICK)
                sink.onClickpadZoneChanged(
                    leftDown = clickpadButton == TrackpadProtocol.BTN_LEFT,
                    rightDown = clickpadButton == TrackpadProtocol.BTN_RIGHT
                )
                return
            }

            // 2. Check double-tap-and-hold drag
            val dtTap = event.eventTime - lastSingleTapUpTime
            val distTap = hypot(x - lastSingleTapX, y - lastSingleTapY)
            if (settings.doubleTapDrag && dtTap in 1..doubleTapWindowMs && distTap < 36f * density) {
                mode = Mode.ONE_FINGER_DRAG
                dragButtonHeld = true
                sink.onButton(TrackpadProtocol.BTN_LEFT, TrackpadProtocol.BTN_DOWN)
                sink.onHaptic(HapticKind.CLICK)
                sink.onHudHint("Dragging")
                return
            }

            // 3. Check edge swipe start zones
            if (settings.edgeSwipes) {
                edgeSide = when {
                    x <= edgeZonePx -> 1
                    x >= viewWidth - edgeZonePx -> 2
                    y <= edgeZonePx -> 3
                    else -> 0
                }
                if (edgeSide != 0) {
                    mode = Mode.EDGE_SWIPE_PENDING
                    return
                }
            }

            mode = Mode.ONE_FINGER_MOVE
            return
        }

        // Special handling when holding a physical ClickPad button zone (allow dragging with 2nd finger!)
        if (mode == Mode.CLICKPAD_BUTTON_HOLD) {
            handleClickpadHold(event)
            return
        }

        if (action == MotionEvent.ACTION_POINTER_DOWN) {
            if (count > maxPointerCount) maxPointerCount = count
            val cx = centroidX(event)
            val cy = centroidY(event)
            startX = cx
            startY = cy
            lastX = cx
            lastY = cy
            moveCarryX = 0f
            moveCarryY = 0f

            if (dragButtonHeld && mode == Mode.ONE_FINGER_DRAG) {
                releaseDragIfHeld()
            }

            when (count) {
                2 -> {
                    mode = Mode.TWO_FINGER_PENDING
                    val span = computeSpan(event)
                    startSpan = span
                    lastSpan = span
                    scrollVelX = 0f
                    scrollVelY = 0f
                    lastScrollEventTime = event.eventTime
                }
                3 -> {
                    if (mode == Mode.TWO_FINGER_ZOOM) {
                        sink.onZoom(0, true)
                    }
                    mode = Mode.THREE_FINGER_PENDING
                    altTabAccumX = 0f
                }
                4 -> {
                    if (mode == Mode.THREE_FINGER_ALTTAB) {
                        sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_RIGHT, TrackpadProtocol.PHASE_END, 0)
                    }
                    if (mode == Mode.THREE_FINGER_DRAG) {
                        releaseDragIfHeld()
                    }
                    mode = Mode.FOUR_FINGER_PENDING
                }
            }
            return
        }

        if (action == MotionEvent.ACTION_MOVE) {
            val cx = centroidX(event)
            val cy = centroidY(event)
            val dx = cx - lastX
            val dy = cy - lastY
            val totalDx = cx - startX
            val totalDy = cy - startY

            when (mode) {
                Mode.ONE_FINGER_MOVE, Mode.ONE_FINGER_DRAG -> {
                    if (count == 1) {
                        emitMove(dx, dy)
                    }
                }
                Mode.EDGE_SWIPE_PENDING -> {
                    val triggered = when (edgeSide) {
                        1 -> totalDx > swipeThreshold
                        2 -> totalDx < -swipeThreshold
                        3 -> totalDy > swipeThreshold
                        else -> false
                    }
                    if (triggered) {
                        mode = Mode.EDGE_SWIPE_DONE
                        when (edgeSide) {
                            1 -> {
                                sink.onGesture(TrackpadProtocol.GEST_EDGE_LEFT, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Edge: Back")
                            }
                            2 -> {
                                sink.onGesture(TrackpadProtocol.GEST_EDGE_RIGHT, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Edge: Notifications")
                            }
                            3 -> {
                                sink.onGesture(TrackpadProtocol.GEST_EDGE_TOP, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Edge: Maximize")
                            }
                        }
                        sink.onHaptic(HapticKind.GESTURE)
                    } else if (hypot(totalDx, totalDy) > tapSlop * 2f && count == 1) {
                        // Fall back cleanly to normal cursor movement if moving along edge
                        mode = Mode.ONE_FINGER_MOVE
                        emitMove(dx, dy)
                    }
                }
                Mode.TWO_FINGER_PENDING -> {
                    if (count >= 2) {
                        val span = computeSpan(event)
                        val spanDelta = abs(span - startSpan)
                        val moveDist = hypot(totalDx, totalDy)
                        if (spanDelta > pinchActivatePx && spanDelta > moveDist * 0.72f) {
                            mode = Mode.TWO_FINGER_ZOOM
                            lastSpan = span
                            sink.onHudHint("Pinch Zoom")
                        } else if (moveDist > tapSlop) {
                            mode = Mode.TWO_FINGER_SCROLL
                            lastSpan = span
                            emitScroll(dx, dy, event.eventTime)
                        }
                    }
                }
                Mode.TWO_FINGER_SCROLL -> {
                    if (count >= 2) {
                        emitScroll(dx, dy, event.eventTime)
                    }
                }
                Mode.TWO_FINGER_ZOOM -> {
                    if (count >= 2) {
                        val span = computeSpan(event)
                        val dSpan = span - lastSpan
                        lastSpan = span
                        val zoomDelta = ((dSpan / density) * 3.1f * settings.zoomSensitivity)
                            .roundToInt().coerceIn(-240, 240)
                        if (zoomDelta != 0) {
                            sink.onZoom(zoomDelta.toShort(), false)
                        }
                    }
                }
                Mode.THREE_FINGER_PENDING -> {
                    if (count >= 3) {
                        val dist = hypot(totalDx, totalDy)
                        if (settings.threeFingerDrag && dist > tapSlop) {
                            mode = Mode.THREE_FINGER_DRAG
                            dragButtonHeld = true
                            sink.onButton(TrackpadProtocol.BTN_LEFT, TrackpadProtocol.BTN_DOWN)
                            sink.onHaptic(HapticKind.CLICK)
                            sink.onHudHint("3-Finger Drag")
                        } else if (dist > swipeThreshold) {
                            if (abs(totalDx) >= abs(totalDy)) {
                                // Start continuous live Alt+Tab switcher!
                                mode = Mode.THREE_FINGER_ALTTAB
                                altTabAccumX = 0f
                                val gest = if (totalDx > 0) TrackpadProtocol.GEST_SWIPE_3_RIGHT else TrackpadProtocol.GEST_SWIPE_3_LEFT
                                sink.onGesture(gest, TrackpadProtocol.PHASE_BEGIN, 0)
                                sink.onHaptic(HapticKind.GESTURE)
                                sink.onHudHint("Alt+Tab Switcher")
                            } else {
                                mode = Mode.THREE_FINGER_DONE
                                if (totalDy < 0) {
                                    sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_UP, TrackpadProtocol.PHASE_INSTANT, 0)
                                    sink.onHudHint("Task View")
                                } else {
                                    sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_DOWN, TrackpadProtocol.PHASE_INSTANT, 0)
                                    sink.onHudHint("Show Desktop")
                                }
                                sink.onHaptic(HapticKind.GESTURE)
                            }
                        }
                    }
                }
                Mode.THREE_FINGER_ALTTAB -> {
                    if (count >= 3) {
                        altTabAccumX += dx
                        val steps = (altTabAccumX / altTabStepPx).toInt()
                        if (steps != 0) {
                            altTabAccumX -= steps * altTabStepPx
                            val gest = if (steps > 0) TrackpadProtocol.GEST_SWIPE_3_RIGHT else TrackpadProtocol.GEST_SWIPE_3_LEFT
                            sink.onGesture(gest, TrackpadProtocol.PHASE_UPDATE, steps.toShort())
                            sink.onHaptic(HapticKind.TAP)
                        }
                    }
                }
                Mode.THREE_FINGER_DRAG -> {
                    if (count >= 3) {
                        emitMove(dx, dy)
                    }
                }
                Mode.FOUR_FINGER_PENDING -> {
                    if (count >= 4 && hypot(totalDx, totalDy) > swipeThreshold) {
                        mode = Mode.FOUR_FINGER_DONE
                        if (abs(totalDx) >= abs(totalDy)) {
                            if (totalDx < 0) {
                                sink.onGesture(TrackpadProtocol.GEST_SWIPE_4_LEFT, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Next Desktop")
                            } else {
                                sink.onGesture(TrackpadProtocol.GEST_SWIPE_4_RIGHT, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Previous Desktop")
                            }
                        } else {
                            if (totalDy < 0) {
                                sink.onGesture(TrackpadProtocol.GEST_SWIPE_4_UP, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Task View")
                            } else {
                                sink.onGesture(TrackpadProtocol.GEST_SWIPE_4_DOWN, TrackpadProtocol.PHASE_INSTANT, 0)
                                sink.onHudHint("Show Desktop")
                            }
                        }
                        sink.onHaptic(HapticKind.GESTURE)
                    }
                }
                else -> {}
            }

            lastX = cx
            lastY = cy
            return
        }

        if (action == MotionEvent.ACTION_POINTER_UP) {
            if (mode == Mode.THREE_FINGER_ALTTAB && count <= 3) {
                sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_RIGHT, TrackpadProtocol.PHASE_END, 0)
                mode = Mode.THREE_FINGER_DONE
            } else if (mode == Mode.THREE_FINGER_DRAG && count <= 3) {
                releaseDragIfHeld()
                mode = Mode.THREE_FINGER_DONE
            } else if (mode == Mode.TWO_FINGER_ZOOM && count <= 2) {
                sink.onZoom(0, true)
                mode = Mode.THREE_FINGER_DONE
            }
            // Prevent jump when one finger lifts
            val liftedIdx = event.actionIndex
            var sumX = 0f
            var sumY = 0f
            var rem = 0
            for (i in 0 until count) {
                if (i == liftedIdx) continue
                sumX += event.getX(i)
                sumY += event.getY(i)
                rem++
            }
            if (rem > 0) {
                lastX = sumX / rem
                lastY = sumY / rem
            }
            return
        }

        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) {
            val elapsed = event.eventTime - gestureStartTime
            val totalMove = hypot(event.x - startX, event.y - startY)

            if (mode == Mode.THREE_FINGER_ALTTAB) {
                sink.onGesture(TrackpadProtocol.GEST_SWIPE_3_RIGHT, TrackpadProtocol.PHASE_END, 0)
            }
            if (mode == Mode.TWO_FINGER_ZOOM) {
                sink.onZoom(0, true)
            }
            if (mode == Mode.TWO_FINGER_SCROLL && settings.scrollInertia) {
                startInertia()
            }
            if (dragButtonHeld) {
                releaseDragIfHeld()
            } else if (action == MotionEvent.ACTION_UP && elapsed <= tapTimeoutMs) {
                when {
                    maxPointerCount == 1 && settings.tapToClick && totalMove <= tapSlop -> {
                        val dtTap = event.eventTime - lastSingleTapUpTime
                        val distTap = hypot(event.x - lastSingleTapX, event.y - lastSingleTapY)
                        if (dtTap in 1..doubleTapWindowMs && distTap < 36f * density) {
                            sink.onButton(TrackpadProtocol.BTN_LEFT, TrackpadProtocol.BTN_CLICK)
                            lastSingleTapUpTime = 0L
                        } else {
                            sink.onButton(TrackpadProtocol.BTN_LEFT, TrackpadProtocol.BTN_CLICK)
                            lastSingleTapUpTime = event.eventTime
                            lastSingleTapX = event.x
                            lastSingleTapY = event.y
                        }
                        sink.onHaptic(HapticKind.TAP)
                    }
                    maxPointerCount == 2 && mode == Mode.TWO_FINGER_PENDING -> {
                        sink.onGesture(TrackpadProtocol.GEST_TAP_2, TrackpadProtocol.PHASE_INSTANT, 0)
                        sink.onHaptic(HapticKind.TAP)
                        sink.onHudHint("Right Click")
                    }
                    maxPointerCount == 3 && mode == Mode.THREE_FINGER_PENDING -> {
                        sink.onGesture(TrackpadProtocol.GEST_TAP_3, TrackpadProtocol.PHASE_INSTANT, 0)
                        sink.onHaptic(HapticKind.GESTURE)
                        sink.onHudHint("Search")
                    }
                    maxPointerCount == 4 && mode == Mode.FOUR_FINGER_PENDING -> {
                        sink.onGesture(TrackpadProtocol.GEST_TAP_4, TrackpadProtocol.PHASE_INSTANT, 0)
                        sink.onHaptic(HapticKind.GESTURE)
                        sink.onHudHint("Quick Settings")
                    }
                }
            }

            mode = Mode.IDLE
            maxPointerCount = 0
            edgeSide = 0
        }
    }

    private fun handleClickpadHold(event: MotionEvent) {
        when (event.actionMasked) {
            MotionEvent.ACTION_POINTER_DOWN -> {
                val idx = event.actionIndex
                if (secondFingerPointerId == -1) {
                    secondFingerPointerId = event.getPointerId(idx)
                    secondFingerLastX = event.getX(idx)
                    secondFingerLastY = event.getY(idx)
                }
            }
            MotionEvent.ACTION_MOVE -> {
                if (secondFingerPointerId != -1) {
                    val idx = event.findPointerIndex(secondFingerPointerId)
                    if (idx >= 0) {
                        val x = event.getX(idx)
                        val y = event.getY(idx)
                        emitMove(x - secondFingerLastX, y - secondFingerLastY)
                        secondFingerLastX = x
                        secondFingerLastY = y
                    }
                } else {
                    // Allow subtle slide-drag with the button finger itself
                    val idx = event.findPointerIndex(clickpadPointerId)
                    if (idx >= 0) {
                        val x = event.getX(idx)
                        val y = event.getY(idx)
                        if (hypot(x - startX, y - startY) > tapSlop) {
                            emitMove(x - lastX, y - lastY)
                        }
                        lastX = x
                        lastY = y
                    }
                }
            }
            MotionEvent.ACTION_POINTER_UP -> {
                val liftedId = event.getPointerId(event.actionIndex)
                if (liftedId == secondFingerPointerId) {
                    secondFingerPointerId = -1
                } else if (liftedId == clickpadPointerId) {
                    sink.onButton(clickpadButton, TrackpadProtocol.BTN_UP)
                    sink.onClickpadZoneChanged(leftDown = false, rightDown = false)
                    clickpadPointerId = -1
                    secondFingerPointerId = -1
                    mode = Mode.ONE_FINGER_MOVE
                    val remIdx = if (event.actionIndex == 0 && event.pointerCount > 1) 1 else 0
                    lastX = event.getX(remIdx)
                    lastY = event.getY(remIdx)
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                sink.onButton(clickpadButton, TrackpadProtocol.BTN_UP)
                sink.onClickpadZoneChanged(leftDown = false, rightDown = false)
                clickpadPointerId = -1
                secondFingerPointerId = -1
                mode = Mode.IDLE
            }
        }
    }

    private fun emitMove(dxPx: Float, dyPx: Float) {
        val scale = (4f * settings.cursorSensitivity) / (density / 2.625f).coerceIn(0.75f, 1.85f)
        moveCarryX += dxPx * scale
        moveCarryY += dyPx * scale
        val qx = moveCarryX.toInt().coerceIn(-12000, 12000)
        val qy = moveCarryY.toInt().coerceIn(-12000, 12000)
        moveCarryX -= qx
        moveCarryY -= qy
        if (qx != 0 || qy != 0) {
            sink.onMove(qx.toShort(), qy.toShort())
        }
    }

    private fun emitScroll(dxPx: Float, dyPx: Float, eventTime: Long) {
        val factor = (3.4f * settings.scrollSensitivity) / (density / 2.625f).coerceIn(0.75f, 1.85f)
        val sx = (dxPx * factor).roundToInt().coerceIn(-600, 600)
        val sy = (dyPx * factor).roundToInt().coerceIn(-600, 600)
        if (sx != 0 || sy != 0) {
            sink.onScroll(sx.toShort(), sy.toShort())
            val dt = (eventTime - lastScrollEventTime).coerceIn(4L, 64L).toFloat()
            val instVx = sx * (16f / dt)
            val instVy = sy * (16f / dt)
            scrollVelX = scrollVelX * 0.45f + instVx * 0.55f
            scrollVelY = scrollVelY * 0.45f + instVy * 0.55f
            lastScrollEventTime = eventTime
        }
    }

    private fun startInertia() {
        val speed = hypot(scrollVelX, scrollVelY)
        if (speed < 4f) return
        val maxV = 220f
        if (speed > maxV) {
            val s = maxV / speed
            scrollVelX *= s
            scrollVelY *= s
        }
        inertiaRunning = true
        handler.removeCallbacks(inertiaTick)
        handler.postDelayed(inertiaTick, 16L)
    }

    private fun stopInertia() {
        inertiaRunning = false
        scrollVelX = 0f
        scrollVelY = 0f
        handler.removeCallbacks(inertiaTick)
    }

    private fun releaseDragIfHeld() {
        if (dragButtonHeld) {
            dragButtonHeld = false
            sink.onButton(TrackpadProtocol.BTN_LEFT, TrackpadProtocol.BTN_UP)
        }
    }

    private fun centroidX(e: MotionEvent): Float {
        var sum = 0f
        for (i in 0 until e.pointerCount) sum += e.getX(i)
        return sum / e.pointerCount
    }

    private fun centroidY(e: MotionEvent): Float {
        var sum = 0f
        for (i in 0 until e.pointerCount) sum += e.getY(i)
        return sum / e.pointerCount
    }

    private fun computeSpan(e: MotionEvent): Float {
        if (e.pointerCount < 2) return 0f
        return hypot(e.getX(0) - e.getX(1), e.getY(0) - e.getY(1))
    }
}
