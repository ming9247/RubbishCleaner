# Bug 修复三梯队设计（P0-1 ~ P3-2）

> 状态：已拍板并已全部实现（2026-12-30，D1=A 超时完全跳过联动、D2=A 软件仍在 InstalledApps 时整份不推送、D3=A 清理前二次认领复核、D4=A 不改版本号/不 commit/不发布）。
> 全量回归：`dotnet test RubbishCleaner.sln -v minimal` → Core 549/549、App 259/259（共 808，0 失败）。详见 `work-logs/2026-12-30-Bug修复三梯队（P0-P3）日志.md`。
> 日期：2026-12-30
> 范围：用户指定的 9 项缺陷。按「安全红线 → 核心正确性 → 体验与容错」三个梯队依次实现，每梯队完成后独立跑测试并汇报验证结果，最后做全量回归。

---

## 0. 总体原则与改动边界

1. **安全优先于漏报**：宁可少报残留、暂不联动清理，也不把仍属于已安装软件（含被过滤的 SystemComponent / 无名称条目）的目录放进可清理清单。
2. **一次扫描内共享不可变快照，跨扫描刷新**：进程快照和特征库都在每次 `ScanAsync` 开始时重新加载一次，扫描内部并发读取同一份快照/匹配器，避免边扫边变。
3. **不改变既有委托签名以免测试大面积失真**：弹窗默认处理器在内部解析 Owner；`BackupHistoryStore` 保留 `Func<string, int>` 测试构造入口，另加内部富结果注入点。
4. **不顺手扩大范围**：
   - 不改动 `UninstallOutcome.Completed` 的既有语义（进程是否结束；非零退出码仍按现有文案说明可能需重启），只把 `Started` / `Completed` / 新鲜 InstalledApps 用于联动清理门禁。
   - 不清理启动项备份目录（`%LocalAppData%\RubbishCleaner\backups`），P2-4 只对齐文案到真实清理范围。
   - 导出仍写到桌面，只去掉自动拉起资源管理器；用户主动点的「打开所在文件夹 / 打开备份目录 / 打开日志目录」保留。

---

## 1. 第一梯队（安全红线）

### P0-1 未启动卸载却报「卸载完成」并放开安装目录清理 + InstalledApps 认领过滤

**现状根因（已核实）**
- `AppsViewModel.UninstallSelectedAsync`（`src/RubbishCleaner.App/ViewModels/AppsViewModel.cs:495-506`）只看 `outcome.Completed` 归类成败，随后无条件调用 `ReportResidueAsync(item.App)`。
- `ReportResidueAsync`（`:627-651`）无 `Started` 判断，直接 `ScanAfterAsync` 并抛 `ResidueFound`；`MainViewModel.ApplyResidueResult` → `LeftoversViewModel.ShowUninstallResidue` 在 `LeftoversViewModel.cs:602` 写死 `「X」卸载完成，以上是它留下的残留`。
- `MainViewModel` 给 `UninstallResidueCoordinator` 的 `installedAppsProvider`（`MainViewModel.cs:181-190`）在 `Apps.Apps.Count > 0` 时用卸载前的 UI 列表覆盖刚枚举出的新列表，导致“已卸掉的软件”仍被认为装着，或反之状态不同步；同时丢弃了 `ClaimPaths` 和 `HasError`。
- `UninstallResidueScanner` 第 2 步（`:136-139`）直接把安装目录包装成 `Confidence = High` 的 `LeftoverItem`，不查 `InstalledApps`；第 1 步 `RemainingFiles` 和第 3 步的认领检查也只查 `InstallLocation` 单向包含，没复用通用残留扫描的 `BuildClaims` + `ClaimPaths` + 双向 `IsClaimed`。
- `ShowUninstallResidue` 把安装目录和目录内的 `RemainingFiles` 重复加入清单，且文件项被包装成 `Confidence = High`、`BlockReason = null`，计入 `CleanableCount`，但 `LeftoverCleaner.BuildPlan` 用 `Directory.Exists` 检查又把它们当“目录不存在”跳过。

