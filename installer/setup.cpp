#define UNICODE
#define _UNICODE
#define WIN32_LEAN_AND_MEAN

#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <tlhelp32.h>
#include <objbase.h>
#include <string>
#include <vector>

#pragma comment(lib, "user32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(linker, "/SUBSYSTEM:WINDOWS /ENTRY:wWinMainCRTStartup")

#define APP_NAME        L"ProArt Studiobook 16 性能控制台"
#define APP_VER         L"1.3.0"
#define EXE_NAME        L"ProArtConsole.exe"
#define UNINSTALL_KEY   L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ProArtConsole"
#define RUN_KEY         L"Software\\Microsoft\\Windows\\CurrentVersion\\Run"
#define IDR_APP_ZIP     101
#define IDR_DOTNET_EXE  102

static bool g_silent = false;
static bool g_noLaunch = false;
static bool g_uninstall = false;

static void Info(const wchar_t* msg)
{
    if (!g_silent) MessageBoxW(nullptr, msg, APP_NAME, MB_OK | MB_ICONINFORMATION);
}

static void Err(const wchar_t* msg)
{
    if (!g_silent) MessageBoxW(nullptr, msg, APP_NAME, MB_OK | MB_ICONERROR);
}

static std::wstring GetKnownPath(REFKNOWNFOLDERID id)
{
    PWSTR p = nullptr;
    std::wstring res;
    if (SUCCEEDED(SHGetKnownFolderPath(id, 0, nullptr, &p)) && p)
    {
        res = p;
        CoTaskMemFree(p);
    }
    return res;
}

static std::wstring TempFile(const wchar_t* name)
{
    wchar_t buf[MAX_PATH];
    GetTempPathW(MAX_PATH, buf);
    std::wstring p = buf;
    if (!p.empty() && p.back() != L'\\') p += L'\\';
    p += name;
    return p;
}

static bool ExtractResourceToFile(int resId, const std::wstring& path)
{
    HRSRC hRes = FindResourceW(nullptr, MAKEINTRESOURCEW(resId), RT_RCDATA);
    if (!hRes) return false;
    DWORD sz = SizeofResource(nullptr, hRes);
    HGLOBAL hMem = LoadResource(nullptr, hRes);
    if (!hMem || sz == 0) return false;
    const void* data = LockResource(hMem);
    if (!data) return false;

    HANDLE hFile = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (hFile == INVALID_HANDLE_VALUE) return false;

    const BYTE* ptr = static_cast<const BYTE*>(data);
    DWORD left = sz;
    bool ok = true;
    while (left > 0)
    {
        DWORD chunk = left > (4u << 20) ? (4u << 20) : left;
        DWORD written = 0;
        if (!WriteFile(hFile, ptr, chunk, &written, nullptr) || written == 0)
        {
            ok = false;
            break;
        }
        ptr += written;
        left -= written;
    }
    CloseHandle(hFile);
    return ok;
}

static bool RunHiddenWait(const std::wstring& cmdLine, DWORD* exitCode = nullptr)
{
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION pi{};
    std::wstring mutableCmd = cmdLine;
    if (!CreateProcessW(nullptr, &mutableCmd[0], nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi))
        return false;
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    if (exitCode) *exitCode = code;
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return true;
}

static void KillRunningApp()
{
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return;
    PROCESSENTRY32W pe{};
    pe.dwSize = sizeof(pe);
    if (Process32FirstW(snap, &pe))
    {
        do
        {
            if (_wcsicmp(pe.szExeFile, EXE_NAME) == 0 && pe.th32ProcessID != GetCurrentProcessId())
            {
                HANDLE hProc = OpenProcess(PROCESS_TERMINATE | SYNCHRONIZE, FALSE, pe.th32ProcessID);
                if (hProc)
                {
                    TerminateProcess(hProc, 0);
                    WaitForSingleObject(hProc, 3000);
                    CloseHandle(hProc);
                }
            }
        } while (Process32NextW(snap, &pe));
    }
    CloseHandle(snap);
}

