#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <ole2.h>
#include <UIAutomation.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <string>

struct Target { DWORD pid; HWND window; };
static BOOL CALLBACK FindWindow(HWND window, LPARAM context)
{
    auto target = reinterpret_cast<Target*>(context);
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    wchar_t name[128] = {};
    GetClassNameW(window, name, 128);
    if (pid == target->pid && wcscmp(name, L"UnityWndClass") == 0 && GetWindow(window, GW_OWNER) == nullptr)
    {
        target->window = window;
        return FALSE;
    }
    return TRUE;
}

int wmain(int argc, wchar_t** argv)
{
    if (argc != 5 && argc != 6) return 2;
    const std::filesystem::path exe = std::filesystem::absolute(argv[1]);
    const std::filesystem::path output = std::filesystem::absolute(argv[2]);
    int runs = _wtoi(argv[4]);
    if (runs < 1 || runs > 30) return 2;
    int timeoutSeconds = argc == 6 ? _wtoi(argv[5]) : 60;
    if (timeoutSeconds < 1 || timeoutSeconds > 1800) return 2;
    HRESULT initialized = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (FAILED(initialized)) return 3;
    IUIAutomation* client = nullptr;
    HRESULT created = CoCreateInstance(CLSID_CUIAutomation, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&client));
    if (FAILED(created)) { CoUninitialize(); return 4; }
    IUIAutomation2* client2 = nullptr;
    if (SUCCEEDED(client->QueryInterface(IID_PPV_ARGS(&client2))))
    {
        client2->put_ConnectionTimeout(500);
        client2->put_TransactionTimeout(500);
        client2->Release();
    }
    bool passed = true;
    for (int run = 1; run <= runs; run++)
    {
        auto directory = output / (L"run-" + std::to_wstring(run));
        std::filesystem::create_directories(directory);
        std::wstring command = L"\"" + exe.wstring() + L"\" " + argv[3] + L" \"" + directory.wstring() + L"\" -screen-width 540 -screen-height 960 -logFile \"" + (directory / L"player.log").wstring() + L"\"";
        STARTUPINFOW startup = {}; startup.cb = sizeof(startup);
        startup.dwFlags = STARTF_USESHOWWINDOW; startup.wShowWindow = SW_HIDE;
        PROCESS_INFORMATION process = {};
        if (!CreateProcessW(nullptr, command.data(), nullptr, nullptr, FALSE, 0, nullptr, exe.parent_path().c_str(), &startup, &process)) { passed = false; break; }
        CloseHandle(process.hThread);
        Target target = { process.dwProcessId, nullptr };
        unsigned long requests = 0, successful = 0, failed = 0;
        ULONGLONG started = GetTickCount64();
        bool timedOut = false;
        while (WaitForSingleObject(process.hProcess, 0) == WAIT_TIMEOUT)
        {
            if (!target.window || !IsWindow(target.window)) { target.window = nullptr; EnumWindows(FindWindow, reinterpret_cast<LPARAM>(&target)); }
            if (target.window)
            {
                IUIAutomationElement* element = nullptr;
                HRESULT result = client->ElementFromHandle(target.window, &element);
                requests++;
                if (SUCCEEDED(result) && element)
                {
                    CONTROLTYPEID type = 0;
                    result = element->get_CurrentControlType(&type);
                    if (SUCCEEDED(result)) successful++; else failed++;
                    element->Release();
                }
                else failed++;
            }
            else Sleep(1);
            if (GetTickCount64() - started > static_cast<ULONGLONG>(timeoutSeconds) * 1000)
            {
                timedOut = true;
                // Only the child process created by this probe is eligible for timeout cleanup.
                TerminateProcess(process.hProcess, 124);
                WaitForSingleObject(process.hProcess, 5000);
                break;
            }
        }
        DWORD exitCode = 0; GetExitCodeProcess(process.hProcess, &exitCode);
        CloseHandle(process.hProcess);
        std::ofstream report(directory / L"uia-probe.json");
        report << "{\"pid\":" << target.pid << ",\"exitCode\":" << static_cast<LONG>(exitCode)
            << ",\"uiaRequests\":" << requests << ",\"successfulQueries\":" << successful
            << ",\"failedQueries\":" << failed << ",\"timeoutSeconds\":" << timeoutSeconds << ",\"timedOut\":" << (timedOut ? "true" : "false") << "}";
        report.close();
        std::cout << "run " << run << " exit " << static_cast<LONG>(exitCode) << " queries " << requests << " success " << successful << std::endl;
        passed &= exitCode == 0 && successful > 0 && !timedOut;
    }
    client->Release(); CoUninitialize();
    return passed ? 0 : 1;
}
