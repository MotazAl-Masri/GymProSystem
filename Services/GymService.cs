using System.Globalization;
using ClosedXML.Excel;
using GymProSystem.Data;
using GymProSystem.Models;
using Microsoft.EntityFrameworkCore;

namespace GymProSystem.Services;

/// SQLite-backed data layer. Members/Payments are cached in memory (loaded once at startup)
/// so the UI can read them freely on every render; every write goes to the database immediately.
/// Registered as a singleton: this is a single-user desktop app, so one DbContext is fine.
public class GymService : IDisposable
{
    public const string Currency = "ل.س";   // change to your gym's currency
    public const int LockerCount = 39;

    /// true  = insert sample members on the very first run (good for demos)
    /// false = start with a clean, empty database (production)
    private const bool SeedDemoData = true;

    public static readonly PlanOption[] Plans =
    [
        new("حديد شهري", 1, 125_000m),
        new("حديد + كارديو", 1, 190_000m),
        new("3 شهور", 3, 340_000m),
        new("6 شهور", 6, 625_000m),
    ];

    private readonly GymDbContext _db = new();
    private readonly List<Member> _members = new();
    private readonly List<Payment> _payments = new();
    private readonly List<AttendanceRecord> _inside = new();   // sessions without a check-out (small, kept in memory)

    public event Action? Changed;
    public IReadOnlyList<Member> Members => _members;
    public IReadOnlyList<Payment> Payments => _payments;

    public GymService()
    {
        _db.Database.EnsureCreated();   // creates gympro.db + tables on first run, no migrations needed
        _db.UpgradeSchema();            // adds columns introduced by newer app versions to an existing database
        LoadCache();
        CloseStaleSessions();
        if (SeedDemoData && _members.Count == 0) SeedSampleData();
    }

    public static PlanOption PlanFor(string name) => Plans.FirstOrDefault(p => p.Name == name) ?? Plans[0];

    public decimal RevenueThisMonth => _payments
        .Where(p => p.Date.Year == DateTime.Today.Year && p.Date.Month == DateTime.Today.Month)
        .Sum(p => p.Amount);

    public Member? FindByCard(string code) =>
        _members.FirstOrDefault(m => string.Equals(m.CardId, code, StringComparison.OrdinalIgnoreCase))
        ?? _members.FirstOrDefault(m => m.Phone == code);   // phone works too, handy for demos

    public bool CardExists(string card, int? excludeId) =>
        !string.IsNullOrWhiteSpace(card) &&
        _members.Any(m => m.Id != excludeId && string.Equals(m.CardId, card, StringComparison.OrdinalIgnoreCase));

    // ---------------- Writes: SaveChanges() immediately, then notify the UI ----------------

    /// m.RemainingAmount = what is still owed after the first payment (the dialog sets it);
    /// the rest of the plan price is recorded as paid now.
    public void AddMember(Member m)
    {
        var plan = PlanFor(m.Plan);
        m.Id = 0;
        m.EndDate = m.StartDate.Date.AddMonths(plan.Months);
        m.RemainingAmount = Math.Clamp(m.RemainingAmount, 0m, plan.Price);

        var paidNow = plan.Price - m.RemainingAmount;
        if (m.HeightCm.HasValue || m.WeightKg.HasValue) m.MeasuredOn = DateTime.Today;
        var payment = paidNow > 0
            ? NewPayment(0, paidNow, m.RemainingAmount > 0 ? "اشتراك جديد (دفعة أولى)" : "اشتراك جديد")
            : null;

        using var tx = _db.Database.BeginTransaction();
        try
        {
            _db.Members.Add(m);
            _db.SaveChanges();                 // generates m.Id
            if (payment is not null)
            {
                payment.MemberId = m.Id;
                _db.Payments.Add(payment);
                _db.SaveChanges();
            }
            tx.Commit();
        }
        catch
        {
            _db.Entry(m).State = EntityState.Detached;
            if (payment is not null) _db.Entry(payment).State = EntityState.Detached;
            throw;
        }

        _members.Insert(0, m);                 // newest first
        if (payment is not null) _payments.Add(payment);
        Changed?.Invoke();
    }

