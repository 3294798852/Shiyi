using System;
using Microsoft.Win32;

namespace Shiyi
{
    internal sealed class LoginStartup
    {
        private readonly string name, command, keyPath;
        internal LoginStartup(string exe, string customDataDir, string profileTag,
            string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
        {
            this.keyPath = keyPath;
            name = customDataDir == null ? "Shiyi" : "Shiyi-" + profileTag;
            command = OwnedProcess.Quote(exe) + " --tray";
            if (customDataDir != null) command += " --data-dir " + OwnedProcess.Quote(customDataDir);
        }
        private string Current
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(keyPath)) return key?.GetValue(name) as string; }
        }
        internal bool Enabled => string.Equals(Current, command, StringComparison.OrdinalIgnoreCase);
        private void Write(string value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                if (value == null) key.DeleteValue(name, false);
                else key.SetValue(name, value, RegistryValueKind.String);
            }
        }
        internal void Save(bool enabled, Action saveSettings)
        {
            string previous = Current;
            bool wasEnabled = string.Equals(previous, command, StringComparison.OrdinalIgnoreCase);
            if (wasEnabled == enabled) { saveSettings?.Invoke(); return; }
            if (enabled && command.Length > 260)
                throw new InvalidOperationException("Windows 登录启动命令最长 260 个字符，请缩短程序或数据目录路径。");
            Write(enabled ? command : null);
            try { saveSettings?.Invoke(); }
            catch { Write(previous); throw; }
        }
    }
}
