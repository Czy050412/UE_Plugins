# SandboxLabelSort — UE5 电子沙盘标签深度排序插件

**把 Screen Space UMG 标签按相机距离排出正确的前后层级，并且自动跟随 Actor 的屏幕位置。**

专为电子沙盘 / CIM / 数字孪生场景写的运行时插件：几十个浮在建筑上方的标签全挂在同一个 `CanvasPanel` 上，相机一动就互相穿插、该盖的盖不住。这插件把「按位置跟随 + 按距离排序」压成蓝图里的一次调用。

| | |
|---|---|
| 引擎版本 | UE 5.6（实测） |
| 平台 | Win64 含预编译 · Mac / Linux 需自行编译 |
| 模块 | `SandboxLabelSort`（Runtime） |
| 协议 | Apache-2.0 |

---

## 解决什么问题

Screen Space 的 UMG 没有深度概念。同一个 `CanvasPanel` 上的控件只认一个整数 `ZOrder`。五十个标签挂在五十栋楼上，默认按注册顺序绘制——相机一移动，远处楼的标签就穿到近处楼标签前面去了。

常见的土办法是在蓝图里每帧对数组排序、循环调一百次 `SetZOrder`。能跑，也是六十个节点的面条图。

本插件把这套东西变成一个函数。

## 特性

- **自动世界坐标转屏幕坐标**：`X = 屏幕X - 宽/2`，`Y = 屏幕Y - 高`（标签底边贴在 Actor 上）
- **按距离排 ZOrder**：近处在前、远处在后，全部为负值，永远压不住你的 HUD
- **增量写入**：只回写本帧真正变序的标签，不做整画布刷新
- **深度归并**：距离差小于阈值的标签共享同一 ZOrder，消除两个 Actor 绕同一半径转时的高频抖动
- **视锥剔除**：屏幕外的标签排到最底层（**不改** Visibility）
- **屏幕外投影兜底**：相机背后的 Actor 也能拿到合理的屏幕坐标，不会飞出画布
- **相机三级 fallback**：组件挂在 PlayerController、Pawn 或任意 Actor 上都能找到相机
- **蓝图 / C++ 双通**：全部接口 BlurprintCallable，不需要写子类

## 它不做什么

- 不修改标签的 `Visibility`——显示/隐藏仍由你自己的蓝图事件控制
- 不创建控件——Widget 生命周期归你管
- 不要求特定相机配置，但需要一个可用的 `PlayerCameraManager`

## 安装

### 纯蓝图项目（已带预编译 dll）

1. 把 `SandboxLabelSort/` 整个目录复制到项目的 `Plugins/` 下
2. 重启编辑器
3. 如未自动启用，到 *编辑 → 插件 → UI* 里勾上 **Sandbox Label Sort**

仓库内 `Binaries/Win64/UnrealEditor-SandboxLabelSort.dll` 是针对 **UE 5.6 / Win64 编辑器** 编译的。不需要装 Visual Studio。

### C++ 项目 / 其他平台

删掉插件目录里的 `Binaries/` 和 `Intermediate/`，然后编译项目，UBT 会针对你的引擎版本重编译。Windows 需 VS2022，Mac 需 Xcode，Linux 需 clang。

## 快速上手

### 蓝图接线（只有这一步）

1. 在 Pawn（或 PlayerController）上添加 **Label Manager Component**
2. `Event Tick` 里调一次：

```
Event Tick
  └─ LabelManager → SetManagedLabels (ActorArray, LabelArray)
```

两个数组长度必须一致、按索引一一对应。每个 Label Widget 必须是 `CanvasPanel` 的子控件（有 `CanvasPanelSlot`）。

插件内部自动完成：投影位置 → 计算距离 → 排序 → 写入 Position 和 ZOrder。

**等价于你原来那套 "Set UIPos Auto" 蓝图函数 + ZOrder 排序，合成一次调用。**

### C++ 用法

```cpp
// Pawn 构造函数
LabelManager = CreateDefaultSubobject<ULabelManagerComponent>(TEXT("LabelManager"));

// 标签集合变化时调用（每帧调也没问题，开销很低）
TArray<AActor*> Actors = { Actor1, Actor2, Actor3 };
TArray<UWidget*> Labels = { LabelWidget1, LabelWidget2, LabelWidget3 };
LabelManager->SetManagedLabels(Actors, Labels);
```

