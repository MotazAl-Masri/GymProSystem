using System.ComponentModel.DataAnnotations.Schema;

namespace GymProSystem.Models;

public enum MemberStatus { Active, ExpiringSoon, Expired }
public enum MemberFilter { All, Active, ExpiringSoon, Expired }

public record PlanOption(string Name, int Months, decimal Price);

public class Member
{
    public const int ExpiringDays = 5;

    public int Id { get; set; }
    public string Name { get; set; } = "";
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