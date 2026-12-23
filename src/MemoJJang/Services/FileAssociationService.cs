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
        var command = key?.GetValue(null) as string;
        if (string.IsNullOrEmpty(command) || !command.StartsWith('"'))
        {
            return null;
        }

        var end = command.IndexOf('"', 1);
        return end > 1 ? command[1..end] : null;
    }

    public static void Register()
    {
        var exe = ExePath ?? throw new InvalidOperationException("실행 파일 경로를 알 수 없습니다.");
        var command = $"\"{exe}\" \"%1\"";
        var icon = $"\"{exe}\",0";
        var appKeyName = Path.GetFileName(exe);

        // exe 이름이 바뀌었다면(새 버전을 받은 경우 등) 이전 Applications 키를 먼저 지운다.
        var previousAppKey = ReadPreviousAppKey();
        if (!string.IsNullOrEmpty(previousAppKey) &&
            !string.Equals(previousAppKey, appKeyName, StringComparison.OrdinalIgnoreCase))
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"{ClassesRoot}\Applications\{previousAppKey}", false);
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

        NotifyShell();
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
    /// 등록되어 있는데 실행 파일 위치가 바뀌었으면 지금 실행 중인 exe 로 경로를 고쳐 둔다.
    /// exe 하나로 배포하므로 파일을 옮기거나 새 버전을 받으면 등록된 경로가 깨지기 때문이다.
    /// </summary>
    public static void RefreshIfMoved()
    {
        try
        {
            if (!IsRegistered() || ExePath is not { } exe)
            {
                return;
            }

            if (!string.Equals(RegisteredExePath(), exe, StringComparison.OrdinalIgnoreCase))
            {
                Register();
            }
        }
        catch
        {
            // 경로 갱신에 실패해도 앱 실행은 계속한다.
        }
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
