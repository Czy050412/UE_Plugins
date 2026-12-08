# UE Plugin Rebuilder

**把 UE C++ 插件一键重编译到任意已安装的引擎版本 —— 双击 exe，选版本，点一下，完事。**

一个 44KB 的单文件小工具，零运行库依赖（Win10 1607+ 自带 .NET Framework 4.8），专门解决"插件只有 5.6 的 dll，我项目是 5.3 / 5.9 怎么办"这种日常麻烦。

![size](https://img.shields.io/badge/size-44KB-brightgreen)
![platform](https://img.shields.io/badge/platform-Windows-blue)
![engine](https://img.shields.io/badge/UE-4.20%20%E2%80%93%205.9-orange)
![license](https://img.shields.io/badge/license-Apache--2.0-lightgrey)

---

## 它解决什么

你拿到一个插件，`uplugin` 写的是 `"EngineVersion": "5.6.0"`，`Binaries/Win64` 里躺着一个 5.6 编的 dll。你的项目是 5.3 或 5.9，编辑器打开就报：

> The following modules are missing or built with a different engine version: XXX. Would you like to rebuild them now?

点 Yes → `Engine modules are out of date, and cannot be compiled while the engine is running.`

死循环。想手动解决，就得背下这一长串命令：

```
RunUAT.bat BuildPlugin -Plugin="F:\...\XXX.uplugin" -Package="F:\...\out" -TargetPlatforms=Win64
```

还得记住：清 Intermediate、关编辑器、路径别带中文、UBA 可能坏文件、5.6 的 UBT 有个 ArgumentNullException 的雷……

这工具把这些全包了。界面就四个步骤：**选引擎 → 选插件 → 选输出 → 开始编译**。

## 功能

| 功能 | 说明 |
|---|---|
| **自动探测引擎** | 扫 Epic Launcher 安装清单（`LauncherInstalled.dat`）+ 各盘符常见安装目录，读出精确的 `Major.Minor.Patch` 和 Changelist |
| **自定义引擎路径** | 引擎装在变态位置？手选根目录，工具自己校验 `RunUAT.bat` + `Build.version` 是否齐全 |
| **版本范围 4.20 – 5.9** | 超范围仍允许尝试，但会先警告 |
| **兼容性预检** | 比对插件声明的 `EngineVersion` 和目标版本，扫描源码里的版本指纹（`TObjectPtr`、`CppStandard = Cpp20`、`UE::` 命名空间等），提前告诉你"这次大概率会炸" |
| **一键 BuildPlugin** | 自动拼命令行、自动提权（写引擎目录需要）、实时流式显示日志、错误行标红 |
| **产物真伪校验** | 不信退出码。编完去输出目录找 `UnrealEditor-*.dll`，找不到就是失败 —— 这是唯一可靠的判定 |
| **BuildId 比对** | 自动比对引擎的 `UnrealEditor.modules` 和插件产物的 `BuildId`，一致才代表纯蓝图项目能零编译加载 |
| **自动回填** | 编完把 `Binaries/Win64/*`（dll + `.modules`）复制回你的插件目录，不用手工搬 |
| **编辑器占用检测** | 编译前扫 `UnrealEditor.exe` 进程，先拦住你："这玩意占着 AutomationTool 的锁，编不了" |
| **诊断模式** | `PluginRebuilder.exe --scan out.txt` 打印探测到的所有引擎，排查"为什么没认出我的引擎" |

## 下载即用

仓库里 `dist/PluginRebuilder.exe` 就是成品，44KB，直接双击。

首次启动会弹 UAC —— **这是必须的**。UBT 和 UnrealHeaderTool 要往引擎安装目录里写 timestamp 和中间文件，不提权就会报：

> Couldn't write Timestamp file: Access to the path 'C:\Program Files\...\UHT\Timestamp' is denied

## 使用步骤

1. **选引擎**。下拉框列出本机所有能用的引擎，格式 `UE 5.6 (1) — C:\Program Files\Epic Games\UE_5.6`。括号里是 Patch 版本。没出现你的引擎？点「添加自定义…」手选引擎根目录（里面有 `Engine\Build\BatchFiles\RunUAT.bat` 的那个）。
2. **选插件**。挑 `.uplugin` 文件。下方会显示插件的 FriendlyName、声明的引擎版本、模块名。
3. **选输出目录**。默认 `<插件目录的上级>\_BuildOutput`。**不能选插件目录本身或其子目录**，否则 BuildPlugin 会把自己复制进自己。
4. **点「开始编译」**。想彻底重编勾上"连同 Binaries 一起删"。默认勾着"编译后回填"。

编译过程日志实时滚动，红色是错误行。结束时：
- 成功 → 弹窗告诉你产物 dll 的完整路径
- 失败 → 弹出错误摘要（自动从几千行日志里挑出 `error:` / `LNK` / `Build failed` 那几十行）

## 重要：关于"高版本编到低版本"

**这是本工具最需要说清楚的一件事，别被"支持 4.20–5.9"误导。**

编译必须用**目标版本引擎自带的 UBT**。所以：

- ✅ **工具能做到**：自动找到你想要的版本、调那个版本的 RunUAT、把命令拼对、把产物搬回来。版本列表就是本机真实装了什么。
- ❌ **工具做不到**：把 UE 5.6 的 API 变回 UE 4.20 的 API。

举个具体的例子：插件源码里写了 `TObjectPtr<UObject>`（UE5 引入）或 `CppStandard = CppStandardVersion.Cpp20`，你拿 4.20 编它，UBT 会直接吐一片 `C2065 未定义标识符`、`CS0117`。**这不是工具能修的，只能改源码。**

所以「从高版本往低版本编」的真实含义是：**用低版本引擎重新编译，编译结果取决于源码是否兼容低版本**。工具会提前扫描源码给你警告（预检里的 `Danger` 项），但它不会、也不应该假装能自动修代码。

**什么时候降级编译能成？** 插件源码只用了跨版本稳定的基础 API（`UObject`、`UUserWidget`、`CanvasPanelSlot` 这类）。业务逻辑越简单，成功率越高。

## 已知坑（工具已内置规避）

这些是实打实踩出来的，不是网上抄的：

| 坑 | 现象 | 工具怎么处理 |
|---|---|---|
| 编辑器占用 UAT 锁 | `A conflicting instance of AutomationTool is already running` | 编译前扫进程，弹窗拦住并列出 PID |
| 写引擎目录被拒 | `Couldn't write Timestamp file ... Access is denied` | exe manifest 声明 `requireAdministrator`，启动即提权 |
| 退出码骗人 | 退出码 0 但根本没产物 | 不信退出码，只认 `Binaries/Win64/UnrealEditor-*.dll` 是否存在 |
| BuildId 不匹配 | dll 在，但纯蓝图项目仍要求重编 | 编完自动比对 `UnrealEditor.modules` 的 BuildId |
| 命令行引号被吃 | 中文/空格路径下参数丢失，UAT 报 `Could not find plugin` | 用 `cmd /c ""prog" args"` 双引号形式，已实测带空格路径参数完整到达 |
| 输出目录递归 | 输出选在插件目录内，包越滚越大 | UI 层直接拒绝这种路径 |
| 权限/锁导致残留 | 旧 `Intermediate` 干扰增量编译 | 提供"编译前删除"选项 |

## 版本范围

- **下限 4.20**：再往下的引擎 UBT 行为和现代版本差异太大，不保证命令兼容
- **上限 5.9**：当前实测到的最高版本。装了更新版本照样能自定义添加（会提示超范围，但允许试）
- 列表里出现什么，取决于你机器上真正装了什么

## 从源码构建

需要 .NET SDK（任意 6.0 以上版本都行）：

```bash
cd src
dotnet build PluginRebuilder.csproj -c Release -o ../dist
```

产物 `dist/PluginRebuilder.exe`，约 44KB。无第三方依赖，WinForms 全部手写布局，没有设计师文件。

源码只有 5 个文件：

| 文件 | 职责 |
|---|---|
| `EngineScanner.cs` | 引擎探测与版本解析 |
| `PluginInspector.cs` | `.uplugin` 解析 + 兼容性预检 |
| `BuildRunner.cs` | 进程启动、日志流、产物校验、回填 |
| `MainForm.cs` | 全部 UI |
| `Program.cs` | 入口 + `--scan` 诊断模式 |

## 许可

Apache License 2.0 —— 见仓库根目录的 [LICENSE](../../LICENSE)。

这个工具是我自己重编译 UE 插件时被坑出来的，踩的坑和修法都在上面表格里。拿去用，出问题提 Issue。
