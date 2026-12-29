using System.Diagnostics;
using System.Data;
using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Dapper;
using Microsoft.Data.SqlClient;
using RepoDb.Attributes;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var connectionString = LoadConnectionString();
var workbookPath = LocateWorkbook();

static string LoadConnectionString()
{
    var candidates = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
        Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")
    };
    var path = candidates.FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException("appsettings.json was not found next to the program.");
    using var stream = File.OpenRead(path);
    using var document = JsonDocument.Parse(stream);
    return document.RootElement
        .GetProperty("ConnectionStrings")
        .GetProperty("LmsTrainingLab")
        .GetString()!;
}

static string LocateWorkbook()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null)
    {
        var direct = Path.Combine(directory.FullName, "student-updates.xlsx");
        if (File.Exists(direct))
            return direct;

        var sibling = Path.Combine(directory.FullName, "LmsLinq", "student-updates.xlsx");
        if (File.Exists(sibling))
            return sibling;

        directory = directory.Parent;
    }

    throw new FileNotFoundException("student-updates.xlsx was not found next to the program.");
}

static void Header(string number, string header)
{
    Console.WriteLine();
    Console.WriteLine($"--- {number} ---");
    Console.WriteLine(header);
}

static void Row(params object?[] values)
{
    Console.WriteLine(string.Join(" | ", values.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")));
}

using var connection = new SqlConnection(connectionString);

var currentTermId = await connection.ExecuteScalarAsync<int>(
    "SELECT TOP 1 Id FROM delivery.AcademicTerms WHERE Status = @Status ORDER BY StartDate DESC",
    new { Status = 1 });

// D01
Header("D01", "Page | Course Code | Course Title | Credit Hours | Department");

foreach (var page in new[]
         {
             (Page: 1, Department: (string?)"CS", Word: (string?)"data", Hours: (decimal?)3m),
             (Page: 2, Department: (string?)null, Word: (string?)null, Hours: (decimal?)null)
         })
{
    var courses = await LoadCoursePageAsync(connection, page.Department, page.Word, page.Hours, page.Page, 10);
    foreach (var course in courses)
        Row(page.Page, course.Code, course.Title, course.CreditHours, course.DepartmentName);
}

static async Task<IReadOnlyList<CourseRow>> LoadCoursePageAsync(
    SqlConnection connection,
    string? departmentCode,
    string? titleWord,
    decimal? minimumCreditHours,
    int pageNumber,
    int pageSize)
{
    var filters = new DynamicParameters();
    var conditions = new List<string> { "c.IsActive = 1" };

    if (!string.IsNullOrWhiteSpace(departmentCode))
    {
        conditions.Add("d.Code = @DepartmentCode");
        filters.Add("DepartmentCode", departmentCode);
    }

    if (!string.IsNullOrWhiteSpace(titleWord))
    {
        conditions.Add("c.Title LIKE @TitleWord");
        filters.Add("TitleWord", $"%{titleWord}%");
    }

    if (minimumCreditHours.HasValue)
    {
        conditions.Add("c.CreditHours >= @MinimumCreditHours");
        filters.Add("MinimumCreditHours", minimumCreditHours.Value);
    }

    filters.Add("Offset", (pageNumber - 1) * pageSize);
    filters.Add("PageSize", pageSize);

    var sql = $"""
        SELECT c.Code, c.Title, c.CreditHours, d.Name AS DepartmentName
        FROM academic.Courses c
        JOIN academic.Departments d ON d.Id = c.DepartmentId
        WHERE {string.Join(" AND ", conditions)}
        ORDER BY c.Title
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
        """;

    var rows = await connection.QueryAsync<CourseRow>(sql, filters);
    return rows.ToList();
}

// D02
Header("D02", "Output");

Console.WriteLine(await SignInAsync(connection, "staff01@simulation.academy"));
Console.WriteLine(await SignInAsync(connection, "ghost@simulation.academy"));

static async Task<string> SignInAsync(SqlConnection connection, string email)
{
    var user = await connection.QuerySingleOrDefaultAsync<LoginUser>(
        "SELECT Id, FirstName, Status FROM identity.Users WHERE Email = @Email",
        new { Email = email });

    return user is null ? "wrong e-mail or password" : $"welcome {user.FirstName}";
}

// D03
Header("D03", "Run | Step | Output");

for (var run = 1; run <= 2; run++)
{
    var runName = run == 1 ? "first" : "second";

    var existing = await connection.QueryFirstOrDefaultAsync<CourseCheck>(
        "SELECT Id, Code, Title, CreditHours FROM academic.Courses WHERE Code = @Code",
        new { Code = "CS999" });

    long courseId;
    if (existing is null)
    {
        var departmentId = await connection.ExecuteScalarAsync<int>(
            "SELECT Id FROM academic.Departments WHERE Code = @Code",
            new { Code = "CS" });

        courseId = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO academic.Courses (DepartmentId, Code, Title, CreditHours, PassingScore, IsActive, CreatedAtUtc)
            OUTPUT INSERTED.Id
            VALUES (@DepartmentId, @Code, @Title, @CreditHours, @PassingScore, 1, SYSUTCDATETIME())
            """,
            new
            {
                DepartmentId = departmentId,
                Code = "CS999",
                Title = "Cloud Security",
                CreditHours = 3m,
                PassingScore = 60m
            });

        Row(runName, "create", $"created CS999, Id {courseId}");
    }
    else
    {
        courseId = existing.Id;
        Row(runName, "create", $"CS999 already exists (Id {courseId})");
    }

    var updated = await connection.ExecuteAsync(
        """
        UPDATE academic.Courses
        SET Title = @Title, CreditHours = @CreditHours
        WHERE Code = @Code AND (Title <> @Title OR CreditHours <> @CreditHours)
        """,
        new { Code = "CS999", Title = "Cloud Security Engineering", CreditHours = 4m });

    Row(runName, "update", updated == 0 ? "0 rows updated: already up to date" : $"{updated} row updated");

    var verified = await connection.QuerySingleAsync<CourseCheck>(
        "SELECT Id, Code, Title, CreditHours FROM academic.Courses WHERE Code = @Code",
        new { Code = "CS999" });

    Row(runName, "verify", $"{verified.Code} | {verified.Title} | {verified.CreditHours:0.##} h");
}

// D04
Header("D04", "Active Students | Open Sections | Unpaid Invoices");

var dashboard = await connection.QuerySingleAsync<Dashboard>(
    """
    SELECT
        (SELECT COUNT(*)
         FROM identity.StudentProfiles sp
         JOIN identity.Users u ON u.Id = sp.UserId
         WHERE u.Status = @UserStatus) AS ActiveStudents,
        (SELECT COUNT(*)
         FROM delivery.Sections s
         WHERE s.TermId = @TermId AND s.Status = @SectionStatus) AS OpenSections,
        (SELECT COUNT(*)
         FROM finance.Invoices i
         WHERE i.Status = @UnpaidStatus) AS UnpaidInvoices
    """,
    new { UserStatus = 1, TermId = currentTermId, SectionStatus = 1, UnpaidStatus = 1 });

Row(dashboard.ActiveStudents, dashboard.OpenSections, dashboard.UnpaidInvoices);

// D05
Header("D05", "Version | Output");

var slowWatch = Stopwatch.StartNew();
var slowLines = new List<string>();
var slowSections = await connection.QueryAsync<SectionRow>(
    "SELECT * FROM delivery.Sections WHERE TermId = @TermId",
    new { TermId = currentTermId });

foreach (var section in slowSections)
{
    var course = await connection.QueryFirstAsync<CourseRow>(
        "SELECT Id, Code, Title FROM academic.Courses WHERE Id = @Id",
        new { Id = section.CourseId });

    var students = await connection.ExecuteScalarAsync<int>(
        "SELECT COUNT(*) FROM delivery.Enrollments WHERE SectionId = @Id",
        new { Id = section.Id });

    slowLines.Add($"{section.SectionCode} | {course.Code} | {course.Title} | {students}");
}

slowWatch.Stop();

var fastWatch = Stopwatch.StartNew();
var fastLines = await connection.QueryAsync<string>(
    """
    SELECT s.SectionCode + ' | ' + c.Code + ' | ' + c.Title + ' | ' + CONVERT(varchar(10), COUNT(e.Id))
    FROM delivery.Sections s
    JOIN academic.Courses c ON c.Id = s.CourseId
    LEFT JOIN delivery.Enrollments e ON e.SectionId = s.Id
    WHERE s.TermId = @TermId
    GROUP BY s.SectionCode, c.Code, c.Title
    ORDER BY s.SectionCode
    """,
    new { TermId = currentTermId });

fastWatch.Stop();

foreach (var line in slowLines)
    Row("old", line);

foreach (var line in fastLines)
    Row("new", line);

Row("old", $"{slowLines.Count} rows", $"took {slowWatch.ElapsedMilliseconds} ms");
Row("new", $"{fastLines.Count()} rows", $"took {fastWatch.ElapsedMilliseconds} ms");

// D06
Header("D06", "Section | Course Title");

var sectionsWithCourses = await connection.QueryAsync<SectionRow, CourseRow, SectionRow>(
    """
    SELECT s.Id, s.SectionCode, s.CourseId, s.TermId, s.Capacity,
           c.Id, c.Code, c.Title, c.CreditHours
    FROM delivery.Sections s
    JOIN academic.Courses c ON c.Id = s.CourseId
    WHERE s.TermId = @TermId
    ORDER BY s.SectionCode
    """,
    (section, course) =>
    {
        section.Course = course;
        return section;
    },
    new { TermId = currentTermId });

foreach (var section in sectionsWithCourses)
    Row(section.SectionCode, section.Course!.Title);

// D07
Header("D07", "Invoice Number | Student Number | Student Name | Email | Remaining (EGP)");

var unpaidInvoices = await connection.QueryAsync<InvoiceRow, StudentRow, UserRow, InvoiceRow>(
    """
    SELECT TOP 10 i.Id, i.InvoiceNumber, i.TotalAmount, i.PaidAmount, i.Status, i.TermId,
           sp.StudentNumber, sp.CurrentGpa,
           u.FirstName, u.LastName, u.Email
    FROM finance.Invoices i
    JOIN identity.StudentProfiles sp ON sp.Id = i.StudentId
    JOIN identity.Users u ON u.Id = sp.UserId
    WHERE i.TermId = @TermId AND i.PaidAmount < i.TotalAmount
    ORDER BY i.TotalAmount - i.PaidAmount DESC
    """,
    (invoice, student, user) =>
    {
        invoice.Student = student;
        invoice.User = user;
        return invoice;
    },
    new { TermId = currentTermId },
    splitOn: "StudentNumber,FirstName");

foreach (var invoice in unpaidInvoices)
    Row(invoice.InvoiceNumber, invoice.Student!.StudentNumber,
        $"{invoice.User!.FirstName} {invoice.User.LastName}", invoice.User.Email,
        (invoice.TotalAmount - invoice.PaidAmount).ToString("N0", CultureInfo.InvariantCulture));

// D08
Header("D08", "Try | Output");

var oldestUnpaid = await connection.QueryFirstOrDefaultAsync<InvoiceRow>(
    """
    SELECT TOP 1 Id, InvoiceNumber, TotalAmount, PaidAmount, Status, TermId
    FROM finance.Invoices
    WHERE PaidAmount < TotalAmount
    ORDER BY IssuedAtUtc, Id
    """);

if (oldestUnpaid is not null)
{
    var remaining = oldestUnpaid.TotalAmount - oldestUnpaid.PaidAmount;

    Row("pay 500", await TakePaymentAsync(connection, oldestUnpaid, 500m));
    Row("pay too much", await TakePaymentAsync(connection, oldestUnpaid, remaining * 2));
    Row("pay 0", await TakePaymentAsync(connection, oldestUnpaid, 0m));
    Row("pay the rest", await TakePaymentAsync(connection, oldestUnpaid, remaining - 500m));
}

static async Task<string> TakePaymentAsync(SqlConnection connection, InvoiceRow invoice, decimal amount)
{
    if (amount <= 0m)
        return "rejected: amount must be more than 0";

    var cashierId = await connection.ExecuteScalarAsync<long>("SELECT TOP 1 Id FROM identity.Users ORDER BY Id");

    using var transaction = connection.BeginTransaction();
    try
    {
        var paymentId = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO finance.Payments (InvoiceId, PaymentMethodId, Amount, CurrencyCode, PaidAtUtc, CreatedByUserId, CreatedAtUtc, Kind, Status)
            OUTPUT INSERTED.Id
            SELECT @InvoiceId, pm.Id, @Amount, 'EGP', SYSUTCDATETIME(), @CreatedByUserId, SYSUTCDATETIME(), 1, 2
            FROM ref.PaymentMethods pm
            WHERE pm.Code = 'CASH'
            """,
            new { InvoiceId = invoice.Id, Amount = amount, CreatedByUserId = cashierId },
            transaction);

        var updated = await connection.ExecuteAsync(
            """
            UPDATE finance.Invoices
            SET PaidAmount = PaidAmount + @Amount,
                Status = CASE WHEN PaidAmount + @Amount >= TotalAmount THEN @PaidStatus ELSE Status END
            WHERE Id = @Id AND TotalAmount - PaidAmount >= @Amount
            """,
            new { Id = invoice.Id, Amount = amount, PaidStatus = 3 },
            transaction);

        if (updated == 0)
        {
            transaction.Rollback();

            var payments = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM finance.Payments WHERE InvoiceId = @Id",
                new { Id = invoice.Id });

            return $"rolled back: payment is more than the remaining amount (payments still {payments})";
        }

        var left = invoice.TotalAmount - invoice.PaidAmount - amount;
        transaction.Commit();

        return left <= 0m
            ? $"payment {paymentId} recorded, invoice {invoice.InvoiceNumber} is fully paid"
            : $"payment {paymentId} recorded, remaining {left:N0} EGP";
    }
    catch
    {
        transaction.Rollback();
        throw;
    }
}

