// CommandCenter kilit ekranı bileşeni (Windows credential provider).
//
// Ne yapar: PC kilitliyken, eşleşmiş telefondan gelen "kilidi aç" isteğini kilit ekranında uygular.
// Nasıl:   LogonUI.exe (SYSTEM) bu DLL'i yükler. DLL, aynı oturumdaki CommandCenter.exe'nin açtığı
//          \\.\pipe\CommandCenter.Unlock.<oturum> borusuna bağlanır. Boru yalnızca SYSTEM'e açıktır (ACL'yi
//          CommandCenter.exe koyar) ve DLL, karşı tarafın kendi klasöründeki CommandCenter.exe olduğunu doğrular.
//          Şifre gelince bir kerelik, otomatik oturum açan bir kutucuk gösterilir; sonuç (NTSTATUS) geri bildirilir.
//
// Güvenlik ilkeleri:
//  - İstek yokken hiçbir kutucuk göstermez (GetCredentialCount = 0). Windows'un kendi şifre/PIN girişleri olduğu gibi kalır.
//  - Yalnızca kilit ekranında işe yarar. Windows 10/11 kilit ekranını CPUS_LOGON ile çağırır (CPUS_UNLOCK_WORKSTATION
//    eski sürümlerde); ikisi de kabul edilir. Açılışta/oturum kapatınca CommandCenter.exe çalışmadığı için bağlanacak
//    boru yoktur ve kutucuk görünmez. CredUI ve şifre değiştirme senaryoları reddedilir.
//  - Şifre bellekte en fazla 30 sn tutulur, kullanıldıktan / süresi dolunca SecureZeroMemory ile silinir.
//  - Hiçbir COM yöntemi istisna fırlatmaz; LogonUI'yi düşürmemek için her yol HRESULT döndürür.

#define WIN32_NO_STATUS
#include <windows.h>
#undef WIN32_NO_STATUS
#include <ntstatus.h>
#define SECURITY_WIN32
#include <security.h>
#include <ntsecapi.h>
#include <initguid.h>
#include <credentialprovider.h>
#include <propkey.h>
#include <shlguid.h>
#include <wincred.h>
#include <wtsapi32.h>
#include <sddl.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <new>

#pragma comment(lib, "secur32.lib")
#pragma comment(lib, "credui.lib")
#pragma comment(lib, "wtsapi32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "gdi32.lib")

// {6219737A-4D2B-40E5-95F2-41DC987CD648}
DEFINE_GUID(CLSID_CommandCenterProvider, 0x6219737a, 0x4d2b, 0x40e5, 0x95, 0xf2, 0x41, 0xdc, 0x98, 0x7c, 0xd6, 0x48);

static HINSTANCE g_hinst = nullptr;
static LONG g_refs = 0;
static void DllAddRef() { InterlockedIncrement(&g_refs); }
static void DllRelease() { InterlockedDecrement(&g_refs); }

// ── Tanılama günlüğü: %ProgramData%\CommandCenter\credprov.log ─────────────────
// Kilit ekranında ne olduğunu görmenin tek yolu bu. Şifre ya da şifre uzunluğu ASLA yazılmaz.
// 256 KB'ı geçince .old'a taşınır.
static void Log(_Printf_format_string_ PCWSTR fmt, ...)
{
    WCHAR dir[MAX_PATH];
    if (!ExpandEnvironmentStringsW(L"%ProgramData%\\CommandCenter", dir, ARRAYSIZE(dir))) return;
    CreateDirectoryW(dir, nullptr);
    WCHAR path[MAX_PATH], old[MAX_PATH];
    if (FAILED(StringCchPrintfW(path, ARRAYSIZE(path), L"%s\\credprov.log", dir))) return;
    StringCchPrintfW(old, ARRAYSIZE(old), L"%s\\credprov.log.old", dir);
    WIN32_FILE_ATTRIBUTE_DATA fa;
    if (GetFileAttributesExW(path, GetFileExInfoStandard, &fa) && (fa.nFileSizeHigh > 0 || fa.nFileSizeLow > 256 * 1024))
        MoveFileExW(path, old, MOVEFILE_REPLACE_EXISTING);

    WCHAR line[768];
    SYSTEMTIME st;
    GetLocalTime(&st);
    int n = 0;
    if (FAILED(StringCchPrintfW(line, ARRAYSIZE(line), L"%04u-%02u-%02u %02u:%02u:%02u.%03u [%lu/%lu] ",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds, GetCurrentProcessId(), GetCurrentThreadId()))) return;
    n = static_cast<int>(wcslen(line));
    va_list args;
    va_start(args, fmt);
    StringCchVPrintfW(line + n, ARRAYSIZE(line) - n - 2, fmt, args);
    va_end(args);
    StringCchCatW(line, ARRAYSIZE(line), L"\r\n");

    char utf8[2048];
    int cb = WideCharToMultiByte(CP_UTF8, 0, line, -1, utf8, sizeof(utf8), nullptr, nullptr);
    if (cb <= 1) return;
    HANDLE f = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD wrote;
    WriteFile(f, utf8, static_cast<DWORD>(cb - 1), &wrote, nullptr);
    CloseHandle(f);
}

/// Boru adı. Test derlemesinde (CC_TEST) ortam değişkeniyle değiştirilebilir; sürüm derlemesinde sabittir.
static void PipeName(WCHAR* out, size_t cch, DWORD session)
{
#ifdef CC_TEST
    WCHAR over[128];
    if (GetEnvironmentVariableW(L"CC_TEST_UNLOCK_PIPE", over, ARRAYSIZE(over))) { StringCchPrintfW(out, cch, L"\\\\.\\pipe\\%s", over); return; }
#endif
    StringCchPrintfW(out, cch, L"\\\\.\\pipe\\CommandCenter.Unlock.%lu", session);
}

