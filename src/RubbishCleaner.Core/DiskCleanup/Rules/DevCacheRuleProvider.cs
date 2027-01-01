namespace RubbishCleaner.Core.DiskCleanup.Rules;

public sealed record DevCliSpec(string? ExecutablePath, IReadOnlyList<string> Arguments);

public sealed class DevCacheRuleProvider : IDiskCleanupRuleProvider
{
    private readonly Func<string, string, string, DevCliSpec?> _cliResolver;

    public string RuleId => "dev-cache";
    public DiskCleanupGroup Group => DiskCleanupGroup.DevCache;

    /// <param name="cliResolver">参数：(工具名 uv/npm/pip, 用户 Profile 根, 缓存目录) → CLI 规范；返回 null 表示走目录文件清理。</param>
    public DevCacheRuleProvider(Func<string, string, string, DevCliSpec?>? cliResolver = null)
    {
        _cliResolver = cliResolver ?? DefaultCliResolver.Resolve;
    }

    public Task<IReadOnlyList<DiskCleanupItem>> ScanAsync(DiskCleanupScanContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var items = new List<DiskCleanupItem>();

        foreach (var profile in context.Profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var user = profile.UserName;
            var local = profile.LocalAppData;
            var roaming = profile.RoamingAppData;

            AddCache(items, context, profile, Path.Combine(local, "uv", "cache"),
                "开发缓存 · uv", $"{user} · uv 包缓存", "uv", "uv",
                "仅清理 uv\\cache 目录；绝不触碰同级 uv\\python 解释器与 uv\\credentials",
                warnOffline: false);

            var npmCache = Path.Combine(local, "npm-cache");
            AddCache(items, context, profile, npmCache,
                "开发缓存 · npm", $"{user} · npm 缓存", "npm", "npm-cache",
                "仅清理 npm 下载包缓存目录；清理后下次 npm install 会重新拉包", warnOffline: true);
            if (!string.Equals(roaming, local, StringComparison.OrdinalIgnoreCase))
            {
                AddCache(items, context, profile, Path.Combine(roaming, "npm-cache"),
                    "开发缓存 · npm", $"{user} · npm 缓存 (Roaming)", "npm", "npm-cache",
                    "仅清理 npm 下载包缓存目录；清理后下次 npm install 会重新拉包", warnOffline: true);
            }

            AddCache(items, context, profile, Path.Combine(local, "pip", "cache"),
                "开发缓存 · pip", $"{user} · pip 缓存", "pip", "pip",
                "pip 下载 wheel/源码缓存，清理后重新安装包时会重新下载", warnOffline: true);

            AddCache(items, context, profile, Path.Combine(local, "NuGet", "v3-cache"),
                "开发缓存 · NuGet HTTP 索引缓存", $"{user} · NuGet v3-cache", null, "nuget-http",
                "NuGet 远程源 HTTP 索引与元数据缓存，下次还原会自动重建", warnOffline: false);

            AddCache(items, context, profile, Path.Combine(profile.ProfileRootPath, ".nuget", "packages"),
                "开发缓存 · NuGet 全局包目录", $"{user} · NuGet 全局包缓存 (.nuget\\packages)", null, "nuget-packages",
                "下次编译项目会重新下载所有包；离线开发环境请谨慎清理", warnOffline: true);
        }

        return Task.FromResult<IReadOnlyList<DiskCleanupItem>>(items);
    }

