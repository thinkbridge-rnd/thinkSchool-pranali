using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

// Usage (always in Release):
//   dotnet run -c Release             -> change tracker demos
//   dotnet run -c Release -- bench    -> BenchmarkDotNet: tracking vs AsNoTracking
//   dotnet run -c Release -- queries  -> Task 2: query translation and projections (SQL logged)

if (args.Length > 0 && args[0] == "bench")
{
    BenchmarkRunner.Run<TrackingBenchmarks>();
    return;
}

if (args.Length > 0 && args[0] == "queries")
{
    Seeder.EnsureSeeded();
    QueryDemos.FullEntityQuery();
    QueryDemos.DtoProjection();
    QueryDemos.AccidentalClientEvaluation();
    QueryDemos.ServerSideFilter();
    return;
}

Seeder.EnsureSeeded();
Demos.EntityStates();
Demos.IdentityResolution();
Demos.NoTrackingIsNotSaved();
Demos.ChangeTrackerCounts();


public class Quote
{
    public int Id { get; set; }
    public string Author { get; set; } = "";
    public string Text { get; set; } = "";
    public string Category { get; set; } = "";
    public int Likes { get; set; }
    public DateTime CreatedUtc { get; set; }
}

public class QuotesContext(bool logSql = false) : DbContext
{
    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        options.UseSqlite($"Data Source={DbPath.Value}");

        // Task 2: create the context with `new QuotesContext(logSql: true)` to print the SQL EF sends.
        if (logSql)
        {
            options.LogTo(Console.WriteLine,
                [DbLoggerCategory.Database.Command.Name],
                LogLevel.Information);
        }
    }
}

public static class DbPath
{
    // The database file lives inside the project folder (quotes.db, ignored by Git).
    // [CallerFilePath] is the path of this source file, baked in at compile time, so the
    // demo and the BenchmarkDotNet child process (which runs from another folder) use the same file.
    public static readonly string Value = Path.Combine(ProjectFolder(), "quotes.db");

    private static string ProjectFolder([CallerFilePath] string sourceFile = "")
        => Path.GetDirectoryName(sourceFile)!;
}

// ---------------------------------------------------------------------------
// Deterministic seeder: same 10,000 rows on every run and every machine
// ---------------------------------------------------------------------------

public static class Seeder
{
    public const int QuoteCount = 10_000;

    private static readonly string[] Categories = ["Inspiration", "Life", "Work", "Humor", "Wisdom"];

    public static void EnsureSeeded()
    {
        using var ctx = new QuotesContext();
        ctx.Database.EnsureCreated();

        int existing = ctx.Quotes.Count();
        if (existing == QuoteCount)
        {
            Console.WriteLine($"Database ready: {existing} quotes already exist (seeding skipped).");
            return;
        }

        if (existing > 0)
        {
            ctx.Quotes.ExecuteDelete(); // partial or wrong data: start clean
        }

        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // Values come from formulas, not Random, so the data is always identical.
        var quotes = Enumerable.Range(1, QuoteCount).Select(i => new Quote
        {
            Id = i,
            Author = $"Author {i % 50:D2}",
            Text = $"Quote number {i:D5}",
            Category = Categories[i % Categories.Length],
            Likes = i * 37 % 1000,
            CreatedUtc = start.AddMinutes(i)
        });

        ctx.Quotes.AddRange(quotes);
        int saved = ctx.SaveChanges(); // one SaveChanges: EF batches the INSERTs in one transaction
        Console.WriteLine($"Database seeded: {saved} quotes inserted.");
    }
}

// ---------------------------------------------------------------------------
// Change tracker demonstrations
// ---------------------------------------------------------------------------

public static class Demos
{
    private static void Title(string text)
        => Console.WriteLine($"{Environment.NewLine}=== {text} ===");

