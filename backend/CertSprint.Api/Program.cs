using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using CertSprint.Api.Data;
using CertSprint.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var password = builder.Configuration["APP_PASSWORD"];
if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
    throw new InvalidOperationException("APP_PASSWORD wajib diisi (min 8 karakter).");
var passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password));

var conn = builder.Configuration.GetConnectionString("Default")
           ?? throw new InvalidOperationException("ConnectionStrings__Default wajib diisi.");
builder.Services.AddDbContext<AppDb>(o => o.UseMySql(conn, ServerVersion.Create(11, 0, 0, Pomelo.EntityFrameworkCore.MySql.Infrastructure.ServerType.MariaDb)));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "-",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
});
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 10 * 1024 * 1024);

var tz = TryTz(builder.Configuration["APP_TZ"] ?? "Asia/Jakarta");
DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz));

var app = builder.Build();

// ---- auto-migrate (DB may still be starting)
for (var attempt = 1; ; attempt++)
{
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        await db.Database.MigrateAsync();
        foreach (var (key, (def, desc)) in ScoreConfig.Keys)
            if (!await db.AppConfigs.AnyAsync(c => c.Key == key))
                db.AppConfigs.Add(new AppConfig { Key = key, Value = def, Description = desc });
        await db.SaveChangesAsync();
        break;
    }
    catch (Exception ex) when (attempt < 15)
    {
        app.Logger.LogWarning("DB belum siap ({Attempt}/15): {Msg}", attempt, ex.Message);
        await Task.Delay(TimeSpan.FromSeconds(3));
    }
}

app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles();

// ---- single-user auth: X-App-Password header
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/health"))
    {
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(ctx.Request.Headers["X-App-Password"].ToString()));
        if (!CryptographicOperations.FixedTimeEquals(given, passwordHash))
        {
            await Task.Delay(400); // slow down guessing
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "Password salah" });
            return;
        }
    }
    await next();
});

var api = app.MapGroup("/api");

api.MapGet("/health", () => Results.Ok(new { ok = true }));
api.MapPost("/auth/check", () => Results.Ok(new { ok = true }));

// ---------------- Dashboard ----------------
api.MapGet("/dashboard", async (AppDb db, int? month) =>
{
    var (cfg, certs, plans) = await Load(db);
    var scores = Scoring.ScoreAll(certs, cfg);
    var today = Today();
    var currentMonth = Scoring.CurrentMonth(plans, today);
    var monthList = plans.GroupBy(p => p.MonthIndex).OrderBy(g => g.Key).Select(g => new
    {
        index = g.Key,
        label = g.Key >= Scoring.OptionalMonth ? "Opsional" : $"Bulan {g.Key}",
        period = g.First().PeriodLabel,
    }).ToList();
    if (month is null || !monthList.Any(m => m.index == month)) month = currentMonth;
    var monthPlans = plans.Where(p => p.MonthIndex == month && !Scoring.PlanSkipped(p, cfg)).ToList();
    var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
    var week = await db.DailySprints.Where(s => s.Date >= weekStart && s.Date < weekStart.AddDays(7)).ToListAsync();
    var days = await db.DailySprints.Where(s => s.Date == today || s.Date == today.AddDays(1)).OrderBy(s => s.Date).ToListAsync();

    var active = new[] { CertStatus.Belum, CertStatus.InProgress };
    var monthCertIds = plans.Where(p => p.MonthIndex == month).Select(p => p.CertificationId).ToHashSet();
    var logOptions = certs.Where(c => active.Contains(scores[c.Id].EffectiveStatus)
                                      && (monthCertIds.Contains(c.Id) || c.Status == CertStatus.InProgress))
        .Select(c => Dto(c, scores[c.Id])).ToList();
    // Prioritas manual (1–3) dulu, sisanya diisi "Ambil sekarang" menurut rank.
    var top5 = certs.Where(c => (c.Priority > 0 || scores[c.Id].Recommendation == "1. Ambil sekarang")
                                && scores[c.Id].EffectiveStatus is not (CertStatus.Done or CertStatus.Skipped or CertStatus.Retired))
        .OrderBy(c => c.Priority > 0 ? c.Priority : 9).ThenBy(c => scores[c.Id].RankFree ?? int.MaxValue).ThenBy(c => c.SortOrder).Take(5).Select(c => Dto(c, scores[c.Id])).ToList();

    return Results.Ok(new
    {
        today,
        currentMonth,
        selectedMonth = month,
        months = monthList,
        monthSummary = new
        {
            items = monthPlans.Count,
            done = monthPlans.Count(p => p.Certification!.Status == CertStatus.Done),
            plannedHours = monthPlans.Sum(p => p.PlannedHours),
            loggedHours = Math.Round(monthPlans.Sum(p => p.Certification!.ActualHoursLogged), 2),
        },
        currentProfile = Scoring.CurrentProfile(certs, plans, cfg),
        targetProfile = Scoring.PlannedProfile(plans, month.Value, cfg),
        week = new { start = weekStart, targetHours = week.Sum(s => s.TargetHours), actualHours = week.Sum(s => s.ActualHours) },
        days,
        logOptions,
        top5,
    });
});

