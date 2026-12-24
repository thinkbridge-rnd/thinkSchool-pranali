# Quote Create Form (Day 15, Piece 1): HttpClient and

## Screenshot Evidence

1. [Lazy Loading Chunk – Network Tab](../SCREENSHOTS/Chunk_gets_created_lazy_loading.png)
2. [Quote Detail Page](../SCREENSHOTS/Quote_detail.png)
3. [Quote Creation and Pagination](<../SCREENSHOTS/Quote-creation and pagination.png>)
4. [Server Error Handling](../SCREENSHOTS/Server-error.png)

functional interceptors

The Day 14 Piece 2 app (Signal Forms create form) with HttpClient configured for the Quotes API through
two functional interceptors, typed API errors, and friendly messages for 4xx responses.

Everything the user sees (sign-in, create, list, detail) works as before. What changed is how requests
are sent and how failures are described.

| Scenario                                       | Screenshot                                                                                |
| ---------------------------------------------- | ----------------------------------------------------------------------------------------- |
| Authentication interceptor — Bearer token      | [View Screenshot](../SCREENSHOTS/after-login-accessing-quote-bearer-token-generating.png) |
| Successful GET request after login             | [View Screenshot](../SCREENSHOTS/Get-200-after-login.png)                                 |
| Successful quote creation                      | [View Screenshot](../SCREENSHOTS/successful-quote-creation.png)                           |
| Backend unavailable — error handling and retry | [View Screenshot](../SCREENSHOTS/backend-server-error.png)                                |
| Actual API 400 — validation error displayed    | [View Screenshot](../SCREENSHOTS/4XX-error-caught1.png)                                   |

## API contract

Base URL: `http://localhost:5183`. Verified against `Day13/piece1/QuotesApi` source, and pinned by
`src/app/services/quote-api.contract.spec.ts` (Stage 1). Response bodies in the Stage 1 tests were written
from the source, not captured from a live run.

| Request                                      | Auth                                                              | Success                                                                    | Failure bodies used by the client                                                                                                                |
| -------------------------------------------- | ----------------------------------------------------------------- | -------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------ |
| `GET /api/quotes?page=N&size=N` (size 1–100) | none sent by the UI; the interceptor adds a token when one exists | 200, bare JSON array of `{ id, author, text, createdByUserId, createdAt }` | 400 `ValidationProblemDetails` for page < 1 or size outside 1–100, with `errors.pagination`                                                      |
| `GET /api/quotes/{id}`                       | as above                                                          | 200, one quote                                                             | 404 with an empty body (no `ProblemDetails`); the client maps it to "not found"                                                                  |
| `POST /api/quotes`                           | Bearer access token (set by `AuthService.authorized`)             | 201, the created quote                                                     | 400 `ValidationProblemDetails` with `errors.author` / `errors.text`; 401, 403 with empty bodies; 500 `ProblemDetails` from `ExceptionMiddleware` |

Field names are camelCase, as ASP.NET Core serializes them. `createdByUserId` is `null` for quotes
created before ownership was tracked.

## Architecture

```
app.config.ts
  provideHttpClient(withInterceptors([authInterceptor, retryInterceptor]))

HTTP call
  -> authInterceptor   adds "Authorization: Bearer <token>" to Quotes API requests when signed in
  -> retryInterceptor  retries GET only, with exponential backoff, for transient failures
  -> backend

QuoteService
  getQuotesPage / getQuote / createQuote
  -> HttpErrorResponse is converted to ApiError (services/api-error.ts)

Components
  show the list, the detail or the create form; a 4xx shows the API's message
```

### Responsibilities

| Piece             | File                                           | Responsibility                                                                                                                                                                            |
| ----------------- | ---------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Auth interceptor  | `src/app/interceptors/auth.interceptor.ts`     | Reads `AuthService.accessToken()`. Adds the header to requests under `QUOTES_API_URL`, unless the request already has an `Authorization` header or no one is signed in. Does not refresh. |
| Retry interceptor | `src/app/interceptors/retry.interceptor.ts`    | Retries only `GET`. At most 2 retries (3 requests). Waits 300 ms, then 600 ms. Retries status 0, 408, 429 and 5xx. Never retries other 4xx.                                               |
| Typed error       | `src/app/services/api-error.ts`                | `ApiError` (status, title, field errors, original response), `toApiError`, `mapApiErrors`, `clientErrorMessage`.                                                                          |
| Token refresh     | `src/app/services/auth.service.ts` (unchanged) | Single 401 refresh and one retry, only in `authorized()`, which `createQuote` uses.                                                                                                       |
| Quote calls       | `src/app/services/quote.service.ts`            | Calls the API and passes failures on as `ApiError`. A 404 on detail becomes `null`.                                                                                                       |

### Why the token is attached in two places

