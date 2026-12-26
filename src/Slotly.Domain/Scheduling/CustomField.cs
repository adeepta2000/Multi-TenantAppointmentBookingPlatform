using System.Globalization;
using System.Text.Json;
using Slotly.Domain.Common;
using Slotly.Shared.Ids;

namespace Slotly.Domain.Scheduling;

public enum CustomFieldType : byte
{
    Text = 1,
    Number = 2,
    Date = 3,
    Select = 4,
    Checkbox = 5,
}

/// <summary>
/// An extra question on the booking form (FR-5.3). Per service, because a clinic needs a date of birth and
/// a salon doesn't; <see cref="ServiceId"/> null asks it for every service.
/// </summary>
public sealed class CustomField : AuditableEntity, ITenantEntity
{
    public const int MaxLabelLength = 150;
    public const int MaxOptions = 50;
    public const int MaxOptionLength = 100;
    public const int MaxAnswerLength = 500;

    private CustomField()
    {
    }

    public long TenantId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Null = all services.</summary>
    public long? ServiceId { get; private set; }

    public string Label { get; private set; } = null!;
    public CustomFieldType FieldType { get; private set; }

    /// <summary>The choices of a <see cref="CustomFieldType.Select"/> as a JSON array; null for every other type.</summary>
    public string? OptionsJson { get; private set; }

    public bool IsRequired { get; private set; }
    public int DisplayOrder { get; private set; }

    public IReadOnlyList<string> Options => OptionsJson is null ? [] : JsonSerializer.Deserialize<string[]>(OptionsJson)!;

    public static CustomField Create(
        long? serviceId, string? label, CustomFieldType type, IReadOnlyCollection<string>? options, bool isRequired, int displayOrder, DateTimeOffset nowUtc)
    {
        var field = new CustomField { PublicId = PublicIds.NewUlid(nowUtc), ServiceId = serviceId };
        field.Update(label, type, options, isRequired, displayOrder);
        return field;
    }

    public void Update(string? label, CustomFieldType type, IReadOnlyCollection<string>? options, bool isRequired, int displayOrder)
    {
        if (!Enum.IsDefined(type))
        {
            throw new DomainException("custom_field.type", "Unknown field type.");
        }

        Label = Text.Required(label, MaxLabelLength, "custom_field.label", "Label");
        FieldType = type;
        OptionsJson = NormalizeOptions(type, options ?? []);
        IsRequired = isRequired;
        DisplayOrder = displayOrder;
    }

    /// <summary>A customer's answer, checked against the field's type. Null = left blank.</summary>
    /// <param name="mayBeBlank">Staff on the phone may leave a required question for later.</param>
    public string? ReadAnswer(string? value, bool mayBeBlank)
    {
        var answer = Text.Optional(value, MaxAnswerLength, "custom_field.answer", $"'{Label}'");
        if (answer is null)
        {
            return !IsRequired || mayBeBlank ? null : throw new DomainException("custom_field.required", $"'{Label}' is required.");
        }

        var valid = FieldType switch
        {
            CustomFieldType.Number => decimal.TryParse(answer, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
            CustomFieldType.Date => DateOnly.TryParseExact(answer, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            CustomFieldType.Select => Options.Contains(answer, StringComparer.Ordinal),
            CustomFieldType.Checkbox => answer is "true" or "false",
            _ => true,
        };
        return valid ? answer : throw new DomainException("custom_field.answer", $"'{answer}' is not a valid answer for '{Label}'.");
    }

    private static string? NormalizeOptions(CustomFieldType type, IReadOnlyCollection<string> options)
    {
        if (type != CustomFieldType.Select)
        {
            return options.Count == 0
                ? null
                : throw new DomainException("custom_field.options", "Only a Select field has options.");
        }

        var trimmed = options.Select(o => Text.Required(o, MaxOptionLength, "custom_field.options", "An option")).ToList();
        if (trimmed.Count is < 1 or > MaxOptions || trimmed.Distinct(StringComparer.OrdinalIgnoreCase).Count() != trimmed.Count)
        {
            throw new DomainException("custom_field.options", $"A Select field needs 1-{MaxOptions} different options.");
        }

        return JsonSerializer.Serialize(trimmed);
    }
}
