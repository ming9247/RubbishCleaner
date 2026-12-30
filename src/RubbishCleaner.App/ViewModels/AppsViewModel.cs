using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.Common.Logging;
using RubbishCleaner.Core.Leftover;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.ViewModels;

/// <summary>单个已安装软件的展示项。</summary>
public sealed class AppItemViewModel
{
    public AppItemViewModel(InstalledApp app, UninstallPrecheck? precheck = null)
    {
        App = app;
        _precheck = precheck;
    }

    public InstalledApp App { get; }

    public string DisplayName => App.DisplayName;

    public string? DisplayVersion => App.DisplayVersion;

    public string VersionText => string.IsNullOrWhiteSpace(App.DisplayVersion) ? "—" : App.DisplayVersion!;

    public string Publisher => App.Publisher ?? "（未知发行商）";

    public string ScopeText => App.Scope == AppScope.Machine ? "所有用户" : "当前用户";

    public string ArchText => App.Is32Bit ? "32 位" : "64 位";

    public string SizeText => App.EstimatedSizeKb > 0
        ? App.EstimatedSizeKb >= 1024
            ? $"{App.EstimatedSizeKb / 1024.0:F1} MB"
            : $"{App.EstimatedSizeKb} KB"
        : "—";

    /// <summary>注册表文本被污染的条目标记，提示用户"名字可能不完整"。</summary>
    public bool HasCorruptedText => App.HasCorruptedText;

    public string KindText => App.IsMsi ? "MSI" : "EXE";

    /// <summary>卸载前检查结果（生产路径在后台预计算；直接构造未传值时惰性求值）。</summary>
    private UninstallPrecheck? _precheck;

    public UninstallPrecheck Precheck => _precheck ??= UninstallPrechecker.Check(App);

    internal bool HasPrecheck => _precheck is not null;

    internal void SetPrecheck(UninstallPrecheck precheck) => _precheck = precheck;

    /// <summary>是否允许执行卸载（预检查通过）。</summary>
    public bool CanUninstall => App.CanUninstall && Precheck.CanProceed;

    public bool CanUninstallSilently => App.CanUninstallSilently;

    /// <summary>不能卸载的原因（用于列表提示与工具提示）。</summary>
    public string? BlockReason => Precheck.BlockReason;

    public bool IsBlocked => Precheck.BlockReason is not null;

    /// <summary>卸载前的警告（如进程正在运行、注册表文本异常）。</summary>
    public string WarningText => Precheck.Warnings is { Count: > 0 }
        ? string.Join("；", Precheck.Warnings)
        : string.Empty;

    public bool HasWarning => Precheck.Warnings is { Count: > 0 };

    /// <summary>卸载命令预览，让用户在执行前能看到到底会跑什么。</summary>
    public string UninstallCommandText => App.UninstallCommand ?? "（无）";
}

/// <summary>
/// 软件管理视图模型（v0.2）。
///
/// 与"启动项"页分开：两者关注点不同——
/// 启动项页回答"什么在开机时偷偷跑"，软件页回答"我装了什么、怎么卸掉"。
/// </summary>
public sealed class AppsViewModel : ObservableObject
{
    private readonly UninstallExecutor _executor = new();

    /// <summary>枚举已安装软件（可注入：测试不读真实注册表）。</summary>
    private readonly Func<InstalledAppsResult> _enumerate;

    /// <summary>执行卸载命令（可注入：测试绝不真启动卸载程序）。</summary>
    private readonly Func<string?, UninstallOutcome> _execute;

    /// <summary>
    /// "卸载 ↔ 残留扫描"的协调者（v0.3.1）。
    ///
    /// 由 <see cref="MainViewModel"/> 在组装时注入；为 null 时整条联动链路静默关闭，
    /// 这样 v0.2 的卸载流程不会因为 v0.3.1 的任何问题而回归。
    /// </summary>
    private IUninstallResidueCoordinator? _residueCoordinator;

