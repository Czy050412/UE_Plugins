// Copyright 2026 Czy050412. Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PluginRebuilder
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // Diagnostic mode: "PluginRebuilder.exe --scan [outfile]"
            // Lists detected engines and exits. Handy when a machine is not seeing an engine
            // it clearly has installed.
            if (args != null && args.Length > 0 && args[0] == "--scan")
            {
                StringBuilder sb = new StringBuilder();
                foreach (EngineInfo e in EngineScanner.Scan())
                    sb.AppendLine(e.ShortVersion + "\t" + e.BuildId + "\t" + e.RootPath);

                string target = (args.Length > 1)
                    ? args[1]
                    : Path.Combine(Path.GetTempPath(), "plugin_rebuilder_scan.txt");

                try { File.WriteAllText(target, sb.ToString(), Encoding.UTF8); }
                catch { /* diagnostic only */ }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) =>
                MessageBox.Show(e.Exception.ToString(), "未处理的异常", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Run(new MainForm());
        }
    }
}
