// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.

#include "SandboxLabelSortModule.h"

#define LOCTEXT_NAMESPACE "FSandboxLabelSortModule"

void FSandboxLabelSortModule::StartupModule()
{
	// Module loaded — no special init needed for a runtime-only component module
}

void FSandboxLabelSortModule::ShutdownModule()
{
	// Module unloaded — nothing to clean up
}

#undef LOCTEXT_NAMESPACE

IMPLEMENT_MODULE(FSandboxLabelSortModule, SandboxLabelSort)
