# Day 19, Piece 1: Azure Service Bus Topics

A .NET 10 Quotes API using an Azure Service Bus topic. Creating a quote publishes an event, and
two subscriptions consume it: one for notifications and one for an audit log.

**Full write-up, code and evidence: [EXERCISE.md](EXERCISE.md).**

## How it works

```
POST /api/quotes -> validate -> save quote -> publish QuoteCreated -> 201 Created
                                                      |
                                           topic: quote-events
                                        /                        \
                          sub: notifications                  sub: audit
                     NotificationSubscriptionWorker     AuditSubscriptionWorker
                            NotificationHandler               AuditHandler
```

| Behaviour           | Detail                                                             |
| ------------------- | ------------------------------------------------------------------ |
| `MessageId`         | `quote-created-{quoteId}`                                          |
| Settlement          | Complete on success; abandon on failure or an invalid message      |
| Idempotency         | `ProcessedMessages`, keyed on `(SubscriptionName, MessageId)`      |
| Poison messages     | Dead-lettered by Service Bus after 3 deliveries                    |
| Competing consumers | Run a second instance against the same database                    |
| Delivery            | At-least-once; there is no outbox for publishing                   |

## Run the API

You need the .NET 10 SDK, the Azure CLI, and both the **Azure Service Bus Data Sender** and
**Data Receiver** roles on the namespace. Sign in with `az login`, to the tenant that owns it. The
namespace and topic are set in `QuotesApi/appsettings.json`.

> Run it from the `QuotesApi` folder. The database path is relative: started elsewhere, the app
> would use a new, empty `quotes.db`, and complete messages for quotes it cannot find.

From `Day19/piece1/QuotesApi`, set the user secrets once, then start the API:

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<random text, at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "<a password>"
dotnet run --launch-profile http
```

The new tables are created when the API starts.

In a second PowerShell window, sign in and create a quote:

```powershell
$base = "http://localhost:5183"

$login = @{ email = "you@example.com"; password = "<a password>" } | ConvertTo-Json
$token = (Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType "application/json" -Body $login).access_token

$quote = @{ author = "Ada"; text = "Hello there" } | ConvertTo-Json
Invoke-RestMethod "$base/api/quotes" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $token" } -Body $quote
```

The API window should log that the event was published, then that each subscription completed it.

**Second instance** (competing consumers), after the first has started:

```powershell
dotnet run --no-build --launch-profile http -- --urls http://localhost:5184
```

**See what the handlers stored**, from `Day19/piece1`:

```powershell
dotnet run tools/ShowMessagingTables.cs
```

## Run the tests

From `Day19/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

The tests need no Azure, Docker or user secrets.
