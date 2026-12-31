package com.precisiontrackpad.app.settings

import android.content.Context
import android.content.SharedPreferences

class AppSettings(context: Context) {
    private val prefs: SharedPreferences =
        context.getSharedPreferences("precision_trackpad_prefs", Context.MODE_PRIVATE)

    var cursorSensitivity: Float
        get() = prefs.getFloat("cursor_sensitivity", 1.25f)
        set(value) = prefs.edit().putFloat("cursor_sensitivity", value.coerceIn(0.4f, 3.0f)).apply()

    var scrollSensitivity: Float
        get() = prefs.getFloat("scroll_sensitivity", 1.15f)
        set(value) = prefs.edit().putFloat("scroll_sensitivity", value.coerceIn(0.4f, 3.0f)).apply()

    var zoomSensitivity: Float
        get() = prefs.getFloat("zoom_sensitivity", 1.1f)
        set(value) = prefs.edit().putFloat("zoom_sensitivity", value.coerceIn(0.4f, 3.0f)).apply()

    var tapToClick: Boolean
        get() = prefs.getBoolean("tap_to_click", true)
        set(value) = prefs.edit().putBoolean("tap_to_click", value).apply()

    var doubleTapDrag: Boolean
        get() = prefs.getBoolean("double_tap_drag", true)
        set(value) = prefs.edit().putBoolean("double_tap_drag", value).apply()

    var scrollInertia: Boolean
        get() = prefs.getBoolean("scroll_inertia", true)
        set(value) = prefs.edit().putBoolean("scroll_inertia", value).apply()

    var showClickpadButtons: Boolean
        get() = prefs.getBoolean("show_clickpad_buttons", true)
        set(value) = prefs.edit().putBoolean("show_clickpad_buttons", value).apply()

    var threeFingerDrag: Boolean
        get() = prefs.getBoolean("three_finger_drag", false)
        set(value) = prefs.edit().putBoolean("three_finger_drag", value).apply()

    var edgeSwipes: Boolean
        get() = prefs.getBoolean("edge_swipes", true)
        set(value) = prefs.edit().putBoolean("edge_swipes", value).apply()

    var hapticsEnabled: Boolean
        get() = prefs.getBoolean("haptics_enabled", true)
        set(value) = prefs.edit().putBoolean("haptics_enabled", value).apply()

    var keepScreenOn: Boolean
        get() = prefs.getBoolean("keep_screen_on", true)
        set(value) = prefs.edit().putBoolean("keep_screen_on", value).apply()

    var autoReconnect: Boolean
        get() = prefs.getBoolean("auto_reconnect", true)
        set(value) = prefs.edit().putBoolean("auto_reconnect", value).apply()

    var lastDeviceAddress: String?
        get() = prefs.getString("last_device_address", null)
        set(value) = prefs.edit().putString("last_device_address", value).apply()

    var lastDeviceName: String?
        get() = prefs.getString("last_device_name", null)
        set(value) = prefs.edit().putString("last_device_name", value).apply()
}
