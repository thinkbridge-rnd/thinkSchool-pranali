# Day 20: Transactional Outbox

## 1. Architecture

Creating a quote must do two things: save the quote, and publish a `QuoteCreated` event to the
Azure Service Bus topic `quote-events-day20`. A database and a message broker cannot share one
transaction here. Saving and then publishing loses the event if the app stops in between; publishing
and then saving can announce a quote that was never saved. This is the dual-write problem.

The outbox turns the two writes into one. The request writes the quote **and** a row describing the
event to the same database. A background relay publishes the row afterwards.

```
POST /api/quotes -> one transaction: Quotes + OutboxMessages -> 201 Created

OutboxRelayWorker (every 2 s) -> OutboxRelay: find pending -> publish -> mark sent
                                                              |
                                               topic: quote-events-day20
                                              /                         \\
                                  sub: notifications                 sub: audit
                                  NotificationHandler                AuditHandler
```

## 2. Outbox table

```csharp
namespace QuotesApi.Models;

// An event waiting to be published. It is saved in the same transaction as the change it
// describes, so both exist or neither does. A relay publishes it later.
public class OutboxMessage
{
    public int Id { get; set; }

    // The event's identity and its Service Bus MessageId. Set once, when the event is created,
    // so publishing the same row again is recognised as a repeat.
    public Guid EventId { get; set; }

    public string Type { get; set; } = string.Empty;

    // The event as JSON.
    public string Payload { get; set; } = string.Empty;

    // Null when the quote has been deleted. The event is still published.
    public int? QuoteId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    // Null while the event is pending. Set only after publishing succeeded.
    public DateTime? SentAtUtc { get; set; }
}
```

| Column         | Why it is there                                                               |
| -------------- | ----------------------------------------------------------------------------- |
| `Id`           | Primary key; gives the relay its oldest-first order                           |
| `EventId`      | GUID created once with the event; sent as the Service Bus `MessageId`; unique |
| `Type`         | Which event the payload holds; the relay refuses a type it does not know      |
| `Payload`      | The event as JSON                                                             |
| `CreatedAtUtc` | When the event was created                                                    |
| `SentAtUtc`    | Null while pending; set after publishing succeeded                            |
| `QuoteId`      | Relationship to the quote the event is about                                  |

**The EF Core relationship** is optional many-to-one, `OutboxMessage` to `Quote`, configured in
`QuotesDbContext`:

```csharp
outbox.HasOne<Quote>()
    .WithMany()
    .HasForeignKey(o => o.QuoteId)
    .OnDelete(DeleteBehavior.SetNull);
```

Deleting a quote must not delete an event that may still be unpublished, so the key is set to null
instead. The payload still holds the quote ID.

Migrations: `AddOutbox` creates the table and `SimplifyOutbox` removes the columns an earlier
version used for leases and retry tracking. Both exist for SQLite and for SQL Server.

**SQLite migration warning.** To drop columns, the SQLite migration rebuilds the table. It
temporarily turns off foreign-key enforcement with `PRAGMA foreign_keys = 0`, which cannot run
inside a transaction, so an interruption during the migration could leave the database partly
upgraded. The local database was upgraded successfully. The migration is deliberately left as
generated rather than changed to silence the warning. The SQL Server migration has not been run
against a server.

## 3. Atomic write

From `QuoteRepository.AddAsync`:

```csharp
// Disposing a transaction that was not committed rolls it back.
await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

// Saved first, because the database assigns the ID that the event carries.
db.Quotes.Add(quote);
await db.SaveChangesAsync(cancellationToken);

var now = clock.UtcNow;
var quoteCreated = new QuoteCreatedEvent(Guid.NewGuid(), quote.Id, quote.CreatedByUserId, now);

db.OutboxMessages.Add(new OutboxMessage
{
    EventId = quoteCreated.EventId,
    Type = nameof(QuoteCreatedEvent),
    Payload = JsonSerializer.Serialize(quoteCreated, JsonSerializerOptions.Web),
    QuoteId = quote.Id,
    CreatedAtUtc = now.UtcDateTime
});
await db.SaveChangesAsync(cancellationToken);

await transaction.CommitAsync(cancellationToken);
```

The database generates the quote's ID, and the event needs it, so there are two `SaveChanges`
calls. The explicit transaction makes them one unit: if either insert or the commit fails, neither
row remains. The request never calls Service Bus.

## 4. Relay

