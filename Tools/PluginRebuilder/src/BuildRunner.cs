// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
//
// BuildRunner — drives RunUAT.bat BuildPlugin for a chosen engine version and streams
// its output back to the UI. Also handles pre-build cleanup and post-build copy-back.
//
// Design notes learned the hard way (see Tools/PluginRebuilder/README.md):
//   * RunUAT is a .bat, so it must be launched through cmd.exe with the doubled-quote form.
//   * UBT writes timestamp files inside the engine tree — the process needs elevation.
//   * Exit code 0 does NOT prove success. The real check is "is there a DLL in the package
//     directory". We verify that, then compare BuildIds.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PluginRebuilder
{
    public class BuildRequest
    {
        public string EngineRoot = "";
        public string RunUatPath = "";
        public string PluginFile = "";     // absolute path to the .uplugin
        public string PluginDir = "";      // directory holding the .uplugin
        public string PackageDir = "";     // BuildPlugin -Package target
        public string TargetPlatforms = "Win64";
        public bool CleanBefore;
        public bool CleanBinariesToo;
        public bool CopyBack;
        public int MaxParallelActions;     // 0 = let UBT decide
    }

    public class BuildResult
    {
        public bool Success;
        public int ExitCode;
        public string ErrorSummary = "";
        public string ProducedDll = "";
        public string PluginBuildId = "";
        public string EngineBuildId = "";
    }

    public class BuildRunner
    {
        private Process _process;
        private int _processId;
        private volatile bool _cancelled;
        private readonly object _logLock = new object();

        /// <summary>(message, isError)</summary>
        public event Action<string, bool> Log;

        /// <summary>Raised on a worker thread when the build finishes.</summary>
        public event Action<BuildResult> Finished;

        public bool IsRunning { get; private set; }

        private void Emit(string message, bool isError)
        {
            Action<string, bool> handler = Log;
            if (handler != null)
                handler(message, isError);
        }

        // ------------------------------------------------------------------
        // Pre-flight
        // ------------------------------------------------------------------

        /// <summary>
        /// Returns the number of running UnrealEditor processes. A live editor holds the
        /// AutomationTool mutex and triggers the Live Coding lock, so builds fail with
        /// "A conflicting instance of AutomationTool is already running".
        /// </summary>
        public static List<string> GetRunningEditorProcesses()
        {
            List<string> list = new List<string>();
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    string name = null;
                    try { name = p.ProcessName; } catch { continue; }
                    if (string.IsNullOrEmpty(name))
                        continue;
                    if (name.IndexOf("UnrealEditor", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try { list.Add(name + " (PID " + p.Id + ")"); }
                        catch { list.Add(name); }
                    }
                }
            }
            catch { /* process enumeration is best-effort */ }
            return list;
        }

        // ------------------------------------------------------------------
        // Run
        // ------------------------------------------------------------------

        public void Start(BuildRequest req)
        {
            if (IsRunning)
                throw new InvalidOperationException("编译已在进行中。");

            IsRunning = true;
            _cancelled = false;

            Thread worker = new Thread(() => RunWorker(req));
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        public void Cancel()
        {
            _cancelled = true;
            int pid = _processId;
            if (pid == 0)
                return;

            Emit("正在终止编译进程树 …", false);
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill",
                    "/PID " + pid + " /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (Process killer = Process.Start(psi))
                {
                    if (killer != null)
                    {
                        killer.StandardOutput.ReadToEnd();
                        killer.WaitForExit(5000);
                    }
                }
            }
            catch (Exception ex)
            {
                Emit("终止进程失败: " + ex.Message, true);
            }
        }

        private void RunWorker(BuildRequest req)
        {
            BuildResult result = new BuildResult();
            try
            {
                result = Execute(req);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorSummary = ex.Message;
                Emit("异常: " + ex, true);
            }
            finally
            {
                IsRunning = false;
                _processId = 0;
            }

            Action<BuildResult> handler = Finished;
            if (handler != null)
                handler(result);
        }

        private BuildResult Execute(BuildRequest req)
        {
            BuildResult result = new BuildResult();

            // ---- 1. optional cleanup -------------------------------------------------
            if (req.CleanBefore)
            {
                CleanDir(Path.Combine(req.PluginDir, "Intermediate"));
                if (req.CleanBinariesToo)
                    CleanDir(Path.Combine(req.PluginDir, "Binaries"));
            }

            // ---- 2. package dir ------------------------------------------------------
            CleanDir(req.PackageDir);
            Directory.CreateDirectory(req.PackageDir);

            // ---- 3. command line -----------------------------------------------------
            string args = BuildArguments(req);
            Emit("引擎:   " + req.EngineRoot, false);
            Emit("插件:   " + req.PluginFile, false);
            Emit("输出:   " + req.PackageDir, false);
            Emit("平台:   " + req.TargetPlatforms, false);
            Emit("", false);
            Emit("cmd.exe " + args, false);
            Emit(new string('-', 72), false);

            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(req.RunUatPath) ?? req.EngineRoot,
                StandardOutputEncoding = GetConsoleEncoding(),
                StandardErrorEncoding = GetConsoleEncoding()
            };

            StringBuilder errorLines = new StringBuilder();

            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                        return;
                    bool isError = LooksLikeError(e.Data);
                    if (isError && errorLines.Length < 8000)
                        errorLines.AppendLine(e.Data.Trim());
                    Emit(e.Data, isError);
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                        return;
                    if (errorLines.Length < 8000)
                        errorLines.AppendLine(e.Data.Trim());
                    Emit(e.Data, true);
                };

                proc.Start();
                _processId = proc.Id;
                _process = proc;
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                proc.WaitForExit();

                result.ExitCode = proc.ExitCode;
            }

            _process = null;

            if (_cancelled)
            {
                result.Success = false;
                result.ErrorSummary = "用户取消。";
                Emit("", false);
                Emit("已取消。", true);
                return result;
            }

            Emit(new string('-', 72), false);

            // ---- 4. verify real output (never trust the exit code) -------------------
            string dll = FindProducedDll(req.PackageDir);
            result.ProducedDll = dll ?? "";

            if (dll == null)
            {
                result.Success = false;
                result.ErrorSummary = SummariseErrors(errorLines.ToString());
                Emit("❌ 编译失败：输出目录里没有生成的 DLL。", true);
                Emit("   退出码 " + result.ExitCode + "（0 也不代表成功）。", true);
                if (!string.IsNullOrEmpty(result.ErrorSummary))
                {
                    Emit("", false);
                    Emit("错误摘要:", true);
                    foreach (string line in result.ErrorSummary.Split('\n'))
                        Emit("   " + line.TrimEnd(), true);
                }
                return result;
            }

            // ---- 5. BuildId comparison ----------------------------------------------
            result.EngineBuildId = EngineScanner.ReadEngineBuildId(req.EngineRoot);
            result.PluginBuildId = ReadPluginBuildId(req.PackageDir);

            if (!string.IsNullOrEmpty(result.EngineBuildId) &&
                !string.IsNullOrEmpty(result.PluginBuildId) &&
                result.EngineBuildId != result.PluginBuildId)
            {
                Emit("⚠ BuildId 不一致：引擎 " + result.EngineBuildId + " / 插件 " + result.PluginBuildId, true);
                Emit("  纯蓝图项目加载时会要求重新编译，检查引擎是否被更新过。", true);
            }
            else if (!string.IsNullOrEmpty(result.PluginBuildId))
            {
                Emit("✓ BuildId 匹配（" + result.PluginBuildId + "），纯蓝图项目可直接加载。", false);
            }

            // ---- 6. copy back --------------------------------------------------------
            if (req.CopyBack)
            {
                string src = Path.Combine(req.PackageDir, "Binaries", "Win64");
                string dst = Path.Combine(req.PluginDir, "Binaries", "Win64");
                if (Directory.Exists(src))
                {
                    Directory.CreateDirectory(dst);
                    foreach (string file in Directory.GetFiles(src))
                    {
                        string target = Path.Combine(dst, Path.GetFileName(file));
                        File.Copy(file, target, true);
                        Emit("回填 " + Path.GetFileName(file), false);
                    }
                }
            }

            result.Success = true;
            Emit("", false);
            Emit("✅ 编译成功", false);
            Emit("   产物: " + dll, false);
            Emit("   包目录: " + req.PackageDir, false);
            return result;
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        /// <summary>
        /// Builds the cmd.exe argument string for RunUAT BuildPlugin.
        /// The doubled outer quotes are required: cmd /c ""C:\path with space\RunUAT.bat" -flag "value""
        /// </summary>
        public static string BuildArguments(BuildRequest req)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("/c \"\"");
            sb.Append(req.RunUatPath);
            sb.Append("\" BuildPlugin -Plugin=\"");
            sb.Append(req.PluginFile);
            sb.Append("\" -Package=\"");
            sb.Append(req.PackageDir);
            sb.Append("\" -TargetPlatforms=");
            sb.Append(string.IsNullOrWhiteSpace(req.TargetPlatforms) ? "Win64" : req.TargetPlatforms);
            sb.Append("\"");
            return sb.ToString();
        }

        private static Encoding GetConsoleEncoding()
        {
            try { return Encoding.GetEncoding(936); }   // Chinese ANSI code page, matches cmd output
            catch { return Encoding.Default; }
        }

        private static bool LooksLikeError(string line)
        {
            if (string.IsNullOrEmpty(line))
                return false;
            string upper = line.ToUpperInvariant();
            return upper.Contains("ERROR:") ||
                   upper.Contains("ERROR ") ||
                   upper.Contains("FATAL") ||
                   upper.Contains("BUILD FAILED") ||
                   upper.Contains("COMPILE FAILED") ||
                   upper.Contains(": ERROR") ||
                   upper.Contains("FAILED TO") ||
                   upper.StartsWith("C1XX") ||
                   upper.StartsWith("C1083") ||
                   upper.StartsWith("LNK") ||
                   upper.Contains("UNABLE TO BUILD");
        }

        /// <summary>Keeps the highest-signal lines so the user is not handed 4000 lines of noise.</summary>
        private static string SummariseErrors(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";

            List<string> picked = new List<string>();
            foreach (string line in raw.Split('\n'))
            {
                string t = line.Trim();
                if (t.Length == 0)
                    continue;
                if (t.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ||
                    t.Contains(": error") ||
                    t.StartsWith("fatal error") ||
                    t.Contains("Build failed") ||
                    t.Contains("BUILD FAILED") ||
                    t.Contains("AutomationTool exiting"))
                {
                    if (!picked.Contains(t))
                        picked.Add(t);
                }
                if (picked.Count >= 25)
                    break;
            }

            return picked.Count == 0 ? "未能从日志中提取具体错误，请查看完整日志。" : string.Join("\n", picked.ToArray());
        }

        private static void CleanDir(string dir)
        {
            if (!Directory.Exists(dir))
                return;
            try { Directory.Delete(dir, true); }
            catch { /* 锁住的残留文件不影响编译，交给 UBT 自己处理 */ }
        }

        private static string FindProducedDll(string packageDir)
        {
            string bin = Path.Combine(packageDir, "Binaries", "Win64");
            if (!Directory.Exists(bin))
                return null;

            string[] dlls;
            try { dlls = Directory.GetFiles(bin, "UnrealEditor-*.dll"); }
            catch { return null; }

            return dlls.Length > 0 ? dlls.OrderByDescending(f => new FileInfo(f).LastWriteTimeUtc).First() : null;
        }

        private static string ReadPluginBuildId(string packageDir)
        {
            string modules = Path.Combine(packageDir, "Binaries", "Win64", "UnrealEditor.modules");
            if (!File.Exists(modules))
                return "";

            try
            {
                string text = File.ReadAllText(modules, Encoding.UTF8);
                System.Text.RegularExpressions.Match m =
                    System.Text.RegularExpressions.Regex.Match(text, "\"BuildId\"\\s*:\\s*\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : "";
            }
            catch { return ""; }
        }
    }
}
