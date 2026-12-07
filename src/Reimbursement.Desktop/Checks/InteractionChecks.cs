using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Reimbursement.Desktop.Checks;
internal static class InteractionChecks
{
    public static async Task<string> RunAsync(MainWindow owner)
    {
        var root=Path.Combine(SettingsStore.Root,"Checks","MixedImport-"+Guid.NewGuid());Directory.CreateDirectory(root);
        var folder=Path.Combine(root,"文件夹");Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(root,"A.pdf"),"picker fixture only");File.WriteAllText(Path.Combine(root,"B.zip"),"picker fixture only");File.WriteAllText(Path.Combine(root,"ignore.txt"),"ignored");
        var picker=new Views.InvoiceImportWindow{Owner=owner};picker.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await picker.NavigateAsync(root);
            picker.SelectAllForCheck();
            if(picker.VisiblePaths.Length!=3||picker.SelectedPaths.Length!=3||!picker.SelectedPaths.Contains(folder))throw new InvalidOperationException("统一导入未支持混合选择");
        }
        finally{picker.Close();}
        var row=new Models.InvoiceRow{FileName="test",InvoiceNumber="DEMO",Category="其他费用",Buyer="test",Date=DateTime.Today,DateSource="test",Amount=1185000m,Status="非本月",Explanation="test"};
        if(!row.IsBlocked||!row.KeyInformation.Contains("1,185,000.00")||row.InformationColor!=row.StatusColor)throw new InvalidOperationException("关键信息金额或异常标记错误");
        var preview=(Views.InvoicePreview)owner.FindName("PreviewPanel");var toggle=(System.Windows.Controls.Primitives.ToggleButton)preview.FindName("DetailsToggle");
        var viewport=(ScrollViewer)preview.FindName("PreviewScroll");
        foreach(var state in new[]{true,false})
        {
            toggle.IsChecked=state;await Task.Delay(400);owner.UpdateLayout();
            var expected=Math.Clamp(Math.Min((viewport.ViewportWidth-34)/640,(viewport.ViewportHeight-34)/400),.02,2.5);
            if(Math.Abs(owner.Model.Zoom-expected)>.025)throw new InvalidOperationException("展开收起后未重新适合窗口");
        }
        return "PASS 统一导入混选文件与文件夹、大额金额/异常信息、展开收起后重新适配PDF\n";
    }
}
