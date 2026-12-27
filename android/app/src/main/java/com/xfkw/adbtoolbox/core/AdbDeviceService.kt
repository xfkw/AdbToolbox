package com.xfkw.adbtoolbox.core

import android.content.ContentResolver
import android.net.Uri
import com.xfkw.adbtoolbox.model.*
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Locale

class AdbDeviceService(private val client: AdbProtocolClient) {

    suspend fun fetchDeviceInfo(address: String): DeviceInfo {
        val props = client.shell(
            "getprop ro.product.model; echo ---; getprop ro.build.version.release; echo ---; getprop ro.build.version.sdk; echo ---; getprop ro.build.characteristics",
            8000
        )
        val sizeOut = client.shell("wm size; echo ---; wm density", 6000)
        val ipOut = client.shell("ip -f inet addr show wlan0; ip -f inet addr show eth0", 6000)
        val rootOut = client.shell("id; which su", 5000)
        val featuresOut = client.shell("pm list features", 8000).lowercase(Locale.ROOT)
        val batOut = client.shell("dumpsys battery", 6000)

        val segs = props.split("---").map { it.trim() }
        val model = segs.getOrNull(0)?.takeIf { it.isNotEmpty() } ?: address
        val androidVer = segs.getOrNull(1)?.takeIf { it.isNotEmpty() } ?: "—"
        val sdkInt = segs.getOrNull(2)?.toIntOrNull() ?: 0
        val characteristics = segs.getOrNull(3)?.lowercase(Locale.ROOT) ?: ""

        val sizeParts = sizeOut.split("---")
        val resText = sizeParts.getOrNull(0) ?: ""
        val ovSize = Regex("""Override size:\s*(\d+)x(\d+)""").find(resText)
        val phSize = Regex("""Physical size:\s*(\d+)x(\d+)""").find(resText)
        val chosen = ovSize ?: phSize
        val resW = chosen?.groupValues?.get(1)?.toIntOrNull() ?: 1080
        val resH = chosen?.groupValues?.get(2)?.toIntOrNull() ?: 1920
        val resolution = if (chosen != null) "${resW}x${resH}" else ""

        val dpiText = sizeParts.getOrNull(1) ?: ""
        val dpi = (Regex("""Override density:\s*(\d+)""").find(dpiText)
            ?: Regex("""Physical density:\s*(\d+)""").find(dpiText))
            ?.groupValues?.get(1)?.toIntOrNull() ?: 0

        val ip = Regex("""inet\s+(\d+\.\d+\.\d+\.\d+)/""").find(ipOut)?.groupValues?.get(1)
            ?: address.substringBefore(':')

        val isRooted = rootOut.contains("uid=0(") || rootOut.contains("/su")
        val noBat = Regex("""present:\s*false""", RegexOption.IGNORE_CASE).containsMatchIn(batOut)

        val (cat, icon) = when {
            featuresOut.contains("android.hardware.type.watch") || characteristics.contains("watch") -> "手表" to "⌚"
            featuresOut.contains("android.hardware.type.automotive") || characteristics.contains("automotive") -> "车机" to "🚗"
            featuresOut.contains("android.software.leanback") || featuresOut.contains("android.hardware.type.television")
                || characteristics.contains("tv") || characteristics.contains("box") || noBat -> "TV/盒子" to "📺"
            characteristics.contains("tablet") -> "平板" to "📟"
            else -> "手机" to "📱"
        }

        return DeviceInfo(
            address = address,
            model = model,
            androidVersion = androidVer,
            sdkInt = sdkInt,
            resolution = resolution,
            resWidth = resW,
            resHeight = resH,
            dpi = dpi,
            ipAddress = ip,
            isRooted = isRooted,
            deviceCategory = cat,
            categoryIcon = icon
        )
    }

