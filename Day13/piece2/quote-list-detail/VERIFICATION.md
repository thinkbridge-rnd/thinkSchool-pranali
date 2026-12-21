# Verification: Quote List and Detail (Day 13, Piece 2)

This document records what was checked, how, and what was not checked. Each item is marked with its source:

- **User-confirmed:** the project owner reported this result from their own run.
- **Automated:** a unit test in the repository. The tests were written by the agent. Their results were reported by the project owner.
- **Not verified:** no evidence has been recorded.

## 1. Manual browser verification

Setup: the Piece 1 API running on `http://localhost:5183`, and the Angular dev server on `http://localhost:4200`.

| Scenario                                                      | Result         | Source         |
| ------------------------------------------------------------- | -------------- | -------------- |
| List loading state appears while the list is requested        | Confirmed      | User-confirmed |
| Selecting a quote updates the selection                       | Confirmed      | User-confirmed |
| List error handling (API unavailable) shows the error message | Confirmed      | User-confirmed |
| Detail error handling shows the detail error message          | Confirmed      | User-confirmed |
| Detail success shows the quote's full details in the browser  | Confirmed      | User-confirmed |
| Detail not-found (404) message in the browser                 | Not recorded   | Not verified   |
| Empty list message in the browser Confirmed                   | User-confirmed |

The detail success, 404, empty-list and race-condition cases are covered by unit tests (section 2). They have not been recorded as browser checks.

## 2. Unit tests

Command: `npm test`

Result: **20 of 20 tests passed** (user-confirmed).

| File                             | Tests                                 |
| -------------------------------- | ------------------------------------- |
| `quote.service.spec.ts`          | 6                                     |
| `quotes-list.component.spec.ts`  | 6                                     |
| `quote-detail.component.spec.ts` | 7 (including the race-condition test) |
| `app.spec.ts`                    | 1                                     |
| **Total**                        | **20**                                |

The tests use `HttpTestingController`, so they make no real network calls.

## 3. Production build

Command: `npm run build`

Result: **passed** (user-confirmed). The build failed earlier in development. See section 5.

## 4. Race-condition test

**Test:** "cancels the request for Quote 1 when Quote 2 is selected, and shows only Quote 2" (`quote-detail.component.spec.ts`).

**What it does:**

1. Selects Quote 1 and captures its pending request.
2. Selects Quote 2 before Quote 1 responds.
3. Checks that Quote 1's request was cancelled.
4. Responds to Quote 2's request and checks that Quote 2 is shown and Quote 1 is not.

**What it proves:** when a newer selection arrives while an earlier request is pending, the earlier request is cancelled. The displayed state comes only from the newer request. This is the `switchMap()` behaviour in `quote-detail.component.ts`.

**What it does not prove:**

- That a real browser or network stack aborts the request. The test harness marks it as cancelled. No network traffic is involved.
- That a late response from Quote 1 would be ignored if it were delivered anyway. A cancelled request cannot be answered in this harness, so that case is not tested.
- Real timing, latency or server ordering.
- Browser behaviour for the same race. It is not recorded as a browser check (section 1).

## 5. Build errors during development (fixed)

The first version of the detail component failed the production build with three TypeScript errors:

1. `toSignal()` initial-value type did not match any overload.
2. The state value could be `undefined` in the template.
3. The `quote` property was not visible in the success branch of the template.

These were compile errors in the code the agent wrote in Phase 3. The fix was to type the observable and the initial value explicitly, and to use an `@if` check for the success state. The build passed after the fix (section 3). No runtime behaviour was changed by the fix.

## 6. Not verified

- Behaviour with an empty API database (the empty message is covered by a unit test only).
- The detail page with more than 100 quotes.
- Runtime format of `createdAt` beyond the string shown in the detail page.
- Accessibility beyond the `aria-pressed` attribute on the list cards.
- Any API error other than HTTP 404, 500 and an unavailable API.
