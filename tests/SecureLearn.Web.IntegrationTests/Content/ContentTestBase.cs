using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Enrolments;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>
/// Helpers for the course content (S9) tests: two offerings (A = <c>OfferingId</c>, B = <c>OfferingB</c>) made through the real
/// API, staff and students linked the real way (Course Director assigns, Students Admin enrols), and a multipart upload helper.
/// The app uses a throw-away storage root inside the test output folder (deleted afterwards) and a small size limit
/// (<see cref="TestMaxBytes"/>) so the oversize tests stay fast.
/// </summary>
public abstract class ContentTestBase(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    protected const long TestMaxBytes = 64 * 1024;

    protected string UploadRoot { get; } = Path.Combine(AppContext.BaseDirectory, "upload-tests", Guid.NewGuid().ToString("N"));

    protected Guid OfferingB { get; private set; }

    /// <summary>Extra app settings for one test class (for example a tiny upload rate limit).</summary>
    protected virtual IDictionary<string, string?>? ExtraSettings => null;

    protected override IDictionary<string, string?>? Settings
    {
        get
        {
            var settings = new Dictionary<string, string?>
            {
                ["Uploads:RootPath"] = UploadRoot,
                ["Uploads:MaxBytes"] = TestMaxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            foreach (var pair in ExtraSettings ?? new Dictionary<string, string?>())
            {
                settings[pair.Key] = pair.Value;
            }

            return settings;
        }
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        var secondCourse = await CreateCourseAsync(Director, "CS102");
        OfferingB = await CreateOfferingAsync(Director, secondCourse);
    }

    public override Task DisposeAsync()
    {
        var task = base.DisposeAsync();
        try
        {
            if (Directory.Exists(UploadRoot))
            {
                Directory.Delete(UploadRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best effort: a locked temp file must not fail a test run.
        }

        return task;
    }

    // ---------- people ----------

    /// <summary>A TA (global marker + course row on each given offering, through the Course Director API), signed in.</summary>
    protected async Task<(ApiClient Client, Guid Id)> NewStaffAsync(string email, string role, params Guid[] offerings)
    {
        var id = await NewStaffCandidateAsync(email, role);
        foreach (var offering in offerings)
        {
            await AssignStaffOkAsync(id, role, offering);
        }

        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id);
    }

    /// <summary>A student enrolled (active) on each given offering by the Students Admin, signed in. Also returns the enrolment ids.</summary>
    protected async Task<(ApiClient Client, Guid Id, Guid[] Enrolments)> NewEnrolledStudentAsync(string email, params Guid[] offerings)
    {
        var id = await NewStudentAsync(email);
        var enrolments = new List<Guid>();
        foreach (var offering in offerings)
        {
            enrolments.Add(await EnrolOkAsync(id, offering));
        }

        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id, [.. enrolments]);
    }

    // ---------- files ----------

    protected static byte[] PdfBytes(string extra = "") =>
        Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\n" + extra + "%%EOF\n");

    protected static byte[] PngBytes() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    protected static byte[] ExeBytes() =>
        [.. "MZ"u8.ToArray(), .. new byte[64]];

    protected static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    protected static MultipartFormDataContent Multipart(
        string? fileName, byte[]? file, string? title = null, string? visibleFrom = null, string fileField = "file",
        string? week = null, string? hidden = null)
    {
        var content = new MultipartFormDataContent();
        if (title is not null)
        {
            content.Add(new StringContent(title, Encoding.UTF8), "title");
        }

        if (visibleFrom is not null)
        {
            content.Add(new StringContent(visibleFrom, Encoding.UTF8), "visibleFrom");
        }

        if (week is not null)
        {
            content.Add(new StringContent(week, Encoding.UTF8), "week");
        }

        if (hidden is not null)
        {
            content.Add(new StringContent(hidden, Encoding.UTF8), "hidden");
        }

        if (file is not null)
        {
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(part, fileField, fileName ?? "upload.bin");
        }

        return content;
    }

    protected static async Task<HttpResponseMessage> UploadAsync(
        ApiClient client, Guid offeringId, string fileName, byte[] bytes, string? title = null, string? visibleFrom = null, bool withCsrf = true,
        string? week = null, string? hidden = null)
    {
        // Awaited inside the using: the body must stay alive until the request has been sent.
        using var content = Multipart(fileName, bytes, title, visibleFrom, week: week, hidden: hidden);
        return await client.SendContentAsync(HttpMethod.Post, $"/api/offerings/{offeringId}/materials", content, withCsrf);
    }

    /// <summary>Uploads a valid PDF (asserts 201) and returns the material id.</summary>
    protected static async Task<Guid> UploadPdfOkAsync(
        ApiClient client, Guid offeringId, string title = "Lecture 1", string? visibleFrom = null, string? week = null, string? hidden = null)
    {
        using var response = await UploadAsync(client, offeringId, "lecture.pdf", PdfBytes(), title, visibleFrom, week: week, hidden: hidden);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    // ---------- database / disk ----------

    protected Task<CourseMaterial[]> MaterialsAsync() =>
        QueryAsync(async db => await db.CourseMaterials.IgnoreQueryFilters().AsNoTracking().ToArrayAsync());

    protected Task<AuditLog[]> AuditRowsAsync(string action) =>
        QueryAsync(async db => await db.AuditLogs.AsNoTracking().Where(a => a.Action == action).OrderBy(a => a.Id).ToArrayAsync());

    /// <summary>Every file below the storage root except the (empty) staging area, as paths relative to the root.</summary>
    protected string[] StoredFiles() =>
        Directory.Exists(UploadRoot)
            ? [.. Directory.EnumerateFiles(UploadRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(UploadRoot, f))
                .Where(f => !f.StartsWith(".staging", StringComparison.Ordinal))]
            : [];

    protected string[] StagedFiles() =>
        Directory.Exists(Path.Combine(UploadRoot, ".staging"))
            ? [.. Directory.EnumerateFiles(Path.Combine(UploadRoot, ".staging"))]
            : [];

    protected static JsonElement Field(JsonElement element, string name) => element.GetProperty(name);

    protected static string AuditValue(AuditLog row, string name)
    {
        var value = JsonDocument.Parse(row.NewValues!).RootElement.GetProperty(name);
        return value.ValueKind == JsonValueKind.Null ? string.Empty : value.ToString();
    }
}
