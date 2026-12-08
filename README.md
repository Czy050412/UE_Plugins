# UE_Plugins

**Unreal Engine 5 插件合集 · 自己做给自己用的，顺手开源。**

每个子目录是一个独立插件或配套工具，互相不依赖。插件都是"扔进 `Plugins/` 重启编辑器就能用"的形态 —— 带预编译 dll，纯蓝图项目不需要装 Visual Studio。

| 目录 | 内容 | 引擎 | 体积 |
|---|---|---|---|
| [`SandboxLabelSort/`](SandboxLabelSort/) | **屏幕空间 UMG 标签深度排序** —— 按相机距离排出正确前后层级 + 自动跟随 Actor 位置。电子沙盘 / CIM / 数字孪生场景专用。 | 5.6 | dll 143KB |
| [`Tools/PluginRebuilder/`](Tools/PluginRebuilder/) | **插件一键重编译工具** —— GUI 包一层 `RunUAT BuildPlugin`，自动探引擎、提权、校验产物、回填 dll。 | 4.20 – 5.9 | exe 44KB |

---

## 快速取用

**要标签排序** → 把 [`SandboxLabelSort/`](SandboxLabelSort/) 整个目录复制到你的 `Plugins/`，重启编辑器。接线文档：[中文](SandboxLabelSort/README.zh-CN.md) / [English](SandboxLabelSort/README.md)

**要重编译插件** → 直接跑 [`Tools/PluginRebuilder/dist/PluginRebuilder.exe`](Tools/PluginRebuilder/dist/PluginRebuilder.exe)，双击即用。说明文档：[PluginRebuilder](Tools/PluginRebuilder/README.md)

---

## 关于这个仓库

三个原则：

1. **能用 > 好看。** 每个插件都从真实项目里抠出来，是解决具体问题的，不是演示品。
2. **不写没验证过的东西。** 文档里每个"已知坑"都是踩出来的，不是从论坛抄的。
3. **零配置。** 预编译 dll 随仓库走，`Binaries/Win64` 是故意提交的，别嫌它占体积 —— 它省掉的是你装 VS 和编引擎的时间。

引擎版本升级后 dll 会失配（`BuildId` 对不上），用 `Tools/PluginRebuilder` 重编一次即可。

---

## 目录约定

```
UE_Plugins/
├── <PluginName>/            一个插件一个目录，目录名 == 模块名（必须，否则 UE 找不到模块）
│   ├── <PluginName>.uplugin
│   ├── Source/              源码（打包时 UE 会从这里编 Game 模块）
│   ├── Binaries/Win64/      预编译 Editor dll + .modules（提交进仓库）
│   ├── Config/
│   └── README.md
├── Tools/                   非插件类工具
└── Intermediate/            永远不进仓库（已在 .gitignore）
```

新增插件照这个结构摆，`git add` 就行。

---

## 许可

Apache License 2.0 —— 见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。商用、修改、再分发都行，保留版权声明即可。

---

## License

Apache-2.0. Free for commercial use; keep the copyright notice.
