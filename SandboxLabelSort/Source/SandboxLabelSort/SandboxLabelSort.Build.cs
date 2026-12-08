using UnrealBuildTool;

public class SandboxLabelSort : ModuleRules
{
	public SandboxLabelSort(ReadOnlyTargetRules Target) : base(Target)
	{
		PCHUsage = ModuleRules.PCHUsageMode.UseExplicitOrSharedPCHs;

		PublicDependencyModuleNames.AddRange(new string[]
		{
			"Core",
			"CoreUObject",
			"Engine",
			"UMG",
			"Slate",
			"SlateCore",
		});

		PrivateDependencyModuleNames.AddRange(new string[]
		{
			"InputCore",
			"GameplayTags",
		});

		// UE 5.6 requires C++20 (engine uses auto... parameter packs)
		CppStandard = CppStandardVersion.Cpp20;
	}
}
