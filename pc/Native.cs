using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FernSperre
{
    static class Native
    {
        // ---------- kernel32 ----------
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint sid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint sid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr proc, uint flags, StringBuilder name, ref uint size);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")]
        public static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ProcessIdToSessionId(uint pid, out uint sid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool MoveFileEx(string from, string to, uint flags);

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        // ---------- advapi32 ----------
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr proc, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool LogonUser(string user, string domain, IntPtr password, int type, int provider, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcessAsUser(IntPtr token, string app, StringBuilder cmd, IntPtr pa, IntPtr ta,
            bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        public const uint TOKEN_QUERY = 0x0008, TOKEN_DUPLICATE = 0x0002, TOKEN_ADJUST_PRIVILEGES = 0x0020;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct TOKEN_PRIVILEGES { public uint Count; public long Luid; public uint Attributes; }
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES p, int len, IntPtr prev, IntPtr retLen);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        /// Switches on a privilege the process token already holds (e.g. SeShutdownPrivilege for SYSTEM).
        public static bool EnablePrivilege(string name)
        {
            IntPtr tok;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out tok)) return false;
            try
            {
                var tp = new TOKEN_PRIVILEGES { Count = 1, Attributes = 2 /*SE_PRIVILEGE_ENABLED*/ };
                if (!LookupPrivilegeValue(null, name, out tp.Luid)) return false;
                if (!AdjustTokenPrivileges(tok, false, ref tp, Marshal.SizeOf(typeof(TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero)) return false;
                return Marshal.GetLastWin32Error() == 0; // ERROR_NOT_ALL_ASSIGNED = 1300
            }
            finally { CloseHandle(tok); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        // ---------- wtsapi32 / userenv ----------
        [DllImport("wtsapi32.dll", SetLastError = true)]
        public static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSQuerySessionInformation(IntPtr server, uint sessionId, int infoClass, out IntPtr buf, out uint bytes);
        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr mem);
        [DllImport("userenv.dll", SetLastError = true)]
        public static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
        [DllImport("userenv.dll", SetLastError = true)]
        public static extern bool DestroyEnvironmentBlock(IntPtr env);

        // ---------- helpers ----------
        public static string ProcessImage(uint pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                uint n = (uint)sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        public static string ProcessUserSid(uint pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                IntPtr tok;
                if (!OpenProcessToken(h, TOKEN_QUERY | TOKEN_DUPLICATE, out tok)) return null;
                try { using (var id = new WindowsIdentity(tok)) return id.User == null ? null : id.User.Value; }
                finally { CloseHandle(tok); }
            }
            catch { return null; }
            finally { CloseHandle(h); }
        }

        public const string SystemSid = "S-1-5-18";

        /// The FernSperre service: SYSTEM, session 0, our installed exe.
        public static bool PipeServerIsOurService(SafePipeHandle p)
        {
            uint pid, sess;
            if (!GetNamedPipeServerProcessId(p, out pid) || !GetNamedPipeServerSessionId(p, out sess)) return false;
            if (sess != 0) return false; // user processes can never run in session 0
            // A normal (non-elevated) user may not open a SYSTEM process to read its path, so ask the
            // service manager which process runs the FernSperre service (only admins can change that service).
            uint svc = ServicePid(K.ServiceName);
            if (svc != 0) return pid == svc;
            return K.SamePath(ProcessImage(pid), K.InstallExe);
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string db, uint access);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr scm, string name, uint access);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool QueryServiceStatusEx(IntPtr svc, int level, byte[] buf, int size, out int needed);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr h);

        /// PID of a running service (0 if stopped or not queryable). Needs only SERVICE_QUERY_STATUS.
        public static uint ServicePid(string name)
        {
            IntPtr scm = OpenSCManager(null, null, 0x0001 /*SC_MANAGER_CONNECT*/);
            if (scm == IntPtr.Zero) return 0;
            try
            {
                IntPtr svc = OpenService(scm, name, 0x0004 /*SERVICE_QUERY_STATUS*/);
                if (svc == IntPtr.Zero) return 0;
                try
                {
                    var buf = new byte[36]; // SERVICE_STATUS_PROCESS
                    int need;
                    if (!QueryServiceStatusEx(svc, 0 /*SC_STATUS_PROCESS_INFO*/, buf, buf.Length, out need)) return 0;
                    if (BitConverter.ToUInt32(buf, 4) != 4 /*SERVICE_RUNNING*/) return 0;
                    return BitConverter.ToUInt32(buf, 28);
                }
                finally { CloseServiceHandle(svc); }
            }
            finally { CloseServiceHandle(scm); }
        }

        /// The logon UI hosting our credential provider: SYSTEM, LogonUI.exe.
        public static bool PipeServerIsLogonUI(SafePipeHandle p, uint session)
        {
            uint pid, sess;
            if (!GetNamedPipeServerProcessId(p, out pid) || !GetNamedPipeServerSessionId(p, out sess)) return false;
            if (sess != session) return false; // the LogonUI of exactly this session
            string img = ProcessImage(pid);
            string expect = Path.Combine(Environment.SystemDirectory, "LogonUI.exe");
            return K.SamePath(img, expect) && ProcessUserSid(pid) == SystemSid;
        }

        public static uint ConsoleSession() { return WTSGetActiveConsoleSessionId(); }

        /// true = locked, false = unlocked, null = nobody logged on / unknown
        public static bool? SessionLocked(uint sessionId)
        {
            if (sessionId == 0xFFFFFFFF) return null;
            IntPtr buf; uint bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, 25 /*WTSSessionInfoEx*/, out buf, out bytes)) return null;
            try
            {
                int level = Marshal.ReadInt32(buf, 0);
                if (level != 1) return null;
                // WTSINFOEXW: Level (4) + padding, the union starts at 8 (it holds LARGE_INTEGERs)
                int state = Marshal.ReadInt32(buf, 12);  // WTS_CONNECTSTATE_CLASS
                int flags = Marshal.ReadInt32(buf, 16);  // 0 = LOCK, 1 = UNLOCK
                if (state != 0 /*WTSActive*/ && state != 1 /*WTSConnected*/) return null;
                if (flags == 0) return true;
                if (flags == 1) return false;
                return null;
            }
            finally { WTSFreeMemory(buf); }
        }

        public static string SessionUserSid(uint sessionId)
        {
            IntPtr tok;
            if (!WTSQueryUserToken(sessionId, out tok)) return null;
            try { using (var id = new WindowsIdentity(tok)) return id.User.Value; }
            finally { CloseHandle(tok); }
        }

        /// The Microsoft account ("name@domain") the session user signed in with, or null for a local account.
        public static string SessionMsaName(uint sessionId)
        {
            IntPtr tok;
            if (!WTSQueryUserToken(sessionId, out tok)) return null;
            try { using (var id = new WindowsIdentity(tok)) return MsaName(id); }
            finally { CloseHandle(tok); }
        }

        /// A Microsoft-account logon carries the group SID S-1-11-96-… that resolves to MicrosoftAccount\mail.
        public static string MsaName(WindowsIdentity id)
        {
            if (id.Groups == null) return null;
            foreach (var g in id.Groups)
            {
                if (!g.Value.StartsWith("S-1-11-96-")) continue;
                try
                {
                    string n = g.Translate(typeof(NTAccount)).Value;
                    int i = n.IndexOf('\\');
                    n = i >= 0 ? n.Substring(i + 1) : n;
                    if (n.Contains("@")) return n;
                }
                catch { }
            }
            return null;
        }

        public static int StartInSession(uint sessionId, string exe, string args)
        {
            IntPtr tok;
            if (!WTSQueryUserToken(sessionId, out tok)) throw new Win32Exception();
            IntPtr env = IntPtr.Zero;
            try
            {
                CreateEnvironmentBlock(out env, tok, false);
                var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), lpDesktop = "winsta0\\default" };
                PROCESS_INFORMATION pi;
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                const uint CREATE_UNICODE_ENVIRONMENT = 0x400;
                if (!CreateProcessAsUser(tok, exe, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_UNICODE_ENVIRONMENT,
                        env, Path.GetDirectoryName(exe), ref si, out pi))
                    throw new Win32Exception();
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return pi.dwProcessId;
            }
            finally
            {
                if (env != IntPtr.Zero) DestroyEnvironmentBlock(env);
                CloseHandle(tok);
            }
        }

        /// Checks a password; returns the account SID or null.
        public static string CheckLogon(string user, string domain, string password, out int error)
        {
            error = 0;
            IntPtr pw = Marshal.StringToHGlobalUni(password);
            try
            {
                IntPtr tok;
                if (!LogonUser(user, domain, pw, 2 /*INTERACTIVE*/, 0, out tok))
                {
                    error = Marshal.GetLastWin32Error();
                    return null;
                }
                try { using (var id = new WindowsIdentity(tok)) return id.User.Value; }
                finally { CloseHandle(tok); }
            }
            finally { Marshal.ZeroFreeGlobalAllocUnicode(pw); }
        }

        public static bool IsElevatedAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// Length-prefixed UTF-8 JSON messages over a pipe.
    static class Msg
    {
        public const int Max = 4 * 1024 * 1024;

        public static void Write(Stream s, string json)
        {
            var b = Encoding.UTF8.GetBytes(json);
            var buf = new byte[4 + b.Length];
            BitConverter.GetBytes(b.Length).CopyTo(buf, 0);
            Buffer.BlockCopy(b, 0, buf, 4, b.Length);
            s.Write(buf, 0, buf.Length);
            s.Flush();
        }

        /// Returns null on end of stream or timeout.
        public static string Read(Stream s, int timeoutMs)
        {
            var head = ReadExact(s, 4, timeoutMs);
            if (head == null) return null;
            int len = BitConverter.ToInt32(head, 0);
            if (len < 0 || len > Max) throw new IOException("Nachricht zu groß");
            var body = ReadExact(s, len, timeoutMs);
            return body == null ? null : Encoding.UTF8.GetString(body);
        }

        public static byte[] ReadExact(Stream s, int n, int timeoutMs)
        {
            var b = new byte[n];
            int o = 0;
            while (o < n)
            {
                int r;
                if (timeoutMs > 0)
                {
                    var t = s.ReadAsync(b, o, n - o);
                    if (!t.Wait(timeoutMs)) return null;
                    r = t.Result;
                }
                else r = s.Read(b, o, n - o);
                if (r <= 0) return null;
                o += r;
            }
            return b;
        }
    }
}
