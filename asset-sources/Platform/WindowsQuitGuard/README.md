# Four Biomes Windows quit callback guard

The Windows x86_64 build of FourBiomesWorld uses the project-owned [native guard](WindowsQuitGuard.cpp) with Unity 6000.4.0f1. Keep the [prebuilt DLL](../../../sanguo/Assets/Game/Runtime/Platform/Plugins/x86_64/SanguoWindowGuard.dll) and its .meta together. Android, iOS, WebGL and the Unity Editor do not load it.

The original failure was a null read in `PlayerMainWndProc +0x829` when a UI Automation root-provider request reached the window during shutdown. The guard handles that specific case.

[WindowsQuitGuard.cs](../../../sanguo/Assets/Game/Runtime/Platform/WindowsQuitGuard.cs) installs the callback on the Unity main window before the first scene loads. It registers `BeginShutdown` with `Application.quitting`. The native code forwards normal requests through [DefSubclassProc](https://learn.microsoft.com/en-us/windows/win32/api/commctrl/nf-commctrl-defsubclassproc). Once closing starts, [WM_GETOBJECT](https://learn.microsoft.com/en-us/windows/win32/winauto/wm-getobject) returns zero. No system accessibility setting is changed.

The native [window subclass](https://learn.microsoft.com/en-us/windows/win32/api/commctrl/nf-commctrl-setwindowsubclass) uses no managed delegate. [GetModuleHandleExW](https://learn.microsoft.com/en-us/windows/win32/api/libloaderapi/nf-libloaderapi-getmodulehandleexw) pins the module so the callback remains available during library shutdown. The guard removes the subclass on `WM_NCDESTROY` and can rebind a recreated window.

## Rebuild

Rebuilding requires Visual Studio C++ x64 tools and a Windows 10 or 11 SDK. Run the first command from the repository root to rebuild the DLL. The other two commands build the optional native test executables.

```powershell
& asset-sources/Platform/WindowsQuitGuard/Build.ps1
& asset-sources/Platform/WindowsQuitGuard/Build.ps1 -Contract
& asset-sources/Platform/WindowsQuitGuard/Build.ps1 -Probe
```

[Build.ps1](Build.ps1) locates Visual Studio with `vswhere` and reads the SDK installation path from the registry. Build intermediates and test executables go to `.tmp/four-biomes/native-windows-quit-guard/`. The default command copies the DLL into the project and updates the [build receipt](build-receipt.json) with the source and DLL SHA-256 hashes, compiler version and SDK version.

After rebuilding the DLL, run **Sanguo → Platform → Configure Windows Quit Guard**. The [build check](../../../sanguo/Assets/Game/Editor/Platform/WindowsQuitGuardBuildCheck.cs) requires the matching receipt and a preloaded Windows x86_64 importer. The menu command also excludes native test sources from player builds.

## Verify

- [WindowsQuitGuardContract](../../../sanguo/Assets/Game/Tests/Fixtures/Native/WindowsQuitGuardContract.cpp) takes an absolute DLL path and an output directory. It checks message forwarding, shutdown filtering, window recreation, module pinning, simulated plugin unload and subclass removal.
- [WindowsQuitProbe](../../../sanguo/Assets/Game/Tests/Fixtures/Native/WindowsQuitProbe.cpp) takes a player executable, output directory, verification flag, run count and optional timeout in seconds. Use a player that handles the supplied flag and exits on its own. The probe starts a separate hidden process per run, queries it via [ElementFromHandle](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomation-elementfromhandle) and records `uia-probe.json`. The default timeout is 60 seconds. A timeout ends only the child it started and records exit code 124.
- A caller can supply an evidence directory to `PrepareForQuit` to request `windows-quit-guard.json`. The standard `Application.quitting` path does not select a directory. Check the lifecycle counters directly. A zero exit code alone cannot establish whether the process dispatched `WM_NCDESTROY` or called `UnityPluginUnload`.