// ── Boru protokolü (küçük uçlu): [uint32 tür][uint32 bayt][yük] ─────────────────
// 4 (Target): giriş yapılacak kullanıcının SID'i (UTF-16). Açılış ekranında oturum kullanıcısı olmadığından gereklidir.
enum FrameType : UINT32 { FrameHello = 1, FrameUnlock = 2, FrameResult = 3, FrameTarget = 4 };
static const DWORD MaxPayload = 2048;
static const DWORD PendingTtlMs = 30000;

// ── Alanlar ─────────────────────────────────────────────────────────────────
enum FieldId { FiTileImage = 0, FiLabel = 1, FiStatus = 2, FiCount = 3 };

static const CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR s_fields[FiCount] =
{
    { FiTileImage, CPFT_TILE_IMAGE, const_cast<PWSTR>(L"Görüntü"), CPFG_CREDENTIAL_PROVIDER_LOGO },
    { FiLabel, CPFT_LARGE_TEXT, const_cast<PWSTR>(L"CommandCenter"), CPFG_CREDENTIAL_PROVIDER_LABEL },
    { FiStatus, CPFT_SMALL_TEXT, const_cast<PWSTR>(L"Durum"), {} },
};

static HRESULT CopyField(const CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR& src, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** out)
{
    *out = nullptr;
    auto* d = static_cast<CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR*>(CoTaskMemAlloc(sizeof(CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR)));
    if (!d) return E_OUTOFMEMORY;
    *d = src;
    d->pszLabel = nullptr;
    if (src.pszLabel)
    {
        HRESULT hr = SHStrDupW(src.pszLabel, &d->pszLabel);
        if (FAILED(hr)) { CoTaskMemFree(d); return hr; }
    }
    *out = d;
    return S_OK;
}

// ── Kimlik bilgisi paketleme (Windows-classic-samples'daki yardımcıların sadeleştirilmiş hali) ──
static void InitUnicode(PWSTR s, UNICODE_STRING* u)
{
    size_t len = s ? wcslen(s) : 0;
    u->Length = static_cast<USHORT>(len * sizeof(WCHAR));
    u->MaximumLength = u->Length;
    u->Buffer = s;
}

/// Windows örneğindeki KerbInteractiveUnlockLogonInit/Pack: kilit açma senaryosunda KerbWorkstationUnlockLogon,
/// oturum açma senaryosunda (Windows 10/11 kilit ekranı) KerbInteractiveLogon.
static HRESULT PackUnlockLogon(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, PWSTR domain, PWSTR user, PWSTR password, BYTE** out, DWORD* cbOut)
{
    KERB_INTERACTIVE_UNLOCK_LOGON in{};
    in.Logon.MessageType = cpus == CPUS_UNLOCK_WORKSTATION ? KerbWorkstationUnlockLogon : KerbInteractiveLogon;
    InitUnicode(domain, &in.Logon.LogonDomainName);
    InitUnicode(user, &in.Logon.UserName);
    InitUnicode(password, &in.Logon.Password);

    DWORD cb = sizeof(in) + in.Logon.LogonDomainName.Length + in.Logon.UserName.Length + in.Logon.Password.Length;
    auto* pkiul = static_cast<KERB_INTERACTIVE_UNLOCK_LOGON*>(CoTaskMemAlloc(cb));
    if (!pkiul) return E_OUTOFMEMORY;
    ZeroMemory(pkiul, cb);
    BYTE* buf = reinterpret_cast<BYTE*>(pkiul) + sizeof(*pkiul);
    KERB_INTERACTIVE_LOGON* kil = &pkiul->Logon;
    kil->MessageType = in.Logon.MessageType;

    auto copy = [&](const UNICODE_STRING& src, UNICODE_STRING* dst)
    {
        dst->Length = dst->MaximumLength = src.Length;
        if (src.Length) CopyMemory(buf, src.Buffer, src.Length);
        // Paketli yapıda işaretçi, yapının başından itibaren ofsettir.
        dst->Buffer = reinterpret_cast<PWSTR>(buf - reinterpret_cast<BYTE*>(pkiul));
        buf += src.Length;
    };
    copy(in.Logon.LogonDomainName, &kil->LogonDomainName);
    copy(in.Logon.UserName, &kil->UserName);
    copy(in.Logon.Password, &kil->Password);

    *out = reinterpret_cast<BYTE*>(pkiul);
    *cbOut = cb;
    return S_OK;
}

static HRESULT NegotiatePackage(ULONG* package)
{
    HANDLE lsa;
    NTSTATUS st = LsaConnectUntrusted(&lsa);
    if (!SUCCEEDED(HRESULT_FROM_NT(st))) return HRESULT_FROM_NT(st);
    LSA_STRING name;
    char pkg[] = NEGOSSP_NAME_A;
    name.Buffer = pkg;
    name.Length = static_cast<USHORT>(strlen(pkg));
    name.MaximumLength = name.Length + 1;
    st = LsaLookupAuthenticationPackage(lsa, &name, package);
    LsaDeregisterLogonProcess(lsa);
    return HRESULT_FROM_NT(st);
}

