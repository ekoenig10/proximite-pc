#include "include/px_common.h"
#include <bcrypt.h>
#include <sddl.h>
#include <cstring>
#include <cstdarg>
#include <mutex>
#include <unordered_map>
#include <string>

#pragma comment(lib, "bcrypt")

// Types Kerberos locaux (évite dépendances mingw incomplètes sur ntsecapi).
#ifndef PX_KERB_TYPES
#define PX_KERB_TYPES
typedef enum _PX_KERB_LOGON_SUBMIT_TYPE {
    KerbInteractiveLogon = 2,
    KerbWorkstationUnlockLogon = 7,
} PX_KERB_LOGON_SUBMIT_TYPE;

typedef struct _PX_LSA_UNICODE_STRING {
    USHORT Length;
    USHORT MaximumLength;
    PWSTR Buffer;
} PX_LSA_UNICODE_STRING;

typedef struct _PX_KERB_INTERACTIVE_LOGON {
    PX_KERB_LOGON_SUBMIT_TYPE MessageType;
    PX_LSA_UNICODE_STRING LogonDomainName;
    PX_LSA_UNICODE_STRING UserName;
    PX_LSA_UNICODE_STRING Password;
} PX_KERB_INTERACTIVE_LOGON;

typedef struct _PX_KERB_INTERACTIVE_UNLOCK_LOGON {
    PX_KERB_INTERACTIVE_LOGON Logon;
    LUID LogonId;
} PX_KERB_INTERACTIVE_UNLOCK_LOGON;
#endif

// LSA (déclarations minimales)
typedef NTSTATUS (NTAPI *PFN_LsaConnectUntrusted)(PHANDLE);
typedef NTSTATUS (NTAPI *PFN_LsaLookupAuthenticationPackage)(HANDLE, PVOID /*PLSA_STRING*/, PULONG);
typedef NTSTATUS (NTAPI *PFN_LsaDeregisterLogonProcess)(HANDLE);

typedef struct _PX_LSA_STRING {
    USHORT Length;
    USHORT MaximumLength;
    PCHAR Buffer;
} PX_LSA_STRING;

