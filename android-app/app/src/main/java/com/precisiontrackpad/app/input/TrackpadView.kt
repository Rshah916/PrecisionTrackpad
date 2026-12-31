package com.precisiontrackpad.app.input

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.os.Handler
import android.os.Looper
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View

class TrackpadView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null,
    defStyleAttr: Int = 0
) : View(context, attrs, defStyleAttr) {

    var showClickpadButtons: Boolean = true
        set(value) {
            field = value
            invalidate()
        }

    var clickpadSplitRatio: Float = 0.82f
        set(value) {
            field = value
            gestureEngine?.clickpadSplitRatio = value
            updateZoneRects(width, height)
            invalidate()
        }

    var gestureEngine: MultiTouchGestureEngine? = null

    private val density = resources.displayMetrics.density

    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val noisePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        alpha = 26
        isFilterBitmap = false
    }
    private var noiseBitmap: Bitmap? = null
    private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF323236.toInt()
        style = Paint.Style.STROKE
        strokeWidth = 1.0f * density
    }
    private val dividerPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF2E2E32.toInt()
        strokeWidth = 0.85f * density
    }
    private val zoneActivePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x1EFFFFFF
    }
    private val zoneLabelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFF636366.toInt()
        textSize = 10.5f * density
        letterSpacing = 0.08f
        textAlign = Paint.Align.CENTER
    }
    private val touchOuterPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x260A84FF
        style = Paint.Style.FILL
    }
    private val touchRingPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x660A84FF
        style = Paint.Style.STROKE
        strokeWidth = 1.2f * density
    }
    private val touchInnerPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xEEFFFFFF.toInt()
        style = Paint.Style.FILL
    }
    private val hudBgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xE62C2C2E.toInt()
    }
    private val hudStrokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0x44FFFFFF
        style = Paint.Style.STROKE
        strokeWidth = 0.8f * density
    }
    private val hudTextPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = 0xFFF5F5F7.toInt()
        textSize = 13f * density
        textAlign = Paint.Align.CENTER
        isFakeBoldText = true
    }

    private data class TouchDot(val x: Float, val y: Float)

    private val activeDots = ArrayList<TouchDot>(5)
    private var leftButtonDown = false
    private var rightButtonDown = false

    private var hudText: String? = null
    private var hudAlpha = 0f
    private val handler = Handler(Looper.getMainLooper())
    private val clearHudRunnable = Runnable {
        hudText = null
        hudAlpha = 0f
        invalidate()
    }

    private val surfaceRect = RectF()
    private val leftZoneRect = RectF()
    private val rightZoneRect = RectF()
    private val hudRect = RectF()

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        gestureEngine?.setViewSize(w, h)
        updateZoneRects(w, h)

        // Subtle Space Black Magic Trackpad anodized surface sheen
        bgPaint.shader = LinearGradient(
            0f, 0f, 0f, h.toFloat(),
            intArrayOf(0xFF1F1F23.toInt(), 0xFF17171A.toInt(), 0xFF121214.toInt()),
            floatArrayOf(0f, 0.45f, 1f),
            Shader.TileMode.CLAMP
        )

        if (noisePaint.shader == null) {
            val bmp = createNoiseTile(96)
            noiseBitmap = bmp
            noisePaint.shader = BitmapShader(bmp, Shader.TileMode.REPEAT, Shader.TileMode.REPEAT)
        }
    }

    private fun createNoiseTile(size: Int): Bitmap {
        val bmp = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val pixels = IntArray(size * size)
        var seed = 0x9E3779B9.toInt()
        for (i in pixels.indices) {
            seed = seed * 1664525 + 1013904223
            val v = (seed ushr 24) and 0xFF
            // Subtle monochrome grain centered around neutral grey
            val c = 110 + (v % 36)
            pixels[i] = Color.argb(255, c, c, c)
        }
        bmp.setPixels(pixels, 0, size, 0, 0, size, size)
        return bmp
    }

    private fun updateZoneRects(w: Int, h: Int) {
        val pad = 1f * density
        surfaceRect.set(pad, pad, w - pad, h - pad)
        val splitY = h * clickpadSplitRatio
        leftZoneRect.set(pad, splitY, w * 0.5f, h - pad)
        rightZoneRect.set(w * 0.5f, splitY, w - pad, h - pad)
    }

    fun setClickpadButtonState(leftDown: Boolean, rightDown: Boolean) {
        if (leftButtonDown != leftDown || rightButtonDown != rightDown) {
            leftButtonDown = leftDown
            rightButtonDown = rightDown
            invalidate()
        }
    }

    fun showHudHint(text: String) {
        hudText = text
        hudAlpha = 1f
        handler.removeCallbacks(clearHudRunnable)
        handler.postDelayed(clearHudRunnable, 950L)
        invalidate()
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        gestureEngine?.onTouchEvent(event)

        activeDots.clear()
        if (event.actionMasked != MotionEvent.ACTION_UP &&
            event.actionMasked != MotionEvent.ACTION_CANCEL
        ) {
            for (i in 0 until event.pointerCount) {
                activeDots.add(TouchDot(event.getX(i), event.getY(i)))
            }
        }
        invalidate()
        return true
    }

    override fun onDraw(canvas: Canvas) {
        val radius = 26f * density
        canvas.drawRoundRect(surfaceRect, radius, radius, bgPaint)
        canvas.drawRoundRect(surfaceRect, radius, radius, noisePaint)

        // Physical ClickPad bottom zones (clean Magic Trackpad style)
        if (showClickpadButtons) {
            val splitY = height * clickpadSplitRatio
            if (leftButtonDown) {
                canvas.drawRoundRect(leftZoneRect, 20f * density, 20f * density, zoneActivePaint)
            }
            if (rightButtonDown) {
                canvas.drawRoundRect(rightZoneRect, 20f * density, 20f * density, zoneActivePaint)
            }
            canvas.drawLine(22f * density, splitY, width - 22f * density, splitY, dividerPaint)
            canvas.drawLine(width * 0.5f, splitY + 14f * density, width * 0.5f, height - 16f * density, dividerPaint)

            val labelY = splitY + (height - splitY) * 0.55f
            canvas.drawText("LEFT", width * 0.25f, labelY, zoneLabelPaint)
            canvas.drawText("RIGHT", width * 0.75f, labelY, zoneLabelPaint)
        }

        // Hairline anodized aluminum rim
        canvas.drawRoundRect(surfaceRect, radius, radius, borderPaint)

        // Subtle Magic Trackpad active finger glow
        for (dot in activeDots) {
            canvas.drawCircle(dot.x, dot.y, 26f * density, touchOuterPaint)
            canvas.drawCircle(dot.x, dot.y, 17f * density, touchRingPaint)
            canvas.drawCircle(dot.x, dot.y, 5.5f * density, touchInnerPaint)
        }

        // Frosted floating pill HUD
        val label = hudText
        if (!label.isNullOrEmpty() && hudAlpha > 0f) {
            val textW = hudTextPaint.measureText(label)
            val pillW = textW + 36f * density
            val pillH = 34f * density
            val cx = width * 0.5f
            val cy = 36f * density
            hudRect.set(cx - pillW * 0.5f, cy - pillH * 0.5f, cx + pillW * 0.5f, cy + pillH * 0.5f)
            canvas.drawRoundRect(hudRect, pillH * 0.5f, pillH * 0.5f, hudBgPaint)
            canvas.drawRoundRect(hudRect, pillH * 0.5f, pillH * 0.5f, hudStrokePaint)
            val textBaseline = cy - (hudTextPaint.descent() + hudTextPaint.ascent()) * 0.5f
            canvas.drawText(label, cx, textBaseline, hudTextPaint)
        }
    }
}
