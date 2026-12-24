using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Legivum.Modules.Intake.Features;

namespace Legivum.Modules.Intake.Infrastructure;

// A MARC 21 record, in the ISO 2709 exchange format or as catalogues print it.
internal sealed partial class MarcRecord
{
    private const char FieldTerminator = '\u001e';
    private const char SubfieldDelimiter = '\u001f';
    private const int LeaderLength = 24;
    private const int DirectoryEntryLength = 12;
    private const int MaximumFields = 1_000;
    private const int FixedFieldsLength = 38;

    private readonly IReadOnlyList<Field> fields;

    private MarcRecord(char type, IReadOnlyList<Field> fields)
    {
        Type = type;
        this.fields = fields;
    }

    /// <summary>Leader position 6: `a` and `t` are texts, `i` spoken word.</summary>
    internal char Type { get; }

    internal static MarcRecord? TryParse(ReadOnlySpan<byte> data)
    {
        if (data.Length < LeaderLength ||
            !TryNumber(data[12..17], out int baseAddress) ||
            baseAddress <= LeaderLength ||
            baseAddress > data.Length)
        {
            return null;
        }
        // Libraries still on MARC-8 say so here; guessing would garble names.
        if (data[9] != (byte)'a')
        {
            return null;
        }

        var fields = new List<Field>();
        int remaining = data.Length - baseAddress;
        for (int entry = LeaderLength;
            entry + DirectoryEntryLength < baseAddress && fields.Count < MaximumFields;
            entry += DirectoryEntryLength)
        {
            ReadOnlySpan<byte> directory = data.Slice(entry, DirectoryEntryLength);
            if (!TryNumber(directory[3..7], out int length) ||
                !TryNumber(directory[7..12], out int start) ||
                baseAddress + start + length > data.Length)
            {
                return null;
            }
            // Fields do not overlap; entries that do would multiply the work.
            remaining -= length;
            if (remaining < 0)
            {
                return null;
            }
            fields.Add(new Field(
                Encoding.ASCII.GetString(directory[..3]),
                Encoding.UTF8.GetString(data.Slice(baseAddress + start, length))
                    .TrimEnd(FieldTerminator)));
        }
        return new MarcRecord((char)data[6], fields);
    }

    /// <summary>Reads lines such as "245 10 $a Simyacı / $c Paulo Coelho".</summary>
    internal static MarcRecord? TryParseText(string text)
    {
        // Long fields continue on lines that start with spaces.
        string[] lines = ContinuationRegex().Replace(text, " ")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines is not [string leader, .. string[] rest] ||
            !leader.StartsWith("LDR ", StringComparison.Ordinal) ||
            leader.Length < 11 ||
            rest.Length > MaximumFields)
        {
            return null;
        }
        var fields = new List<Field>();
        foreach (Match line in rest.Select(line => FieldLineRegex().Match(line.TrimEnd())).Where(line => line.Success))
        {
            string tag = line.Groups[1].Value;
            string content = line.Groups[2].Value;
            if (!tag.StartsWith("00", StringComparison.Ordinal))
            {
                // A sign without its letter still ends the field before it.
                content = SubfieldRegex().Replace(content, subfield => string.Concat(
                    SubfieldDelimiter.ToString(),
                    subfield.Groups[1].Length > 0 ? subfield.Groups[1].Value : "?"));
            }
            // Positions mean nothing in a shortened 008.
            else if (tag == "008" && content.Length < FixedFieldsLength)
            {
                continue;
            }
            fields.Add(new Field(tag, content));
        }
        return new MarcRecord(leader[10], fields);
    }

    internal string? Control(string tag) =>
        fields.FirstOrDefault(field => field.Tag == tag)?.Content;

    internal IEnumerable<IReadOnlyList<Subfield>> Data(string tag) =>
        fields.Where(field => field.Tag == tag).Select(field => field.Subfields());

    internal string? First(string tag, char code) =>
        Data(tag).SelectMany(subfields => subfields)
            .FirstOrDefault(subfield => subfield.Code == code)?.Value;

    [GeneratedRegex(@"\r?\n[ \t]+", RegexOptions.CultureInvariant)]
    private static partial Regex ContinuationRegex();

    [GeneratedRegex(@"^(\d{3}) (.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex FieldLineRegex();

    [GeneratedRegex(@"(?:^|\s)\$([a-z0-9]?)(?=\s)", RegexOptions.CultureInvariant)]
    private static partial Regex SubfieldRegex();

    private static bool TryNumber(ReadOnlySpan<byte> digits, out int value) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private sealed record Field(string Tag, string Content)
    {
        internal IReadOnlyList<Subfield> Subfields() =>
            [.. Content.Split(SubfieldDelimiter).Skip(1)
                .Where(part => part.Length > 1)
                .Select(part => new Subfield(part[0], BookText.Normalize(part[1..]).Trim()))];
    }

    internal sealed record Subfield(char Code, string Value);
}
