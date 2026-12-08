using GymProSystem.Data;
using GymProSystem.Models;
using GymProSystem.Services;

namespace GymProSystem.Seeder;

/// Fills an EMPTY database with a realistic demo gym, so a coach can see the system "alive":
/// members in every state (active / expiring / expired / owing money), their payment history,
/// the last 5 weeks of attendance with shared lockers, championships, and height / weight.
///
/// Everything is generated RELATIVE TO TODAY, so the demo always looks current, and the data is
/// internally consistent:
///   * a member's remaining balance = plan price - what his payments for the current period add up to;
///   * he only attends on days his subscription is valid;
///   * a locker is never given to two visits that overlap, except friends who share one on purpose;
///   * nobody has two visits in the same day, nothing is dated in the future,
///     and nobody is "inside" unless he checked in earlier today and has not checked out.
/// The random generator uses a fixed seed: the same demo every time.
public static class DemoSeeder
{
    // ---- tuning ----
    private const int JustRenewed = 1000;   // DaysLeft value meaning "the current period starts today"
    private const int HistoryDays = 35;     // how far back attendance is generated
    private const int MinInsideNow = 6;     // keep the "currently inside" demo lively during opening hours

    // Plan names are read from GymService so they can never drift apart.
    private static readonly string Monthly = GymService.Plans[0].Name;      // حديد شهري
    private static readonly string MonthlyCardio = GymService.Plans[1].Name; // حديد + كارديو
    private static readonly string ThreeMonths = GymService.Plans[2].Name;
    private static readonly string SixMonths = GymService.Plans[3].Name;

    private sealed record MemberSpec(
        string Name, Gender Gender, int BirthYear, string Plan,
        int DaysLeft,             // days until the current period ends (negative = expired), or JustRenewed
        decimal Owes,             // what he still owes for the current period (0 = paid in full)
        string? Illness, int HeightCm, int WeightKg,
        int PriorPeriods,         // how many earlier periods he already paid (0 = brand new member)
        int VisitsPerWeek);

    private sealed record ChampionshipSpec(string Member, string Name, int DaysAgo, string? Placement, string? Category);