/// Yerel/etki alanı hesabı için şifreyi CredProtect ile korur (LogonUI'nin beklediği biçim).
static HRESULT ProtectPassword(PCWSTR plain, PWSTR* out)
{
    *out = nullptr;
    CRED_PROTECTION_TYPE type;
    if (CredIsProtectedW(const_cast<PWSTR>(plain), &type) && type != CredUnprotected)
        return SHStrDupW(plain, out);
    DWORD cch = 0;
    DWORD cchPlain = static_cast<DWORD>(wcslen(plain)) + 1;
    PWSTR tmp = nullptr;
    HRESULT hr = SHStrDupW(plain, &tmp);
    if (FAILED(hr)) return hr;
    CredProtectW(FALSE, tmp, cchPlain, nullptr, &cch, nullptr);
    if (GetLastError() != ERROR_INSUFFICIENT_BUFFER || cch == 0) { SecureZeroMemory(tmp, cchPlain * sizeof(WCHAR)); CoTaskMemFree(tmp); return E_FAIL; }
    auto* prot = static_cast<PWSTR>(CoTaskMemAlloc(cch * sizeof(WCHAR)));
    if (!prot) { SecureZeroMemory(tmp, cchPlain * sizeof(WCHAR)); CoTaskMemFree(tmp); return E_OUTOFMEMORY; }
    if (!CredProtectW(FALSE, tmp, cchPlain, prot, &cch, nullptr)) hr = HRESULT_FROM_WIN32(GetLastError());
    SecureZeroMemory(tmp, cchPlain * sizeof(WCHAR));
    CoTaskMemFree(tmp);
    if (FAILED(hr)) { CoTaskMemFree(prot); return hr; }
    *out = prot;
    return S_OK;
}

// ── Ortak durum: sağlayıcı, kutucuk ve boru iş parçacığı paylaşır (kendi referans sayacı var) ──
// Sağlayıcı yok edilirken iş parçacığını beklemeyiz: durdurma olayını işaretleyip referansımızı bırakırız.
// Böylece LogonUI hiçbir koşulda bizim iş parçacığımızı beklerken takılmaz.
class Shared
{
public:
    Shared()
    {
        DllAddRef();
        InitializeCriticalSection(&_cs);
        InitializeCriticalSection(&_writeCs);
        _stop = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    }

    ULONG AddRef() { return InterlockedIncrement(&_ref); }
    ULONG Release()
    {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return r;
    }

    bool Pending()
    {
        EnterCriticalSection(&_cs);
        if (_pending && GetTickCount64() - _since > PendingTtlMs) WipeLocked();
        bool p = _pending;
        LeaveCriticalSection(&_cs);
        return p;
    }

    /// Şifreyi alır ve hemen siler (tek kullanımlık).
    bool Take(WCHAR* dst, size_t cchDst)
    {
        EnterCriticalSection(&_cs);
        bool ok = _pending && GetTickCount64() - _since <= PendingTtlMs && SUCCEEDED(StringCchCopyW(dst, cchDst, _password));
        WipeLocked();
        LeaveCriticalSection(&_cs);
        return ok;
    }

    void Wipe() { EnterCriticalSection(&_cs); WipeLocked(); LeaveCriticalSection(&_cs); }

    /// Boru sunucusunun bildirdiği hedef kullanıcı (yoksa boş dize).
    void Target(WCHAR* dst, size_t cch)
    {
        EnterCriticalSection(&_cs);
        StringCchCopyW(dst, cch, _target);
        LeaveCriticalSection(&_cs);
    }

    void SetEvents(ICredentialProviderEvents* e, UINT_PTR ctx)
    {
        EnterCriticalSection(&_cs);
        if (_events) _events->Release();
        _events = e;
        if (_events) _events->AddRef();
        _ctx = ctx;
        LeaveCriticalSection(&_cs);
    }

    /// LogonUI'ye kutucuk listesini yeniden sormasını söyler.
    void Changed()
    {
        EnterCriticalSection(&_cs);
        ICredentialProviderEvents* e = _events;
        UINT_PTR ctx = _ctx;
        if (e) e->AddRef();
        LeaveCriticalSection(&_cs);
        if (e) { e->CredentialsChanged(ctx); e->Release(); }
    }

    void SendResult(NTSTATUS st, NTSTATUS sub)
    {
        INT32 payload[2] = { static_cast<INT32>(st), static_cast<INT32>(sub) };
        WriteFrame(FrameResult, payload, sizeof(payload));
    }

    void Start()
    {
        EnterCriticalSection(&_cs);
        bool start = !_started && _stop;
        _started = true;
        LeaveCriticalSection(&_cs);
        if (!start) return;
        AddRef();
        HMODULE self = nullptr;   // iş parçacığı bitene kadar DLL yüklü kalsın
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, reinterpret_cast<LPCWSTR>(&g_hinst), &self);
        HANDLE t = CreateThread(nullptr, 0, WorkerMain, this, 0, nullptr);
        if (t) CloseHandle(t);
        else { if (self) FreeLibrary(self); Release(); }
    }

    void Stop() { if (_stop) SetEvent(_stop); }

    /// LogonUI'nin verdiği senaryo (CPUS_LOGON ya da CPUS_UNLOCK_WORKSTATION).
    CREDENTIAL_PROVIDER_USAGE_SCENARIO scenario = CPUS_LOGON;