    // 1. Normal tracking: entity states change as we work with the entity.
    public static void EntityStates()
    {
        Title("1. Normal tracking and entity states");
        using var ctx = new QuotesContext();

        var newQuote = new Quote { Author = "Demo", Text = "Not saved", Category = "Demo" };
        Console.WriteLine($"New object, not added yet     -> {ctx.Entry(newQuote).State}");
        ctx.Quotes.Add(newQuote);
        Console.WriteLine($"After Quotes.Add()            -> {ctx.Entry(newQuote).State}");
        ctx.Entry(newQuote).State = EntityState.Detached; // forget it; we never save it

        var quote = ctx.Quotes.First(q => q.Id == 1);
        Console.WriteLine($"Loaded with a normal query    -> {ctx.Entry(quote).State}");

        quote.Likes += 1;
        Console.WriteLine($"After changing Likes          -> {ctx.Entry(quote).State}");

        // Save inside a transaction and roll back, so the seeded data never changes.
        using var tx = ctx.Database.BeginTransaction();
        int saved = ctx.SaveChanges();
        Console.WriteLine($"SaveChanges() rows written    -> {saved}");
        Console.WriteLine($"After SaveChanges()           -> {ctx.Entry(quote).State}");
        tx.Rollback();
        Console.WriteLine("(transaction rolled back: database unchanged)");
    }

    // 2. Identity resolution: one context = one object per database row.
    public static void IdentityResolution()
    {
        Title("2. Identity resolution");

        using (var ctx = new QuotesContext())
        {
            var a = ctx.Quotes.First(q => q.Id == 1);
            var b = ctx.Quotes.Where(q => q.Text == "Quote number 00001").First(); // different query, same row

            Console.WriteLine($"Tracking:     ReferenceEquals(a, b) = {ReferenceEquals(a, b)}");
            Console.WriteLine($"Tracking:     ChangeTracker entries = {ctx.ChangeTracker.Entries().Count()}");

            // A tracked object is not overwritten by a later query: the in-memory change wins.
            a.Text = "Changed in memory only";
            var c = ctx.Quotes.First(q => q.Id == 1);
            Console.WriteLine($"Tracking:     re-queried Text       = \"{c.Text}\" (same object, not refreshed)");
        }

        using (var ctx = new QuotesContext())
        {
            var a = ctx.Quotes.AsNoTracking().First(q => q.Id == 1);
            var b = ctx.Quotes.AsNoTracking().Where(q => q.Text == "Quote number 00001").First();

            Console.WriteLine($"AsNoTracking: ReferenceEquals(a, b) = {ReferenceEquals(a, b)}");
            Console.WriteLine($"AsNoTracking: ChangeTracker entries = {ctx.ChangeTracker.Entries().Count()}");
        }
    }

    // 3. AsNoTracking: changes are invisible to EF, so SaveChanges writes nothing.
    public static void NoTrackingIsNotSaved()
    {
        Title("3. AsNoTracking + SaveChanges");
        int originalLikes;

        using (var ctx = new QuotesContext())
        {
            var quote = ctx.Quotes.AsNoTracking().First(q => q.Id == 2);
            originalLikes = quote.Likes;

            quote.Likes += 100;
            Console.WriteLine($"Changed Likes {originalLikes} -> {quote.Likes}, state = {ctx.Entry(quote).State}");

            int saved = ctx.SaveChanges();
            Console.WriteLine($"SaveChanges() rows written    -> {saved}");
        }

        using (var check = new QuotesContext())
        {
            int likesInDb = check.Quotes.AsNoTracking().Where(q => q.Id == 2).Select(q => q.Likes).Single();
            Console.WriteLine($"Likes in database             -> {likesInDb} (change was NOT persisted)");
        }
    }

    // 4. How many entities the change tracker holds after reading all rows.
    public static void ChangeTrackerCounts()
    {
        Title("4. ChangeTracker entries after reading all quotes");

        using (var ctx = new QuotesContext())
        {
            var rows = ctx.Quotes.ToList();
            Console.WriteLine($"Tracking:     rows = {rows.Count}, tracked entries = {ctx.ChangeTracker.Entries().Count()}");
        }

        using (var ctx = new QuotesContext())
        {
            var rows = ctx.Quotes.AsNoTracking().ToList();
            Console.WriteLine($"AsNoTracking: rows = {rows.Count}, tracked entries = {ctx.ChangeTracker.Entries().Count()}");
        }
    }
}

