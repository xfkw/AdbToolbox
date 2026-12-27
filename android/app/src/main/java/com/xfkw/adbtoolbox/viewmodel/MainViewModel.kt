package com.xfkw.adbtoolbox.viewmodel

import android.app.Application
import android.content.ClipData
import android.content.ClipboardManager
import android.content.ContentValues
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.xfkw.adbtoolbox.core.*
import com.xfkw.adbtoolbox.model.*
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.io.File

class MainViewModel(application: Application) : AndroidViewModel(application) {

    private val ctx = application.applicationContext
    private val keyManager = AdbKeyManager(ctx)
    private val client = AdbProtocolClient(keyManager)
    private val service = AdbDeviceService(client)
    val prefs = AppPrefs(ctx)

    // Theme
    private val _themeMode = MutableStateFlow(prefs.themeMode)
    val themeMode: StateFlow<String> = _themeMode.asStateFlow()

    // Status & Busy
    private val _statusMessage = MutableStateFlow("未连接设备，点击顶部「连接设备」开始")
    val statusMessage: StateFlow<String> = _statusMessage.asStateFlow()
    private val _isBusy = MutableStateFlow(false)
    val isBusy: StateFlow<Boolean> = _isBusy.asStateFlow()

    // Connection
    private val _isConnected = MutableStateFlow(false)
    val isConnected: StateFlow<Boolean> = _isConnected.asStateFlow()
    private val _deviceInfo = MutableStateFlow<DeviceInfo?>(null)
    val deviceInfo: StateFlow<DeviceInfo?> = _deviceInfo.asStateFlow()
    private val _localLanIp = MutableStateFlow(LanScanner.getBestLocalLanIp())
    val localLanIp: StateFlow<String> = _localLanIp.asStateFlow()
    private val _savedDevices = MutableStateFlow(prefs.getSavedDevices())
    val savedDevices: StateFlow<List<SavedDevice>> = _savedDevices.asStateFlow()
    private val _isScanning = MutableStateFlow(false)
    val isScanning: StateFlow<Boolean> = _isScanning.asStateFlow()
    private val _scanProgressText = MutableStateFlow("")
    val scanProgressText: StateFlow<String> = _scanProgressText.asStateFlow()
    private val _scanResults = MutableStateFlow<List<String>>(emptyList())
    val scanResults: StateFlow<List<String>> = _scanResults.asStateFlow()
    private val _showConnectSheet = MutableStateFlow(false)
    val showConnectSheet: StateFlow<Boolean> = _showConnectSheet.asStateFlow()

    // Telemetry
    private val _telemetry = MutableStateFlow(DeviceTelemetry())
    val telemetry: StateFlow<DeviceTelemetry> = _telemetry.asStateFlow()
    private val _isLiveMonitor = MutableStateFlow(true)
    val isLiveMonitor: StateFlow<Boolean> = _isLiveMonitor.asStateFlow()
    private var telemetryJob: Job? = null
    private var lastCpu: CpuSample? = null

    // Screenshot / Foreground
    private val _screenshot = MutableStateFlow<Bitmap?>(null)
    val screenshot: StateFlow<Bitmap?> = _screenshot.asStateFlow()
    private val _fgPackage = MutableStateFlow("—")
    val fgPackage: StateFlow<String> = _fgPackage.asStateFlow()
    private val _fgActivity = MutableStateFlow("—")
    val fgActivity: StateFlow<String> = _fgActivity.asStateFlow()

    // Apps
    private val _allApps = MutableStateFlow<List<AppInfo>>(emptyList())
    val allApps: StateFlow<List<AppInfo>> = _allApps.asStateFlow()
    private val _installProgress = MutableStateFlow(0)
    val installProgress: StateFlow<Int> = _installProgress.asStateFlow()

    // Files
    private val _currentPath = MutableStateFlow("/sdcard/")
    val currentPath: StateFlow<String> = _currentPath.asStateFlow()
    private val _fileItems = MutableStateFlow<List<RemoteFileItem>>(emptyList())
    val fileItems: StateFlow<List<RemoteFileItem>> = _fileItems.asStateFlow()

    // Console & Logcat
    private val _consoleOutput = MutableStateFlow("")
    val consoleOutput: StateFlow<String> = _consoleOutput.asStateFlow()
    private val _commandHistory = mutableListOf<String>()
    private var historyIndex = -1
    private val _logcatRunning = MutableStateFlow(false)
    val logcatRunning: StateFlow<Boolean> = _logcatRunning.asStateFlow()
    private val _logcatLines = MutableStateFlow<List<String>>(emptyList())
    val logcatLines: StateFlow<List<String>> = _logcatLines.asStateFlow()
    private var logcatJob: Job? = null