    private static readonly MemberSpec[] Specs =
    [
        // the first 8 keep the card ids 1001-1008 that the README mentions
        new("معتز المصري", Gender.Male, 2001, "PLACEHOLDER", 18, 0m, null, 178, 84, 3, 5),
        new("نوار الشلبي", Gender.Female, 1999, "PLACEHOLDER", 5, 70_000m, null, 165, 60, 1, 4),
        new("أحمد الشامي", Gender.Male, 1995, "PLACEHOLDER", -2, 0m, "ربو خفيف", 175, 79, 2, 3),
        new("سامر العلي", Gender.Male, 1988, "PLACEHOLDER", 45, 0m, "ضغط دم مرتفع", 182, 92, 1, 4),
        new("خالد الحمصي", Gender.Male, 2003, "PLACEHOLDER", 2, 75_000m, null, 172, 74, 1, 3),
        new("يوسف الدمشقي", Gender.Male, 1992, "PLACEHOLDER", -15, 0m, null, 180, 88, 2, 2),
        new("لينا القاسم", Gender.Female, 2000, "PLACEHOLDER", 12, 0m, null, 168, 58, 2, 4),
        new("ريما حداد", Gender.Female, 1997, "PLACEHOLDER", -6, 0m, "سكري من النوع الثاني", 160, 70, 0, 2),
        // men
        new("محمد الحلبي", Gender.Male, 1998, "PLACEHOLDER", 22, 0m, null, 176, 81, 4, 5),
        new("عمر الخطيب", Gender.Male, 2000, "PLACEHOLDER", 9, 0m, null, 181, 86, 2, 5),
        new("باسل العطار", Gender.Male, 1994, "PLACEHOLDER", 120, 0m, null, 185, 98, 0, 4),
        new("هادي النجار", Gender.Male, 2004, "PLACEHOLDER", 1, 0m, null, 172, 70, 1, 3),
        new("ياسر القباني", Gender.Male, 1991, "PLACEHOLDER", 15, 50_000m, "ألم أسفل الظهر (انزلاق غضروفي)", 178, 90, 3, 3),
        new("طارق سلامة", Gender.Male, 1989, "PLACEHOLDER", JustRenewed, 0m, null, 177, 87, 5, 5),
        new("فادي الأيوبي", Gender.Male, 1996, "PLACEHOLDER", 70, 0m, null, 179, 83, 0, 4),
        new("رامي حداد", Gender.Male, 2002, "PLACEHOLDER", -9, 0m, null, 174, 75, 1, 1),
        new("زياد الصباغ", Gender.Male, 1993, "PLACEHOLDER", 4, 100_000m, null, 183, 95, 2, 3),
        new("مازن دياب", Gender.Male, 1999, "PLACEHOLDER", 11, 0m, "إصابة قديمة بالركبة", 177, 82, 1, 3),
        new("كرم الحايك", Gender.Male, 2005, "PLACEHOLDER", 16, 0m, null, 170, 68, 0, 4),
        new("ماهر ديب", Gender.Male, 1987, "PLACEHOLDER", 150, 0m, null, 180, 94, 0, 5),
        new("نبيل الجبة", Gender.Male, 1990, "PLACEHOLDER", 3, 0m, null, 176, 85, 3, 2),
        new("وسيم العمر", Gender.Male, 1997, "PLACEHOLDER", 20, 40_000m, null, 181, 89, 1, 4),
        new("أنس البيطار", Gender.Male, 2006, "PLACEHOLDER", 24, 0m, null, 169, 66, 0, 3),
        new("حسام الشيخ", Gender.Male, 1992, "PLACEHOLDER", -20, 60_000m, null, 175, 80, 2, 0),
        new("لؤي سليمان", Gender.Male, 1995, "PLACEHOLDER", JustRenewed, 0m, null, 182, 89, 4, 4),
        new("جهاد الأتاسي", Gender.Male, 1985, "PLACEHOLDER", 7, 0m, "ضغط دم مرتفع", 173, 91, 6, 2),
        new("إياد الزعبي", Gender.Male, 2001, "PLACEHOLDER", 55, 0m, null, 178, 80, 0, 4),
        // women
        new("هبة المصري", Gender.Female, 2002, "PLACEHOLDER", 14, 0m, null, 163, 57, 3, 4),
        new("رنا الدباس", Gender.Female, 1998, "PLACEHOLDER", 6, 0m, null, 167, 62, 2, 3),
        new("دانا الخوري", Gender.Female, 2003, "PLACEHOLDER", 19, 65_000m, null, 160, 55, 1, 4),
        new("ميس الحكيم", Gender.Female, 1996, "PLACEHOLDER", 38, 0m, "فقر دم", 165, 59, 0, 3),
        new("لمى الشامي", Gender.Female, 2000, "PLACEHOLDER", -4, 0m, null, 162, 54, 1, 2),
        new("ياسمين الأسعد", Gender.Female, 1994, "PLACEHOLDER", 2, 0m, null, 170, 66, 2, 3),
        new("روان النحاس", Gender.Female, 2005, "PLACEHOLDER", 17, 0m, null, 164, 58, 0, 4),
        new("سلمى الخياط", Gender.Female, 1999, "PLACEHOLDER", 95, 0m, null, 166, 61, 0, 3),
        new("غنى الصالح", Gender.Female, 1991, "PLACEHOLDER", 10, 25_000m, "حساسية صدر", 161, 63, 4, 3),
    ];

    // Which plan each member has (same order as Specs). Kept apart so the table above stays readable.
    private static readonly string[] PlanOf =
    [
        Monthly, MonthlyCardio, Monthly, ThreeMonths, Monthly, MonthlyCardio, MonthlyCardio, ThreeMonths,   // 1001-1008
        Monthly, MonthlyCardio, SixMonths, Monthly, MonthlyCardio, Monthly, ThreeMonths, Monthly,
        MonthlyCardio, Monthly, Monthly, SixMonths, Monthly, MonthlyCardio, Monthly, Monthly,
        MonthlyCardio, Monthly, ThreeMonths,
        MonthlyCardio, Monthly, MonthlyCardio, ThreeMonths, Monthly, MonthlyCardio, Monthly, SixMonths, Monthly
    ];

    // Friends of the same gender who train together and share a locker.
    private static readonly (string A, string B)[] Friends =
    [
        ("معتز المصري", "أحمد الشامي"),
        ("سامر العلي", "خالد الحمصي"),
        ("عمر الخطيب", "محمد الحلبي"),
        ("لينا القاسم", "هبة المصري"),
        ("رنا الدباس", "دانا الخوري"),
    ];

