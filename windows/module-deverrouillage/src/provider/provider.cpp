#include "include/credentialprovider_min.h"
#include "include/px_guid.h"
#include "include/px_common.h"
#include <new>
#include <vector>
#include <mutex>
// NotifyReadyTransition hors du lock : LogonUI peut réentrer GetCredentialCount.
// Autologon 1.7.0 : dwDefault=NO_DEFAULT tant que non armé ; latch _autoLogonArmed ; journal force.

enum FieldId : DWORD {
    FI_TITLE = 0,
    FI_SUBTITLE = 1,
    FI_SUBMIT = 2,
    FI_COUNT = 3,
};

static const wchar_t* kTitle = L"Proximité PC";
static const wchar_t* kSubtitle = L"Déverrouillage automatique si le téléphone est proche";

// llvm-mingw : pas de SEH __try/__except fiable avec C++ — try/catch C++ partout.
// shortcut: SEH si bascule MSVC, pour pièges matériels hors exceptions C++.

class Credential;

class Provider : public ICredentialProvider, public ICredentialProviderSetUserArray {
    LONG _ref = 1;
    CREDENTIAL_PROVIDER_USAGE_SCENARIO _cpus = CPUS_INVALID;
    bool _scenarioOk = false;
    ICredentialProviderEvents* _events = nullptr;
    UINT_PTR _adviseCtx = 0;
    HANDLE _pollThread = nullptr;
    HANDLE _stopEvent = nullptr;
    std::atomic<bool> _readyAuto{false};
    std::atomic<bool> _unsealOk{false};
    /** Latch autologon : reste vrai jusqu'à GetSerialization / UnAdvise (indépendant du pipe). */
    std::atomic<bool> _autoLogonArmed{false};
    ULONGLONG _readyUntilMs = 0;
    ULONGLONG _renotifyAtMs = 0;
    bool _pipeKeyOk = false;
    uint8_t _cachedPipeKey[32] = {};
    std::wstring _cachedDomain;
    std::wstring _cachedUser;
    std::vector<wchar_t> _cachedPassword; // effacé SecureZeroMemory
    std::wstring _matchedUserSid; // SID tuile (SetUserArray)
    std::mutex _mu;

public:
    Provider() = default;
    ~Provider() {
        StopPollThread();
        ClearSecret();
        if (_events) { _events->Release(); _events = nullptr; }
    }

    void ClearSecret() {
        std::lock_guard<std::mutex> lock(_mu);
        ClearSecretUnlocked();
    }

    void ClearSecretUnlocked() {
        if (!_cachedPassword.empty()) {
            px::SecureWipe(_cachedPassword.data(), _cachedPassword.size() * sizeof(wchar_t));
            _cachedPassword.clear();
        }
        if (_pipeKeyOk) {
            px::SecureWipe(_cachedPipeKey, sizeof(_cachedPipeKey));
            _pipeKeyOk = false;
        }
        _unsealOk.store(false);
        _readyAuto.store(false);
        _autoLogonArmed.store(false);
        _readyUntilMs = 0;
        _renotifyAtMs = 0;
    }

    void ArmAutoLogonUnlocked() {
        _autoLogonArmed.store(true);
        // 2ᵉ CredentialsChanged ~400 ms plus tard (LogonUI parfois sourd au 1ᵉʳ).
        _renotifyAtMs = GetTickCount64() + 400;
    }

    void NotifyReadyTransition(bool wasReady, bool nowReady) {
        if (wasReady == nowReady) return;
        if (_events) {
            _events->CredentialsChanged(_adviseCtx);
            px::LogEventf(L"INFO", L"CredentialsChanged", true,
                          L"transition %s->%s",
                          wasReady ? L"pret" : L"non-pret",
                          nowReady ? L"pret" : L"non-pret");
        }
    }

    void MaybeRenotifyArmed() {
        if (!_autoLogonArmed.load() || _renotifyAtMs == 0) return;
        if (GetTickCount64() < _renotifyAtMs) return;
        _renotifyAtMs = 0;
        if (_events) {
            _events->CredentialsChanged(_adviseCtx);
            px::LogEvent(L"INFO", L"CredentialsChanged", L"renotify-autologon", true);
        }
    }

    bool IsAutoLogonReady() const {
        return _autoLogonArmed.load() && _readyAuto.load() && _unsealOk.load();
    }

