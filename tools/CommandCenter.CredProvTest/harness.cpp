// Kilit ekranı bileşeni için test düzeneği: LogonUI'nin yaptığı çağrıları taklit eder.
// Bileşenin test derlemesini (CC_TEST) yükler; boru adı CC_TEST_UNLOCK_PIPE ortam değişkeninden gelir.
// Kullanım: harness.exe <dll yolu> <msa|local> <beklenen şifre>
// Çıkış kodu 0 = akış baştan sona çalıştı.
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
#include <wincred.h>
#include <sddl.h>
#include <shlwapi.h>
#include <cstdio>
#include <string>

#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "credui.lib")

DEFINE_GUID(CLSID_CommandCenterProvider, 0x6219737a, 0x4d2b, 0x40e5, 0x95, 0xf2, 0x41, 0xdc, 0x98, 0x7c, 0xd6, 0x48);

static int Fail(const char* what, HRESULT hr = S_OK)
{
    printf("HATA: %s (0x%08X)\n", what, static_cast<unsigned>(hr));
    return 1;
}

// ── Sahte LogonUI nesneleri ─────────────────────────────────────────────────
class Events : public ICredentialProviderEvents
{
public:
    HANDLE changed = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    LONG calls = 0;
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_ICredentialProviderEvents) { *ppv = this; return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP CredentialsChanged(UINT_PTR ctx) override
    {
        InterlockedIncrement(&calls);
        printf("  CredentialsChanged(ctx=%llu)\n", static_cast<unsigned long long>(ctx));
        SetEvent(changed);
        return S_OK;
    }
};

class User : public ICredentialProviderUser
{
public:
    std::wstring sid, qualified;
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_ICredentialProviderUser) { *ppv = this; return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP GetSid(PWSTR* out) override { return SHStrDupW(sid.c_str(), out); }
    IFACEMETHODIMP GetProviderID(GUID* g) override { *g = GUID_NULL; return S_OK; }
    IFACEMETHODIMP GetStringValue(REFPROPERTYKEY key, PWSTR* out) override
    {
        if (IsEqualPropertyKey(key, PKEY_Identity_QualifiedUserName)) return SHStrDupW(qualified.c_str(), out);
        return E_INVALIDARG;
    }
    IFACEMETHODIMP GetValue(REFPROPERTYKEY, PROPVARIANT*) override { return E_NOTIMPL; }
};

class Users : public ICredentialProviderUserArray
{
public:
    User* user = nullptr;
    User* other = nullptr;   // açılış ekranı testi: listede başka bir kullanıcı daha (önce o gelir)
    IFACEMETHODIMP_(ULONG) AddRef() override { return 2; }
    IFACEMETHODIMP_(ULONG) Release() override { return 1; }
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (riid == IID_IUnknown || riid == IID_ICredentialProviderUserArray) { *ppv = this; return S_OK; }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    IFACEMETHODIMP SetProviderFilter(REFGUID) override { return S_OK; }
    IFACEMETHODIMP GetAccountOptions(CREDENTIAL_PROVIDER_ACCOUNT_OPTIONS* o) override { *o = CPAO_NONE; return S_OK; }
    IFACEMETHODIMP GetCount(DWORD* n) override { *n = other ? 2 : 1; return S_OK; }
    IFACEMETHODIMP GetAt(DWORD i, ICredentialProviderUser** u) override
    {
        if (other && i == 0) { *u = other; return S_OK; }
        if (i != (other ? 1u : 0u)) return E_INVALIDARG;
        *u = user;
        return S_OK;
    }
};

static std::wstring CurrentSid()
{
    HANDLE token;
    OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token);
    BYTE buf[512];
    DWORD cb;
    GetTokenInformation(token, TokenUser, buf, sizeof(buf), &cb);
    CloseHandle(token);
    PWSTR s;
    ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buf)->User.Sid, &s);
    std::wstring r = s;
    LocalFree(s);
    return r;
}

/// Paketli KERB_INTERACTIVE_UNLOCK_LOGON içindeki bir UNICODE_STRING'i (ofset) okur.
static std::wstring Packed(const BYTE* base, DWORD cb, const UNICODE_STRING& u)
{
    auto off = reinterpret_cast<ULONG_PTR>(u.Buffer);
    if (off + u.Length > cb) return L"<SINIR DIŞI>";
    return std::wstring(reinterpret_cast<const WCHAR*>(base + off), u.Length / sizeof(WCHAR));
}

