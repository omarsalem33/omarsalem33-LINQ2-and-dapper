using System.Globalization;
using LmsLinq.Data;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var db = LmsDb.CreateSeeded(seed: 42);

static void Table(string number, string header, IEnumerable<string> rows)
{
    Console.WriteLine();
    Console.WriteLine($"--- {number} ---");
    Console.WriteLine(header);
    foreach (var row in rows)
        Console.WriteLine(row);
}

// 001
var readyCourses = db.CourseList
    .Where(course => course.IsActive
        && course.Department.Code == "AI"
        && course.CreditHours >= 3
        && course.Modules.Any(module => module.IsPublished))
    .Select(course => new
    {
        course.Code,
        course.Title,
        course.CreditHours,
        PublishedModules = course.Modules.Count(module => module.IsPublished)
    })
    .OrderByDescending(course => course.CreditHours)
    .ThenBy(course => course.Title)
    .Select(course => $"{course.Code} | {course.Title} | {course.CreditHours} | {course.PublishedModules}");

Table("001", "Course Code | Course Title | Credit Hours | Published Modules", readyCourses);

// 002
var csSpringLoad = db.SectionList
    .Where(section => section.Course.Department.Code == "CS"
        && section.Term.TermCode == "2026-SPRING")
    .SelectMany(
        section => section.Instructors,
        (section, assignment) => new { assignment.Instructor, section.CourseId })
    .GroupBy(teaching => teaching.Instructor)
    .Select(group => new
    {
        Instructor = group.Key.User.FirstName + " " + group.Key.User.LastName,
        group.Key.AcademicTitle,
        Sections = group.Count(),
        DifferentCourses = group.Select(teaching => teaching.CourseId).Distinct().Count()
    })
    .OrderByDescending(row => row.Sections)
    .ThenBy(row => row.Instructor)
    .Select(row => $"{row.Instructor} | {row.AcademicTitle} | {row.Sections} | {row.DifferentCourses}");

Table("002", "Instructor | Academic Title | Sections | Different Courses", csSpringLoad);

// 003
var termDepartmentScores = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore != null)
    .GroupBy(enrollment => new
    {
        enrollment.Section.TermId,
        Term = enrollment.Section.Term.TermCode,
        Department = enrollment.Section.Course.Department.Code
    })
    .Where(group => group.Count() >= 50)
    .Select(group => new
    {
        group.Key.TermId,
        group.Key.Term,
        group.Key.Department,
        Graded = group.Count(),
        AverageScore = Math.Round(group.Average(enrollment => enrollment.FinalScore!.Value), 2)
    })
    .OrderBy(row => row.TermId)
    .ThenByDescending(row => row.AverageScore)
    .Select(row => $"{row.Term} | {row.Department} | {row.Graded} | {row.AverageScore:0.00}");

Table("003", "Term | Department | Graded | Average Score", termDepartmentScores);

// 004
var studentDebt = db.InvoiceList
    .AggregateBy(
        invoice => invoice.StudentId,
        seed: (Invoices: 0, Owed: 0m),
        (running, invoice) => (running.Invoices + 1, running.Owed + invoice.TotalAmount - invoice.PaidAmount))
    .Where(entry => entry.Value.Owed > 15000m)
    .Join(
        db.StudentList,
        entry => entry.Key,
        student => student.Id,
        (entry, student) => new
        {
            student.StudentNumber,
            Name = student.User.FirstName + " " + student.User.LastName,
            entry.Value.Invoices,
            entry.Value.Owed
        })
    .OrderByDescending(row => row.Owed)
    .Select(row => $"{row.StudentNumber} | {row.Name} | {row.Invoices} | {row.Owed:N0}");

Table("004", "Student Number | Student Name | Invoices | Owed (EGP)", studentDebt);

