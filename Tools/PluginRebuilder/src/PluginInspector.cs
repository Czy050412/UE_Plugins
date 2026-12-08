// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
//
// PluginInspector — reads the .uplugin descriptor and does a heuristic compatibility
// pre-check against the target engine version.
//
// The honest part: this tool cannot turn UE 5.6 API calls back into UE 4.20 API calls.
// What it CAN do is look at the declared EngineVersion, the CppStandard, and a handful of
// version-fingerprint patterns in the source, then tell the user up front that a downward
// build is very likely to fail instead of letting them wait 4 minutes for a wall of C2065.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PluginRebuilder
{
    public class PluginMeta
    {
        public string FilePath = "";
        public string DirPath = "";
        public string FriendlyName = "";
        public string EngineVersion = "";
        public string VersionName = "";
        public string Description = "";
        public List<string> ModuleNames = new List<string>();

        public string Name
        {
            get
            {
                if (!string.IsNullOrEmpty(FriendlyName))
                    return FriendlyName;
                return Path.GetFileNameWithoutExtension(FilePath);
            }
        }
    }

    public enum RiskLevel { Info, Warning, Danger }

    public class CompatibilityRisk
    {
        public RiskLevel Level;
        public string Text;

        public CompatibilityRisk(RiskLevel level, string text)
        {
            Level = level;
            Text = text;
        }
    }

    public static class PluginInspector
    {
        // Source fingerprints that only exist in newer engines. A downward build against an
        // older target will almost certainly fail on these.
        private static readonly Tuple<string, int, string>[] Fingerprints =
        {
            Tuple.Create("TObjectPtr<",                       5,  "TObjectPtr 是 UE5 引入的（4.x 不存在）"),
            Tuple.Create("CppStandard",                       5,  "CppStandard = Cpp20 只有 UE5 支持，4.x 的 Build.cs 无此属性"),
            Tuple.Create("IncludeOrderVersion",               5,  "IncludeOrderVersion 是 UE5 的 TargetRules 属性"),
            Tuple.Create("UE::",                              5,  "UE:: 命名空间风格主要出现在 UE5 代码里"),
            Tuple.Create("FVector3f",                         5,  "FVector3f/FVector3d 是 UE5 的双精度大重构产物"),
            Tuple.Create("CalcSceneView",                     5,  "CalcSceneView 在 UE5.6 改了签名"),
            Tuple.Create("ISocketSubsystem::Get",             5,  "Sockets API 在 UE5 有变动"),
            Tuple.Create("Networking/Public",                 5,  "模块 include 路径风格属于 UE5"),
            Tuple.Create("TNotNull",                          5,  "TNotNull 是 UE5.2+ 类型"),
            Tuple.Create("OverrideMaterials",                 4,  "OverrideMaterials 在 UE4/UE5 差异较大，注意逐项核对")
        };

        public static PluginMeta Parse(string upluginPath)
        {
            if (string.IsNullOrWhiteSpace(upluginPath) || !File.Exists(upluginPath))
                return null;

            string text;
            try { text = File.ReadAllText(upluginPath, Encoding.UTF8); }
            catch { return null; }

            PluginMeta meta = new PluginMeta
            {
                FilePath = upluginPath,
                DirPath = Path.GetDirectoryName(upluginPath) ?? "",
                FriendlyName = ReadString(text, "FriendlyName"),
                EngineVersion = ReadString(text, "EngineVersion"),
                VersionName = ReadString(text, "VersionName"),
                Description = ReadString(text, "Description")
            };

            MatchCollection modules = Regex.Matches(text, "\"Name\"\\s*:\\s*\"([^\"]+)\"");
            foreach (Match m in modules)
            {
                string name = m.Groups[1].Value;
                if (!meta.ModuleNames.Contains(name))
                    meta.ModuleNames.Add(name);
            }

            return meta;
        }

        /// <summary>Parse "5.6.0" into (5,6,0). Returns false for empty/unknown.</summary>
        public static bool TryParseVersion(string text, out int major, out int minor, out int patch)
        {
            major = minor = patch = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            Match m = Regex.Match(text, "(\\d+)\\.(\\d+)(?:\\.(\\d+))?");
            if (!m.Success)
                return false;

            major = int.Parse(m.Groups[1].Value);
            minor = int.Parse(m.Groups[2].Value);
            patch = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            return true;
        }

        /// <summary>
        /// Compare the plugin's declared engine version against the build target and report
        /// every risk that is worth the user's attention before they hit the button.
        /// </summary>
        public static List<CompatibilityRisk> Check(PluginMeta meta, EngineInfo target)
        {
            List<CompatibilityRisk> risks = new List<CompatibilityRisk>();
            if (meta == null || target == null)
                return risks;

            int pMaj, pMin, pPat;
            if (!TryParseVersion(meta.EngineVersion, out pMaj, out pMin, out pPat))
            {
                risks.Add(new CompatibilityRisk(RiskLevel.Info,
                    "uplugin 未声明 EngineVersion，按目标引擎的默认行为处理。"));
            }
            else
            {
                int pluginKey = pMaj * 100 + pMin;
                int targetKey = target.Major * 100 + target.Minor;

                if (targetKey < pluginKey)
                {
                    risks.Add(new CompatibilityRisk(RiskLevel.Danger,
                        string.Format("降级编译：插件声明 UE {0}，目标是 UE {1}。源码里几乎肯定用到了高版本才有的 API，"
                            + "UBT 会直接报一堆未定义符号 —— 这不是工具能修的，得改源码。",
                            meta.EngineVersion, target.ShortVersion)));
                }
                else if (targetKey > pluginKey)
                {
                    risks.Add(new CompatibilityRisk(RiskLevel.Warning,
                        string.Format("升级编译：插件声明 UE {0}，目标是 UE {1}。多数情况下能直接过，"
                            + "少数 API 变更（模块依赖、include 路径）可能需要小改。",
                            meta.EngineVersion, target.ShortVersion)));
                }
                else
                {
                    risks.Add(new CompatibilityRisk(RiskLevel.Info,
                        string.Format("版本一致（插件 {0} / 目标 {1}），兼容性风险最低。",
                            meta.EngineVersion, target.ShortVersion)));
                }
            }

            // Source scan — only look at .h/.cpp/.cs, skip generated and intermediate folders.
            foreach (string file in EnumerateSources(meta.DirPath))
            {
                string content;
                try { content = File.ReadAllText(file, Encoding.UTF8); }
                catch { continue; }

                string rel = file.Substring(meta.DirPath.Length).TrimStart('\\', '/');

                foreach (Tuple<string, int, string> fp in Fingerprints)
                {
                    if (content.IndexOf(fp.Item1, StringComparison.Ordinal) < 0)
                        continue;

                    if (target.Major >= fp.Item2)
                        continue;   // fingerprint is fine for this target

                    string text = string.Format("{0} → {1}（{2}）", rel, fp.Item3, fp.Item1);
                    if (!risks.Any(r => r.Text == text))
                        risks.Add(new CompatibilityRisk(RiskLevel.Danger, text));
                }

                // UE 5.6-style C++20 requirement hurts anything older than 5.3.
                if (content.Contains("CppStandard = CppStandardVersion.Cpp20") &&
                    (target.Major < 5 || (target.Major == 5 && target.Minor < 3)))
                {
                    risks.Add(new CompatibilityRisk(RiskLevel.Danger,
                        rel + " 把 CppStandard 设成了 Cpp20，UE " + target.ShortVersion
                        + " 的 UBT 不认这个值，Build.cs 会编译失败。"));
                }
            }

            if (risks.Count == 0)
                risks.Add(new CompatibilityRisk(RiskLevel.Info, "源码扫描未发现明显的版本敏感特征。"));

            return risks;
        }

        private static IEnumerable<string> EnumerateSources(string pluginDir)
        {
            List<string> files = new List<string>();
            string[] roots =
            {
                Path.Combine(pluginDir, "Source"),
                Path.Combine(pluginDir, "Config")
            };

            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                    continue;

                try
                {
                    foreach (string f in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".h" || ext == ".hpp" || ext == ".cpp" || ext == ".cs" || ext == ".ini")
                            files.Add(f);
                    }
                }
                catch { }
            }

            return files;
        }

        private static string ReadString(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success)
                return "";
            return m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\\"", "\"");
        }
    }
}