**修改方案**
1. **联动门禁（`AppsViewModel`）**
   - `ReportResidueAsync` 改为接收 `UninstallOutcome outcome`，只有满足门禁才调用 `ScanAfterAsync` 并抛 `ResidueFound`；否则不抛事件、不改残留页、不亮“卸载后残留”绿色提示条，也不显示「卸载完成」字样。
   - `UninstallOutcome.Started == false`（UAC 取消、卸载器缺失、启动异常）：状态/汇总明确写「卸载程序未启动」，不做联动残留扫描。
   - `Started == true && Completed == false`（超时，卸载器可能仍在后台运行）：默认也不做联动残留扫描，提示「卸载程序尚未结束，暂不扫描或清理残留」（见待拍板决策 D1）。
   - 跳过时由 `IUninstallResidueCoordinator` 新增方法丢弃本次卸载前快照，避免陈旧快照污染下一次扫描。
2. **新鲜 InstalledApps 与全量认领证据（Coordinator / MainViewModel）**
   - `UninstallResidueCoordinator` 直接持有/接收 `Func<InstalledAppsResult>`（生产实现每次调用新的 `InstalledAppEnumerator().Enumerate()`），不再让 `MainViewModel` 用旧 `Apps.Apps` 覆盖新结果。兼容保留原构造函数重载（内部包装成 `InstalledAppsResult`）。
   - `BuildOptions()` 把 `result.Apps`、`result.ClaimPaths` 传入 `UninstallResidueOptions`（新增 `AdditionalClaimPaths`）。若枚举抛异常或 `result.HasError == true`，联动扫描按失败关闭处理：不产出可清理的安装目录项（生产联动路径直接跳过本次联动并记日志）。
   - 目标软件自身仍在新鲜 `InstalledApps` 中的判定：按规范化后的 `InstallLocation`、卸载 exe 路径或 `DisplayName + InstallLocation` 匹配（具体顺序：InstallLocation 相等优先，其次 DisplayName 不区分大小写相等且 UninstallCommand 规范化相等）。命中时的处理范围见待拍板决策 D2。
3. **扫描器统一认领过滤（Core）**
   - 把 `LeftoverScanner` 的 `BuildClaims` / `AddClaim` / `IsClaimed` 抽成 Core 内部共享的 `PathClaimGuard`（保持最小认领深度 3、排除容器叶子目录、双向「相等 / 父子」判断），通用 `LeftoverScanner` 与定向 `UninstallResidueScanner` 共用，避免两份规则漂移。
   - `UninstallResidueScanner` 构造认领集合：`BuildClaims(options.InstalledApps)` + 逐个 `AddClaim(options.AdditionalClaimPaths)`。
   - 安装目录本身（第 2 步）：若被认领，直接不加入 `Directories`（或在无法确认卸载状态时写入非空 `BlockReason` 使其不可清理；优先“不报告给联动清理”）。
   - `RemainingFiles`（第 1 步）：若安装根目录被认领，文件不再作为可清理残留输出。
   - 第 3 步同名目录：替换现有只看 `InstallLocation` 的 `IsClaimedByInstalledApp` 为上述统一 `PathClaimGuard.IsClaimed`（含 `AdditionalClaimPaths` 与双向父目录保护，避免删掉包含在用子软件的父目录）。
4. **展示层去重与清理前复核（LeftoversViewModel）**
   - `ShowUninstallResidue` 文案改为基于事实的「已收集到「X」的残留线索 N 项」（由联动门禁保证只在进程正常结束后进入，不再在异常路径出现），且只把安装目录项作为目录清理对象；`RemainingFiles` 作为安装目录项的证据说明展示，不再重复生成高置信度可清理条目。
   - `LeftoversViewModel.CleanAsync` 在构建清理计划前（`await Task.Run`）重新枚举一次 `InstalledAppsResult`，用 `PathClaimGuard` 复核本次选中目标；凡被现有软件（含 `ClaimPaths`）认领的目录一律跳过并计入跳过原因。清理仍只走回收站。

