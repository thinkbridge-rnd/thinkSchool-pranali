# Day 15 Piece 1: HttpClient and interceptors: verification notes

Project: `Day15/piece1/httpclient-interceptors`. Backend: `Day13/piece1/QuotesApi` (not changed).

## Screenshots

The following screenshots demonstrate the application's HTTP behaviour and verification results.

| Scenario                                       | Screenshot                                                                                |
| ---------------------------------------------- | ----------------------------------------------------------------------------------------- |
| Authentication interceptor — Bearer token      | [View Screenshot](../SCREENSHOTS/after-login-accessing-quote-bearer-token-generating.png) |
| Successful GET request after login             | [View Screenshot](../SCREENSHOTS/Get-200-after-login.png)                                 |
| Successful quote creation                      | [View Screenshot](../SCREENSHOTS/successful-quote-creation.png)                           |
| Backend unavailable — error handling and retry | [View Screenshot](../SCREENSHOTS/backend-server-error.png)                                |
| Actual API 400 — validation error displayed    | [View Screenshot](../SCREENSHOTS/4XX-error-caught1.png)                                   |

## Commands

```
npm test         # unit tests (Vitest)
npm run build    # production build
npm start        # then check the manual steps below against the running API on port 5183
```

## What was changed

| File                                                       | Change                                                                                                                         |
| ---------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------ |
| `src/app/app.config.ts`                                    | `provideHttpClient(withInterceptors([authInterceptor, retryInterceptor]))`                                                     |
| `src/app/interceptors/auth.interceptor.ts` (new)           | Adds the access token to Quotes API requests                                                                                   |
| `src/app/interceptors/retry.interceptor.ts` (new)          | Retries GET with backoff (300 ms, 600 ms; 3 requests in total)                                                                 |
| `src/app/services/api-error.ts` (new)                      | `ApiError`, `toApiError`, `mapApiErrors`, `firstFieldMessage`, `clientErrorMessage`                                            |
| `src/app/services/quote.service.ts`                        | Exports `QUOTES_API_URL`;Maps API failures to ApiError; getQuote() preserves the special 404-to-null behaviour.                |
| `src/app/quotes-list/quotes-list.component.{ts,html}`      | Shows the 4xx message; other errors keep the existing text                                                                     |
| `src/app/quote-detail/quote-detail.component.{ts,html}`    | Error state carries a message; 4xx shows the API's message                                                                     |
| `src/app/create-quote-form/create-quote-form.component.ts` | Reads `ApiError`; a 400 adds the first field message from the API                                                              |
| `src/app/services/quote-api.contract.spec.ts`              | Two assertions now read the mapped error: `error.response.error` and `error.fieldErrors`. The characterized body is unchanged. |
| `src/app/interceptors/auth.interceptor.spec.ts` (new)      | Tests for header attachment                                                                                                    |
| `src/app/interceptors/retry.interceptor.spec.ts` (new)     | Tests for retry, backoff and POST                                                                                              |
| `src/app/services/api-error.spec.ts` (new)                 | Tests for ProblemDetails and ValidationProblemDetails mapping and friendly messages                                            |
| `src/app/quotes-list/quotes-list.component.spec.ts`        | One test added: a 4xx shows the API message                                                                                    |
| `src/app/quote-detail/quote-detail.component.spec.ts`      | One test added: a 4xx shows the API message                                                                                    |
| `README.md`                                                | Rewritten for this project                                                                                                     |
| `VERIFICATION.md` (new)                                    | This file                                                                                                                      |

Unchanged: `AuthService`, models, sign-in, header, App, and the create form's validation and reset logic.

## Automated tests: what each one checks

