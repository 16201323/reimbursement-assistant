using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;

// 商品税收分类编码查询自检：覆盖数据加载、内存搜索、损坏数据拒绝、JS 版本解析、更新降级与窗口实例化。
// 除“降级”一项用不可达本地地址快速失败外，其余均不依赖网络，结果确定。
internal static class TaxCodeChecks
{
    public static async Task<string> RunAsync(bool capture)
    {
        var log = new StringBuilder();
        void Check(bool pass, string label) { if (!pass) throw new InvalidOperationException(label); log.AppendLine("PASS " + label); }

        // 1) 内嵌基线加载与规模
        var catalog = TaxCodeCatalog.Load();
        Check(!string.IsNullOrEmpty(catalog.Version), "编码库加载并读取到版本号");
        Check(catalog.All.Count >= 4000, $"全量编码不少于 4000 条（实际 {catalog.All.Count}）");
        Check(catalog.Details.Count >= 3000, $"可开票明细不少于 3000 条（实际 {catalog.Details.Count}）");
        Check(catalog.All.Count == catalog.Details.Count + catalog.All.Count(x => x.Level == 0), "明细数 + 汇总节点数 = 全量数");

        // 2) 顶层 6 大类
        var cats = catalog.Categories();
        Check(cats.Count == 6, $"顶层大类为 6 类（实际 {cats.Count}）");
        Check(cats.All(c => c.Parent == "0000000000000000000"), "大类的上级编码均为全零");

        // 3) 字段映射：任取一条明细，关键字段与层级说明正确
        var sample = catalog.Details.First();
        Check(!string.IsNullOrEmpty(sample.Code) && !string.IsNullOrEmpty(sample.Name) && !string.IsNullOrEmpty(sample.ShortName), "明细记录的编码/名称/简称非空");
        Check(sample.Level == 1 && sample.LevelText == "可开票明细", "层级字段与中文说明映射一致");

        // 4) 默认查询范围：无关键词仅返回可开票明细
        Check(catalog.Search(null).Count() == catalog.Details.Count, "无关键词默认返回全部可开票明细");

        // 5) 关键词搜索命中，且默认结果均为明细
        var dining = catalog.Search("餐饮").ToList();
        Check(dining.Count > 0, "关键词“餐饮”可命中结果");
        Check(dining.All(x => x.Level == 1), "默认搜索结果均为可开票明细");

        // 6) 包含汇总节点开关返回不少于默认
        var withSummary = catalog.Search("餐饮", includeSummary: true).Count();
        Check(withSummary >= dining.Count, "包含汇总节点时结果数不少于默认");

        // 7) 大类筛选：仅返回编码首位匹配项
        var services = catalog.Search(null, "3").ToList();
        Check(services.Count > 0 && services.All(x => x.Code.StartsWith("3")), "按大类筛选仅返回编码首位匹配项");

        // 8) 编码前缀搜索
        var prefix = sample.Code[..6];
        Check(catalog.Search(prefix).Any(x => x.Code.StartsWith(prefix)), "编码前缀搜索可命中");

        // 9) 损坏数据拒绝：rows 长度与声明 count 不一致
        try { TaxCodeCatalog.Parse("{\"version\":\"x\",\"fields\":[\"c\"],\"count\":5,\"rows\":[[\"1\"]]}"); Check(false, "损坏 JSON 应被拒绝"); }
        catch (InvalidDataException) { Check(true, "行数与 count 不一致的损坏数据被拒绝"); }

        // 10) JS 版本/路径解析：模拟快审计 JS 常量写法
        var (v, d) = TaxCodeUpdateService.ExtractFromJs(@"const J0=""2026-06-29"",Z0=""/data/tax-classification-codes.2026-06-29.hash.json"",x=1;");
        Check(v == "2026-06-29" && d == "/data/tax-classification-codes.2026-06-29.hash.json", "从模拟 JS 解析版本号与数据文件路径");

        // 11) 更新服务降级：指向不可达地址，返回 Failed 且不抛异常，不影响本地查询
        using (var svc = new TaxCodeUpdateService(new AppSettings { TaxCodeSourceUrl = "http://127.0.0.1:1/tax-code", TaxCodeTimeoutSeconds = 3 }))
        {
            var result = await svc.CheckAndUpdateAsync();
            Check(result.Status == TaxCodeUpdateStatus.Failed, "不可达数据源时更新服务降级为 Failed，不阻塞查询");
        }
        Check(TaxCodeCatalog.Load().All.Count > 0, "更新失败后本地数据仍可加载");

        // 12) 窗口 XAML 实例化（不 Show，避免触发 Loaded 中的联网检查；构造即验证 BAML 可加载）
        var win = new TaxCodeWindow();
        Check(win.ResultGrid != null && win.SearchBox != null && win.CategoryCombo != null, "查询窗口 XAML 实例化成功");

        // 13) 行详情模板实例化回归：此前 <Run Text="{Binding LevelText}"/> 因 Run.Text 默认 TwoWay、
        //     而 LevelText 是只读属性，模板实例化时抛 InvalidOperationException 并崩程序（搜索后选中行即触发）。
        //     此处不 Show 窗口，手动测量/排列触发行容器与行详情模板生成，验证模板可正常实例化。
        try
        {
            var probe = new TaxCodeWindow();
            probe.ResultGrid.ItemsSource = new[]
            {
                new TaxCode { Code = "1000000000000000000", Name = "测试明细", ShortName = "测试", Level = 1 }
            };
            probe.ResultGrid.SelectedIndex = 0;
            probe.ResultGrid.Measure(new Size(900, 600));
            probe.ResultGrid.Arrange(new Rect(0, 0, 900, 600));
            probe.ResultGrid.UpdateLayout();
            probe.ResultGrid.ScrollIntoView(probe.ResultGrid.SelectedItem);
            probe.ResultGrid.UpdateLayout();
            Check(true, "行详情模板可正常实例化（只读属性绑定不崩溃）");
            // 验证序号列（RowIndexConverter + RelativeSource AncestorType=DataGrid）能正确解析：首行序号应为 1
            var serialCell = probe.ResultGrid.Columns[0].GetCellContent(probe.ResultGrid.Items[0]) as TextBlock;
            Check(serialCell != null && serialCell.Text == "1", "序号列首行正确显示 1");
        }
        catch (Exception ex)
        {
            Check(false, "行详情模板实例化失败：" + ex.Message);
        }

        return log.ToString();
    }
}
