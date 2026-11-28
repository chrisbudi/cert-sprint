namespace CertSprint.Api.Data;

public static class CertStatus
{
    public const string Belum = "Belum", InProgress = "InProgress", Done = "Done", Skipped = "Skipped", Retired = "Retired";
    public static readonly string[] All = [Belum, InProgress, Done, Skipped, Retired];
}

public static class SprintStatus
{
    public const string Belum = "Belum", Done = "Done", Buffer = "Buffer";
    public static readonly string[] All = [Belum, Done, Buffer];
}

public class AppConfig
{
    public int Id { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public string? Description { get; set; }
}

public class Certification
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Category { get; set; }
    public string? Provider { get; set; }
    public string? Url { get; set; }
    public string? CredentialType { get; set; }
    public bool IsFree { get; set; }
    public string? CostText { get; set; }
    public double CostFactor { get; set; } = 1;
    public double EstimatedHours { get; set; } = 1;
    public double ActualHoursLogged { get; set; }
    public int CredentialValue { get; set; } = 1;
    public int Relevance { get; set; } = 1;
    public int ExpiryRisk { get; set; }
    public int RecruiterDemand { get; set; } = 1;
    public double VerificationFactor { get; set; }
    public string Status { get; set; } = CertStatus.Belum;
    public string? WhyWorth { get; set; }
    public string? Notes { get; set; }
    public int SortOrder { get; set; }
    /// <summary>0 = tanpa prioritas, 1 = kebut sekarang, 2 = berikutnya, 3 = nanti. App-owned; import hanya menimpa bila kolom Prioritas terisi.</summary>
    public int Priority { get; set; }
}

public class MonthlyPlan
{
    public int Id { get; set; }
    public int MonthIndex { get; set; }
    public string PeriodLabel { get; set; } = "";
    public int CertificationId { get; set; }
    public Certification? Certification { get; set; }
    public bool IsSkipped { get; set; }
    public string? WeekLabel { get; set; }
    public double PlannedHours { get; set; }
    public string? PrimaryArea { get; set; }
    public string? SecondaryArea { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? Notes { get; set; }
    /// <summary>Added via API/AI; Excel re-import never deletes it.</summary>
    public bool IsManual { get; set; }
}

public class DailySprint
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string DayName { get; set; } = "";
    public double TargetHours { get; set; }
    public double ActualHours { get; set; }
    public string TaskSummary { get; set; } = "";
    public string? LinkedInAction { get; set; }
    public string Status { get; set; } = SprintStatus.Belum;
    public string? Notes { get; set; }
}

public class LinkedInMilestone
{
    public int Id { get; set; }
    public int MonthIndex { get; set; }
    public string PeriodLabel { get; set; } = "";
    public string? LearningFocus { get; set; }
    public string? HeadlineDraft { get; set; }
    public string? PostIdea { get; set; }
    public string? GithubRepoTarget { get; set; }
    public string? VoucherAction { get; set; }
    public double TargetProfileScore { get; set; }
    public bool IsDone { get; set; }
    public bool HeadlineDone { get; set; }
    public bool PostDone { get; set; }
    public bool RepoDone { get; set; }
}

public class Voucher
{
    public int Id { get; set; }
    public string ProgramName { get; set; } = "";
    public string? Vendor { get; set; }
    public string? Benefit { get; set; }
    public string? Requirement { get; set; }
    public string? WindowPeriod { get; set; }
    public string? TargetMonth { get; set; }
    public string? ActionRequired { get; set; }
    public string? TargetCert { get; set; }
    public string? Priority { get; set; }
    public string? Status { get; set; }
    public string? Link { get; set; }
}
