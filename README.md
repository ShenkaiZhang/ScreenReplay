# ScreenReplay · 屏幕回放

Windows 桌面即时回放工具：把刚刚发生的事留下来。

录制选定显示器的整个画面，切换游戏、浏览器或其他软件时继续缓存。按下快捷键，就能保存最近一段画面和声音。

## 下载与开始

1. 在[本仓库 Releases](https://github.com/ShenkaiZhang/ScreenReplay/releases/latest) 下载 `ScreenReplay-1.1.3-win-x64.zip`，不要下载 GitHub 自动生成的 Source code 压缩包来运行。
2. **完整解压**到一个固定文件夹，然后双击 `ScreenReplay.exe`。
3. 首次启动自动从 OBS 官方 GitHub 下载约 236 MB 的录制引擎，并进行 SHA-256 校验。等待界面显示“准备就绪”。这一步需要联网，以后正常录制可离线使用。
4. 确认显示器、麦克风及保存位置，点击“启动即时回放”。
5. 按 **Ctrl + Alt + F10**，或点击“保存最近一段”。默认保存到 Windows“视频”文件夹中的 `ScreenReplay` 子目录。

发布包不包含 OBS，不需要提前安装或手动配置 OBS。程序下载自己的便携引擎，不修改已经安装的 OBS。

## 功能

- 整个显示器捕获，切换应用不主动中断；多显示器可选择其中一个。
- 即时回放 1–30 分钟，默认保留最近 20 分钟。
- 回放保存后继续缓存，也支持同时进行持续录制。
- 捕获 Windows 当前默认播放设备上的电脑声音和所选麦克风，混合为一条立体声音轨；闲置的其他耳机不再被全部打开。默认设备变化后约 5 秒内跟随。
- 麦克风选择“默认”时跟随普通系统输入，而非独立的默认通讯麦克风；显式选择的设备离线时不会擅自改录其他设备。关闭音频选项并应用设置会释放采集源。
- 指定到其他播放设备的应用声音不录入；如果实际选择蓝牙耳机参与录制，它仍可能占用双设备音频切换。
- 自定义保存快捷键、系统托盘、开机自启动、启动后自动回放。
- OBS 断开后可一键重新连接或启动；仍存活的 OBS 会被复用，不重复启动。

- 画面冻结检测与自动恢复：每 10 秒对照实际桌面，持续约 30–40 秒的明显冻结才尝试重建采集；正常静止不单独触发，保留回放缓存和音频。
- 默认低占用：最高 1080p、30 fps、6 Mbps；支持调整帧率、码率和保存位置。
- 自动选择 NVIDIA NVENC；其他显卡使用 CPU 软件编码，也可手动选择。**当前没有实现 AMD AMF / Intel QSV 硬件编码**，软件编码的 CPU 占用会更高。

## 需要什么系统

- Windows 10 22H2 / Windows 11，x64。此发布包不支持 macOS、Linux、32 位 Windows 或 ARM64 原生运行。
- .NET Framework 4.8（现代 Windows 10/11 通常已包含）。不需要 Python、Node.js 或 .NET SDK。
- 最新显卡驱动，以及 [Microsoft Visual C++ v14 x64 运行库](https://aka.ms/vc14/vc_redist.x64.exe)。部分全新系统需要先安装运行库。
- 首次准备需要访问 GitHub，并预留约 2 GB 磁盘空间；录像另占空间。

普通运行不需要管理员权限。微软运行库安装可能要求管理员确认。本项目未购买代码签名证书；下载来源和校验值请以仓库 Release 为准。

## 使用习惯

| 操作 | 方法 |
| --- | --- |
| 保存回放 | Ctrl + Alt + F10，或保存按钮 |
| 启停回放 | Ctrl + Alt + F9，或启停按钮 |
| 修改保存快捷键 | 点击输入框，按下组合键，再点“保存偏好” |
| 开机后自动缓存 | 勾选“开机自启动”和“启动后自动开启即时回放”，点“保存偏好” |
| 换目录、码率或编码模式 | 先停止回放与持续录制，修改后点“应用设置” |
| OBS 已关闭 | 点击“恢复画面 / 连接 OBS”，或使用托盘同名菜单 |
| 完全退出 | 使用界面或托盘“退出”；关闭窗口只会收起到托盘 |

两项自动启动设置默认关闭。保存快捷键冲突会提示；其他软件拦截键盘输入时，可改用按钮或更换组合键。移动解压目录后，请重新保存自启动偏好，更新启动路径。

## 内存与画质

20 分钟、6 Mbps 的视频缓存理论约 **900 MB**，音频约 29 MB，另有 OBS、画面采集及缓冲开销。这不是总内存上限，缓存会随时间增长，积满后循环替换。

低占用模式缩小输出分辨率并降低编码计算量，快速运动和细小文字的清晰度可能下降。想进一步减少内存，应缩短回放时长或降低码率。隐藏控制面板会暂停音量表消息，不会静音或停止录制。

## 数据位置与隐私

| 内容 | 位置 |
| --- | --- |
| 设置、日志及引擎 | `%LOCALAPPDATA%\ScreenReplayCommunity` |
| 默认录像 | Windows“视频”目录下的 `ScreenReplay` |
| 开机自启动 | 当前用户 Run 项 `ScreenReplayCommunity` |

首次准备只下载官方引擎；本程序没有账号、遥测或录像上传功能。OBS 控制连接使用随机密码，程序连接本机地址。**不要公开 `connection.json`、OBS WebSocket 配置、个人日志或录像。**

卸载前取消自启动并退出程序，再删除解压目录。个人设置和下载的引擎留在上述用户目录，确认不再需要后可手动删除。录像不会自动删除。

## 限制

- 回放是内存缓存。OBS 退出、崩溃、断电或停止回放后，未保存的内容无法恢复。
- “整屏”指当前选定的一块显示器，不是多屏拼接。
- 锁屏、UAC 安全桌面、受保护视频、显示器断连及显卡驱动重置可能导致画面不可采集。
- 新插入的播放设备需停止录制后“应用设置”重新枚举；多个设备播放相同音频可能产生叠加。
- 本机验证不代表所有显卡、驱动、游戏或独占全屏环境都已覆盖。发布验证范围见 [验证记录](docs/VALIDATION.md)。

## 构建与开发

源代码为 C# / Windows Forms，使用 Windows 自带的 .NET Framework 编译器；无第三方 NuGet 依赖。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
```

生成文件位于 `.build` 和 `dist`，不会进入源码包。运行真实桌面录制测试前，阅读 [开发与验证](docs/DEVELOPMENT.md)。

维护者上传步骤见 [GitHub 发布说明](docs/PUBLISHING.md)。首次准备失败及离线导入方法见 [常见问题](docs/TROUBLESHOOTING.md)。

## 许可与来源

本项目独立编写的控制程序使用 [MIT License](LICENSE)。录制引擎为 [OBS Studio 33.0.3](https://github.com/obsproject/obs-studio/releases/tag/33.0.3)，由用户首次运行时从官方渠道下载，其许可为 GPL-2.0-or-later。第三方说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。本项目不隶属于 OBS Project。
