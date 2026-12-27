using System.Formats.Asn1;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Legivum.Modules.Intake.Contracts;
using Legivum.Modules.Intake.Infrastructure;
using Xunit;

namespace Legivum.Intake.UnitTests;

public sealed class LibraryCatalogSourceTests
{
    private static readonly LibraryCatalogOptions Options = new()
    {
        Name = "City Library",
        Host = "127.0.0.1",
        Database = "books",
    };

    private static readonly byte[] Simyaci = Marc(
        ("008", "240522s2021    tu            000 0 tur d"),
        ("020", "  \u001fa9789750726439 (paperback)"),
        ("100", "1 \u001faCoelho, Paulo,\u001fd1947-\u001feauthor."),
        ("245", "10\u001faSimyacı :\u001fbroman /\u001fcPaulo Coelho ; çeviri Özdemir İnce."),
        ("250", "  \u001fa155. baskı."),
        ("264", " 1\u001faİstanbul :\u001fbCan Yayınları,\u001fc2021."),
        ("300", "  \u001fa188 pages ;\u001fc20 cm."),
        ("490", "0 \u001faÇağdaş dünya yazarları ;\u001fv12"),
        ("700", "1 \u001faİnce, Özdemir,\u001fd1936-\u001fetranslator."),
        ("700", "1 \u001faAlpan, Cem,\u001feeditor."));

