using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;

internal static class TaxToolsChecks
{
    public static async Task<string> RunAsync(bool capture)
    {
        var log=new StringBuilder();
        void Check(bool pass,string label) { if(!pass)throw new InvalidOperationException(label); log.AppendLine("PASS "+label); }
        var directory=Path.Combine(AppContext.BaseDirectory,"tax-tools-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var store=new WaterLedgerStore(Path.Combine(directory,"ledger.json"));
        var labor=new LaborTaxWindow();
        var water=new WaterFundWindow(store);
        var policies=new[] { new TaxPolicyWindow(false),new TaxPolicyWindow(true) };
        try
        {
            labor.Model.Date=new(2026,12,9);water.Model.Year="2026";water.Model.PeriodIndex=11;
            labor.Show();water.Show(); await Settle();
            Check(labor.Model.HasResult&&labor.Model.Result?.Net>=4157.02m,"劳务反算默认结果及XAML实例化");
            labor.Model.Amount="abc";
            Check(!labor.Model.HasResult&&labor.Model.Lines.Count==0&&labor.Model.HasErrors,"非法金额隐藏旧结果并提供字段错误");
            labor.Model.Amount="5000";labor.Model.Direction=1;
            Check(labor.Model.HasResult&&labor.Model.Result?.Gross==5000,"切换正算与输入实时刷新");
            labor.Model.Mode=1;
            Check(labor.Model.Result?.WithheldTotal==labor.Model.Result?.IncomeTax,"已缴税模式不重复代扣VAT与附加");
            labor.Model.Service=7;labor.Model.Mode=0;
            Check(!labor.Model.HasResult,"范围外服务不能套用七类VAT代扣");
            labor.Model.Mode=2;labor.Model.PaidVat="0";labor.Model.PaidCity="0";labor.Model.PaidEducation="0";labor.Model.PaidLocal="0";
            Check(labor.Model.HasResult&&labor.Model.Result?.Vat==0,"范围外明确确认税费后可测一般劳务个税");
            labor.Model.Date=new(2028,1,1);Check(!labor.Model.HasResult,"未核实政策日期不默算");
            labor.Model.Date=new(2026,12,9);labor.Model.Service=3;labor.Model.Mode=0;labor.Model.Direction=0;labor.Model.Amount="4157.02";

            var vm=water.Model;
            Check(!vm.HasResult,"未填计费基数/依据时不擅自代入销售额");
            vm.Sales="200000";vm.Basis="300000";vm.BasisNote="测试：认定的本期分摊基数";vm.Small=true;
            Check(vm.Result?.Payable==162,"2026有效期使用0.9征收比例");
            vm.Year="2027";Check(vm.Result?.Payable==180,"2027不自动延续优惠");
            vm.Quarterly=true;await Settle();
            Check(vm.PeriodIndex==3&&vm.Periods.Length==4&&vm.Result?.Payable==0,$"季度切换与30万免征线联动：index={vm.PeriodIndex}, periods={vm.Periods.Length}, payable={vm.Result?.Payable}, error={vm.Error}");
            vm.Quarterly=false;vm.PeriodIndex=11;await Settle();
            Check(vm.Result?.Payable==180,"切回月度重新测算");
            vm.Sales="100000";Check(vm.Result?.Payable==0,"免征优先且包含等号");
            vm.Sales="200000";vm.Declared="180";vm.Paid="0";
            vm.Save();Check(vm.Entries.Count==1&&File.Exists(store.FilePath),"本期台账保存与实际申报/实缴分别记录");
            Check(new WaterFundViewModel(store){Year="2026"}.Entries.Count==0,"年度筛选不混入其他年度台账");
            var loaded=store.Load().Entries.Single();
            Check(loaded.Year==2027&&loaded.Calculated==180&&loaded.Ratio==1&&loaded.Paid==0,"读取恢复历史政策快照及零实缴");
            vm.Declared="";vm.Paid="";
            // 以独立VM验证同一期更新，不弹交互确认。
            var edit=new WaterFundViewModel(store){Year="2027",Sales="200000",Basis="300000",BasisNote="测试基数"};
            edit.ConfirmOverwrite+=_=>true; edit.Save();
            Check(store.Load().Entries.Count==1&&!store.Load().Entries[0].Declared.HasValue,"同一期更新不重复且空申报区别于0");
            var zero=store.Load().Entries[0] with { Declared=0,Calculated=0 };
            Check(zero.Comparison=="一致"&&(zero with {Declared=.01m}).Comparison=="需核查","零申报有效，差一分须核查");
            var doc=store.Load();
            try { WaterLedgerStore.Upsert(doc,loaded with {Quarterly=true,Period=4});Check(false,"不允许月季重叠"); }
            catch(InvalidDataException) { Check(true,"拒绝月度/季度重叠期次"); }
            edit.Checks[0].Status="不符合";edit.Checks[0].Actual="测试认定缺失";edit.SaveChecksCommand.Execute(null);
            var checks=new WaterFundViewModel(store){Year="2027"};
            Check(checks.Checks.Count==22&&checks.Checks[0].Status=="不符合","22项检查按公司/年度保存恢复");
            File.WriteAllText(store.FilePath,"not json");
            edit.Save();Check(File.ReadAllText(store.FilePath)=="not json","已打开台账发现外部变更时也不覆盖");
            var broken=new WaterFundViewModel(store){Sales="200000",Basis="300000",BasisNote="测试"};
            broken.Save();Check(File.ReadAllText(store.FilePath)=="not json"&&!broken.SaveCommand.CanExecute(null),"损坏台账禁止覆盖原文件");
            // 窗口继续使用内存台账，无需读取被故意损坏的独立测试文件。
            foreach(var p in policies)
            {
                p.Show();await Settle();
                Check(policies.All(x=>x.IsInitialized),"两个独立政策弹窗可实例化");
                if(capture)Capture(p,p==policies[0]?"劳务税费-政策.png":"水利基金-政策.png");
                p.Hide();
            }
            var all=TaxPolicyCatalog.Labor.Concat(TaxPolicyCatalog.Water).ToArray();
            Check(all.All(p=>Official(p.SourceUrl)&&(p.DownloadUrl==null||Official(p.DownloadUrl))),"政策原文与下载均为HTTPS政府域名");
            Check(TaxPolicyCatalog.Labor.Any(p=>p.HasDownload)&&TaxPolicyCatalog.Water.Any(p=>p.HasDownload),"两个政策说明均包含官方文件下载入口");
            vm.Year="2026";vm.Small=true;vm.Sales="200000";vm.Basis="300000";vm.BasisNote="已核实的本期基数（演示）";
            if(capture)
            {
                labor.Activate();await Settle();Capture(labor,"劳务税费-测算.png");
                water.Activate();await Settle();Capture(water,"水利基金-测算.png");
                vm.Year="2027";water.Tabs.SelectedIndex=1;await Settle();Capture(water,"水利基金-台账.png");
                water.Tabs.SelectedIndex=2;await Settle();Capture(water,"水利基金-检查.png");
                vm.Year="2026";water.Tabs.SelectedIndex=0;
            }
            labor.Width=labor.MinWidth;labor.Height=labor.MinHeight;water.Width=water.MinWidth;water.Height=water.MinHeight;
            await Settle();
            Check(labor.ActualWidth>=1000&&water.ActualWidth>=1000,"最小窗口布局完成");
            if(capture){Capture(labor,"劳务税费-最小窗口.png");Capture(water,"水利基金-最小窗口.png");}

            FinanceSession.Login("yz","16204");FinanceAccessWindow.Open();await Settle();
            var platform=Application.Current.Windows.OfType<FinanceAccessWindow>().Single(w=>w.IsVisible);
            Click(platform,"劳务报酬税费测算");Click(platform,"劳务报酬税费测算");
            Check(Application.Current.Windows.OfType<LaborTaxWindow>().Count(w=>w.IsVisible)==2,"劳务入口重复点击仅创建一个新业务单例");
            Click(platform,"安徽水利基金测算");Click(platform,"安徽水利基金测算");
            Check(Application.Current.Windows.OfType<WaterFundWindow>().Count(w=>w.IsVisible)==2,"水利入口重复点击仅创建一个新业务单例");
            Check(FinanceSession.HasOpenWindows,"新增业务窗登记会话保活");
            foreach(var w in Application.Current.Windows.OfType<Window>().Where(w=>(w is LaborTaxWindow||w is WaterFundWindow)&&w!=labor&&w!=water).ToArray())w.Close();
            if(capture){platform.Activate();await Settle();Capture(platform,"财务平台-四入口.png");}
            platform.Close();FinanceSession.Logout();
            return log.ToString();
        }
        finally
        {
            foreach(var p in policies)p.Close();labor.Close();water.Close();
            Directory.Delete(directory,true);
        }
        async Task Settle(){await Task.Delay(80);await labor.Dispatcher.InvokeAsync(()=>{labor.UpdateLayout();water.UpdateLayout();},DispatcherPriority.ContextIdle);}
    }
    private static bool Official(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host.EndsWith(".gov.cn",StringComparison.OrdinalIgnoreCase);
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var c=VisualTreeHelper.GetChild(root,i);yield return c;foreach(var d in Descendants(c))yield return d;}
    }
    private static void Click(DependencyObject root,string name)=>Descendants(root).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Capture(Window window,string file)
    {
        window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
        var folder=Path.Combine(AppContext.BaseDirectory,"界面截图");Directory.CreateDirectory(folder);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(Path.Combine(folder,file));encoder.Save(stream);
    }
}