static void RemoveDirectoryRecursive(const std::wstring& dir, const wchar_t* skipFileName = nullptr)
{
    std::wstring pattern = dir + L"\\*";
    WIN32_FIND_DATAW fd{};
    HANDLE hFind = FindFirstFileW(pattern.c_str(), &fd);
    if (hFind != INVALID_HANDLE_VALUE)
    {
        do
        {
            if (wcscmp(fd.cFileName, L".") == 0 || wcscmp(fd.cFileName, L"..") == 0) continue;
            if (skipFileName && _wcsicmp(fd.cFileName, skipFileName) == 0) continue;
            std::wstring full = dir + L"\\" + fd.cFileName;
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
            {
                RemoveDirectoryRecursive(full);
                RemoveDirectoryW(full.c_str());
            }
            else
            {
                SetFileAttributesW(full.c_str(), FILE_ATTRIBUTE_NORMAL);
                DeleteFileW(full.c_str());
            }
        } while (FindNextFileW(hFind, &fd));
        FindClose(hFind);
    }
    if (!skipFileName) RemoveDirectoryW(dir.c_str());
}

static bool HasDotNet10DesktopRuntime()
{
    // 1. Check official dotnet sharedfx registry key (x64)
    HKEY hKey = nullptr;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE,
        L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64\\sharedfx\\Microsoft.WindowsDesktop.App",
        0, KEY_READ | KEY_WOW64_64KEY, &hKey) == ERROR_SUCCESS)
    {
        wchar_t valName[128];
        DWORD idx = 0;
        while (true)
        {
            DWORD len = 128;
            LONG rc = RegEnumValueW(hKey, idx++, valName, &len, nullptr, nullptr, nullptr, nullptr);
            if (rc != ERROR_SUCCESS) break;
            if (wcsncmp(valName, L"10.", 3) == 0)
            {
                RegCloseKey(hKey);
                return true;
            }
        }
        RegCloseKey(hKey);
    }

    // 2. Fallback: check %ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\10.*
    std::wstring pf = GetKnownPath(FOLDERID_ProgramFiles);
    if (!pf.empty())
    {
        std::wstring base = pf + L"\\dotnet\\shared\\Microsoft.WindowsDesktop.App\\10.*";
        WIN32_FIND_DATAW fd{};
        HANDLE h = FindFirstFileW(base.c_str(), &fd);
        if (h != INVALID_HANDLE_VALUE)
        {
            do
            {
                if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
                {
                    std::wstring dll = pf + L"\\dotnet\\shared\\Microsoft.WindowsDesktop.App\\" +
                                       fd.cFileName + L"\\System.Windows.Forms.dll";
                    if (GetFileAttributesW(dll.c_str()) != INVALID_FILE_ATTRIBUTES)
                    {
                        FindClose(h);
                        return true;
                    }
                }
            } while (FindNextFileW(h, &fd));
            FindClose(h);
        }
    }
    return false;
}

static bool InstallDotNet10Runtime()
{
    std::wstring rtExe = TempFile(L"windowsdesktop-runtime-10.0.14-win-x64.exe");
    if (!ExtractResourceToFile(IDR_DOTNET_EXE, rtExe))
    {
        Err(L"释放 .NET 10 Desktop Runtime 安装包失败。");
        return false;
    }

    std::wstring args = g_silent ? L"/install /quiet /norestart" : L"/install /passive /norestart";
    SHELLEXECUTEINFOW sei{};
    sei.cbSize = sizeof(sei);
    sei.fMask = SEE_MASK_NOCLOSEPROCESS;
    sei.lpVerb = L"runas";
    sei.lpFile = rtExe.c_str();
    sei.lpParameters = args.c_str();
    sei.nShow = SW_SHOWNORMAL;

    if (!ShellExecuteExW(&sei) || !sei.hProcess)
    {
        DeleteFileW(rtExe.c_str());
        Err(L"未能启动 .NET 10 Desktop Runtime 安装程序（需要管理员权限）。");
        return false;
    }

    WaitForSingleObject(sei.hProcess, INFINITE);
    DWORD exitCode = 1;
    GetExitCodeProcess(sei.hProcess, &exitCode);
    CloseHandle(sei.hProcess);
    DeleteFileW(rtExe.c_str());

    // 0 = success, 3010 = success (reboot requested), 1638 = newer version already installed
    if (exitCode == 0 || exitCode == 3010 || exitCode == 1638)
        return true;

    wchar_t msg[256];
    wsprintfW(msg, L".NET 10 Desktop Runtime 安装未完成（退出码 %lu）。", exitCode);
    Err(msg);
    return false;
}

