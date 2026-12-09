using System.Windows;
using System.Windows.Input;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

// 打印对话框：选打印机 + 份数，汇总待打印张数；选择结果由调用方读取后执行实际打印。
public partial class PrintDialogWindow : Wpf.Ui.Controls.FluentWindow
{
    public string? SelectedPrinter { get; private set; }
    public int Copies { get; private set; } = 1;

    public PrintDialogWindow(string summary, string? hint = null)
    {
        InitializeComponent();
        SummaryText.Text = summary;
        if (!string.IsNullOrEmpty(hint)) HintText.Text = hint;

        var printers = PrintService.GetPrinters();
        foreach (var p in printers) PrinterBox.Items.Add(p);
        var def = PrintService.DefaultPrinter();
        if (def != null && printers.Contains(def)) PrinterBox.SelectedItem = def;
        else if (printers.Count > 0) PrinterBox.SelectedIndex = 0;
        PrintButton.IsEnabled = printers.Count > 0;
        if (printers.Count == 0) HintText.Text = "未发现可用打印机，请连接打印机后重试。";
    }

    private void CopiesBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !int.TryParse(e.Text, out _);

    private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        SelectedPrinter = PrinterBox.SelectedItem as string;
        if (!int.TryParse(CopiesBox.Text, out var copies) || copies < 1 || copies > 99) { HintText.Text = "请输入 1 至 99 的打印份数。"; return; }
        Copies = Math.Min(copies, 99);
        DialogResult = true;
    }
}
