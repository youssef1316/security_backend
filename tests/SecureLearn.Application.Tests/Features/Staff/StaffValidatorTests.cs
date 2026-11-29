using SecureLearn.Application.Features.Courses;
using SecureLearn.Application.Features.Staff;

namespace SecureLearn.Application.Tests.Features.Staff;

public sealed class StaffValidatorTests
{
    private static readonly AssignStaffRequestValidator Assign = new();
    private static readonly StaffDirectoryQueryValidator Directory = new();
    private static readonly CreateCourseRequestValidator Course = new();
    private static readonly CreateOfferingRequestValidator Offering = new();

    [Theory]
    [InlineData("TA", true)]
    [InlineData("Lecturer", true)]
    [InlineData("CourseDirector", false)]
    [InlineData("SystemAdmin", false)]
    [InlineData("Student", false)]
    [InlineData("ta", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_ta_and_lecturer_pass_the_role_allow_list(string? role, bool valid) =>
        Assign.Validate(new AssignStaffRequest(Guid.NewGuid(), role, null)).IsValid.ShouldBe(valid);

    [Fact]
    public void A_user_id_is_required_and_cannot_be_empty()
    {
        Assign.Validate(new AssignStaffRequest(null, "TA", null)).IsValid.ShouldBeFalse();
        Assign.Validate(new AssignStaffRequest(Guid.Empty, "TA", null)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, 1, 20, true)]
    [InlineData("TA", 1, 20, true)]
    [InlineData("Lecturer", 1, 100, true)]
    [InlineData("Student", 1, 20, false)]
    [InlineData("ta", 1, 20, false)]
    [InlineData("TA", 1, 101, false)]
    [InlineData("TA", 0, 20, false)]
    public void Directory_queries_are_limited(string? role, int page, int pageSize, bool valid) =>
        Directory.Validate(new StaffDirectoryQuery(role, null, page, pageSize)).IsValid.ShouldBe(valid);

    [Fact]
    public void A_directory_search_text_cannot_hold_control_characters_or_be_very_long()
    {
        Directory.Validate(new StaffDirectoryQuery(null, "tess\u0000", 1, 20)).IsValid.ShouldBeFalse();
        Directory.Validate(new StaffDirectoryQuery(null, new string('x', 101), 1, 20)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void A_complete_course_request_passes_and_bad_parts_fail()
    {
        Course.Validate(new CreateCourseRequest("CS-101", "Intro", 15, "Basics", null)).IsValid.ShouldBeTrue();
        Course.Validate(new CreateCourseRequest("CS 101", "Intro", 15, null, null)).IsValid.ShouldBeFalse();
        Course.Validate(new CreateCourseRequest("CS101", "Intro", 0, null, null)).IsValid.ShouldBeFalse();
        Course.Validate(new CreateCourseRequest("CS101", "Intro", 121, null, null)).IsValid.ShouldBeFalse();
        Course.Validate(new CreateCourseRequest("CS101", "Intro", 15, null, Guid.Empty)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void An_offering_needs_consecutive_years_one_of_the_two_semesters_and_a_pass_mark_from_0_to_100()
    {
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 1")).IsValid.ShouldBeTrue();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 2", 0m)).IsValid.ShouldBeTrue();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 2", 100m)).IsValid.ShouldBeTrue();
        Offering.Validate(new CreateOfferingRequest("2025/27", "Semester 1")).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Term 1")).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 3")).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "T!")).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", null)).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 1", -1m)).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 1", 100.5m)).IsValid.ShouldBeFalse();
        Offering.Validate(new CreateOfferingRequest("2025/26", "Semester 1", 50.123m)).IsValid.ShouldBeFalse();
    }
}