private:
    ~Shared()
    {
        WipeLocked();
        if (_events) _events->Release();
        if (_stop) CloseHandle(_stop);
        DeleteCriticalSection(&_writeCs);
        DeleteCriticalSection(&_cs);
        DllRelease();
    }

    void WipeLocked() { SecureZeroMemory(_password, sizeof(_password)); _pending = false; }

    static DWORD WINAPI WorkerMain(void* p)
    {
        auto* self = static_cast<Shared*>(p);
        self->Run();
        self->Release();
        FreeLibraryAndExitThread(g_hinst, 0);
    }

    static bool ServerIsOurs(HANDLE pipe)
    {
        ULONG pid = 0;
        if (!GetNamedPipeServerProcessId(pipe, &pid)) { Log(L"sunucu pid alınamadı (%lu)", GetLastError()); return false; }
        HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
        if (!proc) { Log(L"sunucu işlemi açılamadı pid=%lu (%lu)", pid, GetLastError()); return false; }
        WCHAR image[MAX_PATH];
        DWORD cch = ARRAYSIZE(image);
        BOOL ok = QueryFullProcessImageNameW(proc, 0, image, &cch);
        CloseHandle(proc);
        if (!ok) { Log(L"sunucu yolu okunamadı pid=%lu (%lu)", pid, GetLastError()); return false; }
        // Kabul edilen sunucular: kullanıcı uygulaması ya da açılış ekranındaki oturum açma hizmeti (ikisi de bu DLL'in klasöründe).
        WCHAR dir[MAX_PATH], expected[MAX_PATH], service[MAX_PATH];
        if (!GetModuleFileNameW(g_hinst, dir, ARRAYSIZE(dir))) return false;
        PathRemoveFileSpecW(dir);
        if (FAILED(StringCchPrintfW(expected, ARRAYSIZE(expected), L"%s\\CommandCenter.exe", dir))) return false;
        if (FAILED(StringCchPrintfW(service, ARRAYSIZE(service), L"%s\\CommandCenter.LogonService.exe", dir))) return false;
        if (_wcsicmp(image, expected) == 0 || _wcsicmp(image, service) == 0) return true;
#ifdef CC_TEST
        if (GetEnvironmentVariableW(L"CC_TEST_UNLOCK_PIPE", nullptr, 0)) { Log(L"TEST: sunucu doğrulaması atlandı (%s)", image); return true; }
#endif
        Log(L"sunucu reddedildi: %s (beklenen %s)", image, expected);
        return false;
    }

    bool ReadExact(HANDLE pipe, HANDLE ev, void* buf, DWORD cb)
    {
        auto* p = static_cast<BYTE*>(buf);
        while (cb > 0)
        {
            OVERLAPPED ov{};
            ov.hEvent = ev;
            DWORD got = 0;
            if (!ReadFile(pipe, p, cb, nullptr, &ov))
            {
                if (GetLastError() != ERROR_IO_PENDING) return false;
                HANDLE waits[2] = { _stop, ev };
                if (WaitForMultipleObjects(2, waits, FALSE, INFINITE) != WAIT_OBJECT_0 + 1)
                {
                    CancelIoEx(pipe, &ov);
                    GetOverlappedResult(pipe, &ov, &got, TRUE);
                    return false;
                }
            }
            if (!GetOverlappedResult(pipe, &ov, &got, TRUE) || got == 0) return false;
            p += got;
            cb -= got;
        }
        return true;
    }

    bool WriteFrame(UINT32 type, const void* payload, DWORD cb)
    {
        BYTE frame[8 + 16];
        if (cb > sizeof(frame) - 8) return false;
        CopyMemory(frame, &type, 4);
        CopyMemory(frame + 4, &cb, 4);
        if (cb) CopyMemory(frame + 8, payload, cb);

        bool ok = false;
        EnterCriticalSection(&_writeCs);
        HANDLE pipe = _pipe;
        if (pipe != INVALID_HANDLE_VALUE)
        {
            HANDLE ev = CreateEventW(nullptr, TRUE, FALSE, nullptr);
            if (ev)
            {
                OVERLAPPED ov{};
                ov.hEvent = ev;
                DWORD wrote = 0;
                if (WriteFile(pipe, frame, 8 + cb, nullptr, &ov) || GetLastError() == ERROR_IO_PENDING)
                {
                    if (WaitForSingleObject(ev, 2000) == WAIT_OBJECT_0) ok = GetOverlappedResult(pipe, &ov, &wrote, FALSE) && wrote == 8 + cb;
                    else { CancelIoEx(pipe, &ov); GetOverlappedResult(pipe, &ov, &wrote, TRUE); }
                }
                CloseHandle(ev);
            }
        }
        LeaveCriticalSection(&_writeCs);
        return ok;
    }

    void SetPassword(const WCHAR* pw, size_t cch)
    {
        EnterCriticalSection(&_cs);
        WipeLocked();
        if (cch > 0 && cch < ARRAYSIZE(_password))
        {
            CopyMemory(_password, pw, cch * sizeof(WCHAR));
            _password[cch] = 0;
            _pending = true;
            _since = GetTickCount64();
        }
        LeaveCriticalSection(&_cs);
    }

    void Run()
    {
        DWORD session = 0;
        ProcessIdToSessionId(GetCurrentProcessId(), &session);
        WCHAR name[128];
        PipeName(name, ARRAYSIZE(name), session);
        Log(L"iş parçacığı başladı, oturum %lu, boru %s", session, name);
        HANDLE ev = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!ev) return;
        BYTE payload[MaxPayload + 2];
        DWORD lastErr = 0;

        while (WaitForSingleObject(_stop, 0) != WAIT_OBJECT_0)
        {
            HANDLE pipe = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
            if (pipe == INVALID_HANDLE_VALUE)
            {
                // CommandCenter açık değil ya da kilit açma kapalı: sessizce yeniden dene (aynı hata bir kez yazılır).
                DWORD err = GetLastError();
                if (err != lastErr) { Log(L"boruya bağlanılamadı (%lu)", err); lastErr = err; }
                if (WaitForSingleObject(_stop, 1500) == WAIT_OBJECT_0) break;
                continue;
            }
            if (!ServerIsOurs(pipe))
            {
                CloseHandle(pipe);
                if (WaitForSingleObject(_stop, 5000) == WAIT_OBJECT_0) break;
                continue;
            }

            lastErr = 0;
            EnterCriticalSection(&_writeCs); _pipe = pipe; LeaveCriticalSection(&_writeCs);
            Log(L"CommandCenter'a bağlandı; merhaba %s", WriteFrame(FrameHello, nullptr, 0) ? L"gönderildi" : L"GÖNDERİLEMEDİ");

            for (;;)
            {
                UINT32 header[2];
                if (!ReadExact(pipe, ev, header, sizeof(header))) break;
                if (header[1] > MaxPayload || (header[1] % 2) != 0) break;
                if (header[1] && !ReadExact(pipe, ev, payload, header[1])) break;
                if (header[0] == FrameTarget && header[1] / sizeof(WCHAR) < ARRAYSIZE(_target))
                {
                    EnterCriticalSection(&_cs);
                    CopyMemory(_target, payload, header[1]);
                    _target[header[1] / sizeof(WCHAR)] = 0;
                    LeaveCriticalSection(&_cs);
                }
                if (header[0] == FrameUnlock)
                {
                    Log(L"kilit açma isteği alındı");
                    SetPassword(reinterpret_cast<WCHAR*>(payload), header[1] / sizeof(WCHAR));
                    Changed();
                }
                SecureZeroMemory(payload, sizeof(payload));
            }
            SecureZeroMemory(payload, sizeof(payload));

            EnterCriticalSection(&_writeCs); _pipe = INVALID_HANDLE_VALUE; LeaveCriticalSection(&_writeCs);
            CloseHandle(pipe);
            Log(L"bağlantı kapandı");
            if (Pending()) { Wipe(); Changed(); }
            if (WaitForSingleObject(_stop, 1000) == WAIT_OBJECT_0) break;
        }
        CloseHandle(ev);
        Log(L"iş parçacığı bitti");
    }

    LONG _ref = 1;
    CRITICAL_SECTION _cs;
    CRITICAL_SECTION _writeCs;
    HANDLE _stop = nullptr;
    HANDLE _pipe = INVALID_HANDLE_VALUE;
    bool _started = false;
    ICredentialProviderEvents* _events = nullptr;
    UINT_PTR _ctx = 0;
    WCHAR _password[257]{};
    WCHAR _target[192]{};
    bool _pending = false;
    ULONGLONG _since = 0;
};

