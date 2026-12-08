// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
// SandboxLabelSort — Label Manager Component Implementation
// FIX: Off-screen labels now get correct position via manual projection fallback.

#include "LabelManagerComponent.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/Pawn.h"
#include "Camera/PlayerCameraManager.h"
#include "Components/Widget.h"
#include "Components/CanvasPanelSlot.h"
#include "Blueprint/WidgetLayoutLibrary.h"
#include "Engine/LocalPlayer.h"       // FIX: needed for ULocalPlayer / CalcSceneView
#include "Engine/World.h"              // FIX: needed for UWorld full definition (Game target)
#include "Engine/GameViewportClient.h" // FIX: needed for UGameViewportClient full definition
#include "SceneView.h"               // FIX: needed for FSceneView, FSceneViewFamilyContext
#include "UnrealClient.h"            // FIX: needed for FViewport full definition

// ============================================================================
// Constructor
// ============================================================================
ULabelManagerComponent::ULabelManagerComponent()
{
	PrimaryComponentTick.bCanEverTick = true;
	PrimaryComponentTick.bStartWithTickEnabled = true;
	// Critical: sort AFTER camera update so we get current-frame camera position
	PrimaryComponentTick.TickGroup = TG_PostUpdateWork;
}

// ============================================================================
// GetCameraInfo — flexible camera source lookup
// Works regardless of whether the component is on a PlayerController,
// a Pawn (direct control), or any other Actor.
// ============================================================================
bool ULabelManagerComponent::GetCameraInfo(FVector& OutLoc, FRotator& OutRot, float& OutFOV) const
{
	// Try 1: Owner is PlayerController (original design)
	const APlayerController* PC = Cast<APlayerController>(GetOwner());
	if (PC && PC->PlayerCameraManager)
	{
		OutLoc = PC->PlayerCameraManager->GetCameraLocation();
		OutRot = PC->PlayerCameraManager->GetCameraRotation();
		OutFOV = PC->PlayerCameraManager->GetFOVAngle();
		return true;
	}

	// Try 2: Owner is a Pawn — get its controller (PlayerController or AI)
	const APawn* Pawn = Cast<APawn>(GetOwner());
	if (Pawn)
	{
		PC = Cast<APlayerController>(Pawn->GetController());
		if (PC && PC->PlayerCameraManager)
		{
			OutLoc = PC->PlayerCameraManager->GetCameraLocation();
			OutRot = PC->PlayerCameraManager->GetCameraRotation();
			OutFOV = PC->PlayerCameraManager->GetFOVAngle();
			return true;
		}
	}

	// Try 3: Fallback — grab any local PlayerController from the world
	const UWorld* World = GetWorld();
	if (World)
	{
		PC = World->GetFirstPlayerController();
		if (PC && PC->PlayerCameraManager)
		{
			OutLoc = PC->PlayerCameraManager->GetCameraLocation();
			OutRot = PC->PlayerCameraManager->GetCameraRotation();
			OutFOV = PC->PlayerCameraManager->GetFOVAngle();
			return true;
		}
	}

	return false;
}

// ============================================================================
// GetPlayerController — reusable PC lookup for screen projection
// Same fallback chain as GetCameraInfo
// ============================================================================
APlayerController* ULabelManagerComponent::GetPlayerController() const
{
	// Try 1: Owner is PlayerController
	APlayerController* PC = Cast<APlayerController>(GetOwner());
	if (PC) return PC;

	// Try 2: Owner is a Pawn — get its controller
	if (const APawn* Pawn = Cast<APawn>(GetOwner()))
	{
		PC = Cast<APlayerController>(Pawn->GetController());
		if (PC) return PC;
	}

	// Try 3: Fallback — grab any local PlayerController from the world
	if (const UWorld* World = GetWorld())
	{
		return World->GetFirstPlayerController();
	}

	return nullptr;
}

