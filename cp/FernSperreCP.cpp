// FernSperre credential provider.
// Lives inside LogonUI.exe (SYSTEM) and shows nothing on its own. On the lock/sign-in screen it opens a
// pipe that only SYSTEM may connect to. When the FernSperre service sends the stored credentials, and
// this LogonUI's own session really is locked for that same account, it asks LogonUI to submit them once.
//
// Windows 10 and later normally show the lock screen as CPUS_LOGON (the logon and unlock scenarios were
// merged); CPUS_UNLOCK_WORKSTATION is only used when fast user switching is turned off. Both are handled.
// UAC/CredUI, change-password and PLAP are never served.
//
// Diagnostics (steps and status codes, never names or passwords) go to the Application event log,
// source "FernSperre", so a failed unlock can be traced without admin rights.

// Windows 10 API level: needed for the V2 interfaces (ICredentialProviderCredential2, ...SetUserArray)
#undef _WIN32_WINNT
#undef NTDDI_VERSION
#define _WIN32_WINNT 0x0A00
#define NTDDI_VERSION 0x0A000000

#include <windows.h>
#include <unknwn.h>
#include <credentialprovider.h>
#include <ntsecapi.h>
#include <sddl.h>
#include <wincred.h>
#include <wtsapi32.h>

static const CLSID CLSID_FernSperre = {0x37b19a62, 0x3f27, 0x4670, {0x9a, 0xeb, 0x49, 0x96, 0x71, 0xd1, 0xe7, 0xe0}};
// One pipe per session ("FernSperre.CP.<session>"): with several users signed in, every LogonUI has its
// own and the service talks only to the one of the console session.
static const wchar_t* PIPE_PREFIX = L"\\\\.\\pipe\\FernSperre.CP.";
#ifdef FS_TEST
static const wchar_t* PIPE_SDDL = L"D:P(A;;GA;;;SY)(A;;GA;;;OW)";
#else
static const wchar_t* PIPE_SDDL = L"D:P(A;;GA;;;SY)";
#endif

// private status codes sent back to the service
static const DWORD STATUS_FS_TIMEOUT = 0xE0000001;    // LogonUI did not pick the credential up in time
static const DWORD STATUS_FS_SERIALIZE = 0xE0000002;  // building the logon package failed
static const DWORD STATUS_FS_NOT_LOCKED = 0xE0000003; // this LogonUI's session is not a locked user session
static const DWORD STATUS_FS_WRONG_USER = 0xE0000004; // the locked account is not the stored one
static const DWORD STATUS_FS_NOT_READY = 0xE0000005;  // LogonUI has not connected its events yet

static const DWORD RESULT_WAIT_MS = 15000;

static LONG g_refs = 0;
static HINSTANCE g_inst = nullptr;

static void DllAddRef() { InterlockedIncrement(&g_refs); }
static void DllRelease() { InterlockedDecrement(&g_refs); }

// After CancelIo the I/O may still complete into its buffer: always wait for it before the buffer goes away.
static void CancelAndWait(HANDLE h, OVERLAPPED* ov)
{
    DWORD x;
    CancelIo(h);
    GetOverlappedResult(h, ov, &x, TRUE);
}

// ---------------------------------------------------------------- diagnostics
static void Diag(WORD type, DWORD id, const wchar_t* text, bool withCode = false, DWORD code = 0)
{
#ifdef FS_TEST
    (void)type; (void)id; (void)text; (void)withCode; (void)code;
#else
    wchar_t buf[256];
    int n = 0;
    for (const wchar_t* s = text; *s && n < 200; s++) buf[n++] = *s;
    if (withCode)
    {
        static const wchar_t hex[] = L"0123456789ABCDEF";
        for (const wchar_t* s = L" (0x"; *s; s++) buf[n++] = *s;
        for (int i = 7; i >= 0; i--) buf[n++] = hex[(code >> (i * 4)) & 0xF];
        buf[n++] = L')';
    }
    buf[n] = 0;
    HANDLE h = RegisterEventSourceW(nullptr, L"FernSperre");
    if (h)
    {
        LPCWSTR s[1] = {buf};
        ReportEventW(h, type, 0, id, nullptr, 1, 0, s, nullptr);
        DeregisterEventSource(h);
    }
#endif
}