**新增/调整测试**
- `AppsViewModel`：`Started=false`（含 UAC 1223、卸载器不存在）不调用 `ScanAfterAsync`、不触发 `ResidueFound`、文案不含「卸载完成」；超时按 D1 决策断言。
- `UninstallResidueScanner`：安装目录被 `InstallLocation`、`UninstallCommand` 目录或 `AdditionalClaimPaths` 认领时不产出；父目录包含在用子目录时不产出；无 `InstallLocation` 的同名 AppData 目录认领规则不回归。
- `UninstallResidueCoordinator`：使用新鲜 `InstalledAppsResult`（不读取 `Apps.Apps` 旧快照）、`HasError` 失败关闭、快照丢弃。
- `LeftoversViewModel.CleanAsync`：扫描后重新装回/被其他软件认领的目录在清理前被跳过。

### P3-1 弹窗全部绑定 Owner

**现状**：全项目没有自定义 `Window.ShowDialog`，但有 10 处默认 `MessageBox.Show` / `OpenFileDialog.ShowDialog` / `SaveFileDialog.ShowDialog` 无 Owner（`App.xaml.cs:34`、`AppsViewModel.cs:154,161`、`LeftoversViewModel.cs:263,270`、`MainViewModel.cs:1344,1348`、`BackupHistoryViewModel.cs:92`、`SettingsViewModel.cs:253,611,626`）。

**修改方案**
- 新增内部静态帮助类 `DialogOwner`（App 项目）：解析 `Application.Current?.MainWindow`，仅当窗口非空、`IsLoaded`/`IsVisible` 且未关闭时返回，否则在 `Application.Current.Windows` 中找当前可见窗口；找不到则返回 `null`（退化为无 Owner 重载，避免给已销毁窗口设 Owner 抛异常）。
- 所有默认 `MessageBox.Show` 在 `owner != null` 时走 `MessageBox.Show(owner, message, title, buttons, icon, defaultResult)`；无 Owner 走原重载。
- `SettingsViewModel.DefaultPickImportFilePath` / `DefaultPickExportFilePath` 使用 `dialog.ShowDialog(owner)`（`owner != null` 时）。
- 不改变 `ConfirmHandler` / `NotifyHandler` / `pickImportFilePath` 等公开委托签名；测试替换委托的行为完全不变。

**测试**：为 `DialogOwner` 的窗口筛选逻辑抽纯函数（传入候选窗口可见性/关闭状态）做单测；默认弹窗通过注入捕获验证生产路径只在 UI 线程调用。

---

## 2. 第二梯队（核心正确性）

### P1-1 进程快照每次扫描刷新

**现状**：`ProcessFactsProvider` 用一次性 `Lazy<ProcessSnapshot>`（`ProcessFactsProvider.cs:16-45`），而 `StartupScanner` 与 `ProcessFactsProvider` 在 `MainViewModel` 生命周期内复用，第二次扫描仍拿第一次的进程运行状态/窗口状态。

**修改方案**
- 在 `IProcessFactsProvider` 增加带默认空实现的 `void Refresh() { }`（不破坏现有测试 Fake 编译）。
- `ProcessFactsProvider` 改为锁保护的可替换 `ProcessSnapshot?`：`Refresh()` 立即 `ProcessSnapshot.Capture()` 并原子替换；`GetFacts` 在未 Refresh 过时懒加载一次（兼容直接调用方）。
- `StartupScanner.ScanAsync` 在并行构建画像前调用一次 `_processFacts.Refresh()`，本轮所有并发 `GetFacts` 共享这份新快照。
- `SignatureVerifier` 的路径级签名缓存保持不动（文件签名与进程是否运行无关）。

**测试**
- `ProcessFactsProvider` 连续两次 `Refresh` 后读取到不同进程快照（可注入快照捕获委托做确定性单测）。
- `FakeProcessFactsProvider` 记录 `Refresh` 次数并切换底层字典：同一个 `StartupScanner` 连扫两次，第二次进程运行/窗口状态取新值，且每次扫描只 Refresh 一次。

### P1-2 特征库热重载

**现状**：`TrustTableLoader.Load()` 每次调用本身无缓存，但 `MainViewModel` 启动时只 Load 一次并把固定 `TrustTable` 传给 `StartupScanner.CreateDefault(trustTable)`，后者构造固定 `TrustMatcher`；在线更新（`SettingsViewModel.cs:725` 还提示“重启应用后生效”）和离线编辑成功后都不通知扫描器。