namespace px {

static bool g_harness = false;
static wchar_t g_fakeSecret[128] = L"FAUX-SECRET-DE-TEST";
static uint8_t g_harnessPipeKey[32] = {};
static bool g_harnessPipeKeySet = false;
static std::vector<uint8_t> g_harnessBlob;
static wchar_t g_harnessKeyName[128] = L"";
static bool g_harnessMachineKey = false;
static std::atomic<bool> g_harnessPendingUnlock{false};

static std::mutex g_logMu;
static std::unordered_map<std::wstring, ULONGLONG> g_logLastMs;

void SetHarnessMode(bool enabled, const wchar_t* fakeSecret) {
    g_harness = enabled;
    if (fakeSecret) {
        wcsncpy(g_fakeSecret, fakeSecret, 127);
        g_fakeSecret[127] = 0;
    }
}

bool IsHarnessMode() { return g_harness; }
const wchar_t* HarnessFakeSecret() { return g_fakeSecret; }

void SetHarnessPipeKey(const uint8_t key32[32]) {
    if (!key32) { g_harnessPipeKeySet = false; return; }
    memcpy(g_harnessPipeKey, key32, 32);
    g_harnessPipeKeySet = true;
}

bool GetHarnessPipeKey(uint8_t out32[32]) {
    if (!g_harnessPipeKeySet || !out32) return false;
    memcpy(out32, g_harnessPipeKey, 32);
    return true;
}

void SetHarnessUnsealBlob(const uint8_t* blob, size_t len, const wchar_t* keyName, bool machineKey) {
    g_harnessBlob.clear();
    if (blob && len) g_harnessBlob.assign(blob, blob + len);
    g_harnessKeyName[0] = 0;
    if (keyName) {
        wcsncpy(g_harnessKeyName, keyName, 127);
        g_harnessKeyName[127] = 0;
    }
    g_harnessMachineKey = machineKey;
}

bool HarnessHasPendingUnlock() { return g_harnessPendingUnlock.load(); }
void SetHarnessPendingUnlock(bool v) { g_harnessPendingUnlock.store(v); }

const wchar_t* ResolveEventsLogPath(wchar_t* buf, size_t cch) {
    DWORD n = GetEnvironmentVariableW(L"PROXIMITEPC_EVENTS_LOG", buf, (DWORD)cch);
    if (n > 0 && n < cch) return buf;
    if (IsHarnessMode()) {
        DWORD t = GetTempPathW((DWORD)cch, buf);
        if (t > 0 && t + 40 < cch) {
            lstrcatW(buf, L"ProximitePC-harness-events.log");
            return buf;
        }
    }
    return kLogPath;
}

void LogEvent(const wchar_t* level, const wchar_t* motif, const wchar_t* detail, bool force) {
    try {
        if (!level) level = L"INFO";
        if (!motif) motif = L"-";
        if (!detail) detail = L"";

        ULONGLONG now = GetTickCount64();
        {
            std::lock_guard<std::mutex> lock(g_logMu);
            if (!force) {
                auto it = g_logLastMs.find(motif);
                if (it != g_logLastMs.end() && (now - it->second) < 1000ULL)
                    return;
                g_logLastMs[motif] = now;
            } else {
                g_logLastMs[motif] = now;
            }
        }

        wchar_t pathBuf[MAX_PATH + 64];
        const wchar_t* path = ResolveEventsLogPath(pathBuf, sizeof(pathBuf) / sizeof(pathBuf[0]));
        HANDLE h = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ,
                               nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (h == INVALID_HANDLE_VALUE) return;

        SYSTEMTIME st{};
        GetSystemTime(&st);
        wchar_t wline[768];
        wsprintfW(wline, L"%04u-%02u-%02uT%02u:%02u:%02uZ %s %s %s\r\n",
                  st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond,
                  level, motif, detail);

        char utf8[1536];
        int n = WideCharToMultiByte(CP_UTF8, 0, wline, -1, utf8, (int)sizeof(utf8), nullptr, nullptr);
        if (n > 1) {
            DWORD written = 0;
            WriteFile(h, utf8, (DWORD)(n - 1), &written, nullptr);
        }
        CloseHandle(h);
    } catch (...) {
    }
}

void LogEventf(const wchar_t* level, const wchar_t* motif, bool force, const wchar_t* fmt, ...) {
    wchar_t detail[512];
    detail[0] = 0;
    if (fmt) {
        // wvsprintfW (user32) : pas de %lld / %I64d — sinon « ld » littéral dans events.log.
        va_list ap;
        va_start(ap, fmt);
        wvsprintfW(detail, fmt, ap);
        va_end(ap);
    }
    LogEvent(level, motif, detail, force);
}

static bool PreferHkcuRegistry() {
    if (g_harness) return true;
    wchar_t v[8];
    DWORD n = GetEnvironmentVariableW(L"PROXIMITEPC_REG_HKCU", v, 8);
    return n > 0 && v[0] == L'1';
}

static HKEY OpenRegRead() {
    HKEY h = nullptr;
    if (PreferHkcuRegistry()) {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, kRegPath, 0, KEY_READ, &h) == ERROR_SUCCESS)
            return h;
        return nullptr;
    }
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, kRegPath, 0, KEY_READ, &h) == ERROR_SUCCESS)
        return h;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, kRegPath, 0, KEY_READ, &h) == ERROR_SUCCESS)
        return h;
    return nullptr;
}

static HKEY OpenRegWrite() {
    HKEY h = nullptr;
    if (PreferHkcuRegistry()) {
        if (RegCreateKeyExW(HKEY_CURRENT_USER, kRegPath, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &h, nullptr) == ERROR_SUCCESS)
            return h;
        return nullptr;
    }
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, kRegPath, 0, KEY_SET_VALUE, &h) == ERROR_SUCCESS)
        return h;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, kRegPath, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &h, nullptr) == ERROR_SUCCESS)
        return h;
    return nullptr;
}