| Requirement                                                       | Test file                                | Test                                                                        |
| ----------------------------------------------------------------- | ---------------------------------------- | --------------------------------------------------------------------------- |
| Authentication header attached to a Quotes API GET when signed in | `interceptors/auth.interceptor.spec.ts`  | "adds the Bearer access token to a Quotes API GET when signed in"           |
| No header when signed out                                         | same                                     | "sends a Quotes API GET without an Authorization header when signed out"    |
| Auth endpoints get no token                                       | same                                     | "does not add a token to an auth request, even when signed in"              |
| No duplicate header                                               | same                                     | "keeps an Authorization header that the caller already set…"                |
| GET retried after 5xx                                             | `interceptors/retry.interceptor.spec.ts` | "retries a GET after a 500 and returns the later success"                   |
| Exponential backoff 300 ms, 600 ms; bounded at 3 requests         | same                                     | "waits 300 ms and then 600 ms between attempts, and stops after 3 requests" |
| Network failure (status 0) retried                                | same                                     | "retries a GET that gets no response (status 0)"                            |
| Permanent 4xx not retried                                         | same                                     | "does not retry a permanent 4xx response (400 or 404)" (uses 400)           |
| POST never retried                                                | same                                     | "never retries a POST, even after a 500"                                    |
| ValidationProblemDetails mapped, field messages kept              | `services/api-error.spec.ts`             | "maps a ValidationProblemDetails body and keeps the field messages"         |
| ProblemDetails (500) mapped                                       | same                                     | "maps a ProblemDetails body (500) with no field errors"                     |
| Non-JSON body mapped safely                                       | same                                     | "maps a body that is not a ProblemDetails object…"                          |
| Non-HTTP errors unchanged                                         | same                                     | "passes a non-HTTP error through unchanged"                                 |
| Friendly 4xx message                                              | same                                     | `clientErrorMessage` tests                                                  |
| Friendly 4xx shown in the list                                    | `quotes-list.component.spec.ts`          | "shows the API validation message for a 4xx response…"                      |
| Friendly 4xx shown in the detail view                             | `quote-detail.component.spec.ts`         | "shows a friendly message for a 4xx response that is not 404"               |
| API contract (list fields, pagination 400)                        | `services/quote-api.contract.spec.ts`    | Stage 1 tests, updated to the mapped error                                  |

The existing loading, empty, error and 404 tests in the list, detail and create-form specs are unchanged,
and they cover the states listed in the README. Those specs do not register the interceptors, so they test
the components without the interceptor chain. The interceptor specs test the chain with a mocked backend.

## Manual checks (owner)

Run the Quotes API and `npm start`, then check:

1. Sign in. The list and detail load with a token (check the request headers in DevTools).
2. Sign out. The list and detail still load.
3. Create a quote while signed in. It appears in the list as "Just added".
4. Stop the API and load the list. The message reads "Could not load quotes. Check that the API is running on port 5183." The request is retried twice (three requests in total) before the error shows.
5. Select a quote in the list. The detail panel shows its text, author, ID, date and creator.
6. Trigger an actual API 4xx response by temporarily changing the initial list
   request to page=0. Refresh the Angular application.
7. Empty-state handling — inspected the existing implementation and tests.

   - HTTP 200 with an empty array displays "No quotes are available yet."
   - Empty results are distinguished from API errors.
   - Loading and error states remain separate.
   - Existing automated tests cover empty results on the first page
     and an empty later page.
   - Result: PASS. No code changes required.

   - Request URL: `http://localhost:5183/api/quotes?page=0&size=11`
   - HTTP status: 400
   - UI displays: "Page must be positive and size must be between 1 and 100."
   - Result: PASS. Verified against the running API using DevTools Network.
     | Check                                                                            | Result                                                       |
     | -------------------------------------------------------------------------------- | ------------------------------------------------------------ |
     | `npm test`                                                                       | PASS — 109 tests, 12 files                                   |
     | `npm run build`                                                                  | PASS                                                         |
     | Manual 1 — Authentication interceptor attaches Bearer token to GET               | PASS                                                         |
     | Manual 2 — Public GET works after logout                                         | PASS                                                         |
     | Manual 3 — Quote creation and display in Recent quotes                           | PASS                                                         |
     | Manual 4 — GET retries twice and displays friendly error when API is unavailable | PASS                                                         |
     | Manual 5 — Quote detail loads correctly                                          | PASS                                                         |
     | Manual 6 — Actual API 400 displayed as friendly message                          | PASS                                                         |
     | Manual 7 — Backend recovery after restart                                        | PASS                                                         |
     | Empty-state handling                                                             | PASS — existing implementation and automated tests inspected |

## What would break if the API contract changed

See the README section "What breaks if the API contract changes". The Stage 1 contract tests are the first
signal: they fail if the list fields, the pagination 400 key, or the response shape change.

## Limits

- Read requests carry a token but do not refresh it. The API does not require auth on the list and detail routes.
- The retry interceptor waits with real timers in the app. The tests use fake timers.
