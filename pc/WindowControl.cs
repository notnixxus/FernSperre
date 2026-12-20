using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FernSperre
{
    // One visible, locally approved top-level window. UI Automation addresses
    // individual controls without injecting system-wide mouse or keyboard events.
    sealed class WindowControl
    {
        readonly IntPtr handle;
        readonly int pid;
        readonly int[] identity;
        public readonly string Caption;
        public readonly string Token = Guid.NewGuid().ToString("N");

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attr, out Rect bounds, int size);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
            IntPtr hwnd, uint message, IntPtr undoable, string text, uint flags, uint timeout, out IntPtr result);

        public static bool Valid(Dictionary<string,object> r)
        {
            if (!(r.Long("h") > 0)) return false;
            switch (r.Str("action"))
            {
                case "request": case "status": case "stop": return true;
                case "tap": return Coordinate(r,"x") && Coordinate(r,"y");
                case "up": case "down": return true;
                case "text": case "copy":
                    var text = r.Str("text");
                    return !string.IsNullOrEmpty(text) && text.Length <= 2048 &&
                        !text.Any(c => char.IsControl(c) && c != '\n' && c != '\r');
                default: return false;
            }
        }

        static bool Coordinate(Dictionary<string,object> r, string key)
        {
            object obj;
            return r.TryGetValue(key,out obj) && obj is int && (int)obj >= 0 && (int)obj <= 10000;
        }

        public WindowControl(long h)
        {
            var win = AgentOps.Windows().First(w => w.H == h);
            handle = new IntPtr(h);
            var element = AutomationElement.FromHandle(handle);
            pid = element.Current.ProcessId;
            identity = element.GetRuntimeId();
            if (pid == Process.GetCurrentProcess().Id || !Available()) throw new InvalidOperationException();
            Caption = win.App + " · " + win.Title;
        }

        public bool Available()
        {
            uint flags;
            if (!IsWindowVisible(handle) || IsIconic(handle)) return false;
            if (GetWindowDisplayAffinity(handle, out flags)) return flags == 0;
            // Some ordinary non-layered windows do not expose display affinity.
            return (GetWindowLong(handle, -20) & 0x80000) == 0;
        }

        public void Activate() { if (Available()) SetForegroundWindow(handle); }

        bool Active(Func<bool> granted)
        {
            if (!granted() || GetForegroundWindow() != handle || !Available()) return false;
            var root = AutomationElement.FromHandle(handle);
            return root.Current.ProcessId == pid && identity.SequenceEqual(root.GetRuntimeId()) &&
                   Native.SessionLocked(Native.ConsoleSession()) == false;
        }

        AutomationElement AtPoint(int x, int y)
        {
            Rect bounds, frame;
            if (!GetWindowRect(handle, out bounds)) return null;
            if (DwmGetWindowAttribute(handle, 9, out frame, Marshal.SizeOf(typeof(Rect))) == 0)
            {
                frame.Left = Math.Max(frame.Left, bounds.Left);
                frame.Top = Math.Max(frame.Top, bounds.Top);
                frame.Right = Math.Min(frame.Right, bounds.Right);
                frame.Bottom = Math.Min(frame.Bottom, bounds.Bottom);
                if (frame.Right - frame.Left > 16 && frame.Bottom - frame.Top > 16) bounds = frame;
            }
            return AutomationElement.FromPoint(new System.Windows.Point(
                bounds.Left + (bounds.Right - bounds.Left - 1) * x / 10000.0,
                bounds.Top + (bounds.Bottom - bounds.Top - 1) * y / 10000.0));
        }

        bool Inside(AutomationElement element)
        {
            if (element == null || element.Current.IsPassword || !element.Current.IsEnabled || element.Current.IsOffscreen)
                return false;
            for (int i = 0; i < 48 && element != null; i++)
            {
                if (element.Current.ProcessId != pid) return false;
                if (identity.SequenceEqual(element.GetRuntimeId())) return true;
                element = TreeWalker.RawViewWalker.GetParent(element);
            }
            return false;
        }

        static bool StandardEditor(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            var name = new StringBuilder(128);
            if (GetClassName(hwnd,name,name.Capacity) == 0) return false;
            switch (name.ToString().ToLowerInvariant())
            {
                case "edit": case "richedit20w": case "richedit50w": case "richeditd2dpt":
                    const int passwordOrReadOnly = 0x20 | 0x800;
                    return (GetWindowLong(hwnd,-16) & passwordOrReadOnly) == 0;
                default: return false;
            }
        }

        public Dictionary<string,object> Perform(Dictionary<string,object> req, Func<bool> granted)
        {
            IntPtr old = IntPtr.Zero;
            try
            {
                if (!Valid(req) || req.Long("h") != handle.ToInt64() || !Active(granted))
                    return Json.Err("Das freigegebene Fenster muss im Vordergrund sein.");
                old = SetThreadDpiAwarenessContext(new IntPtr(-4));
                string action = req.Str("action");
                var target = action == "tap" ? AtPoint((int)req["x"], (int)req["y"]) : AutomationElement.FocusedElement;
                if (!Inside(target)) return Json.Err("Bitte ein sichtbares, ungeschütztes Feld im freigegebenen Fenster wählen.");
                object pattern;
                if (action == "text")
                {
                    var editor = new IntPtr(target.Current.NativeWindowHandle);
                    if (StandardEditor(editor) && target.Current.HasKeyboardFocus && Inside(target) && Active(granted))
                    {
                        IntPtr result;
                        const uint replaceSelection = 0x00C2;
                        string input = req.Str("text").Replace("\r\n","\n").Replace("\n","\r\n");
                        if (SendMessageTimeout(editor, replaceSelection, new IntPtr(1), input, 2, 1500, out result) == IntPtr.Zero)
                            return Json.Err("Editor antwortet nicht. Bitte den Text am PC prüfen.");
                        return Json.Ok("msg","Text an den Editor übergeben.");
                    }
                    if (target.Current.ControlType != ControlType.Edit ||
                        !target.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                        return Json.Err("Dieses Feld unterstützt keine direkte Eingabe. Nutze „Am PC kopieren“.");
                    var field = (ValuePattern)pattern;
                    if (field.Current.IsReadOnly) return Json.Err("Das Feld ist schreibgeschützt.");
                    string value = field.Current.Value ?? "";
                    if (value.Length > 16384) return Json.Err("Das Feld ist zu groß.");
                    if (!target.Current.HasKeyboardFocus || !Inside(target) || !Active(granted))
                        return Json.Err("Fokus gewechselt. Bitte das Feld erneut auswählen.");
                    field.SetValue(value + req.Str("text"));
                    return Json.Ok("msg","Text angehängt.");
                }
                if (action == "up" || action == "down")
                {
                    for (int i = 0; target != null && i < 24; i++)
                    {
                        if (target.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern) &&
                            ((ScrollPattern)pattern).Current.VerticallyScrollable && Inside(target) && Active(granted))
                        {
                            ((ScrollPattern)pattern).Scroll(ScrollAmount.NoAmount,
                                action == "up" ? ScrollAmount.LargeDecrement : ScrollAmount.LargeIncrement);
                            return Json.Ok();
                        }
                        if (identity.SequenceEqual(target.GetRuntimeId())) break;
                        target = TreeWalker.RawViewWalker.GetParent(target);
                    }
                    return Json.Err("Hier kann Windows nicht scrollen.");
                }
                if (action != "tap") return Json.Err("Unbekannte Aktion.");
                var type = target.Current.ControlType;
                if ((type == ControlType.Button || type == ControlType.Hyperlink) &&
                    target.TryGetCurrentPattern(InvokePattern.Pattern,out pattern) && Active(granted))
                    ((InvokePattern)pattern).Invoke();
                else if (type == ControlType.CheckBox && target.TryGetCurrentPattern(TogglePattern.Pattern,out pattern) && Active(granted))
                    ((TogglePattern)pattern).Toggle();
                else if ((type == ControlType.TabItem || type == ControlType.ListItem || type == ControlType.RadioButton) &&
                    target.TryGetCurrentPattern(SelectionItemPattern.Pattern,out pattern) && Active(granted))
                    ((SelectionItemPattern)pattern).Select();
                else if (target.Current.IsKeyboardFocusable && Active(granted))
                    target.SetFocus();
                else return Json.Err("Dieses Element unterstützt keine Bedienung über Windows.");
                return Json.Ok();
            }
            catch (Exception) { return Json.Err("Fenster oder Eingabefeld ist nicht mehr verfügbar."); }
            finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
        }
    }
}
