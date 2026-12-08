using GymProSystem.Data;
using GymProSystem.Seeder;

namespace GymProSystem;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using (var db = new GymDbContext())
        {
            db.Database.EnsureCreated();
#if DEBUG
            DemoSeeder.Seed(db);
#endif
        }

        Application.Run(new Form1());
    }
}