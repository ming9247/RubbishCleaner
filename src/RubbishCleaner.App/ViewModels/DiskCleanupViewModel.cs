using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using RubbishCleaner.App.Infrastructure;
using RubbishCleaner.Common.Formatting;
using RubbishCleaner.Common.Logging;
using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.DiskCleanup;

namespace RubbishCleaner.App.ViewModels;

/// <summary>「磁盘空间」子页单行视图模型：勾选状态只属于 UI，不回写 Core 纯模型。</summary>
public sealed class DiskCleanupItemViewModel : ObservableObject
{
    private readonly Action? _selectionChanged;
    private bool _isSelected;

    public DiskCleanupItemViewModel(DiskCleanupItem item, Action? selectionChanged = null)
    {
        Item = item;
        _selectionChanged = selectionChanged;
        _isSelected = item.DefaultSelected && item.CanSelect;
    }

    public DiskCleanupItem Item { get; }

    public bool CanSelect => Item.CanSelect;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            var next = value && CanSelect;
            if (SetProperty(ref _isSelected, next))
            {
                _selectionChanged?.Invoke();
            }
        }
    }

    internal void SetInitialSelected(bool value)
    {
        var next = value && CanSelect;
        if (_isSelected != next)
        {
            _isSelected = next;
            OnPropertyChanged(nameof(IsSelected));
        }
    }

    public string DisplayName => Item.DisplayName;

    public string CategoryLabel => Item.CategoryLabel;

    public string? UserName => Item.UserName;

    public string TargetPath => Item.TargetPath;

    public string SizeText => Item.ActionKind == CleanupActionKind.DisableScheduledTask
        ? "任务规则"
        : (Item.IsSizeEstimated ? "≥ " : string.Empty) + ByteSize.Format(Item.TotalBytes);

    public long TotalBytes => Item.TotalBytes;

    public CleanupActionKind ActionKind => Item.ActionKind;

    public string ActionLabel => Item.ActionKind switch
    {
        CleanupActionKind.PermanentDelete or CleanupActionKind.OfficialCliClean => "彻底清理",
        CleanupActionKind.RecycleBinMove => "移入回收站",
        CleanupActionKind.DisableScheduledTask => "禁用自动下载",
        _ => "清理",
    };

    public string? BlockReason => Item.BlockReason;

    public bool IsBlocked => Item.BlockReason is not null;

    public bool RequiresAdmin => Item.RequiresAdmin;

    public IReadOnlyList<string> Evidence => Item.Evidence;

    public string DetailLine => Item.ActionKind == CleanupActionKind.DisableScheduledTask
        ? $"计划任务：{Item.TargetPath}"
        : Item.MinFileAge > TimeSpan.Zero
            ? $"路径：{Item.TargetPath} · 候选文件 {Item.FileCount} 个 · 仅清理 {FormatAge(Item.MinFileAge)}前未改动的文件"
            : $"路径：{Item.TargetPath} · 文件 {Item.FileCount} 个";

    private static string FormatAge(TimeSpan age) => age >= TimeSpan.FromDays(1)
        ? $"{(int)age.TotalDays} 天"
        : $"{(int)age.TotalHours} 小时";
}

/// <summary>分组视图模型：支持三态全选（仅作用于组内 CanSelect 的行）。</summary>
public sealed class DiskCleanupGroupViewModel : ObservableObject
{
    private readonly Action _selectionChanged;

    public DiskCleanupGroupViewModel(DiskCleanupGroupDescriptor descriptor, Action selectionChanged)
    {
        Descriptor = descriptor;
        _selectionChanged = selectionChanged;
    }

    public DiskCleanupGroupDescriptor Descriptor { get; }

    public DiskCleanupGroup Group => Descriptor.Group;

    public string Name => Descriptor.Name;

    public string Description => Descriptor.Description;

    public string RiskNotice => Descriptor.RiskNotice;

    public bool DefaultGroupSelected => Descriptor.DefaultGroupSelected;

    public ObservableCollection<DiskCleanupItemViewModel> Items { get; } = [];

    public ObservableCollection<DiskCleanupItemViewModel> FilteredItems { get; } = [];

    public bool HasFilteredItems => FilteredItems.Count > 0;