`QuotesApi/Messaging/OutboxRelay.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Messaging;

// Publishes the events waiting in the outbox. One call to RunOnceAsync is one pass over the table.
//
// A row is pending until SentAtUtc is set, and that happens only after publishing succeeds. So a
// failed publish, a shutdown or a crash leaves the row pending, and a later pass publishes it again
// with the same EventId. Delivery is at-least-once, NOT exactly-once: consumers must expect repeats.
//
// Only ONE relay may run against a database. Rows are not claimed, so two relays would both
// publish them.
public sealed class OutboxRelay(
    QuotesDbContext db,
    IQuoteEventPublisher publisher,
    IClock clock,
    ILogger<OutboxRelay> logger)
{
    public async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        // All pending rows, oldest first. There is no batch limit, so rows that keep failing
        // cannot keep newer rows from being tried.
        var pending = await db.OutboxMessages
            .Where(message => message.SentAtUtc == null)
            .OrderBy(message => message.Id)
            .ToListAsync(stoppingToken);

        foreach (var message in pending)
        {
            stoppingToken.ThrowIfCancellationRequested();

            try
            {
                await publisher.PublishQuoteCreatedAsync(ReadPayload(message), stoppingToken);
            }
            // A publish cancelled by shutdown is not caught: it leaves this method, and the row
            // stays pending because its outcome is unknown.
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(
                    exception,
                    "Event {EventId} was not published; it stays pending and will be tried again",
                    message.EventId);
                continue;
            }

            // Reached only when publishing succeeded, so it is recorded even during shutdown.
            // If this save fails, the row stays pending and the event is published again.
            message.SentAtUtc = clock.UtcNow.UtcDateTime;
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    // The stored event, or an exception. A row that fails these checks is never published.
    private static QuoteCreatedEvent ReadPayload(OutboxMessage row)
    {
        if (row.Type != nameof(QuoteCreatedEvent))
            throw new InvalidQuoteCreatedEventException($"Unknown event type '{row.Type}'.");

        var quoteCreated = QuoteCreatedEventReader.Read(
            row.EventId.ToString(), BinaryData.FromString(row.Payload));

        if (quoteCreated.EventId != row.EventId)
            throw new InvalidQuoteCreatedEventException("The payload's eventId differs from the row's.");

        return quoteCreated;
    }
}
```

`OutboxRelayWorker` calls `RunOnceAsync` every 2 seconds, each time in a new DI scope. A pass that
throws is logged, and the worker carries on.

1. Load every row whose `SentAtUtc` is null, oldest first.
2. Check the stored event and publish it with its own `EventId`.
3. If publishing throws, log it and go to the next row. The row stays pending.
4. Only after publishing succeeded, set `SentAtUtc` and save.

**Cancellation.** Shutdown cancels the publish in progress. Its outcome is unknown, so the row is
not marked. A publish that had already succeeded is still recorded.

## 5. Crash scenario tested

Test: `An_event_published_but_not_marked_sent_is_published_again_with_the_same_EventId` in
`OutboxRelayTests`.

**What it simulates:** publishing succeeds and recording it fails. A SQLite trigger makes the
`SentAtUtc` update fail. No application process is killed, and the broker is a fake publisher.

1. A quote is saved through the real repository.
2. The trigger is created and the relay runs. The event is published, the update fails, and the row
   is still pending.
3. The trigger is dropped and a new relay, with a new `DbContext`, runs.
4. The event is published a second time with the **same** `EventId`, and the row is marked sent.
5. Both copies are given to the real `AuditHandler`, which stores **one** audit entry.

**Why no message is lost:** the event is committed with the quote, and a row is marked sent only
after publishing succeeded. Once the transaction commits, any interruption before the event is successfully published and marked as sent leaves the outbox row pending for a later attempt.
| Interrupted | Result |
| ----------- | ------ |
| Before the commit | No quote and no event |
| After the commit, before publishing | Pending; published by a later pass |
| After publishing, before marking sent | Pending; published again |

Related tests: `A_new_relay_publishes_a_pending_event_with_the_same_EventId`,
`A_failed_publish_leaves_the_event_pending`, `A_publish_cancelled_by_shutdown_leaves_the_event_pending`,
`A_publish_that_succeeds_as_shutdown_starts_is_still_recorded`, and in `QuoteCreatedPublishingTests`,
`PostQuote_SavingEitherRowFails_Returns500AndCommitsNeither` and
`PostQuote_CommitFails_Returns500AndCommitsNeither`.

## 6. At-least-once and idempotency

