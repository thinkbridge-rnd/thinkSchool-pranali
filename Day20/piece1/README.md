# Day 20, Piece 1: Transactional Outbox

A .NET 10 Quotes API that publishes events to an Azure Service Bus topic through a transactional
outbox. Creating a quote stores the event in the database, in the same transaction as the quote. A
background relay publishes it afterwards, and two subscriptions consume it: one for notifications
and one for an audit log.

## How it works

```
POST /api/quotes -> validate -> one transaction: Quotes + OutboxMessages -> 201 Created

OutboxRelayWorker (every 2 s)
  OutboxRelay: find pending -> publish -> mark sent
                                  |
                             topic: quote-events-day20
                           /                           \
             sub: notifications                      sub: audit
        NotificationSubscriptionWorker       AuditSubscriptionWorker
               NotificationHandler                  AuditHandler
```

The request never calls Service Bus. If Service Bus is unavailable, quotes are still created and
their events wait in the outbox until a later attempt succeeds.

## Transactional outbox

Saving a quote and publishing its event are two writes to two systems. Done one after the other, a
crash between them leaves a quote whose event is lost. Instead, `QuoteRepository.AddAsync` inserts
the quote and an `OutboxMessages` row in one database transaction: both are committed or neither.
The row holds the event as JSON and its `EventId`, a GUID created once.

## The relay

| Behaviour | Detail |
| --------- | ------ |
| Pending   | `SentAtUtc` is null; all pending rows are taken, oldest first |
| Success   | Sets `SentAtUtc`, only after the publish has succeeded |
| Failure   | Logs the error and leaves the row pending; the next pass, about 2 s later, tries again |
| Invalid row | Never published; logged on every pass and left pending |
| Shutdown  | Cancels the publish in progress; that row stays pending |

**Run one instance of the app.** Rows are not claimed, so two relays would both publish them.

## Crash recovery

A row stays pending until the publish has succeeded and `SentAtUtc` is saved. If the app stops
before that, the next run finds the row and publishes it with the same `EventId`.

## Delivery guarantee

Delivery is **at-least-once, not exactly-once**. An event is published again when the broker
accepted it but the app could not mark it sent: it crashed or shut down, the update failed, or the
send reported an error after the broker had taken the message. The repeat has the same `EventId`, which is the Service Bus
`MessageId`, so consumers recognise it.

| Failure point | What happens |
| ------------- | ------------ |
| Before the commit | No quote and no event |
| After the commit, before publishing | The row is pending and is published after a restart |
| After publishing, before marking sent | The row is still pending and is published again |

| Consumer | Effect of a repeat |
| -------- | ------------------ |
| Audit | None: the entry and the processed record are saved together |
| Notification | Normally none. It **can be sent twice** if the app stops between sending and recording, or if two consumers handle copies at the same moment |

Order is not guaranteed: a retried event can be published after a newer one.

[EXERCISE.md](EXERCISE.md) has the table, the relay, the tested crash scenario and the limitations.

## Consumers

| Behaviour           | Detail                                                        |
| ------------------- | ------------------------------------------------------------- |
| Settlement          | Complete on success; abandon on failure or an invalid message |
| Idempotency         | `ProcessedMessages`, keyed on `(SubscriptionName, MessageId)` |
| Poison messages     | Dead-lettered by Service Bus after the maximum delivery count |

## Run the API

You need the .NET 10 SDK, the Azure CLI, and both the **Azure Service Bus Data Sender** and
**Data Receiver** roles. Sign in with `az login`, to the tenant that owns the namespace. The
namespace and topic are set in `QuotesApi/appsettings.json`. The topic needs the subscriptions
`notifications` and `audit`; an event published to a topic without them is lost to those consumers.

> Run it from the `QuotesApi` folder. The database path is relative: started elsewhere, the app
> would use a new, empty `quotes.db`.

From `Day20/piece1/QuotesApi`, set the user secrets once, then start the API:

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<random text, at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "<a password>"
dotnet run --launch-profile http
```

The tables are created when the API starts.

In a second PowerShell window, sign in and create a quote:

```powershell
$base = "http://localhost:5183"

$login = @{ email = "you@example.com"; password = "<a password>" } | ConvertTo-Json
$token = (Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType "application/json" -Body $login).access_token

$quote = @{ author = "Ada"; text = "Hello there" } | ConvertTo-Json
Invoke-RestMethod "$base/api/quotes" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $token" } -Body $quote
```

Within a few seconds the API window logs that the event was published, then that each
subscription completed it.

**See the outbox and what the handlers stored**, from `Day20/piece1`:

```powershell
dotnet run tools/ShowMessagingTables.cs
```

## Run the tests

From `Day20/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

The tests need no Azure, Docker or user secrets. They use SQLite; the SQL Server migrations are not
exercised by them.

## Evidence Screenshots

### Outbox database

The seven-column `OutboxMessages` table, with the existing record kept and marked as sent.

![Seven-column outbox table and the messaging tables](SCREENSHOTS/db.png)

### Quote creation in Postman

`POST /api/quotes` returns `201 Created` for a new quote.

![Postman request returning 201 Created](SCREENSHOTS/quote-created.png)

### Updated database and processed messages

The new outbox row is marked as sent, both subscriptions have a `ProcessedMessages` record, and a second audit entry exists.

![Database after the new quote, with processed messages and audit entries](SCREENSHOTS/database-updated-after-quote-creation.png)

### Full test suite

The full suite: 99 passed, 0 failed.

![Full test suite with 99 tests passed](SCREENSHOTS/all-test-suit-pass.png)

### Crash recovery

Publishing succeeds, marking the row as sent fails, and the event is published again with the same `EventId`. The failure is simulated in the database; no process is killed.

![Crash recovery test passing](SCREENSHOTS/crash-recovery-test.png)

### Consumer idempotency

The audit and notification consumers skip a message they have already processed.

![Consumer idempotency tests passing](SCREENSHOTS/consumer-idempotency.png)
