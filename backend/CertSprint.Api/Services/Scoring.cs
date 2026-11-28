using System.Globalization;
using CertSprint.Api.Data;

namespace CertSprint.Api.Services;

/// <summary>Weights from sheets 'Cara' and 'Skor Profil'.</summary>
public record ScoreConfig(
    double BaseProfileScore = 55, double MaxCredentialPoints = 12, double DiminishingConstant = 40,
    double ExpiryRiskWeight = 0.50, double HourExponent = 0.33, bool IsOracleFree = true,
    double PointsPerArea = 3, double MinAreaScore = 6, double PaidRemainingPoints = 15)
{
    public static readonly Dictionary<string, (string Default, string Description)> Keys = new()
    {
        [nameof(BaseProfileScore)] = ("55", "Skor dasar pengalaman tanpa sertifikasi"),
        [nameof(MaxCredentialPoints)] = ("12", "Maks poin Kekuatan Kredensial"),
        [nameof(DiminishingConstant)] = ("40", "Konstanta diminishing return (makin besar = makin lambat jenuh)"),
        [nameof(ExpiryRiskWeight)] = ("0.5", "Bobot Risiko Hilang (0 = abaikan deadline promo)"),
        [nameof(HourExponent)] = ("0.33", "Eksponen Jam (makin besar = makin menghukum course lama)"),
        [nameof(IsOracleFree)] = ("true", "Sertifikasi Oracle masih gratis?"),
        [nameof(PointsPerArea)] = ("3", "Poin per Area Target yang tercakup"),
        [nameof(MinAreaScore)] = ("6", "Skor LinkedIn minimal agar area dihitung"),
        [nameof(PaidRemainingPoints)] = ("15", "Sisa poin untuk sertifikasi berbayar + portofolio"),
    };

    public static ScoreConfig From(IDictionary<string, string> kv)
    {
        double D(string k) => kv.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d : double.Parse(Keys[k].Default, CultureInfo.InvariantCulture);
        return new ScoreConfig(D(nameof(BaseProfileScore)), D(nameof(MaxCredentialPoints)), D(nameof(DiminishingConstant)),
            D(nameof(ExpiryRiskWeight)), D(nameof(HourExponent)),
            !kv.TryGetValue(nameof(IsOracleFree), out var o) || !bool.TryParse(o, out var b) || b,
            D(nameof(PointsPerArea)), D(nameof(MinAreaScore)), D(nameof(PaidRemainingPoints)));
    }
}

public record CertScore(int Id, double Worth, double LinkedIn, int? RankFree, string Recommendation, string EffectiveStatus);
public record ProfileScore(double TotalLinkedIn, double Credential, int AreasCovered, List<string> Areas, double Score);

public static class Scoring
{
    public static readonly string[] Areas = ["Cloud Architecture", "AI", "Azure / .NET", "AWS / Multi-cloud", "Data & Database", "Container & DevOps"];
    public const int OptionalMonth = 11;

    static double Round(double v, int d) => Math.Round(v, d, MidpointRounding.AwayFromZero);

    // Daftar Worth!N: ROUND(J*K*L/I^Cara!C5 + Cara!C4*J*M/5, 2)
    public static double Worth(Certification c, ScoreConfig cfg) =>
        Round(c.CredentialValue * c.Relevance * c.CostFactor / Math.Pow(Math.Max(c.EstimatedHours, 0.01), cfg.HourExponent)
              + cfg.ExpiryRiskWeight * c.CredentialValue * c.ExpiryRisk / 5.0, 2);

    // Daftar Worth!T: ROUND((J+R)*S, 1)
    public static double LinkedIn(Certification c) => Round((c.CredentialValue + c.RecruiterDemand) * c.VerificationFactor, 1);

    // Rencana Bulanan!I: Oracle free items become "SKIP – sudah berbayar" when C3 = "Tidak"
    public static bool IsOracleFreeItem(Certification c) =>
        c.CostFactor >= 1 && ((c.Category ?? "").Contains("Oracle", StringComparison.OrdinalIgnoreCase)
                              || (c.Provider ?? "").Contains("Oracle", StringComparison.OrdinalIgnoreCase));

