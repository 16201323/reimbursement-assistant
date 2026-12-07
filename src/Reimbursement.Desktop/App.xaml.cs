using System.IO;
using System.Windows;

namespace Reimbursement.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Services.LocalFiles.CleanupAbandonedTasks();
        if(e.Args.Length>=2 && e.Args[0]=="--integration-test")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try{var text=await Checks.IntegrationChecks.RunAsync(e.Args[1]);File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"integration-checks.txt"),text);Shutdown(0);}
            catch(Exception ex){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"integration-checks.txt"),ex.ToString());Shutdown(1);}
            return;
        }
        if (e.Args.Contains("--self-test"))
        {
            var result = Checks.StateChecks.Run(() => new ViewModels.MainViewModel(true));
            var text = result.Text;
            var failures = result.Failures;
            try
            {
                text += Checks.UpdateChecks.Run();
                text += await Checks.GitHubUpdateChecks.RunAsync();
                text += await Checks.PackagingChecks.RunAsync();
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var main = new MainWindow();
                var update = new Views.UpdateWindow(main.Model);
                main.Show(); update.Show();
                main.Measure(new Size(1440, 900)); main.Arrange(new Rect(0, 0, 1440, 900)); main.UpdateLayout();
                text += await Checks.UiChecks.VerifyDetailsAsync(main);
                text += Checks.LayoutChecks.Run(main);
                text += await Checks.InteractionChecks.RunAsync(main);
                if(e.Args.Contains("--capture"))await Checks.LayoutChecks.Capture(main);
                update.Close(); main.Close();
                text += "PASS 主窗口、预览和更新窗口 XAML 实例化与布局\n";
            }
            catch (Exception ex) { failures++; text += "FAIL XAML: " + ex + "\n"; }
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "state-checks.txt"), text);
            Shutdown(failures == 0 ? 0 : 1);
            return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            try{Services.LocalFiles.Log("未处理异常",args.Exception);}catch(IOException){}
        };
        var window = new MainWindow();
        try{Services.LocalFiles.Log("应用启动：界面配置与日志入口已简化");}catch(IOException){}
        MainWindow = window;
        window.Show();
        var failedUpdate=Path.Combine(SettingsStore.Root,"Updates","last-install-failure.json");
        if(File.Exists(failedUpdate))try
        {
            using var failure=System.Text.Json.JsonDocument.Parse(File.ReadAllText(failedUpdate));
            window.Model.Notice="上次更新未能完成，当前版本仍可继续使用："+failure.RootElement.GetProperty("Error").GetString();
            Services.LocalFiles.Log("安装更新失败："+window.Model.Notice);File.Delete(failedUpdate);
        }catch(Exception ex)when(ex is IOException or System.Text.Json.JsonException){}
        if(e.Args.Length==2&&e.Args[0]=="--update-ready")File.WriteAllText(e.Args[1],"ready");
    }
}
