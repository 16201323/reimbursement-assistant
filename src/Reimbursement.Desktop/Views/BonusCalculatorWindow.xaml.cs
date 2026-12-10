using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 年终奖测算窗口：纯前端实时计算，无 Worker 调用；登记到 FinanceSession 以便关闭启动页后程序保活。
public partial class BonusCalculatorWindow : Wpf.Ui.Controls.FluentWindow
{
    public BonusCalculatorWindow()
    {
        InitializeComponent();
        DataContext = new BonusCalculatorViewModel();
        var validationErrors = 0;
        System.Windows.Controls.Validation.AddErrorHandler(this, (_, e) =>
        {
            validationErrors += e.Action == System.Windows.Controls.ValidationErrorEventAction.Added ? 1 : -1;
            ((BonusCalculatorViewModel)DataContext).BindingError = validationErrors > 0;
        });
        Loaded += (_, _) => FinanceSession.RegisterOpen(this);
        Closed += (_, _) => FinanceSession.UnregisterOpen(this);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Close();
    private void Platform_Click(object sender, RoutedEventArgs e) { FinanceAccessWindow.Open(); Close(); }
}