bool IsProviderActive() {
    HKEY h = OpenRegRead();
    if (!h) return false;
    DWORD val = 0, typ = 0, cb = sizeof(val);
    LONG rc = RegQueryValueExW(h, L"Actif", nullptr, &typ, reinterpret_cast<LPBYTE>(&val), &cb);
    RegCloseKey(h);
    if (rc != ERROR_SUCCESS || typ != REG_DWORD) return false;
    return val != 0;
}

bool IsResaisieRequired() {
    HKEY h = OpenRegRead();
    if (!h) return false;
    DWORD val = 0, typ = 0, cb = sizeof(val);
    LONG rc = RegQueryValueExW(h, L"BesoinResaisie", nullptr, &typ, reinterpret_cast<LPBYTE>(&val), &cb);
    RegCloseKey(h);
    return rc == ERROR_SUCCESS && typ == REG_DWORD && val != 0;
}

void SetResaisieRequired(bool required) {
    HKEY h = OpenRegWrite();
    if (!h) return;
    DWORD one = required ? 1u : 0u;
    RegSetValueExW(h, L"BesoinResaisie", 0, REG_DWORD, (BYTE*)&one, sizeof(one));
    if (required) {
        DWORD z = 0;
        RegSetValueExW(h, L"Actif", 0, REG_DWORD, (BYTE*)&z, sizeof(z));
    }
    RegCloseKey(h);
}

bool ReadConfiguredIdentity(std::wstring& domain, std::wstring& username) {
    domain.clear();
    username.clear();
    HKEY h = OpenRegRead();
    if (!h) return false;
    wchar_t buf[256];
    DWORD cb = sizeof(buf), typ = 0;
    if (RegQueryValueExW(h, L"Domaine", nullptr, &typ, (LPBYTE)buf, &cb) == ERROR_SUCCESS && typ == REG_SZ)
        domain = buf;
    cb = sizeof(buf); typ = 0;
    if (RegQueryValueExW(h, L"Utilisateur", nullptr, &typ, (LPBYTE)buf, &cb) == ERROR_SUCCESS && typ == REG_SZ)
        username = buf;
    RegCloseKey(h);
    if (username.empty()) return false;
    NormalizeIdentity(domain, username);
    return true;
}

void NormalizeIdentity(std::wstring& domain, std::wstring& username) {
    // DOMAIN\user dans Utilisateur
    size_t slash = username.find(L'\\');
    if (slash != std::wstring::npos) {
        if (domain.empty())
            domain = username.substr(0, slash);
        username = username.substr(slash + 1);
        return;
    }
    // UPN user@domain → UserName=UPN, Domaine vide (Negotiate)
    if (username.find(L'@') != std::wstring::npos) {
        domain.clear();
        return;
    }
}

bool LookupConfiguredAccountSid(std::wstring& outSid) {
    outSid.clear();
    std::wstring domain, user;
    if (!ReadConfiguredIdentity(domain, user)) return false;

    wchar_t account[512];
    if (!domain.empty())
        wsprintfW(account, L"%s\\%s", domain.c_str(), user.c_str());
    else
        wcsncpy(account, user.c_str(), 511);

    BYTE sidBuf[128];
    DWORD sidLen = sizeof(sidBuf);
    wchar_t refDom[256];
    DWORD refDomLen = 256;
    SID_NAME_USE use = SidTypeUnknown;
    if (!LookupAccountNameW(nullptr, account, sidBuf, &sidLen, refDom, &refDomLen, &use))
        return false;

    LPWSTR sidStr = nullptr;
    if (!ConvertSidToStringSidW((PSID)sidBuf, &sidStr) || !sidStr)
        return false;
    outSid = sidStr;
    LocalFree(sidStr);
    return true;
}

