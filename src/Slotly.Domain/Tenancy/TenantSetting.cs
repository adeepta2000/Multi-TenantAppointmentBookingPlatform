using System.Text.RegularExpressions;
using Slotly.Domain.Common;

namespace Slotly.Domain.Tenancy;

/// <summary>The long tail of per-tenant configuration, as typed key/value pairs.</summary>
public sealed partial class TenantSetting : AuditableEntity, ITenantEntity
{
    public const int MaxKeyLength = 100;
    public const int MaxValueLength = 4000;

    private TenantSetting()
    {
    }

    public long TenantId { get; set; }
    public string Key { get; private set; } = null!;
    public string? Value { get; private set; }
    public SettingDataType DataType { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static TenantSetting Create(string key, string? value, SettingDataType dataType)
    {
        var setting = new TenantSetting { Key = NormalizeKey(key) };
        setting.SetValue(value, dataType);
        return setting;
    }

    public void SetValue(string? value, SettingDataType dataType)
    {
        if (!Enum.IsDefined(dataType))
        {
            throw new DomainException("setting.data_type", "Unknown setting data type.");
        }

        if (value is { Length: > MaxValueLength })
        {
            throw new DomainException("setting.value_length", $"A setting value is at most {MaxValueLength} characters.");
        }

        Value = value;
        DataType = dataType;
    }

    private static string NormalizeKey(string? key)
    {
        var value = key?.Trim() ?? string.Empty;
        return KeyShape().IsMatch(value)
            ? value
            : throw new DomainException("setting.key", "A setting key starts with a letter and uses letters, digits, '.', '_', ':' or '-' (max 100).");
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9._:-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();
}
