using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class StartupChecks
{
    internal static string Run(bool capture)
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
            if(capture)
            {
                var folder=Path.Combine(AppContext.BaseDirectory,"界面截图");Directory.CreateDirectory(folder);
                var image=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(window);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(folder,"启动弹窗.png"));encoder.Save(file);
            }
            return "PASS 启动弹窗布局、公司年月默认值、历史未校验禁用继续\n";
        }
        finally{window.Close();}
    }
}