static bool HmacSha256(const uint8_t* key, size_t keyLen,
                       const uint8_t* data, size_t dataLen,
                       uint8_t out[32]) {
    BCRYPT_ALG_HANDLE alg = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    bool ok = false;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, BCRYPT_ALG_HANDLE_HMAC_FLAG) != 0)
        return false;
    DWORD objLen = 0, cb = 0;
    if (BCryptGetProperty(alg, BCRYPT_OBJECT_LENGTH, (PUCHAR)&objLen, sizeof(objLen), &cb, 0) != 0)
        goto done;
    {
        std::vector<uint8_t> obj(objLen);
        if (BCryptCreateHash(alg, &hash, obj.data(), objLen, (PUCHAR)key, (ULONG)keyLen, 0) != 0)
            goto done;
        if (BCryptHashData(hash, (PUCHAR)data, (ULONG)dataLen, 0) != 0)
            goto done;
        if (BCryptFinishHash(hash, out, 32, 0) != 0)
            goto done;
        ok = true;
    }
done:
    if (hash) BCryptDestroyHash(hash);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return ok;
}

const wchar_t* TokenFailName(TokenFail f) {
    switch (f) {
    case TokenFail::Ok: return L"ok";
    case TokenFail::Null: return L"null";
    case TokenFail::Size: return L"size";
    case TokenFail::Magic: return L"magic";
    case TokenFail::Version: return L"version";
    case TokenFail::Flags: return L"flags";
    case TokenFail::State: return L"etat";
    case TokenFail::Freshness: return L"fraicheur";
    case TokenFail::Hmac: return L"hmac";
    }
    return L"?";
}

bool ValidateUnlockToken(const uint8_t* data, size_t len, const uint8_t* pipeKey32, TokenFail* fail, int64_t* outDeltaMs) {
    if (fail) *fail = TokenFail::Ok;
    if (outDeltaMs) *outDeltaMs = 0;
    if (!data || !pipeKey32) {
        if (fail) *fail = TokenFail::Null;
        return false;
    }
    if (len != (size_t)kTokenSize) {
        if (fail) *fail = TokenFail::Size;
        return false;
    }
    uint32_t magic = 0;
    memcpy(&magic, data, 4);
    if (magic != kTokenMagic) {
        if (fail) *fail = TokenFail::Magic;
        return false;
    }
    uint16_t ver = 0, flags = 0;
    memcpy(&ver, data + 4, 2);
    memcpy(&flags, data + 6, 2);
    if (ver != 1) {
        if (fail) *fail = TokenFail::Version;
        return false;
    }
    int64_t ts = 0;
    memcpy(&ts, data + 8, 8);
    uint32_t state = 0;
    memcpy(&state, data + 32, 4);
    if (state != 1) {
        if (fail) *fail = TokenFail::State;
        return false;
    }
    if ((flags & 1) == 0) {
        if (fail) *fail = TokenFail::Flags;
        return false;
    }

    FILETIME ft{};
    GetSystemTimeAsFileTime(&ft);
    ULARGE_INTEGER uli{};
    uli.LowPart = ft.dwLowDateTime;
    uli.HighPart = ft.dwHighDateTime;
    int64_t nowMs = (int64_t)((uli.QuadPart - 116444736000000000ULL) / 10000ULL);
    int64_t delta = nowMs - ts;
    if (delta < 0) delta = -delta;
    if (outDeltaMs) *outDeltaMs = delta;
    if (delta > kFreshnessMs) {
        if (fail) *fail = TokenFail::Freshness;
        return false;
    }

    uint8_t mac[32];
    if (!HmacSha256(pipeKey32, 32, data, 40, mac)) {
        if (fail) *fail = TokenFail::Hmac;
        return false;
    }
    uint8_t diff = 0;
    for (int i = 0; i < 32; i++) diff |= (uint8_t)(mac[i] ^ data[40 + i]);
    SecureWipe(mac, sizeof(mac));
    if (diff != 0) {
        if (fail) *fail = TokenFail::Hmac;
        return false;
    }
    return true;
}