    private static readonly ChampionshipSpec[] ChampionshipSpecs =
    [
        new("معتز المصري", "بطولة دمشق لكمال الأجسام", 400, "المركز الثاني", "وزن 80 كغ"),
        new("معتز المصري", "بطولة سوريا لكمال الأجسام", 1000, "المركز الثالث", "فئة الشباب"),
        new("محمد الحلبي", "بطولة ريف دمشق المفتوحة", 250, "المركز الأول", "وزن 80 كغ"),
        new("باسل العطار", "بطولة سوريا لكمال الأجسام", 520, "المركز الأول", "وزن 95 كغ"),
        new("باسل العطار", "بطولة حلب لكمال الأجسام", 1300, "المركز الثاني", "وزن 95 كغ"),
        new("باسل العطار", "كأس الجامعات السورية", 2000, "مشاركة", null),
        new("ماهر ديب", "بطولة سوريا للمحترفين", 300, "المركز الثالث", "فوق 90 كغ"),
        new("ماهر ديب", "بطولة دمشق لكمال الأجسام", 700, "المركز الأول", "فوق 90 كغ"),
        new("عمر الخطيب", "بطولة دمشق لكمال الأجسام", 180, "المركز الخامس", "وزن 85 كغ"),
        new("كرم الحايك", "بطولة الناشئين لكمال الأجسام", 1100, "المركز الثاني", "فئة الناشئين"),
        new("أنس البيطار", "بطولة الناشئين لكمال الأجسام", 800, "المركز الأول", "فئة الناشئين"),
        new("لؤي سليمان", "بطولة دمشق لكمال الأجسام", 450, "المركز الثالث", "وزن 85 كغ"),
        new("لينا القاسم", "بطولة الفيتنس للسيدات", 210, "المركز الأول", "فئة الفيتنس"),
        new("هبة المصري", "بطولة الفيتنس للسيدات", 210, "المركز الثالث", "فئة الفيتنس"),
        new("هبة المصري", "بطولة دمشق للسيدات", 600, "مشاركة", null),
        new("ياسمين الأسعد", "بطولة سوريا للسيدات", 330, "المركز الثاني", "فئة الفيتنس"),
    ];

    // ------------------------------------------------------------------------------------------

    private sealed class Built
    {
        public int Index;
        public MemberSpec Spec = null!;
        public Member Member = null!;
        public DateTime CoverageStart;   // first day covered by any of his paid periods
        public List<(DateTime Date, decimal Amount, string Note)> Payments = new();
    }

    private sealed class Visit
    {
        public Built Who = null!;
        public DateTime Start;
        public int Minutes;
        public Visit? Partner;           // the friend this visit shares a locker with
        public int? Locker;
        public DateTime End => Min(Start.AddMinutes(Minutes), Start.Date.AddHours(23.5));   // the gym closes at 23:30
    }

    /// Does nothing if the database already has members, so it is safe to call on every start.
    public static void Seed(GymDbContext db, DateTime? now = null)
    {
        if (db.Members.Any()) return;

        var clock = now ?? DateTime.Now;
        var rng = new Random(2026);
        var usedPhones = new HashSet<string>();

        var built = Specs.Select((spec, i) => BuildMember(spec, PlanOf[i], i, clock, rng, usedPhones)).ToList();

        using var tx = db.Database.BeginTransaction();

        // The list shows the highest Id first, so insert in reverse: the first row of the table above ends up on top.
        foreach (var b in built.OrderByDescending(x => x.Index)) db.Members.Add(b.Member);
        db.SaveChanges();   // gives every member his Id

        foreach (var (b, p) in built.SelectMany(b => b.Payments.Select(p => (b, p))).OrderBy(x => x.p.Date))
            db.Payments.Add(new Payment { MemberId = b.Member.Id, Date = p.Date, Amount = p.Amount, Note = p.Note });

        db.AttendanceRecords.AddRange(BuildAttendance(built, clock, rng));
        db.Championships.AddRange(BuildChampionships(built, clock));

        db.SaveChanges();
        tx.Commit();
    }

    // ---------------------------------- members + payments ----------------------------------

