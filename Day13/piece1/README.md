# Day 13 – Task 1: Angular 21 Quote Explorer

![Quote Explorer](quote-explorer/screenshots/landing_page.png)
![Quote Explorer](quote-explorer/screenshots/api_error.png)
![Quote Explorer](quote-explorer/screenshots/author_filter.png)
A small Angular 21 application that shows quotes from an ASP.NET Core 10 Quotes API. It lets the user filter quotes by author, see how many quotes match, and keeps the selected author after a page refresh.

The project is a learning exercise. It demonstrates standalone components, Angular Signals, zoneless change detection, `inject()`, modern template control flow and HTTP integration with an existing API.

---

## Project Overview

**What it does:** the Quote Explorer loads up to 100 quotes from `GET /api/quotes`, shows them as cards, and lets the user choose one author from a dropdown. The page shows the number of matching quotes and reports loading, empty and error states.

**Why it was built:** the brief asks for a Quote Explorer that consumes the existing Week 1 Quotes API, to demonstrate modern Angular features in a form that is easy to explain in an interview.

**Stack in one line:** Angular 21 (frontend) calling an ASP.NET Core 10 Minimal API (backend) over HTTP, with CORS enabled for the Angular dev server.

---

## Key Features

- **Standalone components:** no NgModules. The root component is `App`.
- **Angular Signals:** `signal()` for state, `computed()` for derived values, `effect()` for a side effect.
- **Zoneless change detection:** `provideZonelessChangeDetection()` in `app.config.ts`. Zone.js is not a dependency.
- **Dependency injection with `inject()`:** used in `App` and `QuoteService`.
- **Modern template control flow:** `@switch` for request state, `@if` for conditional content, `@for` with `track quote.id` for the cards.
- **API integration:** `HttpClient` through `QuoteService`, calling the real API.
- **Author filtering:** a dropdown with an "All Authors" option.
- **Matching quote count:** updates with the filter.
- **Loading, empty, success and error states:** each has its own message.
- **Selected-author persistence:** stored in `localStorage` through an `effect()`.

---

## Technology Stack

Versions below are the ones declared in the project files or installed in `node_modules`.

| Area               | Technology                              | Version / source                                                           |
| ------------------ | --------------------------------------- | -------------------------------------------------------------------------- |
| Frontend framework | Angular                                 | `@angular/core` 21.2.28 (installed); other `@angular/*` packages `^21.2.0` |
| Frontend build     | `@angular/build`                        | 21.2.34 (installed)                                                        |
| Frontend CLI       | `@angular/cli`                          | `^21.2.34`                                                                 |
| Language           | TypeScript                              | 5.9.3 (installed)                                                          |
| Reactive library   | RxJS                                    | `~7.8.0`                                                                   |
| Unit tests         | Vitest (via `@angular/build:unit-test`) | 4.1.12 (installed)                                                         |
| Formatting tool    | Prettier                                | `^3.8.1` (dev dependency)                                                  |
| Backend framework  | ASP.NET Core Minimal API                | .NET 10 (`net10.0`)                                                        |
| Backend data       | Entity Framework Core with SQLite       | `Microsoft.EntityFrameworkCore.Sqlite` 10.0.0                              |
| Backend auth       | JWT Bearer                              | `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.15                    |
| Backend logging    | Serilog                                 | `Serilog.AspNetCore` 10.0.0                                                |

---

## Project Structure

Paths are relative to the repository root, the folder that contains `Day13`.

```text
Day13/
└── piece1/
    ├── README.md                    This file
    ├── Ai_brief.md                  Task brief (documentation)
    ├── VERIFICATION_LOG.md          Verification record (documentation)
    ├── QuotesApi/                   ASP.NET Core 10 Quotes API (copy of Day 7)
    │   ├── Program.cs               Startup, CORS policy, middleware order
    │   ├── appsettings.json         Database and JWT settings (no secrets)
    │   ├── Properties/
    │   │   └── launchSettings.json  "http" profile: http://localhost:5183
    │   ├── Extensions/              Endpoint mapping and infrastructure setup
    │   ├── Models/Quote.cs          Quote model
    │   └── ...                      Other API folders (auth, collections, migrations)
    └── quote-explorer/              Angular 21 application
        ├── angular.json             Build, serve and test configuration
        ├── package.json             npm scripts and dependencies
        ├── public/                  Static assets
        └── src/
            ├── main.ts              Bootstraps App with appConfig
            ├── styles.css           Global styles (empty)
            └── app/
                ├── app.ts           App component: signals, computed, effect, handlers
                ├── app.html         Quote Explorer template
                ├── app.css          Component styles
                ├── app.spec.ts      Unit tests
                ├── app.config.ts    Zoneless, HttpClient and error-listener providers
                ├── models/quote.ts  Quote interface (matches the API)
                └── services/quote.service.ts  Calls GET /api/quotes
