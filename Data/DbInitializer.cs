using ChicksNDrip.Helpers;
using ChicksNDrip.Models;
using Microsoft.EntityFrameworkCore;

namespace ChicksNDrip.Data;

public static class DbInitializer
{
    // Creates the schema and seeds ONLY the two login accounts. Menu, orders and expenses stay empty.
    public static void Initialize(AppDbContext db, IConfiguration config, ILogger logger, string provider)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                db.Database.EnsureCreated();
                break;
            }
            catch (Exception ex) when (attempt < 6)
            {
                logger.LogWarning(ex, "Database not ready (attempt {Attempt}/6). Retrying in 4 seconds.", attempt);
                Thread.Sleep(TimeSpan.FromSeconds(4));
            }
        }

        if (provider == DbSetup.Postgres) EnableRowLevelSecurity(db, logger);

        if (db.Users.Any()) return;

        var adminPw = FirstNonEmpty(config["Seed:AdminPassword"], Environment.GetEnvironmentVariable("ADMIN_PASSWORD"));
        var cashierPw = FirstNonEmpty(config["Seed:CashierPassword"], Environment.GetEnvironmentVariable("CASHIER_PASSWORD"));
        if (adminPw == null || cashierPw == null)
            logger.LogWarning("ADMIN_PASSWORD / CASHIER_PASSWORD not set. Using the default demo passwords. Change them before going live.");

        db.Users.Add(new User { Username = "admin", PasswordHash = PasswordHelper.Hash(adminPw ?? "admin123"), Role = Const.Admin });
        db.Users.Add(new User { Username = "cashier", PasswordHash = PasswordHelper.Hash(cashierPw ?? "cashier123"), Role = Const.Cashier });
        db.SaveChanges();
    }

    // Supabase exposes every table in the public schema through its Data API. Turning on row level security with no
    // policies blocks that API completely. This app connects as the table owner (postgres), which is not affected.
    private static void EnableRowLevelSecurity(AppDbContext db, ILogger logger)
    {
        var tables = db.Model.GetEntityTypes()
            .Select(t => t.GetTableName())
            .Where(n => !string.IsNullOrEmpty(n))
            .Distinct()
            .ToList();

        foreach (var table in tables)
        {
            try
            {
                db.Database.ExecuteSqlRaw("ALTER TABLE public.\"" + table + "\" ENABLE ROW LEVEL SECURITY");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not enable row level security on {Table}.", table);
            }
        }
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