// ── Kutucuk (kilitli kullanıcının altında bir oturum açma seçeneği) ─────────────
class Credential : public ICredentialProviderCredential2
{
public:
    Credential(Shared* shared, PCWSTR sid, PCWSTR qualifiedName) : _shared(shared)
    {
        DllAddRef();
        _shared->AddRef();
        SHStrDupW(sid, &_sid);
        SHStrDupW(qualifiedName, &_qualified);
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return r;
    }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (riid == IID_IUnknown || riid == IID_ICredentialProviderCredential || riid == IID_ICredentialProviderCredential2)
            *ppv = static_cast<ICredentialProviderCredential2*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }

    IFACEMETHODIMP Advise(ICredentialProviderCredentialEvents*) override { return S_OK; }
    IFACEMETHODIMP UnAdvise() override { return S_OK; }
    IFACEMETHODIMP SetSelected(BOOL* autoLogon) override { if (!autoLogon) return E_POINTER; *autoLogon = _shared->Pending() ? TRUE : FALSE; return S_OK; }
    IFACEMETHODIMP SetDeselected() override { return S_OK; }

    IFACEMETHODIMP GetFieldState(DWORD id, CREDENTIAL_PROVIDER_FIELD_STATE* s, CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* i) override
    {
        if (id >= FiCount || !s || !i) return E_INVALIDARG;
        *s = id == FiStatus ? CPFS_DISPLAY_IN_SELECTED_TILE : CPFS_DISPLAY_IN_BOTH;
        *i = CPFIS_NONE;
        return S_OK;
    }
    IFACEMETHODIMP GetStringValue(DWORD id, PWSTR* out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        switch (id)
        {
        case FiLabel: return SHStrDupW(L"CommandCenter", out);
        case FiStatus: return SHStrDupW(L"Telefondan kilit açılıyor…", out);
        default: return E_INVALIDARG;
        }
    }
    IFACEMETHODIMP GetBitmapValue(DWORD id, HBITMAP* out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != FiTileImage) return E_INVALIDARG;
        *out = MakeTileBitmap();
        return *out ? S_OK : E_FAIL;
    }
    IFACEMETHODIMP GetCheckboxValue(DWORD, BOOL*, PWSTR*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetSubmitButtonValue(DWORD, DWORD*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueCount(DWORD, DWORD*, DWORD*) override { return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueAt(DWORD, DWORD, PWSTR*) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetStringValue(DWORD, PCWSTR) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetCheckboxValue(DWORD, BOOL) override { return E_NOTIMPL; }
    IFACEMETHODIMP SetComboBoxSelectedValue(DWORD, DWORD) override { return E_NOTIMPL; }
    IFACEMETHODIMP CommandLinkClicked(DWORD) override { return E_NOTIMPL; }

    IFACEMETHODIMP GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* resp, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* cs,
                                    PWSTR* status, CREDENTIAL_PROVIDER_STATUS_ICON* icon) override;
    IFACEMETHODIMP ReportResult(NTSTATUS st, NTSTATUS sub, PWSTR* status, CREDENTIAL_PROVIDER_STATUS_ICON* icon) override
    {
        if (status) *status = nullptr;
        if (icon) *icon = CPSI_NONE;
        Log(L"ReportResult 0x%08X / 0x%08X", static_cast<unsigned>(st), static_cast<unsigned>(sub));
        _shared->Wipe();
        _shared->SendResult(st, sub);
        if (st != STATUS_SUCCESS) _shared->Changed();   // kutucuğu kaldır
        return S_OK;
    }

    IFACEMETHODIMP GetUserSid(PWSTR* sid) override { return sid ? SHStrDupW(_sid, sid) : E_POINTER; }

    PCWSTR Sid() const { return _sid ? _sid : L""; }

private:
    ~Credential()
    {
        CoTaskMemFree(_sid);
        CoTaskMemFree(_qualified);
        _shared->Release();
        DllRelease();
    }

    static HBITMAP MakeTileBitmap()
    {
        // 128×128 marka mavisi kutucuk, beyaz "C" ve turuncu nokta (ikon paketinin vurgu rengi).
        const int n = 128;
        BITMAPINFO bi{};
        bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
        bi.bmiHeader.biWidth = n;
        bi.bmiHeader.biHeight = -n;
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = 32;
        bi.bmiHeader.biCompression = BI_RGB;
        void* bits = nullptr;
        HBITMAP bmp = CreateDIBSection(nullptr, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!bmp || !bits) return bmp;
        auto* px = static_cast<UINT32*>(bits);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int dx = x - n / 2, dy = y - n / 2;
                int d2 = dx * dx + dy * dy;
                UINT32 c = 0xFF1A66D2;
                if (d2 < 40 * 40 && d2 > 28 * 28 && !(dx > 12 && dy > -22 && dy < 22)) c = 0xFFFFFFFF;
                if (d2 < 9 * 9) c = 0xFFFF8A1F;
                px[y * n + x] = c;
            }
        return bmp;
    }

    LONG _ref = 1;
    Shared* _shared;
    PWSTR _sid = nullptr;
    PWSTR _qualified = nullptr;
};