    public static string EffectiveStatus(Certification c, ScoreConfig cfg) =>
        !cfg.IsOracleFree && IsOracleFreeItem(c) && c.Status != CertStatus.Done ? CertStatus.Skipped : c.Status;

    static bool Excluded(string status) => status is CertStatus.Skipped or CertStatus.Retired;

    // Daftar Worth!A/W/B: rank by Worth desc (tie: row order), "Rank Gratis" among CostFactor = 1.
    public static Dictionary<int, CertScore> ScoreAll(IEnumerable<Certification> certs, ScoreConfig cfg)
    {
        var rows = certs.Select(c => (c, worth: Worth(c, cfg), eff: EffectiveStatus(c, cfg)))
            .OrderByDescending(x => x.worth).ThenBy(x => x.c.SortOrder).ThenBy(x => x.c.Id).ToList();
        var result = new Dictionary<int, CertScore>();
        var freeRank = 0;
        foreach (var (c, worth, eff) in rows)
        {
            int? rank = null;
            string rec;
            if (Excluded(eff)) rec = eff == CertStatus.Retired ? "Tidak berlaku" : "Skip";
            else if (c.CostFactor < 1) rec = "5. Berbayar – lihat nanti";
            else
            {
                rank = ++freeRank;
                rec = rank <= 10 ? "1. Ambil sekarang" : rank <= 22 ? "2. Lanjut berikutnya" : rank <= 32 ? "3. Opsional" : "4. Nanti / skip";
            }
            result[c.Id] = new CertScore(c.Id, worth, LinkedIn(c), rank, rec, eff);
        }
        return result;
    }

    public static bool PlanSkipped(MonthlyPlan p, ScoreConfig cfg) =>
        p.IsSkipped || p.Certification is null || Excluded(EffectiveStatus(p.Certification, cfg));

    static ProfileScore Profile(List<(double linkedIn, string? a1, string? a2)> items, ScoreConfig cfg)
    {
        var total = Round(items.Sum(i => i.linkedIn), 1);
        var cred = Round(cfg.MaxCredentialPoints * (1 - Math.Exp(-total / cfg.DiminishingConstant)), 1);
        var covered = Areas.Where(a => items.Any(i => i.linkedIn >= cfg.MinAreaScore && (i.a1 == a || i.a2 == a))).ToList();
        var score = Math.Min(100, Round(cfg.BaseProfileScore + cred + covered.Count * cfg.PointsPerArea, 1));
        return new ProfileScore(total, cred, covered.Count, covered, score);
    }

    // Skor Profil row "Bulan N": cumulative plan up to month N, SKIP excluded.
    public static ProfileScore PlannedProfile(IEnumerable<MonthlyPlan> plans, int month, ScoreConfig cfg) =>
        Profile(plans.Where(p => p.MonthIndex <= month && !PlanSkipped(p, cfg))
            .Select(p => (LinkedIn(p.Certification!), p.PrimaryArea, p.SecondaryArea)).ToList(), cfg);

    // Same curve, but only certifications actually marked Done.
    public static ProfileScore CurrentProfile(IEnumerable<Certification> certs, IEnumerable<MonthlyPlan> plans, ScoreConfig cfg)
    {
        var areaByCert = plans.GroupBy(p => p.CertificationId).ToDictionary(g => g.Key, g => g.First());
        return Profile(certs.Where(c => c.Status == CertStatus.Done)
            .Select(c => areaByCert.TryGetValue(c.Id, out var p) ? (LinkedIn(c), p.PrimaryArea, p.SecondaryArea) : (LinkedIn(c), (string?)null, (string?)null))
            .ToList(), cfg);
    }

    public static int CurrentMonth(IEnumerable<MonthlyPlan> plans, DateOnly today)
    {
        var started = plans.Where(p => p.MonthIndex < OptionalMonth && p.StartDate <= today).Select(p => p.MonthIndex).ToList();
        return started.Count == 0 ? 1 : started.Max();
    }
}
