# 上传到 GitHub

## 交付物分别放哪里

| 文件 | 用途 |
| --- | --- |
| `ScreenReplay-1.1.2-source.zip` | 解压后将 `ScreenReplay` 里的源码文件放入仓库根目录 |
| `ScreenReplay-1.1.2-win-x64.zip` | 上传到 Release 的附件，普通用户下载这个 |
| `SHA256SUMS.txt` | 与二进制压缩包一起上传到 Release，便于核对完整性 |

不要把运行过的软件文件夹整体上传，也不要把源码 ZIP 当作仓库里的唯一文件。仓库根目录应该能直接看到 `README.md`、`src`、`LICENSE` 等文件。

## 发布步骤

1. 新建空仓库，建议名称 `ScreenReplay`。描述可用：**Windows 整屏即时回放：电脑声音与麦克风、自定义快捷键、低占用模式。**
2. 在本地解压源码包，进入包含 `README.md` 的目录。用 `git init` 初始化后，通过GitHub Desktop“Add local repository / Publish repository”提交与发布，或使用Git命令推送。不要上传 `.build`、`dist`、个人用户目录、录像和OBS引擎。
3. 源码中的 `.github/workflows/build.yml` 会运行编译、核心检查和打包；它只生成 Actions 产物，不自动公开发布 Release。
4. 在仓库 Releases 点击“Draft a new release”，创建 tag `v1.1.2`，标题 `ScreenReplay 1.1.2`。
5. 上传 Windows 下载 ZIP 和 `SHA256SUMS.txt`，也可附上准备好的源码 ZIP；核对附件名称后发布。

发布说明可使用下面的文字：

> Windows 整屏即时回放工具，支持电脑声音与麦克风、自定义保存快捷键、托盘和开机自动回放。默认保留20分钟，1080p/30fps/6Mbps。
>
> 普通用户请下载 ScreenReplay-1.1.2-win-x64.zip，完整解压后打开 ScreenReplay.exe。发布包不包含OBS；首次启动联网下载并校验官方OBS，准备完成后可离线使用。
>
> 系统要求：Windows 10 22H2 / Windows 11 x64、.NET Framework 4.8、Visual C++ v14 x64运行库。自动优先NVIDIA编码，其他显卡使用CPU兼容编码。
>
> 请查看README中的缓存、画质取舍和特殊桌面捕获限制。

## 后续更新

修改版本号时同时更新 `src/AssemblyInfo.cs`、`src/EngineRuntime.cs` 的 User-Agent、`app.manifest`、打包脚本、工作流产物名称和文档。更新OBS版本时，必须核验官方压缩包SHA-256并重新实录验证；不要只把下载地址改成 `latest`。

当前仓库：https://github.com/ShenkaiZhang/ScreenReplay

下载页面：https://github.com/ShenkaiZhang/ScreenReplay/releases/latest

后续版本按上述流程更新源码、重新验证并发布。