    suspend fun fetchTelemetry(prevCpu: CpuSample?): Pair<DeviceTelemetry, CpuSample?> {
        val raw = client.shell(
            "echo ===STAT===; head -n 1 /proc/stat; echo ===MEM===; head -n 6 /proc/meminfo; echo ===DF===; df -k /data; echo ===BAT===; dumpsys battery; echo ===UP===; cat /proc/uptime",
            5000
        )

        val statSec = extractSection(raw, "===STAT===", "===MEM===")
        val memSec = extractSection(raw, "===MEM===", "===DF===")
        val dfSec = extractSection(raw, "===DF===", "===BAT===")
        val batSec = extractSection(raw, "===BAT===", "===UP===")
        val upSec = extractSection(raw, "===UP===", null)

        // CPU
        var nextCpu: CpuSample? = prevCpu
        var cpuPct = 0f
        var hasCpuDelta = false
        val cpuLine = statSec.lines().firstOrNull { it.trimStart().startsWith("cpu ") }
        if (cpuLine != null) {
            val nums = cpuLine.trim().split(Regex("""\s+""")).drop(1).mapNotNull { it.toLongOrNull() }
            if (nums.size >= 4) {
                val total = nums.sum()
                val idle = nums[3] + (nums.getOrNull(4) ?: 0L)
                nextCpu = CpuSample(total, idle)
                if (prevCpu != null) {
                    val td = total - prevCpu.total
                    val id = idle - prevCpu.idle
                    if (td > 0) {
                        cpuPct = ((td - id) * 100f / td).coerceIn(0f, 100f)
                        hasCpuDelta = true
                    }
                }
            }
        }

        // Memory
        val memTotal = parseMemKb(memSec, "MemTotal:")
        var memAvail = parseMemKb(memSec, "MemAvailable:")
        if (memAvail <= 0L) {
            memAvail = parseMemKb(memSec, "MemFree:") +
                parseMemKb(memSec, "Buffers:") +
                parseMemKb(memSec, "Cached:")
        }
        val (memPct, memText) = if (memTotal > 0) {
            val used = (memTotal - memAvail).coerceAtLeast(0L)
            (used * 100f / memTotal).coerceIn(0f, 100f) to
                String.format(Locale.US, "%.1f / %.1f GB", used / 1048576.0, memTotal / 1048576.0)
        } else 0f to "—"

        // Storage
        var storagePct = 0f
        var storageText = "—"
        for (line in dfSec.lines()) {
            val t = line.trim()
            if (t.isEmpty() || t.startsWith("Filesystem", ignoreCase = true)) continue
            val parts = t.split(Regex("""\s+"""))
            val totalKb = parts.getOrNull(1)?.toLongOrNull()
            val usedKb = parts.getOrNull(2)?.toLongOrNull()
            if (totalKb != null && usedKb != null && totalKb > 0) {
                storagePct = (usedKb * 100f / totalKb).coerceIn(0f, 100f)
                storageText = String.format(Locale.US, "%.1f / %.1f GB", usedKb / 1048576.0, totalKb / 1048576.0)
                break
            }
        }

        // Battery
        val present = Regex("""present:\s*(true|false)""", RegexOption.IGNORE_CASE)
            .find(batSec)?.groupValues?.get(1)?.equals("true", ignoreCase = true) ?: true
        val level = Regex("""level:\s*(\d+)""").find(batSec)?.groupValues?.get(1)?.toIntOrNull()?.coerceIn(0, 100) ?: -1
        val tempC = (Regex("""temperature:\s*(\d+)""").find(batSec)?.groupValues?.get(1)?.toIntOrNull() ?: 0) / 10.0
        val statusCode = Regex("""status:\s*(\d+)""").find(batSec)?.groupValues?.get(1)?.toIntOrNull() ?: 0
        val isCharging = statusCode == 2 || statusCode == 5
        val hasBattery = present && level >= 0

        // Uptime
        val upSecVal = Regex("""^(\d+(?:\.\d+)?)""").find(upSec.trim())?.groupValues?.get(1)?.toDoubleOrNull() ?: 0.0
        val totalSecs = upSecVal.toLong()
        val days = totalSecs / 86400
        val hours = (totalSecs % 86400) / 3600
        val mins = (totalSecs % 3600) / 60
        val uptimeText = when {
            days > 0 -> "${days}天 ${hours}小时 ${mins}分"
            hours > 0 -> "${hours}小时 ${mins}分"
            else -> "${mins}分 ${totalSecs % 60}秒"
        }

        val timeNow = java.text.SimpleDateFormat("HH:mm:ss", Locale.getDefault()).format(java.util.Date())
        val batText = if (hasBattery) "$level%${if (isCharging) " ⚡" else ""}" else "AC 供电"
        val batDetail = if (hasBattery) {
            if (tempC > 0) String.format(Locale.US, "温度 %.1f°C · 运行 %s", tempC, uptimeText) else "运行 $uptimeText"
        } else "TV/盒子模式 · 运行 $uptimeText"

        return DeviceTelemetry(
            cpuPercent = cpuPct,
            cpuText = if (hasCpuDelta) "${cpuPct.toInt()}%" else "—",
            memoryPercent = memPct,
            memoryText = memText,
            storagePercent = storagePct,
            storageText = storageText,
            hasBattery = hasBattery,
            batteryLevel = level,
            temperatureC = tempC,
            isCharging = isCharging,
            batteryText = batText,
            batteryDetailText = batDetail,
            uptimeText = uptimeText,
            lastUpdatedText = timeNow,
            hasData = true
        ) to nextCpu
    }

