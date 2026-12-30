using RubbishCleaner.Common.Win32;
using RubbishCleaner.Core.Abstractions;
using RubbishCleaner.Core.Detection;
using RubbishCleaner.Core.Detection.Sources;
using RubbishCleaner.Core.Models;
using RubbishCleaner.Core.Scoring;
using RubbishCleaner.Core.Trust;

namespace RubbishCleaner.Core.Tests;

public class Tier2DetectionTests
{
    private sealed class RefreshTrackingFactsProvider : IProcessFactsProvider
    {
        public int RefreshCalls { get; private set; }
        public bool NextIsRunning { get; set; }
        private bool _currentIsRunning;

        public bool IsElevated => false;

        public void Refresh()
        {
            RefreshCalls++;
            _currentIsRunning = NextIsRunning;
        }

        public ProcessFacts GetFacts(string? executablePath, string fallbackName) => new(
            ProcessId: _currentIsRunning ? 100 + RefreshCalls : 0,
            ProcessName: fallbackName,
            ExecutablePath: executablePath,
            IsRunning: _currentIsRunning,
            HasVisibleWindow: false,
            HasTaskbarButton: false,
            SignatureValid: false,
            IsMicrosoftSigned: false,
            SignerSubject: null,
            Publisher: null,
            FileDescription: null);
    }

    private static StartupEntry Entry(string name, string path) => new()
    {
        Id = EntryId.Create(StartupSourceKind.RegistryRunHkcu, @"HKCU\Run", name),
        Source = StartupSourceKind.RegistryRunHkcu,
        Name = name,
        Location = @"HKCU\Run",
        RawCommand = path,
        ExecutablePath = path,
        TargetExistsOverride = true,
    };

    [Fact]
    public void ProcessFactsProvider_Refresh_ReplacesLazySnapshot()
    {
        const string target = @"C:\RcFake\proc-facts-refresh.exe";
        var nextSnapshot = MakeSnapshot(target, id: 101, visible: false);
        var captures = 0;
        var provider = new ProcessFactsProvider(snapshotCapture: () =>
        {
            captures++;
            return nextSnapshot;
        }, verifier: null);

        var first = provider.GetFacts(target, "proc-facts-refresh");
        Assert.True(first.IsRunning);
        Assert.Equal(101, first.ProcessId);
        Assert.False(first.HasVisibleWindow);
        Assert.Equal(1, captures);

        nextSnapshot = MakeSnapshot(target, id: 202, visible: true);
        var beforeRefresh = provider.GetFacts(target, "proc-facts-refresh");
        Assert.Equal(101, beforeRefresh.ProcessId);
        Assert.Equal(1, captures);

        provider.Refresh();
        var second = provider.GetFacts(target, "proc-facts-refresh");
        Assert.True(second.IsRunning);
        Assert.Equal(202, second.ProcessId);
        Assert.True(second.HasVisibleWindow);
        Assert.Equal(2, captures);
    }

    private static ProcessFactsProvider.ProcessSnapshot MakeSnapshot(string path, int id, bool visible)
        => new()
        {
            ByPath = new Dictionary<string, ProcessFactsProvider.ProcessSnapshot.WindowEntry>(StringComparer.OrdinalIgnoreCase)
            {
                [path] = new(id, Path.GetFileNameWithoutExtension(path), visible, visible),
            },
        };

    [Fact]
    public async Task StartupScanner_ScanAsync_RefreshesProcessSnapshotOncePerScan()
    {
        var facts = new RefreshTrackingFactsProvider { NextIsRunning = false };
        var source = new FakeStartupSource(
            StartupSourceKind.RegistryRunHkcu,
            () => new SourceResult(StartupSourceKind.RegistryRunHkcu, [Entry("A", @"C:\Apps\a.exe")]));
        var scanner = new StartupScanner(
            [source],
            facts,
            new FakeShortcutIndex(),
            new TrustMatcher(TrustTable.Empty),
            new RiskScorer(),
            new FakeSignatureProvider());

        var first = await scanner.ScanAsync();
        Assert.Equal(1, facts.RefreshCalls);
        Assert.False(Assert.Single(first.Profiles).LiveProcess!.IsRunning);

        facts.NextIsRunning = true;
        var second = await scanner.ScanAsync();
        Assert.Equal(2, facts.RefreshCalls);
        Assert.True(Assert.Single(second.Profiles).LiveProcess!.IsRunning);
    }

    [Fact]
    public async Task StartupScanner_TrustTableProvider_ReloadsOncePerScan()
    {
        var calls = 0;
        var current = new TrustTable { Source = "t0" };
        var source = new FakeStartupSource(
            StartupSourceKind.RegistryRunHkcu,
            () => new SourceResult(StartupSourceKind.RegistryRunHkcu, [Entry("hot-app", @"C:\Apps\hot-app.exe")]));
        var scanner = new StartupScanner(
            [source],
            new FakeProcessFactsProvider(),
            new FakeShortcutIndex(),
            new TrustMatcher(TrustTable.Empty),
            new RiskScorer(),
            new FakeSignatureProvider(),
            trustTableProvider: () =>
            {
                calls++;
                return current;
            });

        var first = await scanner.ScanAsync();
        Assert.Equal(TrustVerdict.Unknown, Assert.Single(first.Profiles).Trust);
        Assert.Equal(1, calls);

        current = new TrustTable
        {
            Source = "t1",
            Blacklist = [new TrustRule(TrustRuleType.Name, "hot-app")],
        };
        var second = await scanner.ScanAsync();
        Assert.Equal(TrustVerdict.Malicious, Assert.Single(second.Profiles).Trust);
        Assert.Equal(2, calls);
        Assert.Equal("t1", scanner.LastTrustTable?.Source);
    }

