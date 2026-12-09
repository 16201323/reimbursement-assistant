using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using Reimbursement.Desktop.Infrastructure;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.ViewModels;

public sealed class WaterCheckItem(int index, string title, string guidance) : ObservableObject
{
    public int Index { get; } = index;
    public string Title { get; } = title;
    public string Guidance { get; } = guidance;
    public string[] Statuses { get; } = ["待检查","符合","不符合","不适用"];
    private string _status="待检查", _actual="";
    public string Status { get=>_status; set=>Set(ref _status,value); }
    public string Actual { get=>_actual; set=>Set(ref _actual,value); }
}

public sealed class WaterFundViewModel : TaxFormViewModel
{
    private readonly WaterLedgerStore _store;
    private WaterLedgerDocument _document = new();
    private bool _storageBlocked;
    private string _storageError="";
    public string[] Companies { get; } = SettingsStore.Load().Companies.Select(c=>c.Name).ToArray();
    public string[] Subjects { get; } = ["企事业单位 / 个体经营者", "银行（利息收入口径）", "保险（保费收入口径）", "非银行金融机构（业务收入）"];
    private static readonly string[] QuarterPeriods=["第一季度","第二季度","第三季度","第四季度"];
    private static readonly string[] MonthPeriods=Enumerable.Range(1,12).Select(m=>$"{m}月").ToArray();
    public string[] Periods => Quarterly ? QuarterPeriods : MonthPeriods;
    public string[] Statuses { get; } = ["未申报","已保存未提交","已申报未扣款","已申报扣款","更正申报","作废重报"];
    private int _companyIndex, _subject, _periodIndex=DateTime.Today.Month-1;
    private string _year=Math.Max(2026,DateTime.Today.Year).ToString(), _sales="300000", _basis="", _basisNote="", _declared="", _paid="", _status="未申报", _date="", _remark="";
    private bool _quarterly, _small;
    public int CompanyIndex { get=>_companyIndex; set { if(Set(ref _companyIndex,value)) { LoadChecks(); Refresh(); RefreshLedger(); } } }
    public int Subject { get=>_subject; set=>Change(ref _subject,value,nameof(Subject)); }
    // 更换月/季度列表时WPF会先回写-1；这是控件过渡态，不能覆盖已换算的有效征期。
    public int PeriodIndex { get=>_periodIndex; set { if(value>=0)Change(ref _periodIndex,value,nameof(PeriodIndex)); } }
    public string Year { get=>_year; set { if(Set(ref _year,value)) { LoadChecks(); Refresh(); RefreshLedger(); } } }
    public bool Quarterly { get=>_quarterly; set { if(Set(ref _quarterly,value)) { _periodIndex=value?Math.Min(_periodIndex/3,3):_periodIndex*3; Refresh(); } } }
    public bool Small { get=>_small; set=>Change(ref _small,value,nameof(Small)); }
    public string Sales { get=>_sales; set=>Change(ref _sales,value,nameof(Sales)); }
    public string Basis { get=>_basis; set=>Change(ref _basis,value,nameof(Basis)); }
    public string BasisNote { get=>_basisNote; set=>Change(ref _basisNote,value,nameof(BasisNote)); }
    public string Declared { get=>_declared; set=>Change(ref _declared,value,nameof(Declared)); }
    public string Paid { get=>_paid; set=>Change(ref _paid,value,nameof(Paid)); }
    public string Status { get=>_status; set=>Change(ref _status,value,nameof(Status)); }
    public string DeclarationDate { get=>_date; set=>Change(ref _date,value,nameof(DeclarationDate)); }
    public string Remark { get=>_remark; set=>Change(ref _remark,value,nameof(Remark)); }
    public string StorageNotice { get; private set; } = "";
    public string LedgerSummary { get; private set; } = "";
    public string Company => CompanyIndex>=0 && CompanyIndex<Companies.Length?Companies[CompanyIndex]:"";
    public WaterFundResult? Result { get; private set; }
    public WaterLedgerEntry? SelectedEntry { get; set; }
    public ObservableCollection<WaterLedgerEntry> Entries { get; } = [];
    public ObservableCollection<WaterCheckItem> Checks { get; } = [];
    public RelayCommand SaveCommand { get; }
    public RelayCommand LoadCommand { get; }
    public RelayCommand SaveChecksCommand { get; }
    public event Func<string,bool>? ConfirmOverwrite;
    public WaterFundViewModel(WaterLedgerStore? store = null)
    {
        _store=store??new();
        SaveCommand=new(_=>Save(),_=>HasResult&&!_storageBlocked);
        LoadCommand=new(_=>LoadSelected(),_=>SelectedEntry!=null);
        SaveChecksCommand=new(_=>SaveChecks(),_=>!_storageBlocked&&int.TryParse(Year,out var y)&&y>=2026&&Company.Length>0);
        var topics=new (string,string)[] {
            ("税费种认定","核对地方水利建设基金费种、费率与征期。"),("征收品目","区分地方水利与国家重大水利工程建设基金。"),("申报期限","依认定选择月/季，核对截止日。"),
            ("主体类型","核对企事业、个体、银行/保险及非银主体。"),("电力类主体","电量计征属于其他费种，不套收入公式。"),("用地类","新征用地按次/面积规则另核定。"),
            ("计费基数","单独核实上年收入与本期分摊/认定基数，不直接等同本期销售额。"),("免征线","本期月≤10万、季≤30万优先免征。"),("免税收入","VAT免税收入仍纳入销售额口径核对。"),
            ("特殊业务","差额征税/异地/预售须核实适用基数。"),("中小微划型","按适用行业营业收入或资产指标，保留上年/年化依据。"),("差额征税划型","依划型文件核对增值税销售额，不把划型基数代作计费基数。"),
            ("减征适用","2026有效期符合条件按90%征收；2027不自动延续。"),("免征优先","符合免征时应缴0，不再重复扣减。"),("简并申报入口","认定带出的申报项优先核对，避免重复申报。"),
            ("通用申报","补报/更正/按次等按税务机关流程办理。"),("申报表金额","核对测算与实际申报，差额精确到分。"),("申报状态","保存不等于提交，核对申报成功回执。"),
            ("扣款状态","申报额不等于实缴额，核对扣款回执。"),("多缴处理","按规定申请抵缴或退费。"),("资料留存","留存收入台账、划型、优惠和认定依据。"),("风险检查","不虚减收入、不拆主体规避。") };
        for(var i=0;i<topics.Length;i++) Checks.Add(new(i+1,topics[i].Item1,topics[i].Item2));
        try { _document=_store.Load(); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        { _storageBlocked=true; _storageError="台账读取失败，已禁止覆盖："+ex.Message; }
        LoadChecks(); Refresh(); RefreshLedger();
    }
    private int ValidYear() => int.TryParse(Year,out var y)&&y>=2026&&y<=9999?y:0;
    protected override void Calculate()
    {
        Result=null;
        var sales=Money(Sales,nameof(Sales)); var basis=Money(Basis,nameof(Basis));
        var declared=string.IsNullOrWhiteSpace(Declared)?(decimal?)null:Money(Declared,nameof(Declared));
        var paid=string.IsNullOrWhiteSpace(Paid)?(decimal?)null:Money(Paid,nameof(Paid));
        var year=ValidYear();
        Require(year!=0,nameof(Year),"所属年份须为2026至9999。");
        Require(Company.Length>0,nameof(CompanyIndex),"请选择公司。");
        Require(Subject is >=0 and <=3 && PeriodIndex>=0 && PeriodIndex<(Quarterly?4:12),nameof(PeriodIndex),"请选择有效主体和月份/季度。");
        Require(!string.IsNullOrWhiteSpace(BasisNote),nameof(BasisNote),"请填写计费基数认定依据，避免把本期销售额直接代入。");
        Require(string.IsNullOrWhiteSpace(DeclarationDate)||DateOnly.TryParseExact(DeclarationDate,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _),nameof(DeclarationDate),"申报日期格式须为yyyy-MM-dd。");
        Require(Statuses.Contains(Status),nameof(Status),"请选择有效申报状态。");
        Require(Status!="已申报扣款" || declared.HasValue&&paid.HasValue&&!string.IsNullOrWhiteSpace(DeclarationDate),nameof(Status),"已申报扣款须填写申报额、实缴额与申报日期。");
        if(HasErrors)return;
        var month=Quarterly?(PeriodIndex+1)*3:PeriodIndex+1;
        var r=WaterFundCalculator.Calculate(new(year,month,DateTime.DaysInMonth(year,month)),Quarterly,sales,basis,Small,(WaterFundSubject)Subject); Result=r;
        Headline="本期测算应缴"; AmountText=F(r.Payable)+" 元";
        Notice=r.Reason+"。销售额仅用于免征判断；本期计费基数须以认定依据为准，不把上年年收入重复计入每期。";
        Lines=[Line("免征判断销售额",sales),Line("本期免征线",r.Threshold),Line("认定的本期计费基数",basis),new("适用费率",$"{r.RatePermille:0.0}‰"),new("实际征收比例",$"{r.CollectionRatio:P0}"),Line("减免前费额",r.Original),Line("本期减免",r.Relief),Line("本期应缴",r.Payable),new("实际申报额",declared.HasValue?F(declared.Value):"未填写"),new("申报额－测算额",declared.HasValue?F(declared.Value-r.Payable):"待比对"),new("实际缴款额",paid.HasValue?F(paid.Value):"未填写")];
    }
    public void RefreshLedger()
    {
        Entries.Clear(); foreach(var e in _document.Entries.Where(e=>e.Company==Company&&e.Year==ValidYear()).OrderBy(e=>e.StartMonth)) Entries.Add(e);
        LedgerSummary=$"已记录 {Entries.Count} 期 · 测算 {F(Entries.Sum(e=>e.Calculated))} 元 · 申报 {F(Entries.Sum(e=>e.Declared??0))} 元 · 实缴 {F(Entries.Sum(e=>e.Paid??0))} 元 · {Entries.Count(e=>e.Comparison=="需核查")} 期需核查 · {Entries.Count(e=>!e.Declared.HasValue)} 期未填申报额（合计仅含已存记录）";
        Notify(nameof(LedgerSummary)); StorageNotice=_storageBlocked?_storageError:"台账保存在本机；历史记录使用已保存费率与政策快照，不随参数悄悄重算。"; Notify(nameof(StorageNotice));
    }
    private WaterLedgerEntry CurrentEntry()
    {
        var r=Result!;
        return new(Company,ValidYear(),PeriodIndex+1,Quarterly,Money(Sales,nameof(Sales)),Money(Basis,nameof(Basis)),BasisNote,Small,(WaterFundSubject)Subject,r.RatePermille,r.CollectionRatio,r.Payable,
            string.IsNullOrWhiteSpace(Declared)?null:Money(Declared,nameof(Declared)),string.IsNullOrWhiteSpace(Paid)?null:Money(Paid,nameof(Paid)),Status,DeclarationDate,Remark,"安徽2026核验版；2027不延续0.9");
    }
    public void Save()
    {
        Refresh(); if(!HasResult||_storageBlocked)return;
        var entry=CurrentEntry(); var existing=_document.Entries.FirstOrDefault(e=>e.Company==entry.Company&&e.Year==entry.Year&&e.Period==entry.Period&&e.Quarterly==entry.Quarterly);
        if(existing!=null && ConfirmOverwrite?.Invoke($"更新 {entry.PeriodText}：原测算 {F(existing.Calculated)} 元 → {F(entry.Calculated)} 元？")!=true) return;
        try
        {
            var next=new WaterLedgerDocument { Entries=[.._document.Entries],Checks=[.._document.Checks] };
            WaterLedgerStore.Upsert(next,entry); _store.Save(next); _document=next; RefreshLedger(); StorageNotice="已保存 "+entry.PeriodText; Notify(nameof(StorageNotice));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { StorageNotice="保存失败，原台账保留："+ex.Message; Notify(nameof(StorageNotice)); }
    }
    private void LoadSelected()
    {
        if(SelectedEntry is not {} e)return;
        _year=e.Year.ToString(); _quarterly=e.Quarterly; _periodIndex=e.Period-1; _subject=(int)e.Subject; _small=e.SmallEligible;
        _sales=e.Sales.ToString("0.00"); _basis=e.Basis.ToString("0.00"); _basisNote=e.BasisNote;
        _declared=e.Declared?.ToString("0.00")??""; _paid=e.Paid?.ToString("0.00")??""; _status=e.Status; _date=e.DeclarationDate; _remark=e.Remark;
        Refresh(); StorageNotice="已载入记录，右侧按当前规则重新测算；原历史快照仅在确认保存后更新。"; Notify(nameof(StorageNotice));
    }
    private void LoadChecks()
    {
        foreach(var c in Checks)
        {
            var saved=_document.Checks.FirstOrDefault(x=>x.Company==Company&&x.Year==ValidYear()&&x.Index==c.Index);
            c.Status=saved?.Status??"待检查"; c.Actual=saved?.Actual??"";
        }
    }
    private void SaveChecks()
    {
        try
        {
            var next=new WaterLedgerDocument { Entries=[.._document.Entries], Checks=_document.Checks.Where(x=>x.Company!=Company||x.Year!=ValidYear()).ToList() };
            next.Checks.AddRange(Checks.Select(c=>new WaterCheckItemData(Company,ValidYear(),c.Index,c.Actual,c.Status)));
            _store.Save(next);_document=next;StorageNotice="已保存本公司/年度的22项检查。";Notify(nameof(StorageNotice));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { StorageNotice="检查保存失败："+ex.Message;Notify(nameof(StorageNotice)); }
    }
}
