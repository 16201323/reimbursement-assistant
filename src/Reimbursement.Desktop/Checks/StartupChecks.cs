using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;

internal static class StartupChecks
{
    internal static async Task<string> RunAsync(bool capture)
    {
        var model=new MainViewModel(true);model.LoadScenario("空列表");
        var window=new Views.StartupWindow(model);window.Show();window.UpdateLayout();
        try
        {
            var button=(System.Windows.Controls.Button)window.FindName("ContinueAction");
            if(button.IsEnabled)throw new InvalidOperationException("未校验历史文件即可继续");
            var company=(System.Windows.Controls.ComboBox)window.FindName("CompanyChoice");
            var year=(System.Windows.Controls.ComboBox)window.FindName("YearChoice");
            var month=(System.Windows.Controls.ComboBox)window.FindName("MonthChoice");
            if(company.SelectedItem==null||!Equals(year.SelectedItem,DateTime.Today.Year)||!Equals(month.SelectedItem,DateTime.Today.Month))throw new InvalidOperationException("启动默认值错误");
            if(capture) Capture(window, "启动弹窗.png");
        }
        finally{window.Close();}

        await CheckHistoryFailureAsync(capture);
        return "PASS 启动弹窗布局、公司年月默认值、历史未校验禁用继续\n"
            + "PASS 启动页有更新时显示居中选择区，历史校验失败后缩成单行并直接显示详情\n";
    }

    private static async Task CheckHistoryFailureAsync(bool capture)
    {
        var model = new MainViewModel();
        var window = new StartupWindow(model);
        var folder = Directory.CreateTempSubdirectory("cw-startup-");
        var longFolder = folder.CreateSubdirectory(new string('目', 64));
        var path = Path.Combine(longFolder.FullName, "报销单_全部_202612.xlsx");
        try
        {
            using (ZipFile.Open(path, ZipArchiveMode.Create)) { }
            var update = new UpdateViewModel(true);
            update.Check("发现新版");
            update.Tick();
            var banner = (FrameworkElement)window.FindName("UpdateBanner");
            banner.DataContext = new { Update = update };
            window.Show();
            window.UpdateLayout();

            var firstPicker = (FrameworkElement)window.FindName("EmptyFilePicker");
            var selectedPicker = (FrameworkElement)window.FindName("SelectedFilePicker");
            var firstChoose = (Button)window.FindName("ChooseFirstHistoryAction");
            var error = (FrameworkElement)window.FindName("HistoryError");
            var details = (TextBox)window.FindName("FailureDetails");
            var copy = (Button)window.FindName("CopyFailureAction");
            var choose = (Button)window.FindName("ChooseHistoryAction");
            var proceed = (Button)window.FindName("ContinueAction");
            var filename = (TextBlock)window.FindName("FileLabel");
            var scroll = (ScrollViewer)window.FindName("StartupScroll");
            if (!banner.IsVisible || !firstPicker.IsVisible || !firstChoose.IsEnabled || selectedPicker.IsVisible || error.IsVisible || proceed.IsEnabled)
                throw new InvalidOperationException("有更新但还未选择文件时，启动页未显示居中的文件选择区");
            var firstPickerHeight = firstPicker.ActualHeight;
            if (capture) Capture(window, "启动页-有更新未选文件.png");

            await window.ValidateHistoryAsync(path);
            window.UpdateLayout();
            if (!banner.IsVisible || !error.IsVisible || !details.IsVisible || details.Text != "报销单缺少工作表")
                throw new InvalidOperationException("版本横幅和实际回读失败详情未同时显示：" + details.Text);
            if (firstPicker.IsVisible || !selectedPicker.IsVisible || selectedPicker.ActualHeight >= firstPickerHeight)
                throw new InvalidOperationException("选择报销单后未切换到紧凑的文件选择区");
            if (!choose.IsEnabled || proceed.IsEnabled || filename.Text != Path.GetFileName(path) || !Equals(filename.ToolTip, path))
                throw new InvalidOperationException("失败后选文件、继续按钮或路径显示状态错误");
            var errorBottom = error.TranslatePoint(new Point(0, error.ActualHeight), scroll).Y;
            var proceedTop = proceed.TranslatePoint(new Point(), scroll).Y;
            if (errorBottom > proceedTop || proceedTop + proceed.ActualHeight > scroll.ViewportHeight + 1)
                throw new InvalidOperationException($"更新横幅和长路径出现时，失败信息超出可见范围：提示底部 {errorBottom:F1}，按钮顶部 {proceedTop:F1}，视口 {scroll.ViewportHeight:F1}。");
            if (capture) Capture(window, "启动页-有更新且校验失败.png");

            var reason = details.Text;
            details.Text += "\n" + string.Concat(Enumerable.Repeat("请检查报销单中的原始凭证。", 35));
            window.Height = window.MinHeight;
            await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
            if (!details.IsVisible || !details.IsReadOnly || !details.Text.StartsWith(reason) || !copy.IsEnabled || scroll.ScrollableHeight <= 0
                || details.ExtentHeight <= details.ViewportHeight)
                throw new InvalidOperationException("较矮窗口无法滚动查看或复制完整错误详情");
            proceed.BringIntoView();
            await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
            if (proceed.TranslatePoint(new Point(0, proceed.ActualHeight), scroll).Y > scroll.ViewportHeight + 1)
                throw new InvalidOperationException("较矮窗口无法滚动到继续按钮");

            var retry = window.ValidateHistoryAsync(path);
            var clearedDuringRetry = !error.IsVisible && details.Text.Length == 0;
            await retry;
            if (!clearedDuringRetry || !error.IsVisible || !details.IsVisible || details.Text != reason)
                throw new InvalidOperationException("重新校验未清理上次的错误详情，或未显示重新校验的结果");
        }
        finally
        {
            window.Close();
            await model.ShutdownAsync();
            File.Delete(path);
            longFolder.Delete();
            folder.Delete();
        }
    }

    private static void Capture(Window window, string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "界面截图"));
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = File.Create(Path.Combine(folder.FullName, name));
        encoder.Save(file);
    }
}