**修改方案（每次扫描拉取一次 + UI 立即刷新展示）**
- `StartupScanner` 支持注入 `Func<TrustTable>? trustTableProvider`：
  - 调用方显式传了固定 `trustTable`（测试场景）→ 保持固定规则，不自动读盘。
  - 未传固定表（`CreateDefault` 生产路径）→ 默认 provider 为 `TrustTableLoader.Load`。
- `StartupScanner.ScanAsync` 开始时读取一次 `table = _trustTableProvider()`，构造本轮局部 `TrustMatcher`，通过参数传给扫描内部方法（替换对 `readonly _trustMatcher` 字段的依赖），保证并行评分使用同一份规则且下一轮扫描自动加载新表。扫描完成后通过只读属性/回调暴露本轮表信息。
- `MainViewModel` 改为 `CreateDefault()`（不传启动时固定表），每次 `ScanAsync` 后同步 `TrustTableInfo`（改为 `SetProperty` 通知）与 `_trustTable` 缓存（供需要展示版本的逻辑使用）。
- `SettingsViewModel` 新增 `event EventHandler<TrustTable>? TrustTableChanged`（或简单 `Action` 回调）：`UpdateNowAsync` 成功、`ApplyEditResult` 成功时触发并调用 `ReloadTrustTable()`；`MainViewModel` 订阅后刷新 `TrustTableInfo`（扫描器无需重建，下次扫描必拿最新表；当前正在跑的那轮扫描保持原快照）。
- 更新 `SettingsViewModel.cs:725` 文案为「更新完成：…，已立即生效，下次扫描自动使用」。
- 读盘容错：若用户层 JSON 损坏，`TrustTableLoader.Load` 现有行为会退回内置层并记日志；为防热重载把一次坏文件静默当成“用户黑名单被清空”，复用加载器已有的严格文件读取方法（实现时核对 `TryLoadFile` 签名），严格解析失败则保留上一份有效用户表/固定表并记 `Log.Warn`。

**测试**
- Core：同一个 `StartupScanner`（注入内存可变 `TrustTable` provider）第一次未命中白名单/黑名单，修改 provider 后第二次命中新规则；单次扫描只调用 provider 一次；显式固定 `trustTable` 的现有测试行为不变。
- App：可测试的回调触发后 `MainViewModel.TrustTableInfo` 更新；更新文案不再包含「重启应用后生效」。

### P2-1 目录签名读取 `.cat` 证书主体（白名单 + WindowsServiceSource）

**现状根因**
- `AuthenticodeVerifier.VerifyWithCatalog`（`AuthenticodeVerifier.cs:153-224`）调用 `WinVerifyTrust` 验证目录签名成功后，`CloseState` 之后才调 `TryReadSubject(filePath)`——传的是被验成员 exe 而非 `.cat` 签名证书，结果恒为 `null`。
- `SignatureVerifier.Verify`（`SignatureVerifier.cs:63-75`）忽略 `catalog.Subject`，硬编码 `Subject = "CN=Microsoft Windows (catalog)"` 占位符、以是否在 `%SystemRoot%` 下判断 `IsMicrosoft`。
- 后果：`%SystemRoot%` 外目录签名的微软二进制（或路径解析异常导致前缀不匹配）不被 `WindowsServiceSource` 排除；`TrustMatcher` 的 `Signer` 白/黑名单规则（`SignerSubject.Contains(value)`）拿不到真实主体。

**修改方案**
- 在 `AuthenticodeVerifier` 内新增基于 WinTrust 已验证链的证书提取（**不直接盲解 `.cat` 文件信谁，只从 `WinVerifyTrust` 返回 0 的那条验证链取证书**，防止自签名伪造 Subject 命中白名单）：
  1. `WinVerifyTrust` 返回 `0` 后，先用 `Marshal.PtrToStructure<WinTrustData>(trustDataPtr)` 取回被原生侧写入 `hWVTStateData` 的结构体。
  2. `WTHelperProvDataFromStateData(hWVTStateData)` → `WTHelperGetProvSignerFromChain(provData, 0, false, 0)` 得到 `CRYPT_PROVIDER_SGNR*`。实测 Win10/11 x64 运行库 `cbStruct=64`（与旧文档 `sftVerifyAsOf` 版本不同），采用 `Explicit` 前缀偏移 `csCertChain@12`、`pasCertChain@16`、`CRYPT_PROVIDER_CERT.pCert@8`（已用链 0 叶子/中间/根三级 Subject 顺序交叉验证），并加 `cbStruct`/链数/DER 长度范围校验。
  3. 在 `finally` 调 `CloseState(trustDataPtr)` 之前，从 `pCert` 指向的 `CERT_CONTEXT` 拷贝 DER 字节并用 `new X509Certificate2(der)` 读取 `.Subject` 后 Dispose 托管副本（绝不释放原生证书上下文）。
  4. 保持现有防崩溃约束不变：`WinTrustCatalogInfo.pcCatalogContext = IntPtr.Zero`、打开 `hMemberFile` 句柄保持有效、`CloseState` 必在 `finally` 中执行。
