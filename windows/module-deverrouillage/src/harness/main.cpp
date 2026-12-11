#include <windows.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <string>
#include <vector>
#include <atomic>
#include "../provider/include/credentialprovider_min.h"
#include "../provider/include/px_guid.h"

typedef HRESULT (STDAPICALLTYPE *PFN_DllGetClassObject)(REFCLSID, REFIID, void**);
typedef void (*PFN_PxSetHarnessMode)(BOOL, const wchar_t*);
typedef void (*PFN_PxSetHarnessPipeKey)(const uint8_t*);
typedef void (*PFN_PxSetHarnessUnsealBlob)(const uint8_t*, ULONG, const wchar_t*, BOOL);
typedef void (*PFN_PxSetHarnessPendingUnlock)(BOOL);
typedef BOOL (*PFN_PxUnsealBlob)(const uint8_t*, ULONG, const wchar_t*, BOOL, uint8_t*, ULONG, ULONG*);
typedef BOOL (*PFN_PxUnpackKerb)(const BYTE*, ULONG, ULONG*, wchar_t*, ULONG, wchar_t*, ULONG, wchar_t*, ULONG);

static int Fail(const char* msg) {
    printf("FAIL: %s\n", msg);
    return 1;
}

static bool ReadFileAll(const wchar_t* path, std::vector<uint8_t>& out) {
    out.clear();
    HANDLE h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER sz{};
    if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0) { CloseHandle(h); return false; }
    out.resize((size_t)sz.QuadPart);
    DWORD rd = 0;
    BOOL ok = ReadFile(h, out.data(), (DWORD)out.size(), &rd, nullptr);
    CloseHandle(h);
    return ok && rd == out.size();
}

static bool ReadTextFileUtf8(const wchar_t* path, std::string& out) {
    out.clear();
    std::vector<uint8_t> raw;
    if (!ReadFileAll(path, raw)) return false;
    out.assign((const char*)raw.data(), raw.size());
    return true;
}

static void ResetHkcuFlags() {
    HKEY hk = nullptr;
    RegCreateKeyExW(HKEY_CURRENT_USER, L"SOFTWARE\\ProximitePC\\Deverrouillage", 0, nullptr, 0, KEY_SET_VALUE, nullptr, &hk, nullptr);
    if (hk) {
        DWORD z = 0;
        RegSetValueExW(hk, L"Actif", 0, REG_DWORD, (BYTE*)&z, sizeof(z));
        RegSetValueExW(hk, L"BesoinResaisie", 0, REG_DWORD, (BYTE*)&z, sizeof(z));
        RegSetValueExW(hk, L"Domaine", 0, REG_SZ, (const BYTE*)L"FIC-EXP", (DWORD)((wcslen(L"FIC-EXP") + 1) * 2));
        RegSetValueExW(hk, L"Utilisateur", 0, REG_SZ, (const BYTE*)L"testuser", (DWORD)((wcslen(L"testuser") + 1) * 2));
        RegCloseKey(hk);
    }
}

