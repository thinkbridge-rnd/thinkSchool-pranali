#:package Microsoft.Data.Sqlite@10.0.16
// Prints the outbox and what the message handlers have stored. It opens the database read-only.
// Run from Day20/piece1:  dotnet run tools/ShowMessagingTables.cs

using Microsoft.Data.Sqlite;

var path = Path.GetFullPath(args.Length > 0 ? args[0] : "QuotesApi/quotes.db");
using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
connection.Open();
Console.WriteLine($"Database: {path}");

Show("Quote IDs", "SELECT Id FROM Quotes ORDER BY Id");
// A row with no SentAtUtc is still waiting to be published.
Show("OutboxMessages (Id | EventId | Type | QuoteId | CreatedAtUtc | SentAtUtc)",
    """
    SELECT Id, EventId, Type, IFNULL(QuoteId, '-'), CreatedAtUtc, IFNULL(SentAtUtc, 'pending')
    FROM OutboxMessages ORDER BY Id
    """);
Show("ProcessedMessages",
    "SELECT SubscriptionName, MessageId, ProcessedAt FROM ProcessedMessages ORDER BY ProcessedAt");
Show("AuditEntries",
    "SELECT QuoteId, CreatedByUserId, MessageId, RecordedAt FROM AuditEntries ORDER BY Id");

void Show(string title, string sql)
{
    using var command = connection.CreateCommand();
    command.CommandText = sql;
    using var reader = command.ExecuteReader();

    var rows = new List<string>();
    while (reader.Read())
    {
        var values = Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i));
        rows.Add("  " + string.Join(" | ", values));
    }

    Console.WriteLine($"\n{title}: {rows.Count} row(s)");
    rows.ForEach(Console.WriteLine);
}