    [Fact]
    public async Task Search_MapsTheLibraryRecordOntoABook()
    {
        await using var catalog = new FakeCatalog(Simyaci);

        IReadOnlyList<IntakeBookCandidate>? found = await catalog.Source().SearchAsync(
            ["Simyacı", "Coelho"],
            TestContext.Current.CancellationToken);

        IntakeBookCandidate book = Assert.Single(found!);
        Assert.Equal("Simyacı", book.Title);
        Assert.Equal("roman", book.Subtitle);
        Assert.Equal(["Paulo Coelho"], book.Authors);
        Assert.Equal(["Özdemir İnce"], book.Translators);
        Assert.Equal("Can Yayınları", book.Publisher);
        Assert.Equal("İstanbul", book.PublicationPlace);
        Assert.Equal(2021, book.PublicationYear);
        Assert.Equal(188, book.PageCount);
        Assert.Equal(155, book.EditionNumber);
        Assert.Equal("155. baskı", book.EditionStatement);
        Assert.Equal("tur", book.EditionLanguage);
        Assert.Equal("9789750726439", book.Isbn);
        Assert.Equal("City Library", book.Provider);
        Assert.Equal("Çağdaş dünya yazarları", book.SeriesTitle);
        Assert.Equal("12", book.SeriesNumber);
        Assert.Equal(200, book.HeightMillimetres);
        Assert.Contains("Simyacı", catalog.SearchText, StringComparison.Ordinal);
        Assert.Contains("Coelho", catalog.SearchText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("İstanbul :", "İstanbul")]
    [InlineData("[Ankara] :", "Ankara")]
    [InlineData("St. Louis :", "St. Louis")]
    [InlineData("Yalova", "Yalova")]
    [InlineData("[S.l.] :", null)]
    [InlineData("[S. l. :", null)]
    [InlineData("[Y.y.] :", null)]
    [InlineData("[Place of publication not identified] :", null)]
    [InlineData(null, null)]
    public void Place_KeepsOnlyAKnownPlace(string? value, string? expected) =>
        Assert.Equal(expected, LibraryCatalogSource.Place(value));

    [Fact]
    public async Task Lookup_AcceptsOnlyTheRequestedIsbn()
    {
        await using var catalog = new FakeCatalog(Simyaci);

        IsbnMetadataProviderResult match = await catalog.Source().LookupAsync(
            "9789750726439", TestContext.Current.CancellationToken);
        IsbnMetadataProviderResult other = await catalog.Source().LookupAsync(
            "9789753638029", TestContext.Current.CancellationToken);

        Assert.Equal(IsbnMetadataProviderStatus.Found, match.Status);
        Assert.Equal("Simyacı", match.Candidate!.Title);
        Assert.Equal(IsbnMetadataProviderStatus.NotFound, other.Status);
    }

    [Fact]
    public async Task Search_ReturnsNothingWhenTheLibraryHasNoMatch()
    {
        await using var catalog = new FakeCatalog();

        Assert.Empty((await catalog.Source().SearchAsync(
            ["yok"], TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Search_SaysWhenTheLibraryCannotBeAsked()
    {
        await using var refusing = new FakeCatalog(Simyaci) { Refuses = true };
        Assert.Null(await refusing.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken));

        await using var garbled = new FakeCatalog(Simyaci) { Reply = "HTTP/1.1 400\r\n\r\n"u8.ToArray() };
        Assert.Null(await garbled.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken));

        var gone = new FakeCatalog();
        LibraryCatalogSource source = gone.Source();
        await gone.DisposeAsync();
        Assert.Null(await source.SearchAsync(["x"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Search_ReadsMessagesThatArriveInPieces()
    {
        await using var catalog = new FakeCatalog(Simyaci, Simyaci, Simyaci) { PieceSize = 7 };

        Assert.Equal(3, (await catalog.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken))!.Count);
    }

    [Fact]
    public async Task Search_SurvivesACountTooLargeToBeTrue()
    {
        await using var catalog = new FakeCatalog(Simyaci) { Count = 1L << 40 };

        Assert.Single((await catalog.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Search_TreatsAMissingPromisedRecordAsAFailure()
    {
        await using var catalog = new FakeCatalog { Count = 3, Diagnoses = true };

        Assert.Null(await catalog.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Lookup_FindsAnIsbnWhereverTheRecordListsIt()
    {
        await using var catalog = new FakeCatalog(Marc(
            ("020", "  \u001fa9755106820"),
            ("020", "  \u001fa9789750726439 (karton kapak)"),
            ("245", "10\u001faSimyacı")));

        foreach (string isbn in new[] { "9789755106823", "9755106820", "9789750726439" })
        {
            IsbnMetadataProviderResult result = await catalog.Source().LookupAsync(
                isbn, TestContext.Current.CancellationToken);
            Assert.Equal(IsbnMetadataProviderStatus.Found, result.Status);
            Assert.Equal(isbn, result.Candidate!.Isbn);
        }
    }

    [Fact]
    public async Task Search_KeepsGoodRecordsBesideBadOnesAndSkipsFilms()
    {
        byte[] film = Marc(("245", "00\u001faSimyacı [film]"));
        film[6] = (byte)'g';
        byte[] odd = Marc(("245", "00\u001faSimyacı\uFFFE"));
        await using var catalog = new FakeCatalog([1, 2, 3], film, odd, Simyaci);

        IReadOnlyList<IntakeBookCandidate>? found = await catalog.Source().SearchAsync(
            ["Simyacı"], TestContext.Current.CancellationToken);

        Assert.Equal(["Simyacı", "Simyacı"], found!.Select(book => book.Title));
    }

    [Fact]
    public void Record_WhoseEntriesShareTheSameBytes_IsRefused()
    {
        byte[] content = Encoding.ASCII.GetBytes("10\u001fa" + new string('x', 9_000) + '\u001e');
        string directory = string.Concat(Enumerable.Repeat(
            string.Create(CultureInfo.InvariantCulture, $"245{content.Length:D4}00000"), 900)) + '\u001e';
        byte[] head = Encoding.ASCII.GetBytes(string.Create(
            CultureInfo.InvariantCulture, $"99999nam a22{24 + directory.Length:D5} i 4500{directory}"));

        Assert.Null(MarcRecord.TryParse([.. head, .. content]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("00000nam a2299999 i 4500")]
    [InlineData("00080nam  2200049 i 4500245000500000\u001e")]
    public void Record_ThatIsMalformedOrNotUnicode_IsSkipped(string text) =>
        Assert.Null(MarcRecord.TryParse(Encoding.UTF8.GetBytes(text)));

    private static byte[] Marc(params (string Tag, string Content)[] fields)
    {
        var directory = new StringBuilder();
        using var data = new MemoryStream();
        foreach ((string tag, string content) in fields)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content + '\u001e');
            directory.Append(tag).Append(CultureInfo.InvariantCulture, $"{bytes.Length:D4}{data.Length:D5}");
            data.Write(bytes);
        }
        directory.Append('\u001e');
        data.WriteByte(0x1d);
        int start = 24 + directory.Length;
        byte[] head = Encoding.ASCII.GetBytes(
            $"{start + data.Length:D5}nam a22{start:D5} i 4500{directory}");
        return [.. head, .. data.ToArray()];
    }

    // Speaks just enough of the protocol to answer one search per connection.
    private sealed class FakeCatalog : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly byte[][] records;
        private readonly Task serving;

        internal FakeCatalog(params byte[][] records)
        {
            this.records = records;
            listener.Start();
            serving = ServeAsync();
        }

        internal bool Refuses { get; init; }
        internal bool Diagnoses { get; init; }
        internal long? Count { get; init; }
        internal byte[]? Reply { get; init; }
        internal int PieceSize { get; init; } = int.MaxValue;
        internal string SearchText { get; private set; } = string.Empty;

        internal LibraryCatalogSource Source()
        {
            var options = new LibraryCatalogOptions
            {
                Name = Options.Name,
                Host = Options.Host,
                Database = Options.Database,
                Port = ((IPEndPoint)listener.LocalEndpoint).Port,
            };
            return new LibraryCatalogSource(
                new Z3950Client(options),
                options,
                LibraryCatalogRequestGate.UnthrottledForTests());
        }

        public async ValueTask DisposeAsync()
        {
            listener.Stop();
            await serving;
            listener.Dispose();
        }

        private async Task ServeAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync();
                }
                catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }
                using (client)
                {
                    try
                    {
                        await AnswerAsync(client.GetStream());
                    }
                    catch (IOException)
                    {
                        // The client may hang up as soon as it has its answer.
                    }
                }
            }
        }

        private async Task AnswerAsync(NetworkStream stream)
        {
            var buffer = new byte[4096];
            while (true)
            {
                int read = await stream.ReadAsync(buffer);
                if (read == 0)
                {
                    return;
                }
                int request = buffer[0] == 0xbf ? buffer[1] : buffer[0] & 0x1f;
                if (request == 22)
                {
                    SearchText = Encoding.UTF8.GetString(buffer, 0, read);
                }
                byte[] answer = Reply ?? request switch
                {
                    20 => Message(21, writer => writer.WriteBoolean(!Refuses, Tag(12))),
                    22 => Message(23, writer =>
                    {
                        writer.WriteInteger(Count ?? records.Length, Tag(23));
                        writer.WriteBoolean(true, Tag(22));
                    }),
                    _ when Diagnoses => Message(25, writer =>
                    {
                        using (writer.PushSequence(Tag(130)))
                        {
                            writer.WriteInteger(14);
                        }
                    }),
                    _ => Message(25, WriteRecords),
                };
                for (int sent = 0; sent < answer.Length; sent += PieceSize)
                {
                    await stream.WriteAsync(answer.AsMemory(sent, Math.Min(PieceSize, answer.Length - sent)));
                    if (PieceSize < answer.Length)
                    {
                        await Task.Delay(1);
                    }
                    if (PieceSize == int.MaxValue)
                    {
                        break;
                    }
                }
            }
        }

        private void WriteRecords(AsnWriter writer)
        {
            using (writer.PushSequence(Tag(28)))
            {
                foreach (byte[] record in records)
                {
                    var external = new AsnWriter(AsnEncodingRules.BER);
                    external.WriteObjectIdentifier("1.2.840.10003.5.10");
                    external.WriteOctetString(record, Tag(1));
                    using (writer.PushSequence())
                    using (writer.PushSequence(Tag(1)))
                    using (writer.PushSequence(Tag(1)))
                    {
                        writer.WriteEncodedValue(Wrap(0x28, external.Encode()));
                    }
                }
            }
        }

        private static byte[] Wrap(byte tag, byte[] content) =>
            [tag, 0x82, (byte)(content.Length >> 8), (byte)content.Length, .. content];

        private static byte[] Message(int tag, Action<AsnWriter> write)
        {
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence(Tag(tag)))
            {
                write(writer);
            }
            return writer.Encode();
        }

        private static Asn1Tag Tag(int value) => new(TagClass.ContextSpecific, value);
    }
}