- `AuthenticodeVerifier.Result` 已有 `Subject` 字段，返回真实 Subject（同时 `VerifyWithFileChoice` 也可复用该提取 helper，减少 fallback 差异；非必须可只改 catalog 路径）。
- `SignatureVerifier.Verify`：当 `catalog.IsValid` 时：
  - `Subject = catalog.Subject`（取到真实主体时）；`IsMicrosoft = IsMicrosoftSubject(catalog.Subject)`。
  - 若极少数情况信任验证通过但主体提取失败：保留兜底——`IsUnderSystemRoot(path)` 为真时沿用占位符和 `IsMicrosoft = true`（守住 ADR-009 系统目录排除），不在 `%SystemRoot%` 下则 `IsMicrosoft = false`、`Subject = null`（保守不误白名单）。
  - `Publisher` 由 `ExtractPublisher(Subject)` 正常提取真实 `O=` / `CN=`。
- `WindowsServiceSource` 继续用 `signature?.IsMicrosoft == true` 排除即可；为便于确定性测试，把单条服务签名判定/过滤逻辑抽成 `internal` 纯函数（接收 `SignatureFacts?`），生产调用不变。
- 顺手评估但不强行扩大：`VerifyWithCatalog` 只在 SHA256 context 创建失败时才回退 SHA1、以及只枚举第一个匹配 catalog，这两点若改动会触及验证主流程；本次**默认不改**，在文档注明为已知独立限制。
- 更新 `docs/technical/技术设计文档.md` §4.6.2 和 §14.1 已知限制第 8 条，去掉“目录签名无法取证书主体、只能按 SystemRoot 近似”的过时描述。

**测试**
- `SignatureVerifier` 对系统已知纯目录签名文件（如 `System32` 下 `Method == "catalog"` 的样本，运行时先探测可用样本）断言 `Subject` 非空且非占位符、微软主体 `IsMicrosoft == true`、`Publisher` 非空；不在 `SystemRoot` 的副本（拷到临时目录）也应 `IsMicrosoft == true` 且 `TrustMatcher` 命中 `"Microsoft Corporation"` 签名白名单（拷到临时目录后目录签名哈希仍匹配同一文件内容，可做真实 E2E 断言）。
- `WindowsServiceSource` 纯过滤函数：SystemRoot 外 `IsMicrosoft=true` 的目录签名项被排除；第三方目录签名项保留并带真实 `Publisher`。
- 伪造/自签名 `.cat` 或无效目录签名的文件不能因提取 Subject 被标成已验证（`catalog.IsValid == false` 时不采用 Subject）。

---

## 3. 第三梯队（体验与容错）

### P2-3 RunRegImport 透出真实错误并杀超时进程

**现状**：`BackupHistoryStore.RunRegImport`（`BackupHistoryStore.cs:366-392`）先同步 `ReadToEnd` 两个管道再等退出，既可能死锁又绕过 20 秒超时；忽略 `WaitForExit` 返回值、超时只返回 `-2` 不杀进程；stderr/异常全丢，用户只看到退出码 `-1/-2/-3`。