    public void UpdateMember(Member target, Member edited)
    {
        target.Name = edited.Name;
        target.Gender = edited.Gender;
        target.RemainingAmount = edited.RemainingAmount;
        target.BirthDate = edited.BirthDate;
        target.HasHealthCondition = edited.HasHealthCondition;
        target.HealthCondition = edited.HealthCondition;
        if (target.HeightCm != edited.HeightCm || target.WeightKg != edited.WeightKg) target.MeasuredOn = DateTime.Today;
        target.HeightCm = edited.HeightCm;
        target.WeightKg = edited.WeightKg;
        target.Phone = edited.Phone;
        target.CardId = edited.CardId;
        target.Plan = edited.Plan;
        target.StartDate = edited.StartDate;
        target.EndDate = edited.EndDate;
        _db.SaveChanges();                     // target is a tracked entity, EF detects the changes
        Changed?.Invoke();
    }

    public void DeleteMember(Member m)
    {
        _db.Championships.RemoveRange(_db.Championships.Where(c => c.MemberId == m.Id));   // belong to the profile
        _db.Members.Remove(m);                 // payments are kept on purpose (financial history)
        _db.SaveChanges();
        _members.Remove(m);
        Changed?.Invoke();
    }

    /// Renews for `months`. `paid` = amount paid now (default: everything); the rest is added to RemainingAmount.
    public void Renew(Member m, int months = 1, decimal? paid = null)
    {
        var plan = PlanFor(m.Plan);
        var price = plan.Price / plan.Months * months;
        var paidNow = Math.Clamp(paid ?? price, 0m, price);

        var oldEnd = m.EndDate;
        var oldRemaining = m.RemainingAmount;
        var from = m.IsActive ? m.EndDate.Date : DateTime.Today;   // expired members restart from today
        var payment = paidNow > 0
            ? NewPayment(m.Id, paidNow, paidNow < price ? $"تجديد {months} شهر (دفعة)" : $"تجديد {months} شهر")
            : null;

        try
        {
            m.EndDate = from.AddMonths(months);
            m.RemainingAmount += price - paidNow;
            if (payment is not null) _db.Payments.Add(payment);
            _db.SaveChanges();                 // member update + payment in one atomic save
        }
        catch
        {
            m.EndDate = oldEnd;
            m.RemainingAmount = oldRemaining;
            if (payment is not null) _db.Entry(payment).State = EntityState.Detached;
            throw;
        }

        if (payment is not null) _payments.Add(payment);
        Changed?.Invoke();
    }

    /// Records an installment payment and reduces what the member owes.
    public void PayInstallment(Member m, decimal amount)
    {
        if (amount <= 0) throw new InvalidOperationException("المبلغ يجب أن يكون أكبر من صفر");
        if (amount > m.RemainingAmount) throw new InvalidOperationException("المبلغ أكبر من المتبقي على المشترك");

        var oldRemaining = m.RemainingAmount;
        var payment = NewPayment(m.Id, amount, "تسديد دفعة");
        try
        {
            m.RemainingAmount -= amount;
            _db.Payments.Add(payment);
            _db.SaveChanges();
        }
        catch
        {
            m.RemainingAmount = oldRemaining;
            _db.Entry(payment).State = EntityState.Detached;
            throw;
        }

        _payments.Add(payment);
        Changed?.Invoke();
    }

    // ---------------- Height / weight & championships ----------------

    /// Updates the member's current height / weight (used by the profile page). null clears a value.
    public void UpdateMeasurements(Member m, double? heightCm, double? weightKg)
    {
        if (heightCm is { } h && (h < 50 || h > 250)) throw new InvalidOperationException("الطول يجب أن يكون بين 50 و 250 سم");
        if (weightKg is { } w && (w < 20 || w > 300)) throw new InvalidOperationException("الوزن يجب أن يكون بين 20 و 300 كغ");

        m.HeightCm = heightCm;
        m.WeightKg = weightKg;
        m.MeasuredOn = heightCm is null && weightKg is null ? null : DateTime.Today;
        _db.SaveChanges();
        Changed?.Invoke();
    }

    /// Championships of one member, newest first.
    public List<Championship> GetChampionships(int memberId) =>
        _db.Championships.Where(c => c.MemberId == memberId).OrderByDescending(c => c.Date).ToList();

    public int CountChampionships(int memberId) => _db.Championships.Count(c => c.MemberId == memberId);

    public Championship AddChampionship(Championship c)
    {
        if (string.IsNullOrWhiteSpace(c.Name)) throw new InvalidOperationException("اسم البطولة مطلوب");
        c.Id = 0;
        c.Name = c.Name.Trim();
        try
        {
            _db.Championships.Add(c);
            _db.SaveChanges();
        }
        catch
        {
            _db.Entry(c).State = EntityState.Detached;
            throw;
        }
        Changed?.Invoke();
        return c;
    }

