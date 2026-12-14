#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <CommCtrl.h>
#include <cstdint>
#include <cstdio>

// No managed callbacks: this procedure must outlive Mono and Unity's providers.
static constexpr UINT_PTR SubclassId = 0x53475147;
static HWND playerWindow = nullptr;
static volatile LONG installed = 0, closing = 0, forwarded = 0, blocked = 0;
static volatile LONG blockedRoot = 0, blockedAfterUnload = 0, destroyed = 0, unloaded = 0, lastError = 0;
static wchar_t evidencePath[32768] = {};

struct GuardStats
{
    int32_t installed, closing, forwardedRequests, blockedRequests, blockedRootRequests;
    int32_t blockedAfterPluginUnload, windowDestroyed, pluginUnloaded, lastError;
};

static GuardStats Snapshot()
{
    return { installed, closing, forwarded, blocked, blockedRoot, blockedAfterUnload, destroyed, unloaded, lastError };
}

static void WriteEvidence(const char* phase)
{
    if (!evidencePath[0]) return;
    GuardStats s = Snapshot();
    char text[1024] = {};
    int length = sprintf_s(text, "{\"phase\":\"%s\",\"installed\":%d,\"closing\":%d,\"forwardedRequests\":%d,\"blockedRequests\":%d,\"blockedRootRequests\":%d,\"blockedAfterPluginUnload\":%d,\"windowDestroyed\":%d,\"pluginUnloaded\":%d,\"lastError\":%d}\n", phase, s.installed, s.closing, s.forwardedRequests, s.blockedRequests, s.blockedRootRequests, s.blockedAfterPluginUnload, s.windowDestroyed, s.pluginUnloaded, s.lastError);
    HANDLE file = CreateFileW(evidencePath, GENERIC_WRITE, FILE_SHARE_READ, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD written = 0;
    if (length > 0) WriteFile(file, text, static_cast<DWORD>(length), &written, nullptr);
    CloseHandle(file);
}

static LRESULT CALLBACK GuardProcedure(HWND window, UINT message, WPARAM wParam, LPARAM lParam, UINT_PTR, DWORD_PTR)
{
    if (message == WM_GETOBJECT)
    {
        if (InterlockedCompareExchange(&closing, 0, 0))
        {
            InterlockedIncrement(&blocked);
            if (static_cast<LONG>(lParam) == -25) InterlockedIncrement(&blockedRoot);
            if (InterlockedCompareExchange(&unloaded, 0, 0)) InterlockedIncrement(&blockedAfterUnload);
            WriteEvidence("blocked-after-closing");
            return 0;
        }
        InterlockedIncrement(&forwarded);
    }
    LRESULT result = DefSubclassProc(window, message, wParam, lParam);
    if (message == WM_NCDESTROY)
    {
        RemoveWindowSubclass(window, GuardProcedure, SubclassId);
        InterlockedExchange(&destroyed, 1);
        playerWindow = nullptr;
        WriteEvidence("window-destroyed");
    }
    return result;
}

static BOOL CALLBACK SelectPlayerWindow(HWND window, LPARAM)
{
    DWORD pid = 0;
    DWORD thread = GetWindowThreadProcessId(window, &pid);
    wchar_t className[128] = {};
    GetClassNameW(window, className, 128);
    if (pid == GetCurrentProcessId() && thread == GetCurrentThreadId() && GetWindow(window, GW_OWNER) == nullptr && wcscmp(className, L"UnityWndClass") == 0)
    {
        playerWindow = window;
        return FALSE;
    }
    return TRUE;
}

extern "C" __declspec(dllexport) int __cdecl SanguoGuardInstall()
{
    if (installed && IsWindow(playerWindow)) return 1;
    InterlockedExchange(&installed, 0);
    EnumThreadWindows(GetCurrentThreadId(), SelectPlayerWindow, 0);
    if (!playerWindow) { InterlockedExchange(&lastError, ERROR_INVALID_WINDOW_HANDLE); return 0; }
    HMODULE self = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN, reinterpret_cast<LPCWSTR>(&GuardProcedure), &self))
    {
        InterlockedExchange(&lastError, static_cast<LONG>(GetLastError())); return 0;
    }
    if (!SetWindowSubclass(playerWindow, GuardProcedure, SubclassId, 0))
    {
        InterlockedExchange(&lastError, static_cast<LONG>(GetLastError())); return 0;
    }
    InterlockedExchange(&installed, 1);
    InterlockedExchange(&destroyed, 0);
    InterlockedExchange(&lastError, 0);
    return 1;
}

extern "C" __declspec(dllexport) void __cdecl SanguoGuardSetEvidencePath(const wchar_t* path)
{
    if (path) wcsncpy_s(evidencePath, path, _TRUNCATE);
    WriteEvidence("evidence-attached");
}

extern "C" __declspec(dllexport) void __cdecl SanguoGuardBeginShutdown()
{
    InterlockedExchange(&closing, 1);
    WriteEvidence("closing");
}

extern "C" __declspec(dllexport) void __cdecl SanguoGuardGetStats(GuardStats* stats)
{
    if (stats) *stats = Snapshot();
}

// Pinning retains the callback code even if Unity releases its plugin reference.
extern "C" __declspec(dllexport) void __stdcall UnityPluginLoad(void*)
{
}

extern "C" __declspec(dllexport) void __stdcall UnityPluginUnload()
{
    InterlockedExchange(&closing, 1);
    InterlockedExchange(&unloaded, 1);
    WriteEvidence("plugin-unloaded");
}