    /// <summary>注入协调者。返回自身以便链式调用。</summary>
    public AppsViewModel UseResidueCoordinator(IUninstallResidueCoordinator coordinator)
    {
        _residueCoordinator = coordinator;
        return this;
    }

    /// <summary>
    /// 卸载完成后发现残留时触发。
    ///
    /// 上层（<c>MainViewModel</c>）订阅它来跳到残留页并展示清单。
    /// 用事件而不是直接引用残留页 ViewModel，是为了让两个页签互不知道对方存在。
    /// </summary>
    public event EventHandler<Core.Residue.UninstallResidueResult>? ResidueFound;

    private bool _isLoading;
    private string _statusText = "点击「刷新列表」读取已安装软件";
    private string _summaryText = string.Empty;
    private string? _errorText;
    private string _filterText = string.Empty;
    private bool _hasLoaded;
    private AppItemViewModel? _selected;

    public AppsViewModel()
        : this(() => new InstalledAppEnumerator().Enumerate(), null)
    {
    }

    /// <summary>
    /// 测试专用构造：枚举与执行都可注入。生产路径请用无参构造。
    /// </summary>
    internal AppsViewModel(
        Func<InstalledAppsResult> enumerate,
        Func<string?, UninstallOutcome>? execute = null)
    {
        _enumerate = enumerate;
        _execute = execute ?? (command => _executor.Execute(command));

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsLoading)
        {
            OnError = ex =>
            {
                Log.Error("读取已安装软件失败", ex);
                ErrorText = $"读取失败：{ex.Message}";
                IsLoading = false;
            },
        };

        UninstallCommand = new AsyncRelayCommand(
            UninstallSelectedAsync,
            () => !IsLoading && EffectiveTargets().Any(i => i.App.CanUninstall))
        {
            OnError = ex =>
            {
                Log.Error("卸载失败", ex);
                ErrorText = UninstallErrorFormatter.FormatException(ex, "卸载失败");
            },
        };

