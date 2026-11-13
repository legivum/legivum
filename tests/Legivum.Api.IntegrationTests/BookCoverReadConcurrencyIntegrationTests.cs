using System.Net;
using Legivum.Modules.Media.Features.Covers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed partial class BookCoverIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConcurrentCoverReads_ShareBarrierWhileMutationsRemainExcluded()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var files = new FaultInjectingCoverStore(factory.Services.GetRequiredService<ICoverObjectStore>())
        {
            PauseRead = true,
        };
        using WebApplicationFactory<Program> host = WithCoverStore(files);
        using HttpClient client = CreateCoverClient(host);
        (_, string cookie, string csrf) = await CompleteSetupAsync(client, timeout.Token);
        Guid libraryId = await CreateLibraryAsync(client, cookie, csrf, timeout.Token);
        Guid entryId = await AddBookAsync(client, libraryId, cookie, csrf, timeout.Token);
        string path = $"/api/v1/libraries/{libraryId:D}/catalog-entries/{entryId:D}/cover";
        using (HttpResponseMessage uploaded = await PutAsync(client, path, cookie, csrf,
                   Guid.NewGuid(), 0, CreatePng(SKColors.Red), "image/png", timeout.Token))
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Task<HttpResponseMessage> first = GetAsync(client, path + "/content", cookie, timeout.Token);
        await files.ReadStarted.Task.WaitAsync(timeout.Token);
        try
        {
            Task<HttpResponseMessage>[] reads = Enumerable.Range(0, 12)
                .Select(index => GetAsync(client, path + (index % 2 == 0 ? "" : "/content"), cookie, timeout.Token))
                .ToArray();
            foreach (HttpResponseMessage response in await Task.WhenAll(reads))
            {
                using (response)
                {
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    AssertPrivateHeaders(response);
                }
            }
            using HttpResponseMessage blocked = await DeleteAsync(client, path, cookie, csrf,
                Guid.NewGuid(), 1, timeout.Token);
            await AssertProblemAsync(blocked, HttpStatusCode.ServiceUnavailable,
                "legivum.media.cover_unavailable", timeout.Token);
        }
        finally { files.Continue.TrySetResult(); }
        using HttpResponseMessage completed = await first;
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        using HttpResponseMessage removed = await DeleteAsync(client, path, cookie, csrf,
            Guid.NewGuid(), 1, timeout.Token);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
    }
}
