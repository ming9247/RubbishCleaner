using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.Common.Diagnostics;
using RubbishCleaner.Common.Logging;
using RubbishCleaner.Core.Cleanup;
using RubbishCleaner.Core.Detection;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Trust;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.App.ViewModels;

/// <summary>主窗口六个页签的下标（与 MainWindow.xaml 里 TabItem 的先后顺序一一对应）。</summary>
public enum MainTab
{
    Startup = 0,
    Apps = 1,
    CleanupCenter = 2,
    Integrity = 3,
    BackupHistory = 4,
    Settings = 5,
}

/// <summary>「清理中心」内嵌两个子页的下标（与内部子 TabControl 的 TabItem 顺序一致）。</summary>
public enum CleanupSubTab
{
    DiskSpace = 0,
    Leftovers = 1,
}

/// <summary>主窗口视图模型。</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly StartupScanner _scanner;
    private readonly RubbishCleaner.Core.Cleanup.StartupCleaner _cleaner = new();
    private readonly UninstallTargetResolver _uninstallResolver = new();
    private readonly UninstallPreparationService _uninstallPreparation = new();
    private readonly UninstallExecutor _uninstallExecutor = new();
    private CancellationTokenSource? _cts;
    private readonly AppSettings _settings;

    private bool _isScanning;
    private string _statusText = "点击「开始扫描」检测开机自启动项";
    private string _stageText = string.Empty;
    private double _progress;
    private bool _hasScanned;
    private string? _errorText;
    private RiskLevel? _filterLevel;
    private bool _filterOrphanOnly;
    private SoftwareItemViewModel? _selected;
    private string _environmentReport = string.Empty;
    private string _durationText = string.Empty;
    private string _countsText = string.Empty;

    // v0.9.9：当前页签（绑定 MainTabs.SelectedIndex）与"卸载后发现残留"的待查看提示。
    private int _selectedTabIndex;
    private int _cleanupSubTabIndex;
    private string _pendingResidueName = string.Empty;
    private int _pendingResidueCount;
    private bool _suppressTabAutoLoad;

    /// <summary>
    /// 构造主视图模型。
    ///
    /// <para><paramref name="settings"/> 只在测试里传入：默认走
    /// <see cref="AppSettings.Load()"/>，也就是真实的 %ProgramData% 路径。测试若直接
    /// 用默认值，点一下"知道了"就会写进开发机的真实设置文件，还会把引导标记翻掉——
    /// 所以留这个口子让测试指向临时文件。</para>
    /// </summary>
    public MainViewModel(AppSettings? settings = null)
    {
        var trustTable = TrustTableLoader.Load();
        _scanner = StartupScanner.CreateDefault();
        _trustTableInfo = trustTable.Source;
        IsElevated = _scanner.IsElevated;
        EnvironmentReport = EnvironmentProbe.ToReport(EnvironmentProbe.Capture());

        // v0.8：设置实例只在这里 Load 一次，再交给设置页共用。两边各 Load 一份的话，
        // 设置页保存时会用自己那份旧快照把"引导已看过"的标记覆盖回去。
        _settings = settings ?? AppSettings.Load();
        Settings = new SettingsViewModel(settings: _settings);
        Settings.TrustTableChanged += (_, table) => TrustTableInfo = table.Source;
        DismissOnboardingCommand = new RelayCommand(DismissOnboarding);
        ResetOnboardingCommand = new RelayCommand(ResetOnboarding);

        // 默认用 MessageBox 做确认与提示；测试可替换为可控委托，避免弹窗阻塞。
        ConfirmHandler = ConfirmWithMessageBox;
        NotifyHandler = NotifyWithMessageBox;

        // v0.9.9：跨页联动。页签之间的相关条目互相可跳转：
        // 启动项 → 已安装软件 / 残留扫描；一致性报告 → 已安装软件；备份历史 / 设置 → 备份历史等。
        GoToTabCommand = new RelayCommand(GoToTab);
        OpenInstalledAppCommand = new RelayCommand(
            OpenInstalledApp,
            p => p is SoftwareItemViewModel or AppStateIssueItemViewModel or string);
        OpenLeftoverFromStartupCommand = new RelayCommand(
            OpenLeftoverFromStartup,
            p => p is SoftwareItemViewModel);
        ShowPendingResidueCommand = new RelayCommand(ShowPendingResidue);

        // v0.9.8：卸载链路上的四个可注入点。测试替换后绝不结束真实进程、不启动真实卸载器。
        ResolveUninstallHandler = (profile, apps) => _uninstallResolver.Resolve(profile, apps);
        PrepareUninstallHandler = app => _uninstallPreparation.Prepare(app);
        ExecuteUninstallHandler = command => _uninstallExecutor.Execute(command);
        InstalledAppsProvider = () => new InstalledAppEnumerator().Enumerate().Apps;

        // 两个页签共用同一套「结束进程 + 禁用计划任务」准备动作。
        Apps.PreparationHandler = app => PrepareUninstallHandler(app);

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsScanning)
        {
            OnError = ex =>
            {
                Log.Error("扫描失败", ex);
                ErrorText = $"扫描失败：{ex.Message}";
                IsScanning = false;
            },
        };

        CancelCommand = new RelayCommand(Cancel, () => IsScanning);
        RelaunchElevatedCommand = new RelayCommand(RelaunchElevated, () => !IsElevated);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        OpenContainingFolderCommand = new RelayCommand(OpenContainingFolder, p => p is SoftwareItemViewModel { ExecutablePath: not null });
        // v0.9.4：「需手动处理」一键打开对应的 Windows 管理界面 + 复制名字到剪贴板。
        OpenManualFixTargetCommand = new RelayCommand(OpenManualFixTarget, p => p is ManualFixItem);
        CopyManualFixTextCommand = new RelayCommand(CopyManualFixText, p => p is string s && s.Length > 0);
        // 启动项检测页：扫描到的软件直接调用自带的卸载程序（先结束进程/禁用任务）。
        UninstallFromScanCommand = new RelayCommand(
            UninstallFromScan,
            p => p is SoftwareItemViewModel && !IsScanning);
        ExportCsvCommand = new RelayCommand(ExportCsv, () => Profiles.Count > 0);
        ExportHtmlCommand = new RelayCommand(ExportHtml, () => Profiles.Count > 0);
        ShowAllCommand = new RelayCommand(() => ApplyFilter(null));
        ShowHighRiskCommand = new RelayCommand(() => ApplyFilter(RiskLevel.HighRisk));
        ShowSuspiciousCommand = new RelayCommand(() => ApplyFilter(RiskLevel.Suspicious));
        ShowNormalCommand = new RelayCommand(() => ApplyFilter(RiskLevel.Normal));
        ShowOrphanCommand = new RelayCommand(ApplyOrphanFilter, () => OrphanCount > 0);

        // 清理残留启动项：只对失效项生效，且需要用户二次确认。
        CleanOrphansCommand = new AsyncRelayCommand(CleanOrphansAsync, () => CanCleanOrphans)
        {
            OnError = ex =>
            {
                Log.Error("清理残留启动项失败", ex);
                ErrorText = $"清理失败：{ex.Message}";
            },
        };

        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder);
        SortCommand = new RelayCommand(SortBy);

        Sort.PropertyChanged += OnSortChanged;

        // 残留扫描复用「已安装软件」页的枚举器，并在扫描时取当前启动项扫描结果做交叉验证。
        Leftovers = new LeftoversViewModel(
            RubbishCleaner.Core.Leftover.LeftoverScanner.CreateDefault(),
            () => new RubbishCleaner.Core.Leftover.LeftoverCleaner(
                path =>
                {
                    var result = RubbishCleaner.Common.Win32.RecycleBin.MoveToRecycleBin(path);
                    return result.Success
                        ? RubbishCleaner.Core.Leftover.LeftoverDeleteOutcome.Ok(result.Message)
                        : RubbishCleaner.Core.Leftover.LeftoverDeleteOutcome.Fail(result.Message);
                }),
            () =>
            {
                // 复用「已安装软件」页已有的枚举结果，避免两次读注册表之间软件被卸载导致结论矛盾；
                // 但 ClaimPaths（含被过滤条目的路径证据）必须重新枚举才能拿到，
                // 所以这里总是走一次全新的 Enumerate()，代价约 100ms。
                var result = new RubbishCleaner.Core.Uninstall.InstalledAppEnumerator().Enumerate();

                // 若软件页已经加载过，用它的列表覆盖，保证两个页签看到同一批软件。
                if (Apps.Apps.Count > 0)
                {
                    return result with { Apps = Apps.Apps.Select(a => a.App).ToList() };
                }

                return result;
            },
            () => Profiles.Select(p => p.Profile).ToList());

        // v0.3.1：卸载前自动快照、卸载后自动定向扫描，结果送到残留页。
        // 软件页与残留页互不知道对方，全部经由这里中转。
        Apps.UseResidueCoordinator(new UninstallResidueCoordinator());
        Apps.ResidueFound += OnResidueFound;

        DiskCleanup = new DiskCleanupViewModel();
        Leftovers.ClaimIndexBuilder = (apps, extraClaims) =>
            RubbishCleaner.Core.DiskCleanup.Claims.InstalledAppClaimIndex.Build(apps, extraClaims);

        GoToDiskSpaceCommand = new RelayCommand(NavigateToDiskSpace);
        GoToLeftoversCommand = new RelayCommand(NavigateToLeftovers);
    }

    private void DismissOnboarding()
    {
        _settings.HasSeenOnboarding = true;
        SaveSettingsQuietly();
        OnPropertyChanged(nameof(IsOnboardingVisible));
    }

    private void ResetOnboarding()
    {
        _settings.HasSeenOnboarding = false;
        SaveSettingsQuietly();
        OnPropertyChanged(nameof(IsOnboardingVisible));
    }

    /// <summary>保存设置失败不阻断操作本身（例如 ProgramData 只读），记日志即可。</summary>
    private void SaveSettingsQuietly()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            Log.Warn($"设置保存失败：{ex.Message}");
        }
    }

    /// <summary>残留页是否需要提醒用户查看（用于切换页签时的角标/提示）。</summary>
    private bool _hasPendingResidueHint;

    /// <summary>是否有"卸载后发现残留"的待查看提示。</summary>
    public bool HasPendingResidueHint
    {
        get => _hasPendingResidueHint;
        private set => SetProperty(ref _hasPendingResidueHint, value);
    }

    /// <summary>「卸载后发现残留」提示条的主文案：带着软件名和条数，用户不用来回切页。</summary>
    public string PendingResidueText => string.IsNullOrWhiteSpace(_pendingResidueName)
        ? "卸载后发现了残留，已送到「清理中心 → 卸载残留」"
        : $"「{_pendingResidueName}」卸载后剩余 {_pendingResidueCount} 项待清理，已送到「清理中心 → 卸载残留」";

    /// <summary>
    /// 当前页签（绑定 <c>MainTabs.SelectedIndex</c>）。
    ///
    /// <para>v0.9.9 起所有跨页跳转都走这个属性：`GoToTabCommand` 与各上下文跳转命令都改它，
    /// 因而「切过去之后要不要自动刷新」这件事只有一处入口（<see cref="OnTabActivated"/>）。</para>
    /// </summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnTabActivated();
            }
        }
    }

    /// <summary>
    /// 页签激活后的副作用（v0.9.9）：切到残留扫描页即清掉"待查看残留"提示；
    /// 首次进入「已安装软件」/「备份历史」时自动读取一次数据（不用再手动点刷新）。
    /// 测试可置 false 避免触碰真实注册表与磁盘。
    /// </summary>
    public bool AutoLoadOnTabActivated { get; set; } = true;

    /// <summary>「清理中心」内嵌子页（0=磁盘空间，1=卸载残留），双向绑定子 TabControl。</summary>
    public int CleanupSubTabIndex
    {
        get => _cleanupSubTabIndex;
        set
        {
            if (SetProperty(ref _cleanupSubTabIndex, value))
            {
                OnTabActivated();
            }
        }
    }

    /// <summary>切到「清理中心 → 卸载残留」，保留残留列表、筛选与选中状态，不触发重扫。</summary>
    public void NavigateToLeftovers()
    {
        CleanupSubTabIndex = (int)CleanupSubTab.Leftovers;
        SelectedTabIndex = (int)MainTab.CleanupCenter;
        HasPendingResidueHint = false;
    }

    /// <summary>切到「清理中心 → 磁盘空间」，首次进入且从未扫描过时触发一次懒扫描。</summary>
    public void NavigateToDiskSpace()
    {
        CleanupSubTabIndex = (int)CleanupSubTab.DiskSpace;
        SelectedTabIndex = (int)MainTab.CleanupCenter;
    }

    public ICommand GoToDiskSpaceCommand { get; }

    public ICommand GoToLeftoversCommand { get; }

    /// <summary>跨页跳转：参数可以是 <see cref="MainTab"/>、它的下标（int）或名字（string）。</summary>
    public ICommand GoToTabCommand { get; }

    /// <summary>跨页跳转：到「已安装软件」页按名字搜索并选中该软件（也接受字符串名字）。</summary>
    public ICommand OpenInstalledAppCommand { get; }

    /// <summary>跨页跳转：从启动项行的残留项跳到「残留扫描」页并按名字筛选。</summary>
    public ICommand OpenLeftoverFromStartupCommand { get; }

    /// <summary>跨页跳转：查看卸载后送过去的那份残留清单（切到「残留扫描」页，并清掉提示）。</summary>
    public ICommand ShowPendingResidueCommand { get; }

    private void OnResidueFound(object? sender, RubbishCleaner.Core.Residue.UninstallResidueResult result)
    {
        // 必须在 UI 线程上操作 ObservableCollection；该事件由卸载命令的
        // async  continuation 抛出，理论上已在 UI 线程，但显式Dispatcher更稳。
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => ApplyResidueResult(result));
        }
        else
        {
            ApplyResidueResult(result);
        }
    }

    internal void ApplyResidueResult(RubbishCleaner.Core.Residue.UninstallResidueResult result)
    {
        Leftovers.ShowUninstallResidue(result);
        _pendingResidueName = result.SoftwareName;
        _pendingResidueCount = Leftovers.TotalCount;
        OnPropertyChanged(nameof(PendingResidueText));
        HasPendingResidueHint = true;
        Log.Info($"已把「{result.SoftwareName}」的卸载残留送到清理中心的卸载残留子页");
    }

    // ───────── v0.9.9：跨页跳转 ─────────

    /// <summary>把「跨页跳转」的参数解析为页签下标；认不出就保持不动。</summary>
    private void GoToTab(object? parameter)
    {
        if (parameter is string rawText)
        {
            if (rawText.Equals("Leftovers", StringComparison.OrdinalIgnoreCase))
            {
                NavigateToLeftovers();
                return;
            }
            if (rawText.Equals("CleanupCenter", StringComparison.OrdinalIgnoreCase)
                || rawText.Equals("DiskSpace", StringComparison.OrdinalIgnoreCase)
                || rawText.Equals("DiskCleanup", StringComparison.OrdinalIgnoreCase))
            {
                NavigateToDiskSpace();
                return;
            }
        }

        int? target = parameter switch
        {
            MainTab tab => (int)tab,
            int index => index,
            string text when Enum.TryParse<MainTab>(text, ignoreCase: true, out var parsed) => (int)parsed,
            string text when int.TryParse(text, out var index) => index,
            _ => null,
        };

        if (target is >= 0 and <= (int)MainTab.Settings)
        {
            SelectedTabIndex = target.Value;
        }
    }

    private void OnTabActivated()
    {
        // 显式跳转（OpenInstalledAppAsync）自己负责 await 加载，这里不抢先 fire-and-forget，
        // 否则命令会在 RefreshAsync 还没完成时就 FindBestMatch → 永远匹配不到。
        if (_suppressTabAutoLoad)
        {
            return;
        }

        if (SelectedTabIndex == (int)MainTab.CleanupCenter)
        {
            if (CleanupSubTabIndex == (int)CleanupSubTab.Leftovers)
            {
                HasPendingResidueHint = false;
            }
            else if (CleanupSubTabIndex == (int)CleanupSubTab.DiskSpace
                     && AutoLoadOnTabActivated
                     && !DiskCleanup.HasScanned
                     && !DiskCleanup.IsBusy)
            {
                _ = DiskCleanup.ScanAsync();
            }
        }

        switch ((MainTab)SelectedTabIndex)
        {
            case MainTab.Apps when AutoLoadOnTabActivated && !Apps.HasLoaded:
                // 第一次切到「已安装软件」自动读一次列表——从前必须手动点「刷新列表」才知道要点。
                if (Apps.RefreshCommand.CanExecute(null))
                {
                    Apps.RefreshCommand.Execute(null);
                }

                break;

            case MainTab.BackupHistory when AutoLoadOnTabActivated
                                                && BackupHistory.Entries.Count == 0
                                                && !BackupHistory.IsBusy:
                if (BackupHistory.RefreshCommand.CanExecute(null))
                {
                    BackupHistory.RefreshCommand.Execute(null);
                }

                break;
        }
    }

    private void ShowPendingResidue()
    {
        NavigateToLeftovers();
    }

    private void OpenInstalledApp(object? parameter)
    {
        var name = parameter switch
        {
            SoftwareItemViewModel item => item.DisplayName,
            AppStateIssueItemViewModel issue => issue.DisplayName,
            string text => text,
            _ => null,
        };

        if (!string.IsNullOrWhiteSpace(name))
        {
            _ = OpenInstalledAppAsync(name);
        }
    }

    /// <summary>
    /// 到「已安装软件」页，按名字搜索并尽量选中第一条匹配的软件。
    /// 找不到也要切页并把搜索词留下，让用户自己看列表，而不是弹一句"找不到"。
    /// </summary>
    internal async Task OpenInstalledAppAsync(string name)
    {
        // 关掉 OnTabActivated 的自动加载：本方法要 await 完加载才能 FindBestMatch。
        _suppressTabAutoLoad = true;
        try
        {
            SelectedTabIndex = (int)MainTab.Apps;
        }
        finally
        {
            _suppressTabAutoLoad = false;
        }

        Apps.FilterText = name;

        if (AutoLoadOnTabActivated && !Apps.HasLoaded && !Apps.IsLoading && Apps.Apps.Count == 0)
        {
            try
            {
                await Apps.RefreshAsync();
            }
            catch (Exception ex)
            {
                Log.Warn($"跨页跳转读取已安装软件失败：{ex.Message}");
            }
        }

        var match = Apps.FindBestMatch(name);
        if (match is not null)
        {
            Apps.Selected = match;
            Apps.SetSelection([match]);
            StatusText = $"已切到「已安装软件」页，并按「{name}」定位到「{match.DisplayName}」";
        }
        else
        {
            StatusText = $"已切到「已安装软件」页并按「{name}」筛选，但没有找到匹配的软件（可能不在卸载注册表里）";
        }
    }

    private void OpenLeftoverFromStartup(object? parameter)
    {
        if (parameter is not SoftwareItemViewModel item)
        {
            return;
        }

        Leftovers.FilterText = item.DisplayName;
        NavigateToLeftovers();
        StatusText = $"已切到「清理中心 → 卸载残留」并按「{item.DisplayName}」筛选；如还没扫描，点左侧「扫描残留」。";
    }

    /// <summary>软件管理页的视图模型（v0.2）。</summary>
    public AppsViewModel Apps { get; } = new();

    /// <summary>
    /// 残留扫描页的视图模型（v0.3）。
    ///
    /// 三条数据依赖都从这里注入，而不是让 LeftoversViewModel 自己去读：
    /// <list type="bullet">
    /// <item>已安装软件列表 —— 与「已安装软件」页共享同一份读取逻辑；</item>
    /// <item>上一次启动项扫描结果 —— 用于"失效启动项 → 残留目录"的交叉验证。</item>
    /// </list>
    /// 这样两个页签看到的是<b>同一份事实</b>，不会出现"软件页说还装着、残留页说已被卸载"的自相矛盾。
    /// </summary>
    public LeftoversViewModel Leftovers { get; }

    /// <summary>「清理中心 → 磁盘空间」子页视图模型（分组勾选、分账确认与执行）。</summary>
    public DiskCleanupViewModel DiskCleanup { get; }

    /// <summary>
    /// 系统一致性报告页的视图模型（v0.5）。
    ///
    /// 最小接线：只在这里暴露，扫描器走 IntegrityViewModel 自己的可选注入默认实现。
    /// <b>v0.5 的产物是只读报告，永不自动清理</b>——这里同样只读暴露，不做任何二次包装。
    /// </summary>
    public IntegrityViewModel Integrity { get; } = new();

    /// <summary>
    /// 备份历史页的视图模型（v0.6）。
    ///
    /// 最小接线同 <see cref="Integrity"/>。这一页唯一的写操作是「回滚」（reg import
    /// 把删除前的键原样写回），由 BackupHistoryViewModel 的二次确认 + Store 的
    /// 三层防线保护；本类不做任何二次包装。
    /// </summary>
    public BackupHistoryViewModel BackupHistory { get; } = new();

    /// <summary>
    /// 设置页的视图模型（v0.7）：联网开关（默认关）、特征库在线更新、备份保留数量。
    ///
    /// 最小接线同 <see cref="BackupHistory"/>：设置加载/保存在 AppSettings，
    /// 更新逻辑在 TrustTableUpdater，清理逻辑在 IBackupHistoryStore——本类不做二次包装。
    /// </summary>
    public SettingsViewModel Settings { get; }

    public ObservableCollection<SoftwareItemViewModel> Profiles { get; } = [];

    public ObservableCollection<SoftwareItemViewModel> FilteredProfiles { get; } = [];

    /// <summary>排序状态；表头点击后由此驱动重排。</summary>
    public SortState Sort { get; } = new();

    /// <summary>
    /// 标题栏显示的版本号（v0.8）：直接读程序集版本，不再手写字面量。
    ///
    /// <para>v0.8 之前标题栏硬编码着 <c>v0.6.0</c>，发布到 0.7 之后就成了假信息。
    /// 现在从 <see cref="RubbishCleaner.App.App"/> 所在程序集的
    /// <c>AssemblyName.Version</c> 读取（三段式 0.8.0），与 csproj 的
    /// &lt;Version&gt; 同源——版本号只有一处真相。</para>
    /// </summary>
    public string VersionText => $"v{typeof(RubbishCleaner.App.App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"}";

    /// <summary>
    /// 首次运行引导是否显示（v0.8）。
    ///
    /// <para>只在 <see cref="AppSettings.HasSeenOnboarding"/> 为 false 时显示一次。
    /// 用覆盖层（主 Grid 的最后一层）而不是独立窗口：<c>ShutdownMode</c> 是 WPF 默认的
    /// OnLastWindowClose，多开一个窗口就要自己管生命周期，覆盖层不会引入这个风险。</para>
    /// </summary>
    public bool IsOnboardingVisible => !_settings.HasSeenOnboarding;

    /// <summary>引导的正文步骤，绑定到覆盖层里的列表。</summary>
    public IReadOnlyList<OnboardingStep> OnboardingSteps => OnboardingContent.Steps;

    /// <summary>关闭引导，并记住"已经看过"。</summary>
    public ICommand DismissOnboardingCommand { get; }

    /// <summary>「重新查看引导」：把标记改回未看过并保存，方便老用户回看。</summary>
    public ICommand ResetOnboardingCommand { get; }

    public ICommand ScanCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand RelaunchElevatedCommand { get; }

    public ICommand OpenLogFolderCommand { get; }

    public ICommand OpenContainingFolderCommand { get; }

    /// <summary>「需手动处理」→ 打开 services.msc / taskschd.msc / 资源管理器并选中快捷方式。</summary>
    public ICommand OpenManualFixTargetCommand { get; }

    /// <summary>复制任意文本到剪贴板（目前用于复制服务名 / 任务名 / 命令）。</summary>
    public ICommand CopyManualFixTextCommand { get; }

    /// <summary>启动项检测页「卸载此软件」：调用扫描结果中软件自带的卸载程序。</summary>
    public ICommand UninstallFromScanCommand { get; }

    // ---------------- v0.9.8：扫描页卸载链路的可注入点 ----------------

    /// <summary>从启动项档案定位卸载目标（可执行命令）。</summary>
    public Func<SoftwareProfile, IReadOnlyList<InstalledApp>, UninstallDiscovery> ResolveUninstallHandler { get; set; }

    /// <summary>卸载前准备：结束相关进程 + 禁用相关计划任务。</summary>
    public Func<InstalledApp, UninstallPreparationResult> PrepareUninstallHandler { get; set; }

    /// <summary>执行卸载命令。</summary>
    public Func<string?, UninstallOutcome> ExecuteUninstallHandler { get; set; }

    /// <summary>读取当前已安装软件列表（用于把启动项匹配到注册表卸载项）。</summary>
    public Func<IReadOnlyList<InstalledApp>> InstalledAppsProvider { get; set; }

    /// <summary>卸载后是否自动重新扫描启动项；测试里关掉以免真实扫描拖慢用例。</summary>
    public bool RescanAfterUninstall { get; set; } = true;

    public ICommand ExportCsvCommand { get; }

    public ICommand ExportHtmlCommand { get; }

    public ICommand ShowAllCommand { get; }

    /// <summary>清理所有失效启动项（会先备份，再删除）。</summary>
    public ICommand CleanOrphansCommand { get; }

    /// <summary>打开备份目录。</summary>
    public ICommand OpenBackupFolderCommand { get; }

    public ICommand ShowHighRiskCommand { get; }

    public ICommand ShowSuspiciousCommand { get; }

    public ICommand ShowNormalCommand { get; }

    /// <summary>「仅看残留」筛选命令。</summary>
    public ICommand ShowOrphanCommand { get; }

    /// <summary>
    /// 失效启动项总数（含不可自动清理的类型，例如服务）。
    ///
    /// 注意与 <see cref="CleanableCount"/> 的区别：这个数字只用于"筛出并展示"，
    /// <b>不能</b>用来判断清理按钮是否可用——否则会出现"显示 4 条却点不了清理"的困惑（实测踩过）。
    /// </summary>
    public int OrphanCount => Profiles.Sum(p => p.OrphanCount);

    /// <summary>
    /// 可自动清理的残留条数（只统计 Run/RunOnce 且有注册表坐标的）。
    /// 服务与计划任务的残留会在列表里显示，但不计入这个数字，因为它们只能手动处理。
    /// </summary>
    public int CleanableCount => Profiles
        .SelectMany(p => p.Profile.StartupEntries)
        .Count(e => e.IsOrphan
                    && e.RegistryAnchor is not null
                    && e.Source is StartupSourceKind.RegistryRunHkcu
                        or StartupSourceKind.RegistryRunHklm
                        or StartupSourceKind.RegistryRunWow64);

    /// <summary>「筛选」按钮文案：只反映总数，因为它只负责筛出展示。</summary>
    public string OrphanFilterText => OrphanCount > 0 ? $"残留启动项（{OrphanCount}）" : "残留启动项";

    /// <summary>
    /// 「清理」按钮文案：把"总数"和"可清理数"都写出来，
    /// 这样残留全是服务类时会显示"清理残留启动项（可清理 0）"，
    /// 用户一眼就知道为什么点不动。
    /// </summary>
    public string CleanOrphansText
    {
        get
        {
            if (CleanableCount > 0)
            {
                return $"清理 {CleanableCount} 条";
            }

            // 有残留但都不能自动清理：直说"无可清理"，避免用户反复点击
            return OrphanCount > 0 ? "无需自动清理" : "清理残留启动项";
        }
    }

    /// <summary>清理按钮是否可用：只看可清理数，不看残留总数。</summary>
    public bool CanCleanOrphans => CleanableCount > 0 && !IsScanning;

    /// <summary>表头点击命令，参数为 <see cref="SortColumn"/>。</summary>
    public ICommand SortCommand { get; }

    /// <summary>确认对话框：返回 true 表示用户确认执行。可注入以便测试。</summary>
    public Func<string, string, bool> ConfirmHandler { get; set; }

    /// <summary>结果提示：可注入以便测试。</summary>
    public Action<string, string> NotifyHandler { get; set; }

    /// <summary>上次清理的备份文件路径（供 UI 提示"可还原"）。</summary>
    public string? LastBackupPath { get; private set; }

    /// <summary>备份目录：放在 LocalAppData 下，避免污染用户桌面。</summary>
    public static string BackupDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RubbishCleaner",
        "backups");

    public bool IsElevated { get; }

    private string _trustTableInfo;

    public string TrustTableInfo
    {
        get => _trustTableInfo;
        private set => SetProperty(ref _trustTableInfo, value);
    }

    // 表头文本。
    // 注意：不能写成 Content="{Binding XIndicator, StringFormat=等级 {0}}"——
    // ContentControl.Content 是 object 类型，Binding.StringFormat 只在目标属性为 string 时生效，
    // 结果会丢掉列名只剩箭头（实测踩过）。因此在这里直接拼好完整字符串。
    public string ScoreHeader => Compose("风险分", SortColumn.Score);

    public string LevelHeader => Compose("等级", SortColumn.Level);

    public string NameHeader => Compose("程序", SortColumn.Name);

    public string StartupHeader => Compose("启动方式", SortColumn.StartupSource);

    public string PublisherHeader => Compose("发行商 / 状态", SortColumn.Publisher);

    public string TrustHeader => Compose("特征库", SortColumn.Trust);

    private string Compose(string title, SortColumn column)
    {
        var indicator = Sort.IndicatorFor(column);
        return string.IsNullOrEmpty(indicator) ? title : $"{title} {indicator}";
    }

    public string EnvironmentReport
    {
        get => _environmentReport;
        private set => SetProperty(ref _environmentReport, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsNotScanning));
            }
        }
    }

    public bool IsNotScanning => !IsScanning;

    public bool HasScanned
    {
        get => _hasScanned;
        private set => SetProperty(ref _hasScanned, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string StageText
    {
        get => _stageText;
        private set => SetProperty(ref _stageText, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    public string CountsText
    {
        get => _countsText;
        private set => SetProperty(ref _countsText, value);
    }

    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    public SoftwareItemViewModel? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    public int HighRiskCount => Profiles.Count(p => p.Level == RiskLevel.HighRisk);

    public int SuspiciousCount => Profiles.Count(p => p.Level == RiskLevel.Suspicious);

    public int NormalCount => Profiles.Count(p => p.Level == RiskLevel.Normal);

    public async Task ScanAsync()
    {
        IsScanning = true;
        HasScanned = false;
        ErrorText = null;
        Profiles.Clear();
        FilteredProfiles.Clear();
        Selected = null;   // v0.9.9：旧的选择指向已被清掉的对象，必须先松开，否则细节区会指向一条不存在的行。
        StatusText = "正在扫描…";
        Progress = 0;
        _cts = new CancellationTokenSource();

        var progress = new Progress<ScanProgress>(p =>
        {
            Progress = p.Percent;
            StageText = string.IsNullOrWhiteSpace(p.Detail) ? p.Stage : $"{p.Stage}（{p.Detail}）";
        });

        try
        {
            var result = await _scanner.ScanAsync(progress, _cts.Token).ConfigureAwait(true);
            if (_scanner.LastTrustTable is { } scannedTable)
            {
                TrustTableInfo = scannedTable.Source;
            }

            foreach (var profile in result.Profiles)
            {
                Profiles.Add(new SoftwareItemViewModel(profile));
            }

            // v0.9.9：用 RebuildFilteredList 而不是 ApplyFilter —— 后者会把「仅看残留启动项」清掉。
            // 用户刚筛好残留再点一次扫描，不该把筛选条件默默重置成「全部」。
            RebuildFilteredList();
            HasScanned = true;

            DurationText = $"{result.Duration.TotalSeconds:F1}s";

            var orphanCount = Profiles.Sum(p => p.OrphanCount);
            CountsText = $"共 {result.Profiles.Count} 项 · 高风险 {result.HighRiskCount} · 疑似 {result.SuspiciousCount} · 正常 {result.NormalCount} · 启动点 {result.TotalStartupEntries}"
                         + (orphanCount > 0 ? $" · 残留 {orphanCount}" : string.Empty);

            StatusText = result.DegradedSources.Count > 0
                ? $"扫描完成，但有 {result.DegradedSources.Count} 个数据源不完整"
                : orphanCount > 0
                    ? $"扫描完成，发现 {orphanCount} 条失效启动项（可自动清理 {CleanableCount} 条）"
                    : "扫描完成";

            if (result.DegradedSources.Count > 0)
            {
                ErrorText = "部分数据源不可用：" + string.Join("；", result.DegradedSources.Select(s => $"{s.Kind.ToDisplayName()} - {s.Error}"));
            }

            OnPropertyChanged(nameof(HighRiskCount));
            OnPropertyChanged(nameof(SuspiciousCount));
            OnPropertyChanged(nameof(NormalCount));
            OnPropertyChanged(nameof(OrphanCount));
            OnPropertyChanged(nameof(CleanableCount));
            OnPropertyChanged(nameof(OrphanFilterText));
            OnPropertyChanged(nameof(CleanOrphansText));
            OnPropertyChanged(nameof(CanCleanOrphans));

            // RelayCommand 的 CanExecute 依赖 OrphanCount，扫描前它是 0（按钮禁用），
            // 扫描后必须强制重新求值，否则按钮会一直灰着（实测踩过）。
            CommandManager.InvalidateRequerySuggested();

            StageText = string.Empty;
            Log.Info($"扫描完成：{result.Profiles.Count} 项，残留 {orphanCount} 条，用时 {result.Duration.TotalMilliseconds:F0}ms");
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消扫描";
            StageText = string.Empty;
        }
        finally
        {
            IsScanning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Cancel()
    {
        _cts?.Cancel();
        StatusText = "正在停止…";
    }

    private void SortBy(object? parameter)
    {
        if (parameter is SortColumn column)
        {
            Sort.Toggle(column);
        }
        else if (parameter is string name && Enum.TryParse<SortColumn>(name, ignoreCase: true, out var parsed))
        {
            Sort.Toggle(parsed);
        }
    }

    private void OnSortChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ScoreHeader));
        OnPropertyChanged(nameof(LevelHeader));
        OnPropertyChanged(nameof(NameHeader));
        OnPropertyChanged(nameof(StartupHeader));
        OnPropertyChanged(nameof(PublisherHeader));
        OnPropertyChanged(nameof(TrustHeader));

        // 只重排当前可见列表，不改变底层 Profiles 的顺序（避免过滤切换时顺序丢失）
        ApplySorting();
    }

    public bool IsFilterAllActive => _filterLevel is null && !_filterOrphanOnly;
    public bool IsFilterHighRiskActive => !_filterOrphanOnly && _filterLevel == RiskLevel.HighRisk;
    public bool IsFilterSuspiciousActive => !_filterOrphanOnly && _filterLevel == RiskLevel.Suspicious;
    public bool IsFilterNormalActive => !_filterOrphanOnly && _filterLevel == RiskLevel.Normal;
    public bool IsOrphanFilterActive => _filterOrphanOnly;

    private void NotifyFilterStateChanged()
    {
        OnPropertyChanged(nameof(IsFilterAllActive));
        OnPropertyChanged(nameof(IsFilterHighRiskActive));
        OnPropertyChanged(nameof(IsFilterSuspiciousActive));
        OnPropertyChanged(nameof(IsFilterNormalActive));
        OnPropertyChanged(nameof(IsOrphanFilterActive));
    }

    private void ApplyFilter(RiskLevel? level)
    {
        _filterLevel = level;
        _filterOrphanOnly = false;
        NotifyFilterStateChanged();
        RebuildFilteredList();

        StatusText = level is null
            ? "显示全部"
            : $"仅显示「{level.Value.ToDisplayName()}」";
    }

    /// <summary>只看启动项失效的残留记录。</summary>
    private void ApplyOrphanFilter()
    {
        _filterLevel = null;
        _filterOrphanOnly = true;
        NotifyFilterStateChanged();
        RebuildFilteredList();

        StatusText = OrphanCount == 0
            ? "没有发现失效的启动项"
            : CleanableCount == OrphanCount
                ? $"仅显示残留启动项（{OrphanCount} 条），全部可自动清理"
                : $"仅显示残留启动项（{OrphanCount} 条，其中 {CleanableCount} 条可自动清理，其余需手动处理）";
    }

    /// <summary>
    /// 清理所有失效启动项。
    ///
    /// 安全设计：<b>先备份，备份失败就不删</b>。
    /// 备份是一个可双击还原的 .reg 文件，放在 LocalAppData\RubbishCleaner\backups。
    /// </summary>
    private async Task CleanOrphansAsync()
    {
        var plan = _cleaner.BuildPlan(Profiles.Select(p => p.Profile));

        if (plan.IsEmpty)
        {
            NotifyHandler("没有可清理的项",
                plan.Skipped.Count > 0
                    ? "发现失效启动项，但不属于可自动清理的类型：\n\n"
                      + string.Join('\n', plan.Skipped.Select(s => $"· {s.EntryName}：{s.Reason}"))
                    : "当前没有失效的启动项。");
            return;
        }

        // 二次确认：把"要删什么"逐条摆出来，而不是只给一个总数。
        var detail = string.Join('\n', plan.Targets.Select(t => $"· {t.Anchor.FullPath}"));
        var message =
            $"即将删除以下 {plan.Count} 条失效启动项：\n\n{detail}\n\n" +
            "这些启动项指向的文件已不存在，删除后不会再被开机加载。\n" +
            "删除前会自动备份到本地，可随时还原。";

        if (!ConfirmHandler("确认清理残留启动项", message))
        {
            StatusText = "已取消清理";
            return;
        }

        // 备份：失败就中止，绝不裸删。
        string backupPath;
        try
        {
            backupPath = _cleaner.WriteBackup(plan, BackupDirectory, DateTime.Now);
            LastBackupPath = backupPath;
            Log.Info($"启动项备份已生成：{backupPath}");
        }
        catch (Exception ex)
        {
            Log.Error("生成启动项备份失败，已中止清理", ex);
            NotifyHandler("无法备份，已取消清理",
                $"生成备份文件失败，为了安全没有执行任何删除：\n\n{ex.Message}");
            ErrorText = "备份失败，已取消清理（未修改注册表）";
            return;
        }

        var results = _cleaner.Execute(plan);
        var ok = results.Count(r => r.Success);
        var failed = results.Where(r => !r.Success).ToList();

        foreach (var result in results)
        {
            Log.Info($"清理 {result.Target.Anchor.FullPath}：{(result.Success ? "成功" : "失败 - " + result.Message)}");
        }

        StatusText = failed.Count == 0
            ? $"已清理 {ok} 条失效启动项，备份：{Path.GetFileName(backupPath)}"
            : $"清理完成：成功 {ok} 条，失败 {failed.Count} 条";

        if (failed.Count > 0)
        {
            NotifyHandler("部分项清理失败",
                string.Join('\n', failed.Select(f => $"· {f.Target.EntryName}：{f.Message}"))
                + $"\n\n备份文件：\n{backupPath}");
        }
        else
        {
            NotifyHandler("清理完成",
                $"已删除 {ok} 条失效启动项。\n\n备份文件（双击可还原）：\n{backupPath}");
        }

        // 重新扫描，让界面反映真实状态
        await ScanAsync();
    }

    /// <summary>按当前筛选条件重建可见列表，并套用排序。</summary>
    private void RebuildFilteredList()
    {
        FilteredProfiles.Clear();

        foreach (var profile in Profiles)
        {
            var matchesLevel = _filterLevel is null || profile.Level == _filterLevel;
            var matchesOrphan = !_filterOrphanOnly || profile.OrphanCount > 0;

            if (matchesLevel && matchesOrphan)
            {
                FilteredProfiles.Add(profile);
            }
        }

        ApplySorting();
    }

    /// <summary>按当前 <see cref="Sort"/> 状态对可见列表排序。</summary>
    private void ApplySorting()
    {
        if (FilteredProfiles.Count == 0)
        {
            return;
        }

        var byKey = FilteredProfiles.ToDictionary(p => p.Profile, p => p);
        var sorted = SoftwareSorter.Sort(FilteredProfiles.Select(p => p.Profile), Sort.Column, Sort.Direction);

        FilteredProfiles.Clear();
        foreach (var profile in sorted)
        {
            if (byKey.TryGetValue(profile, out var vm))
            {
                FilteredProfiles.Add(vm);
            }
        }
    }

    private void RelaunchElevated()
    {
        if (!RubbishCleaner.Common.Win32.PrivilegeHelper.TryRelaunchElevated())
        {
            ErrorText = "提权被取消，当前仍以标准权限运行。";
            return;
        }

        System.Windows.Application.Current.Shutdown();
    }

    // ───────── 需手动处理：打开对应管理界面（v0.9.4） ─────────

    /// <summary>
    /// 打开外部程序（管理单元 / 资源管理器）。<b>可注入</b>：测试只验证"传了什么"，不会真的弹窗。
    /// 参数：目标（如 <c>services.msc</c>、<c>explorer.exe</c>），可选的命令行参数。
    /// </summary>
    public Func<string, string?, bool> OpenTargetHandler { get; set; } = DefaultOpenTarget;

    /// <summary>复制文本到剪贴板。<b>可注入</b>：测试环境不能依赖真实剪贴板。</summary>
    public Action<string> CopyTextHandler { get; set; } = DefaultCopyText;

    private static bool DefaultOpenTarget(string target, string? arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true };
        if (!string.IsNullOrEmpty(arguments))
        {
            startInfo.Arguments = arguments;
        }

        return System.Diagnostics.Process.Start(startInfo) is not null;
    }

    private static void DefaultCopyText(string text)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            // 剪贴板被别的程序占用时 SetText 会抛；这不影响"打开界面"这个主目的。
            Log.Warn($"写剪贴板失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 一键打开该条目对应的 Windows 管理界面，并把要定位的名字放进剪贴板。
    ///
    /// <para>为什么不做"自动删除服务/计划任务"：删服务可能牵连依赖它的其它服务，
    /// 计划任务也可能正被某个软件正常使用（我们只判定"指向的文件不存在"）。
    /// 工具的职责是把用户送到正确的位置、把名字和命令备好，最后那一下交给用户。</para>
    /// </summary>
    private void OpenManualFixTarget(object? parameter)
    {
        if (parameter is not ManualFixItem item)
        {
            return;
        }

        try
        {
            switch (item.Target)
            {
                case ManualFixTargetKind.WindowsService:
                    OpenTargetHandler("services.msc", null);
                    CopyTextHandler(item.CopyValue ?? item.EntryName);
                    StatusText = $"已打开「服务」窗口，服务名「{item.CopyValue ?? item.EntryName}」已复制，按提示核对后再删除。";
                    break;

                case ManualFixTargetKind.ScheduledTask:
                    OpenTargetHandler("taskschd.msc", null);
                    CopyTextHandler(item.CopyValue ?? item.EntryName);
                    StatusText = $"已打开「任务计划程序」，任务名「{item.CopyValue ?? item.EntryName}」已复制，在「任务计划程序库」里找到它再删除。";
                    break;

                default:
                    var target = item.TargetPath;
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        StatusText = "找不到该快捷方式的位置。";
                        return;
                    }

                    if (File.Exists(target))
                    {
                        OpenTargetHandler("explorer.exe", $"/select,\"{target}\"")  ;
                    }
                    else
                    {
                        var folder = Path.GetDirectoryName(target);
                        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                        {
                            StatusText = "该快捷方式与其所在目录都不存在，可能已被删除。";
                            return;
                        }
                        OpenTargetHandler("explorer.exe", $"\"{folder}\"")  ;
                    }
                    StatusText = item.Target == ManualFixTargetKind.TaskDefinitionFile
                        ? $"已在资源管理器中定位任务定义文件「{Path.GetFileName(target)}」，按 Delete 删除即可（需要管理员权限）。"
                        : $"已在资源管理器中定位「{item.EntryName}」，直接 Delete 即可（不需要管理员权限）。";
                    break;
            }

            ErrorText = null;
            Log.Info($"手动处理：打开 {item.OpenTargetText}（{item.EntryName}）");
        }
        catch (Exception ex)
        {
            StatusText = $"无法打开管理界面：{ex.Message}";
            Log.Warn($"打开管理界面失败（{item.EntryName}）：{ex.Message}");
        }
    }

    private void CopyManualFixText(object? parameter)
    {
        if (parameter is not string text || text.Length == 0)
        {
            return;
        }

        CopyTextHandler(text);
        StatusText = $"已复制到剪贴板：{text}";
    }

    /// <summary>扫描页「卸载此软件」按钮入口（异步方法自行吞掉所有异常）。</summary>
    private void UninstallFromScan(object? parameter)
    {
        if (parameter is not SoftwareItemViewModel item)
        {
            return;
        }

        _ = UninstallFromScanAsync(item);
    }

    /// <summary>
    /// 把启动项扫描结果里的软件交给它<b>自带的卸载程序</b>处理（v0.9.8）。
    ///
    /// 用户反馈的两点在这里一起解决：
    /// ① 扫描页能看到 360 安全卫士/360 壁纸，但「已安装软件」页扫不到，于是没法调用自带卸载器——
    ///    由 <see cref="ResolveUninstallHandler"/> 先匹配注册表，匹配不到就到程序目录找 uninst.exe；
    /// ② 扫描页软件行没有卸载按钮——XAML 里新增按钮绑定本命令。
    ///
    /// 执行顺序：定位卸载目标 → 二次确认 → 结束相关进程/禁用计划任务 → 启动卸载程序 → 重新扫描。
    /// </summary>
    internal async Task UninstallFromScanAsync(SoftwareItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // 1) 定位卸载目标（枚举与磁盘/注册表解析都在后台线程，避免卡 UI）。
        var discovery = await Task.Run(() =>
        {
            IReadOnlyList<InstalledApp> installed;
            try
            {
                installed = InstalledAppsProvider() ?? [];
            }
            catch (Exception ex)
            {
                Log.Warn($"读取已安装软件失败（仍可尝试磁盘发现）：{ex.Message}");
                installed = [];
            }

            try
            {
                return ResolveUninstallHandler(item.Profile, installed)
                       ?? new UninstallDiscovery(null, "无法解析卸载目标");
            }
            catch (Exception ex)
            {
                Log.Warn($"解析卸载目标失败：{ex}");
                return new UninstallDiscovery(null, UninstallErrorFormatter.FormatException(ex, "解析卸载目标失败"));
            }
        }).ConfigureAwait(true);

        if (discovery.App is null)
        {
            StatusText = discovery.Reason ?? "未找到可用的卸载程序";
            NotifyHandler("无法卸载",
                $"「{item.DisplayName}」：{StatusText}\n\n"
                + "可以改用「清理中心 → 卸载残留」页清理，或手动删除安装目录。");
            return;
        }

        var app = discovery.App;
        var fromDisk = app.Id.StartsWith("disk:", StringComparison.OrdinalIgnoreCase);

        // 2) 二次确认：把真实命令和来源写清楚，避免"盲盒式"执行。
        var message =
            $"即将启动「{item.DisplayName}」自带的卸载程序：\n\n"
            + $"  {app.UninstallCommand}\n\n"
            + $"来源：{(fromDisk ? "在程序目录中找到的内置卸载器" : "已安装软件注册表项")}\n\n"
            + "执行前会先结束该软件的相关进程，并禁用其相关计划任务（任务只是禁用、不删除，之后可在「任务计划程序」里重新启用）。\n"
            + "接下来由软件自己的卸载程序接管，请按提示完成；本工具不会强制删除任何文件。";

        if (!ConfirmHandler("确认卸载", message))
        {
            StatusText = "已取消卸载";
            return;
        }

        // 3) 卸载前准备：结束进程 + 禁用任务。失败不阻塞卸载。
        StatusText = $"正在为「{item.DisplayName}」结束相关进程与计划任务…";
        UninstallPreparationResult? preparation = null;
        try
        {
            preparation = await Task.Run(() => PrepareUninstallHandler(app)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Warn($"卸载前准备失败（不影响卸载）：{ex.Message}");
        }

        // 4) 启动自带卸载程序并等待其结束。
        StatusText = $"正在等待「{item.DisplayName}」的卸载程序结束…";
        UninstallOutcome outcome;
        try
        {
            outcome = await Task.Run(() => ExecuteUninstallHandler(app.UninstallCommand)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Error("启动卸载程序失败", ex);
            outcome = new UninstallOutcome(false, false, null, UninstallErrorFormatter.FormatException(ex, "启动卸载程序失败"), TimeSpan.Zero);
        }

        Log.Info($"扫描页卸载 {item.DisplayName}：Started={outcome.Started} Completed={outcome.Completed} "
                 + $"Exit={outcome.ExitCode} {outcome.Message}");

        var report = new StringBuilder();
        report.AppendLine(outcome.Completed
            ? $"「{item.DisplayName}」的卸载程序已结束。"
            : $"「{item.DisplayName}」卸载未完成：{outcome.Message}");
        if (preparation is not null)
        {
            if (preparation.Any)
            {
                report.AppendLine("卸载前处理：" + preparation.SummaryText);
            }
            if (preparation.Issues is { Count: > 0 })
            {
                report.AppendLine("处理中的问题：" + string.Join("；", preparation.Issues));
            }
        }
        report.Append("卸载后如有残留，可到「清理中心 → 卸载残留」页清理。");

        var summary = report.ToString();
        NotifyHandler(outcome.Completed ? "卸载程序已结束" : "卸载未完成", summary);

        // 5) 重新扫描启动项，让界面反映真实状态（卸载后残留的启动项应当消失）。
        if (RescanAfterUninstall)
        {
            await ScanAsync();
            StatusText = summary.Replace(Environment.NewLine, " ") + "　（已重新扫描启动项）";
        }
        else
        {
            StatusText = summary.Replace(Environment.NewLine, " ");
        }
    }

    private void OpenBackupFolder()
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(BackupDirectory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ErrorText = $"无法打开备份目录：{ex.Message}";
        }
    }

    private void OpenLogFolder()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Log.Directory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ErrorText = $"无法打开日志目录：{ex.Message}";
        }
    }

    private void OpenContainingFolder(object? parameter)
    {
        if (parameter is not SoftwareItemViewModel { ExecutablePath: { } path })
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            else
            {
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
                }
                else
                {
                    ErrorText = "目标文件与目录均不存在。";
                }
            }
        }
        catch (Exception ex)
        {
            ErrorText = $"无法打开目录：{ex.Message}";
        }
    }

    // ---------------- 报告导出 ----------------

    private void ExportCsv() => Export(ReportFormat.Csv);

    private void ExportHtml() => Export(ReportFormat.Html);

    /// <summary>
    /// 导出报告：生成交给 <see cref="ReportWriter"/>，写文件到指定目录；
    /// 不自动弹出资源管理器，导出结果只由状态文案反映。
    /// </summary>
    private void Export(ReportFormat format)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        ExportTo(desktop, format);
    }

    internal string? ExportTo(string directory, ReportFormat format)
    {
        try
        {
            var path = ReportWriter.WriteTo(
                directory,
                Profiles.Select(p => p.Profile),
                format,
                CountsText,
                TrustTableInfo,
                DateTime.Now);

            StatusText = $"报告已导出：{path}";
            ErrorText = null;
            Log.Info($"导出报告：{path}");
            return path;
        }
        catch (Exception ex)
        {
            ErrorText = $"导出报告失败：{ex.Message}";
            Log.Error("导出报告失败", ex);
            return null;
        }
    }

    /// <summary>
    /// 默认确认对话框。抽成方法而不是内联，是为了让测试能用委托替换掉它——
    /// 否则任何清理测试都会卡在模态弹窗上。
    /// </summary>
    private static bool ConfirmWithMessageBox(string title, string message)
        => DialogOwner.ShowMessageBox(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Warning,
               MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private static void NotifyWithMessageBox(string title, string message)
        => DialogOwner.ShowMessageBox(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
}