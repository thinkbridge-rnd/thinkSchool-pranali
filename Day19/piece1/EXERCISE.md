# Day 19, Piece 1: Azure Service Bus Topics and Dead-Letter Queue

## 1. Objective

Publish to a Service Bus topic with two subscriptions, consume with a competing-consumer worker,
make the handlers idempotent by deduplicating on a message ID, and show the dead-letter queue
catching a poison message.

| Deliverable                        | Where                                                                                            |
| ---------------------------------- | ------------------------------------------------------------------------------------------------ |
| Publisher                          | [Section 3](#3-publisher)                                                                        |
| Consumer                           | [Section 4](#4-consumers)                                                                        |
| Idempotency key handling           | [Section 6](#6-idempotency)                                                                      |
| Poison message landed in the DLQ   | [Section 7](#7-poison-message-and-dead-letter-queue)                                             |

The application is a .NET 10 Quotes API that publishes an event for each new quote. Event Grid appears in the exercise's description but no task asks for it, and it is **not
implemented**.

## 2. Architecture

```
POST /api/quotes -> validate -> save quote -> publish QuoteCreated -> 201 Created
                                                      |
                                                      |  MessageId = quote-created-{id}
                                                      v
                                           topic: quote-events
                                  +-------------------+-------------------+
                                  |                                       |
                         sub: notifications                          sub: audit
                                  |                                       |
                  NotificationSubscriptionWorker              AuditSubscriptionWorker
                                  |                                       |
                        NotificationHandler                         AuditHandler
                        check -> send -> record                check -> audit + record
                                  |                                (one transaction)
                                  +------------- SQLite ------------------+
                                        ProcessedMessages, AuditEntries

   after 3 failed deliveries: each subscription moves the message to its own dead-letter queue
```

| Setting            | Value                                                        |
| ------------------ | ------------------------------------------------------------ |
| Namespace          | `quotes-day19-sb-2912.servicebus.windows.net`, Standard tier |
| Topic              | `quote-events`                                               |
| Subscriptions      | `notifications`, `audit`                                     |
| Max delivery count | 3                                                            |
| Lock duration      | 1 minute                                                     |
| Authentication     | Microsoft Entra ID through `DefaultAzureCredential`; no keys |
| Azure roles        | Service Bus Data Sender and Data Receiver                    |

![The quote-events topic with two subscriptions](evidence/topic-overview.png)

## 3. Publisher

The API saves the quote first, so an event never describes a quote that was not saved. From
[`ServiceBusQuoteEventPublisher.cs`](QuotesApi/Messaging/ServiceBusQuoteEventPublisher.cs):

```csharp
var message = new ServiceBusMessage(
    BinaryData.FromObjectAsJson(quoteCreated, JsonSerializerOptions.Web))
{
    MessageId = QuoteCreatedEvent.MessageIdFor(quoteCreated.QuoteId),   // quote-created-{id}
    ContentType = "application/json",
    Subject = nameof(QuoteCreatedEvent)
};

await _sender.SendMessageAsync(message, cancellationToken);
```

The body is `{"quoteId":13,"createdByUserId":"1","occurredAt":"..."}`.

From [`QuoteEndpointExtensions.cs`](QuotesApi/Extensions/QuoteEndpointExtensions.cs):

```csharp
var created = await repository.AddAsync(
    quote, cancellationToken);

try
{
    using var timeout = new CancellationTokenSource(serviceBusOptions.Value.PublishTimeout);

    await publisher
        .PublishQuoteCreatedAsync(
            new QuoteCreatedEvent(created.Id, userId, clock.UtcNow), timeout.Token)
        .WaitAsync(timeout.Token);
}
catch (Exception exception)
{
    // There is no outbox, so the event is not retried later.
    loggerFactory.CreateLogger(typeof(QuoteEndpointExtensions).FullName!).LogError(
        exception,
        "QuoteCreated for quote {QuoteId} was not confirmed as published; the quote is saved",
        created.Id);
}
```

## 4. Consumers

| Class                            | Role                                                             |
| -------------------------------- | ---------------------------------------------------------------- |
| `SubscriptionWorker`             | A `BackgroundService` that runs a `ServiceBusProcessor`          |
| `NotificationSubscriptionWorker` | Names the `notifications` subscription and calls its handler     |
| `AuditSubscriptionWorker`        | Names the `audit` subscription and calls its handler             |

From [`SubscriptionWorker.cs`](QuotesApi/Messaging/SubscriptionWorker.cs), the processor:

```csharp
await using var processor = client.CreateProcessor(
    options.Value.TopicName,
    subscriptionName,
    new ServiceBusProcessorOptions
    {
        ReceiveMode = ServiceBusReceiveMode.PeekLock,
        AutoCompleteMessages = false,
        MaxConcurrentCalls = 1
    });
processor.ProcessMessageAsync += ProcessAsync;
processor.ProcessErrorAsync += LogProcessorErrorAsync;

await processor.StartProcessingAsync(stoppingToken);
```

And message settlement:

```csharp
try
{
    var quoteCreated = QuoteCreatedEventReader.Read(message.MessageId, message.Body);

    await using var scope = scopeFactory.CreateAsyncScope();
    await HandleAsync(
        scope.ServiceProvider, message.MessageId, quoteCreated, _shutdownDeadline.Token);
}
catch (Exception exception)
{
    logger.LogError(
        exception,
        "Instance {InstanceId} failed on {Subscription}: MessageId {MessageId}, delivery {DeliveryCount}",
        _instanceId, subscriptionName, message.MessageId, message.DeliveryCount);
    await AbandonAsync(args);
    return;
}

await args.CompleteMessageAsync(message, CancellationToken.None);
```

(The full file also handles a failure of `Complete` or `Abandon` itself.)

With `AutoCompleteMessages = false`, the code decides what happens to each message:

| Outcome                              | Settlement | Effect                                |
| ------------------------------------ | ---------- | ------------------------------------- |
| Handled                              | Complete   | Removed from the subscription         |
| Duplicate, skipped by the handler    | Complete   | Removed, with no repeated work        |
| Invalid message or handler exception | Abandon    | Delivered again; delivery count rises |

**Validation.** [`QuoteCreatedEventReader`](QuotesApi/Messaging/QuoteCreatedEventReader.cs) runs
before any handler. It rejects a missing `MessageId`, a body that is not a JSON object (including
`null`), a `quoteId` that is missing or not positive, a blank or over-long `createdByUserId`, and a
missing `occurredAt`. Without this, `{}` would read as quote 0 and be treated as a deleted quote.

**Shutdown.** The processor stops taking messages and lets the current one finish. It is cancelled
only if the host's shutdown time limit expires.

## 5. Competing consumers and topic fan-out

| Pattern             | Where                              | Result                                |
| ------------------- | ---------------------------------- | ------------------------------------- |
| Fan-out             | Two subscriptions on one topic     | Each subscription gets its own copy   |
| Competing consumers | Two instances on one subscription  | Each message goes to one of them      |

Running a second instance of the API adds a competing consumer to both subscriptions. Service Bus
locks a message for one consumer at a time. The instances share one database, so the deduplication
covers both.

## 6. Idempotency

Service Bus delivers **at least once**, so a message can arrive again. Each handler records what it
has finished in `ProcessedMessages`, whose primary key is **`(SubscriptionName, MessageId)`**. Both
subscriptions receive the same `MessageId`, and each may process it once.

The shared check and save, from
[`ProcessedMessageStore.cs`](QuotesApi/Messaging/ProcessedMessageStore.cs):

```csharp
public static Task<bool> WasProcessedAsync(
    this QuotesDbContext db,
    string subscriptionName,
    string messageId,
    CancellationToken cancellationToken) =>
    db.ProcessedMessages.AnyAsync(
        p => p.SubscriptionName == subscriptionName && p.MessageId == messageId,
        cancellationToken);

public static async Task<bool> TrySaveAsProcessedAsync(
    this QuotesDbContext db,
    ProcessedMessage processed,
    CancellationToken cancellationToken)
{
    db.ProcessedMessages.Add(processed);

    try
    {
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
    catch (DbUpdateException)
    {
        db.ChangeTracker.Clear();

        // If the record is not there, the failure was something else and must not be hidden.
        if (!await db.WasProcessedAsync(
                processed.SubscriptionName, processed.MessageId, cancellationToken))
            throw;

        return false;
    }
}
```

**Audit** adds its entry and the processed record in one `SaveChanges`, which is one transaction
([`AuditHandler.cs`](QuotesApi/Messaging/AuditHandler.cs)):

```csharp
if (await db.WasProcessedAsync(SubscriptionName, messageId, cancellationToken))
{
    LogDuplicate(messageId);
    return;
}

var now = clock.UtcNow;
db.AuditEntries.Add(new AuditEntry
{
    QuoteId = quoteCreated.QuoteId,
    CreatedByUserId = quoteCreated.CreatedByUserId,
    MessageId = messageId,
    OccurredAt = quoteCreated.OccurredAt,
    RecordedAt = now
});

var saved = await db.TrySaveAsProcessedAsync(
    new ProcessedMessage
    {
        SubscriptionName = SubscriptionName,
        MessageId = messageId,
        ProcessedAt = now
    },
    cancellationToken);
```

**Notification** checks, sends, then records
([`NotificationHandler.cs`](QuotesApi/Messaging/NotificationHandler.cs)). Sending cannot join a
database transaction, so this is at-least-once. Recording first would avoid repeats but would lose
the notification if sending failed.

The tables are added by the `AddMessagingTables` migration, one for SQLite and one for SQL Server.
The live checks below used SQLite.

## 7. Poison message and dead-letter queue

The body `not-json` was sent to the topic with Service Bus Explorer. Every delivery fails
validation and is abandoned. After the third, Service Bus dead-letters the message.

| Observation                  | `notifications`                                        | `audit`                            |
| ---------------------------- | ------------------------------------------------------ | ---------------------------------- |
| Message ID                   | `6427c8d0a871465aadd68d2596972976`                     | `6427c8d0a871465aadd68d2596972976` |
| Body                         | `not-json`                                             | `not-json`                         |
| Delivery count               | 3                                                      | 3                                  |
| `DeadLetterReason`           | `MaxDeliveryCountExceeded`                             | `MaxDeliveryCountExceeded`         |
| `DeadLetterErrorDescription` | Message could not be consumed after 3 delivery attempts. | The same                         |
| Active / dead-letter count   | 0 / 1                                                  | 0 / 1                              |

![Both subscriptions with 0 active and 1 dead-lettered message](evidence/subscription-counts.png)

![The poison message in the notifications dead-letter queue](evidence/notifications-dlq.png)

![The poison message in the audit dead-letter queue](evidence/audit-dlq.png)

## 8. Live Azure verification

These checks ran against the real namespace.

### Publishing and fan-out

Before the consumers existed, two quotes were created. Both subscriptions held two messages each.

### Test A: the waiting messages

| Table               | Result                                    |
| ------------------- | ----------------------------------------- |
| `ProcessedMessages` | 4 records: quotes 1 and 2, per subscription |
| `AuditEntries`      | 2 records                                 |

### Test B: competing consumers

Two API instances ran at the same time against the same database.

| Instance | Process ID | Example processed on `notifications` |
| -------- | ---------- | ------------------------------------ |
| A        | 19556      | `quote-created-11`                   |
| B        | 16176      | `quote-created-12`                   |

Afterwards there were 24 `ProcessedMessages` and 12 `AuditEntries`, with no repeated
subscription and message pair. No screenshot of the two instances' logs was kept.

### Recovery after the poison message

A valid quote was then created: `201 Created`, ID 13. Both subscriptions processed
`quote-created-13`, and `AuditEntries` reached 13.

![The POST returning 201 Created with quote ID 13](evidence/recovery-post.png)

![ProcessedMessages with 26 rows, including quote-created-13 for both subscriptions](evidence/recovery-database.png)

### Duplicate delivery

A second message with Message ID `quote-created-13` and a valid body was sent with Service Bus
Explorer.

| Check                          | Result                           |
| ------------------------------ | -------------------------------- |
| `AuditHandler` log             | `Duplicate skipped on audit`     |
| `NotificationHandler` log      | `Duplicate skipped on notifications` |
| `ProcessedMessages`            | Stayed at 26                     |
| `AuditEntries`                 | Stayed at 13                     |
| Second notification            | None                             |

The log screenshot shows the `notifications` side; the audit log line was observed during the test
but is not captured in an image. The database screenshot shows both row counts.

![The notifications handler skipping the duplicate quote-created-13](evidence/-notification.png)

![Database output with 26 ProcessedMessages and 13 AuditEntries](evidence/duplicate-databse.png)

## 9. Automated tests

**77 passed, 0 failed, 0 skipped.**

```powershell
dotnet test QuotesApi.Tests
```

These tests **do not use Azure**. They use fake Service Bus clients and temporary SQLite files, so
they show how the code behaves, not how the Service Bus service behaves. That is what Section 8
covers. They test:

- the published message and its `MessageId`, and the endpoint when publishing fails;
- the database key, the atomic audit save and duplicate handling in both handlers;
- validation, completing and abandoning, and starting and stopping the workers;
- the existing Quotes API behaviour.

## 10. Known limitations

- **Retries are immediate.** An abandoned message is available again at once, so a short temporary
  failure can use all 3 deliveries and dead-letter a good message.
- **Notification processing is at-least-once, not exactly-once.** Two consumers handling copies of
  one message at the same moment can both send.
- **A crash can duplicate a notification.** If the app stops after sending but before recording the
  `ProcessedMessage`, the next delivery sends again.
- **There is no transactional outbox.** If publishing fails after the quote is saved, the event is
  lost. The API logs an error and still returns `201`. A publish that timed out may still arrive.
- **The notification sender is a simulation.** It waits and writes a log line; no email is sent.

Also not covered: nothing reprocesses or clears dead-lettered messages, `ProcessedMessages` is
never pruned, and lock expiry and crash redelivery were not tested live.

## 11. Running it

See [README.md](README.md).