    private static Built BuildMember(MemberSpec s, string planName, int index, DateTime now, Random rng, HashSet<string> usedPhones)
    {
        var today = now.Date;
        var plan = GymService.PlanFor(planName);

        DateTime start, end;
        if (s.DaysLeft == JustRenewed) { start = today; end = start.AddMonths(plan.Months); }
        else { end = today.AddDays(s.DaysLeft); start = end.AddMonths(-plan.Months); }

        var b = new Built { Index = index, Spec = s };

        // Earlier periods: each one was paid in full, on the day it started.
        for (int k = s.PriorPeriods; k >= 1; k--)
        {
            var periodStart = start.AddMonths(-plan.Months * k);
            var note = k == s.PriorPeriods ? "اشتراك جديد" : $"تجديد {plan.Months} شهر";
            b.Payments.Add((At(periodStart, now, rng), plan.Price, note));
        }

        // Current period: either paid in full, or a first payment followed by weekly installments.
        var isFirstPeriod = s.PriorPeriods == 0;
        var owes = Math.Clamp(s.Owes, 0m, plan.Price);
        var targetPaid = plan.Price - owes;
        decimal paid = 0m;

        if (owes == 0m)
        {
            b.Payments.Add((At(start, now, rng), plan.Price, isFirstPeriod ? "اشتراك جديد" : $"تجديد {plan.Months} شهر"));
            paid = plan.Price;
        }
        else if (targetPaid > 0m)
        {
            var first = Math.Min(targetPaid, Math.Max(RoundTo5000(plan.Price * 0.4m), 5_000m));
            b.Payments.Add((At(start, now, rng), first, isFirstPeriod ? "اشتراك جديد (دفعة أولى)" : $"تجديد {plan.Months} شهر (دفعة)"));
            paid = first;

            // a fixed amount every week, never in the future
            for (var date = start.AddDays(7); paid < targetPaid && date <= today; date = date.AddDays(7))
            {
                var amount = Math.Min(50_000m, targetPaid - paid);
                b.Payments.Add((At(date, now, rng), amount, "تسديد دفعة"));
                paid += amount;
            }
        }

        b.CoverageStart = start.AddMonths(-plan.Months * s.PriorPeriods);

        string phone;
        do { phone = $"09{rng.Next(30, 99)}{rng.Next(100_000, 999_999)}"; } while (!usedPhones.Add(phone));

        b.Member = new Member
        {
            Name = s.Name,
            Gender = s.Gender,
            Phone = phone,
            CardId = (1001 + index).ToString(),
            Plan = plan.Name,
            StartDate = start,
            EndDate = end,
            BirthDate = new DateTime(s.BirthYear, rng.Next(1, 13), rng.Next(1, 29)),
            HasHealthCondition = s.Illness is not null,
            HealthCondition = s.Illness,
            HeightCm = s.HeightCm,
            WeightKg = s.WeightKg,
            MeasuredOn = today.AddDays(-rng.Next(0, 45)),
            RemainingAmount = plan.Price - paid          // always consistent with the payments above
        };
        return b;
    }

    private static decimal RoundTo5000(decimal value) => Math.Round(value / 5_000m) * 5_000m;

    /// A believable time (09:00 - 21:00) on the given day; never later than "now".
    private static DateTime At(DateTime day, DateTime now, Random rng)
    {
        var t = day.Date.AddMinutes(9 * 60 + rng.Next(0, 12 * 60));
        if (t > now) t = now.AddMinutes(-rng.Next(5, 90));
        return t < day.Date ? day.Date : t;
    }

    // ---------------------------------- attendance + lockers ----------------------------------

