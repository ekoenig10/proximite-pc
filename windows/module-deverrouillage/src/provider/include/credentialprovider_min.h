#pragma once
#include <windows.h>
#include <objbase.h>
#include <propidl.h>

typedef struct _CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION {
    ULONG ulAuthenticationPackage;
    GUID clsidCredentialProvider;
    ULONG cbSerialization;
    byte* rgbSerialization;
} CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION;

typedef enum _CREDENTIAL_PROVIDER_USAGE_SCENARIO {
    CPUS_INVALID = 0,
    CPUS_LOGON = 1,
    CPUS_UNLOCK_WORKSTATION = 2,
    CPUS_CHANGE_PASSWORD = 3,
    CPUS_CREDUI = 4,
} CREDENTIAL_PROVIDER_USAGE_SCENARIO;

typedef enum _CREDENTIAL_PROVIDER_FIELD_TYPE {
    CPFT_INVALID = 0,
    CPFT_LARGE_TEXT = 1,
    CPFT_SMALL_TEXT = 2,
    CPFT_COMMAND_LINK = 3,
    CPFT_EDIT_TEXT = 4,
    CPFT_PASSWORD_TEXT = 5,
    CPFT_TILE_IMAGE = 6,
    CPFT_CHECKBOX = 7,
    CPFT_SUBMIT_BUTTON = 8,
    CPFT_COMBOBOX = 9,
} CREDENTIAL_PROVIDER_FIELD_TYPE;

typedef enum _CREDENTIAL_PROVIDER_FIELD_STATE {
    CPFS_HIDDEN = 0,
    CPFS_DISPLAY_IN_SELECTED_TILE = 1,
    CPFS_DISPLAY_IN_DESELECTED_TILE = 2,
    CPFS_DISPLAY_IN_BOTH = 3,
} CREDENTIAL_PROVIDER_FIELD_STATE;

typedef enum _CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE {
    CPFIS_NONE = 0,
    CPFIS_READONLY = 1,
    CPFIS_DISABLED = 2,
    CPFIS_FOCUSED = 3,
} CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE;

typedef struct _CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR {
    DWORD dwFieldID;
    CREDENTIAL_PROVIDER_FIELD_TYPE cpft;
    LPWSTR pszLabel;
    GUID guidFieldType;
} CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR;

typedef enum _CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE {
    CPGSR_NO_CREDENTIAL_NOT_FINISHED = 0,
    CPGSR_NO_CREDENTIAL_FINISHED = 1,
    CPGSR_RETURN_CREDENTIAL_FINISHED = 2,
    CPGSR_RETURN_NO_CREDENTIAL_FINISHED = 3,
} CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE;

typedef enum _CREDENTIAL_PROVIDER_STATUS_ICON {
    CPSI_NONE = 0,
    CPSI_ERROR = 1,
    CPSI_WARNING = 2,
    CPSI_SUCCESS = 3,
} CREDENTIAL_PROVIDER_STATUS_ICON;

/** Pas de tuile par défaut (LogonUI n'autologon pas tant que non prêt). */
#ifndef CREDENTIAL_PROVIDER_NO_DEFAULT
#define CREDENTIAL_PROVIDER_NO_DEFAULT ((DWORD)0xFFFFFFFF)
#endif

struct ICredentialProviderCredentialEvents : public IUnknown {
    // Méthodes UI (SetFieldState, etc.) non utilisées ici — QI IUnknown suffit pour Advise.
};

// {34201e5a-a787-41a3-a5a4-bd6daf5dc238} is credential; events:
// {9090BE59-5280-4F72-A7CE-530E4830D6B5}
static const GUID IID_ICredentialProviderEvents =
    {0x9090BE59, 0x5280, 0x4F72, {0xA7, 0xCE, 0x53, 0x0E, 0x48, 0x30, 0xD6, 0xB5}};

struct ICredentialProviderEvents : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE CredentialsChanged(UINT_PTR upAdviseContext) = 0;
};

// IIDs (définis localement pour éviter dépendance uuid.lib / INITGUID)
static const GUID PX_IID_IUnknown =
    {0x00000000,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};
static const GUID PX_IID_IClassFactory =
    {0x00000001,0x0000,0x0000,{0xC0,0x00,0x00,0x00,0x00,0x00,0x00,0x46}};
static const GUID IID_ICredentialProvider =
    {0xd27c3481,0x5a1c,0x45b2,{0x8a,0xaa,0xc2,0x0e,0xbb,0xe8,0x22,0x9e}};
static const GUID IID_ICredentialProviderCredential =
    {0x34201e5a,0xa787,0x41a3,{0xa5,0xa4,0xbd,0x6d,0xaf,0x5d,0xc2,0x38}};
static const GUID IID_ICredentialProviderCredential2 =
    {0xfd672c54,0x40ea,0x4d6e,{0x9b,0x49,0xcf,0xb1,0xa7,0x50,0x7b,0xd7}};
