using System.IO;
using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args.Length>=2&&e.Args[0]=="--wait-for-process"&&int.TryParse(e.Args[1],out var previousId))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            try { using var previous=System.Diagnostics.Process.GetProcessById(previousId);await previous.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
            catch(ArgumentException) { }
            catch(Exception) { Shutdown(1);return; }
            ShutdownMode=ShutdownMode.OnLastWindowClose;
        }
        Services.LocalFiles.CleanupAbandonedTasks();
        if (e.Args.Length == 3 && e.Args[0] == "--finance-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(e.Args[2]);
            try { await Checks.FinanceWorkflowChecks.RunAsync(e.Args[1], e.Args[2]); Shutdown(0); }
            catch (Exception ex) { File.AppendAllText(Path.Combine(e.Args[2], "workflow.txt"), ex.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Length == 3 && e.Args[0] == "--correction-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Directory.CreateDirectory(e.Args[2]);
            try { File.WriteAllText(Path.Combine(e.Args[2], "ui-checks.txt"), await Checks.CorrectionChecks.RunAsync(e.Args[1], e.Args[2])); Shutdown(0); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(e.Args[2], "ui-checks.txt"), ex.ToString()); Shutdown(1); }
            return;
        }
        if(e.Args.Length==4 && e.Args[0]=="--export-dialog-test")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[3]);
            try{await Checks.ExportDialogChecks.RunAsync(e.Args[1],e.Args[2],e.Args[3]);Shutdown(0);}
            catch(Exception ex){File.AppendAllText(Path.Combine(e.Args[3],"dialogs.txt"),ex.ToString());Shutdown(1);}return;
        }
        if(e.Args.Length==4 && e.Args[0]=="--export-notification-test")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[3]);
            try{await Checks.ExportNotificationChecks.RunAsync(e.Args[1],e.Args[2],e.Args[3]);Shutdown(0);}
            catch(Exception ex){File.AppendAllText(Path.Combine(e.Args[3],"notification-checks.txt"),ex.ToString());Shutdown(1);}return;
        }
        if(e.Args.Length==3 && e.Args[0]=="--dedup-test")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[2]);
            try{await Checks.DeduplicationChecks.RunAsync(e.Args[1],e.Args[2]);Shutdown(0);}
            catch(Exception ex){File.AppendAllText(Path.Combine(e.Args[2],"dedup-checks.txt"),ex.ToString());Shutdown(1);}return;
        }
        if(e.Args.Length==3 && e.Args[0]=="--preview-performance")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[2]);
            try{await Checks.PreviewPerformanceChecks.RunAsync(e.Args[1],e.Args[2]);Shutdown(0);}
            catch(Exception ex){File.AppendAllText(Path.Combine(e.Args[2],"preview-performance.txt"),ex.ToString());Shutdown(1);}return;
        }
        if(e.Args.Length==4 && e.Args[0]=="--substitute-test")
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[3]);
            try {File.WriteAllText(Path.Combine(e.Args[3],"ui-checks.txt"),await Checks.SubstituteChecks.RunAsync(e.Args[1],e.Args[2],e.Args[3]));Shutdown(0);}
            catch(Exception ex){File.WriteAllText(Path.Combine(e.Args[3],"ui-checks.txt"),ex.ToString());Shutdown(1);}return;
        }
        if(e.Args.Length==4 && e.Args[0]=="--e2e-test")
        {
            // 真实数据端到端检查：参数 = 发票目录 截图目录 输出目录
            ShutdownMode=ShutdownMode.OnExplicitShutdown;Directory.CreateDirectory(e.Args[3]);
            try{await Checks.E2eRealDataChecks.RunAsync(e.Args[1],e.Args[2],e.Args[3]);Shutdown(0);}
            catch(Exception ex){File.AppendAllText(Path.Combine(e.Args[3],"e2e-report.txt"),"\n===== 检查异常 =====\n"+ex);Shutdown(1);}return;
        }
        if(e.Args.Contains("--state-only"))
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            var checks=Checks.StateChecks.Run(()=>new ViewModels.MainViewModel(true));
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"state-only.txt"),checks.Text);
            Shutdown(checks.Failures==0?0:1);return;
        }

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
                text += Checks.TypographyChecks.Run();
                text += Checks.UpdateChecks.Run();
                text += await Checks.GitHubUpdateChecks.RunAsync();
                text += await Checks.PackagingChecks.RunAsync();
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                text += await Checks.StartupChecks.RunAsync(e.Args.Contains("--capture"));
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
                text += Checks.FinanceChecks.Run(e.Args.Contains("--capture"));
                if(Environment.GetEnvironmentVariable("SETTLEMENT_TEST_DIR") is string dir)
                    text += await Checks.SettlementChecks.RunAsync(dir, e.Args.Contains("--capture"));
                text += await Checks.PdfPreviewChecks.RunAsync();
                text += Checks.FinanceNavigationChecks.Run();
                // 无票报销自检：乱序/空态防御（Review Focus 6）
                var ni = Checks.NoInvoiceChecks.Run(() => new ViewModels.MainViewModel(true));
                failures += ni.Failures; text += ni.Text;
                // 无票报销真实主窗口 UI 链路：预览选类别 → 行落库 → 确认按钮启用（端到端绑定回归）
                var niu = Checks.NoInvoiceUiChecks.Run(main);
                failures += niu.Failures; text += niu.Text;
                // 无票拒收发票/客票截图：关键词判定 + 防御性降级 + 真实样本回归（样本/引擎缺失时 SKIP）
                var ocr = await Checks.OcrFilterChecks.RunAsync(e.Args.Contains("--capture"));
                failures += ocr.Failures; text += ocr.Text;
                text += await Checks.TaxToolsChecks.RunAsync(e.Args.Contains("--capture"));
                text += await Checks.TaxCodeChecks.RunAsync(e.Args.Contains("--capture"));
                // 异常弹窗逻辑：分组顺序/错误置顶/页签与等级筛选/关键词搜索（纯逻辑，不依赖 UI 前台）
                var iw = Checks.IssuesWindowChecks.Run();
                failures += iw.Failures; text += iw.Text;
                // 异常弹窗触发：仅当本次操作新增异常才弹出，旧异常保留不重弹（纯 VM 状态，不依赖 UI 前台）
                var ip = Checks.IssuesPopupChecks.Run();
                failures += ip.Failures; text += ip.Text;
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
        // 启动时仅显示启动页，选择后关闭启动页再进入主界面；两个窗口互斥，不同时出现。
        // 演示模式保持旧行为直接进主界面；启动页被直接关闭视为放弃，结束程序。
        if(e.Args.Contains("--demo"))window.Show();
        else Services.ApplicationNavigation.ShowStartup();
        var failedUpdate=Path.Combine(SettingsStore.Root,"Updates","last-install-failure.json");
        if(File.Exists(failedUpdate))try
        {
            using var failure=System.Text.Json.JsonDocument.Parse(File.ReadAllText(failedUpdate));
            window.Model.Notice="上次更新未能完成，当前版本仍可继续使用："+Services.UserMessage.FromText(failure.RootElement.GetProperty("Error").GetString());
            Services.LocalFiles.Log("安装更新失败："+window.Model.Notice);File.Delete(failedUpdate);
        }catch(Exception ex)when(ex is IOException or System.Text.Json.JsonException){}
        if(e.Args.Length==2&&e.Args[0]=="--update-ready")File.WriteAllText(e.Args[1],"ready");
    }
}