    /// `target` is the tracked entity returned by GetChampionships; `edited` is a detached copy with the new values.
    public void UpdateChampionship(Championship target, Championship edited)
    {
        if (string.IsNullOrWhiteSpace(edited.Name)) throw new InvalidOperationException("اسم البطولة مطلوب");
        target.Name = edited.Name.Trim();
        target.Date = edited.Date;
        target.Placement = edited.Placement;
        target.Category = edited.Category;
        target.Notes = edited.Notes;
        _db.SaveChanges();
        Changed?.Invoke();
    }

    public void DeleteChampionship(Championship c)
    {
        _db.Championships.Remove(c);
        _db.SaveChanges();
        Changed?.Invoke();
    }

    // ---------------- Member profile data ----------------

    public List<Payment> GetMemberPayments(int memberId) =>
        _payments.Where(p => p.MemberId == memberId).OrderByDescending(p => p.Date).ToList();

    public List<AttendanceRecord> GetMemberAttendance(int memberId, int take = 8) =>
        _db.AttendanceRecords.Where(a => a.MemberId == memberId)
            .OrderByDescending(a => a.CheckInTime).Take(take).ToList();

    public int CountMemberVisits(int memberId) => _db.AttendanceRecords.Count(a => a.MemberId == memberId);

    // ---------------- Attendance & lockers ----------------

    /// Members currently inside the gym (no check-out yet).
    public IReadOnlyList<AttendanceRecord> InsideNow => _inside;

    /// Check a member in. lockerNumber (1..LockerCount) is optional; an occupied locker can be SHARED on purpose.
    public AttendanceRecord CheckIn(Member member, int? lockerNumber)
    {
        if (lockerNumber is < 1 or > LockerCount)
            throw new ArgumentOutOfRangeException(nameof(lockerNumber), $"رقم الخزانة يجب أن يكون بين 1 و {LockerCount}");

        CloseStaleSessions();
        if (_inside.Any(a => a.MemberId == member.Id))
            throw new InvalidOperationException($"{member.Name} موجود داخل الصالة بالفعل");

        var rec = new AttendanceRecord
        {
            MemberId = member.Id,
            MemberName = member.Name,
            Date = DateTime.Today,
            CheckInTime = DateTime.Now,
            LockerNumber = lockerNumber
        };
        try
        {
            _db.AttendanceRecords.Add(rec);
            _db.SaveChanges();
        }
        catch
        {
            _db.Entry(rec).State = EntityState.Detached;
            throw;
        }

        _inside.Add(rec);
        Changed?.Invoke();
        return rec;
    }

    /// Check out a single visit. Returns false if it was not found / already checked out.
    public bool CheckOut(int attendanceId)
    {
        var rec = _inside.FirstOrDefault(a => a.Id == attendanceId);
        if (rec is null) return false;

        rec.CheckOutTime = DateTime.Now;
        _db.SaveChanges();
        _inside.Remove(rec);
        Changed?.Invoke();
        return true;
    }

    /// Key returned: checks out EVERYONE currently using this locker. Returns how many were checked out.
    public int CheckOutLocker(int lockerNumber)
    {
        var users = _inside.Where(a => a.LockerNumber == lockerNumber).ToList();
        if (users.Count == 0) return 0;

        var now = DateTime.Now;
        foreach (var u in users) u.CheckOutTime = now;
        _db.SaveChanges();                       // one atomic save for all of them
        foreach (var u in users) _inside.Remove(u);
        Changed?.Invoke();
        return users.Count;
    }

    /// Visits of one day, newest first.
    public List<AttendanceRecord> GetAttendance(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return _db.AttendanceRecords
            .Where(a => a.Date >= start && a.Date < end)
            .OrderByDescending(a => a.CheckInTime)
            .ToList();
    }

    public List<AttendanceRecord> GetTodayAttendance() => GetAttendance(DateTime.Today);

    public int CountAttendance(DateTime date)
    {
        var start = date.Date;
        var end = start.AddDays(1);
        return _db.AttendanceRecords.Count(a => a.Date >= start && a.Date < end);
    }

    /// Locker occupancy map 1..LockerCount: a locker is occupied while at least one active visit uses it.
    public IReadOnlyDictionary<int, IReadOnlyList<AttendanceRecord>> GetLockerMap()
    {
        var byLocker = _inside.Where(a => a.LockerNumber.HasValue).ToLookup(a => a.LockerNumber!.Value);
        var map = new Dictionary<int, IReadOnlyList<AttendanceRecord>>();
        for (int i = 1; i <= LockerCount; i++) map[i] = byLocker[i].ToList();
        return map;
    }

