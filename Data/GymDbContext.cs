using System.Data;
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
    public DbSet<Championship> Championships => Set<Championship>();

    /// EnsureCreated() never alters an existing database, so columns added by newer versions of the app
    /// are added here (safe to run on every start: it only adds what is missing, existing data is kept).
    public void UpgradeSchema()
    {
        var conn = Database.GetDbConnection();
        var wasClosed = conn.State != ConnectionState.Open;
        if (wasClosed) conn.Open();
        try
        {
            var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info('Members');";
                using var r = cmd.ExecuteReader();
                while (r.Read()) cols.Add(r.GetString(1));
            }
            if (cols.Count == 0) return;   // table not there yet

            void AddIfMissing(string name, string definition)
            {
                if (cols.Contains(name)) return;
                using var c = conn.CreateCommand();
                c.CommandText = $"ALTER TABLE Members ADD COLUMN {definition};";
                c.ExecuteNonQuery();
            }

            AddIfMissing("Gender", "\"Gender\" INTEGER NOT NULL DEFAULT 0");
            AddIfMissing("BirthDate", "\"BirthDate\" TEXT NULL");
            AddIfMissing("HasHealthCondition", "\"HasHealthCondition\" INTEGER NOT NULL DEFAULT 0");
            AddIfMissing("HealthCondition", "\"HealthCondition\" TEXT NULL");
            AddIfMissing("RemainingAmount", "\"RemainingAmount\" TEXT NOT NULL DEFAULT '0'");
            AddIfMissing("HeightCm", "\"HeightCm\" REAL NULL");
            AddIfMissing("WeightKg", "\"WeightKg\" REAL NULL");
            AddIfMissing("MeasuredOn", "\"MeasuredOn\" TEXT NULL");

            // New tables are not created by EnsureCreated() on an existing database
            using (var create = conn.CreateCommand())
            {
                create.CommandText = """
                    CREATE TABLE IF NOT EXISTS "Championships" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_Championships" PRIMARY KEY AUTOINCREMENT,
                        "MemberId" INTEGER NOT NULL,
                        "Name" TEXT NOT NULL,
                        "Date" TEXT NOT NULL,
                        "Placement" TEXT NULL,
                        "Category" TEXT NULL,
                        "Notes" TEXT NULL
                    );
                    CREATE INDEX IF NOT EXISTS "IX_Championships_MemberId" ON "Championships" ("MemberId");
                    CREATE INDEX IF NOT EXISTS "IX_Championships_Date" ON "Championships" ("Date");
                    """;
                create.ExecuteNonQuery();
            }
        }
        finally
        {
            if (wasClosed) conn.Close();
        }
    }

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
            e.Property(m => m.HealthCondition).HasMaxLength(500);
            e.HasIndex(m => m.CardId);   // fast RFID lookups (not unique: the card is optional)
        });

        b.Entity<Championship>(e =>
        {
            e.Property(c => c.Name).IsRequired().HasMaxLength(200);
            e.Property(c => c.Placement).HasMaxLength(100);
            e.Property(c => c.Category).HasMaxLength(100);
            e.Property(c => c.Notes).HasMaxLength(500);
            e.HasIndex(c => c.MemberId);
            e.HasIndex(c => c.Date);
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