HRESULT Credential::GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* resp, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* cs,
                                     PWSTR* status, CREDENTIAL_PROVIDER_STATUS_ICON* icon)
{
    if (!resp || !cs) return E_POINTER;
    *resp = CPGSR_NO_CREDENTIAL_NOT_FINISHED;
    if (status) *status = nullptr;
    if (icon) *icon = CPSI_NONE;
    ZeroMemory(cs, sizeof(*cs));

    WCHAR pw[257];
    if (!_shared->Take(pw, ARRAYSIZE(pw)) || !_qualified)
    {
        Log(L"GetSerialization: bekleyen istek yok ya da süresi doldu");
        SecureZeroMemory(pw, sizeof(pw));
        if (status) SHStrDupW(L"Telefondan gelen istek zaman aşımına uğradı.", status);
        if (icon) *icon = CPSI_WARNING;
        return S_OK;
    }

    HRESULT hr;
    if (_wcsnicmp(_qualified, L"MicrosoftAccount\\", 17) == 0)
    {
        // Microsoft hesabı: Windows örneğindeki gibi kimlik sağlayıcısı biçiminde paketlenir.
        DWORD flags = CRED_PACK_PROTECTED_CREDENTIALS | CRED_PACK_ID_PROVIDER_CREDENTIALS;
        DWORD cb = 0;
        hr = E_FAIL;
        if (!CredPackAuthenticationBufferW(flags, _qualified, pw, nullptr, &cb) && GetLastError() == ERROR_INSUFFICIENT_BUFFER)
        {
            auto* buf = static_cast<BYTE*>(CoTaskMemAlloc(cb));
            if (!buf) hr = E_OUTOFMEMORY;
            else if (CredPackAuthenticationBufferW(flags, _qualified, pw, buf, &cb)) { cs->rgbSerialization = buf; cs->cbSerialization = cb; hr = S_OK; }
            else { hr = HRESULT_FROM_WIN32(GetLastError()); SecureZeroMemory(buf, cb); CoTaskMemFree(buf); }
        }
    }
    else
    {
        // Yerel ya da etki alanı hesabı: "ETKIALANI\kullanıcı".
        WCHAR qualified[512];
        StringCchCopyW(qualified, ARRAYSIZE(qualified), _qualified);
        PWSTR user = wcschr(qualified, L'\\');
        PWSTR domain = qualified;
        WCHAR dot[] = L".";
        if (user) { *user = 0; user++; }
        else { user = qualified; domain = dot; }
        PWSTR prot = nullptr;
        hr = ProtectPassword(pw, &prot);
        if (SUCCEEDED(hr))
        {
            hr = PackUnlockLogon(_shared->scenario, domain, user, prot, &cs->rgbSerialization, &cs->cbSerialization);
            SecureZeroMemory(prot, wcslen(prot) * sizeof(WCHAR));
            CoTaskMemFree(prot);
        }
    }
    SecureZeroMemory(pw, sizeof(pw));

    ULONG package = 0;
    if (SUCCEEDED(hr)) hr = NegotiatePackage(&package);
    if (FAILED(hr))
    {
        if (cs->rgbSerialization) { SecureZeroMemory(cs->rgbSerialization, cs->cbSerialization); CoTaskMemFree(cs->rgbSerialization); }
        ZeroMemory(cs, sizeof(*cs));
        Log(L"GetSerialization başarısız 0x%08X", static_cast<unsigned>(hr));
        _shared->SendResult(STATUS_UNSUCCESSFUL, 0);
        _shared->Changed();
        return hr;
    }
    cs->ulAuthenticationPackage = package;
    cs->clsidCredentialProvider = CLSID_CommandCenterProvider;
    Log(L"GetSerialization hazır (%s hesabı)", _wcsnicmp(_qualified, L"MicrosoftAccount\\", 17) == 0 ? L"Microsoft" : L"yerel/etki alanı");
    *resp = CPGSR_RETURN_CREDENTIAL_FINISHED;
    return S_OK;
}

