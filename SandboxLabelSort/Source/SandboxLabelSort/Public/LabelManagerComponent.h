// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
// SandboxLabelSort — Label Manager Component
// Sorts Screen Space labels by camera distance with incremental ZOrder updates.
// FIX: Added ProjectWorldToScreenExtended for off-screen label position updates.

#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "LabelManagerComponent.generated.h"

class UWidget;
class UCanvasPanel;

// ============================================================================
// FLabelEntry — Single label runtime data (POD-like, cache-friendly layout)
// ============================================================================
USTRUCT(BlueprintType)
struct FLabelEntry
{
	GENERATED_BODY()

	/** Target actor whose position drives the sort distance. */
	UPROPERTY(BlueprintReadOnly, Category = "Label")
	AActor* TargetActor = nullptr;

	/** The UMG widget that visually represents this label. */
	UPROPERTY(BlueprintReadOnly, Category = "Label")
	UWidget* LabelWidget = nullptr;

	/** Cached squared distance to camera — avoids per-frame sqrt. */
	float CachedDistSquared = 0.f;

	/** Current Canvas Slot ZOrder (near → high = foreground). */
	int32 CurrentZOrder = 0;

	/** Previous frame ZOrder — used for incremental diff updates. */
	int32 PreviousZOrder = -1;

	/** Whether this label is within the view frustum. */
	bool bIsOnScreen = true;
};

// ============================================================================
// FLabelOrderChange — Lightweight struct for per-label order updates.
// Only entries whose ZOrder actually changed are broadcast.
// ============================================================================
USTRUCT(BlueprintType)
struct FLabelOrderChange
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Label")
	UWidget* LabelWidget = nullptr;

	UPROPERTY(BlueprintReadOnly, Category = "Label")
	int32 NewZOrder = 0;
};

// ============================================================================
// Events
// ============================================================================

/** Broadcast after a sort pass — contains only labels whose ZOrder changed. */
DECLARE_DYNAMIC_MULTICAST_DELEGATE_OneParam(
	FOnLabelOrderChanged,
	const TArray<FLabelOrderChange>&, ChangedLabels);

/** Broadcast when a label is registered (for blueprint to add it to Canvas). */
DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(
	FOnLabelRegistered,
	AActor*, TargetActor,
	UWidget*, LabelWidget);

/** Broadcast when a label is unregistered (for blueprint to remove it from Canvas). */
DECLARE_DYNAMIC_MULTICAST_DELEGATE_OneParam(
	FOnLabelUnregistered,
	UWidget*, LabelWidget);

