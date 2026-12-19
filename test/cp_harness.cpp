// Simulates LogonUI for the FernSperre credential provider (FS_TEST build: pipe open to the owner,
// session checks skipped). Runs the whole flow for both lock-screen scenarios.
#undef _WIN32_WINNT
#undef NTDDI_VERSION
#define _WIN32_WINNT 0x0A00
#define NTDDI_VERSION 0x0A000000
#include <windows.h>
#include <credentialprovider.h>
#include <ntsecapi.h>
#include <wincred.h>
#include <stdio.h>

static const CLSID CLSID_FS = {0x37b19a62, 0x3f27, 0x4670, {0x9a, 0xeb, 0x49, 0x96, 0x71, 0xd1, 0xe7, 0xe0}};
static HANDLE g_changed;
static int fails = 0;
static const wchar_t* TEST_SID = L"S-1-5-21-1111111111-2222222222-3333333333-1001";
#define CHECK(c, msg) do { if (c) printf("OK   %s\n", msg); else { printf("FAIL %s\n", msg); fails++; } } while (0)

struct Events : ICredentialProviderEvents
{
    UINT_PTR seen = 0;
    IFACEMETHODIMP QueryInterface(REFIID, void** p) override { *p = this; return S_OK; }
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP CredentialsChanged(UINT_PTR c) override { seen = c; SetEvent(g_changed); return S_OK; }
};

static DWORD g_expectStatus = 0;
static const char* g_magic = "FSU2";

static DWORD WINAPI Client(LPVOID)
{
    HANDLE h = INVALID_HANDLE_VALUE;
    DWORD sess = 0;
    ProcessIdToSessionId(GetCurrentProcessId(), &sess);
    wchar_t name[64];
    swprintf(name, 64, L"\\\\.\\pipe\\FernSperre.CP.%lu", sess); // one pipe per session
    for (int i = 0; i < 50 && h == INVALID_HANDLE_VALUE; i++)
    {
        h = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
        if (h == INVALID_HANDLE_VALUE) Sleep(100);
    }
    if (h == INVALID_HANDLE_VALUE) { printf("FAIL client connect %lu\n", GetLastError()); fails++; return 1; }
    const wchar_t* parts[4] = {L"TESTDOM", L"tester@example.com", L"Geheim123!", TEST_SID};
    BYTE buf[1024]; DWORD o = 0;
    memcpy(buf, g_magic, 4); o = 4;
    for (auto p : parts) { DWORD l = (DWORD)(wcslen(p) * 2); memcpy(buf + o, &l, 4); o += 4; memcpy(buf + o, p, l); o += l; }
    DWORD w; WriteFile(h, buf, o, &w, nullptr);
    DWORD st = 0xFFFFFFFF, r = 0;
    ReadFile(h, &st, 4, &r, nullptr);
    bool good = (g_expectStatus == 0xFFFFFFFF) ? (r == 0) : (r == 4 && st == g_expectStatus);
    printf("%s Dienst bekommt Antwort 0x%08lX (erwartet %s)\n", good ? "OK  " : "FAIL", r == 4 ? st : 0xFFFFFFFF,
           g_expectStatus == 0xFFFFFFFF ? "keine" : (g_expectStatus == 0 ? "0" : "Fehlercode"));
    if (!good) fails++;
    CloseHandle(h);
    return 0;
}

static bool Field(KERB_INTERACTIVE_UNLOCK_LOGON* k, DWORD cb, UNICODE_STRING& u, const wchar_t* expect)
{
    size_t off = (size_t)u.Buffer;
    if (off + u.Length > cb) return false;
    return u.Length == wcslen(expect) * 2 && memcmp((BYTE*)k + off, expect, u.Length) == 0;
}

static ICredentialProvider* NewProvider(IClassFactory* f)
{
    ICredentialProvider* p = nullptr;
    f->CreateInstance(nullptr, __uuidof(ICredentialProvider), (void**)&p);
    return p;
}

