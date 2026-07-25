using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace HangulToggler.App.Settings;

/// <summary>
/// HKCU Run 키를 통한 로그온 시 자동 실행. 관리자 권한이 필요 없다.
/// </summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "HangulToggler";

    private static volatile bool _enabled;

    private static string ExecutablePath =>
        Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;

    /// <summary>
    /// 마지막으로 확인한 값. 트레이 메뉴는 열릴 때마다 이 값을 보는데, 메뉴가 열리는
    /// 스레드가 곧 키보드 후크가 걸린 스레드라 매번 레지스트리를 읽지 않는다.
    /// </summary>
    public static bool IsEnabled => _enabled;

    /// <summary>레지스트리에서 실제 값을 다시 읽어 캐시를 맞춘다.</summary>
    public static void Refresh() => _enabled = Read();

    public static bool TrySet(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                var path = ExecutablePath;
                if (string.IsNullOrEmpty(path)) return false;
                key.SetValue(ValueName, $"\"{path}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            _enabled = enabled;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName) is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
