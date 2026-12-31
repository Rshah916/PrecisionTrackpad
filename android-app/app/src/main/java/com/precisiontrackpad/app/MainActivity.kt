package com.precisiontrackpad.app

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.HapticFeedbackConstants
import android.view.LayoutInflater
import android.view.View
import android.view.WindowManager
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.ListView
import android.widget.SeekBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.switchmaterial.SwitchMaterial
import com.precisiontrackpad.app.bluetooth.BluetoothTrackpadClient
import com.precisiontrackpad.app.databinding.ActivityMainBinding
import com.precisiontrackpad.app.input.MultiTouchGestureEngine
import com.precisiontrackpad.app.protocol.TrackpadProtocol
import com.precisiontrackpad.app.settings.AppSettings

class MainActivity : AppCompatActivity(),
    BluetoothTrackpadClient.Listener,
    MultiTouchGestureEngine.EventSink {

    private lateinit var binding: ActivityMainBinding
    private lateinit var settings: AppSettings
    private lateinit var btClient: BluetoothTrackpadClient
    private lateinit var gestureEngine: MultiTouchGestureEngine
    private var vibrator: Vibrator? = null
    private var autoReconnectAttempted = false

    private val btPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) { grants ->
        val ok = grants.values.all { it }
        if (ok) {
            openDevicePicker()
        } else {
            Toast.makeText(this, "Bluetooth permission is needed to connect to your laptop.", Toast.LENGTH_LONG).show()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)

        settings = AppSettings(this)
        btClient = BluetoothTrackpadClient(this)
        btClient.listener = this

        vibrator = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            (getSystemService(VIBRATOR_MANAGER_SERVICE) as? VibratorManager)?.defaultVibrator
        } else {
            @Suppress("DEPRECATION")
            getSystemService(VIBRATOR_SERVICE) as? Vibrator
        }

        gestureEngine = MultiTouchGestureEngine(settings, resources.displayMetrics.density, this)
        binding.trackpadView.gestureEngine = gestureEngine
        binding.trackpadView.showClickpadButtons = settings.showClickpadButtons

        applyKeepScreenOn()
        setupToolbar()
        updateConnectionUi(BluetoothTrackpadClient.State.DISCONNECTED, null, "Tap Connect to choose your laptop")
    }

    override fun onResume() {
        super.onResume()
        if (!autoReconnectAttempted &&
            settings.autoReconnect &&
            !btClient.isConnected() &&
            hasBluetoothPermissions() &&
            btClient.isBluetoothEnabled()
        ) {
            val lastAddr = settings.lastDeviceAddress
            if (!lastAddr.isNullOrEmpty()) {
                autoReconnectAttempted = true
                btClient.connectByAddress(lastAddr)
            }
        }
    }

    override fun onDestroy() {
        gestureEngine.cancelAll()
        btClient.disconnect(sendBye = true)
        super.onDestroy()
    }

    private fun setupToolbar() {
        binding.btnConnect.setOnClickListener {
            if (btClient.isConnected()) {
                btClient.disconnect(sendBye = true)
            } else {
                ensureBluetoothAndPickDevice()
            }
        }

        binding.btnKeyboard.setOnClickListener { openKeyboardMediaSheet() }
        binding.btnSettings.setOnClickListener { openSettingsSheet() }

        binding.btnBack.setOnClickListener {
            btClient.sendButton(TrackpadProtocol.BTN_BACK, TrackpadProtocol.BTN_CLICK)
            onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
        }
        binding.btnForward.setOnClickListener {
            btClient.sendButton(TrackpadProtocol.BTN_FORWARD, TrackpadProtocol.BTN_CLICK)
            onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
        }
        binding.btnTaskView.setOnClickListener {
            btClient.sendMedia(TrackpadProtocol.MEDIA_TASK_VIEW)
            onHaptic(MultiTouchGestureEngine.HapticKind.GESTURE)
            binding.trackpadView.showHudHint("Task View")
        }
        binding.btnDesktop.setOnClickListener {
            btClient.sendMedia(TrackpadProtocol.MEDIA_DESKTOP)
            onHaptic(MultiTouchGestureEngine.HapticKind.GESTURE)
            binding.trackpadView.showHudHint("Show Desktop")
        }
        binding.btnMiddleClick.setOnClickListener {
            btClient.sendButton(TrackpadProtocol.BTN_MIDDLE, TrackpadProtocol.BTN_CLICK)
            onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
            binding.trackpadView.showHudHint("Middle Click")
        }
    }

    private fun hasBluetoothPermissions(): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            ContextCompat.checkSelfPermission(this, Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED
        } else {
            true
        }
    }

    private fun ensureBluetoothAndPickDevice() {
        if (!hasBluetoothPermissions()) {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                btPermissionLauncher.launch(
                    arrayOf(Manifest.permission.BLUETOOTH_CONNECT, Manifest.permission.BLUETOOTH_SCAN)
                )
            }
            return
        }
        if (!btClient.isBluetoothEnabled()) {
            try {
                startActivity(Intent(BluetoothAdapter.ACTION_REQUEST_ENABLE))
            } catch (_: Exception) {
                Toast.makeText(this, "Please turn on Bluetooth first.", Toast.LENGTH_SHORT).show()
            }
            return
        }
        openDevicePicker()
    }

    @SuppressLint("MissingPermission")
    private fun openDevicePicker() {
        val dialog = BottomSheetDialog(this, R.style.Theme_PrecisionTrackpad_BottomSheet)
        val view = LayoutInflater.from(this).inflate(R.layout.sheet_devices, null)
        dialog.setContentView(view)

        val listView = view.findViewById<ListView>(R.id.listPairedDevices)
        val emptyText = view.findViewById<TextView>(R.id.txtNoDevices)
        val devices: List<BluetoothDevice> = btClient.getPairedDevices()

        if (devices.isEmpty()) {
            emptyText.visibility = View.VISIBLE
            listView.visibility = View.GONE
        } else {
            emptyText.visibility = View.GONE
            listView.visibility = View.VISIBLE
            val labels = devices.map { d ->
                val name = d.name ?: "Bluetooth Device"
                "$name\n${d.address}"
            }
            listView.adapter = ArrayAdapter(this, R.layout.item_device, R.id.txtDeviceItem, labels)
            listView.setOnItemClickListener { _, _, position, _ ->
                val dev = devices[position]
                settings.lastDeviceAddress = dev.address
                settings.lastDeviceName = dev.name ?: dev.address
                btClient.connect(dev)
                dialog.dismiss()
            }
        }

        dialog.show()
    }

    private fun openKeyboardMediaSheet() {
        val dialog = BottomSheetDialog(this, R.style.Theme_PrecisionTrackpad_BottomSheet)
        val view = LayoutInflater.from(this).inflate(R.layout.sheet_keyboard_media, null)
        dialog.setContentView(view)

        val editText = view.findViewById<EditText>(R.id.editSendText)
        view.findViewById<Button>(R.id.btnSendText).setOnClickListener {
            val txt = editText.text.toString()
            if (txt.isNotEmpty()) {
                btClient.sendText(txt)
                editText.text.clear()
                onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
            }
        }

        // Special keys
        view.findViewById<Button>(R.id.btnKeyEsc).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_ESCAPE) }
        view.findViewById<Button>(R.id.btnKeyTab).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_TAB) }
        view.findViewById<Button>(R.id.btnKeyEnter).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_ENTER) }
        view.findViewById<Button>(R.id.btnKeyBackspace).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_BACKSPACE) }
        view.findViewById<Button>(R.id.btnKeySpace).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_SPACE) }

        // Arrow keys
        view.findViewById<Button>(R.id.btnArrowLeft).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_LEFT) }
        view.findViewById<Button>(R.id.btnArrowUp).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_UP) }
        view.findViewById<Button>(R.id.btnArrowDown).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_DOWN) }
        view.findViewById<Button>(R.id.btnArrowRight).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_RIGHT) }

        // Shortcuts
        view.findViewById<Button>(R.id.btnCut).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_X, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnCopy).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_C, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnPaste).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_V, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnUndo).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_Z, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnCloseTab).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_W, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnNewTab).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_T, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnSelectAll).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_A, TrackpadProtocol.MOD_CTRL) }
        view.findViewById<Button>(R.id.btnFind).setOnClickListener { sendQuickKey(TrackpadProtocol.VK_F, TrackpadProtocol.MOD_CTRL) }

        // Media & System
        view.findViewById<Button>(R.id.btnPrev).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_PREV) }
        view.findViewById<Button>(R.id.btnPlayPause).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_PLAY_PAUSE) }
        view.findViewById<Button>(R.id.btnNext).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_NEXT) }
        view.findViewById<Button>(R.id.btnVolDown).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_VOL_DOWN) }
        view.findViewById<Button>(R.id.btnMute).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_MUTE) }
        view.findViewById<Button>(R.id.btnVolUp).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_VOL_UP) }
        view.findViewById<Button>(R.id.btnScreenshot).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_SCREENSHOT) }
        view.findViewById<Button>(R.id.btnEmoji).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_EMOJI) }
        view.findViewById<Button>(R.id.btnLock).setOnClickListener { sendQuickMedia(TrackpadProtocol.MEDIA_LOCK) }

        dialog.show()
    }

    private fun openSettingsSheet() {
        val dialog = BottomSheetDialog(this, R.style.Theme_PrecisionTrackpad_BottomSheet)
        val view = LayoutInflater.from(this).inflate(R.layout.sheet_settings, null)
        dialog.setContentView(view)

        bindSeek(view, R.id.seekCursor, R.id.txtCursorVal, settings.cursorSensitivity) {
            settings.cursorSensitivity = it
        }
        bindSeek(view, R.id.seekScroll, R.id.txtScrollVal, settings.scrollSensitivity) {
            settings.scrollSensitivity = it
        }
        bindSeek(view, R.id.seekZoom, R.id.txtZoomVal, settings.zoomSensitivity) {
            settings.zoomSensitivity = it
        }

        bindSwitch(view, R.id.swTapToClick, settings.tapToClick) { settings.tapToClick = it }
        bindSwitch(view, R.id.swDoubleTapDrag, settings.doubleTapDrag) { settings.doubleTapDrag = it }
        bindSwitch(view, R.id.swInertia, settings.scrollInertia) { settings.scrollInertia = it }
        bindSwitch(view, R.id.swClickpadButtons, settings.showClickpadButtons) {
            settings.showClickpadButtons = it
            binding.trackpadView.showClickpadButtons = it
        }
        bindSwitch(view, R.id.swThreeFingerDrag, settings.threeFingerDrag) { settings.threeFingerDrag = it }
        bindSwitch(view, R.id.swEdgeSwipes, settings.edgeSwipes) { settings.edgeSwipes = it }
        bindSwitch(view, R.id.swHaptics, settings.hapticsEnabled) { settings.hapticsEnabled = it }
        bindSwitch(view, R.id.swKeepScreenOn, settings.keepScreenOn) {
            settings.keepScreenOn = it
            applyKeepScreenOn()
        }
        bindSwitch(view, R.id.swAutoReconnect, settings.autoReconnect) { settings.autoReconnect = it }

        dialog.show()
    }

    private fun bindSeek(root: View, seekId: Int, valId: Int, initial: Float, onSave: (Float) -> Unit) {
        val seek = root.findViewById<SeekBar>(seekId)
        val label = root.findViewById<TextView>(valId)
        seek.max = 260 // 0.40x to 3.00x
        seek.progress = ((initial - 0.4f) * 100f).toInt().coerceIn(0, 260)
        label.text = String.format("%.2fx", initial)
        seek.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(sb: SeekBar?, progress: Int, fromUser: Boolean) {
                val v = 0.4f + (progress / 100f)
                label.text = String.format("%.2fx", v)
                if (fromUser) onSave(v)
            }
            override fun onStartTrackingTouch(sb: SeekBar?) {}
            override fun onStopTrackingTouch(sb: SeekBar?) {}
        })
    }

    private fun bindSwitch(root: View, id: Int, initial: Boolean, onSave: (Boolean) -> Unit) {
        val sw = root.findViewById<SwitchMaterial>(id)
        sw.isChecked = initial
        sw.setOnCheckedChangeListener { _, isChecked -> onSave(isChecked) }
    }

    private fun sendQuickKey(vk: Int, mods: Byte = 0) {
        btClient.sendKey(vk, mods, 2)
        onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
    }

    private fun sendQuickMedia(cmd: Byte) {
        btClient.sendMedia(cmd)
        onHaptic(MultiTouchGestureEngine.HapticKind.TAP)
    }

    private fun applyKeepScreenOn() {
        if (settings.keepScreenOn) {
            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        } else {
            window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    private fun updateConnectionUi(state: BluetoothTrackpadClient.State, deviceName: String?, message: String?) {
        when (state) {
            BluetoothTrackpadClient.State.CONNECTED -> {
                binding.statusDot.setBackgroundResource(R.drawable.dot_green)
                binding.txtStatus.text = deviceName ?: "Connected"
                binding.btnConnect.text = "Disconnect"
                onHaptic(MultiTouchGestureEngine.HapticKind.GESTURE)
            }
            BluetoothTrackpadClient.State.CONNECTING -> {
                binding.statusDot.setBackgroundResource(R.drawable.dot_amber)
                binding.txtStatus.text = message ?: "Connecting…"
                binding.btnConnect.text = "Cancel"
            }
            BluetoothTrackpadClient.State.DISCONNECTED -> {
                binding.statusDot.setBackgroundResource(R.drawable.dot_red)
                binding.txtStatus.text = message ?: "Not connected"
                binding.btnConnect.text = "Connect"
            }
        }
    }

    // BluetoothTrackpadClient.Listener
    override fun onStateChanged(state: BluetoothTrackpadClient.State, deviceName: String?, message: String?) {
        updateConnectionUi(state, deviceName, message)
        if (state == BluetoothTrackpadClient.State.DISCONNECTED && !message.isNullOrEmpty() && message.contains("Could not reach")) {
            Toast.makeText(this, message, Toast.LENGTH_LONG).show()
        }
    }

    // MultiTouchGestureEngine.EventSink
    override fun onMove(quarterPxX: Short, quarterPxY: Short) = btClient.sendMove(quarterPxX, quarterPxY)
    override fun onButton(button: Byte, action: Byte) = btClient.sendButton(button, action)
    override fun onScroll(dx: Short, dy: Short) = btClient.sendScroll(dx, dy)
    override fun onZoom(delta: Short, isEnd: Boolean) = btClient.sendZoom(delta, isEnd)
    override fun onGesture(gestureId: Byte, phase: Byte, param: Short) = btClient.sendGesture(gestureId, phase, param)
    override fun onHudHint(label: String) = binding.trackpadView.showHudHint(label)
    override fun onClickpadZoneChanged(leftDown: Boolean, rightDown: Boolean) =
        binding.trackpadView.setClickpadButtonState(leftDown, rightDown)

    override fun onHaptic(kind: MultiTouchGestureEngine.HapticKind) {
        if (!settings.hapticsEnabled) return
        val vib = vibrator
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q && vib != null && vib.hasVibrator()) {
            val effect = when (kind) {
                MultiTouchGestureEngine.HapticKind.TAP -> VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK)
                MultiTouchGestureEngine.HapticKind.CLICK -> VibrationEffect.createPredefined(VibrationEffect.EFFECT_CLICK)
                MultiTouchGestureEngine.HapticKind.GESTURE -> VibrationEffect.createPredefined(VibrationEffect.EFFECT_HEAVY_CLICK)
            }
            vib.vibrate(effect)
        } else {
            val h = when (kind) {
                MultiTouchGestureEngine.HapticKind.TAP -> HapticFeedbackConstants.CLOCK_TICK
                MultiTouchGestureEngine.HapticKind.CLICK -> HapticFeedbackConstants.VIRTUAL_KEY
                MultiTouchGestureEngine.HapticKind.GESTURE -> HapticFeedbackConstants.LONG_PRESS
            }
            binding.trackpadView.performHapticFeedback(h)
        }
    }
}
