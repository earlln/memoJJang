using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MemoJJang.Services;

/// <summary>
/// 탐색기 "연결 프로그램" 목록에 메모짱을 등록하거나 해제한다.
/// 모두 HKEY_CURRENT_USER 아래에만 쓰므로 관리자 권한이 필요 없고 현재 사용자에게만 적용된다.
/// 기본 앱을 강제로 바꾸지는 않는다(Windows 10 이후 앱이 할 수 없는 일이며, 사용자가 직접 고른다).
/// </summary>
public static class FileAssociationService
{
    private const string ClassesRoot = @"Software\Classes";
    private const string ProgId = "MemoJJang.Text";

    /// <summary>ProgID 키에 실제로 등록한 Applications\&lt;exe 이름&gt; 을 적어 두는 값 이름.</summary>
    private const string AppKeyValueName = "MemoJJang.AppKey";

    /// <summary>연결 프로그램 목록에 메모짱이 나타날 확장자.</summary>
    public static readonly string[] Extensions =
    {
        ".txt", ".log", ".md", ".markdown", ".ini", ".cfg", ".conf",
        ".csv", ".tsv", ".json", ".xml", ".yml", ".yaml"
    };

    /// <summary>현재 실행 중인 exe 의 전체 경로.</summary>
    private static string? ExePath => Environment.ProcessPath;

    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{ClassesRoot}\{ProgId}");
        return key is not null;
    }

    /// <summary>등록되어 있는 실행 경로. 등록되지 않았으면 null.</summary>
    public static string? RegisteredExePath()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{ClassesRoot}\{ProgId}\shell\open\command");
        return ParseExePath(key?.GetValue(null) as string);
    }

    public static void Register()
    {
        var exe = ExePath ?? throw new InvalidOperationException("실행 파일 경로를 알 수 없습니다.");
        var command = $"\"{exe}\" \"%1\"";
        var icon = $"\"{exe}\",0";
        var appKeyName = Path.GetFileName(exe);

        // exe 이름이 바뀌었다면(새 버전을 받은 경우 등) 이전에 등록한 Applications 키를 정리한다.
        // 기본 앱으로 쓰이고 있으면 지우지 않고 경로만 지금 exe 로 바꾼다.
        var previousAppKey = ReadPreviousAppKey();
        var removed = new List<string>();
        if (!string.IsNullOrEmpty(previousAppKey) &&
            !string.Equals(previousAppKey, appKeyName, StringComparison.OrdinalIgnoreCase))
        {
            using var applications = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\Applications");
            if (applications.OpenSubKey(previousAppKey) is { } existing)
            {
                existing.Dispose();
                RetireApplicationKey(applications, previousAppKey, exe, ReadDefaultProgIds(), removed);
            }
        }

        // 1) ProgID: 이 형식의 파일을 메모짱으로 여는 방법
        using (var progId = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{ProgId}"))
        {
            progId.SetValue(null, "텍스트 문서 (메모짱)");
            progId.SetValue(AppKeyValueName, appKeyName);

            using var defaultIcon = progId.CreateSubKey("DefaultIcon");
            defaultIcon.SetValue(null, icon);

            using var open = progId.CreateSubKey(@"shell\open\command");
            open.SetValue(null, command);
        }

        // 2) Applications\<exe>: "다른 앱 선택" 목록에 보이는 이름과 지원 형식
        using (var app = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\Applications\{appKeyName}"))
        {
            app.SetValue("FriendlyAppName", "메모짱");

            using var defaultIcon = app.CreateSubKey("DefaultIcon");
            defaultIcon.SetValue(null, icon);

            using var open = app.CreateSubKey(@"shell\open\command");
            open.SetValue(null, command);

            using var supported = app.CreateSubKey("SupportedTypes");
            foreach (var extension in Extensions)
            {
                supported.SetValue(extension, string.Empty);
            }
        }

        // 3) 확장자마다 OpenWithProgids 에 추가: 오른쪽 클릭 → 연결 프로그램 목록에 나타난다.
        //    확장자의 기본 앱(기본값, UserChoice)은 건드리지 않는다.
        foreach (var extension in Extensions)
        {
            using var openWith = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{extension}\OpenWithProgids");
            openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }

        if (removed.Count > 0)
        {
            RemoveFromOpenWithLists(removed);
        }

        NotifyShell();

        // 손으로 "다른 앱 선택"을 해서 생긴 이전 버전 항목도 함께 정리한다.
        CleanupOldVersions();
    }

    public static void Unregister()
    {
        var appKeyName = ReadPreviousAppKey();

        foreach (var extension in Extensions)
        {
            using var openWith = Registry.CurrentUser.OpenSubKey(
                $@"{ClassesRoot}\{extension}\OpenWithProgids", writable: true);
            openWith?.DeleteValue(ProgId, false);
        }

        if (!string.IsNullOrEmpty(appKeyName))
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"{ClassesRoot}\Applications\{appKeyName}", false);
        }

        Registry.CurrentUser.DeleteSubKeyTree($@"{ClassesRoot}\{ProgId}", false);

        NotifyShell();
    }

    /// <summary>
    /// 실행할 때 한 번 부른다.
    /// 1) 등록되어 있는데 실행 파일 위치가 바뀌었으면 지금 실행 중인 exe 로 경로를 고친다.
    ///    단, 등록된 exe 가 아직 있고 지금 것보다 새 버전이면 건드리지 않는다
    ///    (예전 버전을 잠깐 실행했다고 연결을 빼앗지 않도록).
    /// 2) 이전 버전이 남긴 Applications\MemoJJang-*.exe 항목을 정리한다.
    /// </summary>
    public static void RefreshOnStartup()
    {
        try
        {
            if (IsRegistered() && ExePath is { } exe)
            {
                var registered = RegisteredExePath();
                if (!string.Equals(registered, exe, StringComparison.OrdinalIgnoreCase) &&
                    !IsNewerThanCurrent(registered))
                {
                    Register();
                }
            }
        }
        catch
        {
            // 경로 갱신에 실패해도 앱 실행은 계속한다.
        }

        CleanupOldVersions();
    }

    /// <summary>등록된 exe 가 존재하고 지금 실행 중인 것보다 새 버전이면 true.</summary>
    private static bool IsNewerThanCurrent(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        var version = ReadFileVersion(exePath);
        return version is not null && version > CurrentVersion;
    }

    /// <summary>
    /// 지금 실행 중인 버전(MAJOR.MINOR.PATCH). 어셈블리 버전은 네 자리라
    /// 파일 버전(세 자리로 읽음)과 그대로 비교하면 같은 버전도 다르게 나오므로 세 자리로 맞춘다.
    /// </summary>
    private static Version CurrentVersion
    {
        get
        {
            var v = typeof(FileAssociationService).Assembly.GetName().Version;
            return v is null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static Version? ReadFileVersion(string exePath)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
            return new Version(info.FileMajorPart, info.FileMinorPart, Math.Max(0, info.FileBuildPart));
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------
    //  이전 버전 정리
    // ------------------------------------------------------------------

    private const string FileExtsPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts";

    /// <summary>
    /// 새 버전마다 exe 이름이 달라(MemoJJang-v1.3.0-win-x64.exe 등) "다른 앱 선택"으로 고를 때마다
    /// Windows 가 Applications\&lt;exe 이름&gt; 키를 따로 만든다. 그 결과 연결 프로그램 목록에
    /// 메모짱이 여러 개 보이므로, 지금 실행 중인 것보다 오래된 항목을 정리한다.
    /// <list type="bullet">
    /// <item>대상: 이름이 MemoJJang 으로 시작하는 .exe 키 중 지금 exe 가 아닌 것으로,
    ///   가리키는 exe 가 없어졌거나 지금보다 낮은 버전인 것.</item>
    /// <item>어떤 확장자의 기본 앱(UserChoice)으로 쓰이고 있으면 지우지 않는다. 지우면 더블클릭 연결이
    ///   끊기기 때문이다. 대신 그 키가 지금 exe 를 실행하도록 경로만 바꾼다.</item>
    /// <item>그렇지 않으면 키를 지우고, 확장자별 최근 연결 프로그램 목록(OpenWithList)에서도 뺀다.</item>
    /// </list>
    /// </summary>
    public static void CleanupOldVersions()
    {
        try
        {
            if (ExePath is not { } exe)
            {
                return;
            }

            var currentName = Path.GetFileName(exe);
            using var applications = Registry.CurrentUser.OpenSubKey($@"{ClassesRoot}\Applications", writable: true);
            if (applications is null)
            {
                return;
            }

            var defaults = ReadDefaultProgIds();
            var removed = new List<string>();

            foreach (var name in applications.GetSubKeyNames())
            {
                if (!name.StartsWith("MemoJJang", StringComparison.OrdinalIgnoreCase) ||
                    !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, currentName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? target;
                using (var command = applications.OpenSubKey($@"{name}\shell\open\command"))
                {
                    target = ParseExePath(command?.GetValue(null) as string);
                }

                var isStale = target is null || !File.Exists(target) ||
                              (ReadFileVersion(target) is { } version && version < CurrentVersion);
                if (!isStale)
                {
                    continue;
                }

                RetireApplicationKey(applications, name, exe, defaults, removed);
            }

            if (removed.Count > 0)
            {
                RemoveFromOpenWithLists(removed);
                NotifyShell();
            }
        }
        catch
        {
            // 정리에 실패해도 앱 실행에는 지장이 없다.
        }
    }

    /// <summary>모든 확장자의 기본 앱(UserChoice / UserChoiceLatest) ProgId 모음.</summary>
    private static HashSet<string> ReadDefaultProgIds()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var fileExts = Registry.CurrentUser.OpenSubKey(FileExtsPath);
        if (fileExts is null)
        {
            return result;
        }

        foreach (var extension in fileExts.GetSubKeyNames())
        {
            foreach (var choice in new[] { "UserChoice", "UserChoiceLatest" })
            {
                using var key = fileExts.OpenSubKey($@"{extension}\{choice}");
                if (key?.GetValue("ProgId") is string progId && !string.IsNullOrEmpty(progId))
                {
                    result.Add(progId);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 이전 Applications 키를 정리한다. 기본 앱으로 쓰이면 경로만 지금 exe 로 바꾸고,
    /// 아니면 지운 뒤 <paramref name="removed"/> 에 이름을 더한다.
    /// </summary>
    private static void RetireApplicationKey(RegistryKey applications, string name, string exe,
                                             HashSet<string> defaults, List<string> removed)
    {
        if (defaults.Contains($@"Applications\{name}"))
        {
            RedirectApplicationKey(applications, name, exe);
        }
        else
        {
            applications.DeleteSubKeyTree(name, false);
            removed.Add(name);
        }
    }

    /// <summary>기본 앱으로 쓰이는 이전 버전 키가 지금 exe 를 실행하도록 바꾼다.</summary>
    private static void RedirectApplicationKey(RegistryKey applications, string name, string exe)
    {
        using var app = applications.CreateSubKey(name);
        app.SetValue("FriendlyAppName", "메모짱");

        using var defaultIcon = app.CreateSubKey("DefaultIcon");
        defaultIcon.SetValue(null, $"\"{exe}\",0");

        using var open = app.CreateSubKey(@"shell\open\command");
        open.SetValue(null, $"\"{exe}\" \"%1\"");
    }

    /// <summary>
    /// FileExts\&lt;확장자&gt;\OpenWithList 에서 지운 exe 이름을 뺀다.
    /// 값 이름은 a, b, c… 이고 MRUList 가 그 순서를 문자열로 들고 있으므로 함께 고친다.
    /// </summary>
    private static void RemoveFromOpenWithLists(IReadOnlyCollection<string> exeNames)
    {
        using var fileExts = Registry.CurrentUser.OpenSubKey(FileExtsPath);
        if (fileExts is null)
        {
            return;
        }

        foreach (var extension in fileExts.GetSubKeyNames())
        {
            using var list = fileExts.OpenSubKey($@"{extension}\OpenWithList", writable: true);
            if (list is null)
            {
                continue;
            }

            var mru = list.GetValue("MRUList") as string ?? string.Empty;
            var changed = false;

            foreach (var valueName in list.GetValueNames())
            {
                if (valueName.Length != 1 ||
                    list.GetValue(valueName) is not string app ||
                    !exeNames.Contains(app, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                list.DeleteValue(valueName, false);
                mru = mru.Replace(valueName, string.Empty, StringComparison.Ordinal);
                changed = true;
            }

            if (changed)
            {
                list.SetValue("MRUList", mru);
            }
        }
    }

    private static string? ParseExePath(string? command)
    {
        if (string.IsNullOrEmpty(command))
        {
            return null;
        }

        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    private static string? ReadPreviousAppKey()
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{ClassesRoot}\{ProgId}");
        return key?.GetValue(AppKeyValueName) as string;
    }

    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>탐색기가 연결 정보를 바로 다시 읽도록 알린다.</summary>
    private static void NotifyShell() => SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
}