    suspend fun captureScreenshotBytes(): ByteArray {
        val raw = runCatching { client.execBinary("screencap -p", 15_000) }.getOrNull()
        if (raw != null && isPng(raw)) return raw
        val tmp = "/data/local/tmp/_adbtoolbox_sc.png"
        client.shell("screencap -p $tmp", 15_000)
        val out = ByteArrayOutputStream()
        try {
            client.syncPull(tmp, out)
        } finally {
            runCatching { client.shell("rm -f $tmp", 3000) }
        }
        val bytes = out.toByteArray()
        if (!isPng(bytes)) throw IllegalStateException("截屏数据无效（部分盒子受 DRM 保护无法截屏）")
        return bytes
    }

    suspend fun sendKeyEvent(code: Int) = client.shell("input keyevent $code", 5000)
    suspend fun sendTap(x: Int, y: Int) = client.shell("input tap $x $y", 5000)

    suspend fun sendText(text: String): String {
        if (text.any { it.code > 127 }) {
            return "标准 adb input text 仅支持英文/数字/符号"
        }
        val esc = text
            .replace("\\", "\\\\").replace("\"", "\\\"").replace(" ", "%s")
            .replace("&", "\\&").replace("|", "\\|").replace(";", "\\;")
            .replace("<", "\\<").replace(">", "\\>").replace("$", "\\$")
        client.shell("input text \"$esc\"", 8000)
        return "文本已发送到设备焦点"
    }

    suspend fun getForegroundApp(): Pair<String, String> {
        val out = client.shell("dumpsys window windows | grep -E 'mCurrentFocus|mFocusedApp'", 6000)
        val m = Regex("""([a-zA-Z0-9._]+)/([a-zA-Z0-9._$]+)""").find(out)
        if (m != null) {
            val pkg = m.groupValues[1]
            val act = if (m.groupValues[2].startsWith('.')) pkg + m.groupValues[2] else m.groupValues[2]
            return pkg to act
        }
        val out2 = client.shell("dumpsys activity activities | grep -E 'ResumedActivity'", 6000)
        val m2 = Regex("""([a-zA-Z0-9._]+)/([a-zA-Z0-9._$]+)""").find(out2)
        if (m2 != null) {
            val pkg = m2.groupValues[1]
            val act = if (m2.groupValues[2].startsWith('.')) pkg + m2.groupValues[2] else m2.groupValues[2]
            return pkg to act
        }
        return "未识别" to "—"
    }

    suspend fun setResolution(size: String) = client.shell("wm size ${size.trim().lowercase(Locale.ROOT)}", 6000)
    suspend fun resetResolution() = client.shell("wm size reset", 6000)
    suspend fun setDpi(dpi: Int) = client.shell("wm density $dpi", 6000)
    suspend fun resetDpi() = client.shell("wm density reset", 6000)
    suspend fun reboot(mode: String = "") = client.shell(if (mode.isBlank()) "reboot" else "reboot $mode", 6000)

    suspend fun setLayoutBounds(enabled: Boolean) =
        client.shell("setprop debug.layout ${if (enabled) "true" else "false"} && service call activity 1599295570", 6000)
    suspend fun setShowTouches(enabled: Boolean) =
        client.shell("settings put system show_touches ${if (enabled) 1 else 0}", 6000)
    suspend fun setStayAwake(enabled: Boolean) =
        client.shell("settings put global stay_on_while_plugged_in ${if (enabled) 7 else 0}", 6000)

