using System.ComponentModel.DataAnnotations.Schema;

namespace GymProSystem.Models;

public enum MemberStatus { Active, ExpiringSoon, Expired }
public enum MemberFilter { All, Active, ExpiringSoon, Expired, HasDebt }
public enum PaymentMode { Renew, Installment }
public enum Gender { Male, Female }
public enum GenderFilter { All, Male, Female }

public record PlanOption(string Name, int Months, decimal Price);

public class Member
{
    public const int ExpiringDays = 5;

    public int Id { get; set; }
    public string Name { get; set; } = "";
    public Gender Gender { get; set; } = Gender.Male;   // stored as int (0 = Male, 1 = Female)
    public DateTime? BirthDate { get; set; }            // optional
    public decimal RemainingAmount { get; set; }        // what the member still owes (installments)
    public bool HasHealthCondition { get; set; }        // false = سليم
    public string? HealthCondition { get; set; }        // what the illness is (only when HasHealthCondition)
    public double? HeightCm { get; set; }               // optional: current height
    public double? WeightKg { get; set; }               // optional: current weight
    public DateTime? MeasuredOn { get; set; }           // when height/weight were last updated
    public string Phone { get; set; } = "";
    public string CardId { get; set; } = "";     // RFID card number (keyboard-wedge reader)
    public string Plan { get; set; } = "";
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today;

    // Computed: not stored in the database
    [NotMapped] public double? Bmi
    {
        get
        {
            if (HeightCm is not > 0 || WeightKg is not > 0) return null;
            var meters = HeightCm.Value / 100;
            return Math.Round(WeightKg.Value / (meters * meters), 1);
        }
    }
    /// Age of the member on a given date (used for "age at the championship"); null without a birth date.
    public int? AgeOn(DateTime date)
    {
        if (BirthDate is not { } b || date.Date < b.Date) return null;
        var age = date.Year - b.Year;
        if (b.Date > date.Date.AddYears(-age)) age--;
        return age;
    }
    [NotMapped] public int? Age
    {
        get
        {
            if (BirthDate is not { } b) return null;
            var today = DateTime.Today;
            var age = today.Year - b.Year;
            if (b.Date > today.AddYears(-age)) age--;
            return age;
        }
    }
    /// Single category used by the donut chart and the filter chips (mutually exclusive):
    /// anyone who still owes money is HasDebt (blue), otherwise by subscription status.
    [NotMapped] public MemberFilter Category =>
        RemainingAmount > 0 ? MemberFilter.HasDebt :
        Status switch
        {
            MemberStatus.Expired => MemberFilter.Expired,
            MemberStatus.ExpiringSoon => MemberFilter.ExpiringSoon,
            _ => MemberFilter.Active
        };
    [NotMapped] public int DaysLeft => (EndDate.Date - DateTime.Today).Days;
    [NotMapped] public bool IsActive => DaysLeft >= 0;
    [NotMapped] public MemberStatus Status =>
        DaysLeft < 0 ? MemberStatus.Expired :
        DaysLeft <= ExpiringDays ? MemberStatus.ExpiringSoon : MemberStatus.Active;

    public Member Clone() => (Member)MemberwiseClone();
}

public class Payment
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public DateTime Date { get; set; } = DateTime.Now;
    public decimal Amount { get; set; }
    public string Note { get; set; } = "";
}

public static class GenderExtensions
{
    public static string ToArabic(this Gender g) => g == Gender.Female ? "أنثى" : "ذكر";
}

public class AttendanceRecord
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public string MemberName { get; set; } = "";          // snapshot, so history survives member deletion
    public DateTime Date { get; set; } = DateTime.Today;   // date of the visit
    public DateTime CheckInTime { get; set; } = DateTime.Now;
    public DateTime? CheckOutTime { get; set; }            // null while the member is inside the gym
    public int? LockerNumber { get; set; }                 // 1..45, null = no locker (several records may share one)

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool IsInside => CheckOutTime is null;
}

public record ExportRange(DateTime From, DateTime To);

public class Championship
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public string Name { get; set; } = "";       // e.g. "بطولة دمشق لكمال الأجسام"
    public DateTime Date { get; set; } = DateTime.Today;
    public string? Placement { get; set; }       // e.g. "المركز الأول", "مشاركة"
    public string? Category { get; set; }        // weight / age category
    public string? Notes { get; set; }
}

public record BodyStats(double? HeightCm, double? WeightKg);