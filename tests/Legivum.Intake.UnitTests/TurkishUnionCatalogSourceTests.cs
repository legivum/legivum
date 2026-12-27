using System.Net;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class TurkishUnionCatalogSourceTests
{
    private const string Isbn = "9786050212419";

    // Shortened from the site: the record also stands, escaped, in a script.
    private const string Details = """
        <script>var x = '<pre style="font-family: Courier;">\nLDR 00781nam a2200277 a 4500\n020    $a 1\n</pre>';</script>
        <pre style="font-family: Courier;">
        LDR 00781nam a2200277 a 4500
        005 20260609000000.0
        008 260609s2026$$$$tu#$r01###$$$$#tur u
        020    $a 9786050212419
        041 0  $a tur
        100 1  $a Kutach, Douglas
        245 1  $a Nedensellik &amp; Neden $c Douglas Kutach ; İngilizceden çeviren: Alper Bilgehan
               Yardımcı
        260  1 $a İstanbul $b Say Yayınları $c 2026
        264  1 $a İstanbul : $b Say Yayınları, $c 2026.
        300    $a 227 s. ; $c 21 cm.
        490 1  $a Say Yayınları ; $v 1200
        490 1  $a Felsefe. Anahtar kavramlar
        </pre>
        """;

    private const string List = """
        <td class="result_headers">Kayıt:</td><td>1/2</td>
        <span class="Z3988" title="ctx_ver=Z39.88-2004&amp;rft.genre=book&amp;rft.title=Avustralya%27da+bir+T%C3%BCrk+kad%C4%B1n%C4%B1&amp;rft.isbn=9789754516050&amp;rft.au=%C5%9Eakman%2C+Aynur"></span>
        <span class="Z3988" title="ctx_ver=Z39.88-2004&amp;rft.genre=book&amp;rft.title=Avustralya%27da+bir+T%C3%BCrk+kad%C4%B1n%C4%B1+%3A+an%C4%B1&amp;rft.isbn=9789754516050&amp;rft.date=2021&amp;rft.au=%C5%9Eakman%2C+Aynur"></span>
        """;

    [Fact]
    public async Task Lookup_ReadsTheRecordOnOnePage()
    {
        var site = new Site(_ => Page(Details));

        IsbnMetadataProviderResult result = await site.Source().LookupAsync(
            Isbn, TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        IsbnMetadataProviderCandidate book = result.Candidate!;
        Assert.Equal("Nedensellik & Neden", book.Title);
        Assert.Equal(["Douglas Kutach"], book.Authors);
        Assert.Equal(["Alper Bilgehan Yardımcı"], book.Translators);
        Assert.Equal("Say Yayınları", book.Publisher);
        Assert.Equal("İstanbul", book.PublicationPlace);
        Assert.Equal(2026, book.PublicationYear);
        Assert.Equal(227, book.PageCount);
        Assert.Equal("tur", book.Language);
        Assert.Equal("Ulusal Toplu Katalog", book.Provider);
        Assert.Equal("Felsefe. Anahtar kavramlar", book.SeriesTitle);
        Assert.Null(book.SeriesNumber);
        Assert.Equal(210, book.HeightMillimetres);
        Uri request = Assert.Single(site.Requests);
        Assert.Equal("toplukatalog.tr", request.Host);
        Assert.Contains($"keyword={Isbn}&tokat_search_field=4", request.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("detailed", book.SourceUrl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("9786050212419", true)]
    [InlineData("9786254052248", true)]
    [InlineData("9789750726439", true)]
    [InlineData("9789944881234", true)]
    [InlineData("9755106820", true)]
    [InlineData("9780140449143", false)]
    [InlineData("0140449140", false)]
    [InlineData("9791234567896", false)]
    public async Task Lookup_AsksOnlyAboutTurkishIsbns(string isbn, bool asked)
    {
        var site = new Site(_ => Page("Kayıt Bulunamadı."));

        IsbnMetadataProviderResult result = await site.Source().LookupAsync(
            isbn, TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, result.Status);
        Assert.Equal(asked ? 1 : 0, site.Requests.Count);
    }

    [Fact]
    public async Task Lookup_RefusesARecordOfAnotherBook()
    {
        var site = new Site(_ => Page(Details));

        Assert.Equal(IsbnMetadataProviderStatus.NotFound, (await site.Source().LookupAsync(
            "9789750726439", TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Lookup_UsesTheListWhenTheSiteFailsOnTheDetails()
    {
        var site = new Site(uri => uri.Query.Contains("detailed", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Page(List));

        IsbnMetadataProviderResult result = await site.Source().LookupAsync(
            "9789754516050", TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
        Assert.Equal("Avustralya'da bir Türk kadını", result.Candidate!.Title);
        Assert.Equal("anı", result.Candidate.Subtitle);
        Assert.Equal(["Aynur Şakman"], result.Candidate.Authors);
        Assert.Equal(2021, result.Candidate.PublicationYear);
        Assert.Equal("Ulusal Toplu Katalog", result.Candidate.Provider);
        Assert.Equal(2, site.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "<html>Yeni site</html>")]
    [InlineData(HttpStatusCode.Forbidden, "")]
    [InlineData(HttpStatusCode.Found, "")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    public async Task Lookup_SaysWhenTheSiteCannotBeRead(HttpStatusCode status, string body)
    {
        var site = new Site(_ => Page(body, status));

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, (await site.Source().LookupAsync(
            Isbn, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Lookup_RefusesAPageWithoutEnd()
    {
        var site = new Site(_ => Page(new string('x', TurkishUnionCatalogSource.MaximumResponseBytes + 1)));

        Assert.Equal(IsbnMetadataProviderStatus.Unavailable, (await site.Source().LookupAsync(
            Isbn, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Search_SendsAFewWordsAsData()
    {
        var site = new Site(_ => Page(Details));

        IReadOnlyList<IntakeBookCandidate>? found = await site.Source().SearchAsync(
            ["Nedensellik", "a&cwid=9", "Kutach", "bir", "iki", "üç", "dört"],
            TestContext.Current.CancellationToken);

        Assert.Equal("Nedensellik & Neden", Assert.Single(found!).Title);
        string query = Assert.Single(site.Requests).Query;
        Assert.Contains("keyword=Nedensellik%20a%26cwid%3D9%20Kutach%20bir%20iki%20%C3%BC%C3%A7&", query, StringComparison.Ordinal);
        Assert.Contains("tokat_search_field=1", query, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_WithLibraryHabits_IsReadCautiously()
    {
        // Pages instead of the printing, and a year without its letter.
        MarcRecord record = MarcRecord.TryParseText(
            "\nLDR 00517 am a2200181Ka 4500\n" +
            "008 180801s        tu     g      010 1 tur d\n" +
            "020    $a  9789750726439\n" +
            "245 10 $a  Simyacı /  $c  Paulo Coelho ; çev.: Özdemir İnce.\n" +
            "250    $a  141 s.\n" +
            "260    $a  İstanbul:  $b  Can Yayıncılık,  $  2017.\n" +
            "300    $a  188 s. ;  $c  20 cm.\n")!;

        IntakeBookCandidate book = LibraryCatalogSource.Map(record, "x")!;

        Assert.Equal("Simyacı", book.Title);
        Assert.Equal(["Özdemir İnce"], book.Translators);
        Assert.Equal("Can Yayıncılık", book.Publisher);
        Assert.Null(book.EditionStatement);
        Assert.Null(book.EditionNumber);
        Assert.Equal(188, book.PageCount);
        Assert.Equal("Print", book.Format);
        Assert.Null(book.PublicationYear);
    }

    [Theory]
    [InlineData("Paulo Coelho ; çeviren Özdemir İnce", "Özdemir İnce")]
    [InlineData("Seneca ; Çeviren: C. Cengiz Çevik ; editör: X", "C. Cengiz Çevik")]
    [InlineData("X ; çev. Ayşe Kaya [ve başkaları]", "Ayşe Kaya")]
    [InlineData("X ; çeviri editörü: Ali Can", null)]
    [InlineData("Kemal Çevik", null)]
    [InlineData("Sevinç Çeviren'in eseri", null)]
    public void Translator_IsReadFromTheStatement(string statement, string? expected)
    {
        IntakeBookCandidate book = LibraryCatalogSource.Map(
            MarcRecord.TryParseText($"LDR 00000nam a22\n245 10 $a Kitap / $c {statement}\n")!,
            "x")!;

        Assert.Equal(expected is null ? [] : [expected], book.Translators);
    }

    [Theory]
    [InlineData("")]
    [InlineData("LDR")]
    [InlineData("245 10 $a Simyacı")]
    public void Text_WithoutALeader_IsNoRecord(string text) =>
        Assert.Null(MarcRecord.TryParseText(text));

    private static HttpResponseMessage Page(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "text/html") };

    private sealed class Site(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        internal List<Uri> Requests { get; } = [];

        internal TurkishUnionCatalogSource Source() => new(
            new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("https://toplukatalog.tr/") },
            TurkishUnionCatalogRequestGate.UnthrottledForTests());

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(answer(request.RequestUri!));
        }
    }
}