**Delivery is at-least-once, not exactly-once.** Publishing and saving `SentAtUtc` cannot be one
transaction, so there is always a moment where the broker has the message and the database does not
know it. The relay accepts a repeat rather than risk a loss.

**The `EventId` stays the same** because it is created once, stored in the row and its payload, and
read from there on every attempt. It becomes the `MessageId` of every copy. In the SQLite tables it
appears in uppercase in `OutboxMessages` and in lowercase in `ProcessedMessages`: the two are the
same GUID, written as text with different casing.

**Consumers record what they have processed** in `ProcessedMessages`, whose key is
`(SubscriptionName, MessageId)`.

- `AuditHandler` saves the audit entry and the processed record in one `SaveChanges`. Both are
  committed or neither, so a repeat adds no second entry.
- `NotificationHandler` sends first and records second. **The notification can be sent again** if
  the app stops between the two, or the record cannot be saved. Two consumers handling copies at the
  same moment can also both send. Recording first would instead lose the notification when sending
  fails. (The notification is only written to the log.)

So the accurate answer is: For valid events, the outbox prevents message loss between the database commit and successful publication to the topic, provided the relay and its dependencies recover.; a message **can** be
published twice; the audit effect is not duplicated; the notification effect rarely can be.

## 7. Test results

Verified on 2026-12-30, from `Day20/piece1`:

| Tests                                                | Result                  |
| ---------------------------------------------------- | ----------------------- |
| Full suite                                           | **99 passed, 0 failed** |
| Outbox relay and relay worker (filter `OutboxRelay`) | 16 passed               |
| Crash recovery                                       | 1 passed                |
| Consumer idempotency                                 | 2 passed                |

```powershell
dotnet test QuotesApi.Tests
```

The tests use temporary SQLite files and need no Azure.

Also checked:

- `dotnet ef migrations has-pending-model-changes`: no changes, for SQLite and for SQL Server.
- A SQLite database with the previous schema and two outbox rows was upgraded with
  `SimplifyOutbox`: both rows were kept, one still pending.

### Live Azure run

A run of the simplified relay against Azure Service Bus:

1. A quote was created through Postman, and the API returned `201 Created`.
2. Its outbox row was created, and then marked as sent.
3. The event was published to the topic `quote-events-day20`.
4. Both subscriptions, `notifications` and `audit`, processed it, and each has a record in
   `ProcessedMessages`.
5. The audit entry was created.

### Screenshots

| Screenshot                                                                                         | Shows                                                                         |
| -------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| [db.png](SCREENSHOTS/db.png)                                                                       | The seven-column outbox table, with the existing record kept                  |
| [quote-created.png](SCREENSHOTS/quote-created.png)                                                 | The Postman request and the `201 Created` response                            |
| [database-updated-after-quote-creation.png](SCREENSHOTS/database-updated-after-quote-creation.png) | The new row marked as sent, both processed records and the second audit entry |
| [all-test-suit-pass.png](SCREENSHOTS/all-test-suit-pass.png)                                       | The full suite: 99 passed                                                     |
| [crash-recovery-test.png](SCREENSHOTS/crash-recovery-test.png)                                     | The crash-recovery test passing                                               |
| [consumer-idempotency.png](SCREENSHOTS/consumer-idempotency.png)                                   | The two consumer idempotency tests passing                                    |

## 8. Limitations

- **One active relay only.** The relay has no lease or distributed claim, so several app instances
  can publish the same pending event. Nothing is lost and the audit stays correct, but
  notifications could repeat. A redeploy that overlaps two instances does the same.
- **A slow or hanging publish delays newer events.** A failed publish is skipped, so newer rows are
  tried in the same pass, but only after that attempt ends. Rows are published one at a time, the
  relay sets no time limit of its own, and the Azure SDK's retries can take a while.
- **Failures are retried every pass**, with no backoff and no limit, and each one is logged. An
  invalid row stays until someone fixes it.
- **All pending rows are loaded at once**, so a long outage means a large pass.
- **A failure to mark a row as sent repeats the publish.** The event can be published again on the
  next pass. The failure also ends the current pass, so while it lasts, newer rows wait.
- **A notification can repeat** if the send succeeds but the processed-message record is not saved.
- **No ordering guarantee.** A retried event can follow a newer one.
- **The outbox protects delivery to the topic only.** The subscriptions must exist. Repeated consumer
  failures can end with Service Bus dead-lettering the message, and the app does not replay it.
- **Sent rows and processed records are never cleaned up.**
- **Not tested:** a real process kill, and a SQL Server database.
