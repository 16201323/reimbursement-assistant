using System.Windows;
using System.Windows.Media;

namespace Reimbursement.Desktop.Views;

internal static class DialogTheme
{
    internal static void Apply(Window window)
    {
        window.Background=(Brush)Application.Current.FindResource("CanvasBrush");
        window.Foreground=(Brush)Application.Current.FindResource("InkBrush");
        window.FontFamily=new FontFamily("Microsoft YaHei UI");window.FontSize=14;
        window.Loaded+=(_,_)=>Wpf.Ui.Appearance.ApplicationThemeManager.Apply(window);
    }
}
