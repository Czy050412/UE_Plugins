# SandboxLabelSort — UE5 电子沙盘标签排序插件

## 一句话用法

蓝图 Tick 里调 `SetManagedLabels(ActorArray, LabelArray)`，插件自动完成位置更新 + 层级排序。不需要任何其他操作。

---

## 安装

将 `SandboxLabelSort/` 复制到项目 `Plugins/` 下，重启编辑器。

---

## 蓝图接线（只有这一步）

```
Event Tick
  → LabelManager → SetManagedLabels (ActorArray, LabelArray)
```

插件内部自动：
1. 把每个 Actor 的世界位置投影到屏幕坐标
2. 根据控件大小计算居中位置：`X = ScreenX - Width/2`，`Y = ScreenY - Height`（底部对齐 Actor）
3. 设置 CanvasPanelSlot 的 Position
4. 计算每个 Actor 到相机的距离
5. 近处 ZOrder 高（前景），远处低（背景）
6. 直接写入 Widget 的 CanvasPanelSlot ZOrder

**等价于你原来的 "Set UIPos Auto" 蓝图函数 + ZOrder 排序，合为一个调用。**

---

## ZOrder 范围

所有 ZOrder 均为 **负值**（最近 → -1，最远 → -N）。

- 不会阻挡导航栏或其他 ZOrder >= 0 的 UI 元素
- 标签之间的前后关系正确：近的在前，远的在后

---

## 可见性说明

插件 **不会修改** 标签 Widget 的 Visibility（显示/隐藏）。

- 显示和隐藏由你自己的蓝图事件控制
- 插件只管位置和渲染层级

---

## 前置条件

- Pawn 上添加 `LabelManagerComponent` 组件
- ActorArray 和 LabelArray 长度一致，按索引一一对应
- LabelWidget 必须是 CanvasPanel 的子控件（有 CanvasPanelSlot）

---

## 性能调参（Details 面板）

| 参数 | 默认值 | 说明 |
|---|---|---|
| bAutoUpdatePosition | true | 自动投影 Actor 位置到屏幕并设 SetPosition |
| bAutoApplyZOrder | true | 自动写 ZOrder 到 CanvasPanelSlot |
| bAutoTickSort | false | 关闭=由蓝图 Tick 驱动；开启=插件自己 Tick |
| SortEveryNFrames | 2 | bAutoTickSort 开启时，每 N 帧排序一次 |
| bEnableFrustumCulling | true | 屏幕外标签排到最底层（不动 Visibility） |
| bUse2DDistance | true | 俯视沙盘用 2D(XY)距离 |
| DepthMergeThreshold | 50 | 距离差小于此值的标签共享 ZOrder，减少抖动 |

---

## FAQ

**标签偶尔抖动？** 增大 DepthMergeThreshold（100~200）。

**Pawn 直接控制模式？** 挂在 Pawn 上，插件自动三级 fallback 获取 PlayerController 和相机。

**不想自动设位置只要排序？** 关掉 bAutoUpdatePosition 即可。

**标签挡住导航栏？** 不会。所有 ZOrder 都是负值，导航栏 ZOrder >= 0 自然在标签上层。

---

## C++ 使用

```cpp
// Pawn 构造函数
LabelManager = CreateDefaultSubobject<ULabelManagerComponent>(TEXT("LabelManager"));

// Tick 或任何时机
TArray<AActor*> Actors = { Actor1, Actor2, Actor3 };
TArray<UWidget*> Labels = { LabelWidget1, LabelWidget2, LabelWidget3 };
LabelManager->SetManagedLabels(Actors, Labels);
```