api.MapPost("/log", async (AppDb db, LogRequest req) =>
{
    if (req.Hours is not (> 0 and <= 24)) return Bad("Jam harus > 0 dan ≤ 24");
    var c = await db.Certifications.FindAsync(req.CertificationId);
    if (c is null) return Results.NotFound(new { error = "Sertifikasi tidak ditemukan" });
    if (c.Status is CertStatus.Retired or CertStatus.Skipped) return Bad($"Status {c.Status}, tidak bisa log jam");
    var hours = Math.Round(req.Hours, 2);
    c.ActualHoursLogged = Math.Round(c.ActualHoursLogged + hours, 2);
    if (c.Status == CertStatus.Belum) c.Status = CertStatus.InProgress;
    var today = Today();
    var sprint = await db.DailySprints.FirstOrDefaultAsync(s => s.Date == today);
    if (sprint is not null) sprint.ActualHours = Math.Round(sprint.ActualHours + hours, 2);
    await db.SaveChangesAsync();
    return Results.Ok(new { c.Id, c.ActualHoursLogged, c.Status, sprintActualHours = sprint?.ActualHours });
});

// ---------------- Certifications ----------------
api.MapGet("/certs", async (AppDb db) =>
{
    var (cfg, certs, _) = await Load(db);
    var scores = Scoring.ScoreAll(certs, cfg);
    return Results.Ok(certs.OrderBy(c => c.Priority > 0 ? c.Priority : 9).ThenByDescending(c => scores[c.Id].Worth).ThenBy(c => c.SortOrder).Select(c => Dto(c, scores[c.Id])));
});

api.MapPost("/certs", async (AppDb db, CertInput input) =>
{
    if (input.Validate() is { } err) return Bad(err);
    if (await db.Certifications.AnyAsync(c => c.Name == input.Name.Trim())) return Results.Conflict(new { error = "Nama sudah ada" });
    var c = new Certification { SortOrder = 20_000 + await db.Certifications.CountAsync() };
    input.Apply(c);
    db.Certifications.Add(c);
    await db.SaveChangesAsync();
    return Results.Ok(await CertDto(db, c.Id));
});

api.MapPut("/certs/{id:int}", async (AppDb db, int id, CertInput input) =>
{
    if (input.Validate() is { } err) return Bad(err);
    var c = await db.Certifications.FindAsync(id);
    if (c is null) return Results.NotFound();
    if (await db.Certifications.AnyAsync(x => x.Id != id && x.Name == input.Name.Trim())) return Results.Conflict(new { error = "Nama sudah ada" });
    input.Apply(c);
    await db.SaveChangesAsync();
    return Results.Ok(await CertDto(db, id));
});

// Bulk upsert by Name — for AI agents / scripts injecting data. Idempotent; hours logged are never touched.
api.MapPost("/certs/bulk", async (AppDb db, List<CertInput> inputs) =>
{
    if (inputs.Count is 0 or > 500) return Bad("Kirim 1–500 item");
    for (var i = 0; i < inputs.Count; i++)
        if (inputs[i].Validate() is { } err) return Bad($"Item {i} ({inputs[i].Name}): {err}");
    if (inputs.GroupBy(x => x.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } dup)
        return Bad($"Nama duplikat di payload: {dup.Key}");
    var existing = await db.Certifications.ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase);
    int created = 0, updated = 0;
    foreach (var input in inputs)
    {
        if (!existing.TryGetValue(input.Name.Trim(), out var c))
        {
            db.Certifications.Add(c = new Certification { SortOrder = 20_000 + existing.Count + created });
            created++;
        }
        else updated++;
        input.Apply(c);
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { created, updated });
});