// D09
Header("D09", "Term | Enrolled | Completed | Failed | Average Score");

var completedStatusId = await connection.ExecuteScalarAsync<byte>(
    "SELECT Id FROM ref.EnrollmentStatuses WHERE Code = @Code",
    new { Code = "COMPLETED" });

var failedStatusId = await connection.ExecuteScalarAsync<byte>(
    "SELECT Id FROM ref.EnrollmentStatuses WHERE Code = @Code",
    new { Code = "FAILED" });

var termStats = await connection.QueryAsync<TermStats>(
    """
    SELECT t.TermCode,
           COUNT(*) AS Enrolled,
           SUM(CASE WHEN e.EnrollmentStatusId = @CompletedStatusId THEN 1 ELSE 0 END) AS Completed,
           SUM(CASE WHEN e.EnrollmentStatusId = @FailedStatusId THEN 1 ELSE 0 END) AS Failed,
           AVG(CASE WHEN e.FinalScore IS NOT NULL THEN e.FinalScore END) AS AverageScore
    FROM delivery.Enrollments e
    JOIN delivery.Sections s ON s.Id = e.SectionId
    JOIN academic.Courses c ON c.Id = s.CourseId
    JOIN delivery.AcademicTerms t ON t.Id = s.TermId
    WHERE c.Code = @CourseCode
    GROUP BY t.TermCode
    HAVING COUNT(*) >= 20
    ORDER BY t.TermCode
    """,
    new { CourseCode = "CS101", CompletedStatusId = completedStatusId, FailedStatusId = failedStatusId });