```

---

## Prerequisites

| Tool               | Needed for                          | Notes                                                                                                                                                                          |
| ------------------ | ----------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| .NET SDK 10        | Running the backend                 | Check with `dotnet --version`                                                                                                                                                  |
| Node.js v24.23.0   | Running the Angular app             | Development environment version. Check yours with `node --version`. The repository does not pin a Node version; confirm yours meets the Angular 21 requirements on angular.dev |
| npm                | Installing and running Angular      | Check with `npm --version`. The project declares `npm@11.6.2` in `packageManager`                                                                                              |
| Code editor or IDE | Reading and editing code            | Any editor works; Visual Studio Code is configured in `quote-explorer/.vscode`                                                                                                 |
| Windows PowerShell | Running the commands in this README | The examples use PowerShell syntax                                                                                                                                             |

---

## Backend Setup and Execution

You need two terminals open at the same time. This section uses **Terminal 1** for the API.

### Step 1: Open Terminal 1 and go to the backend project

Working directory: the repository root.

```powershell
cd Day13\piece1\QuotesApi
```

### Step 2: Supply the JWT signing key

The API refuses to start unless `Jwt:SigningKey` holds at least 32 bytes. The key must never be stored in source control or in `appsettings.json`.

Run these lines in Terminal 1, before starting the API. They generate a new random key for this session and expose it to the API as the environment variable `Jwt__SigningKey`. The key is not saved to disk and disappears when the terminal is closed.

```powershell
$bytes = New-Object byte[] 48
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$env:Jwt__SigningKey = [Convert]::ToBase64String($bytes)
```

> **Why this approach:** the existing User Secrets store holds the key under the name `Jwt:Key`, but the application reads `Jwt:SigningKey`, so the key was not found. The environment variable avoids changing the shared store.
>
> **Warning:** the Day 13 API uses the same `UserSecretsId` as the Day 7 project. Running `dotnet user-secrets set` from this folder changes the store that Day 7 also reads. Check the Day 7 project before changing user secrets.

### Step 3: Start the API

Run this in Terminal 1, from `Day13\piece1\QuotesApi`:

```powershell
dotnet run --launch-profile http
```

Wait until the console reports that the API is listening on `http://localhost:5183`. On the first run, the API applies its database migrations to `quotes.db` in the same folder. The `http` profile may open a browser window at the root address; the API has no page there, so you can close it.

### Step 4: Verify the API responds

Open **Terminal 2**. This is a separate terminal from the one running the API. Any working directory works for this check:

```powershell
Invoke-RestMethod -Uri "http://localhost:5183/api/quotes?page=1&size=100" | ConvertTo-Json -Depth 3
```

A successful response is a JSON array of quote objects. An empty database returns `[]`.

### Step 5: Stop the API

In Terminal 1, press `Ctrl+C`.

---

## Frontend Setup and Execution

Use **Terminal 2** for the Angular app. The API must still be running in Terminal 1.

### Step 1: Go to the Angular project

Working directory: the repository root.

```powershell
cd Day13\piece1\quote-explorer
```

### Step 2: Install dependencies

Run this once on a fresh checkout, when `node_modules` does not exist yet:

```powershell
npm install
```

### Step 3: Start the development server

```powershell
npm start
```