static HRESULT DupString(const wchar_t* s, wchar_t** out)
{
    size_t n = (lstrlenW(s) + 1) * sizeof(wchar_t);
    *out = (wchar_t*)CoTaskMemAlloc(n);
    if (!*out) return E_OUTOFMEMORY;
    CopyMemory(*out, s, n);
    return S_OK;
}

static void WipeFree(wchar_t*& p)
{
    if (p)
    {
        SecureZeroMemory(p, lstrlenW(p) * sizeof(wchar_t));
        HeapFree(GetProcessHeap(), 0, p);
        p = nullptr;
    }
}

static wchar_t* HeapStrFromBytes(const BYTE* b, DWORD len)
{
    wchar_t* s = (wchar_t*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, len + sizeof(wchar_t));
    if (s) CopyMemory(s, b, len);
    return s;
}

// ---------------------------------------------------------------- session checks (inside LogonUI)
// 1 = locked user session, 0 = not locked / nobody signed in, -1 = could not tell
static int OwnSessionLocked()
{
#ifdef FS_TEST
    return 1;
#else
    DWORD sess = 0;
    if (!ProcessIdToSessionId(GetCurrentProcessId(), &sess)) return -1;
    WTSINFOEXW* info = nullptr;
    DWORD n = 0;
    if (!WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, sess, WTSSessionInfoEx, (LPWSTR*)&info, &n) || !info) return -1;
    int r = -1;
    if (info->Level == 1)
    {
        LONG f = info->Data.WTSInfoExLevel1.SessionFlags;
        if (f == WTS_SESSIONSTATE_LOCK) r = 1;
        else if (f == WTS_SESSIONSTATE_UNLOCK) r = 0;
        if (info->Data.WTSInfoExLevel1.UserName[0] == 0) r = 0; // nobody signed in here (boot / sign-out screen)
    }
    WTSFreeMemory(info);
    return r;
#endif
}

// 1 = this session belongs to the account with that SID, 0 = it does not, -1 = could not tell
static int OwnSessionUserIs(const wchar_t* sidStr)
{
#ifdef FS_TEST
    (void)sidStr;
    return 1;
#else
    PSID want = nullptr;
    if (!ConvertStringSidToSidW(sidStr, &want)) return 0; // malformed: refuse
    int r = -1;
    DWORD sess = 0;
    HANDLE tok = nullptr;
    if (ProcessIdToSessionId(GetCurrentProcessId(), &sess) && WTSQueryUserToken(sess, &tok))
    {
        BYTE buf[256];
        DWORD n = 0;
        if (GetTokenInformation(tok, TokenUser, buf, sizeof(buf), &n))
            r = EqualSid(((TOKEN_USER*)buf)->User.Sid, want) ? 1 : 0;
        CloseHandle(tok);
    }
    LocalFree(want);
    return r;
#endif
}

// ---------------------------------------------------------------- KERB packing (as in the Windows SDK samples)
static void InitUS(PWSTR s, UNICODE_STRING* u)
{
    USHORT n = (USHORT)(lstrlenW(s) * sizeof(wchar_t));
    u->Length = n;
    u->MaximumLength = n;
    u->Buffer = s;
}

static HRESULT PackLogon(KERB_LOGON_SUBMIT_TYPE type, PWSTR domain, PWSTR user, PWSTR pass, BYTE** out, DWORD* cbOut)
{
    KERB_INTERACTIVE_UNLOCK_LOGON in;
    ZeroMemory(&in, sizeof(in));
    in.Logon.MessageType = type;
    InitUS(domain, &in.Logon.LogonDomainName);
    InitUS(user, &in.Logon.UserName);
    InitUS(pass, &in.Logon.Password);

    DWORD cb = sizeof(in) + in.Logon.LogonDomainName.Length + in.Logon.UserName.Length + in.Logon.Password.Length;
    auto* o = (KERB_INTERACTIVE_UNLOCK_LOGON*)CoTaskMemAlloc(cb);
    if (!o) return E_OUTOFMEMORY;
    ZeroMemory(o, cb);
    o->Logon.MessageType = in.Logon.MessageType;
    BYTE* p = (BYTE*)o + sizeof(*o);
    UNICODE_STRING* src[3] = {&in.Logon.LogonDomainName, &in.Logon.UserName, &in.Logon.Password};
    UNICODE_STRING* dst[3] = {&o->Logon.LogonDomainName, &o->Logon.UserName, &o->Logon.Password};
    for (int i = 0; i < 3; i++)
    {
        dst[i]->Length = src[i]->Length;
        dst[i]->MaximumLength = src[i]->Length;
        if (src[i]->Length) CopyMemory(p, src[i]->Buffer, src[i]->Length);
        dst[i]->Buffer = (PWSTR)(p - (BYTE*)o); // relative offset
        p += src[i]->Length;
    }
    *out = (BYTE*)o;
    *cbOut = cb;
    return S_OK;
}