// ============================================================================
// UpdateLabelPositions — project actor world location to screen, set widget pos
// Mirrors the blueprint "Set UIPos Auto" logic exactly:
//   X = ScreenX - SlotSize.X / 2  (horizontal center)
//   Y = ScreenY - SlotSize.Y      (bottom align to actor)
//
// FIX: When UE's ProjectWorldLocationToWidgetPosition fails (actor behind camera
// or off-screen), we now fall back to ProjectWorldToScreenExtended which computes
// a correct extended screen position. Labels are NEVER skipped — they always
// get a position update, even when off-screen.
// ============================================================================
void ULabelManagerComponent::UpdateLabelPositions()
{
	APlayerController* PC = GetPlayerController();
	if (!PC) return;

	for (FLabelEntry& Entry : LabelEntries)
	{
		if (!Entry.TargetActor || !Entry.LabelWidget) continue;

		// Step 1: Get Actor world location
		const FVector ActorLoc = Entry.TargetActor->GetActorLocation();

		// Step 2: Project to widget screen position (same as blueprint's ProjectWorldLocationToWidgetPosition)
		FVector2D ScreenPosition(0.f, 0.f);
		const bool bProjected = UWidgetLayoutLibrary::ProjectWorldLocationToWidgetPosition(
			PC, ActorLoc, ScreenPosition, false);

		// FIX: When standard projection fails (actor behind camera or off-screen),
		// use manual projection that handles behind-camera points correctly.
		// This ensures ALL labels stay aligned to their actors, even when off-screen.
		// Visibility is NOT affected — the user's manual show/hide is untouched.
		if (!bProjected)
		{
			ScreenPosition = ProjectWorldToScreenExtended(PC, ActorLoc);
		}

		// Step 3: Get CanvasPanelSlot
		UCanvasPanelSlot* Slot = Cast<UCanvasPanelSlot>(Entry.LabelWidget->Slot);
		if (!Slot) continue;

		// Step 4: Get Slot Size
		const FVector2D SlotSize = Slot->GetSize();

		// Step 5: Calculate centered position (same as original blueprint)
		//   X = ScreenX - Width/2  → horizontal center
		//   Y = ScreenY - Height   → bottom align to actor
		const FVector2D NewPosition(
			ScreenPosition.X - SlotSize.X * 0.5f,
			ScreenPosition.Y - SlotSize.Y
		);

		// Step 6: Set Position
		Slot->SetPosition(NewPosition);
	}
}

// ============================================================================
// ProjectWorldToScreenExtended — manual projection for off-screen actors
//
// UE's ProjectWorldLocationToWidgetPosition internally calls
// FSceneView::ProjectWorldToScreen, which returns false when the point is
// behind the camera plane (clip-space W <= 0). When that happens, the calling
// code used to `continue` and skip the position update entirely — leaving the
// label stuck at its last on-screen position.
//
// This function replicates the exact same projection math but does NOT bail
// out for W < 0. Instead it performs the perspective divide regardless:
//
//   - W > 0 (in front): identical result to UE's function — on-screen position.
//   - W < 0 (behind):   the NDC coordinates are mirrored around screen center,
//     yielding a valid "extended" position that is off-screen but in the
//     correct direction. When the camera rotates and the actor comes into
//     view, the label transitions smoothly to its correct on-screen position
//     — no pop, no freeze.
//   - W ≈ 0 (degenerate): clamped to a tiny epsilon to avoid division by zero.
//
// Performance: one ViewFamily construction per failed label per frame.
// In practice this only triggers for behind-camera actors, and the
// construction is the same cost UE pays internally for all labels.
// ============================================================================
FVector2D ULabelManagerComponent::ProjectWorldToScreenExtended(
	const APlayerController* PC, const FVector& WorldLoc) const
{
	if (!PC) return FVector2D::ZeroVector;

	ULocalPlayer* const LP = PC->GetLocalPlayer();
	if (!LP || !LP->ViewportClient) return FVector2D::ZeroVector;

	FViewport* Viewport = LP->ViewportClient->Viewport;
	if (!Viewport) return FVector2D::ZeroVector;

	// Build view family — same approach as UE's ProjectWorldLocationToWidgetPosition
	FSceneViewFamilyContext ViewFamily(
		FSceneViewFamily::ConstructionValues(
			Viewport,
			GetWorld()->Scene,
			LP->ViewportClient->EngineShowFlags)
		.SetRealtimeUpdate(true));

	FVector ViewLocation;
	FRotator ViewRotation;
	FSceneView* View = LP->CalcSceneView(&ViewFamily, ViewLocation, ViewRotation, Viewport);
	if (!View) return FVector2D::ZeroVector;

	const FMatrix& ViewProjMatrix = View->ViewMatrices.GetViewProjectionMatrix();
	const FIntRect& ViewRect = View->UnscaledViewRect;

	// Transform world location to clip space
	const FVector4 Clip = ViewProjMatrix.TransformFVector4(FVector4(WorldLoc, 1.f));

	// Guard against division by zero
	float W = Clip.W;
	if (FMath::Abs(W) < KINDA_SMALL_NUMBER)
	{
		W = (W >= 0.f) ? KINDA_SMALL_NUMBER : -KINDA_SMALL_NUMBER;
	}

	// Perspective divide — works for both in-front (W > 0) and behind-camera (W < 0).
	// The formula is identical to FSceneView::ProjectWorldToScreen, but without
	// the `if (W > 0)` gate that causes the original function to return false.
	const float InvW = 1.0f / W;
	const float X = (Clip.X * InvW + 1.0f) * 0.5f * ViewRect.Width() + ViewRect.Min.X;
	const float Y = (1.0f - (Clip.Y * InvW + 1.0f) * 0.5f) * ViewRect.Height() + ViewRect.Min.Y;

	return FVector2D(X, Y);
}

