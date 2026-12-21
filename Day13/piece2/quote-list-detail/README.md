![Quote List and Details](screenshots/Query_list_details.png)

![Quote Details](screenshots/Query%20with%20discription.png)

![API Error](screenshots/Api-error.png)# Quote List and Detail (Day 13, Piece 2)

An Angular 21 application that shows a list of quotes. Selecting a quote shows its full details. It uses the Quotes API built in Day 13, Piece 1. It does not use the Piece 1 Angular frontend.

## Purpose

This project practises three things:

- Building a small Angular app with standalone components, Signals and `inject()`.
- Handling a race condition when the user changes selection while a request is still running.
- Directing an AI coding agent and checking its output by reading, testing and running the code.

## Prerequisites

| Tool     | Version used in development | Notes                       |
| -------- | --------------------------- | --------------------------- |
| .NET SDK | 10                          | Needed to run the backend   |
| Node.js  | v24.23.0                    | Check with `node --version` |
| npm      | 11.x                        | Check with `npm --version`  |

## Setup and running

You need two terminals. Terminal 1 runs the backend. Terminal 2 runs the Angular app.

### Terminal 1: backend

The backend is the Piece 1 API. Follow Step 2 of [the Piece 1 README](../../piece1/README.md) to set the JWT signing key for this session. Then run:

```powershell
cd Day13\piece1\QuotesApi
dotnet run --launch-profile http
```

Wait until the API reports that it is listening on `http://localhost:5183`.

### Terminal 2: Angular app

```powershell
cd Day13\piece2\quote-list-detail
npm install
npm start
```

Open **http://localhost:4200**. The app must use port 4200, because the API only allows requests from that origin.

## Commands

| Purpose              | Command         |
| -------------------- | --------------- |
| Start the dev server | `npm start`     |
| Run unit tests       | `npm test`      |
| Production build     | `npm run build` |

## API contract

Base URL: `http://localhost:5183/api/quotes`

| Call   | Request                           | Success                            | Failure used by the app                                               |
| ------ | --------------------------------- | ---------------------------------- | --------------------------------------------------------------------- |
| List   | `GET /api/quotes?page=1&size=100` | `200`, a bare JSON array of quotes | Any error shows the list error message                                |
| Detail | `GET /api/quotes/{id}`            | `200`, one quote object            | `404` becomes "not found". Other errors show the detail error message |

A quote has these fields:

```typescript
interface Quote {
  id: number;
  author: string;
  text: string;
  createdByUserId: string | null;
  createdAt: string;
}
```

The API allows requests from `http://localhost:4200` only, using `GET`.

## Component responsibilities

- **`App`** (`src/app/app.ts`) is the page shell. It owns `selectedId`, the id of the quote the user has chosen. It passes that id to both child components.
- **`QuotesListComponent`** (`src/app/quotes-list/`) loads the list and shows the loading, error, empty and success states. A click on a card emits the quote's id. It also highlights the selected card.
- **`QuoteDetailComponent`** (`src/app/quote-detail/`) receives `selectedId` and loads that quote. It shows one of five states: no selection, loading, success, not found, or error.
- **`QuoteService`** (`src/app/services/`) is the only code that calls the API. `getQuote` maps a `404` to `null`. Other errors are passed on to the caller.

## How the code works

**Signals.** Component state is held in `signal()` values. The list holds `quotes` and `status`. The detail holds one `state` value. Templates read signals directly, so Angular updates the view when they change. The app is zoneless, so it does not rely on Zone.js to detect changes.

**`inject()`.** Components and the service get their dependencies with `inject()` instead of constructor parameters.

**Signal inputs and outputs.** `selectedId` is an `input()` on the list and the detail. The list reports clicks through an `output()` called `quoteSelected`. `App` connects the two.

**`switchMap()` and race conditions.** The detail component converts `selectedId` into an observable with `toObservable()`. Each new id goes through `switchMap()`. `switchMap()` unsubscribes from the previous request before starting the new one. Angular's HTTP client then cancels that request.Because the previous observable is unsubscribed, its result cannot update the component's state. Angular HttpClient also aborts the in-progress request when possible.

I chose `switchMap()` because only the latest selection should count. `mergeMap()` would let every response through, so an older response could arrive last. `concatMap()` would wait for older requests to finish before starting new ones, which makes the detail slower.

**Why not NgRx.** The state here is one selected id and one detail request. Two components use it. Signals and `inject()` cover that, so a global store was not added. See `AI_REFLECTION.md`.

## Testing

Run:

```powershell
npm test
```

The test runner is Vitest, through the Angular `unit-test` builder. There are four spec files, 20 tests in total:

| File                                                  | Tests | What is covered                                                                            |
| ----------------------------------------------------- | ----- | ------------------------------------------------------------------------------------------ |
| `src/app/services/quote.service.spec.ts`              | 6     | Success, 404 mapped to `null`, HTTP 500, network error                                     |
| `src/app/quotes-list/quotes-list.component.spec.ts`   | 6     | Loading, success, empty, error, click emits id, selected class and `aria-pressed`          |
| `src/app/quote-detail/quote-detail.component.spec.ts` | 7     | No selection (no request), loading, success, "Not recorded", 404, HTTP 500, race condition |
| `src/app/app.spec.ts`                                 | 1     | Load list, select a quote, detail shows it                                                 |

The tests use `HttpTestingController`, so they make no real HTTP calls. The race-condition test checks that the first request is cancelled. It does not prove more than that. See `VERIFICATION.md` for what it covers and what it does not.

## What breaks if the Week-1 API contract changes

The Week-1 API is the Piece 1 backend. These changes would break this app:

| Change in the API                                                           | Effect in this app                                                                  |
| --------------------------------------------------------------------------- | ----------------------------------------------------------------------------------- |
| The list route or its `page` / `size` parameters change                     | The list shows the error message                                                    |
| The list stops returning a bare array (for example, a paged envelope)       | The list receives an object instead of an array. Filtering and rendering would fail |
| The detail route changes, or it no longer returns `404` for a missing quote | Missing quotes show the error message, not "not found"                              |
| A field is renamed (for example `text` to `content`)                        | The cards or details show blank values, and the page shows no error                 |
| `id` changes type (for example to a string)                                 | Selection and highlighting stop matching, with no error shown                       |
| The API stops allowing `http://localhost:4200`                              | The browser blocks every request, and both components show their error messages     |
| The list or detail endpoint requires a login token                          | Requests fail with `401`, and the error messages appear                             |

TypeScript checks types at build time only. A changed response shape is not detected at runtime.

## Known limitations

- The app requests at most 100 quotes. It does not paginate.
- The API must run on `http://localhost:5183`, and the app must run on port 4200.
- The copied `dist/` and `.angular/` folders from Piece 1 are still in the project folder.
- Unit tests run in Vitest with `HttpTestingController`. The app was also checked in a browser (see `VERIFICATION.md`).
