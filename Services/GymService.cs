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

    /// true  = insert sample members on the very first run (good for demos)
    /// false = start with a clean, empty database (production)
    private const bool SeedDemoData = true;

    public static readonly PlanOption[] Plans =
    [
        new("حديد شهري", 1, 50_000m),
        new("حديد + كارديو", 1, 75_000m),
        new("3 شهور", 3, 135_000m),
        new("6 شهور", 6, 250_000m),
    ];

    private readonly GymDbContext _db = new();
    private readonly List<Member> _members = new();
    private readonly List<Payment> _payments = new();

    public event Action? Changed;
    public IReadOnlyList<Member> Members => _members;
    public IReadOnlyList<Payment> Payments => _payments;

    public GymService()
    {
        _db.Database.EnsureCreated();   // creates gympro.db + tables on first run, no migrations needed
        LoadCache();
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

    public void AddMember(Member m)
    {
        var plan = PlanFor(m.Plan);
        m.Id = 0;
        m.EndDate = m.StartDate.Date.AddMonths(plan.Months);

        var payment = NewPayment(0, plan.Price, "اشتراك جديد");
        using var tx = _db.Database.BeginTransaction();
        try
        {
            _db.Members.Add(m);
            _db.SaveChanges();                 // generates m.Id
            payment.MemberId = m.Id;
            _db.Payments.Add(payment);
            _db.SaveChanges();
            tx.Commit();
        }
        catch
        {
            _db.Entry(m).State = EntityState.Detached;
            _db.Entry(payment).State = EntityState.Detached;
            throw;
        }

        _members.Insert(0, m);                 // newest first
        _payments.Add(payment);
        Changed?.Invoke();
    }

    public void UpdateMember(Member target, Member edited)
    {
        target.Name = edited.Name;
        target.Gender = edited.Gender;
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
        _db.Members.Remove(m);                 // payments are kept on purpose (financial history)
        _db.SaveChanges();
        _members.Remove(m);
        Changed?.Invoke();
    }

    public void Renew(Member m, int months = 1)
    {
        var plan = PlanFor(m.Plan);
        var oldEnd = m.EndDate;
        var from = m.IsActive ? m.EndDate.Date : DateTime.Today;   // expired members restart from today
        var payment = NewPayment(m.Id, plan.Price / plan.Months * months, $"تجديد {months} شهر");

        try
        {
            m.EndDate = from.AddMonths(months);
            _db.Payments.Add(payment);
            _db.SaveChanges();                 // member update + payment in one atomic save
        }
        catch
        {
            m.EndDate = oldEnd;
            _db.Entry(payment).State = EntityState.Detached;
            throw;
        }

        _payments.Add(payment);
        Changed?.Invoke();
    }

    // ---------------- Internals ----------------

    private static Payment NewPayment(int memberId, decimal amount, string note) =>
        new() { MemberId = memberId, Amount = amount, Note = note, Date = DateTime.Now };

    private void LoadCache()
    {
        _members.Clear();
        _payments.Clear();
        _members.AddRange(_db.Members.OrderByDescending(m => m.Id));   // tracked entities, newest first
        _payments.AddRange(_db.Payments.OrderBy(p => p.Id));
    }

    private void SeedSampleData()
    {
        var rows = new (string Name, Gender Gender, string Phone, string Card, string Plan, int DaysLeft, bool Paid)[]
        {
            ("معتز المصري", Gender.Male, "0933112233", "1001", "حديد شهري", 18, true),
            ("نوار الشلبي", Gender.Female, "0944556677", "1002", "حديد + كارديو", 5, true),
            ("أحمد الشامي", Gender.Male, "0955889900", "1003", "حديد شهري", -2, false),
            ("سامر العلي", Gender.Male, "0966123456", "1004", "3 شهور", 45, true),
            ("خالد الحمصي", Gender.Male, "0977000111", "1005", "حديد شهري", 2, false),
            ("يوسف الدمشقي", Gender.Male, "0988222333", "1006", "حديد + كارديو", -15, false),
            ("لينا القاسم", Gender.Female, "0911334455", "1007", "حديد + كارديو", 12, true),
            ("ريما حداد", Gender.Female, "0922667788", "1008", "3 شهور", -6, false),
        };

        var added = new List<(Member Member, bool Paid)>();
        for (int i = rows.Length - 1; i >= 0; i--)   // reverse: first row gets the highest Id => shown on top
        {
            var r = rows[i];
            var p = PlanFor(r.Plan);
            var m = new Member
            {
                Name = r.Name, Gender = r.Gender, Phone = r.Phone, CardId = r.Card, Plan = r.Plan,
                EndDate = DateTime.Today.AddDays(r.DaysLeft)
            };
            m.StartDate = m.EndDate.AddMonths(-p.Months);
            _db.Members.Add(m);
            added.Add((m, r.Paid));
        }
        _db.SaveChanges();

        foreach (var (m, paid) in added)
            if (paid) _db.Payments.Add(NewPayment(m.Id, PlanFor(m.Plan).Price, "اشتراك"));
        _db.SaveChanges();

        LoadCache();
    }

    public void Dispose() => _db.Dispose();

    // ---------------- Excel backup ----------------

    /// Writes an .xlsx backup to the given full file path.
    public void ExportToExcel(string path)
    {
        using var wb = new XLWorkbook();

        var ws = wb.Worksheets.Add("المشتركين");
        ws.RightToLeft = true;
        string[] head = ["#", "الاسم", "الجنس", "الموبايل", "رقم البطاقة", "نوع الاشتراك", "تاريخ البدء", "تاريخ الانتهاء", "الحالة"];
        for (int i = 0; i < head.Length; i++) ws.Cell(1, i + 1).Value = head[i];
        int r = 2;
        foreach (var m in _members)
        {
            ws.Cell(r, 1).Value = m.Id;
            ws.Cell(r, 2).Value = m.Name;
            ws.Cell(r, 3).Value = m.Gender.ToArabic();
            ws.Cell(r, 4).Value = m.Phone;
            ws.Cell(r, 5).Value = m.CardId;
            ws.Cell(r, 6).Value = m.Plan;
            ws.Cell(r, 7).Value = m.StartDate;
            ws.Cell(r, 8).Value = m.EndDate;
            ws.Cell(r, 9).Value = m.Status switch
            {
                MemberStatus.Active => "ساري",
                MemberStatus.ExpiringSoon => "ينتهي قريباً",
                _ => "منتهي"
            };
            r++;
        }
        ws.Column(7).Style.DateFormat.Format = "yyyy-mm-dd";
        ws.Column(8).Style.DateFormat.Format = "yyyy-mm-dd";
        StyleHeader(ws.Row(1));
        ws.Columns().AdjustToContents();

        var wp = wb.Worksheets.Add("المدفوعات");
        wp.RightToLeft = true;
        string[] head2 = ["#", "رقم المشترك", "التاريخ", "المبلغ", "ملاحظة"];
        for (int i = 0; i < head2.Length; i++) wp.Cell(1, i + 1).Value = head2[i];
        r = 2;
        foreach (var p in _payments)
        {
            wp.Cell(r, 1).Value = p.Id;
            wp.Cell(r, 2).Value = p.MemberId;
            wp.Cell(r, 3).Value = p.Date;
            wp.Cell(r, 4).Value = p.Amount;
            wp.Cell(r, 5).Value = p.Note;
            r++;
        }
        wp.Column(3).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        StyleHeader(wp.Row(1));
        wp.Columns().AdjustToContents();

        wb.SaveAs(path);
    }

    private static void StyleHeader(IXLRow row)
    {
        row.Style.Font.Bold = true;
        row.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFB300");
    }

    public const int LockerCount = 45;

    public IReadOnlyList<AttendanceRecord> InsideNow
    {
        get
        {
            using var db = new GymDbContext();
            return db.AttendanceRecords
                .Where(a => a.CheckOutTime == null)
                .OrderByDescending(a => a.CheckInTime)
                .ToList();
        }
    }

    public List<AttendanceRecord> GetAttendance(DateTime date)
    {
        using var db = new GymDbContext();
        var d = date.Date;
        return db.AttendanceRecords
            .Where(a => a.Date == d)
            .OrderByDescending(a => a.CheckInTime)
            .ToList();
    }

    public int CountAttendance(DateTime date)
    {
        using var db = new GymDbContext();
        var d = date.Date;
        return db.AttendanceRecords.Count(a => a.Date == d);
    }

    public IReadOnlyDictionary<int, IReadOnlyList<AttendanceRecord>> GetLockerMap()
    {
        var inside = InsideNow;
        var dict = new Dictionary<int, IReadOnlyList<AttendanceRecord>>(LockerCount);
        for (int i = 1; i <= LockerCount; i++)
        {
            dict[i] = inside.Where(a => a.LockerNumber == i).ToList();
        }
        return dict;
    }

    public void CheckIn(Member m, int? lockerNumber)
    {
        using var db = new GymDbContext();
        if (db.AttendanceRecords.Any(a => a.MemberId == m.Id && a.CheckOutTime == null))
            throw new InvalidOperationException($"{m.Name} موجود داخل الصالة حالياً!");

        db.AttendanceRecords.Add(new AttendanceRecord
        {
            MemberId = m.Id,
            MemberName = m.Name,
            Date = DateTime.Today,
            CheckInTime = DateTime.Now,
            LockerNumber = lockerNumber
        });
        db.SaveChanges();
        Changed?.Invoke();
    }

    public bool CheckOut(int attendanceId)
    {
        using var db = new GymDbContext();
        var rec = db.AttendanceRecords.Find(attendanceId);
        if (rec is null || rec.CheckOutTime is not null) return false;
        rec.CheckOutTime = DateTime.Now;
        db.SaveChanges();
        Changed?.Invoke();
        return true;
    }

    public int CheckOutLocker(int lockerNumber)
    {
        using var db = new GymDbContext();
        var active = db.AttendanceRecords
            .Where(a => a.LockerNumber == lockerNumber && a.CheckOutTime == null)
            .ToList();
        if (active.Count == 0) return 0;

        var now = DateTime.Now;
        foreach (var r in active) r.CheckOutTime = now;
        db.SaveChanges();
        Changed?.Invoke();
        return active.Count;
    }

    public void CloseStaleSessions()
    {
        using var db = new GymDbContext();
        var stale = db.AttendanceRecords
            .Where(a => a.CheckOutTime == null && a.Date < DateTime.Today)
            .ToList();
        if (stale.Count == 0) return;

        foreach (var r in stale)
            r.CheckOutTime = r.Date.AddHours(23).AddMinutes(59);
        db.SaveChanges();
    }
}