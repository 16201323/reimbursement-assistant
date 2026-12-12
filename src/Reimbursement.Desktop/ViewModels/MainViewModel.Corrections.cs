using Reimbursement.Desktop.Models;

namespace Reimbursement.Desktop.ViewModels;
public sealed partial class MainViewModel
{
    public event Action? CorrectionSwitchBlocked;
    internal const string CorrectionBlockedMessage = "请先保存或取消当前发票的纠正。";
    private void BlockCorrectionSwitch()
    {
        Notice = CorrectionBlockedMessage;
        Notify(nameof(SelectedInvoice));
        Notify(nameof(PurposeIndex));
        CorrectionSwitchBlocked?.Invoke();
    }
    private InvoiceRow? _editingInvoice;
    public InvoiceCorrectionForm? CorrectionForm { get; private set; }
    public bool IsCorrecting => CorrectionForm != null;
    public bool CanCorrect => !IsBusy && !IsDemo && SelectedInvoice is { OriginalPath: not null } row
        && !row.IsDuplicate && row.Status != "含多张发票" && (row.Purpose == InvoicePurposes.Substitute ? row.Status == "识别失败" : row.Data == null || row.Data.Correction != null || row.IsBlocked || row.Category == "住宿费");

    public async Task BeginCorrectionAsync()
    {
        if (!CanCorrect || IsCorrecting || SelectedInvoice?.OriginalPath == null) return;
        var row = SelectedInvoice; Begin("读取可纠正字段");
        try
        {
            var response = await _worker.RunAsync(new("inspect", _taskDirectory, File: row.OriginalPath, Inputs: [row.Source]), _operation!.Token);
            var draft = response.Draft!;
            if (row.Data?.Correction != null) draft = draft with { Values = InvoiceValues.From(row.Data) };
            _editingInvoice = row;
            CorrectionForm = new(draft, () => _ = SaveCorrectionAsync(), CancelCorrection, () => !IsBusy);
            Notice = "请对照PDF填写。保存后重新校验，取消不会修改发票。";
        }
        catch (Exception ex) { Notice = Services.UserMessage.From(ex); }
        finally { IsBusy = false; RuntimeStatus = "等待核对"; Refresh(); }
    }

    public void CancelCorrection()
    {
        if (IsBusy) return;
        CorrectionForm = null; _editingInvoice = null; Refresh();
    }

    public async Task SaveCorrectionAsync()
    {
        if (IsBusy || CorrectionForm == null || _editingInvoice?.OriginalPath == null) return;
        var form = CorrectionForm; var row = _editingInvoice; var edit = form.Validate();
        if (edit == null) { form.FocusError(); return; }
        form.SetBusy(true); Begin("保存人工纠正并重新校验");
        try
        {
            var response = await _worker.RunAsync(new("correct", _taskDirectory, File: row.OriginalPath, Inputs: [row.Source], ExpectedHash: form.PdfSha256, ManualEdit: edit, PreviousCorrection: row.Data?.Correction), _operation!.Token);
            var invoice = response.Invoices!.Single() with { SourceFiles = row.SourceFiles, Purpose = row.Purpose };
            var updated = From(invoice, row.OriginalPath, row.Source, row.SourceFiles, id: row.RowId);
            updated.IsIncluded = row.IsEligible ? row.IsIncluded : updated.IsEligible;
            var index = Invoices.IndexOf(row);
            if (index < 0) throw new InvalidDataException("原条目已变化，未应用人工纠正");
            row.PropertyChanged -= RowChanged; updated.PropertyChanged += RowChanged; Invoices[index] = updated;
            CorrectionForm = null; _editingInvoice = null; _selected = updated;
            foreach (var issue in Issues.Where(i => i.Path == row.OriginalPath && i.Origin == row.Source).ToArray()) Issues.Remove(issue);
            PruneLedger();
            Notice = updated.IsEligible ? "人工纠正已保存，校验通过；PDF原件未修改。" : "人工纠正已保存，仍不可报销：" + updated.Explanation;
        }
        catch (Exception ex) { form.Error = Services.UserMessage.From(ex); form.FocusError(); }
        finally { form.SetBusy(false); IsBusy = false; RuntimeStatus = "人工核对结束"; Refresh(); if (CorrectionForm == form && form.Error.Length > 0) form.FocusError(); }
    }
}
