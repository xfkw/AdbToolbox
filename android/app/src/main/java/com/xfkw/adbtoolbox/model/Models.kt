package com.xfkw.adbtoolbox.model

data class DeviceInfo(
    val address: String = "",
    val model: String = "未知设备",
    val androidVersion: String = "—",
    val sdkInt: Int = 0,
    val resolution: String = "",
    val resWidth: Int = 1080,
    val resHeight: Int = 1920,
    val dpi: Int = 0,
    val ipAddress: String = "",
    val isRooted: Boolean = false,
    val deviceCategory: String = "设备",
    val categoryIcon: String = "📱"
)

data class CpuSample(val total: Long, val idle: Long)

data class DeviceTelemetry(
    val cpuPercent: Float = 0f,
    val cpuText: String = "—",
    val memoryPercent: Float = 0f,
    val memoryText: String = "—",
    val storagePercent: Float = 0f,
    val storageText: String = "—",
    val hasBattery: Boolean = false,
    val batteryLevel: Int = -1,
    val temperatureC: Double = 0.0,
    val isCharging: Boolean = false,
    val batteryText: String = "—",
    val batteryDetailText: String = "等待设备数据",
    val uptimeText: String = "—",
    val lastUpdatedText: String = "—",
    val hasData: Boolean = false
)

data class AppInfo(
    val packageName: String,
    val apkPath: String,
    val isSystem: Boolean,
    val isDisabled: Boolean
) {
    val isThirdParty: Boolean get() = !isSystem
    val monogram: String
        get() {
            val last = packageName.split('.').lastOrNull { it.isNotEmpty() } ?: "A"
            return last.first().uppercaseChar().toString()
        }
    val monogramColorHex: Long
        get() {
            val palette = longArrayOf(
                0xFF0A84FF, 0xFF30D158, 0xFFFF9F0A, 0xFFBF5AF2,
                0xFFFF375F, 0xFF5E5CE6, 0xFF64D2FF, 0xFFFF6961
            )
            var h = 0
            for (c in packageName) h = (h * 31 + c.code) and 0x7FFFFFFF
            return palette[h % palette.size]
        }
}

data class RemoteFileItem(
    val name: String,
    val fullPath: String,
    val isDirectory: Boolean,
    val sizeText: String,
    val permissions: String,
    val modifiedTime: String
)

data class SavedDevice(
    val name: String,
    val address: String,
    val lastConnected: Long = System.currentTimeMillis()
)

data class CommandSnippet(
    val name: String,
    val command: String
)

data class UpdateCheckResult(
    val hasUpdate: Boolean,
    val currentVersion: String,
    val latestVersion: String,
    val releaseNotes: String = "",
    val releaseUrl: String = "https://github.com/xfkw/AdbToolbox",
    val error: String? = null
)
