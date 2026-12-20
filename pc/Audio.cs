using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FernSperre
{
    /// Volume, per-app volume, microphone mute and media keys. Runs in the agent (user session), because
    /// the per-app volumes belong to the logged-on user. Windows Core Audio, no extra driver.
    static class Audio
    {
        // ---------------- Core Audio COM interfaces (methods in vtable order, base interfaces written out)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct PROPVARIANT { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint count);
            [PreserveSig] int VolumeStepUp(ref Guid ctx);
            [PreserveSig] int VolumeStepDown(ref Guid ctx);
            [PreserveSig] int QueryHardwareSupport(out uint mask);
            [PreserveSig] int GetVolumeRange(out float min, out float max, out float inc);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
            [PreserveSig] int RegisterSessionNotification(IntPtr n);
            [PreserveSig] int UnregisterSessionNotification(IntPtr n);
            [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr n);
            [PreserveSig] int UnregisterDuckNotification(IntPtr n);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            // IAudioSessionControl
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid ctx);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid ctx);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid ctx);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
            // IAudioSessionControl2
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        const int ERender = 0, ECapture = 1, EConsole = 0, StateActive = 1, ClsctxAll = 23;
        static Guid IidEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        static Guid IidSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        static Guid NoCtx = Guid.Empty;

        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        static void Release(object o) { if (o != null && Marshal.IsComObject(o)) try { Marshal.ReleaseComObject(o); } catch { } }

        static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); }

        static string FriendlyName(IMMDevice d)
        {
            IPropertyStore ps = null;
            try
            {
                if (d.OpenPropertyStore(0, out ps) < 0) return null;
                var key = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
                PROPVARIANT v;
                if (ps.GetValue(ref key, out v) < 0) return null;
                string s = v.vt == 31 /*VT_LPWSTR*/ ? Marshal.PtrToStringUni(v.p) : null;
                PropVariantClear(ref v);
                return s;
            }
            catch { return null; }
            finally { Release(ps); }
        }

        static IAudioEndpointVolume EndpointVolume(IMMDevice d)
        {
            object o;
            Check(d.Activate(ref IidEndpointVolume, ClsctxAll, IntPtr.Zero, out o));
            return (IAudioEndpointVolume)o;
        }

        static List<IMMDevice> ActiveCapture(IMMDeviceEnumerator en)
        {
            var list = new List<IMMDevice>();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(ECapture, StateActive, out col) < 0) return list;
            int n;
            col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (col.Item(i, out d) >= 0) list.Add(d);
            }
            Release(col);
            return list;
        }

        // ---------------- app sessions on the default output, grouped by program
        class Group { public string Id, Name; public bool Active, System; public readonly List<ISimpleAudioVolume> Vols = new List<ISimpleAudioVolume>(); }

        static string IdOf(string key)
        {
            using (var h = System.Security.Cryptography.SHA256.Create())
                return Crypto.Hex(h.ComputeHash(Encoding.UTF8.GetBytes(key.ToLowerInvariant()))).Substring(0, 12);
        }

        static string ProgramName(uint pid)
        {
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    string desc = null;
                    try { desc = p.MainModule.FileVersionInfo.FileDescription; } catch { }
                    return string.IsNullOrWhiteSpace(desc) ? p.ProcessName : desc.Trim();
                }
            }
            catch { return null; }
        }

        static List<Group> Sessions(IMMDevice dev, List<object> keep)
        {
            var groups = new Dictionary<string, Group>();
            object o;
            Check(dev.Activate(ref IidSessionManager2, ClsctxAll, IntPtr.Zero, out o));
            keep.Add(o);
            var mgr = (IAudioSessionManager2)o;
            IAudioSessionEnumerator en;
            Check(mgr.GetSessionEnumerator(out en));
            keep.Add(en);
            int n;
            en.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                object so;
                if (en.GetSession(i, out so) < 0 || so == null) continue;
                keep.Add(so);
                var ctl = so as IAudioSessionControl2;
                var vol = so as ISimpleAudioVolume;
                if (ctl == null || vol == null) continue;
                int state;
                if (ctl.GetState(out state) < 0 || state == 2 /*expired*/) continue;
                bool sys = ctl.IsSystemSoundsSession() == 0;
                uint pid;
                ctl.GetProcessId(out pid);
                string name = sys ? "Systemklänge" : ProgramName(pid);
                if (name == null) continue; // process gone
                string key = sys ? "#system" : name;
                Group g;
                if (!groups.TryGetValue(key, out g)) groups[key] = g = new Group { Id = IdOf(key), Name = name, System = sys };
                g.Active |= state == 1;
                g.Vols.Add(vol);
            }
            return groups.Values.OrderBy(g => g.System ? 1 : 0).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // ---------------- answers for the phone
        public static Dictionary<string, object> State()
        {
            var keep = new List<object>();
            try
            {
                var en = Enumerator();
                keep.Add(en);
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(ERender, EConsole, out dev) < 0 || dev == null)
                    return Json.Ok("master", null, "apps", new List<object>(), "mic", MicState(en, keep), "playing", NowPlaying());
                keep.Add(dev);
                var ev = EndpointVolume(dev);
                keep.Add(ev);
                float lvl; bool mute;
                ev.GetMasterVolumeLevelScalar(out lvl);
                ev.GetMute(out mute);
                var apps = new List<object>();
                foreach (var g in Sessions(dev, keep))
                {
                    float v; bool m;
                    g.Vols[0].GetMasterVolume(out v);
                    g.Vols[0].GetMute(out m);
                    apps.Add(Json.Obj("id", g.Id, "name", g.Name, "vol", (int)Math.Round(v * 100), "mute", m, "active", g.Active));
                }
                return Json.Ok("master", Json.Obj("vol", (int)Math.Round(lvl * 100), "mute", mute, "name", FriendlyName(dev)),
                               "apps", apps, "mic", MicState(en, keep), "playing", NowPlaying());
            }
            catch (Exception ex) { return Json.Err("Lautstärke nicht lesbar: " + ex.Message); }
            finally { foreach (var o in keep) Release(o); }
        }

        /// null = no microphone
        static object MicState(IMMDeviceEnumerator en, List<object> keep)
        {
            var mics = ActiveCapture(en);
            keep.AddRange(mics);
            if (mics.Count == 0) return null;
            bool all = true;
            foreach (var d in mics)
            {
                var ev = EndpointVolume(d);
                keep.Add(ev);
                bool m;
                ev.GetMute(out m);
                all &= m;
            }
            return Json.Obj("mute", all, "count", mics.Count);
        }

        public static Dictionary<string, object> Set(string target, int? vol, bool? mute)
        {
            if (AgentOps.TestMode) return Json.Ok("msg", "Test: würde Lautstärke ändern");
            var keep = new List<object>();
            try
            {
                var en = Enumerator();
                keep.Add(en);
                if (target == "mic")
                {
                    // all microphones at once: "mic off" has to mean off, whichever one an app happens to use
                    var mics = ActiveCapture(en);
                    keep.AddRange(mics);
                    if (mics.Count == 0) return Json.Err("Kein Mikrofon gefunden.");
                    foreach (var d in mics)
                    {
                        var ev = EndpointVolume(d);
                        keep.Add(ev);
                        if (mute != null) Check(ev.SetMute(mute.Value, ref NoCtx));
                    }
                    return Json.Ok();
                }
                IMMDevice dev;
                Check(en.GetDefaultAudioEndpoint(ERender, EConsole, out dev));
                keep.Add(dev);
                if (target == "master")
                {
                    var ev = EndpointVolume(dev);
                    keep.Add(ev);
                    if (vol != null) Check(ev.SetMasterVolumeLevelScalar(vol.Value / 100f, ref NoCtx));
                    if (mute != null) Check(ev.SetMute(mute.Value, ref NoCtx));
                    return Json.Ok();
                }
                var g = Sessions(dev, keep).FirstOrDefault(x => x.Id == target);
                if (g == null) return Json.Err("Das Programm spielt keinen Ton mehr ab.");
                foreach (var v in g.Vols)
                {
                    if (vol != null) Check(v.SetMasterVolume(vol.Value / 100f, ref NoCtx));
                    if (mute != null) Check(v.SetMute(mute.Value, ref NoCtx));
                }
                return Json.Ok();
            }
            catch (Exception ex) { return Json.Err("Lautstärke nicht änderbar: " + ex.Message); }
            finally { foreach (var o in keep) Release(o); }
        }

        // ---------------- media keys (go to whatever player Windows sends them to)
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        public static Dictionary<string, object> Key(string key)
        {
            byte vk;
            switch (key)
            {
                case "play": vk = 0xB3; break;
                case "next": vk = 0xB0; break;
                case "prev": vk = 0xB1; break;
                case "stop": vk = 0xB2; break;
                default: return Json.Err("Ungültige Taste.");
            }
            if (AgentOps.TestMode) return Json.Ok("msg", "Test: Medientaste " + key);
            keybd_event(vk, 0, 1 /*EXTENDEDKEY*/, UIntPtr.Zero);
            keybd_event(vk, 0, 1 | 2 /*KEYUP*/, UIntPtr.Zero);
            Thread.Sleep(350); // so the answer already shows the new title
            return Json.Ok("playing", NowPlaying());
        }

        /// Windows has no simple general "now playing" for desktop programs; Spotify shows it in its window title.
        static string NowPlaying()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("Spotify"))
                    using (p)
                    {
                        string t = p.MainWindowTitle;
                        if (!string.IsNullOrEmpty(t) && t.Contains(" - ")) return t;
                    }
            }
            catch { }
            return null;
        }
    }
}
