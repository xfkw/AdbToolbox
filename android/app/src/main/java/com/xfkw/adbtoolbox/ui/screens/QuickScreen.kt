package com.xfkw.adbtoolbox.ui.screens

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.xfkw.adbtoolbox.ui.components.AppleCard
import com.xfkw.adbtoolbox.ui.components.AppleProgressBar
import com.xfkw.adbtoolbox.ui.components.AppleSectionTitle
import com.xfkw.adbtoolbox.ui.components.AppleSwitchRow
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

@Composable
fun QuickScreen(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val telemetry by vm.telemetry.collectAsState()
    val info by vm.deviceInfo.collectAsState()
    val screenshot by vm.screenshot.collectAsState()
    val fgPkg by vm.fgPackage.collectAsState()
    val fgAct by vm.fgActivity.collectAsState()

    var textInput by remember { mutableStateOf("") }
    var resInput by remember(info?.resolution) { mutableStateOf(info?.resolution ?: "") }
    var dpiInput by remember(info?.dpi) { mutableStateOf(if ((info?.dpi ?: 0) > 0) info!!.dpi.toString() else "") }
    var layoutBounds by remember { mutableStateOf(false) }
    var showTouches by remember { mutableStateOf(false) }
    var stayAwake by remember { mutableStateOf(false) }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        // 4 Bento Telemetry Cards (2x2 Grid)
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
            MetricBento(
                title = "CPU 负载",
                value = telemetry.cpuText,
                subtitle = "实时处理器占用",
                progress = telemetry.cpuPercent / 100f,
                color = c.accent,
                modifier = Modifier.weight(1f)
            )
            MetricBento(
                title = "运行内存",
                value = if (telemetry.hasData) "${telemetry.memoryPercent.toInt()}%" else "—",
                subtitle = telemetry.memoryText,
                progress = telemetry.memoryPercent / 100f,
                color = c.purple,
                modifier = Modifier.weight(1f)
            )
        }
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
            MetricBento(
                title = "存储 (/data)",
                value = if (telemetry.hasData) "${telemetry.storagePercent.toInt()}%" else "—",
                subtitle = telemetry.storageText,
                progress = telemetry.storagePercent / 100f,
                color = c.orange,
                modifier = Modifier.weight(1f)
            )
            MetricBento(
                title = "电源与状态",
                value = telemetry.batteryText,
                subtitle = telemetry.batteryDetailText,
                progress = if (telemetry.hasBattery) telemetry.batteryLevel / 100f else 1f,
                color = c.green,
                modifier = Modifier.weight(1f)
            )
        }

        // Screen Capture & Tap Control
        AppleCard {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically
            ) {
                AppleSectionTitle("📺 远程画面与触控")
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilledTonalButton(onClick = { vm.captureScreenshot() }, contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) {
                        Text("截取画面", fontSize = 12.sp)
                    }
                    OutlinedButton(onClick = { vm.saveScreenshotToGallery() }, contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) {
                        Text("存相册", fontSize = 12.sp)
                    }
                }
            }
            Spacer(Modifier.height(8.dp))
            val bmp = screenshot
            if (bmp != null) {
                var boxSize by remember { mutableStateOf(IntSize.Zero) }
                Image(
                    bitmap = bmp.asImageBitmap(),
                    contentDescription = "Remote Screen",
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(max = 260.dp)
                        .clip(RoundedCornerShape(10.dp))
                        .background(Color.Black)
                        .onSizeChanged { boxSize = it }
                        .pointerInput(Unit) {
                            detectTapGestures { offset ->
                                if (boxSize.width > 0 && boxSize.height > 0) {
                                    vm.tapNormalized(
                                        (offset.x / boxSize.width).coerceIn(0f, 1f),
                                        (offset.y / boxSize.height).coerceIn(0f, 1f)
                                    )
                                }
                            }
                        }
                )
                Spacer(Modifier.height(4.dp))
                Text("提示：直接点击画面可向目标设备发送触控坐标并自动刷新", fontSize = 11.sp, color = c.textMuted)
            } else {
                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(80.dp)
                        .clip(RoundedCornerShape(10.dp))
                        .background(c.subBar),
                    contentAlignment = Alignment.Center
                ) {
                    Text("点击右上角「截取画面」预览并触控设备屏幕", fontSize = 12.sp, color = c.textSecondary)
                }
            }
        }

        // Virtual Remote Control (TV / Box)
        AppleCard {
            AppleSectionTitle("🎮 虚拟遥控器（TV / 盒子神器）")
            Spacer(Modifier.height(10.dp))
            Column(
                modifier = Modifier.fillMaxWidth(),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                RemoteKeyButton("▲", Modifier.width(86.dp)) { vm.sendKey(19) }
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    RemoteKeyButton("◀", Modifier.width(86.dp)) { vm.sendKey(21) }
                    Button(
                        onClick = { vm.sendKey(23) },
                        modifier = Modifier.width(86.dp).height(44.dp),
                        shape = RoundedCornerShape(12.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = c.accent)
                    ) { Text("OK", fontWeight = FontWeight.Bold) }
                    RemoteKeyButton("▶", Modifier.width(86.dp)) { vm.sendKey(22) }
                }
                RemoteKeyButton("▼", Modifier.width(86.dp)) { vm.sendKey(20) }
            }
            Spacer(Modifier.height(12.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                RemoteKeyButton("↩ 返回", Modifier.weight(1f)) { vm.sendKey(4) }
                RemoteKeyButton("⌂ 主页", Modifier.weight(1f)) { vm.sendKey(3) }
                RemoteKeyButton("☰ 菜单", Modifier.weight(1f)) { vm.sendKey(82) }
            }
            Spacer(Modifier.height(8.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                RemoteKeyButton("🔉 -", Modifier.weight(1f)) { vm.sendKey(25) }
                RemoteKeyButton("🔇 静音", Modifier.weight(1f)) { vm.sendKey(164) }
                RemoteKeyButton("🔊 +", Modifier.weight(1f)) { vm.sendKey(24) }
            }
            Spacer(Modifier.height(8.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                RemoteKeyButton("⏯ 播/停", Modifier.weight(1f)) { vm.sendKey(85) }
                RemoteKeyButton("⏻ 电源", Modifier.weight(1f)) { vm.sendKey(26) }
                RemoteKeyButton("⚙ 设置", Modifier.weight(1f)) { vm.sendKey(176) }
            }
        }

        // Text Push
        AppleCard {
            AppleSectionTitle("⌨ 文本快传到设备焦点")
            Spacer(Modifier.height(6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = textInput,
                    onValueChange = { textInput = it },
                    placeholder = { Text("输入网址/账号/密码 (ASCII)", fontSize = 12.sp) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(10.dp)
                )
                Button(
                    onClick = {
                        vm.sendText(textInput)
                        textInput = ""
                    },
                    shape = RoundedCornerShape(10.dp)
                ) { Text("发送") }
            }
        }

        // Foreground App
        AppleCard {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                AppleSectionTitle("🎯 当前前台应用")
                FilledTonalButton(onClick = { vm.refreshForegroundApp() }, contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) {
                    Text("获取", fontSize = 12.sp)
                }
            }
            Spacer(Modifier.height(6.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Text("包名：$fgPkg", fontSize = 12.sp, color = c.textSecondary, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                TextButton(onClick = { vm.copyToClipboard("包名", fgPkg) }) { Text("复制", fontSize = 12.sp) }
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Text("界面：$fgAct", fontSize = 12.sp, color = c.textSecondary, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                TextButton(onClick = { vm.copyToClipboard("Activity", fgAct) }) { Text("复制", fontSize = 12.sp) }
            }
        }

        // Resolution & DPI
        AppleCard {
            AppleSectionTitle("📐 分辨率与 DPI（车机 / TV 适配）")
            Spacer(Modifier.height(6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = resInput,
                    onValueChange = { resInput = it },
                    placeholder = { Text("1920x1080", fontSize = 12.sp) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(10.dp)
                )
                Button(onClick = { vm.applyResolution(resInput) }, contentPadding = PaddingValues(horizontal = 10.dp)) { Text("应用", fontSize = 12.sp) }
                OutlinedButton(onClick = { vm.resetResolution() }, contentPadding = PaddingValues(horizontal = 10.dp)) { Text("恢复", fontSize = 12.sp) }
            }
            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = dpiInput,
                    onValueChange = { dpiInput = it },
                    placeholder = { Text("DPI 如 240", fontSize = 12.sp) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(10.dp)
                )
                Button(onClick = { vm.applyDpi(dpiInput) }, contentPadding = PaddingValues(horizontal = 10.dp)) { Text("应用", fontSize = 12.sp) }
                OutlinedButton(onClick = { vm.resetDpi() }, contentPadding = PaddingValues(horizontal = 10.dp)) { Text("恢复", fontSize = 12.sp) }
            }
        }

        // Debug Toggles & Reboot
        AppleCard {
            AppleSectionTitle("🛠️ 调试开关")
            AppleSwitchRow("显示布局边界", layoutBounds) {
                layoutBounds = it
                vm.toggleLayoutBounds(it)
            }
            AppleSwitchRow("显示点击位置", showTouches) {
                showTouches = it
                vm.toggleShowTouches(it)
            }
            AppleSwitchRow("充电保持亮屏", stayAwake) {
                stayAwake = it
                vm.toggleStayAwake(it)
            }
            HorizontalDivider(color = c.border, modifier = Modifier.padding(vertical = 8.dp))
            AppleSectionTitle("🔄 快捷重启")
            Spacer(Modifier.height(6.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = { vm.reboot("") }, modifier = Modifier.weight(1f)) { Text("正常", fontSize = 12.sp) }
                OutlinedButton(onClick = { vm.reboot("recovery") }, modifier = Modifier.weight(1f)) { Text("Recovery", fontSize = 12.sp) }
                OutlinedButton(onClick = { vm.reboot("bootloader") }, modifier = Modifier.weight(1f)) { Text("Bootloader", fontSize = 12.sp) }
            }
        }
    }
}

@Composable
private fun MetricBento(
    title: String,
    value: String,
    subtitle: String,
    progress: Float,
    color: Color,
    modifier: Modifier = Modifier
) {
    val c = LocalAppleColors.current
    AppleCard(modifier = modifier, contentPadding = PaddingValues(12.dp)) {
        Text(title, fontSize = 11.5.sp, color = c.textSecondary)
        Text(value, fontSize = 22.sp, fontWeight = FontWeight.SemiBold, color = color, modifier = Modifier.padding(vertical = 4.dp))
        AppleProgressBar(progress = progress, color = color)
        Spacer(Modifier.height(5.dp))
        Text(subtitle, fontSize = 10.5.sp, color = c.textMuted, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun RemoteKeyButton(
    label: String,
    modifier: Modifier = Modifier,
    onClick: () -> Unit
) {
    FilledTonalButton(
        onClick = onClick,
        modifier = modifier.height(42.dp),
        shape = RoundedCornerShape(12.dp),
        contentPadding = PaddingValues(horizontal = 4.dp)
    ) {
        Text(label, fontSize = 13.sp, maxLines = 1)
    }
}