**修改方案**
- 引入内部结果记录 `RegImportRunResult(int ExitCode, bool TimedOut, string? Detail)`；保留原公开构造的 `Func<string, int>? importRunner`，非空时包装为该结果，另提供 `internal` 构造/工厂接收富结果委托供单测注入超时与 stderr。
- 默认 `RunRegImport`（可抽出内部静态进程执行方法，接收 `ProcessStartInfo` 工厂与超时毫秒数以便测试无害 sleeper 进程）：
  - `UseShellExecute = false`、重定向 stdout/stderr；启动后立即并发调用 `ReadToEndAsync()`，然后先 `WaitForExitAsync()` + `Task.WhenAny(..., Task.Delay(timeout))`（或 `WaitForExit(timeoutMs)` 配异步读流，避免先同步读阻塞）。
  - 超时：`process.Kill(entireProcessTree: true)`（try/catch 记录），再做有上限的 `WaitForExit(5000)` 确认退出，返回 `TimedOut = true`。
  - 退出后对两个读流任务做有上限等待（如 2 秒），失败详情优先取 stderr 尾部（无则 stdout 尾部），截断到合理长度（如 500 字符），避免超长输出撑爆弹窗。
  - 捕获启动异常返回 `ExitCode = -3` 及中文异常说明；`Process.Start` 返回 null 返回明确启动失败说明，不再裸数字。
- `Rollback` 文案映射：
  - 超时：`"reg import 超时（20 秒未完成），已终止导入进程，注册表可能处于部分导入状态，请检查后再试"`（若捕获到输出可附后）。
  - 非零退出：保留 `"reg import 失败（退出码 {exitCode}）"` 子串以兼容现有测试，追加 `Detail`（如 `：{Detail}`）。
  - 启动失败：`"无法启动 reg import：{Detail}"`。

**测试**：超时路径真实杀掉子进程（用短超时的 sleeper 进程验证进程不再存在，绝不调用真实 `reg.exe` 导入危险内容）；非零退出 stderr 出现在 `Rollback.Message` 且保留退出码；`importRunner` 旧测试全部通过。

### P2-4 备份维护文案 / 范围对齐

**现状**：设置页「备份维护」（`MainWindow.xaml:1463,1472,1475`）写“每次清理启动项之前都会先备份…控制这个目录的大小，不影响回滚”，但实际只清理 `%LocalAppData%\RubbishCleaner\registry-backups` 下符合 `orphan-*.reg` 命名且能 `Parse` 的孤儿注册表备份；启动项备份在 `backups` 目录（`RubbishCleaner-启动项备份-*.reg`），完全不在此功能范围。备份历史页（`MainWindow.xaml:1315`）的文案反而是对的。

**修改方案（只改文案对齐真实安全范围，不扩大删除范围）**
- `MainWindow.xaml` 备份维护卡：
  - 描述改为「按备份时间保留最新的 N 个**注册表孤儿备份**，更早的移入回收站（可还原，不直接删除）。」
  - 底部说明改为：「仅管理 `%LocalAppData%\RubbishCleaner\registry-backups` 中由「残留扫描」页注册表孤儿清理生成的 `orphan-*.reg`；不符合该命名的文件不会被动。启动项清理的备份保存在 `backups` 目录，请通过「打开备份目录」单独管理，不在此处清理。」
  - 「清理旧备份」ToolTip 与 `SettingsViewModel.ConfirmCleanOldBackups` 确认文案同步点名「注册表孤儿备份」。
- 顺带修正 `BackupHistoryStore.CleanOldBackups` 部分失败时 `KeptBackups` 返回 `allBackups.Count - removed`（当前恒写 `keepCount` 不准）。
- `XamlLayoutTests` 增加静态文案断言：卡片包含 `registry-backups` / 孤儿备份说明，且不再把该目录描述为启动项备份目录。

### P2-2 卸载失败文案中文化 + 预检查移出 UI 线程

**现状根因**
- `AppItemViewModel.Precheck` 懒加载 `UninstallPrechecker.Check(App)`（枚举进程与路径），被 XAML `IsBlocked`/`BlockReason` 绑定在 UI 线程触发；`UninstallSelectedAsync` 的分拣循环、`BuildConfirmMessage` 也在首个 `await` 前于 UI 线程访问它。
- `PreparationHandler`（`AppsViewModel.cs:460`）、扫描页 `PrepareUninstallHandler` / `InstalledAppsProvider` / `ResolveUninstallHandler`（`MainViewModel.cs:1136-1187`）都在 UI 线程同步跑（杀进程等待、扫计划任务 XML、调 `schtasks`），导致界面卡死。
- 失败文案直接拼 `{ex.Message}`（`UninstallExecutor.cs:89,94`、`MainViewModel.cs:1153,1204`、`AppsViewModel.cs:145`、`UninstallPreparationService.cs:98,192`），非中文系统下出现英文系统错误。

