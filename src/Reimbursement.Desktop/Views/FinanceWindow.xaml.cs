using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 财务专用主窗口：左报销单列表 / 右发票明细；挂接 VM 的预览与打印事件到对应弹窗。
public partial class FinanceWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly FinanceViewModel _vm = new();

    public FinanceWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.PreviewRequested += OnPreviewRequested;
        _vm.PrintDialogRequested += OnPrintDialogRequested;
        Loaded += (_, _) => FinanceSession.RegisterOpen(this);
        Closed += async (_, _) =>
        {
            FinanceSession.UnregisterOpen(this);
            await _vm.ShutdownAsync();
        };
    }

    private void OnPreviewRequested(FinanceInvoiceRow? row)
    {
        if (row is not { CanPreview: true }) return;
        var preview = new PdfPreviewWindow(row) { Owner = this };
        preview.Show();
    }

    private async void OnPrintDialogRequested()
    {
        var paths = _vm.SelectedPdfPaths();
        var count = _vm.SelectedReimbursementCountForPrint();
        var dialog = new PrintDialogWindow($"共 {count} 份报销单、{paths.Count} 张发票待打印。") { Owner = this };
        if (dialog.ShowDialog() == true)
            await _vm.RunPrintAsync(paths, dialog.SelectedPrinter, dialog.Copies);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Close();
}
