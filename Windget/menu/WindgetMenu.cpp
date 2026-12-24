// Entrée « Ajouter un widget » du menu clic droit moderne de Windows 11.
// Elle prévient l'instance de Windget déjà ouverte, ou lance l'app si elle est fermée.
#include <windows.h>
#include <shobjidl_core.h>
#include <shlobj_core.h>
#include <shlwapi.h>
#include <wrl/module.h>
#include <wrl/implements.h>
#include <string>
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "runtimeobject.lib")
using namespace Microsoft::WRL;

static HMODULE g_module;

static std::wstring Beside(const wchar_t* file)
{
    wchar_t path[MAX_PATH * 4];
    GetModuleFileNameW(g_module, path, ARRAYSIZE(path));
    std::wstring p(path);
    return p.substr(0, p.find_last_of(L'\\') + 1) + file;
}

class __declspec(uuid("7C1B6A52-3E0D-4B8F-9A57-5D2C64E1F0A3")) AddWidget
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>
{
public:
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* out) override { return SHStrDupW(L"Ajouter un widget", out); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* out) override { return SHStrDupW(Beside(L"windget.ico").c_str(), out); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* out) override { *out = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* out) override { *out = __uuidof(AddWidget); return S_OK; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* out) override { *out = ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** out) override { *out = nullptr; return E_NOTIMPL; }

    // Le menu est commun au bureau et aux dossiers : on ne se montre que sur le bureau.
    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* out) override
    {
        *out = ECS_ENABLED;
        ComPtr<IShellItem> item;
        PWSTR here = nullptr, desktop = nullptr;
        if (items && SUCCEEDED(items->GetItemAt(0, &item)) && SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &here))
            && SUCCEEDED(SHGetKnownFolderPath(FOLDERID_Desktop, 0, nullptr, &desktop)) && _wcsicmp(here, desktop) != 0)
            *out = ECS_HIDDEN;
        CoTaskMemFree(here);
        CoTaskMemFree(desktop);
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override
    {
        if (HWND app = FindWindowW(L"Windget.Watcher", nullptr))
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(app, &pid);
            AllowSetForegroundWindow(pid);
            PostMessageW(app, RegisterWindowMessageW(L"Windget.OpenGallery"), 0, 0);
            return S_OK;
        }
        auto exe = Beside(L"Windget.exe");
        auto line = L"\"" + exe + L"\" --gallery";
        STARTUPINFOW si{ sizeof(si) };
        PROCESS_INFORMATION pi{};
        if (!CreateProcessW(exe.c_str(), line.data(), nullptr, nullptr, FALSE, 0, nullptr, Beside(L"").c_str(), &si, &pi)) return HRESULT_FROM_WIN32(GetLastError());
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return S_OK;
    }
};
CoCreatableClass(AddWidget)

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { g_module = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
STDAPI DllGetClassObject(REFCLSID id, REFIID iid, void** out) { return Module<InProc>::GetModule().GetClassObject(id, iid, out); }
STDAPI DllCanUnloadNow() { return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE; }
