using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace LineReader
{
    public sealed class Hotkeys : IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
        readonly IntPtr handle;
        readonly HwndSource source;
        readonly Dictionary<int, string> actions = new Dictionary<int, string>();
        public Action<string> Invoked;
        public Hotkeys(IntPtr window) { handle = window; source = HwndSource.FromHwnd(window); source.AddHook(Hook); }
        public string Register(Dictionary<string, string> bindings)
        {
            foreach (int id in actions.Keys) UnregisterHotKey(handle, id);
            actions.Clear();
            var failures = new List<string>();
            int next = 1;
            foreach (var binding in bindings) {
                uint modifiers = 0, key = 0;
                try {
                    string[] parts = binding.Value.Split('+');
                    for (int i = 0; i < parts.Length; i++) {
                        string part = parts[i].Trim();
                        if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) modifiers |= 2;
                        else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) modifiers |= 1;
                        else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) modifiers |= 4;
                        else if (i == parts.Length - 1) { var parsed = (Key)new KeyConverter().ConvertFromInvariantString(part); if (parsed == Key.F12) throw new ArgumentException(); key = (uint)KeyInterop.VirtualKeyFromKey(parsed); }
                        else throw new ArgumentException();
                    }
                    if (key == 0 || modifiers == 0 || !RegisterHotKey(handle, next, modifiers | 0x4000, key)) throw new ArgumentException();
                    actions.Add(next++, binding.Key);
                } catch { failures.Add(binding.Value); }
            }
            return failures.Count == 0 ? "" : "以下快捷键无效或已被占用，请修改：" + String.Join("、", failures);
        }
        IntPtr Hook(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            string action;
            if (message == 0x0312 && actions.TryGetValue(wparam.ToInt32(), out action)) { handled = true; if (Invoked != null) Invoked(action); }
            return IntPtr.Zero;
        }
        public void Dispose() { foreach (int id in actions.Keys) UnregisterHotKey(handle, id); source.RemoveHook(Hook); }
    }
}
