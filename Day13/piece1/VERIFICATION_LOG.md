# Day 13 Task 1: Verification Log

## Project Overview

- **Application:** Angular 21 Quote Explorer, `Day13/piece1/quote-explorer`.
- **Backend:** ASP.NET Core 10 Quotes API, `Day13/piece1/QuotesApi`, a copy of the Week 1 API.
- **Scope:** Day 13 Task 1 only. The application uses standalone components, Angular Signals (`signal`, `computed`, `effect`), `inject()`, zoneless change detection and `HttpClient`.
- **Data source:** `GET http://localhost:5183/api/quotes?page=1&size=100`.

Verification types used below:
- **Automated:** results from the build or the unit-test run.
- **Manual browser:** steps performed by hand in the browser against the running API.
- **Code-level:** conclusions from reading the source. These are not runtime results.

## Verified Results

| # | Check | Type | Evidence | Status |
|---|---|---|---|---|
| 1 | Angular production build | Automated | Build completed successfully | Verified |
| 2 | Unit tests | Automated | 5/5 passed (1 test file, 3.04 s); see section "Unit Test Coverage" | Verified |
| 3 | API response | Manual browser | `GET http://localhost:5183/api/quotes?page=1&size=100` returned HTTP 200 with a JSON array | Verified |
| 4 | Real data in the UI | Manual browser | The page displayed quotes returned by the API | Verified |
| 5 | Author filtering | Manual browser | Selecting Oscar Wilde displayed two matching quotes | Verified |
| 6 | Matching count | Manual browser | The "Matching quotes" count updated with the filter | Verified |
| 7 | Selected author persistence | Manual browser | After a browser refresh, the selected author was still selected | Verified |
| 8 | Error state | Manual browser | With the API stopped, refreshing Angular displayed the error message | Verified |
| 9 | CORS for the browser request | Manual browser | The browser request from `http://localhost:4200` to the API succeeded | Verified |
| 10 | Frontend and backend contract | Code-level | Endpoint, DTO/model, the `Quote` interface, service URL and parameters were compared by reading the code | Verified (by reading the code) |

## Latest Verification Results

These results were obtained on 21 December 2026, after the saved-author correction in `loadQuotes()` (`app.ts`).

1. **Angular production build** (Automated)
   - Command: `npm run build`
   - Result: successful.
   - Initial bundle size: 138.77 kB.

2. **Angular unit tests** (Automated)
   - Command: `npm test`
   - Result: 5/5 tests passed, in one test file, in 4.37 seconds.

3. **Saved-author correction** (Manual browser)
   - Set the localStorage key `quoteExplorer.selectedAuthor` to `Unknown Author`.
   - Refreshed the Angular application.
   - Result: the invalid saved author was cleared. `localStorage.getItem('quoteExplorer.selectedAuthor')` returned `null`.
   - Scope: this checks one invalid saved value. It does not check a saved author that exists in the data after a refresh, which is covered by Verified Results row 7.

4. **Browser console CORS error from an unrelated extension** (Manual browser, excluded)
   - A CORS error involving `extension.flash.co/api/extension/pdp-detector` appeared in the browser console.
   - This request originated from the Flash browser extension, not from the Quotes API or the Quote Explorer.
   - It was excluded from Day 13 application verification. It is not an application defect and does not affect the results recorded in this log.

The loading state and a real empty API response have **not** been checked manually in the browser. They remain unverified, as listed under "Not yet verified".

## Unit Test Coverage

Earlier automated run: 1 test file, 5 tests, all passed, 3.04 seconds. This run was recorded before the saved-author correction. The later run after the correction is listed under "Latest Verification Results" (5/5 passed, 4.37 seconds).

| Test | What it does | Result |
|---|---|---|
| `should create the app` | Creates `App`, expects the GET request, flushes `[]` | Passed |
| `should render title` | Flushes `[]`, checks the `h1` text is `Quote Explorer` | Passed |
| `should show the empty-state message when the API returns no quotes` | Flushes `[]`, checks the `.message` element shows "No quotes are available yet." | Passed |
| `recalculates filteredQuotes when quotes change` | Flushes three quotes (two by Oscar Wilde, one by Mark Twain); checks three cards and a matching count of 3 | Passed |
| `recalculates filteredQuotes when selectedAuthor changes` | Flushes the same three quotes, selects Oscar Wilde in the dropdown; checks two cards and a matching count of 2 | Passed |

