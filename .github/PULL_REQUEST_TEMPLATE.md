## 这个 PR 做了什么

<!-- 一两句话说清改了什么、为什么改 -->

## 关联 issue

<!-- Closes #123 / 无 -->

## 自查清单

- [ ] `dotnet build RubbishCleaner.sln -c Debug` 0 警告 0 错误
- [ ] `scripts/test.ps1` 全绿（新增逻辑都带测试）
- [ ] 涉及界面改动的，跑过 `tools/RubbishCleaner.UiProbe`（或说明了为什么不需要）
- [ ] 涉及「清理/删除」的改动，仍然遵守：注册表先备份、文件只进回收站、绝不静默删除
- [ ] 涉及特征库的，`version` 已加一（否则客户端拉不到更新）