bool TryReadFreshUnlockToken(std::vector<uint8_t>& outToken, DWORD timeoutMs, DWORD* outWinErr) {
    outToken.clear();
    if (outWinErr) *outWinErr = 0;
    HANDLE pipe = CreateFileW(kPipeName, GENERIC_READ, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr);
    if (pipe == INVALID_HANDLE_VALUE) {
        if (outWinErr) *outWinErr = GetLastError();
        return false;
    }

    DWORD mode = PIPE_READMODE_MESSAGE;
    SetNamedPipeHandleState(pipe, &mode, nullptr, nullptr);

    OVERLAPPED ov{};
    ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!ov.hEvent) {
        if (outWinErr) *outWinErr = GetLastError();
        CloseHandle(pipe);
        return false;
    }

    outToken.resize(kTokenSize);
    DWORD read = 0;
    BOOL ok = ReadFile(pipe, outToken.data(), kTokenSize, &read, &ov);
    if (!ok) {
        DWORD err = GetLastError();
        if (err == ERROR_IO_PENDING) {
            DWORD wait = WaitForSingleObject(ov.hEvent, timeoutMs);
            if (wait != WAIT_OBJECT_0) {
                CancelIo(pipe);
                if (outWinErr) *outWinErr = (wait == WAIT_TIMEOUT) ? ERROR_TIMEOUT : GetLastError();
                CloseHandle(ov.hEvent);
                CloseHandle(pipe);
                outToken.clear();
                return false;
            }
            if (!GetOverlappedResult(pipe, &ov, &read, FALSE)) {
                if (outWinErr) *outWinErr = GetLastError();
                CloseHandle(ov.hEvent);
                CloseHandle(pipe);
                outToken.clear();
                return false;
            }
            ok = TRUE;
        } else {
            if (outWinErr) *outWinErr = err;
            CloseHandle(ov.hEvent);
            CloseHandle(pipe);
            outToken.clear();
            return false;
        }
    }
    CloseHandle(ov.hEvent);
    CloseHandle(pipe);
    if (!ok || read != (DWORD)kTokenSize) {
        if (outWinErr) *outWinErr = ERROR_BAD_LENGTH;
        outToken.clear();
        return false;
    }
    return true;
}

static bool NCryptDecryptOaepSha256(
    NCRYPT_KEY_HANDLE hKey,
    const uint8_t* cipher, size_t cipherLen,
    std::vector<uint8_t>& plain,
    LONG* outCode)
{
    plain.clear();
    BCRYPT_OAEP_PADDING_INFO pad{};
    pad.pszAlgId = BCRYPT_SHA256_ALGORITHM;
    pad.pbLabel = nullptr;
    pad.cbLabel = 0;

    DWORD cb = 0;
    SECURITY_STATUS st = NCryptDecrypt(
        hKey, (PBYTE)cipher, (DWORD)cipherLen, &pad,
        nullptr, 0, &cb, NCRYPT_PAD_OAEP_FLAG);
    if (st != ERROR_SUCCESS && st != NTE_BUFFER_TOO_SMALL) {
        if (outCode) *outCode = (LONG)st;
        return false;
    }
    plain.resize(cb);
    st = NCryptDecrypt(
        hKey, (PBYTE)cipher, (DWORD)cipherLen, &pad,
        plain.data(), cb, &cb, NCRYPT_PAD_OAEP_FLAG);
    if (st != ERROR_SUCCESS) {
        if (outCode) *outCode = (LONG)st;
        plain.clear();
        return false;
    }
    plain.resize(cb);
    return true;
}

static bool OpenRsaKey(const wchar_t* keyName, bool machineKey, NCRYPT_PROV_HANDLE* phProv, NCRYPT_KEY_HANDLE* phKey, LONG* outCode) {
    *phProv = 0;
    *phKey = 0;
    const wchar_t* providers[] = {
        L"Microsoft Platform Crypto Provider",
        L"Microsoft Software Key Storage Provider",
    };
    DWORD openFlags = machineKey ? NCRYPT_MACHINE_KEY_FLAG : 0;
    LONG last = (LONG)NTE_FAIL;
    for (const wchar_t* provName : providers) {
        NCRYPT_PROV_HANDLE hProv = 0;
        SECURITY_STATUS st = NCryptOpenStorageProvider(&hProv, provName, 0);
        if (st != ERROR_SUCCESS) {
            last = (LONG)st;
            continue;
        }
        NCRYPT_KEY_HANDLE hKey = 0;
        st = NCryptOpenKey(hProv, &hKey, keyName, 0, openFlags);
        if (st == ERROR_SUCCESS) {
            *phProv = hProv;
            *phKey = hKey;
            return true;
        }
        last = (LONG)st;
        NCryptFreeObject(hProv);
    }
    if (outCode) *outCode = last;
    return false;
}