foreach (var term in termStats)
    Row(term.TermCode, term.Enrolled, term.Completed, term.Failed,
        term.AverageScore.HasValue ? term.AverageScore.Value.ToString("0.00", CultureInfo.InvariantCulture) : "n/a");

// D10
Header("D10", "Run | Output");

string[] retireCodes = ["CS999", "OLD101", "OLD102"];

for (var run = 1; run <= 2; run++)
{
    var retired = await connection.ExecuteAsync(
        "UPDATE academic.Courses SET IsActive = 0 WHERE Code IN @Codes AND IsActive = 1",
        new { Codes = retireCodes });

    Row(run == 1 ? "first" : "second", $"{retired} course{(retired == 1 ? "" : "s")} retired");
}

// B01
Header("B01", "Line | Value");

var updates = new List<StudentUpdate>();
var rejectedUnknown = 0;
var rejectedGpa = 0;
var rowsInFile = 0;

using (var workbook = new XLWorkbook(workbookPath))
{
    var sheet = workbook.Worksheet("Students");

    foreach (var sheetRow in sheet.RowsUsed().Skip(1))
    {
        rowsInFile++;

        var studentNumber = sheetRow.Cell(1).GetString().Trim();
        if (studentNumber.Length == 0)
        {
            rejectedUnknown++;
            continue;
        }

        decimal? gpa = null;
        var gpaCell = sheetRow.Cell(2);
        if (!gpaCell.IsEmpty())
        {
            if (!gpaCell.TryGetValue<double>(out var parsed) || parsed < 0 || parsed > 4)
            {
                rejectedGpa++;
                continue;
            }

            gpa = Math.Round((decimal)parsed, 2);
        }

        var phoneCell = sheetRow.Cell(3);
        var phone = phoneCell.IsEmpty() ? null : phoneCell.GetString().Trim();
        if (phone is not null && phone.Length == 0)
            phone = null;

        updates.Add(new StudentUpdate
        {
            StudentNumber = studentNumber,
            CurrentGpa = gpa,
            EmergencyContactPhone = phone
        });
    }
}

