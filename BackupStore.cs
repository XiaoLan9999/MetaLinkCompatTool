using System.Text.Json;

namespace MetaLinkCompatTool;

public static class BackupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static IReadOnlyList<BackupSet> Load()
    {
        if (!File.Exists(MetaPaths.BackupManifestPath))
        {
            return Array.Empty<BackupSet>();
        }

        var text = File.ReadAllText(MetaPaths.BackupManifestPath);
        return JsonSerializer.Deserialize<List<BackupSet>>(text, JsonOptions) ?? new List<BackupSet>();
    }

    public static void Save(IEnumerable<BackupSet> sets)
    {
        Directory.CreateDirectory(MetaPaths.BackupRoot);
        var temporary = Path.Combine(MetaPaths.BackupRoot, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(sets, JsonOptions));
            File.Move(temporary, MetaPaths.BackupManifestPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static BackupSet ApplyEncoderSettings(EncoderValues values)
    {
        var snapshot = CreateSnapshot(null, null, Array.Empty<string>(), includeEncoder: true);
        EncoderRegistry.Write(values);
        return snapshot;
    }

    public static BackupSet CreateSnapshot(
        CpuInfo? cpu, GpuInfo? gpu, IEnumerable<string> targetFiles, bool includeEncoder)
    {
        Directory.CreateDirectory(MetaPaths.BackupRoot);
        var id = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";
        var dir = Path.Combine(MetaPaths.BackupRoot, id);
        Directory.CreateDirectory(dir);

        var backup = new BackupSet
        {
            Id = id,
            CreatedAt = DateTime.Now,
            CpuName = cpu?.Name ?? "",
            GpuName = gpu?.Name ?? "Link / HEVC",
            GpuVendor = gpu?.Vendor ?? "",
            GpuPid = gpu?.Pid ?? "",
            Encoder = includeEncoder ? EncoderRegistry.Capture() : null
        };

        foreach (var path in targetFiles.Where(File.Exists))
        {
            var item = new FileInfo(path);
            var backupPath = Path.Combine(dir, SafeFileName(path) + ".bak");
            File.Copy(path, backupPath);
            backup.Files.Add(new FileBackup
            {
                TargetPath = path,
                BackupPath = backupPath,
                WasReadOnly = item.IsReadOnly
            });
        }

        if (backup.Files.Count == 0 && backup.Encoder is null)
            throw new IOException("No compatibility files were found to back up.");

        var all = Load().ToList();
        all.Insert(0, backup);
        Save(all);
        return backup;
    }

    public static void Restore(BackupSet set)
    {
        // Check every recorded input before the first write, including old manifests.
        if (set.Files.Count == 0 && set.Encoder is null && string.IsNullOrWhiteSpace(set.RegistryBackupPath))
            throw new InvalidDataException("The selected backup contains no data.");
        foreach (var file in set.Files)
            VerifyReadable(file.BackupPath);
        if (!string.IsNullOrWhiteSpace(set.RegistryBackupPath))
            VerifyReadable(set.RegistryBackupPath);

        foreach (var file in set.Files)
        {
            var targetDir = Path.GetDirectoryName(file.TargetPath);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            if (File.Exists(file.TargetPath))
            {
                File.SetAttributes(file.TargetPath, File.GetAttributes(file.TargetPath) & ~FileAttributes.ReadOnly);
            }

            File.Copy(file.BackupPath, file.TargetPath, overwrite: true);
            var attrs = File.GetAttributes(file.TargetPath);
            attrs = file.WasReadOnly ? attrs | FileAttributes.ReadOnly : attrs & ~FileAttributes.ReadOnly;
            File.SetAttributes(file.TargetPath, attrs);
        }

        if (set.Encoder is not null)
            EncoderRegistry.Write(set.Encoder);
        else if (!string.IsNullOrWhiteSpace(set.RegistryBackupPath))
            RegistryImport(set.RegistryBackupPath);
    }

    private static void VerifyReadable(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length == 0)
            throw new InvalidDataException($"Empty backup: {path}");
    }

    private static void RegistryImport(string path)
    {
        var result = ProcessRunner.Run("reg.exe", $"import \"{path}\"", TimeSpan.FromSeconds(10));
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Output);
        }
    }

    private static string SafeFileName(string path)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            path = path.Replace(c, '_');
        }

        return path.Replace(':', '_').Replace('\\', '_').Replace('/', '_').Trim('_');
    }
}