// ── Sağlayıcı ────────────────────────────────────────────────────────────────
class Provider : public ICredentialProvider, public ICredentialProviderSetUserArray
{
public:
    Provider() { DllAddRef(); _shared = new (std::nothrow) Shared(); }

    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&_ref); }
    IFACEMETHODIMP_(ULONG) Release() override
    {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return r;
    }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (riid == IID_IUnknown || riid == IID_ICredentialProvider) *ppv = static_cast<ICredentialProvider*>(this);
        else if (riid == IID_ICredentialProviderSetUserArray) *ppv = static_cast<ICredentialProviderSetUserArray*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }

    IFACEMETHODIMP SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, DWORD) override
    {
        Log(L"SetUsageScenario %d", static_cast<int>(cpus));
        // Windows 10/11 kilit ekranı CPUS_LOGON kullanır; eski sürümler CPUS_UNLOCK_WORKSTATION. Diğerleri (CredUI, şifre değiştirme) reddedilir.
        if ((cpus != CPUS_LOGON && cpus != CPUS_UNLOCK_WORKSTATION) || !_shared) return E_NOTIMPL;
        _shared->scenario = cpus;
        _shared->Start();
        return S_OK;
    }
    IFACEMETHODIMP SetSerialization(const CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION*) override { return E_NOTIMPL; }
    IFACEMETHODIMP Advise(ICredentialProviderEvents* e, UINT_PTR ctx) override { if (_shared) _shared->SetEvents(e, ctx); return S_OK; }
    IFACEMETHODIMP UnAdvise() override { if (_shared) _shared->SetEvents(nullptr, 0); return S_OK; }
    IFACEMETHODIMP GetFieldDescriptorCount(DWORD* count) override { if (!count) return E_POINTER; *count = FiCount; return S_OK; }
    IFACEMETHODIMP GetFieldDescriptorAt(DWORD i, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** out) override
    {
        if (!out) return E_POINTER;
        if (i >= FiCount) return E_INVALIDARG;
        return CopyField(s_fields[i], out);
    }
    IFACEMETHODIMP GetCredentialCount(DWORD* count, DWORD* def, BOOL* autoLogon) override
    {
        if (!count || !def || !autoLogon) return E_POINTER;
        bool pending = _shared && _shared->Pending();
        if (pending) SelectUser();
        bool show = _cred && pending;
        Log(L"GetCredentialCount -> %d (kutucuk %s)", show ? 1 : 0, _cred ? L"var" : L"YOK");
        *count = show ? 1 : 0;
        *def = show ? 0 : CREDENTIAL_PROVIDER_NO_DEFAULT;
        *autoLogon = show ? TRUE : FALSE;
        return S_OK;
    }
    IFACEMETHODIMP GetCredentialAt(DWORD i, ICredentialProviderCredential** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (i != 0 || !_cred) return E_INVALIDARG;
        return _cred->QueryInterface(IID_ICredentialProviderCredential, reinterpret_cast<void**>(out));
    }

    IFACEMETHODIMP SetUserArray(ICredentialProviderUserArray* users) override;

private:
    /// Kutucuğun kullanıcısı: kilit ekranında oturum kullanıcısı (başkası asla); açılış ekranında boru sunucusunun bildirdiği
    /// hedef SID, o da yoksa listedeki tek kullanıcı.
    void SelectUser()
    {
        WCHAR want[192] = L"";
        if (_sessionSid[0]) StringCchCopyW(want, ARRAYSIZE(want), _sessionSid);
        else _shared->Target(want, ARRAYSIZE(want));
        if (!want[0] && _userCount == 1) StringCchCopyW(want, ARRAYSIZE(want), _users[0].sid);
        if (!want[0] || (_cred && _wcsicmp(_cred->Sid(), want) == 0)) return;
        for (DWORD i = 0; i < _userCount; i++)
        {
            if (_wcsicmp(_users[i].sid, want) != 0) continue;
            if (_cred) _cred->Release();
            _cred = new (std::nothrow) Credential(_shared, _users[i].sid, _users[i].qualified);
            Log(L"kutucuk kullanıcısı seçildi (%s)", _sessionSid[0] ? L"oturum kullanıcısı" : L"hedef SID");
            return;
        }
        Log(L"hedef kullanıcı bu ekrandaki listede yok");
    }

    struct UserEntry { WCHAR sid[192]; WCHAR qualified[320]; };
    static const DWORD MaxUsers = 16;
    UserEntry _users[MaxUsers]{};
    DWORD _userCount = 0;
    WCHAR _sessionSid[192]{};

    ~Provider()
    {
        if (_cred) _cred->Release();
        if (_shared) { _shared->SetEvents(nullptr, 0); _shared->Stop(); _shared->Release(); }
        DllRelease();
    }

    LONG _ref = 1;
    Shared* _shared = nullptr;
    Credential* _cred = nullptr;
};

