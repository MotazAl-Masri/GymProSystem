using GymProSystem.Models;
using Microsoft.EntityFrameworkCore;

namespace GymProSystem.Data;

public class GymDbContext : DbContext
{
    /// %LocalAppData%\GymProSystem\gympro.db (folder is created automatically)
    public static string DbPath
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GymProSystem");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "gympro.db");
        }
    }

    public DbSet<Member> Members => Set<Member>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSqlite($"Data Source={DbPath}");

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Member>(e =>
        {
            e.Property(m => m.Name).IsRequired().HasMaxLength(200);
            e.Property(m => m.Phone).HasMaxLength(50);
            e.Property(m => m.CardId).HasMaxLength(50);
            e.Property(m => m.Plan).HasMaxLength(100);
            e.HasIndex(m => m.CardId);   // fast RFID lookups (not unique: the card is optional)
        });

        b.Entity<AttendanceRecord>(e =>
        {
            e.Property(a => a.MemberName).HasMaxLength(200);
            e.HasIndex(a => a.Date);
            e.HasIndex(a => a.MemberId);
            e.HasIndex(a => a.LockerNumber);
        });

        // No foreign key on purpose: payments stay as financial history even after a member is deleted.
        b.Entity<Payment>(e =>
        {
            e.Property(p => p.Note).HasMaxLength(200);
            e.HasIndex(p => p.MemberId);
            e.HasIndex(p => p.Date);
        });
    }
}