    // Update
    private val _updateStatus = MutableStateFlow("点击「检查更新」获取 GitHub 最新版本")
    val updateStatus: StateFlow<String> = _updateStatus.asStateFlow()
    private val _updateResult = MutableStateFlow<UpdateCheckResult?>(null)
    val updateResult: StateFlow<UpdateCheckResult?> = _updateResult.asStateFlow()

    fun setThemeMode(mode: String) {
        prefs.themeMode = mode
        _themeMode.value = mode
    }

    fun toggleTheme() {
        val next = if (_themeMode.value == "Light") "Dark" else "Light"
        setThemeMode(next)
    }

    fun setShowConnectSheet(show: Boolean) {
        if (show) _localLanIp.value = LanScanner.getBestLocalLanIp()
        _showConnectSheet.value = show
    }

    fun refreshLocalLanIp() {
        _localLanIp.value = LanScanner.getBestLocalLanIp()
        _statusMessage.value = "本机局域网 IP：${_localLanIp.value}"
    }

    fun scanLan() {
        if (_isScanning.value) return
        _isScanning.value = true
        _scanResults.value = emptyList()
        val port = prefs.scanPort
        _scanProgressText.value = "正在扫描局域网 $port 端口（含真实 ADB 握手验证）..."
        viewModelScope.launch {
            try {
                val hits = LanScanner.scanAdbDevices(port) { done, total, hit ->
                    _scanProgressText.value = "扫描中：$done / $total"
                    if (hit != null) {
                        val cur = _scanResults.value
                        if (!cur.contains(hit)) _scanResults.value = cur + hit
                    }
                }
                _scanProgressText.value = if (hits.isNotEmpty()) {
                    "扫描完成，发现 ${hits.size} 台真实 ADB 设备"
                } else {
                    "扫描完成，未发现开启 $port 端口的 ADB 设备"
                }
            } catch (e: Exception) {
                _scanProgressText.value = "扫描失败：${e.message}"
            } finally {
                _isScanning.value = false
            }
        }
    }

    fun connect(rawAddress: String) {
        val addr = rawAddress.trim().let { if (it.contains(':')) it else "$it:${prefs.scanPort}" }
        val host = addr.substringBefore(':')
        val port = addr.substringAfter(':').toIntOrNull() ?: 5555

        runBusy("正在连接 $addr ...") {
            client.connect(host, port) { msg -> _statusMessage.value = msg }
            prefs.upsertSavedDevice(addr)
            _savedDevices.value = prefs.getSavedDevices()
            _isConnected.value = true
            _showConnectSheet.value = false

            val info = service.fetchDeviceInfo(addr)
            _deviceInfo.value = info
            prefs.upsertSavedDevice(addr, info.model)
            _savedDevices.value = prefs.getSavedDevices()
            _statusMessage.value = "已连接：${info.categoryIcon} ${info.model}"
            lastCpu = null
            startTelemetryLoop()
        }
    }

    fun disconnect() {
        stopTelemetryLoop()
        stopLogcat()
        client.disconnect()
        _isConnected.value = false
        _deviceInfo.value = null
        _telemetry.value = DeviceTelemetry()
        _screenshot.value = null
        _allApps.value = emptyList()
        _fileItems.value = emptyList()
        _statusMessage.value = "已断开连接"
    }

    fun toggleLiveMonitor() {
        val next = !_isLiveMonitor.value
        _isLiveMonitor.value = next
        if (next && _isConnected.value) startTelemetryLoop() else stopTelemetryLoop()
    }

    private fun startTelemetryLoop() {
        stopTelemetryLoop()
        if (!_isLiveMonitor.value || !_isConnected.value) return
        telemetryJob = viewModelScope.launch(Dispatchers.IO) {
            while (isActive && client.isConnected && _isLiveMonitor.value) {
                try {
                    val (t, nextCpu) = service.fetchTelemetry(lastCpu)
                    lastCpu = nextCpu
                    _telemetry.value = t
                } catch (_: Exception) {
                    if (!client.isConnected) {
                        _isConnected.value = false
                        _statusMessage.value = "设备连接已断开"
                        break
                    }
                }
                delay(2500)
            }
        }
    }

