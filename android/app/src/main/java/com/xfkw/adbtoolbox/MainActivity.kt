package com.xfkw.adbtoolbox

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.viewmodel.compose.viewModel
import com.xfkw.adbtoolbox.ui.components.ApplePill
import com.xfkw.adbtoolbox.ui.screens.*
import com.xfkw.adbtoolbox.ui.theme.AdbToolboxTheme
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            val vm: MainViewModel = viewModel()
            val themeMode by vm.themeMode.collectAsState()
            AdbToolboxTheme(themeMode = themeMode) {
                AdbToolboxApp(vm)
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun AdbToolboxApp(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val isConnected by vm.isConnected.collectAsState()
    val info by vm.deviceInfo.collectAsState()
    val telemetry by vm.telemetry.collectAsState()
    val isLive by vm.isLiveMonitor.collectAsState()
    val status by vm.statusMessage.collectAsState()
    val isBusy by vm.isBusy.collectAsState()
    val showSheet by vm.showConnectSheet.collectAsState()
    val themeMode by vm.themeMode.collectAsState()

    var currentTab by remember { mutableIntStateOf(0) }

    Scaffold(
        containerColor = c.bg,
        topBar = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .background(c.surface)
                    .statusBarsPadding()
            ) {
                // Header Bar
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    Row(
                        modifier = Modifier
                            .weight(1f)
                            .clip(RoundedCornerShape(14.dp))
                            .background(c.card)
                            .clickable { vm.setShowConnectSheet(true) }
                            .padding(horizontal = 12.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Box(
                            modifier = Modifier
                                .size(8.dp)
                                .clip(CircleShape)
                                .background(if (isConnected) c.green else c.red)
                        )
                        Spacer(Modifier.width(8.dp))
                        Text(
                            text = if (isConnected && info != null) {
                                "${info!!.categoryIcon} ${info!!.model}"
                            } else "点击连接无线 ADB 设备",
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            color = c.textPrimary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis
                        )
                    }
                    Spacer(Modifier.width(8.dp))
                    FilledTonalIconButton(onClick = { vm.toggleTheme() }) {
                        Icon(
                            imageVector = if (themeMode == "Light") Icons.Rounded.DarkMode else Icons.Rounded.LightMode,
                            contentDescription = "切换主题"
                        )
                    }
                    if (isConnected) {
                        TextButton(onClick = { vm.disconnect() }) {
                            Text("断开", fontSize = 12.sp, color = c.red)
                        }
                    }
                }

                // Live Telemetry Strip
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .background(c.subBar)
                        .padding(horizontal = 14.dp, vertical = 6.dp)
                        .horizontalScroll(rememberScrollState()),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp)
                ) {
                    ApplePill("CPU", telemetry.cpuText, c.accent)
                    ApplePill("内存", if (telemetry.hasData) "${telemetry.memoryPercent.toInt()}%" else "—", c.purple)
                    ApplePill("电源", telemetry.batteryText, c.green)
                    if (telemetry.hasBattery && telemetry.temperatureC > 0) {
                        ApplePill("温度", String.format("%.1f°C", telemetry.temperatureC), c.orange)
                    }
                    Row(
                        modifier = Modifier
                            .clip(RoundedCornerShape(12.dp))
                            .background(c.card)
                            .clickable { vm.toggleLiveMonitor() }
                            .padding(horizontal = 8.dp, vertical = 3.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Box(
                            Modifier
                                .size(6.dp)
                                .clip(CircleShape)
                                .background(if (isLive) c.green else c.textMuted)
                        )
                        Spacer(Modifier.width(4.dp))
                        Text(if (isLive) "实时" else "暂停", fontSize = 11.sp, color = c.textSecondary)
                    }
                }
                HorizontalDivider(color = c.border)
            }
        },
        bottomBar = {
            Column(modifier = Modifier.background(c.surface)) {
                // Status bar strip
                HorizontalDivider(color = c.border)
                Row(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(horizontal = 14.dp, vertical = 4.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    if (isBusy) {
                        CircularProgressIndicator(modifier = Modifier.size(12.dp), strokeWidth = 1.8.dp, color = c.accent)
                        Spacer(Modifier.width(8.dp))
                    }
                    Text(
                        status,
                        fontSize = 11.sp,
                        color = c.textSecondary,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis
                    )
                }
                NavigationBar(containerColor = c.surface) {
                    val tabs = listOf(
                        "概览" to Icons.Rounded.Dashboard,
                        "应用" to Icons.Rounded.Apps,
                        "文件" to Icons.Rounded.Folder,
                        "终端" to Icons.Rounded.Terminal,
                        "设置" to Icons.Rounded.Settings
                    )
                    tabs.forEachIndexed { idx, (label, icon) ->
                        NavigationBarItem(
                            selected = currentTab == idx,
                            onClick = { currentTab = idx },
                            icon = { Icon(icon, contentDescription = label) },
                            label = { Text(label, fontSize = 11.sp) },
                            colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = c.accent,
                                selectedTextColor = c.accent,
                                indicatorColor = c.accent.copy(alpha = 0.14f)
                            )
                        )
                    }
                }
            }
        }
    ) { padding ->
        Box(modifier = Modifier.fillMaxSize().padding(padding)) {
            when (currentTab) {
                0 -> QuickScreen(vm)
                1 -> AppsScreen(vm)
                2 -> FilesScreen(vm)
                3 -> ConsoleScreen(vm)
                4 -> SettingsScreen(vm)
            }
        }
    }

    // Connection & LAN Scan Bottom Sheet
    if (showSheet) {
        val localIp by vm.localLanIp.collectAsState()
        val isScanning by vm.isScanning.collectAsState()
        val scanProgress by vm.scanProgressText.collectAsState()
        val scanResults by vm.scanResults.collectAsState()
        val saved by vm.savedDevices.collectAsState()
        var addrInput by remember { mutableStateOf("") }

        ModalBottomSheet(
            onDismissRequest = { vm.setShowConnectSheet(false) },
            containerColor = c.card
        ) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 18.dp, vertical = 8.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                Text("连接无线 ADB 设备", fontSize = 16.sp, fontWeight = FontWeight.SemiBold, color = c.textPrimary)
                Text("本机局域网 IP：$localIp", fontSize = 12.sp, fontFamily = FontFamily.Monospace, color = c.accent)

                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    OutlinedTextField(
                        value = addrInput,
                        onValueChange = { addrInput = it },
                        placeholder = { Text("IP 或 IP:5555", fontSize = 12.5.sp) },
                        singleLine = true,
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(10.dp)
                    )
                    Button(onClick = { vm.connect(addrInput) }, shape = RoundedCornerShape(10.dp)) {
                        Text("连接")
                    }
                }

                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                    Text("局域网扫描（真实 CNXN 握手）", fontSize = 13.sp, fontWeight = FontWeight.Medium)
                    FilledTonalButton(onClick = { vm.scanLan() }, enabled = !isScanning) {
                        Text(if (isScanning) "扫描中..." else "开始扫描", fontSize = 12.sp)
                    }
                }
                if (scanProgress.isNotEmpty()) {
                    Text(scanProgress, fontSize = 11.5.sp, color = c.textSecondary)
                }
                scanResults.forEach { hit ->
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                        Text(hit, fontFamily = FontFamily.Monospace, fontSize = 13.sp)
                        Button(onClick = { vm.connect(hit) }, contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) {
                            Text("连接", fontSize = 12.sp)
                        }
                    }
                }

                if (saved.isNotEmpty()) {
                    HorizontalDivider(color = c.border)
                    Text("常用设备", fontSize = 12.5.sp, color = c.textSecondary)
                    saved.take(5).forEach { d ->
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f)) {
                                Text(d.name, fontSize = 13.sp)
                                Text(d.address, fontSize = 11.sp, fontFamily = FontFamily.Monospace, color = c.textMuted)
                            }
                            FilledTonalButton(onClick = { vm.connect(d.address) }) {
                                Text("连接", fontSize = 12.sp)
                            }
                        }
                    }
                }
                Spacer(Modifier.height(18.dp))
            }
        }
    }
}