## 组件参数（Details 面板）

| 参数 | 默认值 | 说明 |
|---|---|---|
| `bAutoUpdatePosition` | `true` | 自动把 Actor 位置投影到屏幕并设置控件 `CanvasPanelSlot` 位置 |
| `bAutoApplyZOrder` | `true` | 直接写入 `ZOrder` 到 `CanvasPanelSlot`。关掉则改由 `OnLabelOrderChanged` 自行应用 |
| `bAutoTickSort` | `false` | 开启后组件自己 Tick 排序。若蓝图 Tick 里已调 `SetManagedLabels`，保持关闭，否则每帧排两次 |
| `SortEveryNFrames` | `2` | `bAutoTickSort` 开启时的隔帧数 |
| `bEnableFrustumCulling` | `true` | 屏幕外标签排到最底层，不动 Visibility |
| `bUse2DDistance` | `true` | 用 XY 平面距离。俯视沙盘建议开启，否则相机高度会影响层级 |
| `DepthMergeThreshold` | `50` | 距离差小于此值的标签共享 ZOrder，减少抖动 |

## 蓝图 API

| 节点 | 说明 |
|---|---|
| `RegisterLabel (Actor, LabelWidget)` | 注册单个动态标签，触发 `OnLabelRegistered` |
| `UnregisterLabel (Actor)` | 注销该 Actor 对应的标签，触发 `OnLabelUnregistered` |
| `SetManagedLabels (Actors, Labels)` | 批量接管整个标签集合，不触发单标签事件。适合固定标签集 |
| `ClearManagedLabels ()` | 清空（两种模式通用） |
| `ForceSort ()` | 立即排序一次，相机瞬移/切镜后调用 |
| `GetLabelCount ()` | 当前管理的标签数量 |
| `GetAllLabels (OutLabels)` | 取出全部条目，用于调试或手动布局 |

事件：`OnLabelOrderChanged (ChangedLabels)`、`OnLabelRegistered (TargetActor, LabelWidget)`、`OnLabelUnregistered (LabelWidget)`。

## 排序流程

每一轮：

1. 取相机位置/朝向/FOV——优先 Owner 是 PlayerController，其次 Pawn 的 Controller，最后世界里的首个 PlayerController
2. 计算每个 Actor 到相机的距离（3D，或开启 `bUse2DDistance` 时用 XY）
3. 视锥检测，屏幕外的打标记堆到队尾
4. 排序**索引数组**，不移动 `UWidget*`——移动控件指针会白白触发 Slate 重排
5. 赋 `ZOrder = -(排名 + 1)`：最近 `-1`，最远 `-N`。深度归并的条目被夹到同一值
6. 和上一帧做 diff，只回写变化的标签

因为 `ZOrder` 全为负，标签**永远**盖不住 `ZOrder >= 0` 的 UI——导航栏、提示框、弹窗自动在上层，不需要额外处理。

## 常见问题

**标签互相闪烁？**
把 `DepthMergeThreshold` 调到 100~200。这是两个 Actor 的相机距离几乎相同、每帧互换排名导致的。

**标签挡住导航栏了？**
不会。所有标签 ZOrder 都 < 0，`ZOrder >= 0` 的元素自然在上层。如果确实挡了，说明那个 UI 元素的 ZOrder 也是负的。

**Actor 由 AI 控制 / 自由相机能用吗？**
能。只要 owner 链上能找到 `PlayerCameraManager` 就行。纯 `SceneCaptureComponent2D` 场景没有 `PlayerCameraManager`，需要自己把相机变换喂进来。

**引擎版本不对，dll 加载失败？**
预编译二进制锁定 UE 5.6 / Win64 编辑器。其他版本删掉 `Binaries/` 从源码编译。

**为什么 ZOrder 用负数而不是 0..N？**
这样插件永远不会和你的 HUD 抢层级。这是它「扔进去就能用」的关键设计。

## 参与贡献

欢迎提 Issue 和 PR。一个 PR 只做一件事，并注明测试用的引擎版本。提交前请确保 `Intermediate/` 和 `Binaries/` 的临时产物没被带进去（.gitignore 已处理）。

## 协议

Apache License 2.0，详见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。

速查卡（极简版接线说明）：[overview.md](SandboxLabelSort/overview.md)
English docs: [README.md](README.md)