var existingStudents = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
foreach (var numbers in updates.Select(update => update.StudentNumber).Distinct().Chunk(2000))
{
    var found = await connection.QueryAsync<StudentGpa>(
        "SELECT StudentNumber, CurrentGpa FROM identity.StudentProfiles WHERE StudentNumber IN @Numbers",
        new { Numbers = numbers });

    foreach (var student in found)
        existingStudents[student.StudentNumber] = student.CurrentGpa;
}

var finalRows = new Dictionary<string, StudentUpdate>(StringComparer.OrdinalIgnoreCase);
foreach (var update in updates)
{
    if (!existingStudents.TryGetValue(update.StudentNumber, out var currentGpa))
    {
        rejectedUnknown++;
        continue;
    }

    update.CurrentGpa ??= currentGpa;
    finalRows[update.StudentNumber] = update;
}

var duplicatesRemoved = updates.Count - rejectedUnknown - finalRows.Count;

var bulkTable = new DataTable();
bulkTable.Columns.Add("StudentNumber", typeof(string));
bulkTable.Columns.Add("CurrentGpa", typeof(decimal));
bulkTable.Columns.Add("EmergencyContactPhone", typeof(string));

foreach (var update in finalRows.Values)
{
    bulkTable.Rows.Add(
        update.StudentNumber,
        update.CurrentGpa.HasValue ? update.CurrentGpa.Value : DBNull.Value,
        update.EmergencyContactPhone is null ? DBNull.Value : update.EmergencyContactPhone);
}

