var count = 0;
void Equal(decimal expected, decimal actual, string message) { if (actual != expected) throw new Exception($"{message}: expected {expected}, actual {actual}"); count++; }
void Reject(Action action) { try { action(); } catch (ArgumentException) { count++; return; } throw new Exception("Invalid input accepted"); }
var options = new LaborTaxOptions(new DateOnly(2026,12,9));
Equal(0, LaborTaxCalculator.Forward(800, options).IncomeTax, "800免个税");
Equal(39.93m, LaborTaxCalculator.Forward(1010, options).IncomeTax, "VAT剔除后按费用与附加扣除");
Equal(10, LaborTaxCalculator.Forward(1010, options).Vat, "起征点达到全额征收");
Equal(0, LaborTaxCalculator.Forward(1009.99m, options).Vat, "VAT门槛前");
Equal(20, LaborTaxCalculator.Forward(2020, options).Vat, "VAT1%");
Equal(30, LaborTaxCalculator.Forward(1030, options with { VatRate = .03m }).Vat, "VAT3%");
Equal(.35m, LaborTaxCalculator.Forward(1010, options).CityTax, "城建7%减半");
Equal(0, LaborTaxCalculator.Forward(1010, options).EducationTax, "教育免征");
Equal(.15m, LaborTaxCalculator.Forward(1010, options with { EducationExemption = false }).EducationTax, "教育不免征");
Equal(.25m, LaborTaxCalculator.Forward(1010, options with { CityRate = .05m }).CityTax, "城建5%");
Equal(.05m, LaborTaxCalculator.Forward(1010, options with { CityRate = .01m }).CityTax, "城建1%");
Equal(0, LaborTaxCalculator.Forward(1010, options with { PriorMonthlySales = 99000 }).EducationTax, "累计等于10万仍免教育");
Equal(.15m, LaborTaxCalculator.Forward(1010, options with { PriorMonthlySales = 99000.01m }).EducationTax, "累计超10万不免教育");
var paid = LaborTaxCalculator.Forward(1010, options with { Mode = LaborVatMode.AlreadyPaid });
Equal(39.93m, paid.WithheldTotal, "已缴VAT不重复代扣");
Equal(970.07m, paid.Transfer, "已缴税时实际转账");
Equal(959.72m, paid.Net, "已缴税时最终净额");
var noVat = options with { Mode = LaborVatMode.ConfirmedOutsideScope, PaidVat = 0, PaidCity = 0, PaidEducation = 0, PaidLocalEducation = 0 };
Equal(640, LaborTaxCalculator.Forward(4000, noVat).IncomeTax, "4000费用800");
Equal(4000, LaborTaxCalculator.Forward(25000, noVat).IncomeTax, "个税第一档上限");
Equal(13000, LaborTaxCalculator.Forward(62500, noVat).IncomeTax, "个税第二档上限");
Equal(25000, LaborTaxCalculator.Forward(100000, noVat).IncomeTax, "个税第三档");
foreach (var target in new[] { 0m, 800m, 959.72m, 1000m, 4157.02m, 20000m, 100000m })
foreach (var o in new[] { options, options with { EducationExemption = false }, options with { Mode = LaborVatMode.AlreadyPaid } })
{
    var reverse = LaborTaxCalculator.Reverse(target, o);
    var forward = LaborTaxCalculator.Forward(reverse.Gross, o);
    Equal(reverse.Net, forward.Net, "反算回代");
    if (reverse.Net < target || reverse.Net - target > .03m) throw new Exception("反算目标差异异常");
    count++;
}
Equal(0, WaterFundCalculator.Calculate(new(2026,12,31), false, 100000, 900000, true, WaterFundSubject.General).Payable, "月免征优先");
Equal(0, WaterFundCalculator.Calculate(new(2026,12,31), true, 300000, 900000, true, WaterFundSubject.General).Payable, "季免征");
Equal(54, WaterFundCalculator.Calculate(new(2026,12,31), false, 100000.01m, 100000, true, WaterFundSubject.General).Payable, "2026中小微按90%征收");
Equal(60, WaterFundCalculator.Calculate(new(2027,1,31), false, 100000.01m, 100000, true, WaterFundSubject.General).Payable, "2027不沿用优惠");
Equal(40, WaterFundCalculator.Calculate(new(2027,1,31), false, 200000, 100000, true, WaterFundSubject.Bank).Payable, "银行费率及独立基数");
Equal(40, WaterFundCalculator.Calculate(new(2027,1,31), false, 200000, 100000, false, WaterFundSubject.Insurance).Payable, "保险费率");
Equal(60, WaterFundCalculator.Calculate(new(2026,12,31), false, 200000, 100000, false, WaterFundSubject.General).Payable, "非中小微不减征");
Reject(() => LaborTaxCalculator.Forward(-1, options));
Reject(() => LaborTaxCalculator.Forward(1000, options with { VatRate = .06m }));
Reject(() => LaborTaxCalculator.Forward(1000, options with { Date = new(2028,1,1) }));
Reject(() => WaterFundCalculator.Calculate(new(2026,12,31), false, -1, 100, true, WaterFundSubject.General));
var confirmedPaid=options with {Mode=LaborVatMode.AlreadyPaid,PaidCity=1000};
var highPaid=LaborTaxCalculator.Reverse(100,confirmedPaid);
Equal(highPaid.Net,LaborTaxCalculator.Forward(highPaid.Gross,confirmedPaid).Net,"部分手填已缴税费反算");
foreach(var t in new[]{799.99m,800m,959.72m,960m,1000m,4157.02m})
{
    var r=LaborTaxCalculator.Reverse(t,options);
    if(r.Gross>.01m && LaborTaxCalculator.Forward(r.Gross-.01m,options).Net>=t) throw new Exception("反算不是最小合同价");
    count++;
}
Console.WriteLine($"PASS {count} finance tax assertions");