    private void AddCache(
        List<DiskCleanupItem> items,
        DiskCleanupScanContext context,
        UserProfileContext profile,
        string cacheDir,
        string categoryLabel,
        string displayName,
        string? toolName,
        string idSuffix,
        string effectNote,
        bool warnOffline)
    {
        if (!Directory.Exists(cacheDir))
        {
            return;
        }

        // 防误删硬检查：uv 目标叶名必须是 cache 且父目录必须是 uv，绝不指向 uv\python
        if (string.Equals(toolName, "uv", StringComparison.OrdinalIgnoreCase))
        {
            var full = Path.GetFullPath(cacheDir).TrimEnd(Path.DirectorySeparatorChar);
            if (!Path.GetFileName(full).Equals("cache", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), "uv", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        var stats = FileTreeOperations.MeasureEligible(cacheDir, TimeSpan.Zero, context.NowUtc, ct: CancellationToken.None);
        if (stats.TotalBytes <= 0 && stats.FileCount == 0)
        {
            return;
        }

        DevCliSpec? cli = toolName is not null ? _cliResolver(toolName, profile.ProfileRootPath, cacheDir) : null;
        var action = cli is { ExecutablePath.Length: > 0 } ? CleanupActionKind.OfficialCliClean : CleanupActionKind.PermanentDelete;
        var blockReason = context.SafetyPolicy.CheckPermanentRoot(cacheDir);

        var evidence = new List<string>
        {
            $"目标路径：{cacheDir}",
            effectNote,
            action == CleanupActionKind.OfficialCliClean
                ? $"优先调用官方 CLI（{cli!.ExecutablePath}）清理缓存，失败或超时则降级为按文件永久清理缓存目录"
                : "使用按文件永久删除方式清理缓存目录内容（不删除缓存根目录本身）",
        };
        if (warnOffline)
        {
            evidence.Add("离线开发环境请谨慎清理包缓存");
        }

        items.Add(new DiskCleanupItem(
            DiskCleanupItem.CreateId("dev-cache-" + idSuffix, cacheDir),
            Group,
            categoryLabel,
            displayName,
            cacheDir,
            DiskCleanupItemKind.DirectoryContents,
            action,
            stats.TotalBytes,
            stats.FileCount,
            TimeSpan.Zero,
            stats.LatestWriteTimeUtc == DateTime.MinValue ? context.NowUtc : stats.LatestWriteTimeUtc,
            DefaultSelected: false,
            RequiresAdmin: false,
            BlockReason: blockReason,
            Evidence: evidence)
        {
            UserName = profile.UserName,
            IsSizeEstimated = stats.IsSizeEstimated,
            OfficialCliExecutable = cli?.ExecutablePath,
            OfficialCliArguments = cli?.Arguments,
        });
    }

    private static class DefaultCliResolver
    {
        public static DevCliSpec? Resolve(string tool, string profileRoot, string cacheDir)
        {
            return tool.ToLowerInvariant() switch
            {
                "uv" => ResolveUv(profileRoot),
                "pip" => ResolvePip(profileRoot),
                "npm" => ResolveNpm(profileRoot),
                _ => null,
            };
        }

        private static DevCliSpec? ResolveUv(string profileRoot)
        {
            var exe = FindOnPath("uv.exe") ?? FirstExisting(
                Path.Combine(profileRoot, ".local", "bin", "uv.exe"),
                Path.Combine(profileRoot, ".cargo", "bin", "uv.exe"));
            return exe is null ? null : new DevCliSpec(exe, ["cache", "clean"]);
        }

        private static DevCliSpec? ResolvePip(string profileRoot)
        {
            var exe = FindOnPath("pip.exe") ?? FirstExisting(
                Path.Combine(profileRoot, "AppData", "Local", "Programs", "Python", "Python312", "Scripts", "pip.exe"),
                Path.Combine(profileRoot, "AppData", "Local", "Programs", "Python", "Python311", "Scripts", "pip.exe"));
            return exe is null ? null : new DevCliSpec(exe, ["cache", "purge"]);
        }

        private static DevCliSpec? ResolveNpm(string profileRoot)
        {
            var nodeExe = FindOnPath("node.exe");
            var npmCmd = FindOnPath("npm.cmd") ?? FirstExisting(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "npm.cmd"),
                Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "nodejs", "npm.cmd"));

            if (npmCmd is null)
            {
                return null;
            }

            // 从 npm.cmd 同级 node_modules 定位 npm-cli.js，用 node.exe + ArgumentList 运行，避免 cmd shell 拼接
            var npmDir = Path.GetDirectoryName(npmCmd)!;
            var cliJs = FirstExisting(
                Path.Combine(npmDir, "node_modules", "npm", "bin", "npm-cli.js"),
                Path.Combine(Path.GetDirectoryName(npmDir) ?? npmDir, "node_modules", "npm", "bin", "npm-cli.js"));
            nodeExe ??= FirstExisting(Path.Combine(npmDir, "node.exe"));

            if (nodeExe is null || cliJs is null)
            {
                return null;
            }
            return new DevCliSpec(nodeExe, [cliJs, "cache", "clean", "--force"]);
        }

        private static string? FindOnPath(string fileName)
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv)) return null;
            foreach (var segment in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(segment.Trim().Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            return null;
        }

        private static string? FirstExisting(params string[] paths)
            => paths.FirstOrDefault(File.Exists);
    }
}