    public bool? HeaderCheckState
    {
        get
        {
            var selectable = Items.Where(i => i.CanSelect).ToList();
            if (selectable.Count == 0)
            {
                return false;
            }
            var checkedCount = selectable.Count(i => i.IsSelected);
            return checkedCount == 0 ? false : checkedCount == selectable.Count ? true : null;
        }
        set
        {
            var target = value == true;
            foreach (var item in Items.Where(i => i.CanSelect))
            {
                item.SetInitialSelected(target);
            }
            RefreshHeaderCheckState();
            _selectionChanged();
        }
    }

    public string GroupSizeText
    {
        get
        {
            var sum = Items.Sum(i => i.TotalBytes);
            return sum > 0 ? ByteSize.Format(sum) : "—";
        }
    }

    internal void RefreshGroupMetadata()
    {
        RefreshHeaderCheckState();
        OnPropertyChanged(nameof(GroupSizeText));
        RaiseFilteredItemsChanged();
    }

    public void RaiseFilteredItemsChanged()
    {
        OnPropertyChanged(nameof(HasFilteredItems));
    }

    public void RefreshHeaderCheckState()
    {
        OnPropertyChanged(nameof(HeaderCheckState));
    }
}

/// <summary>
/// 「磁盘空间」子页视图模型：Temp/崩溃/Windows 更新/浏览器/开发缓存/updater 安装包/后台下载计划任务。
/// 绝不包含卸载目录残留（卸载残留只归「卸载残留」子页）。
/// </summary>
public sealed class DiskCleanupViewModel : ObservableObject
{
    private readonly DiskCleanupScanner? _scanner;
    private readonly DiskCleanupExecutor? _executor;
    private readonly DiskCleanupPlanBuilder _planBuilder = new();
    private readonly Func<bool> _isElevatedProvider;
    private readonly Func<(long Free, long Total)> _driveSpaceProvider;
    private CancellationTokenSource? _cts;

    private bool _hasScanned;
    private bool _isScanning;
    private bool _isCleaning;
    private string _statusText = "尚未扫描；首次切到本页会自动只读扫描空间占用。";
    private string _progressText = string.Empty;
    private double _progressValue;
    private string _filterText = string.Empty;
    private int _filterMode;
    private bool _isElevated;
    private bool _isLowDiskSpace;
    private string _driveSpaceText = "读取中…";

    public DiskCleanupViewModel(
        DiskCleanupScanner? scanner = null,
        DiskCleanupExecutor? executor = null,
        Func<IProgress<DiskCleanupScanUpdate>?, CancellationToken, Task<IReadOnlyList<DiskCleanupItem>>>? scanHandler = null,
        Func<DiskCleanupPlan, IProgress<DiskCleanupProgress>?, CancellationToken, Task<DiskCleanupExecutionSummary>>? executeHandler = null,
        Func<bool>? isElevatedProvider = null,
        Func<(long Free, long Total)>? driveSpaceProvider = null)
    {
        _scanner = scanner ?? (scanHandler is null ? new DiskCleanupScanner() : null);
        _executor = executor ?? (executeHandler is null ? new DiskCleanupExecutor() : null);
        ScanHandler = scanHandler;
        ExecuteHandler = executeHandler;
        _isElevatedProvider = isElevatedProvider ?? (() => PrivilegeHelper.IsElevated);
        _driveSpaceProvider = driveSpaceProvider ?? DefaultDriveSpace;
        _isElevated = SafeIsElevated();
        ConfirmHandler = (title, message) => DialogOwner.ShowMessageBox(message, title, MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        NotifyHandler = (title, message) => DialogOwner.ShowMessageBox(message, title, MessageBoxButton.OK,
            MessageBoxImage.Information);

        foreach (var descriptor in DiskCleanupGroupDescriptor.All)
        {
            Groups.Add(new DiskCleanupGroupViewModel(descriptor, OnSelectionChanged));
        }

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy)
        {
            OnError = ex => { Log.Error("磁盘空间扫描失败", ex); StatusText = $"扫描失败：{ex.Message}"; IsScanning = false; },
        };
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => CanClean)
        {
            OnError = ex => { Log.Error("磁盘空间清理失败", ex); StatusText = $"清理失败：{ex.Message}"; IsCleaning = false; },
        };
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        RelaunchElevatedCommand = new RelayCommand(RelaunchElevated, () => !IsElevated);
        ShowAllCommand = new RelayCommand(() => SetFilterMode(0));
        ShowSelectedOnlyCommand = new RelayCommand(() => SetFilterMode(1));
        ShowAttentionOnlyCommand = new RelayCommand(() => SetFilterMode(2));
        ClearFilterCommand = new RelayCommand(() =>
        {
            FilterText = string.Empty;
            SetFilterMode(0);
        });

