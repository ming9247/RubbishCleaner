namespace RubbishCleaner.Core.DiskCleanup;

public sealed record UserProfileContext(string UserName, string ProfileRootPath)
{
    public string LocalAppData => Path.Combine(ProfileRootPath, "AppData", "Local");
    public string RoamingAppData => Path.Combine(ProfileRootPath, "AppData", "Roaming");
}

public static class UserProfilePaths
{
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Default", "Default User", "Public", "All Users",
    };

    /// <summary>枚举真实交互用户配置文件（NTUSER.DAT 存在或当前进程用户目录），排除默认模板目录。</summary>
    public static IReadOnlyList<UserProfileContext> EnumerateRealProfiles(string? usersRoot = null)
    {
        var result = new List<UserProfileContext>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return;
            }
            try
            {
                var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
                var name = Path.GetFileName(full);
                if (ExcludedNames.Contains(name) || !Directory.Exists(full))
                {
                    return;
                }
                if (seen.Add(full))
                {
                    result.Add(new UserProfileContext(name, full));
                }
            }
            catch
            {
                // 单目录不可访问跳过
            }
        }

        var rootDir = usersRoot;
        if (string.IsNullOrWhiteSpace(rootDir))
        {
            var systemDrive = Environment.GetEnvironmentVariable("SystemDrive");
            if (!string.IsNullOrWhiteSpace(systemDrive))
            {
                rootDir = Path.Combine(systemDrive, "Users");
            }
        }

        if (!string.IsNullOrWhiteSpace(rootDir) && Directory.Exists(rootDir))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(rootDir))
                {
                    var name = Path.GetFileName(dir);
                    if (ExcludedNames.Contains(name))
                    {
                        continue;
                    }
                    var ntuser = Path.Combine(dir, "NTUSER.DAT");
                    bool hasHive;
                    try { hasHive = File.Exists(ntuser); }
                    catch { hasHive = false; }

                    if (hasHive)
                    {
                        Add(dir);
                    }
                }
            }
            catch
            {
                // 权限不足时仍保证当前用户目录可用
            }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return result;
    }
}
