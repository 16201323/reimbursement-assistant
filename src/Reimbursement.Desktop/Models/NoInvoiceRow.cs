using Reimbursement.Desktop.Infrastructure;

namespace Reimbursement.Desktop.Models;

/// <summary>
/// 付款截图的人工确认和勾选状态。修改日期、类别或金额后必须重新确认。
/// </summary>
public sealed class NoInvoiceRow : ObservableObject
{
    public string RowId { get; init; } = Guid.NewGuid().ToString("N");
    public string Sha256 { get; init; } = "";        // 截图内容哈希，导出嵌入图片与回读匹配的键
    public string StoredPath { get; init; } = "";    // 任务目录内的副本路径（导出嵌入用，原文件不删）
    public string Origin { get; init; } = "";        // 原始来源名（导入时的文件名/压缩包内路径）
    public bool Prefilled { get; init; }
    public DateTime? PaymentDate { get => Date==DateTime.MinValue?null:Date; set => Date=value??DateTime.MinValue; }
    private DateTime _date;
    public DateTime Date
    {
        get => _date;
        set { if (Set(ref _date, value.Date)) RequireReview(); }
    }
    // 任务锁定的年月（由 VM 在导入/改月时注入）。默认 0 表示「未启用月份校验」，IsMonthMatch 视为匹配（向后兼容）。
    private int _taskYear;
    public int TaskYear { get => _taskYear; set { if (Set(ref _taskYear, value)) ReevaluateMonth(); } }
    private int _taskMonth;
    public int TaskMonth { get => _taskMonth; set { if (Set(ref _taskMonth, value)) ReevaluateMonth(); } }
    private void ReevaluateMonth()
    {
        if (_included && !IsMonthMatch) _included = false;
        OnAnyChanged();
    }
    // 月份是否匹配当前任务：日期有效且年月均等于任务锁定年月。TaskYear/TaskMonth 为 0 时未启用校验，视为匹配。
    public bool IsMonthMatch => _taskYear <= 0 || _taskMonth <= 0
        || (Date != DateTime.MinValue && Date.Year == _taskYear && Date.Month == _taskMonth);
    // 费用类别：未选时用 null（而非空串）。WPF ComboBox 对 null 认作「无选中」会清空显示；
    // 但对不在 ItemsSource 里的空串却会残留上一行的选中值，造成「预览显示已选、实际行未填」的错觉。
    // 导入时 OCR 未命中关键词得到空串，这里统一归一为 null，让 ComboBox 正确清空。
    private string? _category = "交通票据";
    public string? Category
    {
        get => _category;
        set { if(Set(ref _category,string.IsNullOrWhiteSpace(value)?null:value)) RequireReview(); }
    }
    private string _amountInput="";
    public string AmountInput
    {
        get=>_amountInput;
        set { if(Set(ref _amountInput,value??""))RequireReview(); }
    }
    public decimal Amount
    {
        get=>AmountMath.TryPayment(AmountInput,out var amount)?amount:0m;
        set=>AmountInput=value==0?"":value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
    private void RequireReview()
    {
        _included=false;
        _confirmed=false;
        OnAnyChanged();
    }
    private string? _attachmentProblem;
    internal void SetAttachmentProblem(string reason)
    {
        if (Set(ref _attachmentProblem, reason)) RequireReview();
    }
    public string? ExclusionReason => _attachmentProblem ??
        (Date != DateTime.MinValue && !IsMonthMatch ? "月份不符" :
            !string.IsNullOrWhiteSpace(AmountInput) && Amount <= 0 ? "金额无效" : null);
    public bool NeedsConfirmation => !Confirmed && ExclusionReason is null;
    public string ReviewHint=>_attachmentProblem ?? (Amount<=0 ? "请输入大于零的金额，最多两位小数" :
        Date==DateTime.MinValue ? "请填写付款日期" : !AmountMath.IsCategory(Category) ? "请选择费用类别" :
        !IsMonthMatch ? "付款日期不在报销月内，不计入应付" :
        Confirmed ? (IsIncluded?"已确认并计入报销":"已确认，尚未勾选") :
        (Prefilled?"OCR 预填，待人工核对":"待人工核对")+" · 回车确认并跳到下一笔");
    private bool _confirmed;
    // 确认态：人工核对标记。确认按钮始终可点（三项齐全即可，跨月行也可确认）。
    // 确认联动纳入：本月且就绪时确认 → 自动勾选 IsIncluded（计入合计/导出）；取消确认 → 自动取消勾选。
    // 跨月行确认只改标记、不勾选（仍显示「月份不符」），需把日期改到本月才变为「可报销」并纳入。
    public bool Confirmed
    {
        get => _confirmed;
        set
        {
            if(value && !IsReadyToConfirm)return;
            if (Set(ref _confirmed, value))
            {
                if (value) { if (IsMonthMatch && IsReadyToConfirm) IsIncluded = true; }
                else { if (_included) IsIncluded = false; }
                OnAnyChanged();
            }
        }
    }
    // 是否纳入报销：勾选后计入合计并嵌入报销单（与发票侧 IsIncluded 同语义），由确认驱动联动。
    // 不变量：已纳入 ⇒ 已确认 且 月份匹配 且 三项齐全（IsEligible）。
    private bool _included;
    // 纳入勾选：仅具备纳入资格（已确认+本月+三项齐）时才能勾选（置 true）；取消勾选（置 false）只取消本次纳入，
    // 不取消确认——与发票侧「可报销」≠「已选」同语义（状态可报销但可不勾）；只有点「取消确认」才联动取消勾选。
    public bool IsIncluded
    {
        get => _included;
        set
        {
            if (value && !IsEligible) return;              // 无资格不能勾（未确认/跨月/未填齐）
            if (Set(ref _included, value)) OnAnyChanged();
        }
    }
    // 纳入资格：已确认 + 日期/类别/金额三项齐全 + 月份匹配。镜像发票侧 IsEligible，门控勾选框。
    public bool IsEligible => Confirmed && IsReadyToConfirm && ExclusionReason is null;
    public bool IsBlocked => !IsEligible;   // 供网格显示「×」占位（不可纳入）
    private string _note="";
    public string Note { get=>_note; set { if(Set(ref _note,value??"")) Changed?.Invoke(); } }
    public bool CanEdit => true;                       // 无票记录始终允许人工编辑
    public string DateText => Date == DateTime.MinValue ? "未填写" : Date.ToString("yyyy-MM-dd");
    public string AmountText => Amount>0 ? $"¥{Amount:N2}" : AmountInput.Length==0 ? "未填写":"金额无效";
    // 状态列：非本月（无论是否确认）→「月份不符」；本月已确认 →「可报销」；本月未确认 →「待确认」。
    public string StatusText => ExclusionReason ?? (IsEligible ? "可报销" : IsReadyToConfirm ? "待确认" : "待补全");
    public string ConfirmButtonText => Confirmed ? "取消确认" : "确认";
    // 就绪条件：付款日期、费用类别、金额三项都必须有效填写（日期未填=MinValue；类别留空；金额为 0 均视为未填齐）。
    // 就绪同时驱动「可确认」与「可纳入」资格；与月份无关——跨月行仍可就绪，只是纳入资格 IsEligible 另要求月份匹配。
    public bool IsReadyToConfirm => _attachmentProblem is null && Date != DateTime.MinValue && AmountMath.IsCategory(Category) && AmountMath.IsPayment(Amount);
    // 能否切换确认态：确认是纯手工状态，仅要求三项齐全（已确认行始终可取消）；与月份/纳入无关，跨月行也可确认。
    public bool CanToggleConfirmed => Confirmed || IsReadyToConfirm;
    // 状态色：月份不符=琥珀黄（警告，可人工确认/改月放行），可报销=青绿，待确认=浅黄（颜色只表达状态，纳入资格由 IsEligible 决定）
    public string StatusColor => ExclusionReason is not null ? "#E8A93C" : Confirmed ? "#6AD4CE" : "#EDC389";
    public event Action? Changed;
    // 任一字段变化都通知 VM 重算无票合计，并刷新自身所有显示属性
    private void OnAnyChanged() { Changed?.Invoke(); Notify(string.Empty); }
}
