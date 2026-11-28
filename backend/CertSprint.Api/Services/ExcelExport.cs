using CertSprint.Api.Data;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace CertSprint.Api.Services;

/// <summary>Backup workbook using the same sheet names/headers as the importer, so it can be re-imported.</summary>
public static class ExcelExport
{
    public static async Task<byte[]> RunAsync(AppDb db)
    {
        var cfgKv = await db.AppConfigs.ToDictionaryAsync(c => c.Key, c => c.Value);
        var cfg = ScoreConfig.From(cfgKv);
        var certs = await db.Certifications.OrderBy(c => c.SortOrder).ToListAsync();
        var plans = await db.MonthlyPlans.Include(p => p.Certification).OrderBy(p => p.MonthIndex).ThenBy(p => p.Id).ToListAsync();
        var scores = Scoring.ScoreAll(certs, cfg);
        using var wb = new XLWorkbook();

        Table(wb, "Daftar Worth", ["Kategori", "Nama", "Provider", "Link", "Kredensial", "Biaya", "Estimasi Jam", "Nilai Kredensial (1-5)",
            "Relevansi untuk Target (1-5)", "Faktor Biaya (0-1)", "Risiko Hilang (0-5)", "Skor Worth", "Status Saya", "Kenapa worth / tidak",
            "Catatan", "Demand Recruiter (1-5)", "Verifikasi (0-1)", "Skor LinkedIn (0-10)", "Rekomendasi", "Jam Aktual", "Prioritas (0-3)"],
            certs.Where(c => c.Status != CertStatus.Retired).Select(c => new object?[] { c.Category, c.Name, c.Provider, c.Url, c.CredentialType, c.CostText,
                c.EstimatedHours, c.CredentialValue, c.Relevance, c.CostFactor, c.ExpiryRisk, scores[c.Id].Worth, c.Status, c.WhyWorth, c.Notes,
                c.RecruiterDemand, c.VerificationFactor, scores[c.Id].LinkedIn, scores[c.Id].Recommendation, c.ActualHoursLogged, c.Priority }));

        var rb = Table(wb, "Rencana Bulanan", ["Bulan", "Periode", "Minggu", "Nama", "Kategori", "Jam", "Skor LinkedIn", "Link", "Status Rencana",
            "Status Saya", "Catatan", "No Bulan", "Area Utama", "Area Kedua"],
            plans.Select(p => new object?[] { MonthLabel(p.MonthIndex), p.PeriodLabel, p.WeekLabel, p.Certification!.Name, p.Certification.Category,
                p.PlannedHours, Scoring.LinkedIn(p.Certification), p.Certification.Url, Scoring.PlanSkipped(p, cfg) ? "SKIP" : "Ambil",
                p.Certification.Status, p.Notes, p.MonthIndex, p.PrimaryArea, p.SecondaryArea }), startRow: 5);
        rb.Cell(2, 1).Value = "Sertifikasi Oracle masih gratis?";
        rb.Cell(2, 3).Value = cfg.IsOracleFree ? "Ya" : "Tidak";

        Table(wb, "Sprint Harian", ["Tanggal", "Hari", "Jam target", "Yang dikerjakan", "Selesai hari ini → aksi LinkedIn", "Jam aktual", "Status", "Catatan"],
            (await db.DailySprints.OrderBy(s => s.Date).ToListAsync()).Select(s => new object?[] { s.Date.ToDateTime(TimeOnly.MinValue), s.DayName,
                s.TargetHours, s.TaskSummary, s.LinkedInAction, s.ActualHours, s.Status == SprintStatus.Done ? "Selesai" : s.Status, s.Notes }))
            .Column(1).Style.DateFormat.Format = "yyyy-mm-dd";

        Table(wb, "Rencana LinkedIn", ["Bulan", "Periode", "Fokus belajar penting", "Update profil LinkedIn", "Ide post LinkedIn", "Proyek GitHub / Featured",
            "Aksi voucher & sponsor", "Skor Profil target", "Status"],
            (await db.LinkedInMilestones.OrderBy(m => m.MonthIndex).ToListAsync()).Select(m => new object?[] { MonthLabel(m.MonthIndex), m.PeriodLabel,
                m.LearningFocus, m.HeadlineDraft, m.PostIdea, m.GithubRepoTarget, m.VoucherAction,
                Scoring.PlannedProfile(plans, m.MonthIndex, cfg).Score, m.IsDone ? "Selesai" : "Belum" }));

        Table(wb, "Voucher & Sponsor", ["#", "Program", "Vendor", "Yang didapat", "Syarat / untuk siapa", "Window (perkiraan)", "Bulan di plan",
            "Aksi kamu", "Target cert", "Prioritas", "Status", "Link"],
            (await db.Vouchers.OrderBy(v => v.Id).ToListAsync()).Select((v, i) => new object?[] { i + 1, v.ProgramName, v.Vendor, v.Benefit,
                v.Requirement, v.WindowPeriod, v.TargetMonth, v.ActionRequired, v.TargetCert, v.Priority, v.Status, v.Link }));

        Table(wb, "Sudah Tidak Berlaku", ["Item", "Status", "Keterangan"],
            certs.Where(c => c.Status == CertStatus.Retired).Select(c => new object?[] { c.Name, "Retired", c.Notes }));

        var sp = wb.AddWorksheet("Skor Profil");
        Labels(sp, [("Skor dasar pengalaman", cfg.BaseProfileScore), ("Maks poin Kekuatan Kredensial", cfg.MaxCredentialPoints),
            ("Konstanta diminishing return", cfg.DiminishingConstant), ("Poin per Area Target", cfg.PointsPerArea),
            ("Skor LinkedIn minimal agar area dihitung", cfg.MinAreaScore), ("Sisa poin untuk sertifikasi berbayar", cfg.PaidRemainingPoints)]);
        var cara = wb.AddWorksheet("Cara");
        Labels(cara, [("Bobot Risiko Hilang", cfg.ExpiryRiskWeight), ("Eksponen Jam", cfg.HourExponent)]);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    static string MonthLabel(int m) => m >= Scoring.OptionalMonth ? "Opsional" : $"Bulan {m}";

    static IXLWorksheet Table(XLWorkbook wb, string name, string[] headers, IEnumerable<object?[]> rows, int startRow = 1)
    {
        var ws = wb.AddWorksheet(name);
        for (var i = 0; i < headers.Length; i++) ws.Cell(startRow, i + 1).Value = headers[i];
        ws.Row(startRow).Style.Font.Bold = true;
        var r = startRow + 1;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++) ws.Cell(r, i + 1).Value = XLCellValue.FromObject(row[i]);
            r++;
        }
        return ws;
    }

    static void Labels(IXLWorksheet ws, (string label, double value)[] items)
    {
        for (var i = 0; i < items.Length; i++) { ws.Cell(i + 1, 1).Value = items[i].label; ws.Cell(i + 1, 2).Value = items[i].value; }
    }
}