        RefreshDriveSpace();
    }

    public ObservableCollection<DiskCleanupGroupViewModel> Groups { get; } = [];

    public ObservableCollection<DiskCleanupItemViewModel> Items { get; } = [];

    public ObservableCollection<DiskCleanupItemViewModel> FilteredItems { get; } = [];

    public Func<IProgress<DiskCleanupScanUpdate>?, CancellationToken, Task<IReadOnlyList<DiskCleanupItem>>>? ScanHandler { get; set; }

    public Func<DiskCleanupPlan, IProgress<DiskCleanupProgress>?, CancellationToken, Task<DiskCleanupExecutionSummary>>? ExecuteHandler { get; set; }

    public DiskCleanupSafetyPolicy? LastSafetyPolicy { get; set; }

    public bool AutoRescanAfterClean { get; set; } = true;

    public Func<string, string, bool> ConfirmHandler { get; set; }

    public Action<string, string> NotifyHandler { get; set; }

    public Action? RelaunchAction { get; set; }

    public ICommand ScanCommand { get; }

    public ICommand CleanCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand RelaunchElevatedCommand { get; }

    public ICommand ShowAllCommand { get; }

    public ICommand ShowSelectedOnlyCommand { get; }

    public ICommand ShowAttentionOnlyCommand { get; }

    public ICommand ClearFilterCommand { get; }

    public bool HasScanned
    {
        get => _hasScanned;
        private set => SetProperty(ref _hasScanned, value);
    }

    public bool ShowEmptyState => !HasScanned && !IsScanning && Items.Count == 0;

    public bool ShowFilterEmpty => Items.Count > 0 && FilteredItems.Count == 0 && !IsScanning;

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnBusyChanged();
            }
        }
    }

    public bool IsCleaning
    {
        get => _isCleaning;
        private set
        {
            if (SetProperty(ref _isCleaning, value))
            {
                OnBusyChanged();
            }
        }
    }

    public bool IsBusy => IsScanning || IsCleaning;

    public bool IsNotBusy => !IsBusy;

    public bool CanClean => !IsBusy && SelectedCount > 0;

    public int SelectedCount => Items.Count(i => i.IsSelected && i.CanSelect);

    public long SelectedPermanentBytes => Items
        .Where(i => i.IsSelected && i.CanSelect && i.ActionKind is CleanupActionKind.PermanentDelete or CleanupActionKind.OfficialCliClean)
        .Sum(i => i.TotalBytes);

    public long SelectedRecycleBinBytes => Items
        .Where(i => i.IsSelected && i.CanSelect && i.ActionKind == CleanupActionKind.RecycleBinMove)
        .Sum(i => i.TotalBytes);

    public string CleanButtonText => IsCleaning ? "正在清理…" : $"清理已选项 ({SelectedCount})";

    public string SelectedSummaryText => $"已勾选 {SelectedCount} / {Items.Count(i => i.CanSelect)} 个可清理项";

    public string PermanentSummaryText => $"彻底清理 {ByteSize.Format(SelectedPermanentBytes)}";

    public string RecycleBinSummaryText => $"移入回收站 {ByteSize.Format(SelectedRecycleBinBytes)}";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public double ProgressValue
    {
        get => _progressValue;
        private set => SetProperty(ref _progressValue, value);
    }

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool IsFilterAll => _filterMode == 0;

    public bool IsFilterSelectedOnly => _filterMode == 1;

    public bool IsFilterAttentionOnly => _filterMode == 2;

    public bool IsElevated
    {
        get => _isElevated;
        private set
        {
            if (SetProperty(ref _isElevated, value))
            {
                OnPropertyChanged(nameof(IsNotElevated));
            }
        }
    }

    public bool IsNotElevated => !IsElevated;

    public bool IsLowDiskSpace
    {
        get => _isLowDiskSpace;
        private set => SetProperty(ref _isLowDiskSpace, value);
    }

    public string DriveSpaceText
    {
        get => _driveSpaceText;
        private set => SetProperty(ref _driveSpaceText, value);
    }

    public async Task ScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        IsScanning = true;
        IsElevated = SafeIsElevated();
        ProgressValue = 0;
        ProgressText = "0%";
        StatusText = "正在只读扫描磁盘空间占用（不会删除或移动任何文件）…";
        OnPropertyChanged(nameof(ShowEmptyState));

        var partial = new Dictionary<DiskCleanupGroup, IReadOnlyList<DiskCleanupItem>>();
        var sync = new object();
        var progress = new Progress<DiskCleanupScanUpdate>(u =>
        {
            lock (sync)
            {
                partial[u.Group] = u.Items;
            }
            ApplyCollected(partial);
        });

        try
        {
            IReadOnlyList<DiskCleanupItem> result;
            if (ScanHandler is not null)
            {
                result = await ScanHandler(progress, token).ConfigureAwait(true);
            }
            else if (_scanner is not null)
            {
                result = await _scanner.ScanAsync(progress, token).ConfigureAwait(true);
            }
            else
            {
                result = [];
            }

            token.ThrowIfCancellationRequested();
            lock (sync)
            {
                foreach (var group in DiskCleanupGroupDescriptor.All.Select(d => d.Group).Distinct())
                {
                    if (!partial.ContainsKey(group))
                    {
                        partial[group] = result.Where(r => r.Group == group).ToList();
                    }
                }
            }
            ApplyCollected(partial);
            HasScanned = true;
            ProgressValue = 100;
            ProgressText = "扫描完成";
            StatusText = $"扫描完成：共 {Items.Count} 项（可勾选 {Items.Count(i => i.CanSelect)} 项），已默认勾选 {SelectedCount} 项；未改动任何文件。";
        }
        catch (OperationCanceledException)
        {
            StatusText = Items.Count > 0
                ? $"扫描已取消（当前显示已返回的 {Items.Count} 项部分结果，可重新点击扫描）。"
                : "扫描已取消。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("磁盘空间扫描异常", ex);
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally
        {
            IsScanning = false;
            _cts.Dispose();
            _cts = null;
            RefreshDriveSpace();
            OnPropertyChanged(nameof(ShowEmptyState));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public async Task CleanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var selectedItems = Items.Where(i => i.IsSelected && i.CanSelect).Select(i => i.Item).ToList();
        var selectedIds = new HashSet<string>(selectedItems.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);
        var plan = _planBuilder.BuildPlan(selectedItems, selectedIds);

        if (plan.IsEmpty)
        {
            NotifyHandler("磁盘空间清理", "当前没有已勾选且可执行的清理项（被安全闸门阻塞的项会自动跳过）。");
            return;
        }

        var message = BuildConfirmMessage(plan);
        bool confirmed;
        try
        {
            confirmed = ConfirmHandler("确认磁盘空间清理", message);
        }
        catch (Exception ex)
        {
            Log.Warn($"确认弹窗异常，按取消处理：{ex.Message}");
            confirmed = false;
        }

        if (!confirmed)
        {
            StatusText = "已取消清理，未改动任何文件或计划任务。";
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        IsCleaning = true;
        ProgressValue = 0;
        ProgressText = $"0 / {plan.Targets.Count} 项";

        try
        {
            var progress = new Progress<DiskCleanupProgress>(p =>
            {
                ProgressValue = p.Total > 0 ? p.Completed * 100.0 / p.Total : 0;
                ProgressText = $"{p.Stage}：{p.Completed}/{p.Total}";
                StatusText = string.IsNullOrWhiteSpace(p.Detail) ? $"正在清理（{p.Completed}/{p.Total}）…" : $"正在处理：{p.Detail}";
            });

            DiskCleanupExecutionSummary summary;
            if (ExecuteHandler is not null)
            {
                summary = await ExecuteHandler(plan, progress, token).ConfigureAwait(true);
            }
            else if (_executor is not null)
            {
                var policy = LastSafetyPolicy ?? new DiskCleanupSafetyPolicy();
                summary = await _executor.ExecuteAsync(plan, policy, progress, token).ConfigureAwait(true);
            }
            else
            {
                summary = new DiskCleanupExecutionSummary([], false, "未配置执行器");
            }

            ProgressValue = 100;
            ProgressText = "100%";
            StatusText = summary.Message;

            var sb = new StringBuilder();
            sb.AppendLine(summary.Message);
            sb.AppendLine($"实际可用空间变化：{(summary.ActualFreeSpaceDeltaTotal >= 0 ? "+" : "")}{ByteSize.Format(summary.ActualFreeSpaceDeltaTotal)}（估算清理体积 {ByteSize.Format(summary.BytesFreedEstimateTotal)}）");
            sb.AppendLine($"成功 {summary.SucceededCount} 项，未成功 {summary.FailedCount} 项；跳过锁定/未过期文件 {summary.SkippedFileCountTotal} 个。");

            var recycleTargets = plan.Targets.Count(t => t.Item.ActionKind == CleanupActionKind.RecycleBinMove);
            if (recycleTargets > 0)
            {
                sb.AppendLine("提示：移入回收站的更新安装包可在回收站还原；需真正释放这部分空间时请手动清空回收站。");
            }
            if (plan.TaskDisableCount > 0)
            {
                sb.AppendLine("已禁用的计划任务均已备份原 XML 与状态，可在「备份历史」页一键恢复（/ENABLE），任务定义从未被删除。");
            }
            var failures = summary.Results.Where(r => !r.Success).Take(3).ToList();
            foreach (var failure in failures)
            {
                sb.AppendLine($"· 未成功原因：{failure.Message}");
            }

            NotifyHandler(summary.WasCancelled ? "磁盘清理部分完成" : "磁盘空间清理结果", sb.ToString().TrimEnd());

            if (AutoRescanAfterClean && !summary.WasCancelled)
            {
                IsCleaning = false;
                _cts.Dispose();
                _cts = null;
                await ScanAsync().ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "清理已取消；已完成的项不会回滚。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("磁盘空间清理异常", ex);
            StatusText = $"清理异常：{ex.Message}";
            NotifyHandler("磁盘空间清理异常", ex.Message);
        }
        finally
        {
            IsCleaning = false;
            _cts?.Dispose();
            _cts = null;
            RefreshDriveSpace();
            OnSelectionChanged();
        }
    }

    private void Cancel()
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _cts.Cancel();
            StatusText = IsCleaning ? "正在停止剩余清理项…" : "正在取消扫描…";
        }
    }

    private void RelaunchElevated()
    {
        if (RelaunchAction is not null)
        {
            RelaunchAction();
            return;
        }

        if (!PrivilegeHelper.TryRelaunchElevated())
        {
            StatusText = "提权已取消，当前仍以标准权限运行。";
            return;
        }
        Application.Current?.Shutdown();
    }

    private void SetFilterMode(int mode)
    {
        _filterMode = mode;
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterSelectedOnly));
        OnPropertyChanged(nameof(IsFilterAttentionOnly));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var keyword = FilterText.Trim();
        FilteredItems.Clear();
        foreach (var group in Groups)
        {
            group.FilteredItems.Clear();
            foreach (var item in group.Items)
            {
                var matchMode = _filterMode switch
                {
                    1 => item.IsSelected,
                    2 => item.IsBlocked || (item.RequiresAdmin && !IsElevated),
                    _ => true,
                };
                var matchText = keyword.Length == 0
                    || item.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || item.TargetPath.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || item.CategoryLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase);
                if (matchMode && matchText)
                {
                    group.FilteredItems.Add(item);
                    FilteredItems.Add(item);
                }
            }
            group.RaiseFilteredItemsChanged();
        }
        OnPropertyChanged(nameof(ShowFilterEmpty));
    }

    private void ApplyCollected(Dictionary<DiskCleanupGroup, IReadOnlyList<DiskCleanupItem>> partial)
    {
        var existingById = Items.ToDictionary(i => i.Item.Id, i => i, StringComparer.OrdinalIgnoreCase);
        var flat = partial.Values.SelectMany(x => x).GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .GroupBy(i => i.Group)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<DiskCleanupItem>)g.ToList());

        foreach (var group in Groups)
        {
            var list = flat.TryGetValue(group.Group, out var items) ? items : [];
            group.Items.Clear();
            foreach (var item in list)
            {
                if (existingById.TryGetValue(item.Id, out var old))
                {
                    var vm = new DiskCleanupItemViewModel(item, OnSelectionChanged);
                    vm.SetInitialSelected(old.IsSelected);
                    group.Items.Add(vm);
                }
                else
                {
                    group.Items.Add(new DiskCleanupItemViewModel(item, OnSelectionChanged));
                }
            }
            group.RefreshGroupMetadata();
        }

        Items.Clear();
        foreach (var group in Groups)
        {
            foreach (var item in group.Items)
            {
                Items.Add(item);
            }
        }

        ApplyFilter();
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        foreach (var group in Groups)
        {
            group.RefreshHeaderCheckState();
        }
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedPermanentBytes));
        OnPropertyChanged(nameof(SelectedRecycleBinBytes));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(CleanButtonText));
        OnPropertyChanged(nameof(SelectedSummaryText));
        OnPropertyChanged(nameof(PermanentSummaryText));
        OnPropertyChanged(nameof(RecycleBinSummaryText));
        if (_filterMode == 1)
        {
            ApplyFilter();
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnBusyChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(CanClean));
        OnPropertyChanged(nameof(CleanButtonText));
        OnPropertyChanged(nameof(ShowEmptyState));
        CommandManager.InvalidateRequerySuggested();
    }

    private void RefreshDriveSpace()
    {
        try
        {
            var (free, total) = _driveSpaceProvider();
            if (total > 0)
            {
                var percent = (double)free / total * 100.0;
                IsLowDiskSpace = percent < 10.0;
                DriveSpaceText = $"{ByteSize.Format(free)} 可用 / 共 {ByteSize.Format(total)}（{percent:F1}%）";
            }
            else
            {
                DriveSpaceText = $"{ByteSize.Format(free)} 可用";
                IsLowDiskSpace = false;
            }
        }
        catch
        {
            DriveSpaceText = "C 盘空间读取失败";
            IsLowDiskSpace = false;
        }
    }

    private bool SafeIsElevated()
    {
        try { return _isElevatedProvider(); } catch { return false; }
    }

    private static (long Free, long Total) DefaultDriveSpace()
    {
        var drive = new DriveInfo("C:\\");
        return (drive.AvailableFreeSpace, drive.TotalSize);
    }

    internal static string BuildConfirmMessage(DiskCleanupPlan plan)
    {
        var sb = new StringBuilder();
        sb.AppendLine("即将按以下方案清理磁盘空间（时间阈值已在计划生成时固定，清理过程中新写入的文件不会被删）：");
        sb.AppendLine();

        var permanent = plan.Targets
            .Where(t => t.Item.ActionKind is CleanupActionKind.PermanentDelete or CleanupActionKind.OfficialCliClean)
            .ToList();
        sb.AppendLine($"一、彻底清理（不经回收站，删除后不可还原）：共 {permanent.Count} 项，约 {ByteSize.Format(plan.TotalPermanentBytes)}");
        if (permanent.Count == 0)
        {
            sb.AppendLine("  （本次未选择彻底清理项）");
        }
        else
        {
            foreach (var t in permanent.Take(15))
            {
                sb.AppendLine($"  · {t.DisplayName}（{ByteSize.Format(t.Item.TotalBytes)}）— {t.TargetPath}");
            }
            if (permanent.Count > 15)
            {
                sb.AppendLine($"  ……另有 {permanent.Count - 15} 项略，合计已计入上方金额");
            }
        }
        sb.AppendLine();

        var recycle = plan.Targets.Where(t => t.Item.ActionKind == CleanupActionKind.RecycleBinMove).ToList();
        sb.AppendLine($"二、移入回收站（可在回收站还原，清空回收站后才释放空间）：共 {recycle.Count} 项，约 {ByteSize.Format(plan.TotalRecycleBinBytes)}");
        if (recycle.Count == 0)
        {
            sb.AppendLine("  （本次未选择移入回收站项）");
        }
        else
        {
            foreach (var t in recycle)
            {
                sb.AppendLine($"  · {t.TargetPath}（仅更新安装包文件，不动 settings.json 等配置）");
            }
        }
        sb.AppendLine();

        var tasks = plan.Targets.Where(t => t.Item.ActionKind == CleanupActionKind.DisableScheduledTask).ToList();
        sb.AppendLine($"三、禁用后台自动下载计划任务（可在「备份历史」页恢复，不删除任务定义）：共 {tasks.Count} 项");
        if (tasks.Count == 0)
        {
            sb.AppendLine("  （本次未选择禁用计划任务）");
        }
        else
        {
            foreach (var t in tasks)
            {
                sb.AppendLine($"  · {t.DisplayName}（{t.TargetPath}）");
            }
        }

        return sb.ToString();
    }
}
