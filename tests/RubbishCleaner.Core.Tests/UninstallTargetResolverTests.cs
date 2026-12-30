using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Uninstall;

namespace RubbishCleaner.Core.Tests;

public class UninstallTargetResolverTests
{
    private static InstalledApp MakeApp(
        string id = "test-app",
        string displayName = "示例软件",
        string? installLocation = null,
        string? uninstallCommand = null) => new()
    {
        Id = id,
        DisplayName = displayName,
        InstallLocation = installLocation,
        UninstallCommand = uninstallCommand,
        RegistryPath = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\test",
    };

    private static SoftwareProfile MakeProfile(
        string displayName = "示例软件",
        string? executablePath = null) => new()
    {
        Key = "test-key",
        DisplayName = displayName,
        ExecutablePath = executablePath,
    };

    private static string NewTempDir()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "RubbishCleaner.ResolverTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    // ---------------- Resolve：路径前缀匹配 ----------------

    [Fact]
    public void Resolve_PrefersInstallLocationPrefixMatch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "App");
        var app = MakeApp(
            installLocation: dir,
            uninstallCommand: $"\"{Path.Combine(dir, "uninst.exe")}\" /S");
        var profile = MakeProfile(executablePath: Path.Combine(dir, "app.exe"));

        var result = new UninstallTargetResolver().Resolve(profile, [app]);

        Assert.True(result.Found);
        Assert.Same(app, result.App);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void Resolve_UninstallCommandDirectoryAlsoMatches()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "App");
        var app = MakeApp(
            installLocation: null,
            uninstallCommand: $"\"{Path.Combine(dir, "uninst.exe")}\" /S");
        var profile = MakeProfile(executablePath: Path.Combine(dir, "sub", "app.exe"));

        var result = new UninstallTargetResolver().Resolve(profile, [app]);

        Assert.True(result.Found);
        Assert.Same(app, result.App);
    }

    [Fact]
    public void Resolve_DirectoryBoundary_AppDoesNotMatchApp2()
    {
        var root = NewTempDir();
        try
        {
            var appDir = Path.Combine(root, "App");
            var profileDir = Path.Combine(root, "App2");
            var app = MakeApp(
                displayName: "示例软件",
                installLocation: appDir,
                uninstallCommand: $"\"{Path.Combine(appDir, "uninst.exe")}\"");
            var profile = MakeProfile(
                displayName: "另一个软件",
                executablePath: Path.Combine(profileDir, "tool.exe"));

            var result = new UninstallTargetResolver().Resolve(profile, [app]);

            Assert.False(result.Found);
            Assert.False(string.IsNullOrWhiteSpace(result.Reason));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_DirectoryBoundary_SubDirectoryStillMatches()
    {
        var root = NewTempDir();
        try
        {
            var appDir = Path.Combine(root, "App");
            var app = MakeApp(
                installLocation: appDir,
                uninstallCommand: $"\"{Path.Combine(appDir, "uninst.exe")}\"");
            var profile = MakeProfile(executablePath: Path.Combine(appDir, "sub", "tool.exe"));

            var result = new UninstallTargetResolver().Resolve(profile, [app]);

            Assert.True(result.Found);
            Assert.Same(app, result.App);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---------------- Resolve：保守的名称匹配 ----------------

    [Fact]
    public void Resolve_NameMatch_LongerNamesMatch()
    {
        var profileDir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "Profile");
        var appDir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "OtherApp");
        var app = MakeApp(
            displayName: "360安全卫士",
            installLocation: appDir,
            uninstallCommand: $"\"{Path.Combine(appDir, "uninst.exe")}\"");
        var profile = MakeProfile(
            displayName: "360安全卫士",
            executablePath: Path.Combine(profileDir, "360safe.exe"));

        var result = new UninstallTargetResolver().Resolve(profile, [app]);

        Assert.True(result.Found);
        Assert.Same(app, result.App);
    }

    [Fact]
    public void Resolve_NameMatch_ShortNameDoesNotFalsePositive()
    {
        var profileDir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "Profile");
        var appDir = Path.Combine(Path.GetTempPath(), "RubbishCleaner.ResolverTests", Guid.NewGuid().ToString("N"), "OtherApp");
        var app = MakeApp(
            displayName: "QQ浏览器",
            installLocation: appDir,
            uninstallCommand: $"\"{Path.Combine(appDir, "uninst.exe")}\"");
        var profile = MakeProfile(
            displayName: "QQ",
            executablePath: Path.Combine(profileDir, "qq.exe"));

        var result = new UninstallTargetResolver().Resolve(profile, [app]);

        Assert.False(result.Found);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    // ---------------- Resolve：磁盘发现（synthetic app）----------------

    [Fact]
    public void Resolve_FindsUninstallerInExecutableDirectory_AndBuildsSyntheticApp()
    {
        var root = NewTempDir();
        try
        {
            var uninstaller = Path.Combine(root, "uninst.exe");
            File.WriteAllText(uninstaller, string.Empty);
            var profile = MakeProfile(
                displayName: "360壁纸",
                executablePath: Path.Combine(root, "wallpaper.exe"));
            var resolver = new UninstallTargetResolver();

            Assert.Equal(uninstaller, resolver.FindUninstaller(profile.ExecutablePath));

            var result = resolver.Resolve(profile, []);

            Assert.True(result.Found);
            Assert.Null(result.Reason);
            var app = result.App!;
            Assert.Equal($"\"{uninstaller}\"", app.UninstallCommand);
            Assert.False(app.UninstallCommand!.Contains("/S", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("disk:" + uninstaller, app.Id);
            Assert.Equal("360壁纸", app.DisplayName);
            Assert.Equal(root, app.InstallLocation);
            Assert.Equal("（磁盘发现，无注册表卸载项）", app.RegistryPath);
            Assert.Equal(AppScope.Machine, app.Scope);
            Assert.False(app.Is32Bit);
            Assert.False(app.IsMsi);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_EmptyDisplayName_UsesFallbackName()
    {
        var root = NewTempDir();
        try
        {
            var uninstaller = Path.Combine(root, "unins000.exe");
            File.WriteAllText(uninstaller, string.Empty);
            var profile = MakeProfile(
                displayName: "   ",
                executablePath: Path.Combine(root, "app.exe"));

            var result = new UninstallTargetResolver().Resolve(profile, []);

            Assert.True(result.Found);
            Assert.Equal("未知软件", result.App!.DisplayName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---------------- FindUninstaller ----------------

    [Fact]
    public void FindUninstaller_SearchesParentDirectory_AndPrefersCurrentDirectory()
    {
        var root = NewTempDir();
        try
        {
            var parentUninstaller = Path.Combine(root, "unins000.exe");
            File.WriteAllText(parentUninstaller, string.Empty);
            var child = Path.Combine(root, "sub");
            Directory.CreateDirectory(child);
            var resolver = new UninstallTargetResolver();

            // 上一级目录里的卸载器也能被发现
            Assert.Equal(parentUninstaller, resolver.FindUninstaller(Path.Combine(child, "app.exe")));

            // 当前目录优先级更高（且 uninst.exe 的优先级高于 unins000.exe）
            var childUninstaller = Path.Combine(child, "uninst.exe");
            File.WriteAllText(childUninstaller, string.Empty);
            Assert.Equal(childUninstaller, resolver.FindUninstaller(Path.Combine(child, "app.exe")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindUninstaller_MissingOrRelativePath_ReturnsNull()
    {
        var resolver = new UninstallTargetResolver();
        var root = NewTempDir();
        try
        {
            // 目录本身不存在，上一级是我们控制的空目录 —— 不能依赖系统临时目录的内容
            var missing = Path.Combine(root, "no-such-dir", "app.exe");
            Assert.Null(resolver.FindUninstaller(missing));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        Assert.Null(resolver.FindUninstaller("relative\\app.exe"));
        Assert.Null(resolver.FindUninstaller(null));
    }

    [Fact]
    public void FindUninstaller_NeverTreatsSetupAsUninstaller()
    {
        var root = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(root, "setup.exe"), string.Empty);

            Assert.Null(new UninstallTargetResolver().FindUninstaller(Path.Combine(root, "app.exe")));
            Assert.DoesNotContain("setup.exe", UninstallTargetResolver.UninstallerFileNames);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---------------- 空参数 ----------------

    [Fact]
    public void Resolve_NullInputs_ReturnsReasonWithoutThrowing()
    {
        var resolver = new UninstallTargetResolver();
        var profile = MakeProfile(executablePath: @"C:\NoSuchDir\app.exe");

        var nullProfile = resolver.Resolve(null!, []);
        Assert.False(nullProfile.Found);
        Assert.False(string.IsNullOrWhiteSpace(nullProfile.Reason));

        var nullApps = resolver.Resolve(profile, null!);
        Assert.False(nullApps.Found);
        Assert.False(string.IsNullOrWhiteSpace(nullApps.Reason));
    }

    [Fact]
    public void Resolve_NoMatch_HasGuidanceReason()
    {
        var root = NewTempDir();
        try
        {
            var profile = MakeProfile(executablePath: Path.Combine(root, "app.exe"));
            var result = new UninstallTargetResolver().Resolve(profile, []);

            Assert.False(result.Found);
            Assert.Null(result.App);
            Assert.Contains("残留扫描", result.Reason);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---------------- TrySalvage（纯逻辑）----------------

    [Fact]
    public void TrySalvage_WithRealNotepad_AcceptsAndFallsBackToQuiet()
    {
        var notepad = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32",
            "notepad.exe");
        if (!File.Exists(notepad))
        {
            return; // 测试机没有 notepad，跳过相关断言
        }

        var command = $"\"{notepad}\"";
        Assert.True(InstalledAppEnumerator.TrySalvage("360安全卫士", command, null, out var chosen));
        Assert.Equal(command, chosen);

        // UninstallString 为空时退到 QuietUninstallString
        var quiet = $"\"{notepad}\" /S";
        Assert.True(InstalledAppEnumerator.TrySalvage("360安全卫士", "   ", quiet, out chosen));
        Assert.Equal(quiet, chosen);
    }

    [Fact]
    public void TrySalvage_RejectsMissingNameCommandOrFile()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "uninst.exe");
        var command = $"\"{missing}\"";

        Assert.False(InstalledAppEnumerator.TrySalvage(null, command, null, out var emptyChosen));
        Assert.Equal(string.Empty, emptyChosen);
        Assert.False(InstalledAppEnumerator.TrySalvage("---", command, null, out _));
        Assert.False(InstalledAppEnumerator.TrySalvage("360安全卫士", null, null, out _));
        Assert.False(InstalledAppEnumerator.TrySalvage("360安全卫士", "   ", "   ", out _));

        // 命令看着像样，但 exe 不在磁盘上 —— 不能抢救
        Assert.False(InstalledAppEnumerator.TrySalvage("360安全卫士", command, null, out _));
    }
}