// ============================================================================
// ULabelManagerComponent
// ============================================================================
UCLASS(ClassGroup = "Sandbox", meta = (BlueprintSpawnableComponent))
class SANDBOXLABELSORT_API ULabelManagerComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	ULabelManagerComponent();

	// ------------------------------------------------------------------
	// Public API — Blueprint callable
	// ------------------------------------------------------------------

	/**
	 * Register a label linked to an actor. Blueprint should call this on label widget Construct.
	 * For dynamic, individually-created labels.
	 */
	UFUNCTION(BlueprintCallable, Category = "LabelSystem")
	void RegisterLabel(AActor* InActor, UWidget* InLabelWidget);

	/** Unregister a label. Blueprint should call this on label widget Destruct or when actor dies. */
	UFUNCTION(BlueprintCallable, Category = "LabelSystem")
	void UnregisterLabel(AActor* InActor);

	/**
	 * Batch mode: supply a fixed array of Actors and a matching array of Label Widgets.
	 * The plugin will take over distance sorting and ZOrder assignment for this set.
	 * Actors are assumed to always exist — no per-label registration/unregistration events fire.
	 * If bAutoApplyZOrder is true, ZOrder is written directly to each widget's CanvasPanelSlot.
	 */
	UFUNCTION(BlueprintCallable, Category = "LabelSystem")
	void SetManagedLabels(const TArray<AActor*>& InActors, const TArray<UWidget*>& InLabels);

	/** Clear all managed labels (works for both RegisterLabel and SetManagedLabels modes). */
	UFUNCTION(BlueprintCallable, Category = "LabelSystem")
	void ClearManagedLabels();

	/** Force an immediate sort pass (e.g. after camera teleport). */
	UFUNCTION(BlueprintCallable, Category = "LabelSystem")
	void ForceSort();

	/** Get total registered label count. */
	UFUNCTION(BlueprintCallable, BlueprintPure, Category = "LabelSystem")
	int32 GetLabelCount() const { return LabelEntries.Num(); }

	/** Get all registered labels (for debug/initial layout). */
	UFUNCTION(BlueprintCallable, BlueprintPure, Category = "LabelSystem")
	void GetAllLabels(TArray<FLabelEntry>& OutLabels) const;

	// ------------------------------------------------------------------
	// Events — Blueprint subscribable
	// ------------------------------------------------------------------

	/** Fires after a sort pass with only ZOrder-changed labels. Blueprint sets ZOrder here. */
	UPROPERTY(BlueprintAssignable, Category = "LabelSystem")
	FOnLabelOrderChanged OnLabelOrderChanged;

	/** Fires when a label is registered. Blueprint adds widget to Canvas Panel here. */
	UPROPERTY(BlueprintAssignable, Category = "LabelSystem")
	FOnLabelRegistered OnLabelRegistered;

	/** Fires when a label is unregistered. Blueprint removes widget from Canvas Panel here. */
	UPROPERTY(BlueprintAssignable, Category = "LabelSystem")
	FOnLabelUnregistered OnLabelUnregistered;

	// ------------------------------------------------------------------
	// Performance tuning — editable defaults
	// ------------------------------------------------------------------

	/**
	 * When enabled, the plugin automatically sorts labels every N frames via its own TickComponent.
	 * Turn this OFF if you call SetManagedLabels in your blueprint Tick (to avoid double sorting).
	 * Default: false — sorting is driven by your SetManagedLabels calls.
	 */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem")
	bool bAutoTickSort = false;

	/** Sort every N frames (only used when bAutoTickSort is true). */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem|Perf",
		meta = (EditCondition = "bAutoTickSort", ClampMin = "1", ClampMax = "10"))
	int32 SortEveryNFrames = 2;

	/** Enable frustum culling — off-screen labels sort to back (lowest ZOrder). Does NOT touch visibility. */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem|Perf")
	bool bEnableFrustumCulling = true;

	/** Use 2D (XY) distance instead of 3D — recommended for top-down sandbox views. */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem|Perf")
	bool bUse2DDistance = true;

	/** Labels closer than this threshold are treated as same depth to reduce ZOrder churn. */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem|Perf",
		meta = (ClampMin = "0.0"))
	float DepthMergeThreshold = 50.f;

	/**
	 * When enabled, the plugin directly writes ZOrder to each widget's CanvasPanelSlot.
	 * Default: true — no need to bind any event, ZOrder is applied automatically.
	 */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem")
	bool bAutoApplyZOrder = true;

	/**
	 * When enabled, the plugin automatically projects each Actor's world location to screen
	 * and sets the label widget's CanvasPanelSlot position every frame.
	 * Position = (ScreenX - Width/2, ScreenY - Height) — same as your original "Set UIPos Auto" blueprint.
	 * Default: true — labels follow their actors automatically.
	 */
	UPROPERTY(EditDefaultsOnly, BlueprintReadOnly, Category = "LabelSystem")
	bool bAutoUpdatePosition = true;

protected:
	virtual void TickComponent(float DeltaTime, ELevelTick TickType,
		FActorComponentTickFunction* ThisTickFunction) override;

private:
	// ------------------------------------------------------------------
	// Internal data
	// ------------------------------------------------------------------

	UPROPERTY(Transient)
	TArray<FLabelEntry> LabelEntries;

	/** Sort indices — avoids moving UWidget* pointers which triggers Slate re-layout. */
	TArray<int32> SortedIndices;

	/** Reusable buffer for incremental diff — zero per-frame alloc. */
	TArray<FLabelOrderChange> ChangedLabelsBuffer;

	int32 TickFrameCounter = 0;
	bool bNeedsFullRebuild = true;

	// ------------------------------------------------------------------
	// Internal methods
	// ------------------------------------------------------------------

	/** Internal: get camera location, rotation and FOV from any viable source.
	 *  Tries: Owner(PC) → Pawn's Controller → World's FirstPlayerController.
	 *  Works with direct Pawn control, custom PC, or any Actor. */
	bool GetCameraInfo(FVector& OutLoc, FRotator& OutRot, float& OutFOV) const;

	/** Internal: get PlayerController for screen projection — same fallback chain as GetCameraInfo. */
	APlayerController* GetPlayerController() const;

	/** Internal: project each actor's world location to screen and set widget position.
	 *  Mirrors the blueprint "Set UIPos Auto" logic: ScreenPos - (Width/2, Height). */
	void UpdateLabelPositions();

	/** FIX: Manual world-to-screen projection that works even when the actor is
	 *  behind the camera (clip-space W < 0). UE's ProjectWorldLocationToWidgetPosition
	 *  returns false for behind-camera points; this method performs the same
	 *  projection math but does NOT bail out on W < 0, yielding a correct
	 *  "extended" screen position for off-screen label placement. */
	FVector2D ProjectWorldToScreenExtended(const APlayerController* PC, const FVector& WorldLoc) const;

	void ComputeDistances(const FVector& CameraLoc);
	void PerformFrustumCulling(const FVector& CameraLoc, const FRotator& CameraRot, float FOV);
	void SortAndAssignZOrders();
	void EmitIncrementalChanges();
};
