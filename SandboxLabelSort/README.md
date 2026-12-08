# SandboxLabelSort

**Distance-based depth sorting for Screen Space UMG labels in Unreal Engine 5.**

A tiny runtime plugin that keeps world-anchored UMG labels in the correct visual stacking order — the closer an actor is to the camera, the higher its label draws — and moves each label to its actor's projected screen position. One blueprint call per tick, no widget-by-widget fiddling.

Built for electronic sandbox / CIM / digital-twin projects where dozens of floating labels all live on a single `CanvasPanel` and naturally want to draw through each other.

| | |
|---|---|
| Engine | UE 5.6 (tested) |
| Platforms | Win64 prebuilt · Mac / Linux build from source |
| Module | `SandboxLabelSort` (Runtime) |
| License | Apache-2.0 |

---

## The problem

Screen Space UMG has no depth. Every widget on a `CanvasPanel` is ordered by a single integer — `ZOrder`. If you have 50 labels anchored to 50 buildings in a top-down sandbox view, they will draw in registration order and look wrong as soon as the camera moves: a label belonging to a far building punches through a label belonging to a near one.

The usual hack is a per-label blueprint graph that sorts an array every tick and calls `SetZOrder` a hundred times. It works, it is also 60 nodes of spaghetti.

This plugin reduces it to one call.

## Features

- **Automatic world-to-screen projection.** Each label's widget position is updated to its actor's screen position: `X = ScreenX - Width / 2`, `Y = ScreenY - Height` (bottom edge sits on the actor).
- **Distance-based ZOrder.** Near = foreground, far = background, all values negative so labels never cover your HUD.
- **Incremental updates.** Only labels whose order actually changed get written back — no full-canvas invalidation every frame.
- **Depth merging.** Labels within a configurable distance threshold share a ZOrder, which kills the flicker you get when two actors orbit around the same radius.
- **Frustum culling.** Off-screen labels are pushed to the back of the stack (their `Visibility` is never touched).
- **Off-screen projection fallback.** Behind-camera actors still get a sane screen position instead of a garbage one.
- **Camera source fallback chain.** Works whether the component sits on a `PlayerController`, a `Pawn`, or literally any actor — it will find the camera.
- **Blueprint and C++.** Everything is exposed to blueprints; nothing requires a subclass.

## What it does NOT do

- It does **not** change label `Visibility`. Show/hide stays in your own logic.
- It does **not** create widgets. You own the widget lifetime.
- It does **not** require a specific camera setup — but it does need *a* `PlayerCameraManager`.

## Installation

### Blueprint-only project (prebuilt binaries included)

1. Copy `SandboxLabelSort/` into your project's `Plugins/` folder.
2. Restart the editor.
3. Enable **Sandbox Label Sort** under *Edit → Plugins → UI* if it is not already on.

The shipped `Binaries/Win64/UnrealEditor-SandboxLabelSort.dll` is built against **UE 5.6 / Win64 Editor**. No Visual Studio required.

### C++ project / other platforms

Delete `Binaries/` and `Intermediate/` from the plugin folder, then build your project. UBT will compile the module against your engine version. Requires a C++ toolchain (Visual Studio 2022 on Windows, Xcode on Mac, clang on Linux).

## Quick start

### Blueprint

1. Add a **Label Manager Component** to your Pawn (or Player Controller).
2. In `Event Tick`:

```
Event Tick
  └─ LabelManager → SetManagedLabels (ActorArray, LabelArray)
```

That is the entire setup. `ActorArray` and `LabelArray` must be the same length and index-aligned. Each label widget must be a child of a `CanvasPanel` (it needs a `CanvasPanelSlot`).

### C++

```cpp
// Pawn constructor
LabelManager = CreateDefaultSubobject<ULabelManagerComponent>(TEXT("LabelManager"));

// Whenever your label set changes (or every tick, it is cheap)
TArray<AActor*> Actors = { Actor1, Actor2, Actor3 };
TArray<UWidget*> Labels = { LabelWidget1, LabelWidget2, LabelWidget3 };
LabelManager->SetManagedLabels(Actors, Labels);
```

## Component settings

All under *Details → LabelSystem*.

