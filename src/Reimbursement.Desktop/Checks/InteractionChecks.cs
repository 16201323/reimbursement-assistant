using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Reimbursement.Desktop.Checks;
internal static class InteractionChecks
{
    public static async Task<string> RunAsync(MainWindow owner)
    {
        if(ArchiveFormats.Supports("test.7z")||!ArchiveFormats.Supports("test.RAR")||!ArchiveFormats.Supports("test.zip"))throw new InvalidOperationException("压缩格式未限制ZIP/RAR");
        var files=Services.NativeImportDialog.CreateFileDialog();var folders=Services.NativeImportDialog.CreateFolderDialog();
        if(!files.Multiselect||!folders.Multiselect||files.Filter.Contains("7z"))throw new InvalidOperationException("原生文件/文件夹导入配置错误");
        var row=new Models.InvoiceRow{FileName="test",InvoiceNumber="DEMO",Category="其他费用",Buyer="test",Date=DateTime.Today,DateSource="test",Amount=1185000m,Status="非本月",Explanation="test"};
        if(!row.IsBlocked||!row.KeyInformation.Contains("1,185,000.00")||row.InformationColor!="#EAF1F7")throw new InvalidOperationException("关键信息金额或异常标记错误");
        if(!owner.Model.SummaryText.Contains("可纳入"))throw new InvalidOperationException("缺少可纳入统计");
        var preview=(Views.InvoicePreview)owner.FindName("PreviewPanel");var toggle=(System.Windows.Controls.Primitives.ToggleButton)preview.FindName("DetailsToggle");
        var viewport=(ScrollViewer)preview.FindName("PreviewScroll");
        foreach(var state in new[]{true,false})
        {
            toggle.IsChecked=state;await Task.Delay(400);owner.UpdateLayout();
            var expected=Math.Clamp(Math.Min((viewport.ViewportWidth-34)/640,(viewport.ViewportHeight-34)/400),.02,2.5);
            if(Math.Abs(owner.Model.Zoom-expected)>.025)throw new InvalidOperationException("展开收起后未重新适合窗口");
        }
        return "PASS 原生文件/文件夹选择配置与ZIP/RAR范围、大额金额/异常信息、展开收起后重新适配PDF\n";
    }
}
