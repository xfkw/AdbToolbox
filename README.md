# ADB 工具箱 (AdbToolbox)

轻量、高效、稳定的 **Windows + Android 双端 ADB 可视化工具箱**，适用于 **安卓手机 / 平板 / 安卓 TV / 电视盒子 / 车机 / 手表**。

## 下载使用

前往 [Releases v1.0.0](https://github.com/xfkw/AdbToolbox/releases/tag/v1.0.0) 下载：

- **Windows 便携版**：`AdbToolbox-v1.0.0-win-x64.zip`（已内置 `.NET 8` 运行环境 + `adb.exe` + `scrcpy 5.1`，解压双击 `AdbToolbox.exe` 即用）
- **Android 客户端**：`AdbToolbox-Android-v1.0.0.apk`（纯 Kotlin 原生 TCP ADB 协议，无需 Termux / Root / 电脑，Android 7.0+ 直接安装）

---

## Windows 桌面版特性

- **开箱即用便携版**：内置 .NET 8 运行环境 + `adb.exe` + `scrcpy 5.1` 投屏引擎，解压双击即可运行。
- **双主题 + Windows 11 标题栏**：支持白天 / 夜间 / 跟随系统秒切（白天模式下终端与 Logcat 保持深色护眼）。
- **实时状态监控**：单次合并命令低开销轮询 CPU、内存、存储、电量/AC 供电、温度、运行时长（支持一键暂停）。
- **精准局域网扫描**：自动排除 Clash/Mihomo/Meta/Wintun/VPN 虚拟网卡，并发送真实 ADB 协议 `CNXN` 握手包校验，仅显示真正开启 ADB 调试的设备。
- **屏幕投控中心**：基于 `scrcpy 5.1`，支持实时投屏、鼠标触控、键盘输入（SDK/UHID）、全屏/窗口切换、分辨率/码率/帧率调节、音频转发、截图/录屏、多设备平铺投屏与会话管理。
- **应用管理**：自动后台提取并缓存真实应用图标、拖拽安装（支持同步到全部设备）、TV 隐藏应用启动、冻结/恢复、强停、清数据、提取 APK、桌面管理。
- **车机/TV 适配**：内置虚拟遥控器（支持电脑键盘直控）+ 分辨率/DPI 快捷修改与一键恢复默认。
- **命令与日志**：预置常用命令片段、历史命令（`↑/↓` 翻阅）、多设备批量执行、实时 Logcat 过滤与导出。
- **在线自动更新**：内置 GitHub Releases 更新检查（含 403 限流网页跳转回退）与一键下载重启更新。

## Android 客户端特性 (`android/`)

- **纯 Kotlin 原生 ADB 协议引擎**：RSA-2048 密钥生成与 `AUTH` 授权、多路复用通道、二进制截屏、`sync:` 文件推拉与 APK 安装、流式 Logcat。
- **双主题 UI**（Jetpack Compose + Material 3）：白天 / 夜间 / 跟随系统，恒定深色终端与 Logcat。
- **实时监控 & 远程触控**：4 卡片 Bento 实时监控 + 远程画面预览与点击触控 + 一键存相册 + 虚拟 TV 遥控器。
- **应用 / 文件 / 终端 / 设置**：APK 安装（`-r -d -g`）、启动/冻结/强停/清数据/卸载、文件上传下载、实时 Logcat、真实 ADB 握手局域网扫描、关于作者与在线检查更新。

## 技术栈

- **Windows**：C# / .NET 8 / WPF (`CommunityToolkit.Mvvm`) + ADB + `scrcpy 5.1`
- **Android**：Kotlin 2.0 / Jetpack Compose / Material 3 / Coroutines

## 作者

- GitHub: [@xfkw](https://github.com/xfkw)
