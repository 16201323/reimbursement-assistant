using System.Windows;
using System.Windows.Controls;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

public partial class LaborTaxWindow : Wpf.Ui.Controls.FluentWindow
{
    public LaborTaxViewModel Model { get; } = new();
    public LaborTaxWindow()
    {
        InitializeComponent(); TaxWindowSupport.Attach(this,Model);
        // 日期文本解析失败不能继续展示上一有效日期的税额。
        var picker=FindPicker(this);
        if(picker!=null)
        {
            picker.DateValidationError+=(_,_)=>{Model.BindingError=true;Model.Refresh();};
            picker.SelectedDateChanged+=(_,_)=>{Model.BindingError=false;Model.Refresh();};
            picker.LostKeyboardFocus+=(_,_)=>
            {
                Model.BindingError=!DateTime.TryParse(picker.Text,out _);Model.Refresh();
            };
        }
    }
    private static DatePicker? FindPicker(DependencyObject root)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        { if(child is DatePicker p)return p; if(FindPicker(child) is {} found)return found; }
        return null;
    }
    private void Policy_Click(object sender,RoutedEventArgs e)=>new TaxPolicyWindow(false){Owner=this}.ShowDialog();
    private void Platform_Click(object sender,RoutedEventArgs e){ FinanceAccessWindow.Open(); Close(); }
    private void Copy_Click(object sender,RoutedEventArgs e)=>Feedback.Text=TaxWindowSupport.Copy(Model);
}