// ---------------------------------------------------------------------------
// BenchmarkDotNet: read all 10,000 quotes with and without tracking
// ---------------------------------------------------------------------------

[MemoryDiagnoser]
public class TrackingBenchmarks
{
    [GlobalSetup]
    public void Setup()
    {
        Seeder.EnsureSeeded();

        // Prove both benchmark methods read exactly 10,000 rows before measuring.
        int tracked = WithTracking().Count;
        int untracked = WithAsNoTracking().Count;
        Console.WriteLine($"// Verification: WithTracking = {tracked} rows, WithAsNoTracking = {untracked} rows");

        if (tracked != Seeder.QuoteCount || untracked != Seeder.QuoteCount)
        {
            throw new InvalidOperationException($"Expected {Seeder.QuoteCount} rows in both benchmarks.");
        }
    }

    [Benchmark(Baseline = true)]
    public List<Quote> WithTracking()
    {
        using var ctx = new QuotesContext();
        return ctx.Quotes.ToList();
    }

    [Benchmark]
    public List<Quote> WithAsNoTracking()
    {
        using var ctx = new QuotesContext();
        return ctx.Quotes.AsNoTracking().ToList();
    }
}

// ---------------------------------------------------------------------------
// Day 10 Task 2: query translation and projections
// ---------------------------------------------------------------------------

// DTO with only the 3 columns we need.
public record QuoteSummary(int Id, string Author, int Likes);

public static class QueryDemos
{
    private static void Title(string text)
        => Console.WriteLine($"{Environment.NewLine}=== {text} ===");

    // Plain C# method: EF Core cannot translate it to SQL.
    private static bool IsPopular(Quote quote) => quote.Likes >= 900;

    // 1. Full entity query: SQL selects all six columns.
    public static void FullEntityQuery()
    {
        Title("Task 2.1: Full entity query");
        using var ctx = new QuotesContext(logSql: true);

        List<Quote> quotes = ctx.Quotes.AsNoTracking().ToList();

        Console.WriteLine($"Rows returned: {quotes.Count}");
    }

    // 2. DTO projection: SQL selects only Id, Author and Likes.
    public static void DtoProjection()
    {
        Title("Task 2.2: DTO projection with Select()");
        using var ctx = new QuotesContext(logSql: true);

        List<QuoteSummary> summaries = ctx.Quotes
            .Select(q => new QuoteSummary(q.Id, q.Author, q.Likes))
            .ToList();

        Console.WriteLine($"Rows returned: {summaries.Count}");
    }

    // 3. Accidental client-side evaluation: AsEnumerable() switches from SQL to C#,
    //    so the database sends every row and the filter runs in application memory.
    public static void AccidentalClientEvaluation()
    {
        Title("Task 2.3: Accidental client-side evaluation");
        using var ctx = new QuotesContext(logSql: true);

        List<Quote> popular = ctx.Quotes
            .AsNoTracking()
            .AsEnumerable()      // everything after this line runs in C#, not in SQL
            .Where(IsPopular)
            .ToList();

        Console.WriteLine($"Popular quotes: {popular.Count} (SQL has no WHERE: all rows were sent to the app and filtered in memory)");
    }

    // 4. Corrected: a translatable condition, so the database does the filtering.
    public static void ServerSideFilter()
    {
        Title("Task 2.4: Corrected: filtering in the database");
        using var ctx = new QuotesContext(logSql: true);

        List<Quote> popular = ctx.Quotes
            .AsNoTracking()
            .Where(q => q.Likes >= 900)
            .ToList();

        Console.WriteLine($"Popular quotes: {popular.Count} (SQL has a WHERE: only matching rows were sent)");
    }
}