    private fun stopTelemetryLoop() {
        telemetryJob?.cancel()
        telemetryJob = null
    }

    fun captureScreenshot() = runConnected("正在截取屏幕...") {
        val bytes = service.captureScreenshotBytes()
        val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
        _screenshot.value = bmp
        _statusMessage.value = "已刷新实时画面"
    }

    fun saveScreenshotToGallery() {
        val bmp = _screenshot.value ?: run {
            _statusMessage.value = "请先点击「截取画面」"
            return
        }
        viewModelScope.launch(Dispatchers.IO) {
            try {
                val name = "adb_sc_${System.currentTimeMillis()}.png"
                val cv = ContentValues().apply {
                    put(MediaStore.Images.Media.DISPLAY_NAME, name)
                    put(MediaStore.Images.Media.MIME_TYPE, "image/png")
                    if (Build.VERSION.SDK_INT >= 29) {
                        put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/AdbToolbox")
                    }
                }
                val uri = ctx.contentResolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, cv)
                if (uri != null) {
                    ctx.contentResolver.openOutputStream(uri)?.use { out ->
                        bmp.compress(Bitmap.CompressFormat.PNG, 100, out)
                    }
                    _statusMessage.value = "截图已保存到相册 Pictures/AdbToolbox/"
                }
            } catch (e: Exception) {
                _statusMessage.value = "保存失败：${e.message}"
            }
        }
    }

    fun tapNormalized(nx: Float, ny: Float) {
        val info = _deviceInfo.value ?: return
        val x = (nx * info.resWidth).toInt().coerceIn(0, info.resWidth)
        val y = (ny * info.resHeight).toInt().coerceIn(0, info.resHeight)
        viewModelScope.launch(Dispatchers.IO) {
            runCatching {
                service.sendTap(x, y)
                delay(350)
                val bytes = service.captureScreenshotBytes()
                _screenshot.value = BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
            }
        }
    }

    fun sendKey(code: Int) = viewModelScope.launch(Dispatchers.IO) {
        if (!client.isConnected) return@launch
        runCatching { service.sendKeyEvent(code) }
            .onFailure { _statusMessage.value = "按键失败：${it.message}" }
    }

    fun sendText(text: String) = runConnected("正在发送文本...") {
        _statusMessage.value = service.sendText(text)
    }

    fun refreshForegroundApp() = runConnected("获取前台应用...") {
        val (pkg, act) = service.getForegroundApp()
        _fgPackage.value = pkg
        _fgActivity.value = act
        _statusMessage.value = "前台应用：$pkg"
    }

    fun applyResolution(size: String) = runConnected("正在修改分辨率...") {
        service.setResolution(size)
        _deviceInfo.value = service.fetchDeviceInfo(_deviceInfo.value?.address ?: "")
        _statusMessage.value = "分辨率已改为 $size"
    }

    fun resetResolution() = runConnected("正在恢复默认分辨率...") {
        service.resetResolution()
        _deviceInfo.value = service.fetchDeviceInfo(_deviceInfo.value?.address ?: "")
        _statusMessage.value = "已恢复默认分辨率"
    }

    fun applyDpi(dpiStr: String) {
        val dpi = dpiStr.trim().toIntOrNull()
        if (dpi == null || dpi !in 80..800) {
            _statusMessage.value = "请输入 80~800 之间的 DPI"
            return
        }
        runConnected("正在修改 DPI...") {
            service.setDpi(dpi)
            _deviceInfo.value = service.fetchDeviceInfo(_deviceInfo.value?.address ?: "")
            _statusMessage.value = "DPI 已改为 $dpi"
        }
    }

    fun resetDpi() = runConnected("正在恢复默认 DPI...") {
        service.resetDpi()
        _deviceInfo.value = service.fetchDeviceInfo(_deviceInfo.value?.address ?: "")
        _statusMessage.value = "已恢复默认 DPI"
    }

    fun toggleLayoutBounds(enabled: Boolean) = runConnected("切换布局边界...") {
        service.setLayoutBounds(enabled)
        _statusMessage.value = "布局边界已${if (enabled) "开启" else "关闭"}"
    }

    fun toggleShowTouches(enabled: Boolean) = runConnected("切换点击位置...") {
        service.setShowTouches(enabled)
        _statusMessage.value = "显示点击位置已${if (enabled) "开启" else "关闭"}"
    }

    fun toggleStayAwake(enabled: Boolean) = runConnected("切换保持亮屏...") {
        service.setStayAwake(enabled)
        _statusMessage.value = "充电保持亮屏已${if (enabled) "开启" else "关闭"}"
    }

    fun reboot(mode: String = "") = runConnected("发送重启指令...") {
        service.reboot(mode)
        _statusMessage.value = "已发送重启指令"
    }

    // Apps
    fun refreshApps() = runConnected("读取应用列表...") {
        val list = service.getPackages()
        _allApps.value = list
        _statusMessage.value = "已加载 ${list.size} 个应用"
    }

    fun installApkFromUri(uri: Uri, replace: Boolean, downgrade: Boolean, grant: Boolean) {
        val (name, size) = queryUriMeta(uri)
        runConnected("正在推送 $name ...") {
            _installProgress.value = 0
            val sdk = _deviceInfo.value?.sdkInt ?: 0
            val msg = service.installApk(ctx.contentResolver, uri, size, replace, downgrade, grant, sdk) { p ->
                _installProgress.value = p
                _statusMessage.value = "正在上传 $name ($p%)..."
            }
            _installProgress.value = 100
            _statusMessage.value = "$name：$msg"
            if (msg == "安装成功" && _allApps.value.isNotEmpty()) {
                _allApps.value = service.getPackages()
            }
        }
    }

    fun launchApp(pkg: String) = runConnected("启动 $pkg ...") {
        _statusMessage.value = service.launchApp(pkg)
    }

    fun toggleDisableApp(app: AppInfo) = runConnected(if (app.isDisabled) "恢复 ${app.packageName}..." else "冻结 ${app.packageName}...") {
        val msg = if (app.isDisabled) service.enableApp(app.packageName) else service.disableApp(app.packageName)
        _allApps.value = _allApps.value.map {
            if (it.packageName == app.packageName) it.copy(isDisabled = !it.isDisabled) else it
        }
        _statusMessage.value = msg
    }

    fun forceStopApp(pkg: String) = runConnected("强停 $pkg ...") {
        _statusMessage.value = service.forceStopApp(pkg)
    }

    fun clearAppData(pkg: String) = runConnected("清除 $pkg 数据...") {
        _statusMessage.value = service.clearAppData(pkg)
    }

    fun uninstallApp(pkg: String) = runConnected("卸载 $pkg ...") {
        val msg = service.uninstallApp(pkg)
        if (msg.startsWith("已卸载")) {
            _allApps.value = _allApps.value.filterNot { it.packageName == pkg }
        }
        _statusMessage.value = msg
    }

    // Files
    fun navigateFiles(path: String = _currentPath.value) = runConnected("读取目录...") {
        val target = if (path.endsWith('/')) path else "$path/"
        val list = service.listDirectory(target)
        _currentPath.value = target
        _fileItems.value = list
        _statusMessage.value = "共 ${list.size} 项：$target"
    }

    fun goUpDirectory() {
        val trimmed = _currentPath.value.trimEnd('/')
        if (trimmed.isEmpty() || trimmed == "/") return
        val parent = trimmed.substringBeforeLast('/').ifEmpty { "" } + "/"
        navigateFiles(parent)
    }

    fun createFolder(name: String) {
        if (name.isBlank()) return
        runConnected("创建目录 $name ...") {
            service.makeDirectory("${_currentPath.value}${name.trim()}")
            _fileItems.value = service.listDirectory(_currentPath.value)
            _statusMessage.value = "已创建目录：$name"
        }
    }

    fun deleteRemoteItem(item: RemoteFileItem) = runConnected("删除 ${item.name} ...") {
        service.deleteRemote(item.fullPath, item.isDirectory)
        _fileItems.value = _fileItems.value.filterNot { it.fullPath == item.fullPath }
        _statusMessage.value = "已删除：${item.name}"
    }

    fun uploadFileFromUri(uri: Uri) {
        val (name, size) = queryUriMeta(uri)
        runConnected("上传 $name ...") {
            service.uploadFile(ctx.contentResolver, uri, name, _currentPath.value, size)
            _fileItems.value = service.listDirectory(_currentPath.value)
            _statusMessage.value = "已上传：$name"
        }
    }

    fun downloadRemoteFile(item: RemoteFileItem) {
        if (item.isDirectory) {
            _statusMessage.value = "暂支持下载单个文件，请进入目录后下载"
            return
        }
        runConnected("下载 ${item.name} ...") {
            val destDir = File(ctx.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), "AdbToolbox")
            destDir.mkdirs()
            val dest = File(destDir, item.name)
            service.downloadFile(item.fullPath, dest)
            _statusMessage.value = "已保存到：${dest.absolutePath}"
        }
    }

    // Console & Logcat
    fun executeShell(cmd: String) {
        val clean = cmd.trim()
        if (clean.isEmpty()) return
        _commandHistory.remove(clean)
        _commandHistory.add(0, clean)
        if (_commandHistory.size > 40) _commandHistory.removeLast()
        historyIndex = -1

        runConnected("执行命令...") {
            val out = service.runCustomShell(clean).trim().ifEmpty { "(无输出)" }
            _consoleOutput.value = "> adb shell $clean\n$out\n\n${_consoleOutput.value}"
            _statusMessage.value = "命令执行完成"
        }
    }

    fun prevHistoryCommand(): String? {
        if (_commandHistory.isEmpty()) return null
        if (historyIndex < _commandHistory.size - 1) historyIndex++
        return _commandHistory[historyIndex]
    }

    fun clearConsole() {
        _consoleOutput.value = ""
    }

    fun toggleLogcat(level: String) {
        if (_logcatRunning.value) stopLogcat() else startLogcat(level)
    }

    private fun startLogcat(level: String) {
        if (!client.isConnected) {
            _statusMessage.value = "请先连接设备"
            return
        }
        stopLogcat()
        _logcatRunning.value = true
        val buf = ArrayDeque<String>()
        logcatJob = viewModelScope.launch(Dispatchers.IO) {
            try {
                client.streamShellLines("logcat -v time *:$level") { line ->
                    synchronized(buf) {
                        buf.addLast(line)
                        if (buf.size > 300) buf.removeFirst()
                    }
                    if (buf.size % 5 == 0) {
                        _logcatLines.value = synchronized(buf) { buf.toList() }
                    }
                }
            } finally {
                _logcatRunning.value = false
            }
        }
    }

    fun stopLogcat() {
        logcatJob?.cancel()
        logcatJob = null
        _logcatRunning.value = false
    }

    fun clearLogcat() {
        _logcatLines.value = emptyList()
    }

    // Saved devices & Update
    fun removeSavedDevice(address: String) {
        prefs.removeSavedDevice(address)
        _savedDevices.value = prefs.getSavedDevices()
    }

    fun updateScanPort(port: Int) {
        if (port in 1..65535) prefs.scanPort = port
    }

    fun checkUpdate() {
        _updateStatus.value = "正在检查 GitHub 最新版本..."
        viewModelScope.launch {
            val res = UpdateChecker.checkForUpdate()
            _updateResult.value = res
            _updateStatus.value = when {
                res.error != null -> res.error
                res.hasUpdate -> "发现新版本 ${res.latestVersion}（当前 ${res.currentVersion}）"
                else -> "当前已是最新版本（${res.currentVersion}）"
            }
        }
    }

    fun copyToClipboard(label: String, text: String) {
        val cm = ctx.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        cm.setPrimaryClip(ClipData.newPlainText(label, text))
        _statusMessage.value = "已复制：$text"
    }

    private fun queryUriMeta(uri: Uri): Pair<String, Long> {
        var name = "file_${System.currentTimeMillis()}"
        var size = -1L
        ctx.contentResolver.query(uri, null, null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                val nameIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                val sizeIdx = c.getColumnIndex(OpenableColumns.SIZE)
                if (nameIdx >= 0) name = c.getString(nameIdx) ?: name
                if (sizeIdx >= 0) size = c.getLong(sizeIdx)
            }
        }
        return name to size
    }

    private fun runConnected(status: String, block: suspend () -> Unit) {
        if (!client.isConnected) {
            _statusMessage.value = "请先连接一台设备"
            _showConnectSheet.value = true
            return
        }
        runBusy(status, block)
    }

    private fun runBusy(status: String, block: suspend () -> Unit) {
        viewModelScope.launch {
            _isBusy.value = true
            _statusMessage.value = status
            try {
                withContext(Dispatchers.IO) { block() }
            } catch (e: Exception) {
                _statusMessage.value = "错误：${e.message ?: "操作失败"}"
            } finally {
                _isBusy.value = false
            }
        }
    }

    override fun onCleared() {
        stopTelemetryLoop()
        stopLogcat()
        client.disconnect()
        super.onCleared()
    }
}