`npm start` runs `ng serve`. The development server listens on port 4200 by default; `angular.json` sets no other port.

### Step 4: Open the application

Open a browser at **http://localhost:4200**. The page should load quotes from the API.

### Step 5: Stop the development server

In Terminal 2, press `Ctrl+C`.

### Running both together

- **Terminal 1:** the API (`dotnet run --launch-profile http` in `Day13\piece1\QuotesApi`). Keep it running.
- **Terminal 2:** the Angular dev server (`npm start` in `Day13\piece1\quote-explorer`). Keep it running.

If the page shows the error message, the API is probably not running on port 5183.

---

## Verification Commands

Run these from the folder named in each row.

| Purpose            | Working directory             | Command                                                                     | What it does                                                                                                                 |
| ------------------ | ----------------------------- | --------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------- |
| Production build   | `Day13\piece1\quote-explorer` | `npm run build`                                                             | Runs `ng build`. The default configuration is `production`, and output goes to `dist/quote-explorer`                         |
| Unit tests         | `Day13\piece1\quote-explorer` | `npm test`                                                                  | Runs `ng test` with the Angular unit-test builder (Vitest). If the runner stays open, press `Ctrl+C` once the results appear |
| Start the API      | `Day13\piece1\QuotesApi`      | `dotnet run --launch-profile http`                                          | Starts the API on `http://localhost:5183`                                                                                    |
| Check the endpoint | Any                           | `Invoke-RestMethod -Uri "http://localhost:5183/api/quotes?page=1&size=100"` | Requests the first 100 quotes and prints the result                                                                          |