// 005
var termBilling = db.AcademicTermList
    .LeftJoin(
        db.InvoiceList,
        term => term.Id,
        invoice => invoice.TermId,
        (term, invoice) => new { term.Id, term.TermCode, Invoice = invoice })
    .GroupBy(row => new { row.Id, row.TermCode })
    .Select(group => new
    {
        group.Key.Id,
        Term = group.Key.TermCode,
        Invoices = group.Count(row => row.Invoice != null),
        Billed = group.Sum(row => row.Invoice?.TotalAmount ?? 0m),
        Collected = group.Sum(row => row.Invoice?.PaidAmount ?? 0m)
    })
    .OrderBy(row => row.Id)
    .Select(row => $"{row.Term} | {row.Invoices} | {row.Billed:N0} | {row.Collected:N0}");

Table("005", "Term | Invoices | Billed (EGP) | Collected (EGP)", termBilling);

// 006
var failedCourseAttempts = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatusId == 5);

var passedCourseAttempts = db.EnrollmentList
    .Where(enrollment => enrollment.EnrollmentStatusId == 2);

var recoveredCourses = failedCourseAttempts
    .Join(
        passedCourseAttempts,
        failed => new { failed.StudentId, CourseId = failed.Section.CourseId },
        passed => new { passed.StudentId, CourseId = passed.Section.CourseId },
        (failed, passed) => new { Failed = failed, Passed = passed })
    .Where(pair => pair.Passed.Section.Term.StartDate > pair.Failed.Section.Term.StartDate)
    .OrderBy(pair => pair.Failed.Section.Term.StartDate)
    .ThenBy(pair => pair.Passed.Section.Term.StartDate)
    .DistinctBy(pair => new { pair.Failed.StudentId, CourseId = pair.Failed.Section.CourseId })
    .OrderBy(pair => pair.Failed.Student.StudentNumber)
    .ThenBy(pair => pair.Failed.Section.Course.Code)
    .Select(pair => $"{pair.Failed.Student.StudentNumber} | {pair.Failed.Section.Course.Code} | "
        + $"{pair.Failed.Section.Term.TermCode} | {pair.Passed.Section.Term.TermCode} | {pair.Passed.FinalScore:0.00}");

Table("006", "Student Number | Course Code | Failed In | Passed In | Passing Score", recoveredCourses);

// 007
var advisorStudentNumber = "S202000001";

var requiredProgramCourses = db.ProgramMembershipList
    .Where(membership => membership.Student.StudentNumber == advisorStudentNumber && membership.IsActive)
    .SelectMany(membership => membership.Program.ProgramCourses)
    .Where(programCourse => programCourse.IsRequired);

var completedCourseIds = db.EnrollmentList
    .Where(enrollment => enrollment.Student.StudentNumber == advisorStudentNumber
        && enrollment.EnrollmentStatusId == 2)
    .Select(enrollment => enrollment.Section.CourseId);

var openProgramCourses = requiredProgramCourses
    .ExceptBy(completedCourseIds, programCourse => programCourse.CourseId)
    .OrderBy(programCourse => programCourse.RecommendedTerm)
    .ThenBy(programCourse => programCourse.Course.Code)
    .Select(programCourse => $"{programCourse.RecommendedTerm} | {programCourse.Course.Code} | {programCourse.Course.Title}");

Table("007", "Recommended Term | Course Code | Course Title", openProgramCourses);

// 008
var busiestSpringSection = db.SectionList
    .Where(section => section.Term.TermCode == "2026-SPRING")
    .MaxBy(section => section.Enrollments.Count)!;

var sectionInstructorEmails = busiestSpringSection.Instructors
    .Select(assignment => new
    {
        Section = busiestSpringSection.SectionCode,
        Role = "Instructor",
        Email = assignment.Instructor.User.Email
    });

var sectionStudentEmails = busiestSpringSection.Enrollments
    .Where(enrollment => enrollment.EnrollmentStatus.CountsTowardCapacity)
    .Select(enrollment => new
    {
        Section = busiestSpringSection.SectionCode,
        Role = "Student",
        Email = enrollment.Student.User.Email
    });

var sectionRecipients = sectionInstructorEmails
    .UnionBy(sectionStudentEmails, recipient => recipient.Email)
    .OrderBy(recipient => recipient.Role)
    .ThenBy(recipient => recipient.Email)
    .Select(recipient => $"{recipient.Section} | {recipient.Role} | {recipient.Email}");