**修改方案**
1. **预检查后台化**
   - `AppItemViewModel` 构造函数支持可选传入预算好的 `UninstallPrecheck`（默认 `null` 保留旧测试构造方式）；`RefreshAsync` 在后台 `Task.Run` 中同时完成 `_enumerate()` 与各软件的 `UninstallPrechecker.Check(app)`（并行受限或顺序均可，避免一次性打满磁盘，建议顺序或 4 路并行），UI 线程只负责把结果填进 `Apps` 集合。
   - `UninstallSelectedAsync` 分拣前，对未预算 `Precheck` 的 `targets` 统一 `await Task.Run(...)` 补齐并缓存到 `AppItemViewModel`，后续分拣与 `BuildConfirmMessage(runnable, skipped, prechecks)` 全部读已缓存结果，不再在 UI 线程触发懒计算。
2. **准备与目标解析后台化**
   - `AppsViewModel`：`PreparationHandler(item.App)` 改为 `await Task.Run(() => PreparationHandler(item.App)).ConfigureAwait(true)`。
   - `MainViewModel.UninstallFromScanAsync`：`InstalledAppsProvider()` + `ResolveUninstallHandler(...)` 合并放进后台 `Task.Run`；`PrepareUninstallHandler(app)` 改为 `await Task.Run(...).ConfigureAwait(true)`。
   - `ConfirmHandler` / `NotifyHandler` / 弹窗与 `ObservableCollection` 更新仍留在 UI 线程。
3. **统一中文错误格式化**
   - Core 新增 `UninstallErrorFormatter`（如 `FormatException(Exception ex, string fallbackPrefix)`）：`Win32Exception` 按 `NativeErrorCode` 映射（`1223` UAC/用户取消、`2` 找不到指定文件、`3` 找不到指定路径、`5` 拒绝访问/权限不足、`740` 需要提升权限，及其他常见 ShellExecute 错误码）；未知 `Win32Exception` 返回 `{中文前缀}（系统错误码 {code}）` 不拼英文 `ex.Message`；普通异常返回 `{中文前缀}`（不把英文 `ex.Message` 放进主文案）。
   - 原始异常 `ex.ToString()` 只进 `Log.Warn`/`Log.Error` 供诊断。
   - 应用到 `UninstallExecutor`、`UninstallPreparationService` Issues、`MainViewModel` 两处 catch、`AppsViewModel` `UninstallCommand` `OnError`。保留现有已中文且无 `ex.Message` 的文案（如「没有可用的卸载命令」「卸载程序不存在：…」）不变。

**测试**：`UninstallErrorFormatter` 用构造的 `Win32Exception(1223/2/3/5/未知码)` 断言中文且不含系统英文消息；预检查/准备/目标解析注入记录 `Thread.CurrentThread.IsThreadPoolThread` 的委托，断言均在非 UI 线程执行且顺序（准备→执行→刷新）与弹窗 UI 线程不变；既有 `AppsBatchUninstallTests`、`AppsPreparationTests`、`ScanPageUninstallTests` 全通过。

### P3-2 导出与打开资源管理器解耦

**现状**：`MainViewModel.Export`（`:1315-1337`）和 `IntegrityViewModel.Export`（`:183-208`）写完桌面文件后在同一个 `try` 里调 `Process.Start("explorer.exe", $"/select,\"{path}\"")`；Explorer 启动失败会进 `catch` 报「导出失败」，与已写入的 `StatusText = 报告已导出` 矛盾。`MainWindow.xaml:1067,1069` ToolTip 还明示“写到桌面并打开所在目录”。