    /// Visits left open on a previous day (someone forgot to check out) are closed at 23:59 of that day,
    /// so their lockers do not stay "occupied" forever. Returns how many were closed.
    public int CloseStaleSessions()
    {
        var stale = _inside.Where(a => a.Date.Date < DateTime.Today).ToList();
        if (stale.Count == 0) return 0;

        foreach (var s in stale)
        {
            s.CheckOutTime = s.Date.Date.AddDays(1).AddMinutes(-1);
            _inside.Remove(s);
        }
        _db.SaveChanges();
        return stale.Count;
    }

    // ---------------- Internals ----------------

    private static Payment NewPayment(int memberId, decimal amount, string note) =>
        new() { MemberId = memberId, Amount = amount, Note = note, Date = DateTime.Now };

    private void LoadCache()
    {
        _members.Clear();
        _payments.Clear();
        _inside.Clear();
        _members.AddRange(_db.Members.OrderByDescending(m => m.Id));   // tracked entities, newest first
        _payments.AddRange(_db.Payments.OrderBy(p => p.Id));
        _inside.AddRange(_db.AttendanceRecords.Where(a => a.CheckOutTime == null).OrderBy(a => a.CheckInTime));
    }

    private void SeedSampleData()
    {
        var rows = new (string Name, Gender Gender, string Phone, string Card, string Plan, int DaysLeft, bool Paid, int BirthYear, string? Condition, decimal Remaining)[]
        {
            ("معتز المصري", Gender.Male, "0933112233", "1001", "حديد شهري", 18, true, 2001, null, 0m),
            ("نوار الشلبي", Gender.Female, "0944556677", "1002", "حديد + كارديو", 5, true, 1999, null, 70_000m),
            ("أحمد الشامي", Gender.Male, "0955889900", "1003", "حديد شهري", -2, false, 1995, "ربو خفيف", 0m),
            ("سامر العلي", Gender.Male, "0966123456", "1004", "3 شهور", 45, true, 1988, "ضغط دم مرتفع", 0m),
            ("خالد الحمصي", Gender.Male, "0977000111", "1005", "حديد شهري", 2, false, 2003, null, 125_000m),
            ("يوسف الدمشقي", Gender.Male, "0988222333", "1006", "حديد + كارديو", -15, false, 1992, null, 0m),
            ("لينا القاسم", Gender.Female, "0911334455", "1007", "حديد + كارديو", 12, true, 2000, null, 0m),
            ("ريما حداد", Gender.Female, "0922667788", "1008", "3 شهور", -6, false, 1997, "سكري من النوع الثاني", 0m),
        };

        var added = new List<(Member Member, bool Paid)>();
        for (int i = rows.Length - 1; i >= 0; i--)   // reverse: first row gets the highest Id => shown on top
        {
            var r = rows[i];
            var p = PlanFor(r.Plan);
            var m = new Member
            {
                Name = r.Name, Gender = r.Gender, Phone = r.Phone, CardId = r.Card, Plan = r.Plan,
                BirthDate = new DateTime(r.BirthYear, 6, 15),
                HasHealthCondition = r.Condition is not null, HealthCondition = r.Condition,
                RemainingAmount = r.Remaining,
                EndDate = DateTime.Today.AddDays(r.DaysLeft)
            };
            m.StartDate = m.EndDate.AddMonths(-p.Months);
            _db.Members.Add(m);
            added.Add((m, r.Paid));
        }
        _db.SaveChanges();

        foreach (var (m, paid) in added)
            if (paid) _db.Payments.Add(NewPayment(m.Id, PlanFor(m.Plan).Price - m.RemainingAmount, "اشتراك"));
        _db.SaveChanges();

        // Demo attendance for today: معتز and نوار share locker 7
        void Visit(string card, int? locker, int inMinutesAgo, int? outMinutesAgo = null)
        {
            var m = added.First(x => x.Member.CardId == card).Member;
            _db.AttendanceRecords.Add(new AttendanceRecord
            {
                MemberId = m.Id, MemberName = m.Name, Date = DateTime.Today, LockerNumber = locker,
                CheckInTime = DateTime.Now.AddMinutes(-inMinutesAgo),
                CheckOutTime = outMinutesAgo is { } o ? DateTime.Now.AddMinutes(-o) : null
            });
        }
        Visit("1001", 7, 75);
        Visit("1002", 7, 70);
        Visit("1004", 12, 40);
        Visit("1007", null, 25);
        Visit("1005", 3, 150, 45);
        _db.SaveChanges();

        LoadCache();
    }