static HRESULT NegotiatePackage(ULONG* pkg)
{
    HANDLE lsa;
    if (LsaConnectUntrusted(&lsa) != 0) return E_FAIL;
    char name[] = "Negotiate";
    LSA_STRING ls;
    ls.Buffer = name;
    ls.Length = (USHORT)(sizeof(name) - 1);
    ls.MaximumLength = (USHORT)sizeof(name);
    ULONG id;
    NTSTATUS st = LsaLookupAuthenticationPackage(lsa, &ls, &id);
    LsaDeregisterLogonProcess(lsa);
    if (st != 0) return E_FAIL;
    *pkg = id;
    return S_OK;
}

// ---------------------------------------------------------------- provider
class Provider;

class Credential final : public ICredentialProviderCredential2
{
    LONG ref = 1;
    Provider* prov;

public:
    explicit Credential(Provider* p);
    virtual ~Credential();

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == __uuidof(ICredentialProviderCredential) || riid == __uuidof(ICredentialProviderCredential2))
        {
            *ppv = static_cast<ICredentialProviderCredential2*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&ref);
        if (!r) delete this;
        return r;
    }

    IFACEMETHODIMP Advise(ICredentialProviderCredentialEvents*) override { return S_OK; }
    IFACEMETHODIMP UnAdvise() override { return S_OK; }
    IFACEMETHODIMP SetSelected(BOOL* autoLogon) override;
    IFACEMETHODIMP SetDeselected() override { return S_OK; }
    IFACEMETHODIMP GetFieldState(DWORD id, CREDENTIAL_PROVIDER_FIELD_STATE* s, CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* is) override
    {
        if (id != 0 || !s || !is) return E_INVALIDARG;
        *s = CPFS_DISPLAY_IN_BOTH;
        *is = CPFIS_NONE;
        return S_OK;
    }
    IFACEMETHODIMP GetStringValue(DWORD id, LPWSTR* v) override
    {
        if (id != 0 || !v) return E_INVALIDARG;
        return DupString(L"FernSperre - Entsperren per Handy", v);
    }
    IFACEMETHODIMP GetBitmapValue(DWORD, HBITMAP*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetCheckboxValue(DWORD, BOOL*, LPWSTR*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetSubmitButtonValue(DWORD, DWORD*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueCount(DWORD, DWORD*, DWORD*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueAt(DWORD, DWORD, LPWSTR*) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetStringValue(DWORD, LPCWSTR) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetCheckboxValue(DWORD, BOOL) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetComboBoxSelectedValue(DWORD, DWORD) override { return E_NOTIMPL; }
    IFACEMETHODIMP CommandLinkClicked(DWORD) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* r, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* cs,
                                    LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon) override;
    IFACEMETHODIMP ReportResult(NTSTATUS st, NTSTATUS sub, LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon) override;
    // ties the credential to the locked account's own tile
    IFACEMETHODIMP GetUserSid(LPWSTR* sid) override;
};

class Provider final : public ICredentialProvider, public ICredentialProviderSetUserArray
{
    LONG ref = 1;
    CRITICAL_SECTION cs;
    ICredentialProviderEvents* events = nullptr;
    UINT_PTR ctx = 0;
    CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus = CPUS_INVALID;
    HANDLE thread = nullptr, stopEv = nullptr, resultEv = nullptr;
    DWORD threadId = 0;
    volatile LONG result = 0;
    // pending credentials (heap, wiped after use)
    wchar_t *dom = nullptr, *usr = nullptr, *pwd = nullptr;
    wchar_t* usid = nullptr; // SID of the locked account (not secret)
    bool pending = false;

public:
    Provider()
    {
        InitializeCriticalSection(&cs);
        stopEv = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        resultEv = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        DllAddRef();
    }
    virtual ~Provider()
    {
        StopThread();
        ClearPending();
        WipeFree(usid);
        if (events) events->Release();
        CloseHandle(stopEv);
        CloseHandle(resultEv);
        DeleteCriticalSection(&cs);
        DllRelease();
    }

    // The pipe thread holds its own reference to this object (and to the DLL), so the object can never be
    // freed under a running thread. Freeing it too early crashed LogonUI. UnAdvise asks the thread to stop.
    void StopThread()
    {
        if (thread)
        {
            SetEvent(stopEv);
            if (GetCurrentThreadId() != threadId) WaitForSingleObject(thread, INFINITE); // every wait in it is bounded
            CloseHandle(thread);
            thread = nullptr;
        }
    }

    // called on LogonUI's thread (SetUsageScenario / Advise)
    void StartThread()
    {
        if (thread)
        {
            if (WaitForSingleObject(thread, 0) != WAIT_OBJECT_0)
            {
                if (WaitForSingleObject(stopEv, 0) != WAIT_OBJECT_0) return; // running and serving: nothing to do
                WaitForSingleObject(thread, INFINITE); // stopping after UnAdvise: let it finish, then start afresh
            }
            CloseHandle(thread);
            thread = nullptr;
        }
        ResetEvent(stopEv);
        AddRef(); // released by the thread when it ends
        thread = CreateThread(nullptr, 0, PipeThreadStatic, this, 0, &threadId);
        if (!thread) { threadId = 0; Release(); }
    }

    void ClearPending()
    {
        EnterCriticalSection(&cs);
        WipeFree(dom);
        WipeFree(usr);
        WipeFree(pwd);
        pending = false;
        LeaveCriticalSection(&cs);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == __uuidof(ICredentialProvider))
            *ppv = static_cast<ICredentialProvider*>(this);
        else if (riid == __uuidof(ICredentialProviderSetUserArray))
            *ppv = static_cast<ICredentialProviderSetUserArray*>(this);
        else
        {
            *ppv = nullptr;
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&ref);
        if (!r) delete this;
        return r;
    }

    // the account comes from the locked session itself, so the user list is not needed
    IFACEMETHODIMP SetUserArray(ICredentialProviderUserArray*) override { return S_OK; }

    IFACEMETHODIMP SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO s, DWORD) override
    {
        if (s != CPUS_LOGON && s != CPUS_UNLOCK_WORKSTATION) return E_NOTIMPL; // never UAC, CredUI, change password, PLAP
        EnterCriticalSection(&cs);
        cpus = s;
        LeaveCriticalSection(&cs);
        StartThread();
        return S_OK;
    }
    IFACEMETHODIMP SetSerialization(const CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION*) override { return E_NOTIMPL; }
    IFACEMETHODIMP Advise(ICredentialProviderEvents* e, UINT_PTR c) override
    {
        EnterCriticalSection(&cs);
        if (events) events->Release();
        events = e;
        if (events) events->AddRef();
        ctx = c;
        bool scn = cpus != CPUS_INVALID;
        LeaveCriticalSection(&cs);
        if (scn) StartThread(); // after an earlier UnAdvise
        return S_OK;
    }
    IFACEMETHODIMP UnAdvise() override
    {
        EnterCriticalSection(&cs);
        if (events) events->Release();
        events = nullptr;
        ctx = 0;
        LeaveCriticalSection(&cs);
        SetEvent(stopEv); // without events nothing can be submitted: close the pipe, the thread lets go of us
        return S_OK;
    }
    IFACEMETHODIMP GetFieldDescriptorCount(DWORD* n) override
    {
        *n = 1;
        return S_OK;
    }
    IFACEMETHODIMP GetFieldDescriptorAt(DWORD i, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** d) override
    {
        if (i != 0 || !d) return E_INVALIDARG;
        auto* fd = (CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR*)CoTaskMemAlloc(sizeof(CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR));
        if (!fd) return E_OUTOFMEMORY;
        ZeroMemory(fd, sizeof(*fd));
        fd->dwFieldID = 0;
        fd->cpft = CPFT_LARGE_TEXT;
        HRESULT hr = DupString(L"FernSperre", &fd->pszLabel);
        if (FAILED(hr)) { CoTaskMemFree(fd); return hr; }
        *d = fd;
        return S_OK;
    }
    IFACEMETHODIMP GetCredentialCount(DWORD* count, DWORD* def, BOOL* autoLogon) override
    {
        EnterCriticalSection(&cs);
        bool p = pending && cpus != CPUS_INVALID;
        LeaveCriticalSection(&cs);
        if (p)
        {
            *count = 1;
            *def = 0;
            *autoLogon = TRUE;
        }
        else
        {
            *count = 0;
            *def = CREDENTIAL_PROVIDER_NO_DEFAULT;
            *autoLogon = FALSE;
        }
        return S_OK;
    }
    IFACEMETHODIMP GetCredentialAt(DWORD i, ICredentialProviderCredential** c) override
    {
        EnterCriticalSection(&cs);
        bool p = pending;
        LeaveCriticalSection(&cs);
        if (i != 0 || !c || !p) return E_INVALIDARG;
        *c = new Credential(this);
        return S_OK;
    }

    bool HasPending()
    {
        EnterCriticalSection(&cs);
        bool p = pending;
        LeaveCriticalSection(&cs);
        return p;
    }

    HRESULT CopyUserSid(LPWSTR* out)
    {
        EnterCriticalSection(&cs);
        HRESULT hr = usid ? DupString(usid, out) : S_FALSE;
        LeaveCriticalSection(&cs);
        return hr;
    }

    // Builds the serialization once; credentials are wiped afterwards. *attempted tells whether there was
    // anything to submit at all (a second call after the first must not overwrite the real result).
    HRESULT Serialize(CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* out, bool* attempted)
    {
        EnterCriticalSection(&cs);
        HRESULT hr = E_FAIL;
        *attempted = pending && dom && usr && pwd;
        if (*attempted)
        {
            // protect the password the way LogonUI's own provider does
            wchar_t* prot = nullptr;
            DWORD cch = 0;
            CRED_PROTECTION_TYPE type;
            wchar_t* usePwd = pwd;
            if (CredIsProtectedW(pwd, &type) && type == CredUnprotected)
            {
                CredProtectW(FALSE, pwd, lstrlenW(pwd) + 1, nullptr, &cch, &type);
                if (GetLastError() == ERROR_INSUFFICIENT_BUFFER && cch)
                {
                    prot = (wchar_t*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, cch * sizeof(wchar_t));
                    if (prot && CredProtectW(FALSE, pwd, lstrlenW(pwd) + 1, prot, &cch, &type)) usePwd = prot;
                }
            }
            // unlock scenario: WorkstationUnlock; merged logon/lock screen (Windows 10+): InteractiveLogon,
            // which Windows turns into an unlock because the account's session is already there
            KERB_LOGON_SUBMIT_TYPE kt = cpus == CPUS_UNLOCK_WORKSTATION ? KerbWorkstationUnlockLogon : KerbInteractiveLogon;
            ULONG pkg;
            hr = NegotiatePackage(&pkg);
            if (SUCCEEDED(hr))
            {
                hr = PackLogon(kt, dom, usr, usePwd, &out->rgbSerialization, &out->cbSerialization);
                if (SUCCEEDED(hr))
                {
                    out->ulAuthenticationPackage = pkg;
                    out->clsidCredentialProvider = CLSID_FernSperre;
                }
            }
            if (prot) WipeFree(prot);
        }
        LeaveCriticalSection(&cs);
        ClearPending();
        if (!*attempted) return E_UNEXPECTED;
        if (SUCCEEDED(hr)) Diag(EVENTLOG_INFORMATION_TYPE, 4, L"Sperrbildschirm hat die Anmeldung abgeholt und an Windows übergeben.");
        else Diag(EVENTLOG_WARNING_TYPE, 4, L"Anmeldung konnte nicht zusammengestellt werden.", true, (DWORD)hr);
        return hr;
    }

    void OnResult(NTSTATUS st)
    {
        InterlockedExchange(&result, (LONG)st);
        SetEvent(resultEv);
    }

    static DWORD WINAPI PipeThreadStatic(LPVOID p)
    {
        // keep the DLL loaded until this thread has really left its code
        HMODULE self = nullptr;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, (LPCWSTR)&PipeThreadStatic, &self);
        DWORD r = ((Provider*)p)->PipeThread();
        ((Provider*)p)->Release();
        if (self) FreeLibraryAndExitThread(self, r);
        return r;
    }

    static bool ReadExact(HANDLE h, OVERLAPPED* ov, HANDLE stop, BYTE* buf, DWORD n)
    {
        DWORD got = 0;
        while (got < n)
        {
            DWORD r = 0;
            ResetEvent(ov->hEvent);
            if (!ReadFile(h, buf + got, n - got, &r, ov))
            {
                if (GetLastError() != ERROR_IO_PENDING) return false;
                HANDLE w[2] = {ov->hEvent, stop};
                DWORD wr = WaitForMultipleObjects(2, w, FALSE, 5000);
                if (wr != WAIT_OBJECT_0) { CancelAndWait(h, ov); return false; }
                if (!GetOverlappedResult(h, ov, &r, FALSE)) return false;
            }
            if (r == 0) return false;
            got += r;
        }
        return true;
    }

    static void WriteStatus(HANDLE h, OVERLAPPED* ov, HANDLE stop, DWORD st)
    {
        DWORD written = 0;
        ResetEvent(ov->hEvent);
        if (!WriteFile(h, &st, 4, &written, ov))
        {
            if (GetLastError() != ERROR_IO_PENDING) return;
            HANDLE w[2] = {ov->hEvent, stop};
            if (WaitForMultipleObjects(2, w, FALSE, 3000) == WAIT_OBJECT_0) GetOverlappedResult(h, ov, &written, FALSE);
            else { CancelAndWait(h, ov); return; }
        }
        // DisconnectNamedPipe discards unread data, so wait until the service has read the answer and closed
        // its end (the read then fails with ERROR_BROKEN_PIPE). Unlike FlushFileBuffers this wait is bounded.
        BYTE dummy;
        DWORD got = 0;
        ResetEvent(ov->hEvent);
        if (!ReadFile(h, &dummy, 1, &got, ov) && GetLastError() == ERROR_IO_PENDING)
        {
            HANDLE w[2] = {ov->hEvent, stop};
            if (WaitForMultipleObjects(2, w, FALSE, 3000) != WAIT_OBJECT_0) CancelAndWait(h, ov);
            else GetOverlappedResult(h, ov, &got, FALSE);
        }
    }

    static bool ClientIsSystem(HANDLE pipe)
    {
        ULONG pid = 0;
        if (!GetNamedPipeClientProcessId(pipe, &pid)) return false;
        HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
        if (!proc) return false;
        bool ok = false;
        HANDLE tok;
        if (OpenProcessToken(proc, TOKEN_QUERY, &tok))
        {
            BYTE buf[256];
            DWORD n;
            if (GetTokenInformation(tok, TokenUser, buf, sizeof(buf), &n))
            {
#ifdef FS_TEST
                ok = true;
#else
                ok = IsWellKnownSid(((TOKEN_USER*)buf)->User.Sid, WinLocalSystemSid) != FALSE;
#endif
            }
            CloseHandle(tok);
        }
        CloseHandle(proc);
        return ok;
    }

    DWORD PipeThread()
    {
        EnterCriticalSection(&cs);
        bool unlockScn = cpus == CPUS_UNLOCK_WORKSTATION;
        LeaveCriticalSection(&cs);
        if (OwnSessionLocked() != 0) // not on the boot / sign-out screen
            Diag(EVENTLOG_INFORMATION_TYPE, 1, unlockScn ? L"Anmeldebaustein im Sperrbildschirm bereit (Szenario Entsperren)."
                                                         : L"Anmeldebaustein im Sperrbildschirm bereit (Szenario Anmeldung).");

        wchar_t pipeName[64];
        {
            DWORD sess = 0;
            if (!ProcessIdToSessionId(GetCurrentProcessId(), &sess))
            {
                Diag(EVENTLOG_ERROR_TYPE, 2, L"Sitzung des Sperrbildschirms unbekannt.", true, GetLastError());
                return 1;
            }
            wchar_t num[12];
            int n = 0;
            do { num[n++] = (wchar_t)(L'0' + sess % 10); sess /= 10; } while (sess && n < 11);
            int o = 0;
            for (const wchar_t* s = PIPE_PREFIX; *s; s++) pipeName[o++] = *s;
            while (n) pipeName[o++] = num[--n];
            pipeName[o] = 0;
        }

        PSECURITY_DESCRIPTOR sd = nullptr;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(PIPE_SDDL, SDDL_REVISION_1, &sd, nullptr))
        {
            Diag(EVENTLOG_ERROR_TYPE, 2, L"Schutz der Leitung konnte nicht angelegt werden.", true, GetLastError());
            return 1;
        }
        SECURITY_ATTRIBUTES sa = {sizeof(sa), sd, FALSE};
        HANDLE ev = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        DWORD lastErr = 0;

        while (WaitForSingleObject(stopEv, 0) != WAIT_OBJECT_0)
        {
            // FIRST_PIPE_INSTANCE: if anybody else already owns the name we refuse to join it
            HANDLE h = CreateNamedPipeW(pipeName, PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED | FILE_FLAG_FIRST_PIPE_INSTANCE,
                                        PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS,
                                        1, 4096, 4096, 0, &sa);
            if (h == INVALID_HANDLE_VALUE)
            {
                DWORD e = GetLastError();
                if (e != lastErr) Diag(EVENTLOG_WARNING_TYPE, 2, L"Leitung konnte nicht geöffnet werden.", true, e);
                lastErr = e;
                if (WaitForSingleObject(stopEv, 1000) == WAIT_OBJECT_0) break;
                continue;
            }
            lastErr = 0;
            OVERLAPPED ov;
            ZeroMemory(&ov, sizeof(ov));
            ov.hEvent = ev;
            ResetEvent(ev);
            bool connected = ConnectNamedPipe(h, &ov) != FALSE;
            if (!connected)
            {
                DWORD e = GetLastError();
                if (e == ERROR_PIPE_CONNECTED) connected = true;
                else if (e == ERROR_IO_PENDING)
                {
                    HANDLE w[2] = {ev, stopEv};
                    if (WaitForMultipleObjects(2, w, FALSE, INFINITE) == WAIT_OBJECT_0)
                    {
                        DWORD dummy;
                        connected = GetOverlappedResult(h, &ov, &dummy, FALSE) != FALSE;
                    }
                    else CancelAndWait(h, &ov);
                }
            }
            if (connected && ClientIsSystem(h)) HandleClient(h, &ov);
            DisconnectNamedPipe(h);
            CloseHandle(h);
        }
        CloseHandle(ev);
        LocalFree(sd);
        return 0;
    }

    void HandleClient(HANDLE h, OVERLAPPED* ov)
    {
        BYTE magic[4];
        if (!ReadExact(h, ov, stopEv, magic, 4) || memcmp(magic, "FSU2", 4) != 0) return;
        // domain, user, password, SID of the account
        wchar_t* parts[4] = {nullptr, nullptr, nullptr, nullptr};
        bool ok = true;
        for (int i = 0; i < 4 && ok; i++)
        {
            DWORD len;
            if (!ReadExact(h, ov, stopEv, (BYTE*)&len, 4) || len > 1024 || (len % 2) != 0) { ok = false; break; }
            BYTE* b = (BYTE*)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, len + 2);
            if (!b) { ok = false; break; }
            if (len && !ReadExact(h, ov, stopEv, b, len)) { SecureZeroMemory(b, len); HeapFree(GetProcessHeap(), 0, b); ok = false; break; }
            parts[i] = HeapStrFromBytes(b, len);
            SecureZeroMemory(b, len);
            HeapFree(GetProcessHeap(), 0, b);
            if (!parts[i]) ok = false;
        }
        if (!ok || !parts[1] || !parts[2] || !parts[3] || !parts[1][0] || !parts[3][0])
        {
            for (auto& p : parts) WipeFree(p);
            return;
        }

        // second line of defence (the service checked the same from outside)
        DWORD refuse = 0;
        int locked = OwnSessionLocked();
        if (locked == 0) refuse = STATUS_FS_NOT_LOCKED;
        else if (OwnSessionUserIs(parts[3]) == 0) refuse = STATUS_FS_WRONG_USER;

        ICredentialProviderEvents* e = nullptr;
        UINT_PTR c = 0;
        if (!refuse)
        {
            ResetEvent(resultEv);
            InterlockedExchange(&result, (LONG)STATUS_FS_TIMEOUT);
            EnterCriticalSection(&cs);
            WipeFree(dom); WipeFree(usr); WipeFree(pwd); WipeFree(usid);
            dom = parts[0]; usr = parts[1]; pwd = parts[2]; usid = parts[3];
            for (auto& p : parts) p = nullptr;
            pending = true;
            e = events;
            if (e) e->AddRef();
            c = ctx;
            LeaveCriticalSection(&cs);
            if (!e)
            {
                ClearPending();
                refuse = STATUS_FS_NOT_READY;
            }
        }
        for (auto& p : parts) WipeFree(p);
        if (refuse)
        {
            Diag(EVENTLOG_WARNING_TYPE, 3, L"Entsperr-Auftrag abgelehnt.", true, refuse);
            WriteStatus(h, ov, stopEv, refuse);
            return;
        }

        Diag(EVENTLOG_INFORMATION_TYPE, 3, L"Entsperr-Auftrag erhalten, Sperrbildschirm wird benachrichtigt.");
        e->CredentialsChanged(c); // LogonUI re-enumerates, sees autoLogon, calls GetSerialization
        e->Release();

        HANDLE w[2] = {resultEv, stopEv};
        WaitForMultipleObjects(2, w, FALSE, RESULT_WAIT_MS);
        bool leftOver = HasPending();
        ClearPending(); // never keep the password around longer than this one attempt
        if (leftOver)
        {
            // LogonUI never picked it up: let it enumerate again so the (now empty) tile disappears
            EnterCriticalSection(&cs);
            ICredentialProviderEvents* e2 = events;
            if (e2) e2->AddRef();
            UINT_PTR c2 = ctx;
            LeaveCriticalSection(&cs);
            if (e2) { e2->CredentialsChanged(c2); e2->Release(); }
        }

        DWORD st = (DWORD)result;
        Diag(st == 0 ? EVENTLOG_INFORMATION_TYPE : EVENTLOG_WARNING_TYPE, 5, L"Ergebnis der Anmeldung", true, st);
        WriteStatus(h, ov, stopEv, st);
    }
};

