using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 财务专用主窗口：左报销单列表 / 右发票明细；挂接 VM 的预览与打印事件到对应弹窗。
public partial class FinanceWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly FinanceViewModel _vm;

    public FinanceWindow()
    {
        InitializeComponent();
        _vm = new FinanceViewModel(this);
        DataContext = _vm;
        _vm.PreviewRequested += OnPreviewRequested;
        _vm.PrintDialogRequested += OnPrintDialogRequested;
        _vm.InvoicePrintRequested += OnInvoicePrintRequested;
        _vm.WarningRequested += message => AppDialog.Show(this, message, "报销单文件被占用");
        Loaded += (_, _) => FinanceSession.RegisterOpen(this);
        Closing += (_, e) =>
        {
            if (!_vm.IsBusy) return;
            e.Cancel = true;
            _vm.CancelCommand.Execute(null);
        };
        Closed += async (_, _) =>
        {
            FinanceSession.UnregisterOpen(this);
            await _vm.ShutdownAsync();
        };
    }

    private async void OnInvoicePrintRequested(FinanceInvoiceRow row)
    {
        if (row.PdfPath == null) return;
        try
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(row.PdfPath)));
            if (string.IsNullOrEmpty(row.PdfSha256) || hash != row.PdfSha256) throw new System.IO.InvalidDataException("PDF 缓存校验失败，请重新导入报销单。");
            var dialog = new PrintDialogWindow($"打印单张发票 PDF\n发票：{row.Number}\n仅提交此张发票的全部页面。") { Owner = this };
            if (dialog.ShowDialog() == true) await _vm.RunPrintAsync([row.PdfPath], dialog.SelectedPrinter, dialog.Copies);
        }
        catch (Exception ex) { AppDialog.Show(this, Services.UserMessage.From(ex)); }
    }

    private void OnPreviewRequested(FinanceInvoiceRow? row)
    {
        if (row is not { CanPreview: true }) return;
        var preview = new PdfPreviewWindow(row) { Owner = this };
        preview.Show();
    }

    private async void OnPrintDialogRequested(List<FinanceReimbursementRow> rows)
    {
        // Task 6：按 Kind 区分发票 PDF 与无票截图，分别传给混合打印管线；截图存在时对话框开放范围/排版选项
        var all = rows.SelectMany(r => r.ExtractedPdfs ?? []).ToList();
        var pdfs = all.Where(f => f.Kind != FinanceFileKinds.Shot).Select(f => f.Path).ToList();
        var shots = all.Where(f => f.Kind == FinanceFileKinds.Shot).Select(f => f.Path).ToList();
        var summary = $"共 {rows.Count} 份报销单、{pdfs.Count} 张发票、{shots.Count} 张截图待打印。\n" +
            string.Join("\n", rows.Select(r => $"{r.FileName}：发票 {r.PdfCount} 张 / 截图 {r.ShotCount} 张"));
        try
        {
            var dialog = new PrintDialogWindow(summary, hasShots: shots.Count > 0) { Owner = this };
            if (dialog.ShowDialog() == true)
                await _vm.RunPrintAsync(pdfs, shots, dialog.SelectedPrinter, dialog.Options);
        }
        catch (Exception ex) { AppDialog.Show(this, Services.UserMessage.From(ex)); }
    }

    private void Back_Click(object sender, RoutedEventArgs e) { FinanceAccessWindow.Open(); Close(); }
}