**修改方案**
- 两处 `Export` 删除自动 `explorer.exe /select` 调用；写文件、`StatusText`、`ErrorText` 只反映导出本身成败。导出位置仍为桌面，不新增公共 `ICommand`（避开 `IntegrityViewModelTests` 的命令列表精确断言）。
- 抽出 `internal` 可测试方法（如 `ExportTo(string directory, ReportFormat format)` 或注入目录/写文件函数），生产 `Export` 传桌面目录，单测传临时目录验证：文件生成、`ErrorText` 为 null、`StatusText` 含真实路径。
- 同步修改 `MainWindow.xaml` 相关 ToolTip 为「导出为 CSV / HTML（保存到桌面）」及 `IntegrityViewModel` 中“弹保存框 / 打开资源管理器 / 对齐残留页导出”等过时注释。
- 用户显式点击的 `OpenContainingFolder`、`OpenBackupFolder`、`OpenLogFolder` 保持原样。

---

## 4. 待拍板决策（均给出推荐项）

### D1：超时（`Started=true, Completed=false`）是否完全禁止卸载后联动残留扫描？
- **A（推荐）**：完全跳过联动扫描并丢弃本次快照。原因：超时只代表我们放弃等待，卸载器可能仍在删文件、改注册表；此时扫描既会把正在被删的文件误报成残留，又可能给出目录清理项。汇总里明确提示「卸载程序可能仍在运行，请在确认其结束后再手动扫描残留」。
- B：只按字面卡 `!Started`，超时仍做扫描，但安装目录项强制标不可清理。风险是 AppData 同名目录仍可能在被卸载器读写。

### D2：进程已结束，但目标软件仍在新鲜 `InstalledApps` 里时，联动结果怎么处理？
- **A（推荐）**：整份联动残留结果不推送到残留页（安装目录、目录内剩余文件、按名字匹配的 AppData 目录都不推），汇总/状态提示「卸载程序已结束，但「X」仍在已安装软件列表中，可能未完成卸载或需重启后生效；未生成联动清理清单」。原因：既然软件还装着，同名 AppData 目录极可能就是它在用的配置，推出来也不安全。
- B：只屏蔽安装目录和 `RemainingFiles`，仍推送未被认领的 AppData 同名目录。

### D3：P0-1 的「InstalledApps 认领过滤」是否包含清理前的二次复核？
- **A（推荐，已写入方案）**：包含「扫描产出过滤 + 用户点清理时后台重新枚举 InstalledApps/ClaimPaths 再过滤一次」两道防线。覆盖「扫描后用户又装回软件」的窗口期。
- B：只做扫描产出过滤，不做点击清理时二次复核（实现略少，但防护窗口存在）。

### D4：交付与版本号
- **A（推荐）**：本次只完成代码、测试与文档/开发日志，不改 `0.9.9` 版本号、不打包发布、不自动 git commit；由你验收后再决定是否作为 `0.9.10` 发布。
- B：直接把 App 版本改为 `0.9.10` 并写 release notes（仍不 commit / 不发布）。

---

## 5. 实施顺序与验收计划

1. **第一梯队**：P0-1 → P3-1。
   - 验证：`dotnet test tests/RubbishCleaner.Core.Tests` 与 `tests/RubbishCleaner.App.Tests` 中相关测试类全绿；全量 App + Core 测试回归。
   - 手动/UI 验证（需要弹真实窗口的部分）：确认弹窗绑定主窗口 Owner（主窗口最小化/失焦行为正常）；模拟 `Started=false`（UAC 取消或不存在卸载器路径）确认不出现联动残留提示和「卸载完成」文案。
2. **第二梯队**：P1-1 → P1-2 → P2-1。
   - 验证：新增快照刷新、热重载、目录签名 Subject/拷贝到非 SystemRoot 后 `IsMicrosoft` 与签名白名单命中测试；跑全量测试；实测一次扫描确认进程状态与更新后的特征库即时生效。
3. **第三梯队**：P2-3 → P2-4 → P2-2 → P3-2。
   - 验证：超时杀进程测试（不碰真实注册表）、XAML 文案测试、线程后台化断言、中文错误格式化测试、导出临时目录测试；跑 `dotnet test RubbishCleaner.sln` 全量回归。
4. **收尾**：按仓库惯例补 `work-logs/2026-12-30-...日志.md`（记录根因、改动与验证证据），技术设计文档同步 P2-1 变化；汇报逐项结果与未做的实机/沙盒项。未经你明确要求不执行 `git commit` / `git push`。
