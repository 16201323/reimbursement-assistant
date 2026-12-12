using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Checks;

internal static class SubstituteChecks
{
    public static async Task<string> RunAsync(string cases, string fixtures, string output)
    {
        Directory.CreateDirectory(output);
        var text=new StringBuilder();
        void Assert(bool value,string label) { if(!value)throw new InvalidOperationException(label);text.AppendLine("PASS "+label); }
        var inputs=JsonSerializer.Deserialize<List<Invoice>>(File.ReadAllText(cases))!.Where(i=>i.Amount>0).ToArray();
        var hotel=inputs.First(i=>i.Category=="住宿费");var other=inputs.First(i=>i.Category!="住宿费");
        var vm=new MainViewModel();MainWindow? window=null;
        try
        {
            vm.Year=int.Parse(hotel.Date[..4]);vm.Month=int.Parse(hotel.Date.Substring(5,2));
            await vm.ImportAsync([other.Path]);Assert(vm.SelectedCount==1,"月度票正常导入");var monthly=vm.SelectedInvoice;
            vm.ActivePurpose=InvoicePurposes.Substitute;
            Assert(vm.SelectedInvoice==null&&vm.EmptySideWarning.Contains("替票") && !vm.EmptySideWarning.Contains("公司替票"),"空替票页签清空共享预览并产生导出提醒");
            await vm.ImportAsync([hotel.Path]);
            Assert(vm.SelectedInvoice?.Purpose==InvoicePurposes.Substitute&&vm.SubstituteAmount==hotel.Amount,"替票导入保留用途并单独统计");
            Assert(!vm.CanCorrect,"正常住宿替票不可人工修改");
            await vm.BeginCorrectionAsync();Assert(!vm.IsCorrecting,"直接调用也不能打开正常住宿替票纠正");
            var sub=vm.SelectedInvoice;
            vm.ClearSelection();Assert(vm.MonthlyAmount==other.Amount&&vm.SubstituteAmount==0&&vm.EmptySideWarning.Contains("替票") && !vm.EmptySideWarning.Contains("公司替票"),"取消全选仅影响替票，按实际导出集合提醒");
            vm.SelectAll();Assert(vm.EmptySideWarning==""&&vm.TotalAmount==hotel.Amount+other.Amount,"两侧有票无需空侧提醒且应发相加");
            await vm.ImportAsync([other.Path]);var duplicate=vm.Invoices.Last();
            Assert(duplicate.Status=="重复发票"&&!duplicate.IsIncluded,"月度与替票之间全局查重");
            vm.SelectedInvoice=duplicate;vm.LocateFirstCommand.Execute(null);
            Assert(vm.ActivePurpose==InvoicePurposes.Monthly&&vm.SelectedInvoice==monthly,"重复票可跨页签定位首张");
            vm.ActivePurpose=InvoicePurposes.Substitute;vm.SelectedInvoice=sub;
            await vm.ImportAsync([Path.Combine(fixtures,"manual-no-buyer.pdf")]);vm.SelectedInvoice=vm.Invoices.Last();
            Assert(vm.SelectedInvoice.Status=="识别失败"&&vm.CanCorrect,"识别失败替票可人工纠正");
            await vm.BeginCorrectionAsync();Assert(vm.IsCorrecting,"替票失败草稿打开");
            vm.ActivePurpose=InvoicePurposes.Monthly;Assert(vm.ActivePurpose==InvoicePurposes.Substitute&&vm.IsCorrecting,"未保存纠正不能切换页签");
            var form=vm.CorrectionForm!;form.Buyer=hotel.Buyer;form.TaxNumber=hotel.TaxNumber;form.Category="住宿费";form.Date=hotel.Date;form.Reason="替票回归：对照票面补录购方";
            await vm.SaveCorrectionAsync();
            Assert(!vm.IsCorrecting&&vm.SelectedInvoice?.Status=="可报销"&&vm.SelectedInvoice.Purpose==InvoicePurposes.Substitute,"替票失败纠正保留用途并重新判断");
            Assert(!vm.CanCorrect,"纠正通过后替票恢复只读");
            vm.SelectedInvoice=sub;
            window=new MainWindow {DataContext=vm,Width=1440,Height=900,Left=-20000,Top=-20000,ShowInTaskbar=false};window.Show();
            await Task.Delay(900);window.UpdateLayout();
            var preview=window.FindName("PreviewPanel");vm.ActivePurpose=InvoicePurposes.Monthly;vm.ActivePurpose=InvoicePurposes.Substitute;
            Assert(ReferenceEquals(preview,window.FindName("PreviewPanel")),"切换用途复用同一个PDF预览控件");
            for(int attempt=0;attempt<50 && vm.IsPreviewBusy;attempt++)await Task.Delay(100);
            foreach(var width in new[]{1440,1000})
            {
                window.Width=width;window.UpdateLayout();await Task.Delay(200);
                var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(window);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var stream=File.Create(Path.Combine(output,$"substitute-{width}.png"));png.Save(stream);
            }
            return text.ToString();
        }
        finally {if(window!=null){window.DataContext=new MainViewModel(true);window.Close();}await vm.ShutdownAsync();}
    }
}
