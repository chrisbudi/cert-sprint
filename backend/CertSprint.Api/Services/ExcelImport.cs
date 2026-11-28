using System.Globalization;
using System.Text.RegularExpressions;
using CertSprint.Api.Data;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace CertSprint.Api.Services;

public record ImportResult(Dictionary<string, int> Upserted, List<string> Warnings);

/// <summary>Idempotent upsert of the workbook. Columns are located by header text, not position.</summary>
public static partial class ExcelImport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] IdMonths = ["jan", "feb", "mar", "apr", "mei", "jun", "jul", "agu", "sep", "okt", "nov", "des"];

    public static async Task<ImportResult> RunAsync(AppDb db, Stream xlsx)
    {
        using var wb = new XLWorkbook(xlsx);
        var res = new ImportResult([], []);

        var certs = await db.Certifications.ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var plans = await db.MonthlyPlans.Include(p => p.Certification).ToListAsync();
        var sprints = await db.DailySprints.ToDictionaryAsync(s => s.Date);
        var milestones = await db.LinkedInMilestones.ToDictionaryAsync(m => m.MonthIndex);
        var vouchers = await db.Vouchers.ToDictionaryAsync(v => v.ProgramName, StringComparer.OrdinalIgnoreCase);
        var configs = await db.AppConfigs.ToDictionaryAsync(c => c.Key);

        void SetConfig(string key, string value)
        {
            if (!configs.TryGetValue(key, out var c))
                db.AppConfigs.Add(configs[key] = c = new AppConfig { Key = key, Description = ScoreConfig.Keys[key].Description });
            c.Value = value;
            Count(res, "AppConfigs");
        }

        Certification Cert(string name)
        {
            if (!certs.TryGetValue(name, out var c))
                db.Certifications.Add(certs[name] = c = new Certification { Name = name, SortOrder = 10_000 + certs.Count });
            return c;
        }

        // ---- Cara + Skor Profil -> AppConfigs
        if (Sheet(wb, "Cara", res) is { } cara)
        {
            ConfigFromLabel(cara, "Bobot Risiko Hilang", nameof(ScoreConfig.ExpiryRiskWeight));
            ConfigFromLabel(cara, "Eksponen Jam", nameof(ScoreConfig.HourExponent));
        }
        if (Sheet(wb, "Skor Profil", res) is { } sp)
        {
            ConfigFromLabel(sp, "Skor dasar", nameof(ScoreConfig.BaseProfileScore));
            ConfigFromLabel(sp, "Maks poin", nameof(ScoreConfig.MaxCredentialPoints));
            ConfigFromLabel(sp, "Konstanta diminishing", nameof(ScoreConfig.DiminishingConstant));
            ConfigFromLabel(sp, "Poin per Area", nameof(ScoreConfig.PointsPerArea));
            ConfigFromLabel(sp, "Skor LinkedIn minimal", nameof(ScoreConfig.MinAreaScore));
            ConfigFromLabel(sp, "Sisa poin", nameof(ScoreConfig.PaidRemainingPoints));
        }
        void ConfigFromLabel(IXLWorksheet ws, string label, string key)
        {
            var v = Num(LabelCell(ws, label)?.CellRight());
            if (v is { } d) SetConfig(key, d.ToString(Inv));
            else res.Warnings.Add($"{ws.Name}: label '{label}' tidak ditemukan");
        }

        // ---- Daftar Worth -> Certifications
        if (Sheet(wb, "Daftar Worth", res) is { } dw && Header(dw, "Nama", "Faktor Biaya") is { } h)
        {
            foreach (var row in Rows(dw, h, "Nama"))
            {
                var c = Cert(Text(row, h, "Nama")!);
                c.SortOrder = row.RowNumber();
                c.Category = Text(row, h, "Kategori");
                c.Provider = Text(row, h, "Provider");
                c.Url = Link(row, h, "Link") ?? c.Url;
                c.CredentialType = Text(row, h, "Kredensial");
                c.CostText = Text(row, h, "Biaya");
                c.EstimatedHours = Num(row, h, "Estimasi Jam") ?? c.EstimatedHours;
                c.CredentialValue = (int)(Num(row, h, "Nilai Kredensial") ?? c.CredentialValue);
                c.Relevance = (int)(Num(row, h, "Relevansi") ?? c.Relevance);
                c.CostFactor = Num(row, h, "Faktor Biaya") ?? c.CostFactor;
                c.IsFree = c.CostFactor >= 1;
                c.ExpiryRisk = (int)(Num(row, h, "Risiko Hilang") ?? c.ExpiryRisk);
                c.RecruiterDemand = (int)(Num(row, h, "Demand Recruiter") ?? c.RecruiterDemand);
                c.VerificationFactor = Num(row, h, "Verifikasi") ?? c.VerificationFactor;
                c.WhyWorth = Text(row, h, "Kenapa");
                c.Notes = Text(row, h, "Catatan");
                c.Status = MergeStatus(c.Status, MapCertStatus(Text(row, h, "Status Saya")));
                if (Num(row, h, "Prioritas") is { } pr && pr is >= 0 and <= 3) c.Priority = (int)pr;
                Count(res, "Certifications");
            }
        }

        // ---- Rencana Bulanan -> MonthlyPlans (+ IsOracleFree from C3)
        if (Sheet(wb, "Rencana Bulanan", res) is { } rb)
        {
            if (LabelCell(rb, "Sertifikasi Oracle masih gratis") is { } oc)
            {
                var ans = oc.Worksheet.Row(oc.Address.RowNumber).CellsUsed().Skip(1).Select(x => x.GetString().Trim()).FirstOrDefault();
                if (ans is "Ya" or "Tidak") SetConfig(nameof(ScoreConfig.IsOracleFree), (ans == "Ya").ToString().ToLowerInvariant());
            }
            if (Header(rb, "Nama", "No Bulan") is { } ph)
            {
                var seen = new HashSet<MonthlyPlan>();
                foreach (var row in Rows(rb, ph, "Nama"))
                {
                    var name = Text(row, ph, "Nama")!;
                    var month = (int?)Num(row, ph, "No Bulan");
                    if (month is null) { res.Warnings.Add($"Rencana Bulanan baris {row.RowNumber()}: No Bulan kosong"); continue; }
                    var cert = Cert(name);
                    cert.Category ??= Text(row, ph, "Kategori");
                    cert.Url ??= Link(row, ph, "Link");
                    if (cert.Id == 0 && Num(row, ph, "Jam") is { } jam) cert.EstimatedHours = jam;
                    cert.Status = MergeStatus(cert.Status, MapCertStatus(Text(row, ph, "Status Saya")));

                    var plan = plans.FirstOrDefault(p => p.MonthIndex == month && p.Certification == cert);
                    if (plan is null) { plans.Add(plan = new MonthlyPlan { MonthIndex = month.Value, Certification = cert }); db.MonthlyPlans.Add(plan); }
                    plan.PeriodLabel = Text(row, ph, "Periode") ?? "";
                    (plan.StartDate, plan.EndDate) = ParsePeriod(plan.PeriodLabel);
                    plan.WeekLabel = Text(row, ph, "Minggu");
                    plan.PlannedHours = Num(row, ph, "Jam") ?? 0;
                    plan.PrimaryArea = Text(row, ph, "Area Utama");
                    plan.SecondaryArea = Text(row, ph, "Area Kedua");
                    plan.Notes = Text(row, ph, "Catatan");
                    // Oracle "SKIP" comes from the C3 toggle formula; that is handled by IsOracleFree, not persisted.
                    plan.IsSkipped = (Text(row, ph, "Status Rencana") ?? "").StartsWith("SKIP", StringComparison.OrdinalIgnoreCase) && !Scoring.IsOracleFreeItem(cert);
                    plan.IsManual = false; // now owned by the sheet
                    seen.Add(plan);
                    Count(res, "MonthlyPlans");
                }
                // The sheet owns Excel-sourced plans: rows no longer in it are removed. Plans added via API (IsManual) stay.
                foreach (var stale in plans.Where(p => !seen.Contains(p) && !p.IsManual).ToList())
                {
                    db.MonthlyPlans.Remove(stale);
                    plans.Remove(stale);
                    Count(res, "MonthlyPlansRemoved");
                }
            }
        }

        // ---- Sprint Harian -> DailySprints
        if (Sheet(wb, "Sprint Harian", res) is { } sh && Header(sh, "Tanggal", "Jam target") is { } sth)
        {
            foreach (var row in Rows(sh, sth, "Tanggal"))
            {
                if (DateOf(row.Cell(sth["Tanggal"])) is not { } date) continue;
                if (!sprints.TryGetValue(date, out var s)) db.DailySprints.Add(sprints[date] = s = new DailySprint { Date = date });
                s.DayName = Text(row, sth, "Hari") ?? "";
                s.TargetHours = Num(row, sth, "Jam target") ?? 0;
                s.TaskSummary = Text(row, sth, "Yang dikerjakan") ?? "";
                s.LinkedInAction = Text(row, sth, "Selesai hari ini");
                if (Num(row, sth, "Jam aktual") is { } actual && actual > 0) s.ActualHours = actual;
                s.Notes = Text(row, sth, "Catatan") ?? s.Notes;
                var st = Text(row, sth, "Status");
                if (st is "Selesai" or "Done") s.Status = SprintStatus.Done;
                else if (s.Status != SprintStatus.Done)
                    s.Status = s.TaskSummary.StartsWith("BUFFER", StringComparison.OrdinalIgnoreCase) ? SprintStatus.Buffer : SprintStatus.Belum;
                Count(res, "DailySprints");
            }
        }

        // ---- Rencana LinkedIn -> LinkedInMilestones
        if (Sheet(wb, "Rencana LinkedIn", res) is { } rl && Header(rl, "Bulan", "Fokus belajar") is { } lh)
        {
            foreach (var row in Rows(rl, lh, "Bulan"))
            {
                var label = Text(row, lh, "Bulan")!;
                if (!label.StartsWith("Bulan", StringComparison.OrdinalIgnoreCase) && !label.StartsWith("Opsional", StringComparison.OrdinalIgnoreCase)) continue;
                if (MonthIndexOf(label) is not { } mi) continue;
                if (!milestones.TryGetValue(mi, out var m)) db.LinkedInMilestones.Add(milestones[mi] = m = new LinkedInMilestone { MonthIndex = mi });
                m.PeriodLabel = Text(row, lh, "Periode") ?? "";
                m.LearningFocus = Text(row, lh, "Fokus belajar");
                m.HeadlineDraft = Text(row, lh, "Update profil");
                m.PostIdea = Text(row, lh, "Ide post");
                m.GithubRepoTarget = Text(row, lh, "Proyek GitHub");
                m.VoucherAction = Text(row, lh, "Aksi voucher");
                m.TargetProfileScore = Num(row, lh, "Skor Profil target") ?? m.TargetProfileScore;
                if (Text(row, lh, "Status") is "Selesai" or "Done") m.IsDone = true;
                Count(res, "LinkedInMilestones");
            }
        }

        // ---- Voucher & Sponsor -> Vouchers
        if (Sheet(wb, "Voucher & Sponsor", res) is { } vs && Header(vs, "Program", "Vendor") is { } vh)
        {
            foreach (var row in Rows(vs, vh, "Program"))
            {
                var name = Text(row, vh, "Program")!;
                if (!vouchers.TryGetValue(name, out var v)) db.Vouchers.Add(vouchers[name] = v = new Voucher { ProgramName = name });
                v.Vendor = Text(row, vh, "Vendor");
                v.Benefit = Text(row, vh, "Yang didapat");
                v.Requirement = Text(row, vh, "Syarat");
                v.WindowPeriod = Text(row, vh, "Window");
                v.TargetMonth = Text(row, vh, "Bulan di plan");
                v.ActionRequired = Text(row, vh, "Aksi");
                v.TargetCert = Text(row, vh, "Target cert");
                v.Priority = Text(row, vh, "Prioritas");
                var st = Text(row, vh, "Status");
                if (st is not null && (v.Status is null || st != "Belum")) v.Status = st;
                v.Link = Link(row, vh, "Link") ?? v.Link;
                Count(res, "Vouchers");
            }
        }

        // ---- Sudah Tidak Berlaku -> Certifications.Status = Retired
        if (Sheet(wb, "Sudah Tidak Berlaku", res) is { } stb && Header(stb, "Item", "Keterangan") is { } rh)
        {
            foreach (var row in Rows(stb, rh, "Item"))
            {
                var name = Text(row, rh, "Item")!;
                var isNew = !certs.ContainsKey(name);
                var c = Cert(name);
                c.Status = CertStatus.Retired;
                if (isNew) { c.CostFactor = 0; c.IsFree = false; c.Category = "Tidak berlaku"; }
                c.Notes = string.Join(" — ", new[] { Text(row, rh, "Status"), Text(row, rh, "Keterangan") }.Where(x => x != null));
                Count(res, "Retired");
            }
        }

        foreach (var name in new[] { "Berbayar (Nanti)", "Rekomendasi", "Perbandingan DevOps", "Jalur AI" })
            if (wb.TryGetWorksheet(name, out _)) res.Warnings.Add($"{name}: sheet turunan, dihitung ulang dari Daftar Worth (tidak diimpor)");

        await db.SaveChangesAsync(); // single implicit transaction
        return res;
    }

    // ---------- helpers ----------
    static void Count(ImportResult r, string k) => r.Upserted[k] = r.Upserted.GetValueOrDefault(k) + 1;

    static IXLWorksheet? Sheet(XLWorkbook wb, string name, ImportResult res)
    {
        if (wb.TryGetWorksheet(name, out var ws)) return ws;
        res.Warnings.Add($"Sheet '{name}' tidak ada, dilewati");
        return null;
    }

    /// <summary>Find header row containing both labels (prefix match); returns label-prefix lookup.</summary>
    sealed class Hdr(int row, List<(string text, int col)> cols)
    {
        public int Row => row;
        public int this[string prefix] => TryGet(prefix) ?? throw new KeyNotFoundException(prefix);
        public int? TryGet(string prefix) => cols.Where(c => c.text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(c => (int?)c.col).FirstOrDefault();
    }

    static Hdr? Header(IXLWorksheet ws, string a, string b)
    {
        foreach (var row in ws.RowsUsed())
        {
            var cols = row.CellsUsed().Select(c => (text: c.GetString().Trim(), col: c.Address.ColumnNumber)).ToList();
            if (cols.Any(c => c.text.StartsWith(a, StringComparison.OrdinalIgnoreCase)) && cols.Any(c => c.text.StartsWith(b, StringComparison.OrdinalIgnoreCase)))
                return new Hdr(row.RowNumber(), cols);
        }
        return null;
    }

    static IEnumerable<IXLRow> Rows(IXLWorksheet ws, Hdr h, string keyCol)
    {
        var last = ws.LastRowUsed()?.RowNumber() ?? 0;
        for (var r = h.Row + 1; r <= last; r++)
        {
            var row = ws.Row(r);
            if (string.IsNullOrWhiteSpace(Raw(row.Cell(h[keyCol])))) continue;
            yield return row;
        }
    }

    static IXLCell? LabelCell(IXLWorksheet ws, string prefix) =>
        ws.CellsUsed().FirstOrDefault(c => c.GetString().Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Formula cells: use cached value so we never depend on ClosedXML's formula engine.</summary>
    static XLCellValue Val(IXLCell c) => c.HasFormula ? c.CachedValue : c.Value;
    static string Raw(IXLCell c) => Val(c).ToString(Inv).Trim();

    static string? Text(IXLRow row, Hdr h, string col) =>
        h.TryGet(col) is { } i && Raw(row.Cell(i)) is { Length: > 0 } s ? s : null;

    static double? Num(IXLRow row, Hdr h, string col) => h.TryGet(col) is { } i ? Num(row.Cell(i)) : null;

    static double? Num(IXLCell? c)
    {
        if (c is null) return null;
        var v = Val(c);
        if (v.IsNumber) return v.GetNumber();
        return double.TryParse(v.ToString(Inv).Replace(',', '.'), NumberStyles.Float, Inv, out var d) ? d : null;
    }

    static string? Link(IXLRow row, Hdr h, string col)
    {
        if (h.TryGet(col) is not { } i) return null;
        var c = row.Cell(i);
        if (c.HasHyperlink && c.GetHyperlink().ExternalAddress is { } u) return u.ToString();
        var s = Raw(c);
        return s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : null;
    }

    static DateOnly? DateOf(IXLCell c)
    {
        var v = Val(c);
        if (v.IsDateTime) return DateOnly.FromDateTime(v.GetDateTime());
        if (v.IsNumber) return DateOnly.FromDateTime(DateTime.FromOADate(v.GetNumber()));
        return DateOnly.TryParse(v.ToString(Inv), Inv, out var d) ? d : null;
    }

    public static int? MonthIndexOf(string label)
    {
        if (label.StartsWith("Opsional", StringComparison.OrdinalIgnoreCase)) return Scoring.OptionalMonth;
        var m = DigitRx().Match(label);
        return m.Success ? int.Parse(m.Value, Inv) : null;
    }

    /// <summary>"28 Nov – 31 Des 2026", "28 Des 2026 – 24 Jan 2027", "25 Jan – 21 Feb 2027".</summary>
    public static (DateOnly?, DateOnly?) ParsePeriod(string label)
    {
        var parts = label.Split(['–', '-'], 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return (null, null);
        var end = ParseIdDate(parts[1], null);
        if (end is null) return (null, null);
        var start = ParseIdDate(parts[0], end.Value.Year);
        if (start > end) start = start.Value.AddYears(-1);
        return (start, end);
    }

    static DateOnly? ParseIdDate(string s, int? defaultYear)
    {
        var p = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 2 || !int.TryParse(p[0], out var day)) return null;
        var mon = Array.FindIndex(IdMonths, m => p[1].StartsWith(m, StringComparison.OrdinalIgnoreCase)) + 1;
        int year = p.Length >= 3 && int.TryParse(p[2], out var y) ? y : defaultYear ?? 0;
        if (mon == 0 || year == 0) return null;
        try { return new DateOnly(year, mon, day); } catch (ArgumentOutOfRangeException) { return null; }
    }

    static string MapCertStatus(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "selesai" or "done" => CertStatus.Done,
        "proses" or "inprogress" or "sedang" => CertStatus.InProgress,
        "skip" or "skipped" => CertStatus.Skipped,
        _ => CertStatus.Belum,
    };

    /// <summary>Progress never goes backwards on re-import.</summary>
    static string MergeStatus(string current, string incoming)
    {
        if (incoming == CertStatus.Belum) return current;
        if (current == CertStatus.Done && incoming == CertStatus.InProgress) return current;
        return incoming;
    }

    [GeneratedRegex(@"\d+")] private static partial Regex DigitRx();
}
