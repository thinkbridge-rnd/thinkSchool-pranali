# Day 18, Piece 1: Background Jobs

The Day 17 Quotes API (.NET 10) with one background job. After a quote is created, a
notification is sent **off the request thread**, so `POST /api/quotes` does not wait for it.

Sending is simulated: a 500 ms delay and a log line. No external service is called.

## How it works

```
POST /api/quotes -> save quote -> TryEnqueue(quote ID) -> 201 Created
                                        |
                            bounded Channel<T> (100)
                                        |
          QuoteNotificationWorker: new DI scope -> load quote -> send notification
```

- **Worker:** `QuoteNotificationWorker`, a `BackgroundService` that runs one job at a time.
- **Queue:** an in-memory `Channel<T>` that holds up to 100 jobs.
- **Full queue:** the quote is still saved and the API returns `201`; a warning is logged.
- **Failures:** a failed job is logged, and the next job runs.
- **Shutdown:** queued jobs are finished within the host's time limit (30 seconds by default).

## Project layout

| Path                         | Contents                               |
| ---------------------------- | -------------------------------------- |
| `QuotesApi/`                 | The API                                |
| `QuotesApi/BackgroundJobs/`  | Job, queue, sender and worker          |
| `QuotesApi.Tests/`           | 35 xUnit tests                         |
| [`EXERCISE.md`](EXERCISE.md) | Design explanation and verification    |

## Run the API

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). Run these in PowerShell from
`Day18/piece1/QuotesApi`.

Set the user secrets once. Choose your own values.

```powershell
dotnet user-secrets set "Jwt:SigningKey" "<random text, at least 32 characters>"
dotnet user-secrets set "Seed:Email" "you@example.com"
dotnet user-secrets set "Seed:Password" "<a password>"
```

Start the API. It listens on `http://localhost:5183`.

```powershell
dotnet run --launch-profile http
```

## Try the background job

In a second PowerShell window, sign in and create a quote:

```powershell
$base = "http://localhost:5183"

$login = @{ email = "you@example.com"; password = "<a password>" } | ConvertTo-Json
$token = (Invoke-RestMethod "$base/api/auth/login" -Method Post -ContentType "application/json" -Body $login).access_token

$quote = @{ author = "Ada"; text = "Hello there" } | ConvertTo-Json
Invoke-RestMethod "$base/api/quotes" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $token" } -Body $quote
```

The quote is returned at once. About half a second later, the API window logs
`Notification sent for quote <id>`.

To see graceful shutdown, create many quotes quickly, then press Ctrl+C in the API window. The
worker finishes the queued jobs before the process exits.

## Run the tests

From `Day18/piece1`:

```powershell
dotnet test QuotesApi.Tests
```

| Group                                          | Tests |
| ---------------------------------------------- | ----- |
| Background worker, queue and non-blocking POST | 7     |
| API regression (adapted from Day 12 Piece 2)   | 20    |
| API and background job integration, recovery   | 8     |
| **Total**                                      | **35** |

The tests need no Docker or user secrets. Each test host uses its own temporary SQLite file.

## Limitations

- Waiting jobs are **lost** if the process crashes or is killed.
- Refused and failed jobs are not retried.
- Each app instance has its own queue.

If notifications must not be lost, use durable storage such as an outbox table, a message broker
or Hangfire. The full list is in [`EXERCISE.md`](EXERCISE.md#10-known-limitations).
