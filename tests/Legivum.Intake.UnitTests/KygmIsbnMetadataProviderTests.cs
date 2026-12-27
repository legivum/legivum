using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class KygmIsbnMetadataProviderTests
{
    private const string Isbn = "9786253841423";

    [Fact]
    public async Task Lookup_WhenRssAndMarcAreValid_MapsExactTurkishEdition()
    {
        var handler = new StubHandler(request =>
            request.RequestUri?.AbsolutePath.EndsWith("opac-search.pl", StringComparison.Ordinal) == true
                ? XmlResponse(Rss(Isbn, "13964844"))
                : XmlResponse(Marc(Isbn)));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("Tanrısal öngörü üzerine :Ruh dinginliği üzerine", result.Candidate?.Title);
        Assert.Equal(["Seneca, Lucius Annaeus"], result.Candidate?.Authors);
        Assert.Equal(["C. Cengiz Çevik"], result.Candidate?.Translators);
        Assert.Equal("Türkiye İş Bankası Kültür", result.Candidate?.Publisher);
        Assert.Equal(2025, result.Candidate?.PublicationYear);
        Assert.Equal(144, result.Candidate?.PageCount);
        Assert.Equal("Hasan Âli Yücel klasikler dizisi", result.Candidate?.SeriesTitle);
        Assert.Equal("55", result.Candidate?.SeriesNumber);
        Assert.Equal(210, result.Candidate?.HeightMillimetres);
        Assert.Equal("tur", result.Candidate?.Language);
        Assert.Equal("KYGM", result.Candidate?.Provider);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("q=nb%3A9786253841423", handler.Requests[0].Query, StringComparison.Ordinal);
        Assert.Contains("bib=13964844", handler.Requests[1].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lookup_WhenRssHasNoExactItem_DoesNotRequestAnExport()
    {
        var handler = new StubHandler(_ => XmlResponse("<rss><channel /></rss>"));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Lookup_WhenMarcIsNotTheRequestedIsbn_FailsClosed()
    {
        var handler = new StubHandler(request =>
            request.RequestUri?.AbsolutePath.EndsWith("opac-search.pl", StringComparison.Ordinal) == true
                ? XmlResponse(Rss(Isbn, "13964844"))
                : XmlResponse(Marc("9780140449143")));
        var provider = CreateProvider(handler);

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Lookup_WhenXmlContainsDtd_ReturnsStableUnavailable()
    {
        const string malicious = "<!DOCTYPE rss [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><rss><channel>&x;</channel></rss>";
        var provider = CreateProvider(new StubHandler(_ => XmlResponse(malicious)));

        IsbnMetadataProviderResult result = await provider.LookupAsync(
            Isbn,
            TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, result.Status);
    }

    private static KygmIsbnMetadataProvider CreateProvider(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://koha.ekutuphane.gov.tr/"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new KygmIsbnMetadataProvider(
            client,
            Options.Create(new KygmCatalogOptions { Enabled = true }),
            KygmCatalogRequestGate.UnthrottledForTests());
    }

    private static HttpResponseMessage XmlResponse(string xml) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(xml, Encoding.UTF8, "application/xml"),
    };

    private static string Rss(string isbn, string biblioNumber) => $$"""
        <rss xmlns:dc="http://purl.org/dc/elements/1.1/">
          <channel>
            <item>
              <dc:identifier>ISBN:{{isbn}}</dc:identifier>
              <link>http://koha.ekutuphane.gov.tr/cgi-bin/koha/opac-detail.pl?biblionumber={{biblioNumber}}</link>
            </item>
          </channel>
        </rss>
        """;

    private static string Marc(string isbn) => $$"""
        <record xmlns="http://www.loc.gov/MARC21/slim">
          <datafield tag="020"><subfield code="a">{{isbn}}</subfield></datafield>
          <datafield tag="041"><subfield code="a">tur</subfield></datafield>
          <datafield tag="100"><subfield code="a">Seneca, Lucius Annaeus</subfield></datafield>
          <datafield tag="245">
            <subfield code="a">Tanrısal öngörü üzerine :Ruh dinginliği üzerine</subfield>
            <subfield code="c">Seneca; Latince aslından çeviren: C. Cengiz Çevik; editör: Koray Karasulu</subfield>
          </datafield>
          <datafield tag="260">
            <subfield code="b">Türkiye İş Bankası Kültür</subfield>
            <subfield code="c">2025</subfield>
          </datafield>
          <datafield tag="300"><subfield code="a">144 s</subfield><subfield code="c">21 cm</subfield></datafield>
          <datafield tag="490"><subfield code="a">Hasan Âli Yücel klasikler dizisi</subfield><subfield code="v">55</subfield></datafield>
        </record>
        """;

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        internal List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri ?? throw new InvalidOperationException());
            return Task.FromResult(responder(request));
        }
    }
}
