using System;
using System.Threading;
using System.Windows.Forms;
using HangulToggler.App.Tray;

namespace HangulToggler.App;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\HangulToggler.SingleInstance";

    [STAThread]
    private static int Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);

        if (!isFirstInstance)
        {
            MessageBox.Show(
                "한/영 토글러가 이미 실행 중입니다. 작업 표시줄 트레이를 확인하세요.",
                "한/영 토글러",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            return 0;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            MessageBox.Show(
                (e.ExceptionObject as Exception)?.ToString() ?? "알 수 없는 오류",
                "한/영 토글러 — 오류",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        };

        using var context = new TrayApplication();
        if (context.InitializationFailed) return 1;

        Application.Run(context);
        return 0;
    }
}
