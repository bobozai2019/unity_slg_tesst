#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

struct Stats { int32_t installed, closing, forwarded, blocked, rootBlocked, afterUnload, destroyed, unloaded, lastError; };
static int rootCalls = 0;
static LRESULT CALLBACK FakePlayer(HWND window, UINT message, WPARAM wParam, LPARAM lParam)
{
    if (message == WM_GETOBJECT) { rootCalls++; return 42; }
    if (message == WM_APP + 1) return 73;
    return DefWindowProcW(window, message, wParam, lParam);
}

template<typename T> static T Function(HMODULE module, const char* name)
{
#pragma warning(push)
#pragma warning(disable:4191)
    return reinterpret_cast<T>(GetProcAddress(module, name));
#pragma warning(pop)
}

int wmain(int argc, wchar_t** argv)
{
    if (argc != 3) return 2;
    auto directory = std::filesystem::absolute(argv[2]);
    std::filesystem::create_directories(directory);
    HMODULE module = LoadLibraryW(argv[1]);
    if (!module) return 3;
    auto install = Function<int(__cdecl*)()>(module, "SanguoGuardInstall");
    auto begin = Function<void(__cdecl*)()>(module, "SanguoGuardBeginShutdown");
    auto getStats = Function<void(__cdecl*)(Stats*)>(module, "SanguoGuardGetStats");
    auto setPath = Function<void(__cdecl*)(const wchar_t*)>(module, "SanguoGuardSetEvidencePath");
    auto unload = Function<void(__stdcall*)()>(module, "UnityPluginUnload");
    if (!install || !begin || !getStats || !setPath || !unload) return 4;
    std::vector<std::pair<std::string, bool>> checks;
    checks.emplace_back("MissingOwnWindowRejected", install() == 0);
    WNDCLASSW type = {}; type.hInstance = GetModuleHandleW(nullptr); type.lpfnWndProc = FakePlayer; type.lpszClassName = L"UnityWndClass";
    if (!RegisterClassW(&type)) return 5;
    HWND window = CreateWindowExW(0, type.lpszClassName, L"Native guard contract", WS_OVERLAPPEDWINDOW, 0, 0, 100, 100, nullptr, nullptr, type.hInstance, nullptr);
    if (!window) return 6;
    checks.emplace_back("InstalledOnOwnWindow", install() == 1);
    checks.emplace_back("RunningRootRequestForwarded", SendMessageW(window, WM_GETOBJECT, 0, -25) == 42);
    checks.emplace_back("OtherMessageForwarded", SendMessageW(window, WM_APP + 1, 0, 0) == 73);
    DestroyWindow(window);
    window = CreateWindowExW(0, type.lpszClassName, L"Recreated native guard contract", WS_OVERLAPPEDWINDOW, 0, 0, 100, 100, nullptr, nullptr, type.hInstance, nullptr);
    if (!window) return 7;
    checks.emplace_back("RecreatedOwnWindowRebound", install() == 1 && SendMessageW(window, WM_GETOBJECT, 0, -25) == 42);
    Stats stats = {}; getStats(&stats);
    checks.emplace_back("SuccessfulRebindClearsOldError", stats.lastError == 0 && stats.destroyed == 0);
    setPath((directory / L"contract-native.json").c_str());
    int before = rootCalls;
    begin();
    checks.emplace_back("ClosingRootRequestBlocked", SendMessageW(window, WM_GETOBJECT, 0, -25) == 0 && rootCalls == before);
    checks.emplace_back("ClosingMsaaRequestBlocked", SendMessageW(window, WM_GETOBJECT, 0, -4) == 0 && rootCalls == before);
    checks.emplace_back("ClosingOtherMessageForwarded", SendMessageW(window, WM_APP + 1, 0, 0) == 73);
    FreeLibrary(module);
    checks.emplace_back("NativeCallbackModuleStillMapped", GetModuleHandleW(L"SanguoWindowGuard.dll") != nullptr);
    unload();
    checks.emplace_back("RequestAfterPluginUnloadStillBlocked", SendMessageW(window, WM_GETOBJECT, 0, -25) == 0 && rootCalls == before);
    getStats(&stats);
    checks.emplace_back("NativeLifecycleCountsRecorded", stats.installed == 1 && stats.closing == 1 && stats.forwarded >= 2 && stats.rootBlocked >= 2 && stats.afterUnload >= 1 && stats.unloaded == 1);
    DestroyWindow(window);
    getStats(&stats);
    checks.emplace_back("WindowDestructionCleansSubclass", stats.destroyed == 1);
    bool passed = true;
    std::ofstream report(directory / L"contract.json");
    report << "{\"checks\":[";
    for (size_t i = 0; i < checks.size(); i++)
    {
        if (i) report << ',';
        report << "{\"name\":\"" << checks[i].first << "\",\"passed\":" << (checks[i].second ? "true" : "false") << '}';
        passed &= checks[i].second;
    }
    report << "],\"passed\":" << (passed ? "true" : "false") << '}';
    return passed ? 0 : 1;
}