Setup notes:
- The tests use `HttpTestingController`, so no real HTTP calls are made during unit tests.
- `beforeEach` clears localStorage so a saved author does not carry over between tests.

## Angular Signals Verification

**Automated (unit tests):**
- Changing `quotes` from an empty array to three quotes updated `filteredQuotes`: three cards rendered and a matching count of 3.
- Changing `selectedAuthor` to Oscar Wilde updated `filteredQuotes`: two cards rendered and a matching count of 2.
- Scope: these tests verify `filteredQuotes` only.

**Manual browser:**
- Author filtering and the matching count were observed in the running application (see Verified Results, rows 5 and 6).
- The selected author was restored after a refresh (row 7).

**Code-level (by reading the source):**
- `filteredQuotes` reads both `selectedAuthor` and `quotes`.
- `authors` reads only `quotes`.
- The `effect()` reads only `selectedAuthor`, and its only side effect is the localStorage write.

**Not verified:** the `authors` computed signal is not tested separately.

## Backend API and CORS Verification

**Manual browser:**
- The API returned HTTP 200 with a JSON array for the requested URL (row 3).
- The browser request from `http://localhost:4200` succeeded with CORS enabled (row 9).

**Code-level (by reading `Program.cs` and the endpoint code):**
- A CORS policy named `AngularDev` allows origin `http://localhost:4200`, method `GET` only, and headers `Content-Type` and `Accept`.
- `app.UseCors("AngularDev")` runs first in the middleware pipeline, before the trace-ID middleware, the exception middleware, authentication and authorization. The intent is that CORS headers reach error responses too. This was not tested with an error response.
- `GET /api/quotes` requires no authentication.
- The endpoint validates `page >= 1` and `1 <= size <= 100`.

## Configuration Issue Encountered and Resolution

**Issue:** the API failed at startup with this error:

`Jwt:SigningKey must be at least 32 bytes (256 bits).`

**Cause:** the existing User Secrets stored the key as `Jwt:Key`, but the application reads `Jwt:SigningKey`, so no key was found.

**Temporary resolution:** the key was set as the environment variable `Jwt__SigningKey` in the current PowerShell session. The API started with it. The value is not in source control and must not be added to `appsettings.json`.

**Open items:**
- Decide the long-term key source: user-secrets or a documented environment variable for the team.
- Remove the session variable once the permanent approach is in place.
- The Day 13 API uses the same `UserSecretsId` as Day 7 (`6dfc078d-19fc-4d0c-8663-3ce3a106c937`). Changes to the user-secrets store, including renaming `Jwt:Key`, can also affect Day 7. Check Day 7 before making such a change.

## API Contract and Potential Breaking Changes

The frontend depends on this contract. If any part changes, the listed effect follows.

- **Endpoint and method:** `GET /api/quotes`. A change to the path or method causes the error state in the UI.
- **Query parameters:** `page` and `size` are required, with `size` at most 100. Renaming either one makes the request fail with HTTP 400, and the UI shows the error state. If the API's maximum `size` falls below 100, the current request with `size=100` fails with HTTP 400, and the UI shows the error state even though the endpoint still exists.
- **Response structure:** a bare JSON array. A paged envelope such as `{ items: [...], total: n }` would give `quotes()` an object. The frontend then calls `filter`, `map` and a `Set` spread on it, which throw a runtime error in `app.ts`. The cards would not render, and the UI would not show the real empty or error state.
- **Field names:** `id`, `author`, `text`, `createdByUserId`, `createdAt`. A rename (for example `text` to `content`) leaves the card text blank. Removing `id` breaks `track quote.id`.
- **Field types:** `id` as a number, `author` and `text` as strings, `createdByUserId` as string or null, `createdAt` as an ISO string. TypeScript does not check the response at runtime, so a type change (for example `id` becoming a string) compiles but can break tracking and filtering without an error.
- **CORS:** the API must keep allowing `http://localhost:4200`. If the Angular dev port changes, the browser blocks the request and the UI shows the error state.
- **Authentication:** `GET /api/quotes` is open. If it starts requiring a token, the request fails with 401, and the UI shows the error state.

