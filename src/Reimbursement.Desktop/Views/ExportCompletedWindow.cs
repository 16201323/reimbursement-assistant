using System.Windows;
using System.Windows.Controls;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

internal sealed class ExportCompletedWindow : Window
{
    internal ExportCompletedWindow(string path,TimeSpan elapsed,string? summary=null)
    {
        Title="报销单已导出";Width=650;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        // 清除 WPF-UI 对普通 Window 的 MinHeight=320 等默认约束，让窗口只按内容高度显示。
        MinWidth=0;MinHeight=0;MaxHeight=SystemParameters.WorkArea.Height-60;
        DialogTheme.Apply(this);
        var root=new StackPanel{Margin=new Thickness(26)};
        root.Children.Add(new TextBlock{Text="导出完成",FontSize=24,FontWeight=FontWeights.SemiBold});
        if (!string.IsNullOrEmpty(summary))
            root.Children.Add(new TextBlock { Text = summary, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new TextBlock{Text=$"导出及核验耗时：{elapsed.TotalSeconds:F1} 秒",Margin=new Thickness(0,12,0,16)});
        root.Children.Add(new TextBlock{Text="保存路径",Margin=new Thickness(0,0,0,6)});
        root.Children.Add(new TextBox{Text=System.IO.Path.GetFullPath(path),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(12)});
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0)};
        foreach(var label in new[]{"打开文件","打开文件夹","关闭"})
        {
            var button=new Wpf.Ui.Controls.Button{Content=label,Padding=new Thickness(14,8,14,8),Margin=new Thickness(8,0,0,0)};
            button.Click+=(_,_)=>{if(label=="关闭"){Close();return;}try{LocalFiles.Open(path,label=="打开文件夹");}catch(Exception ex){AppDialog.Show(this,UserMessage.From(ex),"无法打开");}};
            buttons.Children.Add(button);
        }
        root.Children.Add(buttons);Content=root;
    }
}