static const GUID IID_ICredentialProviderSetUserArray =
    {0x095c1484,0x1c0c,0x4388,{0x9c,0x6d,0x50,0x0e,0x61,0xbf,0x84,0xbd}};
static const GUID IID_ICredentialProviderUserArray =
    {0x90c119ae,0x0f18,0x4520,{0xa1,0xf1,0x11,0x43,0x66,0xa4,0x0f,0xe8}};
static const GUID IID_ICredentialProviderUser =
    {0x13793285,0x3ea6,0x40fd,{0xb4,0x20,0x15,0xf4,0x7d,0xa4,0x1f,0xbb}};

#ifndef NTSTATUS
typedef LONG NTSTATUS;
#endif

typedef enum _CREDENTIAL_PROVIDER_ACCOUNT_OPTIONS {
    CPAO_NONE = 0,
    CPAO_EMPTY_LOCAL = 0x1,
    CPAO_EMPTY_CONNECTED = 0x2,
} CREDENTIAL_PROVIDER_ACCOUNT_OPTIONS;

struct ICredentialProviderCredential : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE Advise(ICredentialProviderCredentialEvents* pcpce) = 0;
    virtual HRESULT STDMETHODCALLTYPE UnAdvise(void) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetSelected(BOOL* pbAutoLogon) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetDeselected(void) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetFieldState(DWORD dwFieldID, CREDENTIAL_PROVIDER_FIELD_STATE* pcpfs, CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* pcpfis) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetStringValue(DWORD dwFieldID, LPWSTR* ppsz) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetBitmapValue(DWORD dwFieldID, HBITMAP* phbmp) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetCheckboxValue(DWORD dwFieldID, BOOL* pbChecked, LPWSTR* ppszLabel) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetSubmitButtonValue(DWORD dwFieldID, DWORD* pdwAdjacentTo) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetComboBoxValueCount(DWORD dwFieldID, DWORD* pcItems, DWORD* pdwSelectedItem) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetComboBoxValueAt(DWORD dwFieldID, DWORD dwItem, LPWSTR* ppszItem) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetStringValue(DWORD dwFieldID, LPCWSTR psz) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetCheckboxValue(DWORD dwFieldID, BOOL bChecked) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetComboBoxSelectedValue(DWORD dwFieldID, DWORD dwSelectedItem) = 0;
    virtual HRESULT STDMETHODCALLTYPE CommandLinkClicked(DWORD dwFieldID) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetSerialization(CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* pcpgsr, CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* pcpcs, LPWSTR* ppszOptionalStatusText, CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon) = 0;
    virtual HRESULT STDMETHODCALLTYPE ReportResult(NTSTATUS ntsStatus, NTSTATUS ntsSubstatus, LPWSTR* ppszOptionalStatusText, CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon) = 0;
};

struct ICredentialProviderCredential2 : public ICredentialProviderCredential {
    virtual HRESULT STDMETHODCALLTYPE GetUserSid(LPWSTR* sid) = 0;
};

struct ICredentialProviderUser : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetSid(LPWSTR* sid) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetProviderID(GUID* providerID) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetStringValue(const PROPERTYKEY& key, LPWSTR* stringValue) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetValue(const PROPERTYKEY& key, PROPVARIANT* value) = 0;
};

struct ICredentialProviderUserArray : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE SetProviderFilter(REFGUID guidProviderToFilterTo) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAccountOptions(CREDENTIAL_PROVIDER_ACCOUNT_OPTIONS* options) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetCount(DWORD* userCount) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAt(DWORD userIndex, ICredentialProviderUser** user) = 0;
};

struct ICredentialProviderSetUserArray : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE SetUserArray(ICredentialProviderUserArray* users) = 0;
};

struct ICredentialProvider : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, DWORD dwFlags) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetSerialization(const CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* pcpcs) = 0;
    virtual HRESULT STDMETHODCALLTYPE Advise(ICredentialProviderEvents* pcpe, UINT_PTR upAdviseContext) = 0;
    virtual HRESULT STDMETHODCALLTYPE UnAdvise(void) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetFieldDescriptorCount(DWORD* pdwCount) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetFieldDescriptorAt(DWORD dwIndex, CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** ppcpfd) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetCredentialCount(DWORD* pdwCount, DWORD* pdwDefault, BOOL* pbAutoLogonWithDefault) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetCredentialAt(DWORD dwIndex, ICredentialProviderCredential** ppcpc) = 0;
};

inline HRESULT PxDupStr(LPCWSTR src, LPWSTR* dest) {
    if (!dest) return E_POINTER;
    *dest = nullptr;
    if (!src) return S_OK;
    size_t n = wcslen(src) + 1;
    *dest = (LPWSTR)CoTaskMemAlloc(n * sizeof(wchar_t));
    if (!*dest) return E_OUTOFMEMORY;
    memcpy(*dest, src, n * sizeof(wchar_t));
    return S_OK;
}