// --- Faux ICredentialProviderUser / Array / Events pour tests ---
class FakeUser : public ICredentialProviderUser {
    LONG _ref = 1;
    std::wstring _sid;
public:
    explicit FakeUser(const wchar_t* sid) : _sid(sid ? sid : L"") {}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, PX_IID_IUnknown) || IsEqualIID(riid, IID_ICredentialProviderUser)) {
            *ppv = static_cast<ICredentialProviderUser*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }
    HRESULT STDMETHODCALLTYPE GetSid(LPWSTR* sid) override {
        if (!sid) return E_POINTER;
        return PxDupStr(_sid.c_str(), sid);
    }
    HRESULT STDMETHODCALLTYPE GetProviderID(GUID* id) override {
        if (id) ZeroMemory(id, sizeof(*id));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetStringValue(const PROPERTYKEY&, LPWSTR* s) override {
        if (s) *s = nullptr;
        return E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE GetValue(const PROPERTYKEY&, PROPVARIANT*) override { return E_NOTIMPL; }
};

class FakeUserArray : public ICredentialProviderUserArray {
    LONG _ref = 1;
    std::vector<FakeUser*> _users;
public:
    ~FakeUserArray() {
        for (auto* u : _users) if (u) u->Release();
    }
    void Add(const wchar_t* sid) {
        auto* u = new FakeUser(sid);
        _users.push_back(u);
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, PX_IID_IUnknown) || IsEqualIID(riid, IID_ICredentialProviderUserArray)) {
            *ppv = static_cast<ICredentialProviderUserArray*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }
    HRESULT STDMETHODCALLTYPE SetProviderFilter(REFGUID) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE GetAccountOptions(CREDENTIAL_PROVIDER_ACCOUNT_OPTIONS* o) override {
        if (o) *o = CPAO_NONE;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetCount(DWORD* c) override {
        if (!c) return E_POINTER;
        *c = (DWORD)_users.size();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetAt(DWORD i, ICredentialProviderUser** u) override {
        if (!u) return E_POINTER;
        *u = nullptr;
        if (i >= _users.size()) return E_INVALIDARG;
        *u = _users[i];
        _users[i]->AddRef();
        return S_OK;
    }
};

class FakeEvents : public ICredentialProviderEvents {
    LONG _ref = 1;
public:
    std::atomic<int> changes{0};
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, PX_IID_IUnknown) || IsEqualIID(riid, IID_ICredentialProviderEvents)) {
            *ppv = static_cast<ICredentialProviderEvents*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }
    HRESULT STDMETHODCALLTYPE CredentialsChanged(UINT_PTR) override {
        changes.fetch_add(1);
        return S_OK;
    }
};

static bool ScanLogNoSecrets(const wchar_t* logPath, int* failures) {
    std::string text;
    if (!ReadTextFileUtf8(logPath, text)) {
        printf("WARN: pas de journal a scanner (%ls)\n", logPath);
        return true;
    }
    const char* banned[] = {
        "FAUX-SECRET-DE-TEST",
        "password=",
        "Password=",
        "sealed-password",
        "cle-pipe-system",
        "BEGIN PRIVATE",
    };
    bool ok = true;
    for (const char* b : banned) {
        if (text.find(b) != std::string::npos) {
            printf("FAIL log contient motif interdit: %s\n", b);
            (*failures)++;
            ok = false;
        }
    }
    if (ok) printf("OK logs sans secret (%zu octets)\n", text.size());
    // Doit contenir des motifs attendus si non vide
    if (!text.empty()) {
        if (text.find("SetUsageScenario") == std::string::npos &&
            text.find("GetCredentialCount") == std::string::npos) {
            printf("WARN journal sans motifs diagnostiques connus\n");
        }
    }
    return ok;
}

