using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace Reimbursement.Desktop.Checks;
internal static class LayoutChecks
{
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);yield return child;foreach(var d in Descendants(child))yield return d;}}
    public static string Run(MainWindow window)
    {
        var all=Descendants(window).ToArray();
        var buttons=all.OfType<Button>().ToArray();
        if(buttons.Any(b=>b.Content is string s&&new[]{"公司配置","日志","新建任务","导入 PDF / ZIP","导入文件夹","重新识别","从列表移除"}.Contains(s)))throw new InvalidOperationException("旧工具栏入口仍存在");
        if(all.OfType<ComboBox>().Any(c=>AutomationProperties.GetName(c) is "报销月份" or "报销年份" or "报销公司"))throw new InvalidOperationException("主界面仍可编辑任务信息");
        if(window.FindName("ListImportButton") is not Button import||!import.IsVisible)throw new InvalidOperationException("缺少列表导入入口");
        if(!buttons.Any(b=>Equals(b.Content,"返回启动页"))||!buttons.Any(b=>Equals(b.Content,"重启")))throw new InvalidOperationException("缺少返回或重启入口");
        if(import is not Wpf.Ui.Controls.SplitButton split||split.Flyout is not ContextMenu menu||menu.Items.OfType<MenuItem>().All(i=>!Equals(i.CommandParameter,"folder")))throw new InvalidOperationException("缺少独立原生文件夹导入入口");
        var grid=(DataGrid)window.FindName("InvoiceGrid");
        if(grid.Columns.Single(c=>Equals(c.Header,"价税合计")).ActualWidth<105)throw new InvalidOperationException("大额金额列宽不足");
        if(buttons.Any(b=>Equals(b.Content,"重置")||Equals(b.Content,"查看来源压缩包")))throw new InvalidOperationException("预览冗余入口仍存在");
        return "PASS 原控件保留、只读任务信息、返回与重启入口\n";
    }
    public static async Task Capture(MainWindow window)
    {
        var demo=new ViewModels.MainViewModel(true);window.DataContext=demo;demo.SelectedInvoice=demo.Invoices[3];
        var output=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!,"界面截图");Directory.CreateDirectory(output);
        foreach(var width in new[]{1440,1000})
        {
            window.Width=width;window.Height=900;window.UpdateLayout();
            window.Measure(new Size(width,900));window.Arrange(new Rect(0,0,width,900));window.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width,900,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var file=File.Create(Path.Combine(output,$"演示布局-{width}.png")))encoder.Save(file);
        }
        window.Width=1440;window.Height=900;
        var sample=new Models.InvoiceRow{FileName="大额金额显示测试（模拟）.pdf",InvoiceNumber="DEMO-1185000",Category="其他费用",Buyer="演示购买方",Date=new DateTime(2026,5,27),DateSource="开票日期回退",Amount=1185000m,Status="非本月",Explanation="模拟非本月状态；本条仅验证大额金额完整显示。"};
        demo.Invoices.Insert(0,sample);var blocked=demo.Invoices.First(r=>r.IsBlocked&&r!=sample);demo.Invoices.Move(demo.Invoices.IndexOf(blocked),1);demo.SelectedInvoice=sample;
        var grid=(DataGrid)window.FindName("InvoiceGrid");grid.ScrollIntoView(sample);
        var preview=(Views.InvoicePreview)window.FindName("PreviewPanel");
        ((System.Windows.Controls.Primitives.ToggleButton)preview.FindName("DetailsToggle")).IsChecked=true;
        await Task.Delay(400);window.UpdateLayout();
        var detailed=new System.Windows.Media.Imaging.RenderTargetBitmap(1440,900,96,96,PixelFormats.Pbgra32);detailed.Render(window);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(detailed));
        using var detailFile=File.Create(Path.Combine(output,"异常与大额金额-模拟.png"));png.Save(detailFile);
    }
}