    public void Dispose() => _db.Dispose();

    // ---------------- Excel backup ----------------

    /// Writes an .xlsx backup to the given full file path.
    public void ExportToExcel(string path)
    {
        using var wb = new XLWorkbook();

        WriteMembersSheet(wb, "الذكور", _members.Where(m => m.Gender == Gender.Male));
        WriteMembersSheet(wb, "الإناث", _members.Where(m => m.Gender == Gender.Female));

        var memberNames = _members.ToDictionary(m => m.Id, m => m.Name);

        var wp = wb.Worksheets.Add("المدفوعات");
        wp.RightToLeft = true;
        string[] head2 = ["#", "اسم المشترك", "التاريخ", "المبلغ", "ملاحظة"];
        for (int i = 0; i < head2.Length; i++) wp.Cell(1, i + 1).Value = head2[i];
        int r = 2;
        foreach (var p in _payments)
        {
            wp.Cell(r, 1).Value = p.Id;
            wp.Cell(r, 2).Value = memberNames.TryGetValue(p.MemberId, out var payer) ? payer : "(مشترك محذوف)";
            wp.Cell(r, 3).Value = p.Date;
            wp.Cell(r, 4).Value = p.Amount;
            wp.Cell(r, 5).Value = p.Note;
            r++;
        }
        wp.Column(3).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        StyleHeader(wp.Row(1));
        wp.Columns().AdjustToContents();

        var wa = wb.Worksheets.Add("الحضور");
        wa.RightToLeft = true;
        string[] head3 = ["#", "رقم المشترك", "الاسم", "التاريخ", "وقت الدخول", "وقت الخروج", "الخزانة"];
        for (int i = 0; i < head3.Length; i++) wa.Cell(1, i + 1).Value = head3[i];
        r = 2;
        foreach (var a in _db.AttendanceRecords.AsNoTracking().OrderBy(a => a.Id).ToList())
        {
            wa.Cell(r, 1).Value = a.Id;
            wa.Cell(r, 2).Value = a.MemberId;
            wa.Cell(r, 3).Value = a.MemberName;
            wa.Cell(r, 4).Value = a.Date;
            wa.Cell(r, 5).Value = a.CheckInTime;
            if (a.CheckOutTime is { } outTime) wa.Cell(r, 6).Value = outTime;
            else wa.Cell(r, 6).Value = "داخل الصالة";
            if (a.LockerNumber is { } locker) wa.Cell(r, 7).Value = locker;
            r++;
        }
        wa.Column(4).Style.DateFormat.Format = "yyyy-mm-dd";
        wa.Column(5).Style.DateFormat.Format = "hh:mm";
        wa.Column(6).Style.DateFormat.Format = "hh:mm";
        StyleHeader(wa.Row(1));
        wa.Columns().AdjustToContents();

        var wc = wb.Worksheets.Add("البطولات");
        wc.RightToLeft = true;
        string[] head4 = ["اسم المشترك", "البطولة", "التاريخ", "العمر وقت البطولة", "المركز", "الفئة", "ملاحظات"];
        var memberById = _members.ToDictionary(x => x.Id);
        for (int i = 0; i < head4.Length; i++) wc.Cell(1, i + 1).Value = head4[i];
        r = 2;
        foreach (var ch in _db.Championships.AsNoTracking().OrderByDescending(x => x.Date).ToList())
        {
            wc.Cell(r, 1).Value = memberNames.TryGetValue(ch.MemberId, out var owner) ? owner : "(مشترك محذوف)";
            wc.Cell(r, 2).Value = ch.Name;
            wc.Cell(r, 3).Value = ch.Date;
            if (memberById.TryGetValue(ch.MemberId, out var champ) && champ.AgeOn(ch.Date) is { } ageAt) wc.Cell(r, 4).Value = ageAt;
            wc.Cell(r, 5).Value = ch.Placement ?? "";
            wc.Cell(r, 6).Value = ch.Category ?? "";
            wc.Cell(r, 7).Value = ch.Notes ?? "";
            r++;
        }
        wc.Column(3).Style.DateFormat.Format = "yyyy-mm-dd";
        StyleHeader(wc.Row(1));
        wc.Columns().AdjustToContents();

        wb.SaveAs(path);
    }

    private static readonly CultureInfo ArabicCulture = new("ar-SY");