// ============================================================================
// Register / Unregister — dynamic, individually-created labels
// ============================================================================
void ULabelManagerComponent::RegisterLabel(AActor* InActor, UWidget* InLabelWidget)
{
	if (!InActor || !InLabelWidget) return;

	// Check for duplicate registration — update widget if actor already tracked
	for (FLabelEntry& Entry : LabelEntries)
	{
		if (Entry.TargetActor == InActor)
		{
			if (Entry.LabelWidget != InLabelWidget)
			{
				Entry.LabelWidget = InLabelWidget;
				bNeedsFullRebuild = true;
			}
			return;
		}
	}

	FLabelEntry NewEntry;
	NewEntry.TargetActor = InActor;
	NewEntry.LabelWidget = InLabelWidget;
	NewEntry.PreviousZOrder = -1; // Force initial update
	LabelEntries.Add(MoveTemp(NewEntry));
	bNeedsFullRebuild = true;

	// Notify blueprint — add widget to Canvas Panel
	OnLabelRegistered.Broadcast(InActor, InLabelWidget);
}

void ULabelManagerComponent::UnregisterLabel(AActor* InActor)
{
	const int32 Num = LabelEntries.Num();
	for (int32 i = 0; i < Num; ++i)
	{
		if (LabelEntries[i].TargetActor == InActor)
		{
			UWidget* RemovedWidget = LabelEntries[i].LabelWidget;

			// Swap-remove: O(1), avoids large array shift
			LabelEntries.RemoveAtSwap(i, 1, EAllowShrinking::No);
			bNeedsFullRebuild = true;

			// Notify blueprint — remove widget from Canvas Panel
			if (RemovedWidget)
			{
				OnLabelUnregistered.Broadcast(RemovedWidget);
			}
			return;
		}
	}
}

// ============================================================================
// SetManagedLabels — batch mode for fixed Actor ↔ Widget arrays
// ============================================================================
void ULabelManagerComponent::SetManagedLabels(const TArray<AActor*>& InActors, const TArray<UWidget*>& InLabels)
{
	const int32 Count = FMath::Min(InActors.Num(), InLabels.Num());

	// Fast path: if arrays match current entries exactly (same pointers), skip rebuild
	// This makes per-frame Tick calls cheap — only sort overhead (~0.03ms for 200 labels)
	if (Count > 0 && !bNeedsFullRebuild && LabelEntries.Num() == Count)
	{
		bool bAllMatch = true;
		for (int32 i = 0; i < Count; ++i)
		{
			if (LabelEntries[i].TargetActor != InActors[i] ||
				LabelEntries[i].LabelWidget != InLabels[i])
			{
				bAllMatch = false;
				break;
			}
		}
		if (bAllMatch)
		{
			ForceSort();
			return;
		}
	}

	// Arrays changed — rebuild
	LabelEntries.Reset();
	bNeedsFullRebuild = true;

	if (Count == 0)
	{
		return;
	}

	LabelEntries.Reserve(Count);
	for (int32 i = 0; i < Count; ++i)
	{
		AActor* Actor = InActors[i];
		UWidget* Widget = InLabels[i];
		if (!Actor || !Widget)
		{
			continue;
		}

		FLabelEntry NewEntry;
		NewEntry.TargetActor = Actor;
		NewEntry.LabelWidget = Widget;
		NewEntry.PreviousZOrder = -1;
		LabelEntries.Add(MoveTemp(NewEntry));
	}

	ForceSort();
}

void ULabelManagerComponent::ClearManagedLabels()
{
	LabelEntries.Reset();
	SortedIndices.Reset();
	ChangedLabelsBuffer.Reset();
	bNeedsFullRebuild = true;
}