Table("008", "Section | Role | Email", sectionRecipients);

// 009
var scoresByStudentCourse = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore != null && enrollment.EnrollmentStatusId == 2)
    .ToLookup(
        enrollment => (enrollment.StudentId, CourseId: enrollment.Section.CourseId),
        enrollment => enrollment.FinalScore!.Value);

var missingPrerequisites = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Term.TermCode == "2026-SPRING"
        && enrollment.Section.Course.Department.Code == "CS"
        && enrollment.EnrollmentStatusId == 1)
    .SelectMany(
        enrollment => enrollment.Section.Course.Prerequisites,
        (enrollment, prerequisite) => new { Enrollment = enrollment, Prerequisite = prerequisite })
    .Where(row => !scoresByStudentCourse[(row.Enrollment.StudentId, row.Prerequisite.PrerequisiteCourseId)]
        .Any(score => score >= row.Prerequisite.MinimumGradePercent))
    .OrderBy(row => row.Enrollment.Section.Course.Code)
    .ThenBy(row => row.Enrollment.Student.StudentNumber)
    .Select(row => $"{row.Enrollment.Student.StudentNumber} | {row.Enrollment.Section.Course.Code} | "
        + $"{row.Prerequisite.PrerequisiteCourse.Code} | {row.Prerequisite.MinimumGradePercent:0}");

Table("009", "Student Number | Enrolled Course | Missing Prerequisite | Minimum Grade", missingPrerequisites);

// 010
var currentTerm = db.AcademicTermList
    .Where(term => term.Status == 1)
    .MaxBy(term => term.StartDate)!;

var capacityStatusIds = db.EnrollmentStatusList
    .Where(status => status.CountsTowardCapacity)
    .Select(status => status.Id)
    .ToHashSet();

var sectionsById = db.SectionList
    .Where(section => section.Term.Id == currentTerm.Id)
    .ToDictionary(
        section => section.Id,
        section => section.Enrollments.Count(enrollment => capacityStatusIds.Contains(enrollment.EnrollmentStatusId)));

var overCapacitySections = db.SectionList
    .Where(section => section.Term.Id == currentTerm.Id)
    .Select(section => new
    {
        section.SectionCode,
        CourseCode = section.Course.Code,
        section.Capacity,
        Enrolled = sectionsById[section.Id]
    })
    .Where(row => row.Enrolled > row.Capacity)
    .OrderByDescending(row => row.Enrolled - row.Capacity)
    .ThenBy(row => row.SectionCode)
    .Select(row => $"{row.SectionCode} | {row.CourseCode} | {row.Capacity} | {row.Enrolled} | {row.Enrolled - row.Capacity}");

Table("010", "Section | Course Code | Capacity | Enrolled | Over By", overCapacitySections);

// 011
var csSpringGrades = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Course.Department.Code == "CS"
        && enrollment.Section.Term.TermCode == "2025-SPRING"
        && enrollment.FinalGrade != null)
    .ToList();

var gradedTotal = csSpringGrades.Count;

var gradeDistribution = csSpringGrades
    .CountBy(enrollment => enrollment.FinalGrade!)
    .Select(entry => new
    {
        Grade = entry.Key,
        Students = entry.Value,
        Percent = gradedTotal == 0 ? 0m : Math.Round(entry.Value * 100m / gradedTotal, 1)
    })
    .OrderBy(row => row.Grade)
    .Select(row => $"{row.Grade} | {row.Students} | {row.Percent:0.0}%");

Table("011", "Grade | Students | Percent", gradeDistribution);

// 012
var programStudyPaths = db.ProgramList
    .Where(program => program.IsActive)
    .Select(program => new
    {
        program.Code,
        StudyPath = program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired)
            .OrderBy(programCourse => programCourse.RecommendedTerm)
            .ThenBy(programCourse => programCourse.Course.Code)
            .Take(5)
            .Select(programCourse => programCourse.Course.Code)
            .Aggregate((left, right) => left + " → " + right)
    })
    .OrderBy(row => row.Code)
    .Select(row => $"{row.Code} | {row.StudyPath}");

Table("012", "Program Code | Study Path", programStudyPaths);

