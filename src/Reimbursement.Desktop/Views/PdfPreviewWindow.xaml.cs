using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 发票预览弹窗：只读，按发票行传入 PDF 路径与页数；关闭时释放预览控件的临时渲染目录。
public partial class PdfPreviewWindow : Wpf.Ui.Controls.FluentWindow
{
    public PdfPreviewWindow(FinanceInvoiceRow row)
    {
        InitializeComponent();
        Preview.PdfPath = row.PdfPath;
        Preview.PageCount = row.SourceInvoice?.Pages ?? 1;
        Title = $"发票预览 · {row.Number}";
        Closed += (_, _) => Preview.Cleanup();
    }
}