static void UninstallOldWixMsiIfPresent()
{
    HKEY hRoot = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
        0, KEY_READ, &hRoot) != ERROR_SUCCESS) return;

    wchar_t sub[256];
    for (DWORD i = 0; ; i++)
    {
        DWORD subLen = 256;
        if (RegEnumKeyExW(hRoot, i, sub, &subLen, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) break;
        if (_wcsicmp(sub, L"ProArtConsole") == 0) continue;

        HKEY hItem = nullptr;
        if (RegOpenKeyExW(hRoot, sub, 0, KEY_READ, &hItem) == ERROR_SUCCESS)
        {
            wchar_t name[256]{};
            DWORD sz = sizeof(name), winInst = 0, wsz = sizeof(winInst);
            if (RegQueryValueExW(hItem, L"DisplayName", nullptr, nullptr, (LPBYTE)name, &sz) == ERROR_SUCCESS &&
                RegQueryValueExW(hItem, L"WindowsInstaller", nullptr, nullptr, (LPBYTE)&winInst, &wsz) == ERROR_SUCCESS &&
                winInst == 1 && wcsstr(name, L"ProArt") != nullptr)
            {
                std::wstring cmd = std::wstring(L"msiexec.exe /x ") + sub + L" /qn /norestart";
                RunHiddenWait(cmd);
            }
            RegCloseKey(hItem);
        }
    }
    RegCloseKey(hRoot);
}

static bool CreateShortcut(const std::wstring& lnkPath, const std::wstring& target,
    const std::wstring& workDir, const std::wstring& iconPath)
{
    IShellLinkW* sl = nullptr;
    if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_IShellLinkW, (void**)&sl)))
        return false;

    sl->SetPath(target.c_str());
    sl->SetWorkingDirectory(workDir.c_str());
    sl->SetIconLocation(iconPath.c_str(), 0);
    sl->SetDescription(APP_NAME);

    IPersistFile* pf = nullptr;
    bool ok = false;
    if (SUCCEEDED(sl->QueryInterface(IID_IPersistFile, (void**)&pf)))
    {
        ok = SUCCEEDED(pf->Save(lnkPath.c_str(), TRUE));
        pf->Release();
    }
    sl->Release();
    return ok;
}

static void SetRegStr(HKEY hKey, const wchar_t* name, const std::wstring& val)
{
    RegSetValueExW(hKey, name, 0, REG_SZ, (const BYTE*)val.c_str(), (DWORD)((val.size() + 1) * sizeof(wchar_t)));
}

static int DoUninstall()
{
    KillRunningApp();

    HKEY hRun = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, RUN_KEY, 0, KEY_SET_VALUE, &hRun) == ERROR_SUCCESS)
    {
        RegDeleteValueW(hRun, L"ProArtConsole");
        RegCloseKey(hRun);
    }

    RegDeleteTreeW(HKEY_CURRENT_USER, UNINSTALL_KEY);
    RegDeleteTreeW(HKEY_CURRENT_USER, L"Software\\ProArtConsole");

    std::wstring programs = GetKnownPath(FOLDERID_Programs);
    if (!programs.empty())
        RemoveDirectoryRecursive(programs + L"\\ProArt 性能控制台");

    std::wstring installDir = GetKnownPath(FOLDERID_LocalAppData) + L"\\ProArtConsole";
    RemoveDirectoryRecursive(installDir, L"uninstall.exe");

    // 延迟删除自身与空目录
    std::wstring uninst = installDir + L"\\uninstall.exe";
    std::wstring cmd = L"cmd.exe /c ping 127.0.0.1 -n 2 >nul & del /f /q \"" + uninst + L"\" & rmdir /q \"" + installDir + L"\"";
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION pi{};
    if (CreateProcessW(nullptr, &cmd[0], nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi))
    {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }

    Info(L"ProArt Studiobook 16 性能控制台已卸载完成。");
    return 0;
}