bool UnsealPasswordBlob(
    const uint8_t* blob, size_t blobLen,
    const wchar_t* keyName,
    bool machineKey,
    std::vector<uint8_t>& outUtf8,
    const wchar_t** outStep,
    LONG* outCode)
{
    outUtf8.clear();
    if (outStep) *outStep = L"arg";
    if (outCode) *outCode = 0;
    if (!blob || blobLen == 0 || !keyName || !keyName[0]) return false;

    DATA_BLOB in{};
    in.pbData = (BYTE*)blob;
    in.cbData = (DWORD)blobLen;
    DATA_BLOB entropy{};
    entropy.pbData = (BYTE*)kDpapiEntropy;
    entropy.cbData = (DWORD)(sizeof(kDpapiEntropy) - 1);
    DATA_BLOB out{};
    if (outStep) *outStep = L"dpapi";
    if (!CryptUnprotectData(&in, nullptr, &entropy, nullptr, nullptr, CRYPTPROTECT_LOCAL_MACHINE, &out)) {
        if (outCode) *outCode = (LONG)GetLastError();
        return false;
    }

    NCRYPT_PROV_HANDLE hProv = 0;
    NCRYPT_KEY_HANDLE hKey = 0;
    bool ok = false;
    try {
        if (outStep) *outStep = L"openkey";
        if (!OpenRsaKey(keyName, machineKey, &hProv, &hKey, outCode))
            goto cleanup;
        if (outStep) *outStep = L"decrypt";
        ok = NCryptDecryptOaepSha256(hKey, out.pbData, out.cbData, outUtf8, outCode);
        if (ok && outStep) *outStep = L"ok";
    } catch (...) {
        ok = false;
        outUtf8.clear();
        if (outStep) *outStep = L"exc";
    }
cleanup:
    if (hKey) NCryptFreeObject(hKey);
    if (hProv) NCryptFreeObject(hProv);
    if (out.pbData) {
        SecureWipe(out.pbData, out.cbData);
        LocalFree(out.pbData);
    }
    return ok;
}

bool UnsealPasswordFromDisk(std::vector<uint8_t>& outUtf8, const wchar_t** outStep, LONG* outCode) {
    outUtf8.clear();
    if (outStep) *outStep = L"disk";
    if (outCode) *outCode = 0;
    if (g_harness && !g_harnessBlob.empty() && g_harnessKeyName[0]) {
        return UnsealPasswordBlob(g_harnessBlob.data(), g_harnessBlob.size(),
                                  g_harnessKeyName, g_harnessMachineKey, outUtf8, outStep, outCode);
    }
    HANDLE h = CreateFileW(kBlobPath, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) {
        if (outCode) *outCode = (LONG)GetLastError();
        if (outStep) *outStep = L"open";
        return false;
    }
    LARGE_INTEGER sz{};
    if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0 || sz.QuadPart > 16 * 1024 * 1024) {
        if (outCode) *outCode = ERROR_INVALID_DATA;
        if (outStep) *outStep = L"size";
        CloseHandle(h);
        return false;
    }
    std::vector<uint8_t> blob((size_t)sz.QuadPart);
    DWORD rd = 0;
    BOOL rok = ReadFile(h, blob.data(), (DWORD)blob.size(), &rd, nullptr);
    CloseHandle(h);
    if (!rok || rd != blob.size()) {
        if (outCode) *outCode = (LONG)GetLastError();
        if (outStep) *outStep = L"read";
        return false;
    }
    bool ok = UnsealPasswordBlob(blob.data(), blob.size(), kRsaKeyName, true, outUtf8, outStep, outCode);
    SecureWipe(blob.data(), blob.size());
    return ok;
}

