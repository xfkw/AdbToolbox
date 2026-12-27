package com.xfkw.adbtoolbox.core

import android.content.Context
import com.xfkw.adbtoolbox.model.CommandSnippet
import com.xfkw.adbtoolbox.model.SavedDevice
import org.json.JSONArray
import org.json.JSONObject

class AppPrefs(context: Context) {

    private val prefs = context.getSharedPreferences("adbtoolbox_prefs", Context.MODE_PRIVATE)

    var themeMode: String
        get() = prefs.getString("theme_mode", "Dark") ?: "Dark"
        set(value) = prefs.edit().putString("theme_mode", value).apply()

    var scanPort: Int
        get() = prefs.getInt("scan_port", 5555)
        set(value) = prefs.edit().putInt("scan_port", value).apply()

    fun getSavedDevices(): List<SavedDevice> {
        val raw = prefs.getString("saved_devices", "[]") ?: "[]"
        return try {
            val arr = JSONArray(raw)
            (0 until arr.length()).map { i ->
                val o = arr.getJSONObject(i)
                SavedDevice(o.optString("name"), o.optString("address"), o.optLong("last"))
            }.sortedByDescending { it.lastConnected }
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun upsertSavedDevice(address: String, name: String? = null) {
        val clean = address.trim()
        if (clean.isEmpty()) return
        val list = getSavedDevices().toMutableList()
        val idx = list.indexOfFirst { it.address.equals(clean, ignoreCase = true) }
        if (idx >= 0) {
            val old = list[idx]
            list[idx] = old.copy(
                name = if (!name.isNullOrBlank()) name.trim() else old.name,
                lastConnected = System.currentTimeMillis()
            )
        } else {
            list += SavedDevice(name?.trim()?.ifEmpty { clean } ?: clean, clean, System.currentTimeMillis())
        }
        saveDevices(list)
    }

    fun removeSavedDevice(address: String) {
        saveDevices(getSavedDevices().filterNot { it.address.equals(address, ignoreCase = true) })
    }

    private fun saveDevices(list: List<SavedDevice>) {
        val arr = JSONArray()
        list.forEach { d ->
            arr.put(JSONObject().apply {
                put("name", d.name)
                put("address", d.address)
                put("last", d.lastConnected)
            })
        }
        prefs.edit().putString("saved_devices", arr.toString()).apply()
    }

    fun defaultSnippets(): List<CommandSnippet> = listOf(
        CommandSnippet("分辨率/DPI", "wm size && wm density"),
        CommandSnippet("恢复默认显示", "wm size reset && wm density reset"),
        CommandSnippet("设备 IP", "ip -f inet addr show"),
        CommandSnippet("系统属性", "getprop ro.product.manufacturer && getprop ro.product.model && getprop ro.build.version.release"),
        CommandSnippet("存储空间", "df -h /data /sdcard"),
        CommandSnippet("打开设置", "am start -a android.settings.SETTINGS"),
        CommandSnippet("开发者选项", "am start -a android.settings.APPLICATION_DEVELOPMENT_SETTINGS"),
        CommandSnippet("重启系统", "reboot")
    )
}