HRESULT Provider::SetUserArray(ICredentialProviderUserArray* users)
{
    if (_cred) { _cred->Release(); _cred = nullptr; }
    _userCount = 0;
    _sessionSid[0] = 0;
    if (!users || !_shared) return S_OK;

    // Bu oturumun (kilitli) kullanıcısının SID'i. Önce oturum belirteci (SeTcbPrivilege ister; kilit ekranında her zaman
    // etkin olmayabilir), olmazsa oturumun kullanıcı adından (ayrıcalık gerektirmez). Microsoft hesaplarında da oturum
    // adı bağlı yerel hesaptır, SID'i aynıdır.
    WCHAR sessionSid[256] = L"";
    PCWSTR how = L"BULUNAMADI";
    DWORD session = 0;
    ProcessIdToSessionId(GetCurrentProcessId(), &session);
    HANDLE token = nullptr;
#ifdef CC_TEST
    // Test: açılış ekranı (oturumda kullanıcı yok) taklidi.
    if (GetEnvironmentVariableW(L"CC_TEST_NO_SESSION_USER", nullptr, 0)) session = 0xFFFFFFFF;
#endif
    if (WTSQueryUserToken(session, &token))
    {
        BYTE buf[512];
        DWORD cb = 0;
        if (GetTokenInformation(token, TokenUser, buf, sizeof(buf), &cb))
        {
            PWSTR s = nullptr;
            if (ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buf)->User.Sid, &s)) { StringCchCopyW(sessionSid, ARRAYSIZE(sessionSid), s); LocalFree(s); how = L"belirteçten"; }
        }
        CloseHandle(token);
    }
    if (!sessionSid[0])
    {
        PWSTR name = nullptr, domain = nullptr;
        DWORD cb = 0;
        if (WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, session, WTSUserName, &name, &cb) && name && name[0]
            && WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, session, WTSDomainName, &domain, &cb) && domain)
        {
            WCHAR account[512];
            BYTE sid[SECURITY_MAX_SID_SIZE];
            DWORD cbSid = sizeof(sid);
            WCHAR refDomain[256];
            DWORD cchRef = ARRAYSIZE(refDomain);
            SID_NAME_USE use;
            if (SUCCEEDED(StringCchPrintfW(account, ARRAYSIZE(account), L"%s\\%s", domain, name))
                && LookupAccountNameW(nullptr, account, sid, &cbSid, refDomain, &cchRef, &use) && use == SidTypeUser)
            {
                PWSTR s = nullptr;
                if (ConvertSidToStringSidW(sid, &s)) { StringCchCopyW(sessionSid, ARRAYSIZE(sessionSid), s); LocalFree(s); how = L"oturum adından"; }
            }
        }
        if (name) WTSFreeMemory(name);
        if (domain) WTSFreeMemory(domain);
    }

    DWORD count = 0;
    if (FAILED(users->GetCount(&count))) return S_OK;
    Log(L"SetUserArray: %lu kullanıcı, oturum SID %s", count, how);
    StringCchCopyW(_sessionSid, ARRAYSIZE(_sessionSid), sessionSid);
    for (DWORD i = 0; i < count && _userCount < MaxUsers; i++)
    {
        ICredentialProviderUser* u = nullptr;
        if (FAILED(users->GetAt(i, &u)) || !u) continue;
        PWSTR sid = nullptr;
        PWSTR qualified = nullptr;
        if (SUCCEEDED(u->GetSid(&sid)) && SUCCEEDED(u->GetStringValue(PKEY_Identity_QualifiedUserName, &qualified))
            && SUCCEEDED(StringCchCopyW(_users[_userCount].sid, ARRAYSIZE(_users[_userCount].sid), sid))
            && SUCCEEDED(StringCchCopyW(_users[_userCount].qualified, ARRAYSIZE(_users[_userCount].qualified), qualified)))
        {
            _userCount++;
        }
        CoTaskMemFree(sid);
        CoTaskMemFree(qualified);
        u->Release();
    }
    // Kilit ekranında kutucuk hemen hazırlanır; açılış ekranında istek gelince hedef SID'e göre seçilir.
    SelectUser();
    Log(L"SetUserArray: %lu kullanıcı listelendi, kutucuk %s", _userCount, _cred ? L"hazır" : L"istek bekleniyor");
    return S_OK;
}

// ── Sınıf fabrikası ve DLL girişleri ────────────────────────────────────────
class Factory : public IClassFactory
{
public:
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (riid == IID_IUnknown || riid == IID_IClassFactory) { *ppv = static_cast<IClassFactory*>(this); return S_OK; }
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* p = new (std::nothrow) Provider();
        if (!p) return E_OUTOFMEMORY;
        HRESULT hr = p->QueryInterface(riid, ppv);
        p->Release();
        return hr;
    }
    IFACEMETHODIMP LockServer(BOOL lock) override { if (lock) DllAddRef(); else DllRelease(); return S_OK; }
};

static Factory g_factory;

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    if (clsid != CLSID_CommandCenterProvider) return CLASS_E_CLASSNOTAVAILABLE;
    return g_factory.QueryInterface(riid, ppv);
}

STDAPI DllCanUnloadNow() { return g_refs > 0 ? S_FALSE : S_OK; }

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_hinst = module;
        DisableThreadLibraryCalls(module);
        WCHAR exe[MAX_PATH] = L"?";
        GetModuleFileNameW(nullptr, exe, ARRAYSIZE(exe));
        PCWSTR slash = wcsrchr(exe, L'\\');
        Log(L"yüklendi: %s", slash ? slash + 1 : exe);   // yükleyici kilidi altında: yalnızca kernel32
    }
    return TRUE;
}