        PruneCommand = new RelayCommand(() => FilterText = string.Empty);
    }

    /// <summary>确认对话框（可注入以便测试）。</summary>
    public Func<string, string, bool> ConfirmHandler { get; set; } =
        (title, message) => DialogOwner.ShowMessageBox(
            message, title, System.Windows.MessageBoxButton.OKCancel,
            System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.Cancel)
            == System.Windows.MessageBoxResult.OK;

    /// <summary>结果提示（可注入以便测试）。</summary>
    public Action<string, string> NotifyHandler { get; set; } =
        (title, message) => DialogOwner.ShowMessageBox(
            message, title, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);

    /// <summary>
    /// 卸载前准备动作：结束相关进程、禁用相关计划任务（v0.9.8）。
    ///
    /// 可注入以便测试；默认 null 表示"不做准备"，保持老行为。
    /// 生产路径由 <see cref="MainViewModel"/> 在组装时设置为真实的
    /// <c>UninstallPreparationService</c>。360 这类有守护进程/自保护的产品，
    /// 不先结束进程就调用自带卸载器往往会失败或留下孤儿项。
    /// </summary>
    public Func<InstalledApp, UninstallPreparationResult>? PreparationHandler { get; set; }

    /// <summary>卸载前预检查委托（可注入以便测试线程与顺序；默认走真实检查）。</summary>
    public Func<InstalledApp, UninstallPrecheck> PrecheckHandler { get; set; } = UninstallPrechecker.Check;

    public ObservableCollection<AppItemViewModel> Apps { get; } = [];

    public ObservableCollection<AppItemViewModel> FilteredApps { get; } = [];

    public ICommand RefreshCommand { get; }

    public ICommand UninstallCommand { get; }

    /// <summary>清空搜索框。</summary>
    public ICommand PruneCommand { get; }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool HasLoaded
    {
        get => _hasLoaded;
        private set
        {
            if (SetProperty(ref _hasLoaded, value))
            {
                OnPropertyChanged(nameof(ShowFilterEmpty));
            }
        }
    }

    /// <summary>是否输入了搜索关键词（控制「清空」按钮是否显示）。</summary>
    public bool HasFilter => !string.IsNullOrWhiteSpace(FilterText);

    /// <summary>列表里有软件，但搜索没有命中（v0.9.9）。</summary>
    public bool ShowFilterEmpty => Apps.Count > 0 && FilteredApps.Count == 0;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
            {
                OnPropertyChanged(nameof(HasFilter));
                ApplyFilter();
            }
        }
    }

    /// <summary>多选集合（v0.9.3）。由视图层在 SelectionChanged 时通过 <see cref="SetSelection"/> 写入。</summary>
    private readonly List<AppItemViewModel> _selectedApps = [];

    /// <summary>当前选中的软件（可能为空；多选时为多个）。</summary>
    public IReadOnlyList<AppItemViewModel> SelectedApps => _selectedApps;

    /// <summary>是否有选中项。</summary>
    public bool HasSelection => _selectedApps.Count > 0;

    /// <summary>
    /// 卸载按钮文案：单选保持原标题，多选显示个数，让用户点之前就知道会卸几个。
    /// </summary>
    public string UninstallButtonText => _selectedApps.Count > 1
        ? $"卸载选中的 {_selectedApps.Count} 个软件"
        : "卸载选中的软件";

    /// <summary>
    /// 同步 ListBox 的选中项。WPF 的 <c>ListBox.SelectedItems</c> 不是依赖属性、无法直接绑定，
    /// 所以在 code-behind 的 SelectionChanged 里转交过来。
    /// </summary>
    public void SetSelection(IEnumerable<AppItemViewModel> items)
    {
        _selectedApps.Clear();
        _selectedApps.AddRange(items.Where(static i => i is not null));
        OnPropertyChanged(nameof(SelectedApps));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(UninstallButtonText));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>实际要处理的条目：优先多选集合；没有多选时回落到 <see cref="Selected"/>（双击路径）。</summary>
    private List<AppItemViewModel> EffectiveTargets()
        => _selectedApps.Count > 0
            ? [.. _selectedApps]
            : Selected is null ? [] : [Selected];

    /// <summary>
    /// 按名字在当前筛选结果里找最像的一条（v0.9.9 跨页跳转用）。
    /// 先比归一化后的全等，再比包含关系——与残留判定用同一套归一化，不会因为空格/括号对不上。
    /// </summary>
    public AppItemViewModel? FindBestMatch(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var target = SoftwareNameNormalizer.Normalize(name);
        if (target.Length == 0)
        {
            return null;
        }

        foreach (var app in FilteredApps)
        {
            if (SoftwareNameNormalizer.Normalize(app.DisplayName) == target)
            {
                return app;
            }
        }

        foreach (var app in FilteredApps)
        {
            var candidate = SoftwareNameNormalizer.Normalize(app.DisplayName);
            if (candidate.Length >= 2
                && (candidate.Contains(target, StringComparison.Ordinal)
                    || target.Contains(candidate, StringComparison.Ordinal)))
            {
                return app;
            }
        }

        return null;
    }

    public AppItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>读取已安装软件列表。</summary>
    public async Task RefreshAsync()
    {
        IsLoading = true;
        ErrorText = null;
        StatusText = "正在读取已安装软件…";

        try
        {
            var precheckHandler = PrecheckHandler;
            var (result, prechecks) = await Task.Run(() =>
            {
                var enumerated = _enumerate();
                var checks = enumerated.Apps.Select(app => precheckHandler(app)).ToList();
                return (enumerated, checks);
            }).ConfigureAwait(true);

            // v0.9.9：刷新会换掉整批 AppItemViewModel，旧的选择引用必须一起清掉——
            // 否则「卸载选中的 N 个软件」会对着一批已不在列表里的旧对象生效。
            SetSelection([]);
            Selected = null;

            Apps.Clear();
            for (var i = 0; i < result.Apps.Count; i++)
            {
                Apps.Add(new AppItemViewModel(result.Apps[i], prechecks[i]));
            }

            ApplyFilter();
            HasLoaded = true;

            var corrupted = result.Apps.Count(a => a.HasCorruptedText);
            SummaryText = $"共 {result.Apps.Count} 个软件"
                          + (result.FilteredOut > 0 ? $"（已过滤 {result.FilteredOut} 个系统组件/无卸载命令项）" : string.Empty)
                          + (corrupted > 0 ? $" · {corrupted} 个条目注册表文本异常" : string.Empty);

            StatusText = result.HasError
                ? "读取完成，但部分注册表位置不可访问"
                : "读取完成";

            if (result.HasError)
            {
                ErrorText = result.Error;
            }

            Log.Info($"已安装软件：{result.Apps.Count} 个（原始 {result.TotalRawEntries}）");
        }
        finally
        {
            IsLoading = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// 卸载选中的软件（支持多选，v0.9.3）。
    ///
    /// <para><b>顺序执行，不并发</b>：卸载程序多半带界面且会弹 UAC，同时启动多个会互相打架。
    /// 所以严格「启动 → 等它结束 → 再启动下一个」，并且每步都在状态栏标出第几个。</para>
    ///
    /// <para><b>单个坏条目不能拖垮整批</b>：没有卸载命令、预检查不通过的条目不执行，
    /// 但在确认框与最终汇总里都会点名说明，其余软件照常卸载。</para>
    ///
    /// <para><b>不代劳的部分</b>：卸载程序本身由软件的安装器负责，
    /// 我们只负责"确认 → 启动 → 等待 → 提示结果"，不做任何强制删除。</para>
    /// </summary>
    internal async Task UninstallSelectedAsync()
    {
        var targets = EffectiveTargets();
        if (targets.Count == 0)
        {
            return;
        }

        // 未经过 RefreshAsync 预算的条目在后台补齐预检查，避免分拣与确认框在 UI 线程枚举进程。
        var missingPrechecks = targets.Where(t => t.App.CanUninstall && !t.HasPrecheck).ToList();
        if (missingPrechecks.Count > 0)
        {
            var precheckHandler = PrecheckHandler;
            await Task.Run(() =>
            {
                foreach (var item in missingPrechecks)
                {
                    item.SetPrecheck(precheckHandler(item.App));
                }
            }).ConfigureAwait(true);
        }

        // 1) 先分拣：不能卸 / 预检查不通过的跳过，但把原因带到确认框与汇总里。
        var runnable = new List<AppItemViewModel>();
        var skipped = new List<string>();
        foreach (var item in targets)
        {
            if (!item.App.CanUninstall)
            {
                skipped.Add($"{item.DisplayName}：没有可用的卸载命令");
                continue;
            }

            var precheck = item.Precheck;
            if (!precheck.CanProceed)
            {
                Log.Warn($"跳过卸载 {item.DisplayName}：{precheck.BlockReason}");
                skipped.Add($"{item.DisplayName}：{precheck.BlockReason}");
                continue;
            }

            runnable.Add(item);
        }

        if (runnable.Count == 0)
        {
            StatusText = "没有可以卸载的软件";
            NotifyHandler("无法卸载", string.Join(Environment.NewLine, skipped));
            return;
        }

        // 2) 只确认一次：把这一批真正会执行的命令全部列出来，避免"盲盒式"批量操作。
        if (!ConfirmHandler("确认卸载", BuildConfirmMessage(runnable, skipped)))
        {
            StatusText = "已取消卸载";
            return;
        }

        // 3) 逐个执行：必须等上一个卸载程序结束后再启动下一个。
        var completed = new List<string>();
        var failed = new List<string>();
        var preparationNotes = new List<string>();
        var residueNotes = new List<string>();
        for (var index = 0; index < runnable.Count; index++)
        {
            var item = runnable[index];
            var progress = runnable.Count > 1 ? $"（第 {index + 1}/{runnable.Count} 个）" : string.Empty;

            // 卸载前快照：记录"卸载前磁盘上有什么"，卸载后才有对比的基准。
            // 快照失败不阻塞卸载——用户的目的是卸掉软件，不是留下快照。
            var captured = false;
            try
            {
                captured = _residueCoordinator?.CaptureBefore(item.App) ?? false;
            }
            catch (Exception ex)
            {
                Log.Warn($"卸载前快照失败（不影响卸载）：{ex.Message}");
            }

            // 卸载前准备：先结束相关进程、禁用相关计划任务（v0.9.8）。
            // 360 这类产品有守护进程与自保护，不先处理，自带卸载器往往卸不干净甚至启动即失败。
            // 准备本身失败不阻塞卸载——用户的目的是卸软件，把问题记进汇总即可。
            UninstallPreparationResult? preparation = null;
            var preparationHandler = PreparationHandler;
            if (preparationHandler is not null)
            {
                try
                {
                    preparation = await Task.Run(() => preparationHandler(item.App)).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    Log.Warn($"卸载前准备失败（不影响卸载）：{ex.Message}");
                }
            }

            var preparationSuffix = preparation is { Any: true }
                ? $"（{preparation.SummaryText}）"
                : string.Empty;
            StatusText = (captured
                    ? $"已记录「{item.DisplayName}」的卸载前状态{progress}，正在等待卸载程序结束…"
                    : $"正在等待「{item.DisplayName}」的卸载程序结束{progress}…")
                + preparationSuffix;

            var outcome = await Task.Run(() => _execute(item.App.UninstallCommand)).ConfigureAwait(true);

            Log.Info($"卸载 {item.DisplayName}：Started={outcome.Started} Completed={outcome.Completed} Exit={outcome.ExitCode} {outcome.Message}");

            if (preparation is not null)
            {
                if (preparation.Any)
                {
                    preparationNotes.Add($"{item.DisplayName}：{preparation.SummaryText}");
                }
                if (preparation.Issues is { Count: > 0 })
                {
                    foreach (var issue in preparation.Issues)
                    {
                        preparationNotes.Add($"{item.DisplayName}：{issue}");
                    }
                }
            }

            if (outcome.Completed)
            {
                completed.Add(item.DisplayName);
            }
            else
            {
                failed.Add($"{item.DisplayName}：{outcome.Message}");
            }

            // 残留联动只在卸载进程已结束时才允许；未启动/超时都直接丢弃本次快照。
            var residueNote = await ReportResidueAsync(item.App, outcome).ConfigureAwait(true);
            if (residueNote is not null)
            {
                residueNotes.Add(residueNote);
            }
        }

        // 4) 收尾：列表刷新一次（卸载后软件可能已消失），再给一条汇总。
        await RefreshAsync();

        var summary = BuildSummary(completed, failed, skipped, runnable.Count, preparationNotes, residueNotes);
        StatusText = summary;
        NotifyHandler(runnable.Count == 1
                ? (failed.Count == 0 ? "卸载程序已结束" : "卸载未完成")
                : "批量卸载完成",
            summary);
    }

    /// <summary>确认框正文：列出每个待卸载软件及其真实命令，附带警告与被跳过的条目。</summary>
    private static string BuildConfirmMessage(
        IReadOnlyList<AppItemViewModel> runnable, IReadOnlyList<string> skipped)
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(runnable.Count == 1
            ? $"即将启动「{runnable[0].DisplayName}」的卸载程序："
            : $"即将依次启动 {runnable.Count} 个软件的卸载程序（会等上一个结束后再启动下一个）：");
        builder.AppendLine();

        foreach (var item in runnable)
        {
            builder.AppendLine($"· {item.DisplayName}");
            builder.AppendLine($"  {item.UninstallCommandText}");
        }

        var withWarnings = runnable.Where(i => i.Precheck.Warnings is { Count: > 0 }).ToList();
        if (withWarnings.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("执行前请注意：");
            foreach (var item in withWarnings)
            {
                foreach (var warning in item.Precheck.Warnings!)
                {
                    builder.AppendLine($"· {item.DisplayName}：{warning}");
                }
            }
        }

        if (skipped.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("以下条目会被跳过（不影响其它软件继续卸载）：");
            foreach (var reason in skipped)
            {
                builder.AppendLine("· " + reason);
            }
        }

        builder.AppendLine();
        builder.AppendLine("执行前会先结束这些软件正在运行的相关进程，并禁用其相关计划任务（任务只禁用、不删除，之后可在「任务计划程序」里重新启用）——这一步是为了让自带卸载程序能正常完成。");
        builder.AppendLine("接下来由各软件自己的卸载程序接管，请按提示完成。本工具不会替你强制删除任何文件。");
        return builder.ToString();
    }

    /// <summary>结束汇总：成功几个、失败几个、跳过哪些（一次弹窗，不逐个打扰）。</summary>
    private static string BuildSummary(
        IReadOnlyList<string> completed,
        IReadOnlyList<string> failed,
        IReadOnlyList<string> skipped,
        int attempted,
        IReadOnlyList<string>? preparationNotes = null,
        IReadOnlyList<string>? residueNotes = null)
    {
        var builder = new System.Text.StringBuilder();
        if (attempted == 1)
        {
            builder.Append(failed.Count == 0 ? "卸载程序已结束" : "卸载未完成");
        }
        else
        {
            builder.Append($"批量卸载结束：成功 {completed.Count} 个，失败 {failed.Count} 个");
            if (completed.Count > 0)
            {
                builder.Append($"（{string.Join("、", completed)}）");
            }
        }

        if (failed.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("失败：");
            foreach (var item in failed)
            {
                builder.AppendLine("· " + item);
            }
        }

        if (skipped.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("已跳过：");
            foreach (var item in skipped)
            {
                builder.AppendLine("· " + item);
            }
        }

        if (preparationNotes is { Count: > 0 })
        {
            builder.AppendLine();
            builder.AppendLine("卸载前处理：");
            foreach (var note in preparationNotes)
            {
                builder.AppendLine("· " + note);
            }
        }

        if (residueNotes is { Count: > 0 })
        {
            builder.AppendLine();
            builder.AppendLine("残留联动说明：");
            foreach (var note in residueNotes)
            {
                builder.AppendLine("· " + note);
            }
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 卸载进程正常结束后扫一次残留；未启动或超时一律不扫描，避免误报“卸载完成”并放开安装目录。
    /// 返回需要写进卸载汇总的跳过说明（无则说明为 null）。
    ///
    /// 通过 <see cref="ResidueFound"/> 事件而不是直接操作残留页：
    /// 软件页不该知道残留页的存在（否则两个 ViewModel 互相持有，改一个坏一个）。
    /// </summary>
    internal async Task<string?> ReportResidueAsync(InstalledApp app, UninstallOutcome outcome)
    {
        if (_residueCoordinator is null)
        {
            return null;
        }

        if (!outcome.Started || !outcome.Completed)
        {
            try
            {
                _residueCoordinator.DiscardSnapshot(app);
            }
            catch (Exception ex)
            {
                Log.Warn($"丢弃卸载前快照失败：{ex.Message}");
            }

            return !outcome.Started
                ? $"{app.DisplayName}：卸载程序未启动，未进行残留联动扫描"
                : $"{app.DisplayName}：卸载程序尚未结束，可能仍在后台运行，已跳过残留联动扫描";
        }

        try
        {
            var result = await _residueCoordinator
                .ScanAfterAsync(app)
                .ConfigureAwait(true);

            if (result is { HasResidue: true })
            {
                Log.Info($"卸载 {app.DisplayName} 后发现残留：{result.RemainingFiles.Count} 个文件、{result.Directories.Count} 个目录");
                ResidueFound?.Invoke(this, result);
                return null;
            }

            return _residueCoordinator.LastSkipReason is { } reason
                ? $"{app.DisplayName}：{reason}"
                : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"卸载后残留扫描失败：{ex.Message}");
            return null;
        }
    }

    private void ApplyFilter()
    {
        FilteredApps.Clear();

        var keyword = FilterText.Trim();
        foreach (var app in Apps)
        {
            if (keyword.Length == 0
                || app.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || app.Publisher.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                FilteredApps.Add(app);
            }
        }

        OnPropertyChanged(nameof(ShowFilterEmpty));
    }
}
