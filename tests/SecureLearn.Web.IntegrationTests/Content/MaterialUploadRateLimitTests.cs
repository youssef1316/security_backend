using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>The <c>upload</c> rate-limit policy on the material upload route (the limit is lowered to 2 for the test).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class MaterialUploadRateLimitTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    protected override IDictionary<string, string?>? ExtraSettings => new Dictionary<string, string?>
    {
        ["RateLimiting:Upload:PermitLimit"] = "2",
        ["RateLimiting:Upload:WindowSeconds"] = "600",
    };

    [DbFact]
    public async Task The_third_upload_in_the_window_is_429_and_stores_nothing()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var first = await UploadAsync(ta, OfferingId, "a.pdf", PdfBytes("1"));
        using var second = await UploadAsync(ta, OfferingId, "b.pdf", PdfBytes("2"));
        using var third = await UploadAsync(ta, OfferingId, "c.pdf", PdfBytes("3"));

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        third.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        third.Headers.Contains("Retry-After").ShouldBeTrue();
        (await MaterialsAsync()).Length.ShouldBe(2);
        StoredFiles().Length.ShouldBe(2);
    }

    [DbFact]
    public async Task Listing_and_downloading_are_not_counted_by_the_upload_limit()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);

        for (var i = 0; i < 5; i++)
        {
            using var list = await ta.GetAsync($"/api/offerings/{OfferingId}/materials");
            using var download = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            download.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }
}
