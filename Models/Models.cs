using System.ComponentModel.DataAnnotations.Schema;

namespace GymProSystem.Models;

public enum MemberStatus { Active, ExpiringSoon, Expired }
public enum MemberFilter { All, Active, ExpiringSoon, Expired }
public enum Gender { Male, Female }
public enum GenderFilter { All, Male, Female }

public record PlanOption(string Name, int Months, decimal Price);

public class Member
{
    public const int ExpiringDays = 5;

    public int Id { get; set; }
    public string Name { get; set; } = "";
    public Gender Gender { get; set; } = Gender.Male;   // stored as int (0 = Male, 1 = Female)
    public string Phone { get; set; } = "";
    public string CardId { get; set; } = "";     // RFID card number (keyboard-wedge reader)
    public string Plan { get; set; } = "";
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today;

    // Computed: not stored in the database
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