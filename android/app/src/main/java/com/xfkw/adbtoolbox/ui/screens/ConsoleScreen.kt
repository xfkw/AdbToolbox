package com.xfkw.adbtoolbox.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.xfkw.adbtoolbox.ui.components.AppleCard
import com.xfkw.adbtoolbox.ui.components.AppleSectionTitle
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

@Composable
fun ConsoleScreen(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val output by vm.consoleOutput.collectAsState()
    val logRunning by vm.logcatRunning.collectAsState()
    val logLines by vm.logcatLines.collectAsState()

    var cmd by remember { mutableStateOf("") }
    var logFilter by remember { mutableStateOf("") }
    var logLevel by remember { mutableStateOf("V") }

    val snippets = remember { vm.prefs.defaultSnippets() }
    val filteredLogs = remember(logLines, logFilter) {
        val q = logFilter.trim()
        if (q.isEmpty()) logLines else logLines.filter { it.contains(q, ignoreCase = true) }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        // Quick snippets
        Row(
            modifier = Modifier.horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            snippets.forEach { s ->
                FilledTonalButton(
                    onClick = { cmd = s.command; vm.executeShell(s.command) },
                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp)
                ) { Text(s.name, fontSize = 11.5.sp) }
            }
        }

        // Command Console Card (Always dark console surface!)
        AppleCard(modifier = Modifier.weight(1f), contentPadding = PaddingValues(12.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                AppleSectionTitle("💻 ADB Shell 终端")
                Row {
                    TextButton(onClick = { vm.prevHistoryCommand()?.let { cmd = it } }) { Text("上一条", fontSize = 11.5.sp) }
                    TextButton(onClick = { vm.clearConsole() }) { Text("清空", fontSize = 11.5.sp) }
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = cmd,
                    onValueChange = { cmd = it },
                    placeholder = { Text("输入 shell 命令，如 wm size", fontSize = 12.sp) },
                    singleLine = true,
                    modifier = Modifier.weight(1f),
                    shape = RoundedCornerShape(10.dp)
                )
                Button(onClick = { vm.executeShell(cmd) }, shape = RoundedCornerShape(10.dp)) {
                    Text("执行", fontSize = 12.sp)
                }
            }
            Spacer(Modifier.height(8.dp))
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f)
                    .clip(RoundedCornerShape(10.dp))
                    .background(c.consoleBg)
                    .padding(10.dp)
                    .verticalScroll(rememberScrollState())
            ) {
                Text(
                    text = output.ifEmpty { "等待执行命令..." },
                    color = c.consoleFg,
                    fontFamily = FontFamily.Monospace,
                    fontSize = 11.5.sp
                )
            }
        }

        // Logcat Card (Always dark!)
        AppleCard(modifier = Modifier.weight(1f), contentPadding = PaddingValues(12.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                AppleSectionTitle("📜 实时 Logcat")
                Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Button(
                        onClick = { vm.toggleLogcat(logLevel) },
                        colors = ButtonDefaults.buttonColors(containerColor = if (logRunning) c.red else c.accent),
                        contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)
                    ) { Text(if (logRunning) "停止" else "开始", fontSize = 12.sp) }
                    TextButton(onClick = { vm.clearLogcat() }) { Text("清空", fontSize = 11.5.sp) }
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                listOf("V", "D", "I", "W", "E").forEach { lvl ->
                    FilterChip(
                        selected = logLevel == lvl,
                        onClick = { logLevel = lvl },
                        label = { Text(lvl, fontSize = 11.sp) }
                    )
                }
            }
            OutlinedTextField(
                value = logFilter,
                onValueChange = { logFilter = it },
                placeholder = { Text("关键词过滤...", fontSize = 12.sp) },
                singleLine = true,
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(10.dp)
            )
            Spacer(Modifier.height(6.dp))
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f)
                    .clip(RoundedCornerShape(10.dp))
                    .background(c.consoleBg)
                    .padding(8.dp)
                    .verticalScroll(rememberScrollState())
            ) {
                Text(
                    text = if (filteredLogs.isEmpty()) "点击「开始」查看实时日志" else filteredLogs.joinToString("\n"),
                    color = c.consoleFg,
                    fontFamily = FontFamily.Monospace,
                    fontSize = 10.5.sp,
                    lineHeight = 14.sp
                )
            }
        }
    }
}