static void Flow(IClassFactory* f, CREDENTIAL_PROVIDER_USAGE_SCENARIO scn, KERB_LOGON_SUBMIT_TYPE expectType, const char* name)
{
    printf("\n--- Szenario %s\n", name);
    ICredentialProvider* p = NewProvider(f);
    CHECK(p != nullptr, "Provider erzeugt");
    if (!p) return;
    CHECK(p->SetUsageScenario(scn, 0) == S_OK, "Szenario angenommen");
    ICredentialProviderSetUserArray* sua = nullptr;
    CHECK(SUCCEEDED(p->QueryInterface(__uuidof(ICredentialProviderSetUserArray), (void**)&sua)) && sua, "kennt Benutzerliste (V2)");
    if (sua) { CHECK(sua->SetUserArray(nullptr) == S_OK, "Benutzerliste angenommen"); sua->Release(); }

    Events ev;
    DWORD n, def; BOOL al;
    p->GetCredentialCount(&n, &def, &al);
    CHECK(n == 0 && !al, "ohne Auftrag keine Kachel");

    // before LogonUI connects its events: refuse at once instead of waiting
    g_expectStatus = 0xE0000005;
    HANDLE t0 = CreateThread(nullptr, 0, Client, nullptr, 0, nullptr);
    WaitForSingleObject(t0, 8000);
    CloseHandle(t0);
    p->GetCredentialCount(&n, &def, &al);
    CHECK(n == 0, "ohne LogonUI-Verbindung: nichts gespeichert");

    p->Advise(&ev, 4242);
    // wrong magic (old protocol) is dropped without answer
    g_magic = "FSU1"; g_expectStatus = 0xFFFFFFFF;
    HANDLE t1 = CreateThread(nullptr, 0, Client, nullptr, 0, nullptr);
    WaitForSingleObject(t1, 8000);
    CloseHandle(t1);
    g_magic = "FSU2";

    g_expectStatus = 0;
    HANDLE t = CreateThread(nullptr, 0, Client, nullptr, 0, nullptr);
    CHECK(WaitForSingleObject(g_changed, 5000) == WAIT_OBJECT_0 && ev.seen == 4242, "CredentialsChanged ausgelöst");
    p->GetCredentialCount(&n, &def, &al);
    CHECK(n == 1 && def == 0 && al, "eine Kachel mit Auto-Anmeldung");
    ICredentialProviderCredential* c = nullptr;
    CHECK(SUCCEEDED(p->GetCredentialAt(0, &c)), "Kachel geholt");
    if (!c) { WaitForSingleObject(t, 20000); p->UnAdvise(); p->Release(); return; }
    ICredentialProviderCredential2* c2 = nullptr;
    CHECK(SUCCEEDED(c->QueryInterface(__uuidof(ICredentialProviderCredential2), (void**)&c2)) && c2, "Kachel V2");
    if (c2)
    {
        LPWSTR sid = nullptr;
        CHECK(c2->GetUserSid(&sid) == S_OK && sid && wcscmp(sid, TEST_SID) == 0, "gehört zum gesperrten Konto (SID)");
        if (sid) CoTaskMemFree(sid);
        c2->Release();
    }
    CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE resp;
    CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION cs;
    LPWSTR txt; CREDENTIAL_PROVIDER_STATUS_ICON icon;
    CHECK(SUCCEEDED(c->GetSerialization(&resp, &cs, &txt, &icon)) && resp == CPGSR_RETURN_CREDENTIAL_FINISHED, "Serialisierung");
    CHECK(cs.clsidCredentialProvider == CLSID_FS && cs.cbSerialization > sizeof(KERB_INTERACTIVE_UNLOCK_LOGON), "Kopf stimmt");
    auto* k = (KERB_INTERACTIVE_UNLOCK_LOGON*)cs.rgbSerialization;
    CHECK(k->Logon.MessageType == expectType, expectType == KerbInteractiveLogon ? "Typ = InteractiveLogon" : "Typ = WorkstationUnlock");
    CHECK(Field(k, cs.cbSerialization, k->Logon.LogonDomainName, L"TESTDOM"), "Domäne");
    CHECK(Field(k, cs.cbSerialization, k->Logon.UserName, L"tester@example.com"), "Benutzer");
    {
        UNICODE_STRING& u = k->Logon.Password;
        wchar_t prot[1024] = {0};
        memcpy(prot, (BYTE*)k + (size_t)u.Buffer, u.Length);
        CHECK(wcscmp(prot, L"Geheim123!") != 0, "Passwort liegt geschützt vor");
        wchar_t plain[256]; DWORD cch = 256;
        BOOL ok = CredUnprotectW(FALSE, prot, (DWORD)wcslen(prot) + 1, plain, &cch);
        CHECK(ok && wcscmp(plain, L"Geheim123!") == 0, "Passwort entschlüsselt korrekt");
    }
    CoTaskMemFree(cs.rgbSerialization);
    p->GetCredentialCount(&n, &def, &al);
    CHECK(n == 0, "Passwort nach Gebrauch gelöscht");
    c->ReportResult(0, 0, &txt, &icon);
    WaitForSingleObject(t, 5000);
    c->Release();
    p->UnAdvise();
    p->Release();
}

int main(int argc, char** argv)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    SetConsoleOutputCP(CP_UTF8);
    CoInitialize(nullptr);
    g_changed = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    HMODULE m = LoadLibraryA(argv[1]);
    CHECK(m != nullptr, "DLL geladen");
    auto get = (HRESULT(__stdcall*)(REFCLSID, REFIID, void**))GetProcAddress(m, "DllGetClassObject");
    auto unload = (HRESULT(__stdcall*)())GetProcAddress(m, "DllCanUnloadNow");
    IClassFactory* f = nullptr;
    CHECK(SUCCEEDED(get(CLSID_FS, IID_IClassFactory, (void**)&f)), "Klassenfabrik");
    IClassFactory* f2 = nullptr;
    CHECK(get(IID_IUnknown, IID_IClassFactory, (void**)&f2) == CLASS_E_CLASSNOTAVAILABLE, "fremde CLSID abgelehnt");

    {
        ICredentialProvider* p = NewProvider(f);
        CHECK(p->SetUsageScenario(CPUS_CREDUI, 0) == E_NOTIMPL, "UAC/CredUI wird ignoriert");
        CHECK(p->SetUsageScenario(CPUS_CHANGE_PASSWORD, 0) == E_NOTIMPL, "Passwort ändern wird ignoriert");
        CHECK(p->SetUsageScenario(CPUS_PLAP, 0) == E_NOTIMPL, "PLAP wird ignoriert");
        p->Release();
    }
    Flow(f, CPUS_LOGON, KerbInteractiveLogon, "Anmeldung (Sperrbildschirm ab Windows 10)");
    Flow(f, CPUS_UNLOCK_WORKSTATION, KerbWorkstationUnlockLogon, "Entsperren (ohne schnellen Benutzerwechsel)");

    f->Release();
    // the pipe thread lets go of the provider a moment after UnAdvise
    for (int i = 0; i < 60 && unload() != S_OK; i++) Sleep(50);
    CHECK(unload() == S_OK, "DLL entladbar");
    printf(fails ? "\n%d FEHLER\n" : "\nALLES OK\n", fails);
    return fails;
}