The unit-test suite previously passed 5 of 5 tests (see [Verification Results](#verification-results)). This README does not claim that the tests were run again.

The project has no other npm scripts. `npm run watch` exists in `package.json` but is not needed for this submission.

---

## API Contract

### Endpoint

```http
GET http://localhost:5183/api/quotes?page=1&size=100
```

### Query parameters

| Parameter | Required | Limits    | Behaviour                  |
| --------- | -------- | --------- | -------------------------- |
| `page`    | Yes      | Minimum 1 | Page number, starting at 1 |
| `size`    | Yes      | 1 to 100  | Number of quotes per page  |

If a parameter is missing or out of range, the API returns HTTP 400. The Angular app always requests `page=1&size=100`.

### Authentication

The endpoint is open. No token is required.

### Response

A bare JSON array, not a paged envelope. Each item has these properties:

| Property          | Type in JSON   | TypeScript type  | Notes                                                                                                  |
| ----------------- | -------------- | ---------------- | ------------------------------------------------------------------------------------------------------ |
| `id`              | number         | `number`         | Unique key; used by `track quote.id`                                                                   |
| `author`          | string         | `string`         | Author name; the dropdown is built from these values                                                   |
| `text`            | string         | `string`         | Quote text                                                                                             |
| `createdByUserId` | string or null | `string \| null` | `null` for quotes created before ownership was tracked                                                 |
| `createdAt`       | string         | `string`         | ISO 8601 string. The exact runtime format has not yet been independently recorded from a live response |

The TypeScript interface is in `quote-explorer/src/app/models/quote.ts`:

```typescript
export interface Quote {
  id: number;
  author: string;
  text: string;
  createdByUserId: string | null;
  createdAt: string;
}
```

### CORS

The API allows requests from the Angular development origin only:

- Origin: `http://localhost:4200`
- Methods: `GET`
- Headers: `Content-Type`, `Accept`

The policy is named `AngularDev` and is configured in `QuotesApi/Program.cs`.

---

## Angular Concepts Demonstrated

**Signals and reactive state.** `App` keeps its state in signals: `quotes` (the loaded data), `status` (loading, success or error) and `selectedAuthor` (the chosen author, or `null` for all). Writing to a signal updates every part of the template that reads it.

**Computed values with two dependencies.** `filteredQuotes` is a `computed()` that reads both `selectedAuthor` and `quotes`. Changing either one makes it recalculate the next time the template reads it. Nothing is stored twice. `authors` is a second `computed()` that reads only `quotes` and returns the unique, sorted author names for the dropdown.

**Effect and localStorage persistence.** The `effect()` reads `selectedAuthor` and writes the value to `localStorage`, or removes the key when the value is `null`. Writing to `localStorage` changes something outside Angular, so it belongs in an effect rather than in a computed. The field initializer for `selectedAuthor` reads the saved value back when the app starts.

**Zoneless change detection.** `provideZonelessChangeDetection()` tells Angular not to rely on Zone.js to notice changes. Angular updates the view when a signal read in the template changes. The HTTP callback writes to signals, so the view updates without Zone.js patching asynchronous events.

**Modern template control flow.** `@switch` chooses the loading, error or success view. Inside success, `@if` shows the empty message and the filter result. `@for` renders the quote cards, with `track quote.id` so Angular can reuse DOM elements correctly.

---

## Known Limitations

- **Maximum 100 quotes.** The app requests `page=1&size=100` only. If the database holds more than 100 quotes, the list, the matching count and the author dropdown show only the first 100. The UI says "Showing up to 100 quotes." when exactly 100 are loaded. That means the limit was reached; it does not prove that more quotes exist.
- **No pagination UI.** The app does not request further pages. This was the agreed trade-off.
- **Dropdown built from loaded quotes.** An author who appears only beyond the first 100 quotes is missing from the dropdown.
- **Saved author may not exist.** If the saved author is no longer in the data, `loadQuotes()` now clears the selection, so the dropdown shows "All Authors". This correction has been made in the component but has not been built or tested.
- **Session-only signing key.** The workaround from the backend setup lasts only for the current terminal session. A permanent key source is still open.
- **Shared user-secrets store.** The Day 13 API shares its `UserSecretsId` with Day 7.
- **Other items** still to be verified, including the loading state in the browser and the runtime format of `createdAt`, are listed in `VERIFICATION_LOG.md`.

---

## Documentation Deliverables

| File                  | Purpose                                                                                                                                                                                                |
| --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `Ai_brief.md`         | The task brief: the objective, the API contract, the application requirements, the Angular features to demonstrate and the verification requirements                                                   |
| `VERIFICATION_LOG.md` | The verification record: what was tested, how (automated, manual browser or code-level), the results, the configuration issue and its workaround, the known limitations and the items not yet verified |
| `Agent-output.md`     | A consolidated implementation record. It exists. Its code blocks are reformatted, not word-for-word copies of the source files                                                                         |
| `README.md`           | This file: how to set up, run and verify the submission                                                                                                                                                |

---

## Verification Results

Results are grouped by how they were obtained. Only the items below are recorded as verified. The full record is in `VERIFICATION_LOG.md`.

### Automated

- **Production build:** completed successfully.
- **Unit tests:** 5 of 5 passed in one test file, in 3.04 seconds. The test names and what each checks are in `VERIFICATION_LOG.md`. These results were recorded before the saved-author correction in `app.ts`, which has not been built or tested.

### Manual browser verification

- The API returned HTTP 200 with a JSON array for `GET /api/quotes?page=1&size=100`.
- Real quotes from the API appeared in the Angular page.
- Author filtering worked: selecting Oscar Wilde showed two matching quotes.
- The matching count updated with the filter.
- The selected author was still selected after a browser refresh.
- With the API stopped, refreshing the page showed the error message.
- The browser request from `http://localhost:4200` to the API succeeded with CORS enabled.

### Code-level

- The frontend and backend contract was compared by reading the code: the endpoint, the query parameters, the DTO and model, the `Quote` interface, the service URL and the parameters.

---

## Submission Summary

This submission shows an Angular 21 application built with standalone components, Signals (`signal`, `computed` and `effect`), zoneless change detection, `inject()` and modern template control flow. It consumes the existing ASP.NET Core 10 Quotes API over HTTP, with CORS limited to the Angular development origin.

The main limitation is the fixed request of up to 100 quotes. The main configuration issue is the signing-key name mismatch, handled with a temporary session variable. Verified results and unverified items are listed in `VERIFICATION_LOG.md`.