    [Fact]
    public void CreateLiveLoader_CorruptUserJsonKeepsLastGoodRules_DeletedFileClearsThem()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rc-trust-live-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var userPath = Path.Combine(dir, "user.json");
            var missingAppPath = Path.Combine(dir, "missing-app.json");
            var loader = TrustTableLoader.CreateLiveLoader(missingAppPath, userPath);

            File.WriteAllText(userPath, """{"version":5,"blacklist":[{"type":"Name","value":"evil-user-tool"}]}""");
            var good = loader();
            Assert.Equal(TrustVerdict.Malicious, new TrustMatcher(good).Match(null, "evil-user-tool", null).Verdict);

            File.WriteAllText(userPath, "{ broken json");
            var afterCorrupt = loader();
            Assert.Equal(TrustVerdict.Malicious, new TrustMatcher(afterCorrupt).Match(null, "evil-user-tool", null).Verdict);

            File.Delete(userPath);
            var afterDelete = loader();
            Assert.Equal(TrustVerdict.Unknown, new TrustMatcher(afterDelete).Match(null, "evil-user-tool", null).Verdict);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void CatalogSignedFile_ReadsRealSubjectAndMatchesSignerWhitelistOutsideSystemRoot()
    {
        var verifier = new SignatureVerifier();
        var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var candidates = new[]
        {
            "spoolsv.exe", "SearchIndexer.exe", "taskhostw.exe", "backgroundTaskHost.exe",
            "RuntimeBroker.exe", "SystemSettingsBroker.exe", "ApplicationFrameHost.exe",
        }.Select(name => Path.Combine(systemDir, name)).Where(File.Exists).ToList();

        if (!candidates.Any(p => IsUsableMicrosoftCatalog(verifier.Verify(p))))
        {
            candidates.AddRange(Directory.EnumerateFiles(systemDir, "*.exe")
                .Take(200)
                .Where(p => IsUsableMicrosoftCatalog(verifier.Verify(p))));
        }

        var sample = candidates.FirstOrDefault(p => IsUsableMicrosoftCatalog(verifier.Verify(p)));
        Assert.NotNull(sample);

        var original = verifier.Verify(sample!);
        Assert.Equal("catalog", original.Method);
        Assert.True(original.IsMicrosoft);
        Assert.False(string.IsNullOrWhiteSpace(original.Subject));
        Assert.NotEqual(SignatureVerifier.CatalogSubjectPlaceholder, original.Subject);
        Assert.True(SignatureVerifier.IsMicrosoftSubject(original.Subject));

        var tempDir = Path.Combine(Path.GetTempPath(), "rc-cat-copy-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var copyPath = Path.Combine(tempDir, "outside-systemroot.exe");
            File.Copy(sample!, copyPath);

            var copied = new SignatureVerifier().Verify(copyPath);
            Assert.True(copied.IsSigned);
            Assert.Equal("catalog", copied.Method);
            Assert.Equal(original.Subject, copied.Subject);
            Assert.True(copied.IsMicrosoft);
            var publisher = SignatureVerifier.ExtractPublisher(copied.Subject);
            Assert.False(string.IsNullOrWhiteSpace(publisher));

            var matcher = new TrustMatcher(new TrustTable
            {
                Whitelist = [new TrustRule(TrustRuleType.Signer, "Microsoft")],
            });
            var match = matcher.Match(copyPath, Path.GetFileNameWithoutExtension(copyPath), copied.Subject);
            Assert.Equal(TrustVerdict.Safe, match.Verdict);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    private static bool IsUsableMicrosoftCatalog(SignatureInfo info)
        => info.Method == "catalog"
           && info.IsSigned
           && info.IsMicrosoft
           && !string.IsNullOrWhiteSpace(info.Subject)
           && info.Subject != SignatureVerifier.CatalogSubjectPlaceholder;

    [Fact]
    public void UnsignedGarbageFile_IsNotMarkedSignedOrGivenSubject()
    {
        var path = Path.Combine(Path.GetTempPath(), "rc-fake-cat-" + Guid.NewGuid().ToString("N")[..8] + ".exe");
        try
        {
            File.WriteAllBytes(path, "MZ not a signed binary"u8.ToArray());
            var info = new SignatureVerifier().Verify(path);
            Assert.False(info.IsSigned);
            Assert.Null(info.Subject);
            Assert.False(info.IsMicrosoft);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void WindowsServiceSource_MicrosoftExclusion_DependsOnSignatureNotDirectory()
    {
        Assert.True(WindowsServiceSource.IsExcludedMicrosoftService(
            new SignatureFacts(true, true, "O=Microsoft Corporation", "Microsoft Corporation")));
        Assert.False(WindowsServiceSource.IsExcludedMicrosoftService(
            new SignatureFacts(true, false, "O=Third Party Vendor", "Third Party Vendor")));
        Assert.False(WindowsServiceSource.IsExcludedMicrosoftService(null));
    }
}