Credential::Credential(Provider* p) : prov(p)
{
    prov->AddRef();
    DllAddRef();
}
Credential::~Credential()
{
    prov->Release();
    DllRelease();
}

IFACEMETHODIMP Credential::SetSelected(BOOL* autoLogon)
{
    *autoLogon = prov->HasPending() ? TRUE : FALSE;
    return S_OK;
}

IFACEMETHODIMP Credential::GetUserSid(LPWSTR* sid)
{
    if (!sid) return E_INVALIDARG;
    *sid = nullptr;
    return prov->CopyUserSid(sid);
}

IFACEMETHODIMP Credential::GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* r, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* cs,
                                            LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon)
{
    if (text) *text = nullptr;
    if (icon) *icon = CPSI_NONE;
    ZeroMemory(cs, sizeof(*cs));
    bool attempted = false;
    HRESULT hr = prov->Serialize(cs, &attempted);
    if (SUCCEEDED(hr))
    {
        *r = CPGSR_RETURN_CREDENTIAL_FINISHED;
        return S_OK;
    }
    *r = CPGSR_NO_CREDENTIAL_NOT_FINISHED;
    if (attempted) prov->OnResult((NTSTATUS)STATUS_FS_SERIALIZE); // a stray second call must not hide the real result
    return hr;
}