bool LoadSystemPipeKey(uint8_t outKey32[32], LONG* outNte) {
    if (!outKey32) return false;
    ZeroMemory(outKey32, 32);
    if (outNte) *outNte = 0;
    if (g_harness && g_harnessPipeKeySet) {
        memcpy(outKey32, g_harnessPipeKey, 32);
        return true;
    }
    HANDLE h = CreateFileW(kPipeKeySystemPath, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) {
        if (outNte) *outNte = (LONG)GetLastError();
        return false;
    }
    LARGE_INTEGER sz{};
    if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0 || sz.QuadPart > 1024 * 1024) {
        if (outNte) *outNte = ERROR_INVALID_DATA;
        CloseHandle(h);
        return false;
    }
    std::vector<uint8_t> blob((size_t)sz.QuadPart);
    DWORD rd = 0;
    BOOL rok = ReadFile(h, blob.data(), (DWORD)blob.size(), &rd, nullptr);
    CloseHandle(h);
    if (!rok || rd != blob.size()) {
        if (outNte) *outNte = (LONG)GetLastError();
        return false;
    }
    const wchar_t* step = nullptr;
    LONG code = 0;
    std::vector<uint8_t> plain;
    bool ok = UnsealPasswordBlob(blob.data(), blob.size(), kRsaKeyName, true, plain, &step, &code);
    SecureWipe(blob.data(), blob.size());
    if (!ok || plain.size() != 32) {
        if (outNte) *outNte = code ? code : ERROR_INVALID_DATA;
        SecureWipe(plain.data(), plain.size());
        return false;
    }
    memcpy(outKey32, plain.data(), 32);
    SecureWipe(plain.data(), plain.size());
    return true;
}

bool LookupNegotiatePackageId(ULONG* outPackageId) {
    if (!outPackageId) return false;
    *outPackageId = 0;
    HMODULE secur32 = LoadLibraryW(L"secur32.dll");
    if (!secur32) return false;
    auto pConnect = (PFN_LsaConnectUntrusted)GetProcAddress(secur32, "LsaConnectUntrusted");
    auto pLookup = (PFN_LsaLookupAuthenticationPackage)GetProcAddress(secur32, "LsaLookupAuthenticationPackage");
    auto pDereg = (PFN_LsaDeregisterLogonProcess)GetProcAddress(secur32, "LsaDeregisterLogonProcess");
    if (!pConnect || !pLookup || !pDereg) {
        FreeLibrary(secur32);
        return false;
    }
    HANDLE hLsa = nullptr;
    if (pConnect(&hLsa) != 0 || !hLsa) {
        FreeLibrary(secur32);
        return false;
    }
    char name[] = "Negotiate";
    PX_LSA_STRING ls{};
    ls.Buffer = name;
    ls.Length = (USHORT)(sizeof(name) - 1);
    ls.MaximumLength = (USHORT)sizeof(name);
    ULONG pkg = 0;
    NTSTATUS st = pLookup(hLsa, &ls, &pkg);
    pDereg(hLsa);
    FreeLibrary(secur32);
    if (st != 0) return false;
    *outPackageId = pkg;
    return true;
}

static void InitUnicodeRelative(
    PX_LSA_UNICODE_STRING* u,
    BYTE* base,
    BYTE* stringBytes,
    USHORT byteLen)
{
    u->Length = byteLen;
    u->MaximumLength = byteLen;
    u->Buffer = (PWSTR)(ULONG_PTR)(stringBytes - base);
}

