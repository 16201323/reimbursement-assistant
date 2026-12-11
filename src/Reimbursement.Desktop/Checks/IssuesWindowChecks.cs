using System.Text;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;

/// <summary>
/// 异常弹窗逻辑自检：纯进程内断言 IssuesWindow.BuildGroups 的分组顺序、错误置顶、
/// 页签筛选、等级筛选、关键词搜索与空态行为，不依赖 UI 前台/Worker/Excel。
/// </summary>
internal static class IssuesWindowChecks
{
    public static (int Failures, string Text) Run()
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        // 夹具：覆盖 4 个页签（月度/替票/无票/通用）与 2 个等级
        var all = new List<ImportProblem>
        {
            new("m_warn","月度警告",Path:"a.pdf",Severity:ProblemSeverity.Warning,Purpose:InvoicePurposes.Monthly),
            new("m_err","月度错误",Path:"b.pdf",Severity:ProblemSeverity.Error,Purpose:InvoicePurposes.Monthly),
            new("s_err","替票错误",Path:"c.pdf",Severity:ProblemSeverity.Error,Purpose:InvoicePurposes.Substitute),
            new("n_warn","无票警告",Path:"d.png",Severity:ProblemSeverity.Warning,Purpose:InvoicePurposes.NoInvoice),
            new("gen_err","导出失败",Path:"out.xlsx",Severity:ProblemSeverity.Error,Purpose:""),
        };

        Check("PurposeLabel：页签显示名映射正确", () =>
        {
            Expect(MainViewModel.PurposeLabel(InvoicePurposes.Monthly) == "有票报销", "有票显示名错（应与主界面页签名一致）");
            Expect(MainViewModel.PurposeLabel(InvoicePurposes.Substitute) == "替票", "替票显示名错（应与主界面页签名一致）");
            Expect(MainViewModel.PurposeLabel(InvoicePurposes.NoInvoice) == "无票报销", "无票显示名错");
            Expect(MainViewModel.PurposeLabel("") == "通用", "通用显示名错");
            Expect(MainViewModel.PurposeLabel("未知") == "通用", "未知应回退通用");
        });

        Check("分组顺序：月度→替票→无票→通用，仅出现有异常的页签", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, "ALL", null, "");
            Expect(groups.Count == 4, $"应分 4 组，实际 {groups.Count}");
            Expect(groups[0].Key == InvoicePurposes.Monthly, "第 1 组应为月度");
            Expect(groups[1].Key == InvoicePurposes.Substitute, "第 2 组应为替票");
            Expect(groups[2].Key == InvoicePurposes.NoInvoice, "第 3 组应为无票");
            Expect(groups[3].Key == "", "第 4 组应为通用");
            // TotalCount=该页签未筛选总数
            Expect(groups[0].TotalCount == 2, "月度总数应为 2");
            Expect(groups[0].Items.Count == 2, "月度可见应为 2");
        });

        Check("错误置顶：组内 Error 排在 Warning 之前", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, "ALL", null, "");
            var monthly = groups[0].Items;
            Expect(monthly[0].Severity == ProblemSeverity.Error && monthly[0].Origin == "m_err", "月度第 1 条应为错误 m_err");
            Expect(monthly[1].Severity == ProblemSeverity.Warning, "月度第 2 条应为警告");
        });

        Check("页签筛选：只返回指定页签，其他页签不出现", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, InvoicePurposes.NoInvoice, null, "");
            Expect(groups.Count == 1, "筛选无票应只剩 1 组");
            Expect(groups[0].Key == InvoicePurposes.NoInvoice && groups[0].Items.Count == 1, "无票组应 1 条");
        });

        Check("等级筛选：只返回指定等级；被筛空的页签仍保留分组（TotalCount 不变，Items 为空）", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, "ALL", ProblemSeverity.Error, "");
            Expect(groups.Count == 4, "等级筛选不应移除任何有异常的页签分组");
            var n = groups.Single(g => g.Key == InvoicePurposes.NoInvoice);
            Expect(n.TotalCount == 1 && n.Items.Count == 0, "无票页签全是警告，筛错误后 Items 应为空但分组保留");
            Expect(groups.SelectMany(g => g.Items).All(i => i.Severity == ProblemSeverity.Error), "筛错误后可见项应全是错误");
        });

        Check("等级筛选：筛警告后只看到警告", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, "ALL", ProblemSeverity.Warning, "");
            Expect(groups.SelectMany(g => g.Items).All(i => i.Severity == ProblemSeverity.Warning), "筛警告后应全是警告");
            Expect(groups.SelectMany(g => g.Items).Count() == 2, "警告共 2 条");
        });

        Check("关键词搜索：按 Origin/Message/Path 任一命中", () =>
        {
            var byPath = IssuesWindow.BuildGroups(all, "ALL", null, "pdf").SelectMany(g => g.Items).ToList();
            Expect(byPath.Count == 3 && byPath.All(i => (i.Path ?? "").Contains("pdf")), "搜 pdf 应命中 3 条路径");
            var byMsg = IssuesWindow.BuildGroups(all, "ALL", null, "错误").SelectMany(g => g.Items).ToList();
            // 夹具中 m_err(月度错误)、s_err(替票错误) 的 Message 含「错误」；gen_err 的 Message 是「导出失败」不含，故命中 2 条
            Expect(byMsg.Count == 2, "搜「错误」应命中 2 条原因");
            var byOrigin = IssuesWindow.BuildGroups(all, "ALL", null, "m_err").SelectMany(g => g.Items).ToList();
            Expect(byOrigin.Count == 1 && byOrigin[0].Origin == "m_err", "搜来源应命中 1 条");
        });

        Check("组合筛选：页签 + 等级 + 搜索同时生效", () =>
        {
            var groups = IssuesWindow.BuildGroups(all, InvoicePurposes.Monthly, ProblemSeverity.Error, "pdf");
            Expect(groups.Count == 1 && groups[0].Items.Count == 1, "月度+错误+pdf 应剩 1 条");
            Expect(groups[0].Items[0].Origin == "m_err", "应为 m_err");
        });

        Check("空态：空列表返回空分组集合", () =>
        {
            var groups = IssuesWindow.BuildGroups(Array.Empty<ImportProblem>(), "ALL", null, "");
            Expect(groups.Count == 0, "空列表应无分组");
        });

        Check("页签无异常时不出现分组（不展示 0 条空页签）", () =>
        {
            var onlyNoInvoice = all.Where(i => i.Purpose == InvoicePurposes.NoInvoice).ToList();
            var groups = IssuesWindow.BuildGroups(onlyNoInvoice, "ALL", null, "");
            Expect(groups.Count == 1 && groups[0].Key == InvoicePurposes.NoInvoice, "只有无票异常时应只出现无票分组");
        });

        return (failures, output.ToString());
    }
}
