#pragma once
#include "Protocol.h"
#include <sddl.h>
#include <wtsapi32.h>
#include <apiquery2.h>
#include <strsafe.h>

namespace maysa {
// Allocate and pin one ring per locked capture stream. In a non-service host,
// e.g. the offline test harness, the name is local and invisible to the app.
class Transport final {
    HANDLE section_{};
    Shared* shared_{};
    DWORD session_{};
    bool local_{};
    wchar_t sddl_[420]{};
    wchar_t endpoint_[40]{};

    static bool TokenIdentity(PSID dest) noexcept {
        HANDLE token{};
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
        alignas(void*) BYTE data[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE]{};
        DWORD size{};
        const bool ok = GetTokenInformation(token, TokenUser, data, sizeof(data), &size)
            && CopySid(SECURITY_MAX_SID_SIZE, dest, reinterpret_cast<TOKEN_USER*>(data)->User.Sid);
        CloseHandle(token);
        return ok;
    }

    static bool ConsoleUser(DWORD session, PSID dest) noexcept {
        if (!IsApiSetImplemented("ext-ms-win-session-wtsapi32-l1-1-0")) return false;
        wchar_t* user{};
        wchar_t* domain{};
        DWORD bytes{};
        bool ok = false;
        if (WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, session,
                WTSUserName, &user, &bytes) && user && user[0]
            && WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, session,
                WTSDomainName, &domain, &bytes) && domain && domain[0]) {
            wchar_t account[520]{}, resolved[260]{};
            DWORD sidSize = SECURITY_MAX_SID_SIZE, chars = ARRAYSIZE(resolved);
            SID_NAME_USE type{};
            ok = SUCCEEDED(StringCchPrintfW(account, ARRAYSIZE(account), L"%s\\%s", domain, user))
                && LookupAccountNameW(nullptr, account, dest, &sidSize, resolved, &chars, &type)
                && type == SidTypeUser && session == WTSGetActiveConsoleSessionId();
        }
        if (user) WTSFreeMemory(user);
        if (domain) WTSFreeMemory(domain);
        return ok;
    }

public:
    void Prepare(REFGUID id, bool verifiedCapture) noexcept {
        DWORD processSession{};
        alignas(void*) BYTE sid[SECURITY_MAX_SID_SIZE]{};
        if (id == GUID_NULL || !StringFromGUID2(id, endpoint_, ARRAYSIZE(endpoint_))
            || !ProcessIdToSessionId(GetCurrentProcessId(), &processSession)
            || !TokenIdentity(sid)) return;
        local_ = processSession != 0;
        if (!local_ && !verifiedCapture) return;
        session_ = local_ ? processSession : WTSGetActiveConsoleSessionId();
        if (!session_ || session_ == 0xffffffff) return;
        if (!local_ && ((!IsWellKnownSid(sid, WinLocalServiceSid)
                && !IsWellKnownSid(sid, WinLocalSystemSid)) || !ConsoleUser(session_, sid))) return;
        wchar_t* text{};
        if (!ConvertSidToStringSidW(sid, &text)) return;
        const auto hr = StringCchPrintfW(sddl_, ARRAYSIZE(sddl_),
            L"D:P(A;;GA;;;SY)(A;;GA;;;LS)(A;;0x00020006;;;%s)", text);
        LocalFree(text);
        if (FAILED(hr)) sddl_[0] = 0;
    }

    Shared* Open(unsigned rate, unsigned channels, unsigned maxBlock) noexcept {
        if (!sddl_[0] || section_ || (!local_ && session_ != WTSGetActiveConsoleSessionId())) return nullptr;
        PSECURITY_DESCRIPTOR descriptor = nullptr;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl_, SDDL_REVISION_1,
                &descriptor, nullptr)) return nullptr;
        SECURITY_ATTRIBUTES security{sizeof(SECURITY_ATTRIBUTES), descriptor, FALSE};
        for (unsigned i = 0; i < Slots; ++i) {
            wchar_t name[128]{};
            if (FAILED(StringCchPrintfW(name, ARRAYSIZE(name), L"%s\\MaysaPad.%s.V2.%lu.%s.%u",
                    local_ ? L"Local" : L"Global", local_ ? L"Lab" : L"Mic", session_, endpoint_, i))) break;
            SetLastError(ERROR_SUCCESS);
            HANDLE h = CreateFileMappingW(INVALID_HANDLE_VALUE, &security, PAGE_READWRITE, 0,
                static_cast<DWORD>(sizeof(Shared)), name);
            if (!h) continue;
            if (GetLastError() == ERROR_ALREADY_EXISTS) { CloseHandle(h); continue; }
            auto* view = static_cast<Shared*>(MapViewOfFile(h, FILE_MAP_WRITE, 0, 0, sizeof(Shared)));
            if (!view || !VirtualLock(view, sizeof(Shared))) {
                if (view) UnmapViewOfFile(view);
                CloseHandle(h);
                break;
            }
            section_ = h;
            shared_ = view;
            view->magic = Magic;
            view->version = Version;
            view->rate = rate;
            view->channels = channels;
            view->maxBlock = maxBlock;
            InterlockedExchange64(&view->online, 1);
            break;
        }
        LocalFree(descriptor);
        return shared_;
    }

    void Close() noexcept {
        if (!section_) return;
        InterlockedExchange64(&shared_->online, 0);
        InterlockedExchange64(&shared_->pulse, 0);
        VirtualUnlock(shared_, sizeof(Shared));
        UnmapViewOfFile(shared_);
        CloseHandle(section_);
        shared_ = nullptr;
        section_ = nullptr;
    }
    ~Transport() { Close(); }
};
} // namespace maysa
