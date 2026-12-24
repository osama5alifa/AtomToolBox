using Microsoft.Win32;

namespace Atom.Toolbox.Infrastructure.Registry;

public enum RegistryValueType
{
    None,
    String,
    ExpandString,
    DWord,
    QWord,
    Binary,
    MultiString
}

public sealed record RegistryValue(RegistryValueType Type, object? Data)
{
    public string AsText() => Data switch
    {
        null => string.Empty,
        byte[] bytes => Convert.ToHexString(bytes),
        string[] lines => string.Join('\0', lines),
        _ => Convert.ToString(Data, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
    };
}

/// <summary>
/// Thin, 64-bit-view registry access with consistent error translation. Every tweak
/// write goes through here so access-denied and missing-key cases are handled once.
/// The virtual members are the whole surface that touches Windows, so tests can replace it.
/// </summary>
public class RegistryStore
{
    public virtual bool TryRead(string hive, string path, string name, out RegistryValue value)
    {
        value = null!;
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: false);
        if (key is null)
        {
            return false;
        }

        var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null)
        {
            return false;
        }

        var kind = key.GetValueKind(name);
        value = new RegistryValue(ToDomain(kind), raw);
        return true;
    }

    public virtual bool ValueExists(string hive, string path, string name)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: false);
        if (key is null)
        {
            return false;
        }
        return key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    public virtual bool KeyExists(string hive, string path)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: false);
        return key is not null;
    }

    public virtual IReadOnlyList<string> SubKeys(string hive, string path)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }

    public virtual IReadOnlyList<string> ValueNames(string hive, string path)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: false);
        return key?.GetValueNames() ?? [];
    }

    /// <summary>Writes a value exactly as given (nothing is expanded), so a saved value can be put back.</summary>
    public virtual void Write(string hive, string path, string name, RegistryValue value)
    {
        using var key = CreateKey(hive, path);
        key.SetValue(name, value.Data!, value.Type switch
        {
            RegistryValueType.String => RegistryValueKind.String,
            RegistryValueType.ExpandString => RegistryValueKind.ExpandString,
            RegistryValueType.DWord => RegistryValueKind.DWord,
            RegistryValueType.QWord => RegistryValueKind.QWord,
            RegistryValueType.Binary => RegistryValueKind.Binary,
            RegistryValueType.MultiString => RegistryValueKind.MultiString,
            _ => RegistryValueKind.None
        });
    }

    public void SetDWord(string hive, string path, string name, long value) =>
        Write(hive, path, name, new RegistryValue(RegistryValueType.DWord, unchecked((int)(uint)value)));

    public void SetQWord(string hive, string path, string name, long value) =>
        Write(hive, path, name, new RegistryValue(RegistryValueType.QWord, value));

    public void SetString(string hive, string path, string name, string value, bool expand) =>
        Write(hive, path, name, new RegistryValue(expand ? RegistryValueType.ExpandString : RegistryValueType.String, value));

    public void SetBinary(string hive, string path, string name, byte[] value) =>
        Write(hive, path, name, new RegistryValue(RegistryValueType.Binary, value));

    public void SetMultiString(string hive, string path, string name, string[] value) =>
        Write(hive, path, name, new RegistryValue(RegistryValueType.MultiString, value));

    public virtual void DeleteValue(string hive, string path, string name)
    {
        using var baseKey = OpenBase(hive);
        using var key = baseKey.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public virtual void DeleteKeyTree(string hive, string path)
    {
        using var baseKey = OpenBase(hive);
        baseKey.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
    }

    /// <summary>Deletes the key only when it holds no values and no subkeys. Returns true when it is gone.</summary>
    public virtual bool DeleteEmptyKey(string hive, string path)
    {
        using var baseKey = OpenBase(hive);
        using (var key = baseKey.OpenSubKey(path, writable: false))
        {
            if (key is null)
            {
                return true;
            }
            if (key.ValueCount > 0 || key.SubKeyCount > 0)
            {
                return false;
            }
        }
        baseKey.DeleteSubKey(path, throwOnMissingSubKey: false);
        return true;
    }

    public virtual void EnsureKey(string hive, string path)
    {
        using var key = CreateKey(hive, path);
    }

    /// <summary>Creates or overwrites a value from its catalog description.</summary>
    public void Set(string hive, string path, string name, string type, string value)
    {
        if (Parse(type, value) is { } parsed)
        {
            Write(hive, path, name, parsed);
        }
    }

    /// <summary>The value a catalog type and text stand for; null for type "none".</summary>
    public static RegistryValue? Parse(string type, string value)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return type.ToLowerInvariant() switch
        {
            "dword" => new RegistryValue(RegistryValueType.DWord, unchecked((int)(uint)long.Parse(value, culture))),
            "qword" => new RegistryValue(RegistryValueType.QWord, long.Parse(value, culture)),
            "binary" => new RegistryValue(RegistryValueType.Binary, ParseBinary(value)),
            "expand" => new RegistryValue(RegistryValueType.ExpandString, Environment.ExpandEnvironmentVariables(value)),
            "multistring" => new RegistryValue(RegistryValueType.MultiString, value.Split('\0')),
            "none" => null,
            _ => new RegistryValue(RegistryValueType.String, Environment.ExpandEnvironmentVariables(value))
        };
    }

    public static byte[] ParseBinary(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => Convert.ToByte(part, 16))
            .ToArray();

    private static RegistryKey OpenBase(string hive) => hive.ToUpperInvariant() switch
    {
        "HKCU" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
        "HKLM" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        "HKCR" => RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64),
        "HKU" => RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64),
        "HKCC" => RegistryKey.OpenBaseKey(RegistryHive.CurrentConfig, RegistryView.Registry64),
        _ => throw new ArgumentOutOfRangeException(nameof(hive), hive, "Unsupported registry hive.")
    };

    private static RegistryKey CreateKey(string hive, string path)
    {
        var baseKey = OpenBase(hive);
        try
        {
            return baseKey.CreateSubKey(path, writable: true)
                   ?? throw new IOException($"The registry key could not be created: {hive}\\{path}");
        }
        finally
        {
            baseKey.Dispose();
        }
    }

    private static RegistryValueType ToDomain(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => RegistryValueType.String,
        RegistryValueKind.ExpandString => RegistryValueType.ExpandString,
        RegistryValueKind.DWord => RegistryValueType.DWord,
        RegistryValueKind.QWord => RegistryValueType.QWord,
        RegistryValueKind.Binary => RegistryValueType.Binary,
        RegistryValueKind.MultiString => RegistryValueType.MultiString,
        _ => RegistryValueType.None
    };
}