    static DWORD WINAPI PollThreadProc(LPVOID param) {
        auto* self = static_cast<Provider*>(param);
        try {
            while (self->_stopEvent &&
                   WaitForSingleObject(self->_stopEvent, 150) == WAIT_TIMEOUT) {
                self->TryRefreshFromPipe();
                self->MaybeRenotifyArmed();
            }
        } catch (...) {
        }
        return 0;
    }

    void StartPollThread() {
        if (_pollThread) return;
        _stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!_stopEvent) return;
        _pollThread = CreateThread(nullptr, 0, PollThreadProc, this, 0, nullptr);
        if (!_pollThread) {
            CloseHandle(_stopEvent);
            _stopEvent = nullptr;
        }
    }

    void StopPollThread() {
        if (_stopEvent) SetEvent(_stopEvent);
        if (_pollThread) {
            WaitForSingleObject(_pollThread, 2000);
            CloseHandle(_pollThread);
            _pollThread = nullptr;
        }
        if (_stopEvent) {
            CloseHandle(_stopEvent);
            _stopEvent = nullptr;
        }
    }

    bool EnsurePipeKeyUnlocked() {
        if (_pipeKeyOk) return true;
        LONG nte = 0;
        if (!px::LoadSystemPipeKey(_cachedPipeKey, &nte)) {
            px::LogEventf(L"WARN", L"LoadSystemPipeKey", false, L"echec code=%ld", nte);
            return false;
        }
        _pipeKeyOk = true;
        px::LogEvent(L"INFO", L"LoadSystemPipeKey", L"ok", true);
        return true;
    }

    bool EnsureUnsealedPasswordUnlocked() {
        if (_unsealOk.load() && !_cachedPassword.empty())
            return true;

        std::vector<uint8_t> utf8;
        const wchar_t* step = nullptr;
        LONG code = 0;
        bool unsealed = false;

        if (px::IsHarnessMode()) {
            unsealed = px::UnsealPasswordFromDisk(utf8, &step, &code);
            if (!unsealed) {
                const wchar_t* fs = px::HarnessFakeSecret();
                size_t n = wcslen(fs);
                if (!_cachedPassword.empty()) {
                    px::SecureWipe(_cachedPassword.data(), _cachedPassword.size() * sizeof(wchar_t));
                    _cachedPassword.clear();
                }
                _cachedPassword.assign(fs, fs + n + 1);
                unsealed = true;
                px::LogEvent(L"INFO", L"UnsealPasswordFromDisk", L"harness-faux-secret", true);
            }
        } else {
            unsealed = px::UnsealPasswordFromDisk(utf8, &step, &code);
        }

        if (!unsealed) {
            px::LogEventf(L"WARN", L"UnsealPasswordFromDisk", true,
                          L"echec etape=%s code=0x%08lx", step ? step : L"?", code);
            return false;
        }

        if (!utf8.empty()) {
            int wlen = MultiByteToWideChar(CP_UTF8, 0, (LPCSTR)utf8.data(), (int)utf8.size(), nullptr, 0);
            if (wlen <= 0) {
                px::SecureWipe(utf8.data(), utf8.size());
                px::LogEvent(L"WARN", L"UnsealPasswordFromDisk", L"echec utf8->utf16", true);
                return false;
            }
            if (!_cachedPassword.empty()) {
                px::SecureWipe(_cachedPassword.data(), _cachedPassword.size() * sizeof(wchar_t));
                _cachedPassword.clear();
            }
            _cachedPassword.resize((size_t)wlen + 1);
            MultiByteToWideChar(CP_UTF8, 0, (LPCSTR)utf8.data(), (int)utf8.size(),
                                _cachedPassword.data(), wlen);
            _cachedPassword[wlen] = 0;
            px::SecureWipe(utf8.data(), utf8.size());
        }

        std::wstring d, u;
        if (!px::ReadConfiguredIdentity(d, u)) {
            d = L"FIC-EXP";
            u = L"testuser";
            if (px::IsHarnessMode()) {
                wchar_t user[128];
                DWORD n = 128;
                GetUserNameW(user, &n);
                u = user;
            }
        }
        _cachedDomain = d;
        _cachedUser = u;
        _unsealOk.store(true);
        px::LogEvent(L"INFO", L"UnsealPasswordFromDisk", L"ok", true);
        return true;
    }

    bool EvaluateUnlockReady(bool notify) {
        bool wasReady = false;
        bool nowReady = false;
        bool doNotify = false;
        try {
            {
                std::lock_guard<std::mutex> lock(_mu);
                wasReady = _readyAuto.load();
                const ULONGLONG now = GetTickCount64();
                const bool inLatch = wasReady && _readyUntilMs != 0 && now < _readyUntilMs;

                if (px::IsResaisieRequired()) {
                    ClearSecretUnlocked();
                    nowReady = false;
                    doNotify = notify && wasReady;
                } else if (!px::IsHarnessMode() && !px::IsProviderActive()) {
                    ClearSecretUnlocked();
                    nowReady = false;
                    doNotify = notify && wasReady;
                } else if (px::IsHarnessMode() && px::HarnessHasPendingUnlock() && !EnsurePipeKeyUnlocked()) {
                    if (!EnsureUnsealedPasswordUnlocked()) {
                        ClearSecretUnlocked();
                        nowReady = false;
                        doNotify = notify && wasReady;
                    } else {
                        _readyAuto.store(true);
                        _readyUntilMs = now + px::kReadyLatchMs;
                        ArmAutoLogonUnlocked();
                        nowReady = true;
                        doNotify = notify && !wasReady;
                    }
                } else if (!EnsurePipeKeyUnlocked()) {
                    if (inLatch) {
                        nowReady = true;
                    } else {
                        ClearSecretUnlocked();
                        nowReady = false;
                        doNotify = notify && wasReady;
                    }
                } else {
                    std::vector<uint8_t> tok;
                    DWORD pipeErr = 0;
                    if (!px::TryReadFreshUnlockToken(tok, px::kPipeTimeoutMs, &pipeErr)) {
                        px::LogEventf(L"INFO", L"lecture-pipe", false, L"echec GetLastError=%lu", pipeErr);
                        if (inLatch) {
                            nowReady = true;
                        } else if (wasReady) {
                            ClearSecretUnlocked();
                            nowReady = false;
                            doNotify = notify;
                        } else {
                            nowReady = false;
                        }
                    } else {
                        px::LogEvent(L"INFO", L"lecture-pipe", L"ok", false);
                        px::TokenFail fail = px::TokenFail::Ok;
                        int64_t deltaMs = 0;
                        if (!px::ValidateUnlockToken(tok.data(), tok.size(), _cachedPipeKey, &fail, &deltaMs)) {
                            px::LogEventf(L"INFO", L"ValidateUnlockToken", false,
                                          L"motif=%s deltaMs=%d", px::TokenFailName(fail), (int)deltaMs);
                            px::SecureWipe(tok.data(), tok.size());
                            if (inLatch) {
                                nowReady = true;
                            } else if (wasReady) {
                                ClearSecretUnlocked();
                                nowReady = false;
                                doNotify = notify;
                            } else {
                                nowReady = false;
                            }
                        } else {
                            px::LogEventf(L"INFO", L"ValidateUnlockToken", false,
                                          L"motif=ok deltaMs=%d", (int)deltaMs);
                            px::SecureWipe(tok.data(), tok.size());
                            if (!EnsureUnsealedPasswordUnlocked()) {
                                if (inLatch) {
                                    nowReady = true;
                                } else {
                                    ClearSecretUnlocked();
                                    nowReady = false;
                                    doNotify = notify && wasReady;
                                }
                            } else {
                                nowReady = _unsealOk.load() && !_cachedPassword.empty();
                                _readyAuto.store(nowReady);
                                if (nowReady) {
                                    _readyUntilMs = GetTickCount64() + px::kReadyLatchMs;
                                    ArmAutoLogonUnlocked();
                                } else {
                                    _readyUntilMs = 0;
                                }
                                doNotify = notify && (wasReady != nowReady);
                            }
                        }
                    }
                }
            }
            if (doNotify) NotifyReadyTransition(wasReady, nowReady);
            return nowReady;
        } catch (...) {
            bool was = _readyAuto.load();
            ClearSecret();
            if (notify) NotifyReadyTransition(was, false);
            return false;
        }
    }

    void TryRefreshFromPipe() {
        EvaluateUnlockReady(true);
    }

    void ResolveUserSidFromArray(ICredentialProviderUserArray* users) {
        _matchedUserSid.clear();
        if (!users) {
            px::LogEvent(L"INFO", L"SetUserArray", L"users=null sid=non", true);
            return;
        }
        DWORD count = 0;
        users->GetCount(&count);

        std::wstring wantSid;
        bool haveWant = px::LookupConfiguredAccountSid(wantSid);

        for (DWORD i = 0; i < count; i++) {
            ICredentialProviderUser* u = nullptr;
            if (FAILED(users->GetAt(i, &u)) || !u) continue;
            LPWSTR sid = nullptr;
            HRESULT hr = u->GetSid(&sid);
            if (SUCCEEDED(hr) && sid) {
                if (!haveWant || _wcsicmp(sid, wantSid.c_str()) == 0) {
                    _matchedUserSid = sid;
                    CoTaskMemFree(sid);
                    u->Release();
                    if (haveWant) break;
                    // sans SID configuré résolu : prendre le premier
                    break;
                }
                CoTaskMemFree(sid);
            }
            u->Release();
        }

        // Fallback : LookupAccountName seul si tableau sans match
        if (_matchedUserSid.empty() && haveWant)
            _matchedUserSid = wantSid;

        px::LogEventf(L"INFO", L"SetUserArray", true,
                      L"nb=%lu sid=%s", count, _matchedUserSid.empty() ? L"non" : L"oui");
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        try {
            if (IsEqualIID(riid, PX_IID_IUnknown) || IsEqualIID(riid, IID_ICredentialProvider)) {
                *ppv = static_cast<ICredentialProvider*>(this);
                AddRef();
                return S_OK;
            }
            if (IsEqualIID(riid, IID_ICredentialProviderSetUserArray)) {
                *ppv = static_cast<ICredentialProviderSetUserArray*>(this);
                AddRef();
                return S_OK;
            }
        } catch (...) {
            *ppv = nullptr;
        }
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }

    HRESULT STDMETHODCALLTYPE SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, DWORD) override {
        try {
            _cpus = cpus;
            _scenarioOk = false;
            ClearSecret();
            px::LogEventf(L"INFO", L"SetUsageScenario", true, L"cpus=%u", (unsigned)cpus);
            if (cpus != CPUS_UNLOCK_WORKSTATION && cpus != CPUS_LOGON)
                return E_NOTIMPL;
            if (px::IsResaisieRequired()) {
                px::LogEvent(L"INFO", L"SetUsageScenario", L"resaisie requise — aucune tuile", true);
                return S_OK;
            }
            if (px::IsHarnessMode() || px::IsProviderActive())
                _scenarioOk = true;
            else
                px::LogEvent(L"INFO", L"SetUsageScenario", L"inactif — aucune tuile", true);
            return S_OK;
        } catch (...) {
            _scenarioOk = false;
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE SetSerialization(const CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION*) override {
        return E_NOTIMPL;
    }

    HRESULT STDMETHODCALLTYPE SetUserArray(ICredentialProviderUserArray* users) override {
        try {
            ResolveUserSidFromArray(users);
            return S_OK;
        } catch (...) {
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE Advise(ICredentialProviderEvents* pcpe, UINT_PTR upAdviseContext) override {
        try {
            if (_events) { _events->Release(); _events = nullptr; }
            _events = pcpe;
            _adviseCtx = upAdviseContext;
            if (_events) _events->AddRef();
            px::LogEvent(L"INFO", L"Advise", L"ok", true);
            StartPollThread();
            return S_OK;
        } catch (...) {
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE UnAdvise(void) override {
        try {
            StopPollThread();
            if (_events) { _events->Release(); _events = nullptr; }
            ClearSecret();
            px::LogEvent(L"INFO", L"UnAdvise", L"ok", true);
            return S_OK;
        } catch (...) {
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE GetFieldDescriptorCount(DWORD* pdwCount) override {
        if (!pdwCount) return E_POINTER;
        *pdwCount = FI_COUNT;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFieldDescriptorAt(DWORD dwIndex, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** ppcpfd) override {
        if (!ppcpfd) return E_POINTER;
        *ppcpfd = nullptr;
        if (dwIndex >= FI_COUNT) return E_INVALIDARG;
        CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR* fd =
            (CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR*)CoTaskMemAlloc(sizeof(CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR));
        if (!fd) return E_OUTOFMEMORY;
        ZeroMemory(fd, sizeof(*fd));
        fd->dwFieldID = dwIndex;
        switch (dwIndex) {
        case FI_TITLE: fd->cpft = CPFT_LARGE_TEXT; PxDupStr(kTitle, &fd->pszLabel); break;
        case FI_SUBTITLE: fd->cpft = CPFT_SMALL_TEXT; PxDupStr(kSubtitle, &fd->pszLabel); break;
        case FI_SUBMIT: fd->cpft = CPFT_SUBMIT_BUTTON; PxDupStr(L"Déverrouiller", &fd->pszLabel); break;
        }
        *ppcpfd = fd;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetCredentialCount(DWORD* pdwCount, DWORD* pdwDefault, BOOL* pbAutoLogonWithDefault) override {
        if (!pdwCount || !pdwDefault || !pbAutoLogonWithDefault) return E_POINTER;
        try {
            *pdwCount = 0;
            *pdwDefault = CREDENTIAL_PROVIDER_NO_DEFAULT;
            *pbAutoLogonWithDefault = FALSE;
            if (!_scenarioOk) {
                px::LogEvent(L"INFO", L"GetCredentialCount", L"dwCount=0 scenario=off", true);
                return S_OK;
            }
            if (px::IsResaisieRequired()) {
                px::LogEvent(L"INFO", L"GetCredentialCount", L"dwCount=0 resaisie", true);
                return S_OK;
            }
            if (!px::IsHarnessMode() && !px::IsProviderActive()) {
                px::LogEvent(L"INFO", L"GetCredentialCount", L"dwCount=0 inactif", true);
                return S_OK;
            }

            // Production : ne pas bloquer le thread COM — le thread de fond a déjà évalué.
            // Harnais : évaluation synchrone (pas de LogonUI).
            if (px::IsHarnessMode())
                EvaluateUnlockReady(false);

            *pdwCount = 1;
            // Autologon seulement si armé (CredentialsChanged → LogonUI re-interroge).
            // dwDefault=NO_DEFAULT tant que non prêt : évite une sélection « froide » sans autologon.
            const bool autoOn = IsAutoLogonReady();
            if (autoOn) {
                *pdwDefault = 0;
                *pbAutoLogonWithDefault = TRUE;
            } else {
                *pdwDefault = CREDENTIAL_PROVIDER_NO_DEFAULT;
                *pbAutoLogonWithDefault = FALSE;
            }
            px::LogEventf(L"INFO", L"GetCredentialCount", true,
                          L"dwCount=%lu dwDefault=%lu bAutoLogon=%d armed=%d ready=%d unseal=%d",
                          *pdwCount, *pdwDefault, (int)*pbAutoLogonWithDefault,
                          (int)_autoLogonArmed.load(), (int)_readyAuto.load(), (int)_unsealOk.load());
            return S_OK;
        } catch (...) {
            *pdwCount = 0;
            *pdwDefault = CREDENTIAL_PROVIDER_NO_DEFAULT;
            *pbAutoLogonWithDefault = FALSE;
            px::LogEvent(L"WARN", L"GetCredentialCount", L"exception", true);
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE GetCredentialAt(DWORD dwIndex, ICredentialProviderCredential** ppcpc) override;

    bool IsUnlockScenario() const { return _cpus == CPUS_UNLOCK_WORKSTATION; }
    bool CanSerialize() const {
        return IsAutoLogonReady() && !_cachedPassword.empty();
    }
    const std::wstring& Domain() const { return _cachedDomain; }
    const std::wstring& User() const { return _cachedUser; }
    const wchar_t* Password() const {
        return _cachedPassword.empty() ? L"" : _cachedPassword.data();
    }
    const std::wstring& MatchedUserSid() const { return _matchedUserSid; }

    void AfterSuccessfulSerialization() {
        bool was = _readyAuto.load();
        ClearSecret();
        NotifyReadyTransition(was, false);
    }

    /** Copie domaine/user/password sous lock pour GetSerialization (évite course avec poll). */
    bool SnapshotForSerialize(std::wstring& domain, std::wstring& user, std::vector<wchar_t>& password) {
        std::lock_guard<std::mutex> lock(_mu);
        if (!IsAutoLogonReady() || _cachedPassword.empty())
            return false;
        domain = _cachedDomain;
        user = _cachedUser;
        password = _cachedPassword;
        return true;
    }
};

class Credential : public ICredentialProviderCredential2 {
    LONG _ref = 1;
    Provider* _parent;
    ICredentialProviderCredentialEvents* _credEvents = nullptr;
public:
    explicit Credential(Provider* p) : _parent(p) { if (_parent) _parent->AddRef(); }
    ~Credential() {
        if (_credEvents) { _credEvents->Release(); _credEvents = nullptr; }
        if (_parent) _parent->Release();
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        try {
            if (IsEqualIID(riid, PX_IID_IUnknown) ||
                IsEqualIID(riid, IID_ICredentialProviderCredential) ||
                IsEqualIID(riid, IID_ICredentialProviderCredential2)) {
                *ppv = static_cast<ICredentialProviderCredential2*>(this);
                AddRef();
                return S_OK;
            }
        } catch (...) {}
        return E_NOINTERFACE;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return (ULONG)InterlockedIncrement(&_ref); }
    ULONG STDMETHODCALLTYPE Release() override {
        LONG r = InterlockedDecrement(&_ref);
        if (r == 0) delete this;
        return (ULONG)r;
    }

    HRESULT STDMETHODCALLTYPE Advise(ICredentialProviderCredentialEvents* pcpce) override {
        try {
            if (_credEvents) { _credEvents->Release(); _credEvents = nullptr; }
            _credEvents = pcpce;
            if (_credEvents) _credEvents->AddRef();
            px::LogEvent(L"INFO", L"CredentialAdvise", L"ok", true);
            return S_OK;
        } catch (...) {
            return S_OK;
        }
    }
    HRESULT STDMETHODCALLTYPE UnAdvise(void) override {
        if (_credEvents) { _credEvents->Release(); _credEvents = nullptr; }
        px::LogEvent(L"INFO", L"CredentialUnAdvise", L"ok", true);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetSelected(BOOL* pbAutoLogon) override {
        try {
            BOOL autoOn = (_parent && _parent->CanSerialize()) ? TRUE : FALSE;
            if (pbAutoLogon) *pbAutoLogon = autoOn;
            px::LogEventf(L"INFO", L"SetSelected", true, L"pbAutoLogon=%d", (int)autoOn);
            return S_OK;
        } catch (...) {
            if (pbAutoLogon) *pbAutoLogon = FALSE;
            px::LogEvent(L"WARN", L"SetSelected", L"exception", true);
            return S_OK;
        }
    }
    HRESULT STDMETHODCALLTYPE SetDeselected(void) override { return S_OK; }

    HRESULT STDMETHODCALLTYPE GetFieldState(DWORD dwFieldID, CREDENTIAL_PROVIDER_FIELD_STATE* pcpfs, CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* pcpfis) override {
        if (!pcpfs || !pcpfis) return E_POINTER;
        *pcpfis = CPFIS_NONE;
        *pcpfs = (dwFieldID < FI_COUNT) ? CPFS_DISPLAY_IN_BOTH : CPFS_HIDDEN;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetStringValue(DWORD dwFieldID, LPWSTR* ppsz) override {
        if (!ppsz) return E_POINTER;
        *ppsz = nullptr;
        if (dwFieldID == FI_TITLE) return PxDupStr(kTitle, ppsz);
        if (dwFieldID == FI_SUBTITLE) return PxDupStr(kSubtitle, ppsz);
        return E_INVALIDARG;
    }
    HRESULT STDMETHODCALLTYPE GetBitmapValue(DWORD, HBITMAP* phbmp) override {
        if (phbmp) *phbmp = nullptr;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetCheckboxValue(DWORD, BOOL*, LPWSTR*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetSubmitButtonValue(DWORD dwFieldID, DWORD* pdwAdjacentTo) override {
        if (dwFieldID != FI_SUBMIT || !pdwAdjacentTo) return E_INVALIDARG;
        *pdwAdjacentTo = FI_SUBTITLE;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetComboBoxValueCount(DWORD, DWORD*, DWORD*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetComboBoxValueAt(DWORD, DWORD, LPWSTR*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE SetStringValue(DWORD, LPCWSTR) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE SetCheckboxValue(DWORD, BOOL) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE SetComboBoxSelectedValue(DWORD, DWORD) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE CommandLinkClicked(DWORD) override { return E_NOTIMPL; }

    HRESULT STDMETHODCALLTYPE GetSerialization(
        CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* pcpgsr,
        CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* pcpcs,
        LPWSTR* ppszOptionalStatusText,
        CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon) override
    {
        if (ppszOptionalStatusText) *ppszOptionalStatusText = nullptr;
        if (pcpsiOptionalStatusIcon) *pcpsiOptionalStatusIcon = CPSI_NONE;
        if (!pcpgsr || !pcpcs) return E_POINTER;
        *pcpgsr = CPGSR_NO_CREDENTIAL_FINISHED;
        ZeroMemory(pcpcs, sizeof(*pcpcs));
        try {
            if (!_parent || !_parent->CanSerialize()) {
                px::LogEvent(L"INFO", L"GetSerialization", L"pas pret (jeton/descellement) CPGSR=1", true);
                return S_OK;
            }
            const wchar_t* buildErr = nullptr;
            std::wstring domain, user;
            std::vector<wchar_t> password;
            if (!_parent->SnapshotForSerialize(domain, user, password)) {
                px::LogEvent(L"INFO", L"GetSerialization", L"pas pret (jeton/descellement) CPGSR=1", true);
                return S_OK;
            }
            if (!px::BuildKerbUnlockSerialization(
                    domain.c_str(),
                    user.c_str(),
                    password.data(),
                    _parent->IsUnlockScenario(),
                    CLSID_ProximiteDeverrouillageProvider,
                    pcpcs,
                    &buildErr)) {
                px::SecureWipe(password.data(), password.size() * sizeof(wchar_t));
                px::LogEventf(L"WARN", L"BuildKerbUnlockSerialization", true,
                              L"echec %s", buildErr ? buildErr : L"?");
                return S_OK;
            }
            px::SecureWipe(password.data(), password.size() * sizeof(wchar_t));
            *pcpgsr = CPGSR_RETURN_CREDENTIAL_FINISHED;
            px::LogEventf(L"INFO", L"GetSerialization", true,
                          L"CPGSR=%d BuildKerb=ok LookupNegotiate=pkg%lu",
                          (int)CPGSR_RETURN_CREDENTIAL_FINISHED,
                          pcpcs->ulAuthenticationPackage);
            // Efface le secret en mémoire après sérialisation réussie
            _parent->AfterSuccessfulSerialization();
            return S_OK;
        } catch (...) {
            *pcpgsr = CPGSR_NO_CREDENTIAL_FINISHED;
            if (pcpcs->rgbSerialization) {
                CoTaskMemFree(pcpcs->rgbSerialization);
                pcpcs->rgbSerialization = nullptr;
            }
            ZeroMemory(pcpcs, sizeof(*pcpcs));
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE ReportResult(NTSTATUS ntsStatus, NTSTATUS, LPWSTR* ppszOptionalStatusText, CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon) override {
        if (ppszOptionalStatusText) *ppszOptionalStatusText = nullptr;
        if (pcpsiOptionalStatusIcon) *pcpsiOptionalStatusIcon = CPSI_NONE;
        try {
            px::LogEventf(L"INFO", L"ReportResult", true, L"ntstatus=0x%08lx", (unsigned long)ntsStatus);
            // NTSTATUS échec typiques : STATUS_LOGON_FAILURE (0xC000006D),
            // STATUS_PASSWORD_EXPIRED (0xC0000071), STATUS_ACCOUNT_LOCKED_OUT (0xC0000234)
            if (ntsStatus < 0) {
                px::SetResaisieRequired(true);
                if (_parent) _parent->ClearSecret();
                px::LogEvent(L"WARN", L"ReportResult", L"echec auth — BesoinResaisie=1 Actif=0", true);
                if (pcpsiOptionalStatusIcon) *pcpsiOptionalStatusIcon = CPSI_ERROR;
            }
            return S_OK;
        } catch (...) {
            return S_OK;
        }
    }

    HRESULT STDMETHODCALLTYPE GetUserSid(LPWSTR* sid) override {
        if (!sid) return E_POINTER;
        *sid = nullptr;
        try {
            if (!_parent || _parent->MatchedUserSid().empty()) {
                px::LogEvent(L"INFO", L"GetUserSid", L"S_FALSE (pas de SID)", true);
                return S_FALSE;
            }
            HRESULT hr = PxDupStr(_parent->MatchedUserSid().c_str(), sid);
            px::LogEventf(L"INFO", L"GetUserSid", true, L"hr=0x%08lx", (unsigned long)hr);
            return hr;
        } catch (...) {
            return S_FALSE;
        }
    }
};

HRESULT STDMETHODCALLTYPE Provider::GetCredentialAt(DWORD dwIndex, ICredentialProviderCredential** ppcpc) {
    if (!ppcpc) return E_POINTER;
    *ppcpc = nullptr;
    if (dwIndex != 0 || !_scenarioOk) return E_INVALIDARG;
    try {
        auto* c = new (std::nothrow) Credential(this);
        if (!c) return E_OUTOFMEMORY;
        *ppcpc = c;
        px::LogEvent(L"INFO", L"GetCredentialAt", L"index=0 ok", true);
        return S_OK;
    } catch (...) {
        *ppcpc = nullptr;
        return E_FAIL;
    }
}

class ClassFactory : public IClassFactory {
    LONG _ref = 1;
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, PX_IID_IUnknown) || IsEqualIID(riid, PX_IID_IClassFactory)) {
            *ppv = static_cast<IClassFactory*>(this);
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
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override {
        if (outer) return CLASS_E_NOAGGREGATION;
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        try {
            auto* p = new (std::nothrow) Provider();
            if (!p) return E_OUTOFMEMORY;
            HRESULT hr = p->QueryInterface(riid, ppv);
            p->Release();
            return hr;
        } catch (...) {
            *ppv = nullptr;
            return E_FAIL;
        }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override { return S_OK; }
};

extern "C" HRESULT STDMETHODCALLTYPE DllGetClassObject(REFCLSID rclsid, REFIID riid, void** ppv) {
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    try {
        if (!IsEqualCLSID(rclsid, CLSID_ProximiteDeverrouillageProvider))
            return CLASS_E_CLASSNOTAVAILABLE;
        auto* f = new (std::nothrow) ClassFactory();
        if (!f) return E_OUTOFMEMORY;
        HRESULT hr = f->QueryInterface(riid, ppv);
        f->Release();
        return hr;
    } catch (...) {
        return E_FAIL;
    }
}

extern "C" HRESULT STDMETHODCALLTYPE DllCanUnloadNow() {
    return S_FALSE;
}

extern "C" __declspec(dllexport) void PxSetHarnessMode(BOOL enabled, const wchar_t* fakeSecret) {
    px::SetHarnessMode(enabled != FALSE, fakeSecret);
}

extern "C" __declspec(dllexport) void PxSetHarnessPipeKey(const uint8_t* key32) {
    px::SetHarnessPipeKey(key32);
}

extern "C" __declspec(dllexport) void PxSetHarnessUnsealBlob(const uint8_t* blob, ULONG len, const wchar_t* keyName, BOOL machineKey) {
    px::SetHarnessUnsealBlob(blob, len, keyName, machineKey != FALSE);
}

extern "C" __declspec(dllexport) void PxSetHarnessPendingUnlock(BOOL v) {
    px::SetHarnessPendingUnlock(v != FALSE);
}

extern "C" __declspec(dllexport) BOOL PxUnsealBlob(
    const uint8_t* blob, ULONG blobLen,
    const wchar_t* keyName, BOOL machineKey,
    uint8_t* outBuf, ULONG outCap, ULONG* outLen)
{
    if (outLen) *outLen = 0;
    try {
        std::vector<uint8_t> plain;
        if (!px::UnsealPasswordBlob(blob, blobLen, keyName, machineKey != FALSE, plain))
            return FALSE;
        if (outLen) *outLen = (ULONG)plain.size();
        if (outBuf && outCap >= plain.size()) {
            memcpy(outBuf, plain.data(), plain.size());
        }
        px::SecureWipe(plain.data(), plain.size());
        return TRUE;
    } catch (...) {
        return FALSE;
    }
}

extern "C" __declspec(dllexport) BOOL PxUnpackKerb(
    const BYTE* data, ULONG cb,
    ULONG* messageType,
    wchar_t* domain, ULONG domainCap,
    wchar_t* user, ULONG userCap,
    wchar_t* password, ULONG passwordCap)
{
    try {
        std::wstring d, u, p;
        ULONG mt = 0;
        if (!px::UnpackKerbSerialization(data, cb, &mt, d, u, p)) return FALSE;
        if (messageType) *messageType = mt;
        if (domain && domainCap) {
            wcsncpy(domain, d.c_str(), domainCap - 1);
            domain[domainCap - 1] = 0;
        }
        if (user && userCap) {
            wcsncpy(user, u.c_str(), userCap - 1);
            user[userCap - 1] = 0;
        }
        if (password && passwordCap) {
            wcsncpy(password, p.c_str(), passwordCap - 1);
            password[passwordCap - 1] = 0;
        }
        px::SecureWipe(p.data(), p.size() * sizeof(wchar_t));
        return TRUE;
    } catch (...) {
        return FALSE;
    }
}