| Property | Default | Description |
|---|---|---|
| `bAutoUpdatePosition` | `true` | Project each actor to screen space and set the widget's `CanvasPanelSlot` position every frame. |
| `bAutoApplyZOrder` | `true` | Write the computed `ZOrder` straight into each widget's `CanvasPanelSlot`. Turn off if you want to apply it yourself from `OnLabelOrderChanged`. |
| `bAutoTickSort` | `false` | Let the component tick and sort on its own. Leave off when you already call `SetManagedLabels` from blueprint Tick, otherwise you sort twice per frame. |
| `SortEveryNFrames` | `2` | Throttle interval used when `bAutoTickSort` is on. |
| `bEnableFrustumCulling` | `true` | Off-screen labels sink to the bottom of the stack. Visibility is untouched. |
| `bUse2DDistance` | `true` | Use XY distance instead of 3D. Recommended for top-down sandbox views — camera height should not affect stacking. |
| `DepthMergeThreshold` | `50.0` | Labels whose distances differ by less than this share one `ZOrder`. Raise it (100–200) if labels flicker against each other. |

## Blueprint API

| Node | Description |
|---|---|
| `RegisterLabel (Actor, LabelWidget)` | Add a single dynamically created label. Fires `OnLabelRegistered`. |
| `UnregisterLabel (Actor)` | Remove the label bound to this actor. Fires `OnLabelUnregistered`. |
| `SetManagedLabels (Actors, Labels)` | Batch mode. Takes over the whole set at once, no per-label events. Ideal for fixed label sets. |
| `ClearManagedLabels ()` | Drop everything, both modes. |
| `ForceSort ()` | Sort immediately — call after a camera teleport or a cut. |
| `GetLabelCount ()` | Number of managed labels. |
| `GetAllLabels (OutLabels)` | Current entries, for debug or manual layout. |

Events: `OnLabelOrderChanged (ChangedLabels)`, `OnLabelRegistered (TargetActor, LabelWidget)`, `OnLabelUnregistered (LabelWidget)`.

## How the sort works

Per pass:

1. Read camera location, rotation and FOV — from the owner `PlayerController`, else from the Pawn's controller, else from the world's first player controller.
2. Compute each actor's distance to the camera (3D, or XY when `bUse2DDistance`).
3. Frustum-test each actor; off-screen entries are flagged and pushed to the tail.
4. Sort an **index array**, never the widget pointers. Moving `UWidget*` around would trigger Slate re-layout for no reason.
5. Assign `ZOrder = -(rank + 1)` — nearest gets `-1`, farthest gets `-N`. Merged-depth entries are clamped into the same value.
6. Diff against last frame's values and write back only the deltas.

Because every `ZOrder` is negative, labels can never cover UI with `ZOrder >= 0` — navigation bars, tooltips and modals automatically sit on top without any extra work.

## FAQ

**Labels flicker against each other.**
Raise `DepthMergeThreshold` to 100–200. You are seeing two actors with nearly identical camera distance swap ranks each frame.

**Labels are behind my navigation bar / modal.**
They are not — labels live at `ZOrder < 0`, so anything at `ZOrder >= 0` draws on top. If a label covers your UI, that UI element is sitting at a negative `ZOrder` too.

**Can I use this on an AI-controlled or free camera?**
Yes. Any `PlayerCameraManager` reachable through the owner chain works. For a pure `SceneCaptureComponent2D` there is no `PlayerCameraManager`; you would need to feed the camera transform in yourself.

**Engine version mismatch — the DLL will not load.**
Prebuilt binaries are locked to UE 5.6 / Win64 Editor. Delete `Binaries/` and build from source for any other version.

**Why is `ZOrder` negative instead of 0..N?**
So the plugin can never fight with your HUD. This is the single design decision that makes it drop-in.

## Contributing

Issues and PRs are welcome. Please keep pull requests scoped to one change, and mention the engine version you tested against. Removing `Intermediate/` and `Binaries/` from your PR is expected — the gitignore handles it.

## License

Apache License 2.0. See [LICENSE](../LICENSE) and [NOTICE](../NOTICE).

中文文档：[README.zh-CN.md](README.zh-CN.md)
