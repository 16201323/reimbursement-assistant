using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Reimbursement.Desktop.Checks;

internal static class DialogChecks
{
    internal static string Run(Window owner,bool capture)
    {
        var vm=new ViewModels.MainViewModel(true);
        foreach(var window in new Window[]{new Views.UpdateWindow(vm),new Views.ExportCompletedWindow(Path.Combine(AppContext.BaseDirectory,"导出示例.xlsx"),TimeSpan.FromSeconds(12.3))})
        {
            window.Owner=owner;window.Show();window.UpdateLayout();
            try
            {
                if(window.Foreground is not SolidColorBrush text||text.Color.R<150)throw new InvalidOperationException("弹窗文字对比度不足");
                if(capture)
                {
                    var content=(FrameworkElement)window.Content;var image=new RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(content);
                    var dir=Path.Combine(AppContext.BaseDirectory,"界面截图");Directory.CreateDirectory(dir);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(Path.Combine(dir,window is Views.UpdateWindow?"关于与更新.png":"导出完成.png"));png.Save(file);
                }
            }
            finally{window.Close();}
        }
        return "PASS 更新与导出完成窗口实例化、文字对比度及截图\n";
    }
}
