package com.xfkw.adbtoolbox.ui.screens

import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.xfkw.adbtoolbox.BuildConfig
import com.xfkw.adbtoolbox.core.UpdateChecker
import com.xfkw.adbtoolbox.ui.components.AppleCard
import com.xfkw.adbtoolbox.ui.components.AppleSectionTitle
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

@Composable
fun SettingsScreen(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val ctx = LocalContext.current
    val themeMode by vm.themeMode.collectAsState()
    val savedDevices by vm.savedDevices.collectAsState()
    val localIp by vm.localLanIp.collectAsState()
    val updateStatus by vm.updateStatus.collectAsState()
    val updateResult by vm.updateResult.collectAsState()
    var scanPortText by remember { mutableStateOf(vm.prefs.scanPort.toString()) }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        // Appearance Theme
        AppleCard {
            AppleSectionTitle("🎨 外观主题")
            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                listOf("Dark" to "🌙 夜间", "Light" to "☀ 白天", "Auto" to "🖥 跟随系统").forEach { (mode, label) ->
                    FilterChip(
                        selected = themeMode == mode,
                        onClick = { vm.setThemeMode(mode) },
                        label = { Text(label, fontSize = 12.5.sp) },
                        modifier = Modifier.weight(1f)
                    )
                }
            }
        }

        // Network & Scan
        AppleCard {
            AppleSectionTitle("📡 网络与局域网扫描")
            Spacer(Modifier.height(6.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                Text("本机局域网 IP：$localIp", fontFamily = FontFamily.Monospace, fontSize = 13.sp, color = c.accent)
                Row {
                    TextButton(onClick = { vm.copyToClipboard("本机IP", localIp) }) { Text("复制", fontSize = 12.sp) }
                    TextButton(onClick = { vm.refreshLocalLanIp() }) { Text("刷新", fontSize = 12.sp) }
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("默认扫描端口", fontSize = 12.5.sp, color = c.textSecondary)
                OutlinedTextField(
                    value = scanPortText,
                    onValueChange = {
                        scanPortText = it
                        it.toIntOrNull()?.let { p -> vm.updateScanPort(p) }
                    },
                    singleLine = true,
                    modifier = Modifier.width(100.dp),
                    shape = RoundedCornerShape(10.dp)
                )
            }
        }

        // Saved Devices
        AppleCard {
            AppleSectionTitle("📒 常用设备簿")
            Spacer(Modifier.height(6.dp))
            if (savedDevices.isEmpty()) {
                Text("暂无保存的设备，连接无线设备后会自动记录。", fontSize = 12.sp, color = c.textMuted)
            } else {
                savedDevices.forEach { d ->
                    Row(
                        modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text(d.name, fontSize = 13.sp, fontWeight = FontWeight.Medium)
                            Text(d.address, fontSize = 11.5.sp, fontFamily = FontFamily.Monospace, color = c.textMuted)
                        }
                        Row {
                            FilledTonalButton(
                                onClick = { vm.connect(d.address) },
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 2.dp)
                            ) { Text("连接", fontSize = 12.sp) }
                            TextButton(onClick = { vm.removeSavedDevice(d.address) }) {
                                Text("删除", fontSize = 12.sp, color = c.red)
                            }
                        }
                    }
                }
            }
        }

        // About Author & Online Update
        AppleCard {
            AppleSectionTitle("ℹ️ 关于作者与在线更新")
            Spacer(Modifier.height(6.dp))
            Text("ADB 工具箱 Android 版  v${BuildConfig.VERSION_NAME}", fontSize = 13.5.sp, fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.height(4.dp))
            Text("作者：${UpdateChecker.REPO_OWNER}", fontSize = 12.5.sp, color = c.textSecondary)
            Spacer(Modifier.height(2.dp))
            Text(
                text = UpdateChecker.REPO_URL,
                fontSize = 12.sp,
                fontFamily = FontFamily.Monospace,
                color = c.accent,
                modifier = Modifier.clickable {
                    ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(UpdateChecker.REPO_URL)))
                }
            )
            Spacer(Modifier.height(10.dp))
            Text(updateStatus, fontSize = 12.sp, color = c.textSecondary)
            Spacer(Modifier.height(10.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = { vm.checkUpdate() }, shape = RoundedCornerShape(10.dp)) {
                    Text("检查更新", fontSize = 12.5.sp)
                }
                OutlinedButton(
                    onClick = {
                        val url = updateResult?.releaseUrl ?: UpdateChecker.REPO_URL
                        ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
                    },
                    shape = RoundedCornerShape(10.dp)
                ) { Text("打开 GitHub", fontSize = 12.5.sp) }
            }
        }
    }
}
