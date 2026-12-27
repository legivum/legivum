namespace Legivum.Modules.Catalog.Contracts;

/// <summary>
/// The publisher's series an edition belongs to, its number there as printed
/// ("12", "3a"), and how tall the book is.
/// </summary>
public sealed record CatalogSeriesAndSize
{
    public const int MinimumHeight = 20;
    public const int MaximumHeight = 2_000;

    private CatalogSeriesAndSize(string? title, string? number, int? height) =>
        (SeriesTitle, SeriesNumber, HeightMillimetres) = (title, number, height);

    public static CatalogSeriesAndSize None { get; } = new(null, null, null);

    public string? SeriesTitle { get; }
    public string? SeriesNumber { get; }
    public int? HeightMillimetres { get; }

    public static CatalogSeriesAndSize Create(
        string? seriesTitle,
        string? seriesNumber,
        int? heightMillimetres)
    {
        string? title = CatalogText.OptionalSingleLine(seriesTitle, 300, nameof(seriesTitle));
        string? number = CatalogText.OptionalSingleLine(seriesNumber, 40, nameof(seriesNumber));
        if (title is null && number is not null)
        {
            throw new ArgumentException("A series number needs a series.", nameof(seriesNumber));
        }
        if (heightMillimetres is < MinimumHeight or > MaximumHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(heightMillimetres));
        }
        return title is null && heightMillimetres is null
            ? None
            : new CatalogSeriesAndSize(title, number, heightMillimetres);
    }
}