// ============================================================================
// ForceSort — immediate sort, no frame throttle
// ============================================================================
void ULabelManagerComponent::ForceSort()
{
	// Step 0: Update label screen positions (project actor world loc → widget pos)
	if (bAutoUpdatePosition)
	{
		UpdateLabelPositions();
	}

	FVector CameraLoc;
	FRotator CameraRot;
	float FOV;
	if (!GetCameraInfo(CameraLoc, CameraRot, FOV)) return;

	ComputeDistances(CameraLoc);

	if (bEnableFrustumCulling)
	{
		PerformFrustumCulling(CameraLoc, CameraRot, FOV);
	}

	SortAndAssignZOrders();
	EmitIncrementalChanges();
}

// ============================================================================
// GetAllLabels — debug / initial layout
// ============================================================================
void ULabelManagerComponent::GetAllLabels(TArray<FLabelEntry>& OutLabels) const
{
	OutLabels = LabelEntries;
}

// ============================================================================
// Tick — throttled sort
// ============================================================================
void ULabelManagerComponent::TickComponent(
	float DeltaTime, ELevelTick TickType,
	FActorComponentTickFunction* ThisTickFunction)
{
	Super::TickComponent(DeltaTime, TickType, ThisTickFunction);

	// When bAutoTickSort is off, sorting is driven by SetManagedLabels calls from blueprint Tick.
	// Skip internal sorting to avoid double-work.
	if (!bAutoTickSort)
	{
		return;
	}

	// Frame throttle: only sort every N frames
	if (++TickFrameCounter < SortEveryNFrames)
	{
		return;
	}
	TickFrameCounter = 0;

	// Step 1: Update label screen positions
	if (bAutoUpdatePosition)
	{
		UpdateLabelPositions();
	}

	FVector CameraLoc;
	FRotator CameraRot;
	float FOV;
	if (!GetCameraInfo(CameraLoc, CameraRot, FOV)) return;

	// Step 2: Compute distances (squared, no sqrt)
	ComputeDistances(CameraLoc);

	// Step 3: Frustum culling (optional)
	if (bEnableFrustumCulling)
	{
		PerformFrustumCulling(CameraLoc, CameraRot, FOV);
	}

	// Step 4: Sort + assign ZOrders
	SortAndAssignZOrders();

	// Step 5: Incremental broadcast / auto-apply — only changed ZOrders
	EmitIncrementalChanges();
}

// ============================================================================
// ComputeDistances — squared distance, optionally 2D for top-down
// ============================================================================
void ULabelManagerComponent::ComputeDistances(const FVector& CameraLoc)
{
	const int32 N = LabelEntries.Num();
	for (int32 i = 0; i < N; ++i)
	{
		if (!LabelEntries[i].TargetActor) continue;

		const FVector ActorLoc = LabelEntries[i].TargetActor->GetActorLocation();

		// 2D distance (XY only) — ideal for top-down sandbox views
		// Z axis doesn't affect foreground/background perception in a flat map
		LabelEntries[i].CachedDistSquared = bUse2DDistance
			? FVector::DistSquared2D(CameraLoc, ActorLoc)
			: FVector::DistSquared(CameraLoc, ActorLoc);
	}
}

// ============================================================================
// PerformFrustumCulling — hide off-screen labels using camera FOV cone check
// UE 5.6 safe: uses PlayerCameraManager only, no deprecated LocalPlayer/FViewport APIs
// ============================================================================
void ULabelManagerComponent::PerformFrustumCulling(const FVector& CameraLoc, const FRotator& CameraRot, float FOV)
{
	const FVector CameraForward = CameraRot.Vector();

	// Convert FOV to half-angle cosine threshold
	// Use a slightly wider angle (1.3x) to account for aspect ratio and margin
	const float HalfFOVRadians = FMath::DegreesToRadians(FOV * 0.5f * 1.3f);
	const float CosThreshold = FMath::Cos(HalfFOVRadians);

	const int32 N = LabelEntries.Num();
	for (int32 i = 0; i < N; ++i)
	{
		if (!LabelEntries[i].TargetActor) continue;

		const FVector ActorLoc = LabelEntries[i].TargetActor->GetActorLocation();
		const FVector DirToActor = (ActorLoc - CameraLoc);

		// Check if actor is in front of camera (dot product > 0)
		// and within the FOV cone (dot product > cos(half-FOV))
		const float Dot = FVector::DotProduct(CameraForward, DirToActor.GetSafeNormal());
		const bool bOnScreen = (Dot > CosThreshold && DirToActor.SquaredLength() > 0.f);

		LabelEntries[i].bIsOnScreen = bOnScreen;
		// NOTE: Do NOT touch widget Visibility here.
		// User manages show/hide via their own blueprint events.
		// We only set bIsOnScreen for sort ordering (off-screen sorts to back).
	}
}