static int DoInstall()
{
    if (!HasDotNet10DesktopRuntime())
    {
        if (!InstallDotNet10Runtime()) return 1;
    }

    KillRunningApp();
    UninstallOldWixMsiIfPresent();

    std::wstring localApp = GetKnownPath(FOLDERID_LocalAppData);
    if (localApp.empty())
    {
        Err(L"无法获取 LocalAppData 目录。");
        return 1;
    }

    std::wstring installDir = localApp + L"\\ProArtConsole";
    if (GetFileAttributesW(installDir.c_str()) != INVALID_FILE_ATTRIBUTES)
    {
        // 清理旧版（例如 WinUI 3 的 175 个文件）残留
        RemoveDirectoryRecursive(installDir);
    }
    CreateDirectoryW(installDir.c_str(), nullptr);

    std::wstring zipPath = TempFile(L"ProArtConsole-payload.zip");
    if (!ExtractResourceToFile(IDR_APP_ZIP, zipPath))
    {
        Err(L"释放程序压缩包失败。");
        return 1;
    }

    std::wstring sysDir(MAX_PATH, L'\0');
    UINT slen = GetSystemDirectoryW(&sysDir[0], MAX_PATH);
    sysDir.resize(slen);
    std::wstring tarExe = sysDir + L"\\tar.exe";

    DWORD tarCode = 1;
    std::wstring tarCmd = L"\"" + tarExe + L"\" -xf \"" + zipPath + L"\" -C \"" + installDir + L"\"";
    bool tarRan = RunHiddenWait(tarCmd, &tarCode);
    DeleteFileW(zipPath.c_str());

    std::wstring mainExe = installDir + L"\\" + EXE_NAME;
    if (!tarRan || tarCode != 0 || GetFileAttributesW(mainExe.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        Err(L"解压程序文件失败。");
        return 1;
    }

    // 复制自身为卸载程序
    wchar_t selfPath[MAX_PATH];
    GetModuleFileNameW(nullptr, selfPath, MAX_PATH);
    std::wstring uninstExe = installDir + L"\\uninstall.exe";
    CopyFileW(selfPath, uninstExe.c_str(), FALSE);

    // 开始菜单快捷方式
    std::wstring programs = GetKnownPath(FOLDERID_Programs);
    std::wstring iconPath = installDir + L"\\Assets\\tray.ico";
    if (!programs.empty())
    {
        std::wstring menuDir = programs + L"\\ProArt 性能控制台";
        CreateDirectoryW(menuDir.c_str(), nullptr);
        CreateShortcut(menuDir + L"\\ProArt 性能控制台.lnk", mainExe, installDir, iconPath);
    }

    // 添加/删除程序注册表项
    HKEY hUninst = nullptr;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, UNINSTALL_KEY, 0, nullptr, 0, KEY_WRITE, nullptr, &hUninst, nullptr) == ERROR_SUCCESS)
    {
        SetRegStr(hUninst, L"DisplayName", APP_NAME);
        SetRegStr(hUninst, L"DisplayVersion", APP_VER);
        SetRegStr(hUninst, L"Publisher", L"local");
        SetRegStr(hUninst, L"DisplayIcon", iconPath);
        SetRegStr(hUninst, L"InstallLocation", installDir);
        SetRegStr(hUninst, L"UninstallString", L"\"" + uninstExe + L"\" --uninstall");
        SetRegStr(hUninst, L"QuietUninstallString", L"\"" + uninstExe + L"\" --uninstall /S");
        DWORD one = 1;
        RegSetValueExW(hUninst, L"NoModify", 0, REG_DWORD, (const BYTE*)&one, sizeof(one));
        RegSetValueExW(hUninst, L"NoRepair", 0, REG_DWORD, (const BYTE*)&one, sizeof(one));
        RegCloseKey(hUninst);
    }

    if (!g_noLaunch && !g_silent)
    {
        ShellExecuteW(nullptr, L"open", mainExe.c_str(), nullptr, installDir.c_str(), SW_SHOWNORMAL);
    }

    Info(L"ProArt Studiobook 16 性能控制台 1.3.0 安装完成。");
    return 0;
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int)
{
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);

    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    for (int i = 1; i < argc; i++)
    {
        if (_wcsicmp(argv[i], L"/S") == 0 || _wcsicmp(argv[i], L"--silent") == 0) g_silent = true;
        else if (_wcsicmp(argv[i], L"--no-launch") == 0) g_noLaunch = true;
        else if (_wcsicmp(argv[i], L"--uninstall") == 0) g_uninstall = true;
    }
    if (argv) LocalFree(argv);

    int rc = g_uninstall ? DoUninstall() : DoInstall();
    CoUninitialize();
    return rc;
}
