// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.
//
// MainForm — the whole UI. Hand-built (no designer file) so the project stays a single
// compile unit and the exe stays small.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace PluginRebuilder
{
    public class MainForm : Form
    {
        // ---- palette --------------------------------------------------------
        private static readonly Color Bg = Color.FromArgb(30, 30, 30);
        private static readonly Color PanelBg = Color.FromArgb(37, 37, 38);
        private static readonly Color Fg = Color.FromArgb(214, 214, 214);
        private static readonly Color Muted = Color.FromArgb(140, 140, 140);
        private static readonly Color Accent = Color.FromArgb(0, 122, 204);
        private static readonly Color LogBg = Color.FromArgb(20, 20, 20);
        private static readonly Color ErrFg = Color.FromArgb(244, 135, 113);
        private static readonly Color OkFg = Color.FromArgb(106, 190, 110);

        private ComboBox _engineCombo;
        private TextBox _pluginBox;
        private TextBox _outBox;
        private RichTextBox _log;
        private Label _pluginInfo;
        private Label _status;
        private Button _buildBtn;
        private Button _cancelBtn;
        private CheckBox _cleanChk;
        private CheckBox _cleanBinChk;
        private CheckBox _copyBackChk;

        private List<EngineInfo> _engines = new List<EngineInfo>();
        private PluginMeta _currentPlugin;
        private BuildRunner _runner;
        private bool _building;

        public MainForm()
        {
            BuildUi();
            LoadEngines();
            AppendLog("UE Plugin Rebuilder 1.0 — 把插件一键重编译到你选定的引擎版本。", false);
            AppendLog("选择引擎 → 选 .uplugin → 选输出目录 → 开始编译。", false);
            AppendLog("", false);
        }

        // ====================================================================
        // UI construction
        // ====================================================================
        private void BuildUi()
        {
            Text = "UE Plugin Rebuilder — 插件一键重编译";
            ClientSize = new Size(980, 700);
            MinimumSize = new Size(860, 620);
            BackColor = Bg;
            ForeColor = Fg;
            Font = new Font("Microsoft YaHei UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.Sizable;

            int margin = 16;
            int width = ClientSize.Width - margin * 2;

            // ---------- 1. engine ----------
            GroupBox engineGroup = MakeGroup("1. 目标引擎版本（4.20 – 5.9）", margin, margin, width, 82);
            _engineCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = PanelBg,
                ForeColor = Fg,
                Left = 12,
                Top = 28,
                Width = width - 260,
                Height = 26
            };
            _engineCombo.SelectedIndexChanged += (s, e) => OnEngineChanged();
            engineGroup.Controls.Add(_engineCombo);

            Button refreshBtn = MakeButton("刷新", width - 238, 27, 82, 27);
            refreshBtn.Click += (s, e) => LoadEngines();
            engineGroup.Controls.Add(refreshBtn);

            Button customBtn = MakeButton("添加自定义…", width - 148, 27, 126, 27);
            customBtn.Click += OnAddCustomEngine;
            engineGroup.Controls.Add(customBtn);

            // ---------- 2. plugin ----------
            GroupBox pluginGroup = MakeGroup("2. 插件 (.uplugin)", margin, 106, width, 100);
            _pluginBox = MakeTextBox(12, 29, width - 110, 27);
            _pluginBox.TextChanged += (s, e) => OnPluginPathChanged();
            pluginGroup.Controls.Add(_pluginBox);

            Button browsePlugin = MakeButton("浏览…", width - 92, 28, 78, 27);
            browsePlugin.Click += OnBrowsePlugin;
            pluginGroup.Controls.Add(browsePlugin);

            _pluginInfo = new Label
            {
                Left = 12,
                Top = 63,
                Width = width - 24,
                Height = 28,
                ForeColor = Muted,
                Text = "尚未选择插件。"
            };
            pluginGroup.Controls.Add(_pluginInfo);

            // ---------- 3. output ----------
            GroupBox outGroup = MakeGroup("3. 输出与选项", margin, 218, width, 126);
            _outBox = MakeTextBox(12, 29, width - 110, 27);
            outGroup.Controls.Add(_outBox);

            Button browseOut = MakeButton("浏览…", width - 92, 28, 78, 27);
            browseOut.Click += OnBrowseOutput;
            outGroup.Controls.Add(browseOut);

            _cleanChk = MakeCheck("编译前删除插件 Intermediate", 12, 64, 240);
            outGroup.Controls.Add(_cleanChk);

            _cleanBinChk = MakeCheck("连同 Binaries 一起删（彻底重编）", 268, 64, 250);
            outGroup.Controls.Add(_cleanBinChk);

            _copyBackChk = MakeCheck("编译后回填 Binaries 到插件目录", 536, 64, 270);
            _copyBackChk.Checked = true;
            outGroup.Controls.Add(_copyBackChk);

            Label hint = new Label
            {
                Left = 12,
                Top = 92,
                Width = width - 24,
                Height = 24,
                ForeColor = Muted,
                Text = "第一次编译建议清空 Intermediate。回填会把 UnrealEditor-*.dll 和 .modules 复制回你的插件。"
            };
            outGroup.Controls.Add(hint);

            // ---------- actions ----------
            _buildBtn = MakeButton("开始编译", margin, 356, 130, 34);
            _buildBtn.BackColor = Accent;
            _buildBtn.ForeColor = Color.White;
            _buildBtn.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _buildBtn.Click += OnBuildClicked;
            Controls.Add(_buildBtn);

            _cancelBtn = MakeButton("取消", margin + 140, 356, 90, 34);
            _cancelBtn.Enabled = false;
            _cancelBtn.Click += (s, e) =>
            {
                if (_runner != null)
                    _runner.Cancel();
            };
            Controls.Add(_cancelBtn);

            Button clearBtn = MakeButton("清空日志", margin + 240, 356, 90, 34);
            clearBtn.Click += (s, e) => _log.Clear();
            Controls.Add(clearBtn);

            Button openOutBtn = MakeButton("打开输出目录", margin + 340, 356, 120, 34);
            openOutBtn.Click += (s, e) => OpenFolder(_outBox.Text);
            Controls.Add(openOutBtn);

            // ---------- log ----------
            _log = new RichTextBox
            {
                Left = margin,
                Top = 400,
                Width = width,
                Height = ClientSize.Height - 440,
                BackColor = LogBg,
                ForeColor = Fg,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9f),
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = RichTextBoxScrollBars.Both,
                DetectUrls = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            Controls.Add(_log);

            // ---------- status ----------
            _status = new Label
            {
                Left = margin,
                Top = ClientSize.Height - 30,
                Width = width,
                Height = 20,
                ForeColor = Muted,
                Text = "就绪",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            Controls.Add(_status);

            // keep group boxes resizing with the window
            engineGroup.Anchor |= AnchorStyles.Right;
            pluginGroup.Anchor |= AnchorStyles.Right;
            outGroup.Anchor |= AnchorStyles.Right;
        }

        private GroupBox MakeGroup(string text, int x, int y, int w, int h)
        {
            GroupBox g = new GroupBox
            {
                Text = text,
                Left = x,
                Top = y,
                Width = w,
                Height = h,
                ForeColor = Muted,
                BackColor = Bg,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            Controls.Add(g);
            return g;
        }

        private TextBox MakeTextBox(int x, int y, int w, int h)
        {
            return new TextBox
            {
                Left = x,
                Top = y,
                Width = w,
                Height = h,
                BackColor = PanelBg,
                ForeColor = Fg,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        private Button MakeButton(string text, int x, int y, int w, int h)
        {
            Button b = new Button
            {
                Text = text,
                Left = x,
                Top = y,
                Width = w,
                Height = h,
                FlatStyle = FlatStyle.Flat,
                BackColor = PanelBg,
                ForeColor = Fg
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(63, 63, 70);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(45, 45, 50);
            return b;
        }

        private CheckBox MakeCheck(string text, int x, int y, int w)
        {
            return new CheckBox
            {
                Text = text,
                Left = x,
                Top = y,
                Width = w,
                Height = 22,
                ForeColor = Fg,
                BackColor = Bg
            };
        }

        // ====================================================================
        // Engine discovery
        // ====================================================================
        private void LoadEngines()
        {
            _status.Text = "正在扫描引擎 …";
            List<EngineInfo> found = EngineScanner.Scan();

            // keep previously added custom engines across refreshes
            foreach (EngineInfo custom in _engines.Where(e => e.IsCustom))
            {
                if (!found.Any(e => string.Equals(e.RootPath, custom.RootPath, StringComparison.OrdinalIgnoreCase)))
                    found.Add(custom);
            }

            _engines = found.OrderByDescending(e => e.SortKey).ToList();

            _engineCombo.Items.Clear();
            foreach (EngineInfo e in _engines)
                _engineCombo.Items.Add(e.DisplayName);

            if (_engines.Count > 0)
            {
                _engineCombo.SelectedIndex = 0;
                AppendLog("发现 " + _engines.Count + " 个可用引擎: " + string.Join(", ",
                    _engines.Select(e => e.ShortVersion).ToArray()), false);
            }
            else
            {
                AppendLog("没有扫描到任何引擎。用「添加自定义…」手选引擎根目录。", true);
            }

            _status.Text = _engines.Count + " 个引擎";
        }

        private void OnEngineChanged()
        {
            EngineInfo e = SelectedEngine();
            if (e == null)
                return;
            AppendLog("目标引擎: UE " + e.ShortVersion + "  (" + e.RootPath + ")", false);
        }

        private EngineInfo SelectedEngine()
        {
            int i = _engineCombo.SelectedIndex;
            return (i >= 0 && i < _engines.Count) ? _engines[i] : null;
        }

        private void OnAddCustomEngine(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择引擎根目录（里面应该有 Engine\\Build\\BatchFiles\\RunUAT.bat）";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                EngineInfo info = EngineScanner.FromCustomPath(dlg.SelectedPath);
                if (info == null)
                {
                    MessageBox.Show(this,
                        "这个目录不是有效的 UE 引擎根目录。\n需要存在：\n  Engine\\Build\\BatchFiles\\RunUAT.bat\n  Engine\\Build\\Build.version",
                        "无效的引擎目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (!EngineScanner.InSupportedRange(info.Major, info.Minor))
                {
                    DialogResult r = MessageBox.Show(this,
                        "引擎版本 " + info.ShortVersion + " 超出建议范围 4.20 – 5.9。\n依然可以尝试编译，失败后果自负。继续添加？",
                        "版本超范围", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r != DialogResult.Yes)
                        return;
                }

                if (!_engines.Any(x => string.Equals(x.RootPath, info.RootPath, StringComparison.OrdinalIgnoreCase)))
                {
                    _engines.Insert(0, info);
                    _engines = _engines.OrderByDescending(x => x.SortKey).ToList();
                    _engineCombo.Items.Clear();
                    foreach (EngineInfo x in _engines)
                        _engineCombo.Items.Add(x.DisplayName);
                    _engineCombo.SelectedIndex = _engines.IndexOf(info);
                }
                else
                {
                    _engineCombo.SelectedIndex = _engines.FindIndex(x =>
                        string.Equals(x.RootPath, info.RootPath, StringComparison.OrdinalIgnoreCase));
                }

                AppendLog("已添加自定义引擎 UE " + info.ShortVersion + "  (" + info.RootPath + ")", false);
            }
        }

        // ====================================================================
        // Plugin selection
        // ====================================================================
        private void OnBrowsePlugin(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择插件描述文件";
                dlg.Filter = "Unreal 插件描述 (*.uplugin)|*.uplugin|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK)
                    return;

                _pluginBox.Text = dlg.FileName;
            }
        }

        private void OnPluginPathChanged()
        {
            _currentPlugin = PluginInspector.Parse(_pluginBox.Text);

            if (_currentPlugin == null)
            {
                _pluginInfo.Text = "尚未选择插件。";
                _pluginInfo.ForeColor = Muted;
                return;
            }

            string modules = _currentPlugin.ModuleNames.Count > 0
                ? string.Join(", ", _currentPlugin.ModuleNames.ToArray())
                : "（无）";

            _pluginInfo.Text = string.Format("{0}   ·   声明引擎 {1}   ·   模块 {2}",
                _currentPlugin.Name,
                string.IsNullOrEmpty(_currentPlugin.EngineVersion) ? "未声明" : _currentPlugin.EngineVersion,
                modules);
            _pluginInfo.ForeColor = Fg;

            // 默认输出目录：<插件目录>/../_Build_<版本>
            if (string.IsNullOrWhiteSpace(_outBox.Text))
                _outBox.Text = Path.Combine(Path.GetDirectoryName(_currentPlugin.DirPath) ?? _currentPlugin.DirPath,
                    "_BuildOutput");
        }

        private void OnBrowseOutput(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 BuildPlugin 的 -Package 输出目录";
                if (Directory.Exists(_outBox.Text))
                    dlg.SelectedPath = _outBox.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _outBox.Text = dlg.SelectedPath;
            }
        }

        // ====================================================================
        // Build
        // ====================================================================
        private void OnBuildClicked(object sender, EventArgs e)
        {
            if (_building)
                return;

            EngineInfo engine = SelectedEngine();
            if (engine == null)
            {
                MessageBox.Show(this, "先选一个目标引擎。", "缺少引擎", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_currentPlugin == null || !File.Exists(_currentPlugin.FilePath))
            {
                MessageBox.Show(this, "选择一个有效的 .uplugin 文件。", "缺少插件", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string outDir = (_outBox.Text ?? "").Trim();
            if (outDir.Length == 0)
            {
                MessageBox.Show(this, "指定输出目录。", "缺少输出目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string fullOut = Path.GetFullPath(outDir);
            if (string.Equals(fullOut, Path.GetFullPath(_currentPlugin.DirPath), StringComparison.OrdinalIgnoreCase) ||
                fullOut.StartsWith(Path.GetFullPath(_currentPlugin.DirPath) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this,
                    "输出目录不能是插件目录或它的子目录，否则 BuildPlugin 会递归复制自己。\n换个位置。",
                    "输出目录非法", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // ---- pre-flight: running editor ----
            List<string> editors = BuildRunner.GetRunningEditorProcesses();
            if (editors.Count > 0)
            {
                DialogResult r = MessageBox.Show(this,
                    "检测到 " + editors.Count + " 个 UnrealEditor 进程正在运行：\n  "
                    + string.Join("\n  ", editors.ToArray())
                    + "\n\n编辑器会占住 AutomationTool 的全局 mutex，编译大概率直接失败。\n建议先关掉编辑器再编译。\n\n仍然继续？",
                    "编辑器正在运行", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                    return;
            }

            // ---- pre-flight: compatibility ----
            List<CompatibilityRisk> risks = PluginInspector.Check(_currentPlugin, engine);
            AppendLog("", false);
            AppendLog("— 兼容性预检 —", false);
            foreach (CompatibilityRisk risk in risks)
            {
                bool isErr = risk.Level == RiskLevel.Danger;
                AppendLog((isErr ? "  ✗ " : risk.Level == RiskLevel.Warning ? "  ! " : "  · ") + risk.Text, isErr);
            }
            AppendLog("", false);

            if (risks.Any(x => x.Level == RiskLevel.Danger))
            {
                DialogResult r = MessageBox.Show(this,
                    "预检发现 " + risks.Count(x => x.Level == RiskLevel.Danger)
                    + " 项高风险问题（见日志）。\n\n有很高概率编译会失败 —— 工具不会替你改源码。\n\n仍然开始编译？",
                    "高风险", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                    return;
            }

            // ---- go ----
            BuildRequest req = new BuildRequest
            {
                EngineRoot = engine.RootPath,
                RunUatPath = engine.RunUatPath,
                PluginFile = _currentPlugin.FilePath,
                PluginDir = _currentPlugin.DirPath,
                PackageDir = fullOut,
                TargetPlatforms = "Win64",
                CleanBefore = _cleanChk.Checked,
                CleanBinariesToo = _cleanBinChk.Checked,
                CopyBack = _copyBackChk.Checked
            };

            _runner = new BuildRunner();
            _runner.Log += (msg, isErr) => BeginInvokeSafe(() => AppendLog(msg, isErr));
            _runner.Finished += result => BeginInvokeSafe(() => OnBuildFinished(result));

            SetBuilding(true);
            AppendLog("=== 开始编译 " + DateTime.Now.ToString("HH:mm:ss") + " ===", false);
            _runner.Start(req);
        }

        private void OnBuildFinished(BuildResult result)
        {
            SetBuilding(false);

            if (result.Success)
            {
                _status.Text = "编译成功";
                AppendLog("=== 结束 " + DateTime.Now.ToString("HH:mm:ss") + " · 成功 ===", false);
                MessageBox.Show(this, "编译成功。\n\n" + result.ProducedDll, "完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);

                if (_copyBackChk.Checked)
                {
                    DialogResult r = MessageBox.Show(this, "要现在打开插件的 Binaries\\Win64 看看吗？",
                        "完成", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r == DialogResult.Yes)
                        OpenFolder(Path.Combine(_currentPlugin != null ? _currentPlugin.DirPath : "",
                            "Binaries", "Win64"));
                }
            }
            else
            {
                _status.Text = "编译失败";
                AppendLog("=== 结束 " + DateTime.Now.ToString("HH:mm:ss") + " · 失败（退出码 " + result.ExitCode + "）===", true);
                string body = string.IsNullOrEmpty(result.ErrorSummary)
                    ? "编译失败，看日志。"
                    : result.ErrorSummary;
                MessageBox.Show(this, "编译失败。\n\n" + body, "失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SetBuilding(bool building)
        {
            _building = building;
            _buildBtn.Enabled = !building;
            _cancelBtn.Enabled = building;
            _engineCombo.Enabled = !building;
            _pluginBox.Enabled = !building;
            _outBox.Enabled = !building;
            Cursor = building ? Cursors.AppStarting : Cursors.Default;
        }

        // ====================================================================
        // Helpers
        // ====================================================================
        private void AppendLog(string message, bool isError)
        {
            if (_log.IsDisposed)
                return;

            _log.SelectionStart = _log.TextLength;
            _log.SelectionLength = 0;
            _log.SelectionColor = isError ? ErrFg : (message.StartsWith("✅") || message.StartsWith("✓") ? OkFg : Fg);
            _log.AppendText((message ?? "") + Environment.NewLine);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        private void BeginInvokeSafe(Action action)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                if (InvokeRequired)
                    BeginInvoke(action);
                else
                    action();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Process.Start("explorer.exe", "\"" + path + "\"");
                else
                    MessageBox.Show(this, "目录不存在：\n" + path, "提示",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "打不开目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_building)
            {
                DialogResult r = MessageBox.Show(this, "编译还在跑，确定要退出吗？（会中断编译）",
                    "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                if (_runner != null)
                    _runner.Cancel();
            }
            base.OnFormClosing(e);
        }
    }
}
