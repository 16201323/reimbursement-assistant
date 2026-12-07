using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

public partial class UpdateWindow : Window
{
    private MainViewModel Model => (MainViewModel)DataContext;
    private void Licenses_Click(object sender,RoutedEventArgs e)
    {
        using var stream=typeof(UpdateWindow).Assembly.GetManifestResourceStream("ThirdPartyNotices.txt")!;using var reader=new System.IO.StreamReader(stream);
        new Window{Owner=this,Title="第三方许可",Width=760,Height=600,Content=new System.Windows.Controls.TextBox{Text=reader.ReadToEnd(),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto}}.Show();
    }
    public UpdateWindow(MainViewModel model) { InitializeComponent(); DataContext = model; }
    private void Later_Click(object sender, RoutedEventArgs e) { Model.Update.Later(); Close(); }
    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (!Model.CanInstallUpdate) return;
        if(!Model.IsDemo)
        {
            if(MessageBox.Show(this,"将退出报销助手并更新，完成后重新启动。是否继续？","安装更新",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            try{await Model.StartUpdateAsync();}catch(Exception ex){MessageBox.Show(this,ex.Message,"更新未启动");}return;
        }
        MessageBox.Show(this, "演示：正式版本将在再次确认后退出并更新。\n当前原型没有安装器，本次不会退出或更改任何文件。", "安装前确认（演示）", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
