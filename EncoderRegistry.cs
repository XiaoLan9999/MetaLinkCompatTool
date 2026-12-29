using Microsoft.Win32;

namespace MetaLinkCompatTool;

internal static class EncoderRegistry
{
    private const string KeyPath = @"Software\Oculus\RemoteHeadset";

    public static EncoderValues Capture()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
        var names = key?.GetValueNames() ?? Array.Empty<string>();

        int? Read(string name)
        {
            if (key is null || !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                return null;
            if (key.GetValueKind(name) != RegistryValueKind.DWord || key.GetValue(name) is not int value)
                throw new InvalidDataException($"Cannot safely back up {name}: expected a DWORD.");
            return value;
        }

        return new EncoderValues(Read("HEVC"), Read("BitrateMbps"), Read("EncodeWidth"), Read("DBR"));
    }

    public static void Write(EncoderValues values)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true)
            ?? throw new InvalidOperationException($"Cannot open HKCU\\{KeyPath}.");

        void Set(string name, int? value)
        {
            if (value is int number)
                key.SetValue(name, number, RegistryValueKind.DWord);
            else
                key.DeleteValue(name, throwOnMissingValue: false);
        }

        Set("HEVC", values.Hevc);
        Set("BitrateMbps", values.BitrateMbps);
        Set("EncodeWidth", values.EncodeWidth);
        Set("DBR", values.Dbr);
    }
}