// ============================================================================
// SortAndAssignZOrders — near = high ZOrder (foreground), far = low
// ============================================================================
void ULabelManagerComponent::SortAndAssignZOrders()
{
	const int32 N = LabelEntries.Num();
	if (N == 0) return;

	// Rebuild sorted indices if structural changes occurred
	if (bNeedsFullRebuild || SortedIndices.Num() != N)
	{
		SortedIndices.Reset(N);
		for (int32 i = 0; i < N; ++i)
		{
			SortedIndices.Add(i);
		}
		bNeedsFullRebuild = false;
	}

	// Sort indices by cached distance (ascending = near first)
	// For 200 labels, TArray::Sort uses introsort which is efficient enough
	// Radix Sort would only be worth it at 500+ labels
	SortedIndices.Sort([this](int32 A, int32 B)
	{
		// Off-screen labels sort to the end (lowest priority)
		if (!LabelEntries[A].bIsOnScreen && LabelEntries[B].bIsOnScreen) return false;
		if (LabelEntries[A].bIsOnScreen && !LabelEntries[B].bIsOnScreen) return true;

		return LabelEntries[A].CachedDistSquared < LabelEntries[B].CachedDistSquared;
	});

	// Assign ZOrders: nearest gets highest ZOrder (closest to 0 = foreground among labels)
	// All ZOrders are NEGATIVE so they never block navbar/UI elements at ZOrder >= 0.
	// nearest → -1, farthest → -N
	for (int32 Rank = 0; Rank < N; ++Rank)
	{
		const int32 EntryIdx = SortedIndices[Rank];
		FLabelEntry& Entry = LabelEntries[EntryIdx];

		Entry.PreviousZOrder = Entry.CurrentZOrder;

		if (Entry.bIsOnScreen)
		{
			if (DepthMergeThreshold > 0.f)
			{
				// Quantize by distance buckets to reduce jitter
				// nearer bucket → smaller bucket index → ZOrder closer to 0 (higher)
				const float BucketSize = DepthMergeThreshold * DepthMergeThreshold;
				const int32 Bucket = static_cast<int32>(Entry.CachedDistSquared / BucketSize);
				Entry.CurrentZOrder = -(Bucket + 1);
			}
			else
			{
				Entry.CurrentZOrder = -(Rank + 1);
			}
		}
		else
		{
			// Off-screen labels get lowest ZOrder (most negative)
			Entry.CurrentZOrder = -(N + 1);
		}
	}
}

// ============================================================================
// EmitIncrementalChanges — only broadcast / apply labels whose ZOrder changed
// ============================================================================
void ULabelManagerComponent::EmitIncrementalChanges()
{
	ChangedLabelsBuffer.Reset(LabelEntries.Num());

	const int32 N = LabelEntries.Num();
	for (int32 i = 0; i < N; ++i)
	{
		const FLabelEntry& Entry = LabelEntries[i];

		// Skip labels that haven't changed ZOrder
		if (Entry.CurrentZOrder == Entry.PreviousZOrder) continue;

		// Also skip labels without a valid widget
		if (!Entry.LabelWidget) continue;

		// Optional: directly write ZOrder to the widget's Canvas slot
		// so blueprint doesn't need to bind OnLabelOrderChanged
		if (bAutoApplyZOrder)
		{
			if (UCanvasPanelSlot* Slot = Cast<UCanvasPanelSlot>(Entry.LabelWidget->Slot))
			{
				Slot->SetZOrder(Entry.CurrentZOrder);
			}
		}

		FLabelOrderChange Change;
		Change.LabelWidget = Entry.LabelWidget;
		Change.NewZOrder = Entry.CurrentZOrder;
		ChangedLabelsBuffer.Add(MoveTemp(Change));
	}

	// Only broadcast if there are actual changes — avoids unnecessary blueprint execution
	if (ChangedLabelsBuffer.Num() > 0)
	{
		OnLabelOrderChanged.Broadcast(ChangedLabelsBuffer);
	}
}
