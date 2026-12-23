using System.Globalization;
using System.Text;

namespace Legivum.Modules.Intake.Infrastructure;

// A MARC 21 record in the ISO 2709 exchange format.
internal sealed class MarcRecord
{
    private const char FieldTerminator = '\u001e';
    private const char SubfieldDelimiter = '\u001f';
    private const int LeaderLength = 24;
    private const int DirectoryEntryLength = 12;

    private readonly IReadOnlyList<Field> fields;

    private MarcRecord(IReadOnlyList<Field> fields) => this.fields = fields;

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
        for (int entry = LeaderLength;
            entry + DirectoryEntryLength < baseAddress;
            entry += DirectoryEntryLength)
        {
            ReadOnlySpan<byte> directory = data.Slice(entry, DirectoryEntryLength);
            if (!TryNumber(directory[3..7], out int length) ||
                !TryNumber(directory[7..12], out int start) ||
                baseAddress + start + length > data.Length)
            {
                return null;
            }
            fields.Add(new Field(
                Encoding.ASCII.GetString(directory[..3]),
                Encoding.UTF8.GetString(data.Slice(baseAddress + start, length))
                    .TrimEnd(FieldTerminator)));
        }
        return new MarcRecord(fields);
    }

    internal string? Control(string tag) =>
        fields.FirstOrDefault(field => field.Tag == tag)?.Content;

    internal IEnumerable<IReadOnlyList<Subfield>> Data(string tag) =>
        fields.Where(field => field.Tag == tag).Select(field => field.Subfields());

    internal string? First(string tag, char code) =>
        Data(tag).SelectMany(subfields => subfields)
            .FirstOrDefault(subfield => subfield.Code == code)?.Value;

    private static bool TryNumber(ReadOnlySpan<byte> digits, out int value) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private sealed record Field(string Tag, string Content)
    {
        internal IReadOnlyList<Subfield> Subfields() =>
            [.. Content.Split(SubfieldDelimiter).Skip(1)
                .Where(part => part.Length > 1)
                .Select(part => new Subfield(part[0], part[1..].Trim().Normalize()))];
    }

    internal sealed record Subfield(char Code, string Value);
}