IFACEMETHODIMP Credential::ReportResult(NTSTATUS st, NTSTATUS, LPWSTR* text, CREDENTIAL_PROVIDER_STATUS_ICON* icon)
{
    if (text) *text = nullptr;
    if (icon) *icon = CPSI_NONE;
    prov->OnResult(st);
    return S_OK;
}

// ---------------------------------------------------------------- class factory + exports
class Factory final : public IClassFactory
{
    LONG ref = 1;

public:
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_IClassFactory)
        {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP_(ULONG) AddRef() override
    {
        DllAddRef();
        return InterlockedIncrement(&ref);
    }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&ref);
        DllRelease();
        if (!r) delete this;
        return r;
    }
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        Provider* p = new Provider();
        HRESULT hr = p->QueryInterface(riid, ppv);
        p->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override
    {
        if (lock) DllAddRef();
        else DllRelease();
        return S_OK;
    }
};

extern "C" BOOL WINAPI DllMain(HINSTANCE h, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_inst = h;
        DisableThreadLibraryCalls(h);
    }
    return TRUE;
}

extern "C" HRESULT __stdcall FS_DllCanUnloadNow()
{
    return g_refs > 0 ? S_FALSE : S_OK;
}

extern "C" HRESULT __stdcall FS_DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    *ppv = nullptr;
    if (clsid != CLSID_FernSperre) return CLASS_E_CLASSNOTAVAILABLE;
    Factory* f = new Factory();
    DllAddRef(); // balanced by the Release below (Factory ctor does not count itself)
    HRESULT hr = f->QueryInterface(riid, ppv);
    f->Release();
    return hr;
}