// 013
var csSectionLoads = db.SectionList
    .Where(section => section.Course.Department.Code == "CS"
        && section.Term.TermCode == "2026-SPRING")
    .Select(section => new
    {
        CourseCode = section.Course.Code,
        section.SectionCode,
        Students = section.Enrollments.Count
    })
    .GroupBy(section => section.CourseCode)
    .Where(group => group.Count() > 1)
    .Select(group => new
    {
        CourseCode = group.Key,
        Busiest = group.MaxBy(section => section.Students)!,
        Quietest = group.MinBy(section => section.Students)!
    })
    .OrderBy(row => row.CourseCode)
    .Select(row => $"{row.CourseCode} | {row.Busiest.SectionCode} | {row.Busiest.Students} | "
        + $"{row.Quietest.SectionCode} | {row.Quietest.Students}");

Table("013", "Course Code | Busiest Section | Students | Quietest Section | Students", csSectionLoads);

// 014
var cs101Seats = db.EnrollmentList
    .Where(enrollment => enrollment.Section.Course.Code == "CS101"
        && enrollment.Section.Term.TermCode == "2026-SPRING"
        && enrollment.EnrollmentStatusId == 1)
    .OrderBy(enrollment => enrollment.Student.User.LastName)
    .ThenBy(enrollment => enrollment.Student.User.FirstName)
    .Select(enrollment => enrollment.Student.StudentNumber)
    .Chunk(40)
    .Select((hall, index) => $"Hall {index + 1} | {hall.Length} | {hall.First()} | {hall.Last()}");

Table("014", "Hall | Seats Used | First Student | Last Student", cs101Seats);

// 015
var gpaLeaderboard = db.StudentList
    .Where(student => student.CurrentGpa != null)
    .OrderByDescending(student => student.CurrentGpa)
    .ThenBy(student => student.StudentNumber)
    .Index()
    .Select(entry => new
    {
        Rank = entry.Index + 1,
        entry.Item.StudentNumber,
        Name = entry.Item.User.FirstName + " " + entry.Item.User.LastName,
        Gpa = entry.Item.CurrentGpa!.Value
    })
    .ToList();

var leaderboardPage = gpaLeaderboard
    .Skip(20)
    .Take(10)
    .Append(gpaLeaderboard.ElementAtOrDefault(99)!)
    .Select(row => $"{row.Rank} | {row.StudentNumber} | {row.Name} | {row.Gpa:0.00}");

Table("015", "Rank | Student Number | Student Name | GPA", leaderboardPage);

// 016
var mostGradedCourse = db.EnrollmentList
    .Where(enrollment => enrollment.FinalScore != null)
    .GroupBy(enrollment => enrollment.Section.CourseId)
    .Select(group => new { CourseId = group.Key, Graded = group.Count() })
    .MaxBy(row => row.Graded)!;

var courseTermAverages = db.EnrollmentList
    .Where(enrollment => enrollment.Section.CourseId == mostGradedCourse.CourseId
        && enrollment.FinalScore != null)
    .GroupBy(enrollment => new
    {
        Term = enrollment.Section.Term.TermCode,
        enrollment.Section.Term.StartDate
    })
    .Select(group => new
    {
        group.Key.Term,
        group.Key.StartDate,
        AverageScore = Math.Round(group.Average(enrollment => enrollment.FinalScore!.Value), 2)
    })
    .OrderBy(row => row.StartDate)
    .TakeLast(5)
    .ToList();

var courseTermChanges = courseTermAverages
    .SkipLast(1)
    .Zip(
        courseTermAverages.Skip(1),
        (previous, current) => new
        {
            current.Term,
            current.AverageScore,
            Change = current.AverageScore - previous.AverageScore
        })
    .Select(row => $"{db.CourseList.First(course => course.Id == mostGradedCourse.CourseId).Code} | {row.Term} | "
        + $"{row.AverageScore:0.00} | {(row.Change >= 0 ? "+" : "")}{row.Change:0.00}");

Table("016", "Course Code | Term | Average Score | Change", courseTermChanges);

