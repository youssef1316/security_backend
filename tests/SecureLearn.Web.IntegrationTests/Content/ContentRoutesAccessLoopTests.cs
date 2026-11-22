using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>
/// The S8 "Students Admin / System Admin get 403 on every content route" loop, now over the real S9 routes (it also covers
/// the Course Director, who may do nothing with course content, SoD). One pass over every route; nothing may change.
/// The submission and grade routes (S10) are in <c>Grading/GradingRoutesAccessLoopTests</c>.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class ContentRoutesAccessLoopTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    [DbFact]
    public async Task Students_admin_system_admin_and_course_director_get_403_on_every_course_content_route()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var materialId = await UploadPdfOkAsync(ta, OfferingId);
        using var assignment = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments",
            new { title = "A", dueAt = Factory.Clock.UtcNow.AddDays(3).ToString("O"), maxMark = 10 });
        var assignmentId = (await Auth.ApiClient.ReadAsync(assignment)).GetProperty("id").GetGuid();
        using var announcement = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", new { title = "N", body = "B" });
        var announcementId = (await Auth.ApiClient.ReadAsync(announcement)).GetProperty("id").GetGuid();
        var (systemAdmin, _) = await NewAdminAsync();

        var o = OfferingId;
        var body = new { title = "T", body = "B", dueAt = Factory.Clock.UtcNow.AddDays(3).ToString("O"), maxMark = 10 };
        (HttpMethod Method, string Url)[] routes =
        [
            (HttpMethod.Get, $"/api/offerings/{o}/materials"),
            (HttpMethod.Get, $"/api/offerings/{o}/materials/{materialId}/download"),
            (HttpMethod.Delete, $"/api/offerings/{o}/materials/{materialId}"),
            (HttpMethod.Get, $"/api/offerings/{o}/assignments"),
            (HttpMethod.Post, $"/api/offerings/{o}/assignments"),
            (HttpMethod.Put, $"/api/offerings/{o}/assignments/{assignmentId}"),
            (HttpMethod.Get, $"/api/offerings/{o}/announcements"),
            (HttpMethod.Post, $"/api/offerings/{o}/announcements"),
            (HttpMethod.Delete, $"/api/offerings/{o}/announcements/{announcementId}"),
        ];

        foreach (var (role, client) in new[] { ("students admin", Sa), ("system admin", systemAdmin), ("course director", Director) })
        {
            foreach (var (method, url) in routes)
            {
                using var response = await client.SendAsync(method, url, method == HttpMethod.Get || method == HttpMethod.Delete ? null : body);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{role} {method} {url}");
            }

            using var upload = await UploadAsync(client, o, "x.pdf", PdfBytes());
            upload.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{role} upload");
        }

        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldBeNull();
        StoredFiles().ShouldHaveSingleItem();
    }
}
