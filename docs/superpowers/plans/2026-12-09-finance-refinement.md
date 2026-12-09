# 财务模块优化实施计划

目标：修复导入崩溃与财务流程错误，落实用户确认的弹窗入口。
技术：现有 .NET/WPF、Worker、PDFium，保持已有主题。

1. 日志定位ShowDialog隐藏Owner异常，沿用NativeImportDialog并传入FinanceWindow，保留已有去重改动。
2. 增加并入方案未用完扣除额回归，记录红灯后修复Core和拆分表同源计算。
3. 独立财务入口弹窗与全局单例，缩减启动页卡片并移除底部文字。
4. 财务工具栏统一SplitButton，修复缓存覆盖、勾选状态刷新、取消传播、单行打印确认和导出目录冲突。
5. 年终奖有界Tab/Grid，输入错误反馈、清晰方案结果和25档表。
6. Release构建、自检截图、真实票端到端与原生选择框验证，保存artifacts/finance-refinement-20261209原始证据并更新validation和根目录状态记录。