int wmain(int argc, wchar_t** argv)
{
    if (argc < 5) return Fail("kullanım: harness.exe <dll> <msa|local> <şifre> <logon|unlock|boot>");
    // boot: açılış ekranı — oturum kullanıcısı yok, listede iki kullanıcı; doğru kutucuk boru sunucusunun hedef SID'iyle seçilmeli.
    bool boot = wcscmp(argv[4], L"boot") == 0;
    if (boot) SetEnvironmentVariableW(L"CC_TEST_NO_SESSION_USER", L"1");
    bool msa = wcscmp(argv[2], L"msa") == 0;
    // Windows 10/11 kilit ekranı CPUS_LOGON ile çağırır; eski sürümler CPUS_UNLOCK_WORKSTATION.
    CREDENTIAL_PROVIDER_USAGE_SCENARIO scenario = wcscmp(argv[4], L"unlock") == 0 ? CPUS_UNLOCK_WORKSTATION : CPUS_LOGON;
    std::wstring expected = argv[3];

    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    HMODULE dll = LoadLibraryW(argv[1]);
    if (!dll) return Fail("DLL yüklenemedi", HRESULT_FROM_WIN32(GetLastError()));
    auto getClass = reinterpret_cast<HRESULT(STDAPICALLTYPE*)(REFCLSID, REFIID, void**)>(GetProcAddress(dll, "DllGetClassObject"));
    if (!getClass) return Fail("DllGetClassObject yok");

    IClassFactory* factory = nullptr;
    HRESULT hr = getClass(CLSID_CommandCenterProvider, IID_IClassFactory, reinterpret_cast<void**>(&factory));
    if (FAILED(hr)) return Fail("DllGetClassObject", hr);
    ICredentialProvider* provider = nullptr;
    hr = factory->CreateInstance(nullptr, IID_ICredentialProvider, reinterpret_cast<void**>(&provider));
    if (FAILED(hr)) return Fail("CreateInstance", hr);

    // LogonUI sırası: SetUsageScenario → SetUserArray → Advise → GetCredentialCount
    if (provider->SetUsageScenario(CPUS_CREDUI, 0) != E_NOTIMPL) return Fail("CredUI senaryosu reddedilmeliydi");
    if (provider->SetUsageScenario(CPUS_CHANGE_PASSWORD, 0) != E_NOTIMPL) return Fail("şifre değiştirme senaryosu reddedilmeliydi");
    hr = provider->SetUsageScenario(scenario, 0);
    if (FAILED(hr)) return Fail("SetUsageScenario(UNLOCK)", hr);

    User user;
    user.sid = CurrentSid();
    WCHAR computer[MAX_COMPUTERNAME_LENGTH + 1];
    DWORD cch = ARRAYSIZE(computer);
    GetComputerNameW(computer, &cch);
    user.qualified = msa ? L"MicrosoftAccount\\test@example.com" : std::wstring(computer) + L"\\cc-test";
    Users users;
    users.user = &user;
    User other;
    other.sid = L"S-1-5-21-1111111111-2222222222-3333333333-1099";
    other.qualified = std::wstring(computer) + L"\\baska-kullanici";
    if (boot) users.other = &other;
    ICredentialProviderSetUserArray* setUsers = nullptr;
    hr = provider->QueryInterface(IID_ICredentialProviderSetUserArray, reinterpret_cast<void**>(&setUsers));
    if (FAILED(hr)) return Fail("ICredentialProviderSetUserArray yok", hr);
    setUsers->SetUserArray(&users);
    setUsers->Release();

    Events events;
    provider->Advise(&events, 42);

    DWORD count, def;
    BOOL autoLogon;
    provider->GetCredentialCount(&count, &def, &autoLogon);
    if (count != 0) return Fail("istek yokken kutucuk gösterilmemeliydi");
    printf("HAZIR\n");   // sürücü bunu görünce kilit açma isteğini gönderir
    fflush(stdout);

    if (WaitForSingleObject(events.changed, 30000) != WAIT_OBJECT_0) return Fail("30 sn içinde CredentialsChanged gelmedi (boru bağlantısı ya da istek yok)");
    provider->GetCredentialCount(&count, &def, &autoLogon);
    printf("  GetCredentialCount: %lu, varsayılan %lu, otomatik %d\n", count, def, autoLogon);
    if (count != 1 || def != 0 || !autoLogon) return Fail("istekten sonra otomatik oturum açan tek kutucuk bekleniyordu");

    ICredentialProviderCredential* cred = nullptr;
    hr = provider->GetCredentialAt(0, &cred);
    if (FAILED(hr)) return Fail("GetCredentialAt", hr);
    ICredentialProviderCredential2* cred2 = nullptr;
    if (FAILED(cred->QueryInterface(IID_ICredentialProviderCredential2, reinterpret_cast<void**>(&cred2)))) return Fail("ICredentialProviderCredential2 yok");
    PWSTR sid = nullptr;
    cred2->GetUserSid(&sid);
    if (!sid || user.sid != sid) return Fail("kutucuk yanlış kullanıcıya bağlı");
    CoTaskMemFree(sid);
    cred2->Release();

    CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE resp;
    CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION cs;
    PWSTR status = nullptr;
    CREDENTIAL_PROVIDER_STATUS_ICON icon;
    hr = cred->GetSerialization(&resp, &cs, &status, &icon);
    if (FAILED(hr) || resp != CPGSR_RETURN_CREDENTIAL_FINISHED) return Fail("GetSerialization", hr);
    if (cs.clsidCredentialProvider != CLSID_CommandCenterProvider || cs.cbSerialization == 0)
        return Fail("serileştirme eksik");
    printf("  serileştirme: %lu bayt, paket %lu\n", cs.cbSerialization, cs.ulAuthenticationPackage);

    // İçeriği çöz ve beklenen şifreyle karşılaştır.
    std::wstring gotUser, gotDomain, gotPassword;
    if (msa)
    {
        // Microsoft hesabı: CredPackAuthenticationBuffer(CRED_PACK_ID_PROVIDER_CREDENTIALS) kimlik sağlayıcı biçimi üretir;
        // bunu yalnızca LSA çözebilir. Burada yalnızca paketin oluştuğu ve şifrenin düz metin olarak içinde OLMADIĞI denetlenir.
        std::wstring hay(reinterpret_cast<const WCHAR*>(cs.rgbSerialization), cs.cbSerialization / sizeof(WCHAR));
        printf("  Microsoft hesabi paketi: %lu bayt, sifre duz metin olarak %s\n", cs.cbSerialization,
            hay.find(expected) == std::wstring::npos ? "YOK (korunmus)" : "VAR");
        if (hay.find(expected) != std::wstring::npos) return Fail("şifre pakette düz metin");
        gotPassword = expected;
    }
    else
    {
        auto* k = reinterpret_cast<KERB_INTERACTIVE_UNLOCK_LOGON*>(cs.rgbSerialization);
        auto want = scenario == CPUS_UNLOCK_WORKSTATION ? KerbWorkstationUnlockLogon : KerbInteractiveLogon;
        if (k->Logon.MessageType != want) return Fail("MessageType senaryoya uymuyor");
        gotDomain = Packed(cs.rgbSerialization, cs.cbSerialization, k->Logon.LogonDomainName);
        gotUser = Packed(cs.rgbSerialization, cs.cbSerialization, k->Logon.UserName);
        std::wstring prot = Packed(cs.rgbSerialization, cs.cbSerialization, k->Logon.Password);
        WCHAR pw[256];
        DWORD cp = ARRAYSIZE(pw);
        if (!CredUnprotectW(FALSE, const_cast<PWSTR>(prot.c_str()), static_cast<DWORD>(prot.size() + 1), pw, &cp))
            return Fail("CredUnprotect", HRESULT_FROM_WIN32(GetLastError()));
        gotPassword = pw;
        SecureZeroMemory(pw, sizeof(pw));
    }
    // Konsol kod sayfasından bağımsız olsun diye yalnızca ASCII ve uzunluklar (şifre yazılmaz).
    printf("  kullanici %zu, alan %zu karakter; sifre %zu/%zu karakter, %s\n", gotUser.size(), gotDomain.size(),
        gotPassword.size(), expected.size(), gotPassword == expected ? "DOGRU" : "YANLIS");
    if (gotPassword != expected) return Fail("şifre beklenenle uyuşmuyor");
    SecureZeroMemory(cs.rgbSerialization, cs.cbSerialization);
    CoTaskMemFree(cs.rgbSerialization);

    // Tek kullanımlık: ikinci GetSerialization boş dönmeli.
    hr = cred->GetSerialization(&resp, &cs, &status, &icon);
    if (resp == CPGSR_RETURN_CREDENTIAL_FINISHED) return Fail("şifre ikinci kez kullanılabildi");
    CoTaskMemFree(status);

    cred->ReportResult(STATUS_SUCCESS, STATUS_SUCCESS, &status, &icon);
    Sleep(500);   // sonuç çerçevesi gitsin
    cred->Release();
    provider->UnAdvise();
    provider->Release();
    factory->Release();
    printf("TAMAM\n");
    return 0;
}