`createQuote` already sets `Authorization` through `AuthService.authorized`, because the 401 refresh has to
run with the header it sent. The auth interceptor skips any request that already has the header, so the
token is never added twice. Only the read requests (list and detail) rely on the interceptor.

### Retry rules

- Only `GET` is retried. `POST` is never retried, because a retry after a lost response could create the
  same quote twice.
- Permanent 4xx responses (400, 401, 403, 404) are not retried, because the same request will fail again.
- Attempts are bounded: 3 in total.
- Backoff: `300 ms * 2^(retry − 1)`, so 300 ms and then 600 ms.

## Error handling

`QuoteService` passes every HTTP failure on as an `ApiError`:

- `status`: the HTTP status (0 for a network failure).
- `title`: the ProblemDetails `title`, or `''` when the body has none.
- `fieldErrors`: the ValidationProblemDetails `errors`, or `{}`.
- `response`: the original `HttpErrorResponse`.

Messages for the user:

| Situation                             | Message                                                                                                                                                                                                     |
| ------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 4xx with a field message from the API | The API's first field message (for example, "Page must be positive and size must be between 1 and 100.")                                                                                                    |
| 4xx without a field message           | 401 "Your session has expired. Sign in again."; 403 "You are not allowed to do this."; 404 "This item could not be found."; other 4xx "The request could not be completed. Check the values and try again." |
| Network failure or 5xx                | The existing wording: "Could not load quotes. Check that the API is running on port 5183." (list) or "Could not load this quote. Check that the API is running on port 5183." (detail)                      |
| Create form, 400                      | "The server rejected this quote." followed by the API's first field message when there is one                                                                                                               |
| Create form, 401 / 403 / other        | Unchanged from Day 14                                                                                                                                                                                       |

Sign-in is unchanged: `AuthService.login` still passes the raw `HttpErrorResponse`, and `SignInComponent`
checks for 401 as before.

## UI states

| State   | List                                                          | Detail                                                        |
| ------- | ------------------------------------------------------------- | ------------------------------------------------------------- |
| Loading | "Loading quotes…" (`role="status"`)                           | "Loading quote…"                                              |
| Empty   | "No quotes are available yet." (or "No quotes on this page.") | "Select a quote in the list…" (before selection)              |
| Error   | `role="alert"` with the message and "Try again"               | `<p class="message error">` with the message (no live region) |
| 4xx     | The API's message, in the same alert                          | The API's message, in the same `.message.error` paragraph     |

## Running

```
npm install
npm start        # http://localhost:4200
npm test         # Vitest, via ng test
npm run build    # production build
```

The Quotes API must run on `http://localhost:5183` with the CORS policy that allows `http://localhost:4200`.
With the `Authorization` header on read requests, the browser sends a preflight `OPTIONS` for each of them.
The API's CORS policy already allows the `Authorization` header and the `GET` and `POST` methods.

## Key files

- `src/app/app.config.ts`: HttpClient and the interceptor order.
- `src/app/interceptors/`: `auth.interceptor.ts`, `retry.interceptor.ts` and their specs.
- `src/app/services/api-error.ts`: typed error and message helpers (spec: `api-error.spec.ts`).
- `src/app/services/quote.service.ts`: calls the API and maps errors.
- `src/app/services/quote-api.contract.spec.ts`: Stage 1 contract tests.
- `src/app/quotes-list/`, `src/app/quote-detail/`: friendly 4xx messages.
- `src/app/create-quote-form/`: create form with the 400 field message.

## What breaks if the API contract changes

- **Field names in the list or detail body** (`id`, `author`, `text`, `createdByUserId`, `createdAt`): the
  Stage 1 test "returns a bare JSON array of quotes with the documented fields" fails, and the list and detail
  show empty or wrong fields.
- **Pagination error key or shape** (`errors.pagination`, a map of string arrays): `ApiError.fieldErrors`
  is empty, so the 4xx message falls back to the generic text. The Stage 1 contract tests fail.
- **Error body that is not ProblemDetails** (for example a plain string): `ApiError.title` is `''` and
  `fieldErrors` is `{}`. The app still shows a message, but a 4xx shows the generic 4xx text.
- **Route or query parameter names** (`page`, `size`): the list calls fail with 400 or 404.
- **Retry policy against a changed API**: a 5xx that the API starts returning for a permanent error is retried
  twice, so the user waits about 900 ms longer before the error shows.
- **Auth header on read requests**: if the API starts requiring auth on `GET /api/quotes`, the list and detail
  will work only while signed in, and an expired token is not refreshed for reads (see the note below).

## Known limits

- Reads (list and detail) do not refresh the token. The API does not require auth on these routes, so this
  was not needed. If the API adds auth to them, a 401 on a read will show the error, not refresh and retry.
- The Day 14 screenshots were removed from this README. They are Day 14 evidence and are not in this project.
- Verification for this stage has not been run in this project yet. See `VERIFICATION.md`.
