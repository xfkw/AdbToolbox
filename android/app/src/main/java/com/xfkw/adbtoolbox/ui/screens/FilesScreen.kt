package com.xfkw.adbtoolbox.ui.screens

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.xfkw.adbtoolbox.ui.components.AppleCard
import com.xfkw.adbtoolbox.ui.theme.LocalAppleColors
import com.xfkw.adbtoolbox.viewmodel.MainViewModel

@Composable
fun FilesScreen(vm: MainViewModel) {
    val c = LocalAppleColors.current
    val currentPath by vm.currentPath.collectAsState()
    val items by vm.fileItems.collectAsState()
    var pathInput by remember(currentPath) { mutableStateOf(currentPath) }
    var newFolder by remember { mutableStateOf("") }

    val filePicker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) vm.uploadFileFromUri(uri)
    }

    Column(modifier = Modifier.fillMaxSize().padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        // Quick bookmarks
        Row(
            modifier = Modifier.horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            listOf(
                "SD卡" to "/sdcard/",
                "下载" to "/sdcard/Download/",
                "相册" to "/sdcard/DCIM/",
                "截图" to "/sdcard/Pictures/Screenshots/",
                "根目录" to "/"
            ).forEach { (label, path) ->
                FilledTonalButton(onClick = { vm.navigateFiles(path) }, contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)) {
                    Text(label, fontSize = 12.sp)
                }
            }
        }

        // Path bar
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
            OutlinedButton(onClick = { vm.goUpDirectory() }, contentPadding = PaddingValues(horizontal = 10.dp)) {
                Text("⬆", fontSize = 14.sp)
            }
            OutlinedTextField(
                value = pathInput,
                onValueChange = { pathInput = it },
                singleLine = true,
                modifier = Modifier.weight(1f),
                shape = RoundedCornerShape(10.dp)
            )
            Button(onClick = { vm.navigateFiles(pathInput) }, contentPadding = PaddingValues(horizontal = 12.dp)) {
                Text("前往", fontSize = 12.sp)
            }
        }

        // Upload & New Folder
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
            Button(onClick = { filePicker.launch(arrayOf("*/*")) }, contentPadding = PaddingValues(horizontal = 12.dp)) {
                Text("⬆ 上传文件", fontSize = 12.sp)
            }
            OutlinedTextField(
                value = newFolder,
                onValueChange = { newFolder = it },
                placeholder = { Text("新建文件夹名", fontSize = 12.sp) },
                singleLine = true,
                modifier = Modifier.weight(1f),
                shape = RoundedCornerShape(10.dp)
            )
            FilledTonalButton(onClick = { vm.createFolder(newFolder); newFolder = "" }, contentPadding = PaddingValues(horizontal = 12.dp)) {
                Text("创建", fontSize = 12.sp)
            }
        }

        // File List
        LazyColumn(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            items(items, key = { it.fullPath }) { item ->
                AppleCard(
                    modifier = Modifier.clickable {
                        if (item.isDirectory) vm.navigateFiles(item.fullPath) else vm.downloadRemoteFile(item)
                    },
                    contentPadding = PaddingValues(horizontal = 12.dp, vertical = 10.dp)
                ) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(if (item.isDirectory) "📁" else "📄", fontSize = 18.sp)
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(item.name, fontSize = 13.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(
                                "${if (item.sizeText.isNotEmpty()) "${item.sizeText} · " else ""}${item.modifiedTime} · ${item.permissions}",
                                fontSize = 10.5.sp,
                                fontFamily = FontFamily.Monospace,
                                color = c.textMuted
                            )
                        }
                        if (!item.isDirectory) {
                            TextButton(onClick = { vm.downloadRemoteFile(item) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                                Text("下载", fontSize = 12.sp, color = c.accent)
                            }
                        }
                        TextButton(onClick = { vm.deleteRemoteItem(item) }, contentPadding = PaddingValues(horizontal = 6.dp)) {
                            Text("删除", fontSize = 12.sp, color = c.red)
                        }
                    }
                }
            }
        }
    }
}