using var bulkTransaction = connection.BeginTransaction();

var updatedRows = await RepoDb.SqlConnectionExtension.BulkUpdateAsync(
    connection,
    "identity.StudentProfiles",
    bulkTable,
    qualifiers: RepoDb.Field.From("StudentNumber"),
    transaction: bulkTransaction);

bulkTransaction.Commit();

Row("Rows in file", rowsInFile.ToString("N0", CultureInfo.InvariantCulture));
Row("Rejected", $"{rejectedUnknown + rejectedGpa:N0} ({rejectedUnknown} unknown student number, {rejectedGpa} invalid GPA)");
Row("Duplicates removed", duplicatesRemoved.ToString("N0", CultureInfo.InvariantCulture));
Row("Sent to database", finalRows.Count.ToString("N0", CultureInfo.InvariantCulture));
Row("Updated in database", updatedRows.ToString("N0", CultureInfo.InvariantCulture));

public sealed class CourseRow
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public decimal CreditHours { get; set; }
    public string DepartmentName { get; set; } = "";
}

public sealed class CourseCheck
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public decimal CreditHours { get; set; }
}

public sealed class LoginUser
{
    public long Id { get; set; }
    public string FirstName { get; set; } = "";
    public byte Status { get; set; }
}

public sealed class Dashboard
{
    public int ActiveStudents { get; set; }
    public int OpenSections { get; set; }
    public int UnpaidInvoices { get; set; }
}

public sealed class SectionRow
{
    public long Id { get; set; }
    public string SectionCode { get; set; } = "";
    public int CourseId { get; set; }
    public int TermId { get; set; }
    public short Capacity { get; set; }
    public CourseRow? Course { get; set; }
}

public sealed class InvoiceRow
{
    public long Id { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public byte Status { get; set; }
    public int TermId { get; set; }
    public StudentRow? Student { get; set; }
    public UserRow? User { get; set; }
}

public sealed class StudentRow
{
    public string StudentNumber { get; set; } = "";
    public decimal? CurrentGpa { get; set; }
}

public sealed class UserRow
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Email { get; set; } = "";
}

public sealed class TermStats
{
    public string TermCode { get; set; } = "";
    public int Enrolled { get; set; }
    public int Completed { get; set; }
    public int Failed { get; set; }
    public decimal? AverageScore { get; set; }
}

public sealed class StudentGpa
{
    public string StudentNumber { get; set; } = "";
    public decimal? CurrentGpa { get; set; }
}

[Map("[identity].[StudentProfiles]")]
public sealed class StudentUpdate
{
    public string StudentNumber { get; set; } = "";
    public decimal? CurrentGpa { get; set; }
    public string? EmergencyContactPhone { get; set; }
}