bool BuildKerbUnlockSerialization(
    const wchar_t* domain,
    const wchar_t* username,
    const wchar_t* password,
    bool unlockScenario,
    const GUID& providerClsid,
    CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* outSer,
    const wchar_t** outErr)
{
    if (outErr) *outErr = nullptr;
    if (!outSer || !username || !password) {
        if (outErr) *outErr = L"arg";
        return false;
    }
    ZeroMemory(outSer, sizeof(*outSer));
    // UPN (user@domaine) → Domaine vide ; sinon NetBIOS ou "." pour compte local.
    const wchar_t* dom;
    if (domain && domain[0])
        dom = domain;
    else if (username && wcschr(username, L'@'))
        dom = L"";
    else
        dom = L".";

    size_t dBytes = wcslen(dom) * sizeof(wchar_t);
    size_t uBytes = wcslen(username) * sizeof(wchar_t);
    size_t pBytes = wcslen(password) * sizeof(wchar_t);
    size_t total = sizeof(PX_KERB_INTERACTIVE_UNLOCK_LOGON) + dBytes + uBytes + pBytes;

    BYTE* buf = (BYTE*)CoTaskMemAlloc(total);
    if (!buf) {
        if (outErr) *outErr = L"oom";
        return false;
    }
    ZeroMemory(buf, total);

    auto* unlock = reinterpret_cast<PX_KERB_INTERACTIVE_UNLOCK_LOGON*>(buf);
    unlock->Logon.MessageType = unlockScenario
        ? KerbWorkstationUnlockLogon
        : KerbInteractiveLogon;
    ZeroMemory(&unlock->LogonId, sizeof(unlock->LogonId));

    BYTE* cursor = buf + sizeof(PX_KERB_INTERACTIVE_UNLOCK_LOGON);
    if (dBytes) {
        memcpy(cursor, dom, dBytes);
        InitUnicodeRelative(&unlock->Logon.LogonDomainName, buf, cursor, (USHORT)dBytes);
        cursor += dBytes;
    } else {
        unlock->Logon.LogonDomainName.Length = 0;
        unlock->Logon.LogonDomainName.MaximumLength = 0;
        unlock->Logon.LogonDomainName.Buffer = (PWSTR)(ULONG_PTR)(cursor - buf);
    }

    memcpy(cursor, username, uBytes);
    InitUnicodeRelative(&unlock->Logon.UserName, buf, cursor, (USHORT)uBytes);
    cursor += uBytes;

    memcpy(cursor, password, pBytes);
    InitUnicodeRelative(&unlock->Logon.Password, buf, cursor, (USHORT)pBytes);

    ULONG pkg = 0;
    if (!LookupNegotiatePackageId(&pkg)) {
        // Harnais hors session interactive : package 0 acceptable pour inspection structure.
        pkg = 0;
        if (outErr) *outErr = L"negotiate-fallback0";
    }

    outSer->ulAuthenticationPackage = pkg;
    outSer->clsidCredentialProvider = providerClsid;
    outSer->cbSerialization = (ULONG)total;
    outSer->rgbSerialization = buf;
    return true;
}

bool UnpackKerbSerialization(
    const BYTE* data, ULONG cb,
    ULONG* outMessageType,
    std::wstring& outDomain,
    std::wstring& outUser,
    std::wstring& outPassword)
{
    outDomain.clear();
    outUser.clear();
    outPassword.clear();
    if (!data || cb < sizeof(PX_KERB_INTERACTIVE_UNLOCK_LOGON)) return false;

    const auto* unlock = reinterpret_cast<const PX_KERB_INTERACTIVE_UNLOCK_LOGON*>(data);
    if (outMessageType) *outMessageType = (ULONG)unlock->Logon.MessageType;

    auto readField = [&](const PX_LSA_UNICODE_STRING& u, std::wstring& dest) -> bool {
        ULONG_PTR off = (ULONG_PTR)u.Buffer;
        if (u.Length == 0) {
            dest.clear();
            return true;
        }
        if (off + u.Length > cb) return false;
        if (u.Length % 2) return false;
        dest.assign((const wchar_t*)(data + off), u.Length / sizeof(wchar_t));
        return true;
    };

    if (!readField(unlock->Logon.LogonDomainName, outDomain)) return false;
    if (!readField(unlock->Logon.UserName, outUser)) return false;
    if (!readField(unlock->Logon.Password, outPassword)) return false;
    return true;
}

} // namespace px
