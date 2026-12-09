namespace Reimbursement.Desktop.ViewModels;

public sealed class LaborTaxViewModel : TaxFormViewModel
{
    public string[] Directions { get; } = ["到手反算税前", "含税合同价算到手"];
    public string[] Services { get; } = ["研发服务", "软件服务", "设计服务", "咨询服务", "广播影视制作", "文化服务", "教育服务", "其他劳务 / 不属七类"];
    public string[] Modes { get; } = ["单位本次代扣", "个人已缴（不重复代扣）", "范围外/按期纳税（填确认税费）"];
    public string[] VatRates { get; } = ["1%（阶段性优惠）", "3%（放弃优惠）"];
    public string[] CityRates { get; } = ["市区 7%", "县城/镇 5%", "其他 1%"];
    private DateTime? _date = DateTime.Today;
    public DateTime? Date { get => _date; set => Change(ref _date, value, nameof(Date)); }
    private int _direction, _service, _mode, _vatIndex, _cityIndex;
    public int Direction { get => _direction; set => Change(ref _direction,value,nameof(Direction)); }
    public int Service { get => _service; set => Change(ref _service,value,nameof(Service)); }
    public int Mode { get => _mode; set => Change(ref _mode,value,nameof(Mode)); }
    public int VatIndex { get => _vatIndex; set => Change(ref _vatIndex,value,nameof(VatIndex)); }
    public int CityIndex { get => _cityIndex; set => Change(ref _cityIndex,value,nameof(CityIndex)); }
    private string _amount="4157.02", _prior="0", _paidVat="", _paidCity="", _paidEducation="", _paidLocal="";
    public string Amount { get => _amount; set => Change(ref _amount,value,nameof(Amount)); }
    public string Prior { get => _prior; set => Change(ref _prior,value,nameof(Prior)); }
    public string PaidVat { get => _paidVat; set => Change(ref _paidVat,value,nameof(PaidVat)); }
    public string PaidCity { get => _paidCity; set => Change(ref _paidCity,value,nameof(PaidCity)); }
    public string PaidEducation { get => _paidEducation; set => Change(ref _paidEducation,value,nameof(PaidEducation)); }
    public string PaidLocal { get => _paidLocal; set => Change(ref _paidLocal,value,nameof(PaidLocal)); }
    private bool _half=true, _exempt=true, _deduct=true;
    public bool Half { get => _half; set => Change(ref _half,value,nameof(Half)); }
    public bool Exempt { get => _exempt; set => Change(ref _exempt,value,nameof(Exempt)); }
    public bool Deduct { get => _deduct; set => Change(ref _deduct,value,nameof(Deduct)); }
    public bool ShowPaid => Mode != 0;
    public string AmountLabel => Direction == 0 ? "目标最终净到手（元）" : "含税合同金额（元）";
    public LaborTaxResult? Result { get; private set; }
    public LaborTaxViewModel() => Refresh();
    protected override void Calculate()
    {
        Result = null;
        var amount = Money(Amount,nameof(Amount)); var prior = Money(Prior,nameof(Prior));
        Require(Date != null,nameof(Date),"请选择付款日期。");
        Require(Service != 7 || Mode == 2,nameof(Mode),"其他劳务须选择范围外并填入已确认税费，不能自动套用七类扣缴规则。");
        Require(Mode is >=0 and <=2 && Service is >=0 and <=7 && Direction is 0 or 1 && VatIndex is 0 or 1 && CityIndex is >=0 and <=2,nameof(Mode),"请选择完整的测算条件。");
        decimal? Paid(string text, string name) => string.IsNullOrWhiteSpace(text) && Mode == 1 ? null : Money(text,name);
        var o = new LaborTaxOptions(DateOnly.FromDateTime(Date ?? new DateTime(2026,12,9)))
        {
            Mode=(LaborVatMode)Mode, PriorMonthlySales=prior, VatRate=VatIndex==0?.01m:.03m,
            CityRate=CityIndex==0?.07m:CityIndex==1?.05m:.01m, HalfSurcharges=Half, EducationExemption=Exempt, DeductSurcharges=Deduct,
            PaidVat=ShowPaid?Paid(PaidVat,nameof(PaidVat)):null, PaidCity=ShowPaid?Paid(PaidCity,nameof(PaidCity)):null,
            PaidEducation=ShowPaid?Paid(PaidEducation,nameof(PaidEducation)):null, PaidLocalEducation=ShowPaid?Paid(PaidLocal,nameof(PaidLocal)):null
        };
        if (HasErrors) return;
        var r = Direction == 0 ? LaborTaxCalculator.Reverse(amount,o) : LaborTaxCalculator.Forward(amount,o); Result=r;
        Headline = Direction == 0 ? "建议含税合同金额" : "个人最终净到手";
        AmountText = F(Direction==0?r.Gross:r.Net)+" 元";
        Notice = $"{(Direction==0?$"目标 {F(amount)} 元，回算净到手 {F(r.Net)} 元，差额 {F(r.Net-amount)} 元。 ":"")}个税为一般劳务预扣预缴额，年度汇算另算。{(Mode==1?"已缴税费不再由单位重复扣缴；留空字段按当前条件估算，须与完税凭证核对。":"")}本次输入须覆盖同日同单位交易；非居民、平台累计预扣及经营所得不适用。";
        Lines = [Line("含税合同金额",r.Gross),Line("不含增值税收入",r.Income),Line("增值税",r.Vat),Line("城建税",r.CityTax),Line("教育费附加",r.EducationTax),Line("地方教育附加",r.LocalEducationTax),Line("减除费用",r.Expense),Line("允许扣除的税费",r.AllowedTaxes,"附加税单列扣除，不重复从收入中减"),Line("个税应纳税所得额",r.TaxableIncome),new("预扣率 / 速算扣除数",$"{r.TaxRate:P0} / {F(r.QuickDeduction)}"),Line("预扣个人所得税",r.IncomeTax),Line("单位本次扣缴合计",r.WithheldTotal),Line("本次实际转账",r.Transfer),Line("个人最终净到手",r.Net)];
    }
}
