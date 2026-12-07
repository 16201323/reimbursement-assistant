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
    }
}

