using System.Windows;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Services;

internal static class TaxWindowSupport
{
    public static void Attach(Window window, TaxFormViewModel model)
    {
        window.DataContext=model;
        window.Loaded+=(_,_)=>FinanceSession.RegisterOpen(window);
        window.Closed+=(_,_)=>FinanceSession.UnregisterOpen(window);
    }
    public static string Copy(TaxFormViewModel model)
    {
        if(!model.HasResult)return "请先修正输入后复制。";
        try
        {
            Clipboard.SetText(model.Headline+"："+model.AmountText+Environment.NewLine+
                string.Join(Environment.NewLine,model.Lines.Select(l=>$"{l.Label}：{l.Value}"))+Environment.NewLine+model.Notice);
            return "已复制测算结果。";
        }
        catch(System.Runtime.InteropServices.COMException ex){return "复制失败："+ex.Message;}
    }
}