api.MapDelete("/certs/{id:int}", async (AppDb db, int id) =>
    await db.Certifications.Where(c => c.Id == id).ExecuteDeleteAsync() > 0 ? Results.NoContent() : Results.NotFound());

api.MapPost("/certs/{id:int}/next-status", async (AppDb db, int id) =>
{
    var c = await db.Certifications.FindAsync(id);
    if (c is null) return Results.NotFound();
    c.Status = c.Status switch { CertStatus.Belum => CertStatus.InProgress, CertStatus.InProgress => CertStatus.Done, _ => CertStatus.Belum };
    await db.SaveChangesAsync();
    var (cfg, certs, plans) = await Load(db);
    return Results.Ok(new { cert = Dto(c, Scoring.ScoreAll(certs, cfg)[c.Id]), currentProfile = Scoring.CurrentProfile(certs, plans, cfg) });
});

// ---------------- Sprints ----------------
api.MapGet("/sprints", async (AppDb db) => Results.Ok(await db.DailySprints.OrderBy(s => s.Date).ToListAsync()));

api.MapPut("/sprints/{id:int}", async (AppDb db, int id, SprintInput input) =>
{
    if (!SprintStatus.All.Contains(input.Status)) return Bad("Status tidak valid");
    if (input.ActualHours is < 0 or > 24 || input.TargetHours is < 0 or > 24) return Bad("Jam harus 0–24");
    var s = await db.DailySprints.FindAsync(id);
    if (s is null) return Results.NotFound();
    s.Status = input.Status;
    s.ActualHours = input.ActualHours;
    s.TargetHours = input.TargetHours;
    s.TaskSummary = Trim(input.TaskSummary, 4000) ?? "";
    s.Notes = Trim(input.Notes, 4000);
    if (input.LinkedInAction is not null) s.LinkedInAction = Trim(input.LinkedInAction, 4000);
    await db.SaveChangesAsync();
    return Results.Ok(s);
});

// Upsert sprint per tanggal (untuk AI/script). Actual hours yang sudah tercatat tidak disentuh.
api.MapPost("/sprints/bulk", async (AppDb db, List<SprintUpsert> inputs) =>
{
    if (inputs is not { Count: > 0 and <= 500 }) return Bad("Kirim 1–500 item");
    string[] days = ["Minggu", "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu"];
    var existing = await db.DailySprints.ToDictionaryAsync(x => x.Date);
    int created = 0, updated = 0;
    foreach (var (input, i) in inputs.Select((x, i) => (x, i)))
    {
        var status = input.Status ?? SprintStatus.Belum;
        if (!SprintStatus.All.Contains(status)) return Bad($"Item {i}: status tidak valid");
        if (input.TargetHours is < 0 or > 24) return Bad($"Item {i}: jam harus 0–24");
        if (string.IsNullOrWhiteSpace(input.TaskSummary)) return Bad($"Item {i}: taskSummary wajib");
        if (!existing.TryGetValue(input.Date, out var sp)) { db.DailySprints.Add(existing[input.Date] = sp = new DailySprint { Date = input.Date }); created++; }
        else updated++;
        sp.DayName = days[(int)input.Date.DayOfWeek];
        sp.TargetHours = input.TargetHours;
        sp.TaskSummary = Trim(input.TaskSummary, 4000)!;
        sp.LinkedInAction = Trim(input.LinkedInAction, 4000);
        sp.Notes = Trim(input.Notes, 4000);
        sp.Status = status;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { created, updated });
});