    private static List<AttendanceRecord> BuildAttendance(List<Built> built, DateTime now, Random rng)
    {
        var records = new List<AttendanceRecord>();
        var today = now.Date;

        for (int back = HistoryDays; back >= 0; back--)
        {
            var day = today.AddDays(-back);
            var visits = new List<Visit>();

            // 1) who comes this day: only members whose subscription covers it, at his own pace
            foreach (var b in built)
            {
                if (b.Spec.VisitsPerWeek <= 0) continue;
                if (day < b.CoverageStart || day > b.Member.EndDate.Date) continue;

                var chance = b.Spec.VisitsPerWeek / 7.0;
                if (day.DayOfWeek == DayOfWeek.Friday) chance *= 0.5;
                if (rng.NextDouble() >= chance) continue;

                visits.Add(NewVisit(b, day, rng));
            }

            // 2) friends arrive together (the second one a few minutes after the first)
            foreach (var (nameA, nameB) in Friends)
            {
                var a = visits.FirstOrDefault(v => v.Who.Member.Name == nameA);
                var c = visits.FirstOrDefault(v => v.Who.Member.Name == nameB);
                if (a is null || c is null) continue;
                c.Start = a.Start.AddMinutes(rng.Next(2, 15));
                c.Partner = a;
            }

            // 3) today: keep a few people "inside now" during opening hours so the demo is lively
            if (day == today && now.Hour >= 10 && now.Hour < 22)
            {
                var ongoing = visits.Count(v => v.Start <= now.AddMinutes(-10) && v.End > now);
                var candidates = built
                    .Where(b => b.Spec.VisitsPerWeek > 0 && today >= b.CoverageStart && today <= b.Member.EndDate.Date)
                    .Where(b => visits.All(v => v.Who != b))
                    .OrderBy(_ => rng.Next())
                    .ToList();

                foreach (var b in candidates)
                {
                    if (ongoing >= MinInsideNow) break;
                    var start = now.AddMinutes(-rng.Next(15, 80));
                    var minutes = (int)(now - start).TotalMinutes + rng.Next(15, 60);   // still training
                    visits.Add(new Visit { Who = b, Start = start, Minutes = minutes });
                    ongoing++;
                }
            }

            // 4) nothing can start in the future
            if (day == today) visits = visits.Where(v => v.Start <= now.AddMinutes(-10)).ToList();

            // 5) lockers: a locker is free only after its last user has left; friends share one on purpose
            var busyUntil = new DateTime[GymService.LockerCount + 1];
            foreach (var v in visits.OrderBy(v => v.Start))
            {
                int? locker = null;
                if (v.Partner is { Locker: { } shared }) locker = shared;
                else if (rng.NextDouble() < 0.88)                      // some people train without a locker
                {
                    var free = Enumerable.Range(1, GymService.LockerCount).Where(n => busyUntil[n] <= v.Start).ToList();
                    if (free.Count > 0) locker = free[rng.Next(free.Count)];
                }

                v.Locker = locker;
                if (locker is { } n && v.End > busyUntil[n]) busyUntil[n] = v.End;
            }

            // 6) records: a visit that has not ended yet (only possible today) has no check-out time
            foreach (var v in visits)
            {
                records.Add(new AttendanceRecord
                {
                    MemberId = v.Who.Member.Id,
                    MemberName = v.Who.Member.Name,
                    Date = day,
                    CheckInTime = v.Start,
                    CheckOutTime = day == today && v.End > now ? null : v.End,
                    LockerNumber = v.Locker
                });
            }
        }
        return records;
    }

    /// Start time with realistic peaks: some mornings, some afternoons, mostly evenings.
    private static Visit NewVisit(Built b, DateTime day, Random rng)
    {
        var roll = rng.NextDouble();
        var minute = roll < 0.20 ? rng.Next(8 * 60, 12 * 60)          // 08:00 - 12:00
                   : roll < 0.45 ? rng.Next(12 * 60, 17 * 60)         // 12:00 - 17:00
                   : rng.Next(17 * 60, 21 * 60 + 30);                 // 17:00 - 21:30
        return new Visit { Who = b, Start = day.AddMinutes(minute), Minutes = rng.Next(50, 121) };
    }

    // ---------------------------------- championships ----------------------------------

    private static List<Championship> BuildChampionships(List<Built> built, DateTime now)
    {
        var byName = built.ToDictionary(b => b.Member.Name);
        var list = new List<Championship>();

        foreach (var c in ChampionshipSpecs)
        {
            if (!byName.TryGetValue(c.Member, out var b)) continue;

            var date = now.Date.AddDays(-c.DaysAgo);
            if (b.Member.AgeOn(date) is not >= 15) continue;   // nobody competed before he was 15

            list.Add(new Championship
            {
                MemberId = b.Member.Id,
                Name = c.Name,
                Date = date,
                Placement = c.Placement,
                Category = c.Category
            });
        }
        return list;
    }

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;
}