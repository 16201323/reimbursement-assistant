using System.Text;

namespace Reimbursement.Desktop.Checks;

// 只覆盖会造成错误纳入、错误导出或更新打断任务的状态约束。
internal static class StateChecks
{
    public static (int Failures, string Text) Run(Func<dynamic> create)
    {
        var output = new StringBuilder();
        var failures = 0;
        void Check(string name, Action action)
        {
            try { action(); output.AppendLine($"PASS {name}"); }
            catch (Exception ex) { failures++; output.AppendLine($"FAIL {name}: {ex.Message}"); }
        }
        void Expect(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        Check("类别筛选不改变全任务勾选与金额", () => { dynamic vm = create(); var total = vm.TotalAmount; var count = vm.SelectedCount; vm.Category = "住宿费"; Expect(vm.TotalAmount == total && vm.SelectedCount == count, "筛选改变统计"); });
        Check("当前行切换不改变纳入集合", () => { dynamic vm = create(); var total = vm.TotalAmount; vm.SelectedInvoice = vm.Invoices[2]; Expect(vm.TotalAmount == total, "切换行改变金额"); });
        Check("全选只作用于当前类别且排除异常票", () => { dynamic vm = create(); vm.ClearSelection(); vm.Category = "住宿费"; vm.SelectAll(); Expect(vm.SelectedCount > 0 && ((ViewModels.MainViewModel)vm).Invoices.Where(r => r.IsIncluded).All(r => r.Category == "住宿费"), "全选作用域错误"); });
        Check("重复和跨月票无法勾选", () => { dynamic vm = create(); vm.Invoices[5].IsIncluded = true; vm.Invoices[6].IsIncluded = true; Expect(!vm.Invoices[5].IsIncluded && !vm.Invoices[6].IsIncluded, "异常票获得纳入资格"); });
        Check("处理中禁用导出与月份", () => { dynamic vm = create(); vm.LoadScenario("处理中"); Expect(!vm.CanExport && !vm.CanChangeMonth, "处理中可导出或改月"); });
        Check("取消先进入结算态", () => { dynamic vm = create(); vm.LoadScenario("处理中"); vm.CancelProcessing(); Expect(vm.IsBusy && !vm.CanExport, "取消立即允许导出"); vm.Tick(); Expect(!vm.IsBusy, "未完成取消结算"); });
        Check("空任务允许改月且不能导出", () => { dynamic vm = create(); vm.LoadScenario("空列表"); Expect(vm.CanChangeMonth && !vm.CanExport, "空任务状态错误"); });
        // 方案A：历史票与普通票行为一致，可移除、可取消勾选、可重识别；仅月份/公司仍因追加模式锁定。
        Check("追加模式可移除历史行且月份仍锁定", () => { dynamic vm = create(); vm.LoadScenario("追加模式"); int before = vm.Invoices.Count; vm.SelectedInvoice = vm.Invoices[0]; vm.RemoveSelected(); Expect(vm.Invoices.Count == before - 1 && vm.HistoryCount == 1 && !vm.CanChangeMonth, "历史行未移除或月份解锁"); });
        Check("追加模式取消全选清空全部勾选", () => { dynamic vm = create(); vm.LoadScenario("追加模式"); vm.ClearSelection(); Expect(vm.SelectedCount == 0 && vm.TotalAmount == 0 && vm.HistoryCount == 2, "取消全选未清空或历史标记丢失"); });
        Check("下载不阻塞报销导出", () => { dynamic vm = create(); vm.Update.Check("发现新版"); vm.Update.Tick(); vm.Update.BeginDownload(); Expect(vm.CanExport && vm.Update.IsDownloading, "更新阻塞报销"); });
        Check("稍后更新在本次会话不重复提示", () => { dynamic vm = create(); vm.Update.Check("发现新版"); vm.Update.Tick(); vm.Update.Later(); vm.Update.Check("发现新版", false); vm.Update.Tick(); Expect(!vm.Update.ShowBanner, "重复提醒"); });
        Check("检查失败不得显示最新且不阻塞报销", () => { dynamic vm = create(); vm.Update.Check("检查失败"); vm.Update.Tick(); Expect(vm.Update.StatusText.Contains("未能") && vm.CanExport, "检查失败状态错误"); });
        Check("取消下载保留可用版本", () => { dynamic vm = create(); vm.Update.Check("发现新版"); vm.Update.Tick(); vm.Update.BeginDownload(); vm.Update.CancelDownload(); Expect(!vm.Update.IsDownloading && vm.CanExport, "取消下载影响原任务"); });
        Check("未导出内容阻止安装", () => { dynamic vm = create(); vm.Update.Check("发现新版"); vm.Update.Tick(); vm.Update.BeginDownload(); for (int i = 0; i < 10; i++) vm.Update.Tick(); Expect(!vm.CanInstallUpdate, "未导出任务可安装"); });
        Check("校验失败不得安装", () => { dynamic vm = create(); vm.LoadScenario("空列表"); vm.Update.Check("校验失败"); vm.Update.Tick(); vm.Update.BeginDownload(); for (int i = 0; i < 10; i++) vm.Update.Tick(); Expect(!vm.CanInstallUpdate, "失败安装包可安装"); });
        Check("导入后公司锁定且不能通过属性绕过", () => { dynamic vm = create(); var company = vm.Company; Expect(!vm.CanChangeCompany, "公司未锁定"); vm.Company = "另一家公司（演示）"; Expect(vm.Company == company, "锁定可被绕过"); });
        Check("清空新任务解锁公司，历史模式始终锁定", () => { dynamic vm = create(); vm.LoadScenario("空列表"); Expect(vm.CanChangeCompany, "空任务仍锁定"); vm.LoadScenario("追加模式"); Expect(!vm.CanChangeCompany, "历史任务公司解锁"); });
        Check("失败行重新识别不重置其他票据", () => { dynamic vm = create(); var count = vm.Invoices.Count; var sum = vm.TotalAmount; vm.RetryCommand.Execute(vm.Invoices[7]); Expect(vm.Invoices.Count == count && vm.TotalAmount == sum && vm.IsBusy, "重新识别重置了任务"); vm.Tick(); vm.Tick(); Expect(!vm.IsBusy && vm.Invoices[7].Status == "识别失败", "没有真实引擎却伪报成功"); });
        Check("行移除先确认、取消不改变选择", () => {
            var vm=(ViewModels.MainViewModel)create();var target=vm.Invoices[1];var before=vm.SelectedInvoice;var count=vm.Invoices.Count;Models.InvoiceRow? asked=null;
            vm.RemoveConfirmationRequested+=row=>asked=row;vm.RemoveCommand.Execute(target);
            Expect(asked==target&&vm.Invoices.Count==count&&vm.SelectedInvoice==before,"未确认已移除或改选");
            vm.RemoveInvoice(target);Expect(vm.Invoices.Count==count-1&&!vm.Invoices.Contains(target),"确认后没有移除指定行");
        });
        Check("行重识别与移除对历史行同样可用", () => {
            var vm=(ViewModels.MainViewModel)create();Expect(vm.RetryCommand.CanExecute(vm.Invoices[0]),"普通票没有行重识别");vm.LoadScenario("追加模式");
            var row=vm.Invoices.First(i=>i.IsHistorical);Expect(vm.RetryCommand.CanExecute(row)&&vm.RemoveCommand.CanExecute(row),"历史票不可重识别或移除");
        });
        Check("取消只改变当前类别", () => { var vm=(ViewModels.MainViewModel)create(); var other=vm.Invoices.Where(r=>r.Category!="住宿费").Select(r=>r.IsIncluded).ToArray(); vm.Category="住宿费"; vm.ClearSelection(); Expect(vm.Invoices.Where(r=>r.Category!="住宿费").Select(r=>r.IsIncluded).SequenceEqual(other),"其他类别选择被改变"); });
        Check("任务启动后公司与月份固定", () => { dynamic vm=create(); vm.LoadScenario("空列表"); vm.LockTask(); Expect(!vm.CanChangeCompany&&!vm.CanChangeMonth,"启动后仍可修改任务"); });
        Check("处理中禁止返回与重启", () => { dynamic vm=create(); vm.LoadScenario("处理中"); Expect(!vm.CanNavigateAway,"后台处理中可导航"); });
        Check("导出按钮按模式显示", () => { dynamic vm=create(); Expect(vm.ExportButtonText=="导出报销单","新建文案错误"); vm.LoadScenario("追加模式"); Expect(vm.ExportButtonText=="导出新版本","追加文案错误"); });
        Check("下载更新时禁止返回与重启", () => { dynamic vm=create(); vm.Update.Check("发现新版");vm.Update.Tick();vm.Update.BeginDownload();Expect(!vm.CanNavigateAway,"下载期间可导航");vm.Update.CancelDownload();Expect(vm.CanNavigateAway,"取消后没有解锁"); });
        Check("空任务锁定后属性不可绕过", () => { dynamic vm=create();vm.LoadScenario("空列表");vm.LockTask();var year=vm.Year;var company=vm.Company;vm.Year=year+1;vm.Company="另一家公司（演示）";Expect(vm.Year==year&&vm.Company==company,"只读信息可绕过"); });
        Check("替票页签筛选与全选不影响月度票", () => { dynamic vm=create(); var amount=vm.TotalAmount; vm.ActivePurpose="Substitute"; Expect(vm.VisibleInvoices.IsEmpty,"替票列表混入月度票"); vm.ClearSelection(); Expect(vm.TotalAmount==amount,"清空替票选择改变月度票"); vm.ActivePurpose="Monthly"; Expect(!vm.VisibleInvoices.IsEmpty,"月度列表未恢复"); });
        Check("单侧空提醒按导出集合判断", () => { dynamic vm=create(); Expect(vm.EmptySideWarning.Contains("替票") && !vm.EmptySideWarning.Contains("公司替票"),"未提醒替票为空"); vm.ClearSelection(); Expect(!vm.CanExport,"全空仍允许导出"); });
        Check("用途切换保持金额及当前行", () => { dynamic vm=create(); var row=vm.SelectedInvoice; var amount=vm.TotalAmount; vm.ActivePurpose="Substitute"; Expect(vm.SelectedInvoice==null&&vm.TotalAmount==amount,"切换污染预览或金额"); vm.ActivePurpose="Monthly"; Expect(vm.SelectedInvoice==row,"未恢复原选中行"); });
        output.AppendLine($"RESULT: {29 - failures}/29 passed");
        return (failures, output.ToString());
    }
}
