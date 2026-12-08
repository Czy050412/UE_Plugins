// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
//
// EngineScanner — discovers Unreal Engine installations on the local machine.
//
// Three sources, merged and de-duplicated:
//   1. Epic Games Launcher manifest  (C:\ProgramData\Epic\UnrealEngineLauncher\LauncherInstalled.dat)
//   2. Common install roots          (<drive>:\Program Files\Epic Games, <drive>:\Epic Games, ...)
//   3. User-supplied custom path      (validated the same way as discovered ones)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PluginRebuilder
{
    /// <summary>One usable engine installation.</summary>
    public class EngineInfo
    {
        public string RootPath = "";
        public int Major;
        public int Minor;
        public int Patch;
        public string BuildId = "";
        public bool IsCustom;

        public string RunUatPath
        {
            get { return Path.Combine(RootPath, "Engine", "Build", "BatchFiles", "RunUAT.bat"); }
        }

        public string EditorModulesPath
        {
            get { return Path.Combine(RootPath, "Engine", "Binaries", "Win64", "UnrealEditor.modules"); }
        }

        /// <summary>Numeric sort key — higher means newer engine.</summary>
        public int SortKey
        {
            get { return Major * 10000 + Minor * 100 + Patch; }
        }

        public string ShortVersion
        {
            get { return Major + "." + Minor + "." + Patch; }
        }

        public string DisplayName
        {
            get
            {
                string engineId = Major >= 5
                    ? "UE " + Major + "." + Minor
                    : "UE " + Major + "." + Minor;
                return engineId + "  (" + Patch + ")" + (IsCustom ? "  [自定义]" : "") + "   —   " + RootPath;
            }
        }

        /// <summary>An installation counts as valid only if RunUAT.bat and Build.version both exist.</summary>
        public bool IsValid
        {
            get
            {
                return Major > 0
                    && Directory.Exists(RootPath)
                    && File.Exists(RunUatPath)
                    && File.Exists(Path.Combine(RootPath, "Engine", "Build", "Build.version"));
            }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }

    public static class EngineScanner
    {
        // Supported window. UE 4.20 is the floor, 5.9 the ceiling.
        public const int MinMajor = 4;
        public const int MinMinor = 20;
        public const int MaxMajor = 5;
        public const int MaxMinor = 9;

        private static readonly string LauncherManifestPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat");

        /// <summary>Scan every known source and return valid engines, newest first.</summary>
        public static List<EngineInfo> Scan()
        {
            Dictionary<string, EngineInfo> found =
                new Dictionary<string, EngineInfo>(StringComparer.OrdinalIgnoreCase);

            foreach (string path in ReadLauncherManifest())
                TryAdd(path, found, false);

            foreach (string path in EnumerateInstallRoots())
                TryAdd(path, found, false);

            return found.Values
                .Where(e => e.IsValid)
                .OrderByDescending(e => e.SortKey)
                .ToList();
        }

        /// <summary>Validate a user-picked directory and turn it into an EngineInfo.</summary>
        public static EngineInfo FromCustomPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            path = path.Trim().TrimEnd('\\', '/');
            EngineInfo info = ParseEngine(path, true);
            return info != null && info.IsValid ? info : null;
        }

        /// <summary>True when the version sits inside the supported 4.20 – 5.9 window.</summary>
        public static bool InSupportedRange(int major, int minor)
        {
            if (major < MinMajor || major > MaxMajor)
                return false;
            if (major == MinMajor && minor < MinMinor)
                return false;
            if (major == MaxMajor && minor > MaxMinor)
                return false;
            return true;
        }

        // ------------------------------------------------------------------
        // Sources
        // ------------------------------------------------------------------

        private static IEnumerable<string> ReadLauncherManifest()
        {
            if (!File.Exists(LauncherManifestPath))
                yield break;

            string text = null;
            try { text = File.ReadAllText(LauncherManifestPath, Encoding.UTF8); }
            catch { yield break; }

            // {"InstallationList":[{"InstallLocation":"C:\\...\\UE_5.6", ... "AppName":"UE_5.6"}]}
            // Field order is NOT stable — InstallLocation comes before AppName in practice, so match
            // whole objects first and then read both fields inside each one.
            MatchCollection objects = Regex.Matches(text, "\\{[^{}]+\\}");

            foreach (Match obj in objects)
            {
                Match app = Regex.Match(obj.Value, "\"AppName\"\\s*:\\s*\"(UE_\\d+\\.\\d+)\"",
                    RegexOptions.IgnoreCase);
                if (!app.Success)
                    continue;   // Marketplace artifact entry (AppName is an artifact id, not an engine)

                Match loc = Regex.Match(obj.Value, "\"InstallLocation\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"",
                    RegexOptions.IgnoreCase);
                if (!loc.Success)
                    continue;

                string path = UnescapeJsonString(loc.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(path))
                    yield return path;
            }
        }

        private static IEnumerable<string> EnumerateInstallRoots()
        {
            List<string> candidates = new List<string>();

            foreach (DriveInfo drive in SafeGetDrives())
            {
                if (!drive.IsReady)
                    continue;

                string root = drive.RootDirectory.FullName;
                candidates.Add(Path.Combine(root, "Program Files", "Epic Games"));
                candidates.Add(Path.Combine(root, "Program Files (x86)", "Epic Games"));
                candidates.Add(Path.Combine(root, "Epic Games"));
                candidates.Add(Path.Combine(root, "EpicGames"));
                candidates.Add(Path.Combine(root, "UE"));
            }

            // Also look one level deep in the standard roots for "UE_5.x"-style folders.
            foreach (string root in candidates)
            {
                if (!Directory.Exists(root))
                    continue;

                string[] children;
                try { children = Directory.GetDirectories(root); }
                catch { continue; }

                foreach (string child in children)
                {
                    string name = Path.GetFileName(child);
                    if (name.StartsWith("UE_", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("UE4", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("UnrealEngine", StringComparison.OrdinalIgnoreCase))
                    {
                        yield return child;
                    }
                }
            }
        }

        private static DriveInfo[] SafeGetDrives()
        {
            try { return DriveInfo.GetDrives(); }
            catch { return new DriveInfo[0]; }
        }

        private static void TryAdd(string path, Dictionary<string, EngineInfo> found, bool isCustom)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return;

            string key = path.TrimEnd('\\', '/');
            if (found.ContainsKey(key))
                return;

            EngineInfo info = ParseEngine(key, isCustom);
            if (info != null && info.IsValid)
                found[key] = info;
        }

        // ------------------------------------------------------------------
        // Parsing
        // ------------------------------------------------------------------

        private static EngineInfo ParseEngine(string root, bool isCustom)
        {
            string versionFile = Path.Combine(root, "Engine", "Build", "Build.version");
            if (!File.Exists(versionFile) || !File.Exists(Path.Combine(root, "Engine", "Build", "BatchFiles", "RunUAT.bat")))
                return null;

            string text;
            try { text = File.ReadAllText(versionFile, Encoding.UTF8); }
            catch { return null; }

            EngineInfo info = new EngineInfo
            {
                RootPath = root,
                IsCustom = isCustom,
                Major = ReadInt(text, "MajorVersion"),
                Minor = ReadInt(text, "MinorVersion"),
                Patch = ReadInt(text, "PatchVersion"),
                BuildId = ReadString(text, "BuildId")
            };

            // Build.version does not carry a BuildId on every release (5.6 has only Changelist),
            // so fall back to Changelist for display purposes. The authoritative value used for
            // the post-build comparison comes from UnrealEditor.modules via ReadEngineBuildId().
            if (string.IsNullOrEmpty(info.BuildId))
            {
                int changelist = ReadInt(text, "Changelist");
                if (changelist > 0)
                    info.BuildId = changelist.ToString();
            }

            return info.Major > 0 ? info : null;
        }

        private static int ReadInt(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?\\d+)");
            int value;
            return m.Success && int.TryParse(m.Groups[1].Value, out value) ? value : 0;
        }

        private static string ReadString(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? UnescapeJsonString(m.Groups[1].Value) : "";
        }

        private static string UnescapeJsonString(string raw)
        {
            return raw.Replace("\\\\", "\\")
                      .Replace("\\\"", "\"")
                      .Replace("\\/", "/")
                      .Replace("\\r", "\r")
                      .Replace("\\n", "\n")
                      .Replace("\\t", "\t");
        }

        /// <summary>Read the engine's own BuildId from Engine/Binaries/Win64/UnrealEditor.modules.</summary>
        public static string ReadEngineBuildId(string engineRoot)
        {
            string file = Path.Combine(engineRoot, "Engine", "Binaries", "Win64", "UnrealEditor.modules");
            if (!File.Exists(file))
                return "";

            try
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                return ReadString(text, "BuildId");
            }
            catch { return ""; }
        }
    }
}