    suspend fun getPackages(): List<AppInfo> {
        val allOut = client.shell("pm list packages -f", 20_000)
        val sysOut = client.shell("pm list packages -s", 15_000)
        val disOut = client.shell("pm list packages -d", 15_000)
        val sysSet = parsePkgSet(sysOut)
        val disSet = parsePkgSet(disOut)

        val result = mutableListOf<AppInfo>()
        for (raw in allOut.lines()) {
            val line = raw.trim()
            if (!line.startsWith("package:")) continue
            val body = line.removePrefix("package:")
            val eq = body.lastIndexOf('=')
            if (eq <= 0) continue
            val path = body.substring(0, eq).trim()
            val pkg = body.substring(eq + 1).trim()
            if (pkg.isNotEmpty()) {
                result += AppInfo(pkg, path, sysSet.contains(pkg), disSet.contains(pkg))
            }
        }
        return result.sortedWith(compareBy({ it.isSystem }, { it.packageName.lowercase(Locale.ROOT) }))
    }

    suspend fun installApk(
        contentResolver: ContentResolver,
        uri: Uri,
        fileSize: Long,
        replace: Boolean,
        downgrade: Boolean,
        grantPermissions: Boolean,
        sdkInt: Int,
        onProgress: (Int) -> Unit
    ): String {
        val tmpPath = "/data/local/tmp/_adbtoolbox_install.apk"
        contentResolver.openInputStream(uri)?.use { stream ->
            client.syncPush(stream, tmpPath, fileSize, onProgress = onProgress)
        } ?: throw IllegalStateException("无法读取所选 APK 文件")

        val flags = buildList {
            if (replace) add("-r")
            if (downgrade) add("-d")
            if (grantPermissions && (sdkInt == 0 || sdkInt >= 23)) add("-g")
        }.joinToString(" ")

        val out = client.shell("pm install $flags \"$tmpPath\"", 120_000)
        runCatching { client.shell("rm -f \"$tmpPath\"", 4000) }
        return if (out.contains("Success", ignoreCase = true)) "安装成功" else translateError(out)
    }

    suspend fun launchApp(pkg: String): String {
        val res = client.shell("monkey -p $pkg -c android.intent.category.LEANBACK_LAUNCHER 1", 8000)
        if (!res.contains("No activities found", ignoreCase = true)) return "已启动 $pkg (TV模式)"
        val res2 = client.shell("monkey -p $pkg -c android.intent.category.LAUNCHER 1", 8000)
        return if (!res2.contains("No activities found", ignoreCase = true)) "已启动 $pkg" else "未找到可启动入口"
    }

    suspend fun uninstallApp(pkg: String): String {
        val out = client.shell("pm uninstall $pkg", 20_000)
        return if (out.contains("Success", ignoreCase = true)) "已卸载 $pkg" else translateError(out)
    }

    suspend fun disableApp(pkg: String): String {
        var out = client.shell("pm disable-user --user 0 $pkg", 10_000)
        if (!out.contains("disabled", ignoreCase = true)) {
            out = client.shell("pm disable $pkg", 10_000)
        }
        return "已停用 $pkg"
    }

    suspend fun enableApp(pkg: String): String {
        client.shell("pm enable $pkg", 10_000)
        return "已恢复启用 $pkg"
    }

    suspend fun clearAppData(pkg: String): String {
        val out = client.shell("pm clear $pkg", 15_000)
        return if (out.contains("Success", ignoreCase = true)) "已清除数据：$pkg" else translateError(out)
    }

    suspend fun forceStopApp(pkg: String): String {
        client.shell("am force-stop $pkg", 8000)
        return "已强停：$pkg"
    }