    /// Number of visits between two dates (inclusive).
    public int CountAttendance(DateTime from, DateTime to)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        return _db.AttendanceRecords.Count(a => a.Date >= start && a.Date < end);
    }

    /// Attendance log for a date range (inclusive) as a single-sheet .xlsx file.
    public void ExportAttendanceToExcel(string path, DateTime from, DateTime to)
    {
        var start = from.Date;
        var end = to.Date.AddDays(1);
        var records = _db.AttendanceRecords.AsNoTracking()
            .Where(a => a.Date >= start && a.Date < end)
            .OrderBy(a => a.Date).ThenBy(a => a.CheckInTime)
            .ToList();
        var members = _members.ToDictionary(m => m.Id);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("سجل الحضور");
        ws.RightToLeft = true;

        string[] head = ["التاريخ", "اليوم", "الاسم", "الجنس", "الخزانة", "وقت الدخول", "وقت الخروج", "المدة"];
        for (int i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];

        int r = 2;
        foreach (var a in records)
        {
            ws.Cell(r, 1).Value = a.Date;
            ws.Cell(r, 2).Value = a.Date.ToString("dddd", ArabicCulture);
            ws.Cell(r, 3).Value = a.MemberName;
            ws.Cell(r, 4).Value = members.TryGetValue(a.MemberId, out var m) ? m.Gender.ToArabic() : "—";
            if (a.LockerNumber is { } locker) ws.Cell(r, 5).Value = locker;
            ws.Cell(r, 6).Value = a.CheckInTime;
            if (a.CheckOutTime is { } outTime)
            {
                ws.Cell(r, 7).Value = outTime;
                var d = outTime - a.CheckInTime;
                ws.Cell(r, 8).Value = $"{(int)d.TotalHours}:{d.Minutes:00}";   // h:mm
            }
            else
            {
                ws.Cell(r, 7).Value = "داخل الصالة";
            }
            r++;
        }

        ws.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(6).Style.DateFormat.Format = "hh:mm";
        ws.Column(7).Style.DateFormat.Format = "hh:mm";
        StyleHeader(ws.Row(1));
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(r - 1, 1), head.Length).SetAutoFilter();
        ws.Columns().AdjustToContents();

        wb.SaveAs(path);
    }

    /// One worksheet of members (used once for males and once for females).
    private static void WriteMembersSheet(XLWorkbook wb, string sheetName, IEnumerable<Member> members)
    {
        var ws = wb.Worksheets.Add(sheetName);
        ws.RightToLeft = true;

        string[] head = ["#", "الاسم", "الموبايل", "رقم البطاقة", "نوع الاشتراك", "تاريخ البدء",
                         "تاريخ الانتهاء", "الحالة", "تاريخ الميلاد", "العمر", "الحالة الصحية", "المتبقي", "الطول (سم)", "الوزن (كغ)"];
        for (int i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];

        int r = 2;
        foreach (var m in members.OrderBy(m => m.Id))
        {
            ws.Cell(r, 1).Value = m.Id;
            ws.Cell(r, 2).Value = m.Name;
            ws.Cell(r, 3).Value = m.Phone;
            ws.Cell(r, 4).Value = m.CardId;
            ws.Cell(r, 5).Value = m.Plan;
            ws.Cell(r, 6).Value = m.StartDate;
            ws.Cell(r, 7).Value = m.EndDate;
            ws.Cell(r, 8).Value = m.Status switch
            {
                MemberStatus.Active => "ساري",
                MemberStatus.ExpiringSoon => "ينتهي قريباً",
                _ => "منتهي"
            };
            if (m.BirthDate is { } bd) ws.Cell(r, 9).Value = bd;
            if (m.Age is { } age) ws.Cell(r, 10).Value = age;
            ws.Cell(r, 11).Value = m.HasHealthCondition
                ? (string.IsNullOrWhiteSpace(m.HealthCondition) ? "يوجد مرض" : m.HealthCondition)
                : "سليم";
            ws.Cell(r, 12).Value = m.RemainingAmount;
            if (m.HeightCm is { } hCm) ws.Cell(r, 13).Value = hCm;
            if (m.WeightKg is { } wKg) ws.Cell(r, 14).Value = wKg;
            r++;
        }

        ws.Column(6).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(7).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(9).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(12).Style.NumberFormat.Format = "#,##0";
        StyleHeader(ws.Row(1));
        ws.Columns().AdjustToContents();
    }

    private static void StyleHeader(IXLRow row)
    {
        row.Style.Font.Bold = true;
        row.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFB300");
    }
}