using System.Net;
using System.Text.Json;
using Xunit;

namespace Legivum.Api.IntegrationTests;

public sealed class YearlyGoalIntegrationTests(AssistantTestInstance instance)
    : IClassFixture<AssistantTestInstance>
{
    private static readonly int ThisYear = DateTime.UtcNow.Year;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Goal_IsPrivateReplaceableAndRemovable()
    {
        await AssertGoalAsync(instance.Owner, ThisYear, target: null, finished: 0, revision: null);

        // The goal for the new year is set before it begins.
        await SetAsync(ThisYear + 1, new { targetBooks = 24 }, HttpStatusCode.OK);
        await AssertGoalAsync(instance.Owner, ThisYear + 1, target: 24, finished: 0, revision: 1);
        await AssertGoalAsync(instance.Owner, ThisYear, target: null, finished: 0, revision: null);
        await AssertGoalAsync(instance.Guest, ThisYear + 1, target: null, finished: 0, revision: null);

        // The same request again, as after a lost answer, and one that does not
        // know what it replaces.
        await SetAsync(ThisYear + 1, new { targetBooks = 24 }, HttpStatusCode.OK);
        await SetAsync(ThisYear + 1, new { targetBooks = 30 }, HttpStatusCode.Conflict);
        await SetAsync(ThisYear + 1, new { targetBooks = 30, expectedRevision = 1 }, HttpStatusCode.OK);
        await AssertGoalAsync(instance.Owner, ThisYear + 1, target: 30, finished: 0, revision: 2);

        await RemoveAsync(ThisYear + 1, expectedRevision: 1, HttpStatusCode.Conflict);
        await RemoveAsync(ThisYear + 1, expectedRevision: 2, HttpStatusCode.NoContent);
        await RemoveAsync(ThisYear + 1, expectedRevision: 2, HttpStatusCode.NoContent);
        await AssertGoalAsync(instance.Owner, ThisYear + 1, target: null, finished: 0, revision: null);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Goal_CountsTheReadingsFinishedInThatYear()
    {
        const int year = 2023;
        await RecordAsync(new { finishedOn = "2023-01-01" });
        await RecordAsync(new { finishedOn = "2023-12-31" });
        await RecordAsync(new { finishedYear = 2023 });
        Guid moved = await RecordAsync(new { finishedOn = "2022-12-31" });
        await RecordAsync(new { finishedOn = "2024-01-01" });
        // Nobody knows when, so it belongs to no year.
        await RecordAsync(new { });
        await AssertGoalAsync(instance.Owner, year, target: null, finished: 3, revision: null);
        await AssertGoalAsync(instance.Guest, year, target: null, finished: 0, revision: null);

        // Correcting a reading corrects the goal; one in the trash counts nowhere.
        using HttpClient http = instance.CreateClient();
        using (await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/reading-attempts/{moved:D}/history",
                new { expectedRevision = 2, status = "Completed", startedOn = (string?)null, finishedOn = "2023-06-01" }),
            HttpStatusCode.OK,
            Cancellation))
        {
        }
        await AssertGoalAsync(instance.Owner, year, target: null, finished: 4, revision: null);
        using (await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Post,
                $"/api/v1/reading-attempts/{moved:D}/trash",
                new { expectedRevision = 3 }),
            HttpStatusCode.OK,
            Cancellation))
        {
        }
        await AssertGoalAsync(instance.Owner, year, target: null, finished: 3, revision: null);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Goal_RefusesWhatMakesNoSense()
    {
        await SetAsync(ThisYear, new { targetBooks = 0 }, HttpStatusCode.BadRequest);
        await SetAsync(ThisYear, new { targetBooks = 1001 }, HttpStatusCode.BadRequest);
        await SetAsync(ThisYear + 3, new { targetBooks = 10 }, HttpStatusCode.BadRequest);
        await SetAsync(1899, new { targetBooks = 10 }, HttpStatusCode.BadRequest);

        using HttpClient http = instance.CreateClient();
        using HttpResponseMessage stranger = await http.GetAsync($"/api/v1/reading-goals/{ThisYear}", Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        using HttpRequestMessage forged = AssistantTestInstance.Mutation(
            instance.Owner, HttpMethod.Put, $"/api/v1/reading-goals/{ThisYear}", new { targetBooks = 10 });
        forged.Headers.Remove("X-CSRF-Token");
        using HttpResponseMessage refused = await http.SendAsync(forged, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    private async Task AssertGoalAsync(
        TestAccount account,
        int year,
        int? target,
        int finished,
        int? revision)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument goal = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(account, HttpMethod.Get, $"/api/v1/reading-goals/{year}"),
            HttpStatusCode.OK,
            Cancellation);
        Assert.Equal(year, goal.RootElement.GetProperty("year").GetInt32());
        Assert.Equal(target, NumberOrNull(goal, "targetBooks"));
        Assert.Equal(finished, goal.RootElement.GetProperty("finishedBooks").GetInt32());
        Assert.Equal(revision, NumberOrNull(goal, "revision"));
    }

    private static int? NumberOrNull(JsonDocument body, string property) =>
        body.RootElement.GetProperty(property) is { ValueKind: JsonValueKind.Number } value
            ? value.GetInt32()
            : null;

    private async Task SetAsync(int year, object body, HttpStatusCode expected)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument _ = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Put, $"/api/v1/reading-goals/{year}", body),
            expected,
            Cancellation);
    }

    private async Task RemoveAsync(int year, int expectedRevision, HttpStatusCode expected)
    {
        using HttpClient http = instance.CreateClient();
        using JsonDocument _ = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(
                instance.Owner,
                HttpMethod.Delete,
                $"/api/v1/reading-goals/{year}?expectedRevision={expectedRevision}"),
            expected,
            Cancellation);
    }

    private async Task<Guid> RecordAsync(object finish)
    {
        var body = JsonSerializer.SerializeToNode(finish)!.AsObject();
        body["targetKind"] = "LibraryCatalogEntry";
        body["targetId"] = instance.PrivateBook.CatalogEntryId;
        body["copyId"] = instance.PrivateBook.CopyId;
        body["status"] = "Completed";
        using HttpClient http = instance.CreateClient();
        using JsonDocument created = await AssistantTestInstance.SendAsync(
            http,
            AssistantTestInstance.Mutation(instance.Owner, HttpMethod.Post, "/api/v1/readings", body),
            HttpStatusCode.Created,
            Cancellation);
        // The attempt recorded last comes first.
        return created.RootElement.GetProperty("attempts")[0].GetProperty("id").GetGuid();
    }
}
