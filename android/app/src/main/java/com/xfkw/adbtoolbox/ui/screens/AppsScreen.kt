package com.xfkw.adbtoolbox.ui.screens

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.xfkw.adbtoolbox.ui.components.AppleCard
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

@Composable
fun AppsScreen(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val allApps by vm.allApps.collectAsState()
    var filterMode by remember { mutableIntStateOf(0) } // 0=全部 1=用户 2=系统 3=已停用
    var search by remember { mutableStateOf("") }
    var replace by remember { mutableStateOf(true) }
    var downgrade by remember { mutableStateOf(true) }
    var grant by remember { mutableStateOf(true) }

    val apkPicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) vm.installApkFromUri(uri, replace, downgrade, grant)
    }

    val filtered = remember(allApps, filterMode, search) {
        val q = search.trim().lowercase()
        allApps.filter { app ->
            val matchType = when (filterMode) {
                1 -> app.isThirdParty
                2 -> app.isSystem
                3 -> app.isDisabled
                else -> true
            }
            matchType && (q.isEmpty() || app.packageName.lowercase().contains(q))
        }
    }

    Column(modifier = Modifier.fillMaxSize().padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        // Install & options card
        AppleCard(contentPadding = PaddingValues(12.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(
                    onClick = { apkPicker.launch(arrayOf("application/vnd.android.package-archive", "*/*")) },
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(10.dp)
                ) { Text("➕ 选择并安装 APK") }
                FilledTonalButton(
                    onClick = { vm.refreshApps() },
                    shape = RoundedCornerShape(10.dp)
                ) { Text("刷新 (${allApps.size})") }
            }
            Spacer(Modifier.height(6.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalAlignment = Alignment.CenterVertically) {
                MiniCheck("覆盖 -r", replace) { replace = it }
                MiniCheck("降级 -d", downgrade) { downgrade = it }
                MiniCheck("授权 -g", grant) { grant = it }
            }
        }

        // Filter chips & search
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            listOf("全部", "用户", "系统", "已停用").forEachIndexed { idx, label ->
                FilterChip(
                    selected = filterMode == idx,
                    onClick = { filterMode = idx },
                    label = { Text(label, fontSize = 12.sp) }
                )
            }
        }
        OutlinedTextField(
            value = search,
            onValueChange = { search = it },
            placeholder = { Text("搜索包名关键词...", fontSize = 12.5.sp) },
            singleLine = true,
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(10.dp)
        )

        // App list
        LazyColumn(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            items(filtered, key = { it.packageName }) { app ->
                AppleCard(contentPadding = PaddingValues(12.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(
                            modifier = Modifier
                                .size(38.dp)
                                .clip(RoundedCornerShape(10.dp))
                                .background(Color(app.monogramColorHex)),
                            contentAlignment = Alignment.Center
                        ) {
                            Text(app.monogram, color = Color.White, fontWeight = FontWeight.Bold, fontSize = 16.sp)
                        }
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                app.packageName,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.Medium,
                                color = c.textPrimary,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                            Text(
                                "${if (app.isSystem) "系统" else "用户"} · ${if (app.isDisabled) "已停用" else "正常"}",
                                fontSize = 11.sp,
                                color = if (app.isDisabled) c.orange else c.textMuted
                            )
                        }
                    }
                    Spacer(Modifier.height(8.dp))
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        TextButton(onClick = { vm.launchApp(app.packageName) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text("启动", fontSize = 12.sp, color = c.accent)
                        }
                        TextButton(onClick = { vm.toggleDisableApp(app) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text(if (app.isDisabled) "恢复" else "冻结", fontSize = 12.sp, color = if (app.isDisabled) c.green else c.textSecondary)
                        }
                        TextButton(onClick = { vm.forceStopApp(app.packageName) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text("强停", fontSize = 12.sp, color = c.textSecondary)
                        }
                        TextButton(onClick = { vm.clearAppData(app.packageName) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text("清数据", fontSize = 12.sp, color = c.orange)
                        }
                        TextButton(onClick = { vm.uninstallApp(app.packageName) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text("卸载", fontSize = 12.sp, color = c.red)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun MiniCheck(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Checkbox(checked = checked, onCheckedChange = onChange, modifier = Modifier.size(24.dp))
        Spacer(Modifier.width(4.dp))
        Text(label, fontSize = 11.5.sp)
    }
}
