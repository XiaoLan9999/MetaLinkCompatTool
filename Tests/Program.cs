using MetaLinkCompatTool;

var temp = Directory.CreateTempSubdirectory("MetaLink-test-");
try
{
    MetaPaths.BackupRoot = temp.FullName;
    string Add(string name, string content)
    {
        var path = Path.Combine(temp.FullName, name);
        File.WriteAllText(path, content);
        return path;
    }

    var first = Add("one.json", "before");
    var second = Add("two.json", "before");
    var backup = new BackupSet
    {
        Files =
        [
            new() { TargetPath = first, BackupPath = Add("one.bak", "restored") },
            new() { TargetPath = second, BackupPath = Path.Combine(temp.FullName, "two.bak") }
        ]
    };
    ExpectFailure(() => BackupStore.Restore(backup));
    Check(File.ReadAllText(first) == "before", "missing second file must not change first");
    Add("two.bak", "restored");
    backup.RegistryBackupPath = Path.Combine(temp.FullName, "missing.reg");
    ExpectFailure(() => BackupStore.Restore(backup));
    Check(File.ReadAllText(second) == "before", "missing legacy export must stop rollback");
    backup.RegistryBackupPath = null;
    BackupStore.Restore(backup);
    Check(File.ReadAllText(first) == "restored" && File.ReadAllText(second) == "restored",
        "complete backup restores both files");

    ExpectFailure(() => BackupStore.Restore(new BackupSet()));
    File.WriteAllText(backup.Files[1].BackupPath, "");
    ExpectFailure(() => BackupStore.Restore(backup));

    var original = new EncoderValues(0, 480, null, 1);
    EncoderRegistry.Current = original;
    var firstSnapshot = CompatibilityService.SetEncoderDefaults();
    Check(EncoderRegistry.Current == new EncoderValues(1, 0, 0, 0), "HEVC defaults applied");
    var persisted = BackupStore.Load().Single();
    Check(persisted.Id == firstSnapshot.Id && persisted.Encoder == original, "persisted original values");
    BackupStore.Restore(persisted);
    Check(EncoderRegistry.Current == original, "zero, nonzero, and missing values restored");

    var another = CompatibilityService.SetEncoderDefaults();
    Check(another.Id != firstSnapshot.Id && BackupStore.Load().Count == 2, "snapshots have unique IDs");
    BackupStore.Restore(another);
    EncoderRegistry.FailCapture = true;
    ExpectFailure(() => CompatibilityService.SetEncoderDefaults());
    Check(EncoderRegistry.Current == original && BackupStore.Load().Count == 2, "failed capture blocks writes");
    EncoderRegistry.FailCapture = false;
    using (File.Open(MetaPaths.BackupManifestPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        ExpectFailure(() => CompatibilityService.SetEncoderDefaults());
    Check(EncoderRegistry.Current == original && BackupStore.Load().Count == 2, "manifest failure blocks writes");
    var toolsId = DebugToolService.ApplyLinkSettings(DebugToolService.HighRefreshPreset);
    Check(EncoderRegistry.Current == new EncoderValues(1, 500, 0, 0), "Tools preset");
    BackupStore.Restore(BackupStore.Load().Single(item => item.Id == toolsId));
    Check(EncoderRegistry.Current == original, "Tools settings restore");

    Add("local.json", "{}");
    Add("runtime.json", "{}");
    var patch = CompatibilityService.Apply(new CpuInfo("test"),
        new GpuInfo("test", "test", "0001", "test", 0, "test"), false, true);
    Check(patch.Backup.Files.Count == 2 && patch.Backup.Encoder == original, "combined snapshot");
    Check(BackupStore.Load().Count == 4, "one snapshot per action");
    BackupStore.Restore(patch.Backup);
    Check(File.ReadAllText(MetaPaths.LocalCompatibilityJson) == "{}" &&
        File.ReadAllText(MetaPaths.RuntimeCompatibilityJson) == "{}" &&
        EncoderRegistry.Current == original, "combined restore");
    Console.WriteLine("File preflight, legacy export, encoder round-trip and backup failure checks passed.");
}
finally
{
    temp.Delete(recursive: true);
}

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void ExpectFailure(Action action)
{
    try { action(); }
    catch (IOException) { return; }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected rollback or backup to fail.");
}

// The linked production store is isolated from the user's files and OS commands.
namespace MetaLinkCompatTool
{
    internal static class MetaPaths
    {
        public static string BackupRoot { get; set; } = null!;
        public static string LocalCompatibilityJson => Path.Combine(BackupRoot, "local.json");
        public static string RuntimeCompatibilityJson => Path.Combine(BackupRoot, "runtime.json");
        public static string OculusDebugToolExe => throw new NotSupportedException();
        public static string OculusDebugToolCliExe => throw new NotSupportedException();
        public static string BackupManifestPath => Path.Combine(BackupRoot, "manifest.json");
    }

    internal static class EncoderRegistry
    {
        public static EncoderValues Current { get; set; } = null!;
        public static bool FailCapture { get; set; }
        public static EncoderValues Capture() => FailCapture ? throw new IOException("read failed") : Current;
        public static void Write(EncoderValues values) => Current = values;
    }

    internal static class ProcessRunner
    {
        public static (int ExitCode, string Output) Run(string name, string args, TimeSpan timeout) =>
            throw new Exception("Unexpected external process.");
    }
}
