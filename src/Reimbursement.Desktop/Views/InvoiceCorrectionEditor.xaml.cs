using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Reimbursement.Desktop.Models;

namespace Reimbursement.Desktop.Views;
public partial class InvoiceCorrectionEditor : UserControl
{
    public InvoiceCorrectionEditor()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is InvoiceCorrectionForm oldForm) oldForm.ErrorFocusRequested -= FocusError;
            if (e.NewValue is InvoiceCorrectionForm form) form.ErrorFocusRequested += FocusError;
        };
    }
    private void Field_LostFocus(object sender, RoutedEventArgs e)
    {
        if (DataContext is InvoiceCorrectionForm form && !string.IsNullOrEmpty(form.Reason)) form.Validate();
    }
    internal void FocusDate()
    {
        ConsumptionDate.BringIntoView();
        if (ConsumptionDate.Focus()) ConsumptionDate.SelectAll();
    }
    public void FocusError() { ErrorSummary.Focus(); ErrorSummary.BringIntoView(); }
    private void Editor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is InvoiceCorrectionForm form && form.CancelCommand.CanExecute(null)) { form.CancelCommand.Execute(null); e.Handled = true; }
    }
}