    suspend fun listDirectory(path: String): List<RemoteFileItem> {
        val dir = if (path.endsWith('/')) path else "$path/"
        val out = client.shell("ls -la \"$dir\"", 15_000)
        val items = mutableListOf<RemoteFileItem>()
        val re = Regex("""^([dl\-][rwxstST\-]{9})\s+(?:\d+\s+)?\S+\s+\S+\s+(\d+)?\s*(\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2})\s+(.+)$""")
        for (raw in out.lines()) {
            val line = raw.trim()
            if (line.length < 10 || line.startsWith("total ")) continue
            if (line[0] !in charArrayOf('d', '-', 'l')) continue
            val m = re.find(line) ?: continue
            val perms = m.groupValues[1]
            var isDir = perms.startsWith('d')
            var name = m.groupValues[4]
            if (perms.startsWith('l')) {
                val arrow = name.indexOf(" -> ")
                if (arrow > 0) name = name.substring(0, arrow)
                isDir = true
            }
            if (name == "." || name == "..") continue
            val sizeStr = if (isDir) "" else formatBytes(m.groupValues[2].toLongOrNull() ?: 0L)
            items += RemoteFileItem(
                name = name,
                fullPath = "$dir$name${if (isDir) "/" else ""}",
                isDirectory = isDir,
                sizeText = sizeStr,
                permissions = perms,
                modifiedTime = m.groupValues[3]
            )
        }
        return items.sortedWith(compareByDescending<RemoteFileItem> { it.isDirectory }.thenBy { it.name.lowercase(Locale.ROOT) })
    }

    suspend fun makeDirectory(fullPath: String) = client.shell("mkdir -p \"$fullPath\"", 8000)
    suspend fun deleteRemote(fullPath: String, isDir: Boolean) =
        client.shell(if (isDir) "rm -rf \"${fullPath.trimEnd('/')}\"" else "rm -f \"$fullPath\"", 12_000)

    suspend fun uploadFile(
        contentResolver: ContentResolver,
        uri: Uri,
        fileName: String,
        remoteDir: String,
        size: Long
    ) {
        val dir = if (remoteDir.endsWith('/')) remoteDir else "$remoteDir/"
        contentResolver.openInputStream(uri)?.use { stream ->
            client.syncPush(stream, "$dir$fileName", size)
        } ?: throw IllegalStateException("无法读取文件")
    }

    suspend fun downloadFile(remotePath: String, destFile: File) {
        destFile.outputStream().use { out ->
            client.syncPull(remotePath.trimEnd('/'), out)
        }
    }

    suspend fun runCustomShell(cmd: String): String = client.shell(cmd, 25_000)

    private fun extractSection(text: String, start: String, end: String?): String {
        val s = text.indexOf(start)
        if (s < 0) return ""
        val after = s + start.length
        if (end == null) return text.substring(after)
        val e = text.indexOf(end, after)
        return if (e < 0) text.substring(after) else text.substring(after, e)
    }

    private fun parseMemKb(sec: String, key: String): Long =
        Regex("""${Regex.escape(key)}\s+(\d+)""").find(sec)?.groupValues?.get(1)?.toLongOrNull() ?: 0L

    private fun parsePkgSet(out: String): Set<String> =
        out.lines().map { it.trim() }.filter { it.startsWith("package:") }.map { it.removePrefix("package:").trim() }.toSet()

    private fun isPng(b: ByteArray): Boolean =
        b.size > 8 && b[0] == 0x89.toByte() && b[1] == 0x50.toByte() && b[2] == 0x4E.toByte() && b[3] == 0x47.toByte()

    private fun formatBytes(b: Long): String = when {
        b < 1024 -> "$b B"
        b < 1024 * 1024 -> String.format(Locale.US, "%.1f KB", b / 1024.0)
        b < 1024 * 1024 * 1024 -> String.format(Locale.US, "%.1f MB", b / 1048576.0)
        else -> String.format(Locale.US, "%.2f GB", b / 1073741824.0)
    }

    private fun translateError(raw: String): String = when {
        raw.contains("INSTALL_FAILED_VERSION_DOWNGRADE", true) -> "已存在更高版本，请勾选降级 (-d)"
        raw.contains("INSTALL_FAILED_NO_MATCHING_ABIS", true) -> "CPU 架构不匹配"
        raw.contains("INSTALL_FAILED_INSUFFICIENT_STORAGE", true) -> "设备存储空间不足"
        raw.contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", true) -> "签名不一致，请先卸载原应用"
        else -> raw.trim().ifEmpty { "操作失败" }
    }
}
