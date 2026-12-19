using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FernSperre
{
    // AgentOps supplies only authorized requests in the interactive user's session.
    static partial class DesktopTools
    {
        public static Dictionary<string, object> Handle(Dictionary<string, object> req)
        {
            string action = req.Str("action");
            try
            {
                switch (action)
                {
                    case "metrics": return Metrics();
                    case "sensors": return Sensors();
                    case "updates": return Updates();
                    case "volumeUp": return Media(10);
                    case "volumeDown": return Media(9);
                    case "mute": return Media(8);
                    case "playPause": return Media(14);
                    case "next": return Media(11);
                    case "prev": return Media(12);
                    case "micMute": return MuteMicrophone();
                    case "slideNext": return Slide(true);
                    case "slidePrev": return Slide(false);
                    default: return Json.Err("Unbekannte Aktion.");
                }
            }
            catch (Exception)
            {
                return Json.Err("Windows konnte diese Aktion nicht ausführen.");
            }
        }

        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wParam,
            IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        // Only fixed WM_APPCOMMAND media commands, sent to the shell.
        static Dictionary<string, object> Media(int command)
        {
            if (AgentOps.TestMode) return Json.Ok("msg", "Test: Mediensteuerung");
            var shell = GetShellWindow();
            IntPtr result;
            if (shell == IntPtr.Zero || SendMessageTimeout(shell, 0x0319, shell,
                new IntPtr(command << 16), 2, 800, out result) == IntPtr.Zero)
                return Json.Err("Windows reagiert nicht auf den Medienbefehl.");
            return Json.Ok("msg", "Medienbefehl gesendet.");
        }

        static Dictionary<string, object> Slide(bool next)
        {
            if (AgentOps.TestMode) return Json.Ok("msg", "Test: Folienwechsel");
            try
            {
                dynamic app = Marshal.GetActiveObject("PowerPoint.Application");
                dynamic windows = app.SlideShowWindows;
                for (int i = 1; i <= (int)windows.Count; i++)
                {
                    dynamic window = windows.Item(i);
                    dynamic view = window.View;
                    int hwnd = (int)window.HWND;
                    if (hwnd == 0 || hwnd != unchecked((int)GetForegroundWindow().ToInt64())) continue;
                    if (next) view.Next();
                    else view.Previous();
                    return Json.Ok();
                }
            }
            catch (Exception) { }
            return Json.Err("Öffne eine PowerPoint-Bildschirmpräsentation im Vordergrund.");
        }

        // COM vtable order from mmdeviceapi.h and endpointvolume.h.
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, uint mask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            void RegisterControlChangeNotify(IntPtr client);
            void UnregisterControlChangeNotify(IntPtr client);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float level, IntPtr context);
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void GetMasterVolumeLevel(out float level);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            void GetChannelVolumeLevel(uint channel, out float level);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        static Dictionary<string, object> MuteMicrophone()
        {
            if (AgentOps.TestMode) return Json.Ok("msg", "Test: Standardmikrofon stummschalten");
            IDeviceEnumerator devices = null;
            IDevice endpoint = null;
            object instance = null;
            try
            {
                var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
                devices = (IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid));
                devices.GetDefaultAudioEndpoint(1, 0, out endpoint); // eCapture, eConsole
                var iid = typeof(IVolume).GUID;
                endpoint.Activate(ref iid, 1, IntPtr.Zero, out instance);
                var volume = (IVolume)instance;
                volume.SetMute(true, IntPtr.Zero);
                bool muted;
                volume.GetMute(out muted);
                if (muted) return Json.Ok("msg", "Standardmikrofon stummgeschaltet.");
            }
            catch (Exception) { }
            finally
            {
                if (instance != null) Marshal.ReleaseComObject(instance);
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (devices != null) Marshal.ReleaseComObject(devices);
            }
            return Json.Err("Das Standardmikrofon konnte nicht stummgeschaltet werden.");
        }
    }
}
