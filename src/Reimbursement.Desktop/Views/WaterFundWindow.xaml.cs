using System.Windows;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

public partial class WaterFundWindow : Wpf.Ui.Controls.FluentWindow
{
    public WaterFundViewModel Model { get; }
    public WaterFundWindow():this(null) { }
    internal WaterFundWindow(WaterLedgerStore? store)
    {
        Model=new(store); InitializeComponent(); TaxWindowSupport.Attach(this,Model);
        Model.ConfirmOverwrite+=message=>MessageBox.Show(this,message,"更新本期台账",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    }
    private void Policy_Click(object sender,RoutedEventArgs e)=>new TaxPolicyWindow(true){Owner=this}.ShowDialog();
    private void Platform_Click(object sender,RoutedEventArgs e){ FinanceAccessWindow.Open(); Close(); }
    private void Copy_Click(object sender,RoutedEventArgs e)=>Feedback.Text=TaxWindowSupport.Copy(Model);
}
