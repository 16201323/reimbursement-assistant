using System.Windows;
using System.Windows.Controls;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

public partial class TaxPolicyWindow : Wpf.Ui.Controls.FluentWindow
{
    public TaxPolicyWindow(bool water)
    {
        InitializeComponent();
        Heading.Text=water?"安徽水利建设基金 · 政策说明":"自然人劳务报酬 · 政策说明";
        Policies.ItemsSource=water?TaxPolicyCatalog.Water:TaxPolicyCatalog.Labor;
        Status.Text="核对所属期、主体资格与实际凭证后使用测算结果。";
    }
    private void Open(string url)
    {
        try { TaxPolicyCatalog.OpenOfficial(url); Status.Text="已交由系统浏览器打开政府网站。"; }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or UriFormatException) { Status.Text="打开失败，可复制链接访问："+ex.Message; }
    }
    private void Source_Click(object sender,RoutedEventArgs e) { if(((FrameworkElement)sender).DataContext is TaxPolicy p)Open(p.SourceUrl); }
    private void Download_Click(object sender,RoutedEventArgs e) { if(((FrameworkElement)sender).DataContext is TaxPolicy {DownloadUrl:{} url})Open(url); }
    private void Copy_Click(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is not TaxPolicy p)return;
        try { Clipboard.SetText(p.SourceUrl); Status.Text="已复制政府原文链接。"; } catch(System.Runtime.InteropServices.COMException ex){Status.Text="复制失败："+ex.Message;}
    }
    private void Close_Click(object sender,RoutedEventArgs e)=>Close();
}