## Known Limitations and Not Yet Verified

### Known limitations

**100-quote request limit.** The frontend requests `page=1&size=100` only. There is no pagination; this was the agreed trade-off (option B). Its effects:
- If the database holds more than 100 quotes, the list, the matching count and the author dropdown show only the first 100.
- The UI displays "Showing up to 100 quotes." when exactly 100 quotes are loaded. This means the request reached its page-size limit. It does not prove that more quotes exist, because a database holding exactly 100 quotes gives the same result.
- The author dropdown lists only the authors in the loaded quotes, so an author that appears only beyond the first 100 quotes is missing from it.

### Not yet verified

1. **Loading state:** the "Loading quotes…" message has not been seen in the browser or asserted in a test.
2. **Empty state in the browser:** the empty message is covered by a unit test only. It has not been observed with a real empty API response.
3. **`authors` computed signal:** not tested separately. Only `filteredQuotes` has unit-test coverage.
4. **Saved author missing from the data:** the component clears the saved selection when the saved author is not in the loaded quotes (`loadQuotes()` in `app.ts`). This was checked in the browser with one invalid value, `Unknown Author` (see "Latest Verification Results", item 3). Other missing-author values have not been checked.
5. **Dropdown completeness above 100 quotes:** not checked against a database holding more than 100 quotes.
6. **Runtime `createdAt` format:** the frontend types it as a string. The serialized format has not been recorded from a response.
7. **Other error variants:** a backend 500 response and a CORS-blocked request should both show the error state. Only the stopped-API case was observed.
8. **Other test files:** only one test file exists (`app.spec.ts`), with five tests. Any other Angular test files are not covered.
9. **Build warnings:** the build is recorded as successful; warnings were not captured.

## Mistake Identified and Corrected

**Mistake:** in `QuotesApi/Program.cs`, `app.UseCors("AngularDev")` was first placed after `ExceptionMiddleware`.

**Why it matters:** `ExceptionMiddleware` catches unhandled exceptions and writes a 500 `ProblemDetails` response. With CORS placed after it, a request that throws would be answered by the exception middleware without passing through the CORS middleware, so the 500 response would have no `Access-Control-Allow-Origin` header. The browser would then block the response and report a CORS failure, hiding the real server error. With CORS first, the CORS middleware wraps the exception middleware, so its headers are added to the 500 response as well.

**Correction:** `app.UseCors("AngularDev")` now runs first, before `TraceIdLogContextMiddleware` and `ExceptionMiddleware`. The current order is: CORS, trace-ID logging, exception handling, authentication, authorization.

**How it was identified:** during code review of the middleware pipeline. It was not found through a failed runtime test. The error-response case has not been reproduced, so the reasoning above is based on the code and is **not verified** at runtime.

## Final Verification Summary

**Implemented:** a standalone Angular 21 Quote Explorer with Signals, zoneless change detection, `HttpClient` through `inject()`, an author filter with a matching count, localStorage persistence of the selected author, and loading, empty, success and error states. The backend has a CORS policy for `http://localhost:4200`.

**Automated:** production build succeeded; 5/5 unit tests passed. Two of them verify that `filteredQuotes` recalculates when `quotes` or `selectedAuthor` changes. The latest build and test run, after the saved-author correction, also passed (see "Latest Verification Results").

**Manual browser:** the API returned HTTP 200 with a JSON array; real quotes appeared; author filtering worked; the matching count updated; the selected author persisted after a refresh; the error state appeared when the API was stopped; and the browser request succeeded with CORS enabled.

**Issue encountered:** the API failed at startup because the signing key was stored under the wrong name in User Secrets. A temporary session environment variable was used. The long-term key source is still open.

**Remaining:** the items in "Not yet verified" above, plus the 100-quote limit.
