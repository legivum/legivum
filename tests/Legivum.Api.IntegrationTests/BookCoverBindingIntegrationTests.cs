using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task PromotionAndSharedReuse_KeepCoversPrivateToEachLibraryBinding()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using HttpClient client = CreateCoverClient(factory);
        (_, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid firstLibrary = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid secondLibrary = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid firstEntry = await AddBookAsync(client, firstLibrary, cookie, csrf, timeout.Token);
        string firstPath = $"/api/v1/libraries/{firstLibrary:D}/catalog-entries/{firstEntry:D}/cover";
        using (HttpResponseMessage uploaded = await PutAsync(client, firstPath, cookie, csrf,
                   Guid.NewGuid(), 0, CreatePng(SKColors.Red), "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        }
        byte[] firstBytes;
        using (HttpResponseMessage content = await GetAsync(client, firstPath + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
            firstBytes = await content.Content.ReadAsByteArrayAsync(timeout.Token);
        }

        Guid sharedEdition;
        using (var request = new HttpRequestMessage(HttpMethod.Post,
                   $"/api/v1/libraries/{firstLibrary:D}/catalog-entries/{firstEntry:D}/promote"))
        {
            AddHeaders(request, cookie, csrf, Guid.NewGuid());
            using HttpResponseMessage promoted = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.Created, promoted.StatusCode);
            using JsonDocument body = await ReadJsonAsync(promoted, timeout.Token);
            sharedEdition = body.RootElement.GetProperty("sharedEditionId").GetGuid();
        }
        await AssertCoverBytesAsync(client, firstPath, cookie, firstBytes, timeout.Token);

        Guid secondEntry;
        using (var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/libraries/{secondLibrary:D}/books/from-shared")
        {
            Content = JsonContent.Create(new { sharedEditionId = sharedEdition, copyMedium = "Physical" }),
        })
        {
            AddHeaders(request, cookie, csrf, Guid.NewGuid());
            using HttpResponseMessage reused = await client.SendAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.Created, reused.StatusCode);
            using JsonDocument body = await ReadJsonAsync(reused, timeout.Token);
            secondEntry = body.RootElement.GetProperty("catalogEntryId").GetGuid();
        }
        string secondPath = $"/api/v1/libraries/{secondLibrary:D}/catalog-entries/{secondEntry:D}/cover";
        using (HttpResponseMessage empty = await GetAsync(client, secondPath, cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            using JsonDocument body = await ReadJsonAsync(empty, timeout.Token);
            Assert.False(body.RootElement.GetProperty("present").GetBoolean());
            Assert.Equal(0, body.RootElement.GetProperty("revision").GetInt64());
        }
        using (HttpResponseMessage missing = await GetAsync(client, secondPath + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
        using (HttpResponseMessage mismatch = await GetAsync(client,
                   $"/api/v1/libraries/{secondLibrary:D}/catalog-entries/{firstEntry:D}/cover/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.NotFound, mismatch.StatusCode);
        }
        using (HttpResponseMessage uploaded = await PutAsync(client, secondPath, cookie, csrf,
                   Guid.NewGuid(), 0, CreatePng(SKColors.Blue), "image/png", timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        }
        using (HttpResponseMessage content = await GetAsync(client, secondPath + "/content", cookie, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, content.StatusCode);
            Assert.NotEqual(firstBytes, await content.Content.ReadAsByteArrayAsync(timeout.Token));
        }
        await AssertCoverBytesAsync(client, firstPath, cookie, firstBytes, timeout.Token);
    }
}
