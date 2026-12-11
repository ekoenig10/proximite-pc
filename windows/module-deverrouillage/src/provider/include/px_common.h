#pragma once
#include <windows.h>
#include <wincrypt.h>
#include <ncrypt.h>
#include <string>
#include <vector>
#include <cstdint>
#include <atomic>
#include "credentialprovider_min.h"

#pragma comment(lib, "ncrypt")
#pragma comment(lib, "crypt32")
#pragma comment(lib, "advapi32")
#pragma comment(lib, "ole32")
#pragma comment(lib, "oleaut32")
#pragma comment(lib, "secur32")

namespace px {

constexpr wchar_t kRegPath[] = L"SOFTWARE\\ProximitePC\\Deverrouillage";
constexpr wchar_t kPipeName[] = L"\\\\.\\pipe\\ProximitePC-Deverrouillage-v1";
constexpr wchar_t kBlobPath[] = L"C:\\ProgramData\\ProximitePC\\Deverrouillage\\donnees\\sealed-password.bin";
constexpr wchar_t kPipeKeySystemPath[] = L"C:\\ProgramData\\ProximitePC\\Deverrouillage\\donnees\\cle-pipe-system.bin";
constexpr wchar_t kLogPath[] = L"C:\\ProgramData\\ProximitePC\\Deverrouillage\\events.log";
/** Nom fixe de la clé RSA machine (TPM Platform Crypto Provider, NCRYPT_MACHINE_KEY_FLAG). */
constexpr wchar_t kRsaKeyName[] = L"ProximitePC-Deverrouillage-RSA";
constexpr char kDpapiEntropy[] = "ProximitePC-Deverrouillage-DPAPI-v1";
constexpr uint32_t kTokenMagic = 0x55445850u; // PXDU
constexpr int kTokenSize = 72;
constexpr int kFreshnessMs = 2000;
constexpr DWORD kPipeTimeoutMs = 250;
constexpr DWORD kReadyLatchMs = 6000;

inline void SecureWipe(void* p, size_t n) {
    if (p && n) SecureZeroMemory(p, n);
}

bool IsHarnessMode();

/** Journal : env PROXIMITEPC_EVENTS_LOG, sinon (harnais) %TEMP%, sinon ProgramData prod. */
const wchar_t* ResolveEventsLogPath(wchar_t* buf, size_t cch);

/**
 * Journal UTF-8 sans secret. `motif` sert au rate-limit (~1 ligne/s) sauf force=true
 * (changements d'état / erreurs ponctuelles).
 * LogEventf utilise wvsprintfW : formats limités (%d/%u/%lu/%s) — pas %lld (sinon « ld » littéral).
 */
void LogEvent(const wchar_t* level, const wchar_t* motif, const wchar_t* detail, bool force = false);
void LogEventf(const wchar_t* level, const wchar_t* motif, bool force, const wchar_t* fmt, ...);

bool IsProviderActive();
bool IsResaisieRequired();
void SetResaisieRequired(bool required);
bool ReadConfiguredIdentity(std::wstring& domain, std::wstring& username);

/** Normalise domaine NetBIOS + SAM, ou UPN (domaine vide, user=UPN). */
void NormalizeIdentity(std::wstring& domain, std::wstring& username);

/** SID string du compte configuré (LookupAccountName). false si introuvable. */
bool LookupConfiguredAccountSid(std::wstring& outSid);

enum class TokenFail : int {
    Ok = 0,
    Null,
    Size,
    Magic,
    Version,
    Flags,
    State,
    Freshness,
    Hmac,
};

bool TryReadFreshUnlockToken(std::vector<uint8_t>& outToken, DWORD timeoutMs = kPipeTimeoutMs, DWORD* outWinErr = nullptr);
bool ValidateUnlockToken(const uint8_t* data, size_t len, const uint8_t* pipeKey32, TokenFail* fail = nullptr, int64_t* outDeltaMs = nullptr);
bool LoadSystemPipeKey(uint8_t outKey32[32], LONG* outNte = nullptr);

/**
 * Descellement réel : CryptUnprotectData (LocalMachine + entropie) puis NCryptDecrypt OAEP-SHA256.
 * machineKey=true → NCRYPT_MACHINE_KEY_FLAG (production). false pour clés de test utilisateur.
 */
bool UnsealPasswordBlob(
    const uint8_t* blob, size_t blobLen,
    const wchar_t* keyName,
    bool machineKey,
    std::vector<uint8_t>& outUtf8,
    const wchar_t** outStep = nullptr,
    LONG* outCode = nullptr);

bool UnsealPasswordFromDisk(std::vector<uint8_t>& outUtf8, const wchar_t** outStep = nullptr, LONG* outCode = nullptr);

bool LookupNegotiatePackageId(ULONG* outPackageId);

/**
 * Emballage KERB_INTERACTIVE_UNLOCK_LOGON (pointeurs relatifs).
 * MessageType = KerbWorkstationUnlockLogon (unlock) ou KerbInteractiveLogon (logon).
 */
bool BuildKerbUnlockSerialization(
    const wchar_t* domain,
    const wchar_t* username,
    const wchar_t* password,
    bool unlockScenario,
    const GUID& providerClsid,
    CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* outSer,
    const wchar_t** outErr = nullptr);

/** Dépaquete un blob Kerberos pour tests harnais (faux secret). Efface outPassword via SecureWipe après usage. */
bool UnpackKerbSerialization(
    const BYTE* data, ULONG cb,
    ULONG* outMessageType,
    std::wstring& outDomain,
    std::wstring& outUser,
    std::wstring& outPassword);

void SetHarnessMode(bool enabled, const wchar_t* fakeSecret);
const wchar_t* HarnessFakeSecret();
void SetHarnessPipeKey(const uint8_t key32[32]);
bool GetHarnessPipeKey(uint8_t out32[32]);
void SetHarnessUnsealBlob(const uint8_t* blob, size_t len, const wchar_t* keyName, bool machineKey);
bool HarnessHasPendingUnlock();
void SetHarnessPendingUnlock(bool v);

const wchar_t* TokenFailName(TokenFail f);

} // namespace px
