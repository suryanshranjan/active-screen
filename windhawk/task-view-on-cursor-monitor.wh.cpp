// ==WindhawkMod==
// @id              task-view-on-cursor-monitor
// @name            Task view on cursor monitor
// @description     Opens Windows' own Task view (Win+Tab, three-finger swipe up) on the monitor where the cursor is
// @version         1.0
// @author          ActiveScreen
// @github          https://github.com/suryanshranjan/active-screen
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -lole32
// ==/WindhawkMod==

// ==WindhawkModReadme==
/*
# Task view on cursor monitor

With more than one monitor, Windows opens Task view (Win+Tab, the Task view
button, or a three-finger swipe up on the touchpad) on a monitor of its own
choosing. This mod opens it on the monitor where the mouse cursor is.

Task view itself is unchanged: same look, same animation, same desktops bar.
Only the monitor it is shown on is chosen differently. With a single monitor
the mod changes nothing.

Companion to the "Alt+Tab per monitor" mod and to ActiveScreen
(https://github.com/suryanshranjan/active-screen).
*/
// ==/WindhawkModReadme==

#include <windhawk_utils.h>

#include <servprov.h>

#include <winrt/base.h>

// {C2F03A33-21F5-47FA-B4BB-156362A2F239}
const CLSID CLSID_ImmersiveShell = {
    0xC2F03A33, 0x21F5, 0x47FA, {0xB4, 0xBB, 0x15, 0x63, 0x62, 0xA2, 0xF2, 0x39}};

// {47094E3A-0CF2-430F-806F-CF9E4F0F12DD}
const GUID SID_IImmersiveMonitorService = {
    0x47094E3A, 0x0CF2, 0x430F, {0x80, 0x6F, 0xCF, 0x9E, 0x4F, 0x0F, 0x12, 0xDD}};

// {4D4C1E64-E410-4FAA-BAFA-59CA069BFEC2}
const IID IID_IImmersiveMonitorManager = {
    0x4D4C1E64, 0xE410, 0x4FAA, {0xBA, 0xFA, 0x59, 0xCA, 0x06, 0x9B, 0xFE, 0xC2}};

// The returned monitors are IImmersiveMonitor objects.
struct IImmersiveMonitorManager : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetCount(UINT* count) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetConnectedCount(UINT* count) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAt(UINT index, IUnknown** monitor) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetFromHandle(HMONITOR monitorHandle,
                                                    IUnknown** monitor) = 0;
};

winrt::com_ptr<IUnknown> GetCursorImmersiveMonitor() {
    if (GetSystemMetrics(SM_CMONITORS) < 2) {
        return nullptr;  // one monitor: leave Windows alone
    }

    POINT pt;
    if (!GetCursorPos(&pt)) {
        return nullptr;
    }
    HMONITOR monitorHandle = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);

    winrt::com_ptr<IServiceProvider> serviceProvider;
    HRESULT hr = CoCreateInstance(CLSID_ImmersiveShell, nullptr,
                                  CLSCTX_LOCAL_SERVER,
                                  IID_PPV_ARGS(serviceProvider.put()));
    if (FAILED(hr)) {
        Wh_Log(L"CoCreateInstance failed: 0x%08X", hr);
        return nullptr;
    }

    winrt::com_ptr<IImmersiveMonitorManager> monitorManager;
    hr = serviceProvider->QueryService(SID_IImmersiveMonitorService,
                                       IID_IImmersiveMonitorManager,
                                       monitorManager.put_void());
    if (FAILED(hr)) {
        Wh_Log(L"QueryService failed: 0x%08X", hr);
        return nullptr;
    }

    winrt::com_ptr<IUnknown> monitor;
    hr = monitorManager->GetFromHandle(monitorHandle, monitor.put());
    if (FAILED(hr)) {
        Wh_Log(L"GetFromHandle failed: 0x%08X", hr);
        return nullptr;
    }

    return monitor;
}

// TaskViewHost::Show(IImmersiveMonitorManager*, IImmersiveMonitor*, ALL_UP_VIEW_FLAGS)
// opens Task view on the monitor it is given. Give it the cursor's monitor.
using TaskViewHost_Show_t = HRESULT(WINAPI*)(void* pThis,
                                             void* monitorManager,
                                             void* monitor,
                                             int flags);
TaskViewHost_Show_t TaskViewHost_Show_Original;
HRESULT WINAPI TaskViewHost_Show_Hook(void* pThis,
                                      void* monitorManager,
                                      void* monitor,
                                      int flags) {
    Wh_Log(L"> monitor=%p flags=0x%X", monitor, flags);

    winrt::com_ptr<IUnknown> target = GetCursorImmersiveMonitor();

    return TaskViewHost_Show_Original(pThis, monitorManager,
                                      target ? target.get() : monitor, flags);
}

BOOL Wh_ModInit() {
    Wh_Log(L">");

    HMODULE twinuiPcshellModule = LoadLibraryEx(L"twinui.pcshell.dll", nullptr,
                                                LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!twinuiPcshellModule) {
        Wh_Log(L"Couldn't load twinui.pcshell.dll");
        return FALSE;
    }

    WindhawkUtils::SYMBOL_HOOK twinuiPcshellSymbolHooks[] = {
        {
            {LR"(public: virtual long __cdecl TaskViewHost::Show(struct IImmersiveMonitorManager *,struct IImmersiveMonitor *,enum ALL_UP_VIEW_FLAGS))"},
            &TaskViewHost_Show_Original,
            TaskViewHost_Show_Hook,
        },
    };

    if (!HookSymbols(twinuiPcshellModule, twinuiPcshellSymbolHooks,
                     ARRAYSIZE(twinuiPcshellSymbolHooks))) {
        Wh_Log(L"HookSymbols failed");
        return FALSE;
    }

    return TRUE;
}
