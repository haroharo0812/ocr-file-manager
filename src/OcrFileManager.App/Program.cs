using OcrFileManager.Core.Configuration;

namespace OcrFileManager.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // 予期しない例外でプロセスが黙って落ちないようにする
        Application.ThreadException += (_, e) =>
            UiHelpers.Error(null, "予期しないエラーが発生しました。", e.Exception);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) UiHelpers.Error(null, "予期しないエラーが発生しました。", ex);
        };

        var config = AppConfig.Load();
        var services = new AppServices(config);

        Application.Run(new MainForm(services, args));
    }
}