api.MapPost("/sprints/{id:int}/reschedule", async (AppDb db, int id) =>
{
    var s = await db.DailySprints.FindAsync(id);
    if (s is null) return Results.NotFound();
    if (s.Status != SprintStatus.Belum || string.IsNullOrWhiteSpace(s.TaskSummary)) return Bad("Hanya task berstatus Belum yang bisa dipindah");
    var today = Today();
    var target = await db.DailySprints.Where(b => b.Status == SprintStatus.Buffer && b.Date > s.Date && b.Date >= today)
        .OrderBy(b => b.Date).FirstOrDefaultAsync();
    if (target is null) return Results.NotFound(new { error = "Tidak ada hari Buffer tersisa" });
    target.TaskSummary = s.TaskSummary;
    target.LinkedInAction = s.LinkedInAction;
    target.TargetHours = s.TargetHours > 0 ? s.TargetHours : target.TargetHours;
    target.Status = SprintStatus.Belum;
    target.Notes = Trim($"Pindahan dari {s.Date:dd/MM}. {target.Notes}".Trim(), 4000);
    s.Notes = Trim($"Dipindah ke {target.Date:dd/MM}. {s.Notes}".Trim(), 4000);
    s.TargetHours = 0;
    s.LinkedInAction = null;
    await db.SaveChangesAsync();
    return Results.Ok(new { from = s, to = target });
});

// ---------------- Roadmap & LinkedIn ----------------
api.MapGet("/roadmap", async (AppDb db) =>
{
    var (cfg, certs, plans) = await Load(db);
    var scores = Scoring.ScoreAll(certs, cfg);
    var milestones = await db.LinkedInMilestones.ToDictionaryAsync(m => m.MonthIndex);
    var months = plans.Select(p => p.MonthIndex).Concat(milestones.Keys).Distinct().Order().Select(m => new
    {
        monthIndex = m,
        label = m >= Scoring.OptionalMonth ? "Opsional" : $"Bulan {m}",
        period = plans.FirstOrDefault(p => p.MonthIndex == m)?.PeriodLabel ?? milestones.GetValueOrDefault(m)?.PeriodLabel,
        targetProfile = Scoring.PlannedProfile(plans, m, cfg),
        items = plans.Where(p => p.MonthIndex == m).Select(p => new
        {
            p.Id, p.WeekLabel, p.PlannedHours, p.PrimaryArea, p.SecondaryArea, p.Notes, p.IsSkipped,
            skippedEffective = Scoring.PlanSkipped(p, cfg),
            cert = Dto(p.Certification!, scores[p.CertificationId]),
        }),
        linkedIn = milestones.GetValueOrDefault(m),
    });
    return Results.Ok(new { months, vouchers = await db.Vouchers.OrderBy(v => v.Id).ToListAsync() });
});

api.MapPut("/plans/{id:int}", async (AppDb db, int id, PlanInput input) =>
{
    var p = await db.MonthlyPlans.FindAsync(id);
    if (p is null) return Results.NotFound();
    p.IsSkipped = input.IsSkipped;
    await db.SaveChangesAsync();
    return Results.Ok(p);
});

// Bulk plan upsert (AI / script): one plan slot per certification; sending another month moves it.
api.MapPost("/plans/bulk", async (AppDb db, List<PlanUpsert> inputs) =>
{
    if (inputs.Count is 0 or > 500) return Bad("Kirim 1–500 item");
    var certs = await db.Certifications.ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase);
    var plans = await db.MonthlyPlans.ToListAsync();
    var periods = plans.GroupBy(p => p.MonthIndex).ToDictionary(g => g.Key, g => g.First());
    int created = 0, updated = 0;
    foreach (var (input, i) in inputs.Select((x, i) => (x, i)))
    {
        if (!certs.TryGetValue(input.CertName?.Trim() ?? "", out var cert)) return Bad($"Item {i}: sertifikasi '{input.CertName}' belum ada (buat dulu via /api/certs/bulk)");
        if (input.MonthIndex is < 1 or > Scoring.OptionalMonth) return Bad($"Item {i}: monthIndex harus 1–{Scoring.OptionalMonth}");
        if (input.PlannedHours is < 0 or > 1000) return Bad($"Item {i}: plannedHours tidak valid");
        foreach (var a in new[] { input.PrimaryArea, input.SecondaryArea })
            if (!string.IsNullOrEmpty(a) && !Scoring.Areas.Contains(a)) return Bad($"Item {i}: area '{a}' tidak dikenal ({string.Join(", ", Scoring.Areas)})");

        var mine = plans.Where(p => p.CertificationId == cert.Id).ToList();
        var plan = mine.FirstOrDefault(p => p.MonthIndex == input.MonthIndex) ?? mine.FirstOrDefault();
        db.MonthlyPlans.RemoveRange(mine.Where(p => p != plan));
        if (plan is null) { db.MonthlyPlans.Add(plan = new MonthlyPlan { CertificationId = cert.Id }); plans.Add(plan); created++; } else updated++;
        plan.MonthIndex = input.MonthIndex;
        if (periods.TryGetValue(input.MonthIndex, out var refPlan) && refPlan != plan)
            (plan.PeriodLabel, plan.StartDate, plan.EndDate) = (refPlan.PeriodLabel, refPlan.StartDate, refPlan.EndDate);
        else if (input.MonthIndex == Scoring.OptionalMonth) plan.PeriodLabel = "Kalau ada waktu luang";
        plan.WeekLabel = Trim(input.WeekLabel, 128);
        plan.PlannedHours = input.PlannedHours ?? cert.EstimatedHours;
        plan.PrimaryArea = Trim(input.PrimaryArea, 64);
        plan.SecondaryArea = Trim(input.SecondaryArea, 64);
        plan.Notes = Trim(input.Notes, 4000);
        plan.IsSkipped = input.IsSkipped;
        plan.IsManual = true;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { created, updated });
});