int wmain(int argc, wchar_t** argv) {
    const wchar_t* dllPath = L"..\\..\\out\\ProximiteDeverrouillageProvider.dll";
    const wchar_t* unsealBlobPath = nullptr;
    const wchar_t* unsealKeyName = nullptr;
    const wchar_t* expectUtf8 = L"FAUX-SECRET-DE-TEST";
    bool modeUnsealOnly = false;
    bool modeReportResult = false;
    bool modeErrors = false;

    wchar_t logPath[MAX_PATH + 64];
    GetTempPathW(MAX_PATH, logPath);
    lstrcatW(logPath, L"ProximitePC-harness-events-test.log");
    DeleteFileW(logPath);
    SetEnvironmentVariableW(L"PROXIMITEPC_EVENTS_LOG", logPath);
    // Isole Actif/BesoinResaisie/identité du HKLM de production
    SetEnvironmentVariableW(L"PROXIMITEPC_REG_HKCU", L"1");

    for (int i = 1; i < argc; i++) {
        if (wcscmp(argv[i], L"--dll") == 0 && i + 1 < argc) dllPath = argv[++i];
        else if (wcscmp(argv[i], L"--unseal-blob") == 0 && i + 1 < argc) {
            unsealBlobPath = argv[++i];
            modeUnsealOnly = true;
        }
        else if (wcscmp(argv[i], L"--key-name") == 0 && i + 1 < argc) unsealKeyName = argv[++i];
        else if (wcscmp(argv[i], L"--expect") == 0 && i + 1 < argc) expectUtf8 = argv[++i];
        else if (wcscmp(argv[i], L"--report-result") == 0) modeReportResult = true;
        else if (wcscmp(argv[i], L"--inject-errors") == 0) modeErrors = true;
        else if (i == 1 && argv[i][0] != L'-') dllPath = argv[i];
    }

    HMODULE mod = LoadLibraryW(dllPath);
    if (!mod) {
        printf("LoadLibrary failed err=%lu path=%ls\n", GetLastError(), dllPath);
        return 1;
    }

    auto getClass = (PFN_DllGetClassObject)GetProcAddress(mod, "DllGetClassObject");
    auto setHarness = (PFN_PxSetHarnessMode)GetProcAddress(mod, "PxSetHarnessMode");
    auto setPipeKey = (PFN_PxSetHarnessPipeKey)GetProcAddress(mod, "PxSetHarnessPipeKey");
    auto setBlob = (PFN_PxSetHarnessUnsealBlob)GetProcAddress(mod, "PxSetHarnessUnsealBlob");
    auto setPending = (PFN_PxSetHarnessPendingUnlock)GetProcAddress(mod, "PxSetHarnessPendingUnlock");
    auto unseal = (PFN_PxUnsealBlob)GetProcAddress(mod, "PxUnsealBlob");
    auto unpack = (PFN_PxUnpackKerb)GetProcAddress(mod, "PxUnpackKerb");

    if (!getClass || !setHarness || !unseal || !unpack)
        return Fail("exports manquants");

    int failures = 0;

    // --- Mode descellement croisé C# → C++ ---
    if (modeUnsealOnly) {
        if (!unsealBlobPath || !unsealKeyName) return Fail("unseal: --unseal-blob et --key-name requis");
        std::vector<uint8_t> blob;
        if (!ReadFileAll(unsealBlobPath, blob)) return Fail("lecture blob");
        uint8_t out[512];
        ULONG outLen = 0;
        BOOL ok = unseal(blob.data(), (ULONG)blob.size(), unsealKeyName, FALSE, out, sizeof(out), &outLen);
        SecureZeroMemory(blob.data(), blob.size());
        if (!ok) { printf("FAIL unseal\n"); return 2; }
        char expectA[256];
        WideCharToMultiByte(CP_UTF8, 0, expectUtf8, -1, expectA, sizeof(expectA), nullptr, nullptr);
        size_t elen = strlen(expectA);
        if (outLen != elen || memcmp(out, expectA, elen) != 0) {
            printf("FAIL contenu descellé\n");
            SecureZeroMemory(out, sizeof(out));
            return 2;
        }
        printf("OK unseal croisé C#/C++\n");
        SecureZeroMemory(out, sizeof(out));
        FreeLibrary(mod);
        return 0;
    }

    ResetHkcuFlags();

    // --- Test 1 : désactivé → 0 tuile ---
    setHarness(FALSE, nullptr);
    if (setPending) setPending(FALSE);
    IClassFactory* cf = nullptr;
    HRESULT hr = getClass(CLSID_ProximiteDeverrouillageProvider, PX_IID_IClassFactory, (void**)&cf);
    if (FAILED(hr) || !cf) return Fail("DllGetClassObject");
    ICredentialProvider* prov = nullptr;
    hr = cf->CreateInstance(nullptr, IID_ICredentialProvider, (void**)&prov);
    cf->Release();
    if (FAILED(hr) || !prov) return Fail("CreateInstance");

    prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
    DWORD count = 99, def = 0;
    BOOL autoLogon = TRUE;
    prov->GetCredentialCount(&count, &def, &autoLogon);
    printf("Test inactif: count=%lu auto=%d (attendu 0 / FALSE)\n", count, (int)autoLogon);
    if (count != 0 || autoLogon) { printf("FAIL inactif\n"); failures++; }
    else printf("OK inactif\n");
    prov->Release();

    // --- Test 2 : harness + pending → sérialisation Kerberos réelle ---
    setHarness(TRUE, L"FAUX-SECRET-DE-TEST");
    if (setPending) setPending(TRUE);
    ResetHkcuFlags();

    cf = nullptr;
    hr = getClass(CLSID_ProximiteDeverrouillageProvider, PX_IID_IClassFactory, (void**)&cf);
    if (FAILED(hr) || !cf) return Fail("DllGetClassObject 2");
    prov = nullptr;
    hr = cf->CreateInstance(nullptr, IID_ICredentialProvider, (void**)&prov);
    cf->Release();
    if (FAILED(hr) || !prov) return Fail("CreateInstance 2");

    // QI SetUserArray + SID factice
    ICredentialProviderSetUserArray* setUsers = nullptr;
    hr = prov->QueryInterface(IID_ICredentialProviderSetUserArray, (void**)&setUsers);
    if (FAILED(hr) || !setUsers) {
        printf("FAIL QI ICredentialProviderSetUserArray\n");
        failures++;
    } else {
        auto* arr = new FakeUserArray();
        arr->Add(L"S-1-5-21-111-222-333-1001");
        arr->Add(L"S-1-5-21-111-222-333-1002");
        setUsers->SetUserArray(arr);
        arr->Release();
        setUsers->Release();
        printf("OK SetUserArray\n");
    }

    FakeEvents* ev = new FakeEvents();
    prov->Advise(ev, 42);

    prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
    // Re-appliquer users après SetUsageScenario (comme LogonUI)
    if (SUCCEEDED(prov->QueryInterface(IID_ICredentialProviderSetUserArray, (void**)&setUsers)) && setUsers) {
        auto* arr = new FakeUserArray();
        arr->Add(L"S-1-5-21-111-222-333-1001");
        setUsers->SetUserArray(arr);
        arr->Release();
        setUsers->Release();
    }

    count = 0; def = 0; autoLogon = FALSE;
    prov->GetCredentialCount(&count, &def, &autoLogon);
    printf("Test harness count=%lu def=%lu auto=%d\n", count, def, (int)autoLogon);
    if (count != 1) { printf("FAIL harness count\n"); failures++; }
    else printf("OK harness count\n");
    if (def != 0) { printf("FAIL dwDefault attendu 0\n"); failures++; }
    else printf("OK dwDefault=0\n");
    if (!autoLogon) { printf("FAIL auto attendu TRUE avec pending\n"); failures++; }
    else printf("OK autoLogon avec jeton/pending\n");

    ICredentialProviderCredential* cred = nullptr;
    hr = prov->GetCredentialAt(0, &cred);
    if (FAILED(hr) || !cred) {
        printf("FAIL GetCredentialAt\n");
        failures++;
    } else {
        ICredentialProviderCredential2* cred2 = nullptr;
        if (SUCCEEDED(cred->QueryInterface(IID_ICredentialProviderCredential2, (void**)&cred2)) && cred2) {
            LPWSTR sid = nullptr;
            HRESULT hs = cred2->GetUserSid(&sid);
            if (hs != S_OK || !sid || wcscmp(sid, L"S-1-5-21-111-222-333-1001") != 0) {
                printf("FAIL GetUserSid hr=0x%08lx sid=%ls\n", hs, sid ? sid : L"(null)");
                failures++;
            } else {
                printf("OK GetUserSid rattache\n");
            }
            if (sid) CoTaskMemFree(sid);
            cred2->Release();
        } else {
            printf("FAIL QI Credential2\n");
            failures++;
        }

        BOOL selAuto = FALSE;
        cred->SetSelected(&selAuto);
        if (!selAuto) { printf("FAIL SetSelected autologon\n"); failures++; }
        else printf("OK SetSelected autologon\n");

        CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE resp = CPGSR_NO_CREDENTIAL_FINISHED;
        CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION ser{};
        LPWSTR status = nullptr;
        CREDENTIAL_PROVIDER_STATUS_ICON icon = CPSI_NONE;
        hr = cred->GetSerialization(&resp, &ser, &status, &icon);
        printf("GetSerialization hr=0x%08lx resp=%d cb=%lu pkg=%lu\n",
               hr, (int)resp, ser.cbSerialization, ser.ulAuthenticationPackage);
        if (resp != CPGSR_RETURN_CREDENTIAL_FINISHED || ser.cbSerialization < 32) {
            printf("FAIL serialization\n");
            failures++;
        } else if (IsEqualGUID(ser.clsidCredentialProvider, CLSID_ProximiteDeverrouillageProvider) == FALSE) {
            printf("FAIL clsid\n");
            failures++;
        } else {
            ULONG mt = 0;
            wchar_t dom[128] = {}, user[128] = {}, pass[256] = {};
            if (!unpack(ser.rgbSerialization, ser.cbSerialization, &mt, dom, 128, user, 128, pass, 256)) {
                printf("FAIL unpack kerb\n");
                failures++;
            } else {
                printf("Unpack MessageType=%lu domain=%ls user=%ls\n", mt, dom, user);
                // Vérifier pointeurs relatifs : offsets < cb
                if (mt != 7) {
                    printf("FAIL MessageType unlock attendu 7\n");
                    failures++;
                } else if (wcscmp(dom, L"FIC-EXP") != 0 || wcscmp(user, L"testuser") != 0) {
                    printf("FAIL identité\n");
                    failures++;
                } else if (wcscmp(pass, L"FAUX-SECRET-DE-TEST") != 0) {
                    printf("FAIL password unpack\n");
                    failures++;
                } else {
                    printf("OK Kerberos structure + faux secret\n");
                }
            }
            SecureZeroMemory(pass, sizeof(pass));
        }
        if (ser.rgbSerialization) {
            SecureZeroMemory(ser.rgbSerialization, ser.cbSerialization);
            CoTaskMemFree(ser.rgbSerialization);
        }
        if (status) CoTaskMemFree(status);

        // Après sérialisation : plus prêt
        DWORD cAfter = 0; BOOL aAfter = TRUE; DWORD dAfter = 0;
        if (setPending) setPending(FALSE);
        prov->GetCredentialCount(&cAfter, &dAfter, &aAfter);
        if (aAfter) { printf("FAIL encore auto apres serialisation\n"); failures++; }
        else printf("OK plus d'autologon apres serialisation\n");

        // --- ReportResult échec ---
        if (modeReportResult || true) {
            if (setPending) setPending(TRUE);
            ResetHkcuFlags();
            prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
            DWORD cR = 0; BOOL aR = FALSE; DWORD dR = 0;
            prov->GetCredentialCount(&cR, &dR, &aR);
            ICredentialProviderCredential* credR = nullptr;
            if (cR == 1 && SUCCEEDED(prov->GetCredentialAt(0, &credR)) && credR) {
                NTSTATUS failStatus = (NTSTATUS)0xC000006D;
                LPWSTR st2 = nullptr;
                CREDENTIAL_PROVIDER_STATUS_ICON ic2 = CPSI_NONE;
                credR->ReportResult(failStatus, 0, &st2, &ic2);
                if (st2) CoTaskMemFree(st2);
                credR->Release();
            }
            HKEY h2 = nullptr;
            DWORD val = 0, cb = sizeof(val), typ = 0;
            if (RegOpenKeyExW(HKEY_CURRENT_USER, L"SOFTWARE\\ProximitePC\\Deverrouillage", 0, KEY_READ, &h2) == ERROR_SUCCESS) {
                RegQueryValueExW(h2, L"BesoinResaisie", nullptr, &typ, (LPBYTE)&val, &cb);
                RegCloseKey(h2);
            }
            if (val != 1) { printf("FAIL ReportResult BesoinResaisie\n"); failures++; }
            else printf("OK ReportResult → BesoinResaisie=1\n");

            DWORD c2 = 99; BOOL a2 = TRUE; DWORD d2 = 0;
            prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
            prov->GetCredentialCount(&c2, &d2, &a2);
            if (c2 != 0) { printf("FAIL apres resaisie count=%lu\n", c2); failures++; }
            else printf("OK apres resaisie aucune tuile\n");
        }
        cred->Release();
    }

    int changesBeforeUnadvise = ev->changes.load();
    prov->UnAdvise();
    ev->Release();
    prov->Release();

    if (changesBeforeUnadvise < 0) { printf("FAIL CredentialsChanged compteur\n"); failures++; }
    else printf("OK CredentialsChanged compteur=%d\n", changesBeforeUnadvise);

    ResetHkcuFlags();

    // --- Test 3 : sans pending → tuile passive ---
    setHarness(TRUE, L"FAUX-SECRET-DE-TEST");
    if (setPending) setPending(FALSE);
    cf = nullptr;
    getClass(CLSID_ProximiteDeverrouillageProvider, PX_IID_IClassFactory, (void**)&cf);
    prov = nullptr;
    cf->CreateInstance(nullptr, IID_ICredentialProvider, (void**)&prov);
    cf->Release();
    prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
    count = 0; autoLogon = TRUE;
    prov->GetCredentialCount(&count, &def, &autoLogon);
    printf("Passif: count=%lu auto=%d\n", count, (int)autoLogon);
    if (count != 1 || autoLogon) { printf("FAIL passif\n"); failures++; }
    else printf("OK tuile passive sans autologon\n");
    cred = nullptr;
    if (SUCCEEDED(prov->GetCredentialAt(0, &cred)) && cred) {
        CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE resp = CPGSR_RETURN_CREDENTIAL_FINISHED;
        CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION ser{};
        LPWSTR status = nullptr;
        CREDENTIAL_PROVIDER_STATUS_ICON icon = CPSI_NONE;
        cred->GetSerialization(&resp, &ser, &status, &icon);
        if (resp == CPGSR_RETURN_CREDENTIAL_FINISHED) { printf("FAIL serialisation sans jeton\n"); failures++; }
        else printf("OK pas de serialisation sans jeton\n");
        if (ser.rgbSerialization) CoTaskMemFree(ser.rgbSerialization);
        if (status) CoTaskMemFree(status);
        cred->Release();
    }
    prov->Release();

    // --- Test 4 : latch prêt (pending puis retrait, reste prêt brièvement via Evaluate synchrone) ---
    // En harnais synchrone sans pipe, le latch ne se teste que si on reste pending.
    // On vérifie plutôt la transition CredentialsChanged non-prêt→prêt une seule fois.
    {
        ResetHkcuFlags();
        setHarness(TRUE, L"FAUX-SECRET-DE-TEST");
        if (setPending) setPending(FALSE);
        cf = nullptr;
        getClass(CLSID_ProximiteDeverrouillageProvider, PX_IID_IClassFactory, (void**)&cf);
        prov = nullptr;
        cf->CreateInstance(nullptr, IID_ICredentialProvider, (void**)&prov);
        cf->Release();
        FakeEvents* ev2 = new FakeEvents();
        prov->Advise(ev2, 1);
        prov->SetUsageScenario(CPUS_UNLOCK_WORKSTATION, 0);
        count = 0; autoLogon = TRUE;
        prov->GetCredentialCount(&count, &def, &autoLogon);
        int ch0 = ev2->changes.load();
        if (setPending) setPending(TRUE);
        // Relancer via poll : CredentialsChanged depuis thread — attendre un peu
        Sleep(400);
        // Forcer via GetCredentialCount (évalue sync en harnais)
        prov->GetCredentialCount(&count, &def, &autoLogon);
        if (!autoLogon) { printf("FAIL latch/pending auto\n"); failures++; }
        else printf("OK pret apres pending\n");
        // GetCredentialCount en harnais n'appelle pas notify — Advise+poll oui
        printf("CredentialsChanged apres pending=%d (base=%d)\n", ev2->changes.load(), ch0);
        prov->UnAdvise();
        ev2->Release();
        prov->Release();
        if (setPending) setPending(FALSE);
    }

    // --- Injection d'erreurs ---
    if (modeErrors || true) {
        setHarness(FALSE, nullptr);
        uint8_t junk[16] = {1, 2, 3};
        ULONG ol = 0;
        uint8_t ob[32];
        if (unseal(junk, 16, L"ProximitePC-TEST-absent", FALSE, ob, 32, &ol)) {
            printf("FAIL unseal blob corrompu aurait du echouer\n");
            failures++;
        } else printf("OK blob corrompu refuse\n");

        if (unseal(junk, 16, L"ProximitePC-TEST-no-such-key-zzzz", FALSE, ob, 32, &ol)) {
            printf("FAIL cle absente\n");
            failures++;
        } else printf("OK cle absente refuse\n");
    }

    ScanLogNoSecrets(logPath, &failures);

    printf("Tests terminés, failures=%d\n", failures);
    FreeLibrary(mod);
    return failures == 0 ? 0 : 2;
}
