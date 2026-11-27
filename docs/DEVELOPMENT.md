# 开发与验证

## 代码位置

| 文件 | 负责内容 |
| --- | --- |
| `EngineRuntime.cs` | 固定官方引擎下载、哈希校验、安全解压、独立运行目录 |
| `EncodingProfile.cs` | 自动/手动编码选择及编码参数 |
| `CaptureEngine.cs` | OBS生命周期、场景与声音源、回放和持续录制 |
| `ObsClient.cs` | WebSocket认证、请求响应、事件订阅、断线隔离 |
| `MainForm.cs` | 控制面板、托盘、热键消息及交互 |
| `Preferences.cs` | 热键注册、自启动项 |
| `Program.cs` | 程序入口、单实例、后台启动 |

只使用.NET Framework系统程序集。可以直接运行 `build.ps1`，不需要Visual Studio或NuGet还原。

## 检查

`test.ps1` 编译并验证默认配置、编码选择、快捷键合法性、压缩包路径越界和下载哈希拒绝逻辑。它不录屏，也不写自启动项。

真实引擎集成测试会录制当前桌面及音频，应在没有敏感内容的桌面上主动运行：

```powershell
.\test-engine.ps1 -TestDataDirectory "$env:TEMP\ScreenReplay-Integration"
```

测试目录必须没有旧的 `settings.json`。可用 `-ObsArchive <官方ZIP路径>` 导入已下载的固定版本压缩包；仍会经过同样的SHA-256校验与解压逻辑。未提供ZIP时自动下载。

它验证新配置启动、回放保存、持续录制、真实连接断开后复用OBS、CPU编码切换以及完全退出后的再次启动。结果和测试录像留在测试目录，由运行者确认后删除。测试不会改动正式用户数据和自启动项。

CI只执行核心测试，不在无交互桌面的虚拟机上冒充真实录屏验证。实录结果见 `VALIDATION.md`。

## 打包规则

`package.ps1` 使用明确的文件白名单生成源码ZIP和运行ZIP。它不读取本机用户设置、OBS配置、录像、连接密码或其他工作目录。发布包不带OBS。

提交前应检查 `git status`，确保没有个人数据；不要把运行时日志附在公开问题中而不检查其内容。