api.MapPut("/linkedin/{id:int}", async (AppDb db, int id, MilestoneInput input) =>
{
    var m = await db.LinkedInMilestones.FindAsync(id);
    if (m is null) return Results.NotFound();
    (m.HeadlineDone, m.PostDone, m.RepoDone) = (input.HeadlineDone, input.PostDone, input.RepoDone);
    m.IsDone = input.IsDone ?? (m.HeadlineDone && m.PostDone && m.RepoDone);
    await db.SaveChangesAsync();
    return Results.Ok(m);
});

api.MapPut("/vouchers/{id:int}", async (AppDb db, int id, VoucherInput input) =>
{
    var v = await db.Vouchers.FindAsync(id);
    if (v is null) return Results.NotFound();
    v.Status = Trim(input.Status, 64);
    await db.SaveChangesAsync();
    return Results.Ok(v);
});

// ---------------- Config ----------------
api.MapGet("/config", async (AppDb db) => Results.Ok(await db.AppConfigs.OrderBy(c => c.Id).ToListAsync()));

api.MapPut("/config", async (AppDb db, Dictionary<string, string> input) =>
{
    var rows = await db.AppConfigs.ToDictionaryAsync(c => c.Key);
    foreach (var (k, v) in input)
    {
        if (!rows.TryGetValue(k, out var row)) return Bad($"Key tidak dikenal: {k}");
        var ok = k == nameof(ScoreConfig.IsOracleFree)
            ? bool.TryParse(v, out _)
            : double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && d >= 0 && d <= 1000
              && (k != nameof(ScoreConfig.DiminishingConstant) || d > 0);
        if (!ok) return Bad($"Nilai tidak valid untuk {k}: {v}");
        row.Value = v.Trim().ToLowerInvariant();
    }
    await db.SaveChangesAsync();
    return Results.Ok(rows.Values.OrderBy(c => c.Id));
});

// ---------------- Import / Export ----------------
api.MapPost("/import/excel", async (AppDb db, HttpRequest req) =>
{
    if (!req.HasFormContentType) return Bad("Gunakan multipart/form-data dengan field 'file'");
    var file = (await req.ReadFormAsync()).Files.GetFile("file");
    if (file is null || file.Length == 0) return Bad("File kosong");
    if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) return Bad("Hanya file .xlsx");
    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    ms.Position = 0;
    try { return Results.Ok(await ExcelImport.RunAsync(db, ms)); }
    catch (Exception ex) when (ex is not OperationCanceledException and not DbUpdateException)
    {
        app.Logger.LogWarning(ex, "Import gagal");
        return Bad("File tidak bisa dibaca sebagai workbook .xlsx yang valid");
    }
});

api.MapGet("/export/excel", async (AppDb db) =>
    Results.File(await ExcelExport.RunAsync(db), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        $"cert-sprint-backup-{Today():yyyyMMdd}.xlsx"));

app.MapFallbackToFile("index.html");
app.Run();

// ---------------- helpers ----------------
static IResult Bad(string msg) => Results.BadRequest(new { error = msg });

