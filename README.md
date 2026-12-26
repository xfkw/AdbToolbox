# ADB 工具箱 (AdbToolbox)

轻量、高效、稳定的 Windows ADB 可视化工具箱，适用于 **安卓手机 / 平板 / 安卓 TV / 电视盒子 / 车机 / 手表**。

## 核心亮点

- **开箱即用便携版**：内置 .NET 8 运行环境 + `adb.exe` + `scrcpy 5.1` 投屏引擎，解压双击即可运行。
- **Apple 风格双主题 + Windows 11 标题栏**：支持白天 / 夜间 / 跟随系统秒切（白天模式下终端与 Logcat 保持深色护眼）。
- **实时状态监控**：单次合并命令低开销轮询 CPU、内存、存储、电量/AC 供电、温度、运行时长（支持一键暂停）。
- **精准局域网扫描**：自动通过路由表与网卡过滤排除 Clash/Mihomo/Meta/Wintun/VPN 虚拟网卡，并发送真实 ADB 协议 `CNXN` 握手包校验，仅显示真正开启 ADB 调试的设备。
- **屏幕投控中心**：基于 `scrcpy 5.1`，支持实时投屏、鼠标触控、键盘输入（SDK/UHID）、全屏/窗口切换、分辨率/码率/帧率调节、音频转发、截图/录屏、多设备平铺投屏与会话管理。
- **应用管理**：自动后台提取并缓存真实应用图标、拖拽安装（支持同步到全部设备）、TV 隐藏应用启动、冻结/恢复、强停、清数据、提取 APK、桌面管理。
- **车机/TV 适配**：内置虚拟遥控器（支持电脑键盘直控）+ 分辨率/DPI 快捷修改与一键恢复默认。
- **命令与日志**：预置常用命令片段、历史命令（`↑/↓` 翻阅）、多设备批量执行、实时 Logcat 过滤与导出。
- **在线自动更新**：内置 GitHub Releases 更新检查与一键下载重启更新。

## 技术栈

- C# / .NET 8 / WPF (`CommunityToolkit.Mvvm`)
- ADB (`platform-tools`) + `scrcpy 5.1`

## 下载使用

前往 [Releases](https://github.com/xfkw/AdbToolbox/releases) 下载最新 `AdbToolbox-v*-win-x64.zip`，解压后双击 `AdbToolbox.exe` 即可使用。

## 作者

- GitHub: [@xfkw](https://github.com/xfkw)