// 017
var walletPayerIds = db.PaymentList
    .Where(payment => payment.PaymentMethod.Code == "WALLET")
    .Select(payment => payment.Invoice.StudentId)
    .ToHashSet();

var walletStudentDebt = db.InvoiceList
    .Where(invoice => invoice.PaidAmount < invoice.TotalAmount && walletPayerIds.Contains(invoice.StudentId))
    .GroupBy(invoice => invoice.StudentId)
    .Select(group => new
    {
        StudentId = group.Key,
        OpenInvoices = group.Count(),
        Remaining = group.Sum(invoice => invoice.TotalAmount - invoice.PaidAmount)
    })
    .Join(
        db.StudentList,
        debt => debt.StudentId,
        student => student.Id,
        (debt, student) => new
        {
            student.StudentNumber,
            Name = student.User.FirstName + " " + student.User.LastName,
            debt.OpenInvoices,
            debt.Remaining
        })
    .OrderByDescending(row => row.Remaining)
    .ThenBy(row => row.StudentNumber)
    .Select(row => $"{row.StudentNumber} | {row.Name} | {row.OpenInvoices} | {row.Remaining:N0}");

Table("017", "Student Number | Student Name | Open Invoices | Remaining (EGP)", walletStudentDebt);

// 018
var atRiskStudents = db.EnrollmentList
    .OrderByDescending(enrollment => enrollment.EnrolledAtUtc)
    .ThenByDescending(enrollment => enrollment.Id)
    .DistinctBy(enrollment => enrollment.StudentId)
    .Where(enrollment => enrollment.EnrollmentStatusId is 3 or 6)
    .OrderBy(enrollment => enrollment.Student.StudentNumber)
    .Select(enrollment => $"{enrollment.Student.StudentNumber} | {enrollment.Section.Course.Code} | "
        + $"{enrollment.EnrollmentStatus.Name} | {enrollment.EnrolledAtUtc:yyyy-MM-dd}");

Table("018", "Student Number | Course Code | Status | Enrolled On", atRiskStudents);

// 019
var hardestQuestions = db.AttemptAnswerList
    .GroupBy(answer => answer.QuestionId)
    .Where(group => group.Count() >= 50)
    .Select(group => new
    {
        QuestionId = group.Key,
        Prompt = group.First().Question.Prompt,
        Answers = group.Count(),
        CorrectPercent = Math.Round(
            group.Count(answer => answer.SelectedChoice != null && answer.SelectedChoice.IsCorrect) * 100m / group.Count(),
            1)
    })
    .OrderBy(row => row.CorrectPercent)
    .ThenBy(row => row.QuestionId)
    .Take(10)
    .Select(row => $"{row.QuestionId} | {(row.Prompt.Length > 30 ? row.Prompt[..30] + "…" : row.Prompt)} | "
        + $"{row.Answers} | {row.CorrectPercent:0.0}%");

Table("019", "Question Id | Prompt (first 30 chars) | Answers | Correct", hardestQuestions);

// 020
var firstTermPasses = db.ProgramMembershipList
    .Where(membership => membership.IsActive)
    .Select(membership => new
    {
        membership.Student,
        ProgramCode = membership.Program.Code,
        FirstTermCourses = membership.Program.ProgramCourses
            .Where(programCourse => programCourse.IsRequired && programCourse.RecommendedTerm == 1)
            .ToList()
    })
    .Where(row => row.FirstTermCourses.Count > 0
        && row.FirstTermCourses.All(programCourse => db.EnrollmentList.Any(enrollment =>
            enrollment.StudentId == row.Student.Id
            && enrollment.Section.CourseId == programCourse.CourseId
            && enrollment.EnrollmentStatusId == 2
            && enrollment.FinalScore >= programCourse.Course.PassingScore)))
    .OrderBy(row => row.ProgramCode)
    .ThenBy(row => row.Student.StudentNumber)
    .Select(row => $"{row.ProgramCode} | {row.Student.StudentNumber} | "
        + $"{row.Student.User.FirstName} {row.Student.User.LastName} | {row.FirstTermCourses.Count}");

Table("020", "Program Code | Student Number | Student Name | First-Term Courses", firstTermPasses);