static string? Trim(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

static TimeZoneInfo TryTz(string id)
{
    try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
    catch (TimeZoneNotFoundException) { return TimeZoneInfo.CreateCustomTimeZone("UTC+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7"); }
}

static async Task<(ScoreConfig, List<Certification>, List<MonthlyPlan>)> Load(AppDb db)
{
    var cfg = ScoreConfig.From(await db.AppConfigs.ToDictionaryAsync(c => c.Key, c => c.Value));
    var certs = await db.Certifications.ToListAsync();
    var plans = await db.MonthlyPlans.ToListAsync(); // Certification nav fixed up by the tracked certs above
    return (cfg, certs, plans);
}

static async Task<object> CertDto(AppDb db, int id)
{
    var (cfg, certs, _) = await Load(db);
    return Dto(certs.First(c => c.Id == id), Scoring.ScoreAll(certs, cfg)[id]);
}

static object Dto(Certification c, CertScore s) => new
{
    c.Id, c.Name, c.Category, c.Provider, c.Url, c.CredentialType, c.IsFree, c.CostText, c.CostFactor, c.EstimatedHours,
    c.ActualHoursLogged, c.CredentialValue, c.Relevance, c.ExpiryRisk, c.RecruiterDemand, c.VerificationFactor, c.Status,
    c.WhyWorth, c.Notes, c.Priority, s.Worth, s.LinkedIn, s.RankFree, s.Recommendation, s.EffectiveStatus,
};

record LogRequest(int CertificationId, double Hours);
record SprintInput(string Status, double ActualHours, double TargetHours, string? TaskSummary, string? Notes, string? LinkedInAction = null);
record PlanInput(bool IsSkipped);
record SprintUpsert(DateOnly Date, double TargetHours, string TaskSummary, string? LinkedInAction, string? Notes, string? Status = null);
record PlanUpsert(string CertName, int MonthIndex, string? WeekLabel, double? PlannedHours, string? PrimaryArea, string? SecondaryArea, string? Notes, bool IsSkipped = false);
record MilestoneInput(bool HeadlineDone, bool PostDone, bool RepoDone, bool? IsDone);
record VoucherInput(string? Status);

record CertInput(string Name, string? Category, string? Provider, string? Url, string? CredentialType, string? CostText,
    double CostFactor, double EstimatedHours, int CredentialValue, int Relevance, int ExpiryRisk, int RecruiterDemand,
    double VerificationFactor, string Status, string? WhyWorth, string? Notes, int? Priority = null)
{
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > 255) return "Nama wajib (maks 255)";
        if (CredentialValue is < 1 or > 5 || Relevance is < 1 or > 5 || RecruiterDemand is < 1 or > 5) return "Nilai/Relevansi/Demand harus 1–5";
        if (ExpiryRisk is < 0 or > 5) return "Risiko Hilang harus 0–5";
        if (CostFactor is < 0 or > 1 || VerificationFactor is < 0 or > 1) return "Faktor Biaya / Verifikasi harus 0–1";
        if (EstimatedHours is <= 0 or > 10_000) return "Estimasi jam harus > 0";
        if (!CertStatus.All.Contains(Status)) return "Status tidak valid";
        if (Priority is < 0 or > 3) return "Prioritas harus 0–3";
        if (Url is { Length: > 0 } u && (u.Length > 1024 || !(u.StartsWith("https://") || u.StartsWith("http://")))) return "URL harus http(s)";
        return null;
    }

    public void Apply(Certification c)
    {
        c.Name = Name.Trim(); c.Category = Category?.Trim(); c.Provider = Provider?.Trim(); c.Url = string.IsNullOrWhiteSpace(Url) ? null : Url.Trim();
        c.CredentialType = CredentialType; c.CostText = CostText; c.CostFactor = CostFactor; c.IsFree = CostFactor >= 1;
        c.EstimatedHours = EstimatedHours; c.CredentialValue = CredentialValue; c.Relevance = Relevance; c.ExpiryRisk = ExpiryRisk;
        c.RecruiterDemand = RecruiterDemand; c.VerificationFactor = VerificationFactor; c.Status = Status; c.WhyWorth = WhyWorth; c.Notes = Notes;
        if (Priority is { } p) c.Priority = p; // null = tidak diubah (bulk AI aman)
    }
}
