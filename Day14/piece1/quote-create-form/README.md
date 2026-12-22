# Quote Create Form (Day 14, Piece 1)

Angular 21 app that lists and shows quotes (from the accepted Day 13 Piece 2 baseline) and adds:

- a **sign-in** form (`POST /api/auth/login`), and
- a **create-quote** form with Reactive Forms (`POST /api/quotes`).

The access and refresh tokens are kept **in memory only**. They are never written to `localStorage` or `sessionStorage`, so a page reload signs the user out. See [Authentication](#authentication).

## Screenshots

### Quote Creation

![Quote Creation](./Screenshots/quote-creation.png)

### Created Quote Visibility

thinkSchool-pranaliWalekar\Day14\piece1\Screenshots\created-Quote-visibility.png

### Input Error

![Input Error](../Screenshots/input-error.png)

### Validation Error

![Validation Error](../Screenshots/validation-error.png)

### Server Error

![Server Error](../Screenshots/server-error.png)

### Lighthouse Accessibility

![Lighthouse Accessibility](../Screenshots/Lighthouse_Accessibility.png)

## Dependencies outside this project

| Dependency                                                     | Owner                        | Why                                                                                                                                                                                                            |
| -------------------------------------------------------------- | ---------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Quotes API at `http://localhost:5183` (Day 13 Piece 1 backend) | Day 13                       | Provides the list, detail, login and create endpoints. Not copied into this project.                                                                                                                           |
| CORS change in `Day13/piece1/QuotesApi/Program.cs`             | Day 14 integration, approved | The browser needs `POST` and the `Authorization` header. The change is `WithMethods("GET", "POST")` and `WithHeaders("Content-Type", "Accept", "Authorization")`. Origin `http://localhost:4200` is unchanged. |
| Seed user on the backend                                       | Backend configuration        | Sign-in needs an existing user.                                                                                                                                                                                |

The backend must be running before the app is used.

## Layout

- **Header** (`src/app/header/`): the name "QuoteBook", a **Sign in** button that opens the sign-in panel (a disclosure with `aria-expanded` and `aria-controls`), and, when signed in, a "Signed in" indicator and **Sign out**.
- **Create a quote** (`src/app/create-quote-form/`): a compact card at the top of the page.
- **Recent quotes** (`src/app/quotes-list/`): one page of quote cards, with Previous and Next controls and a "Page N" indicator.
- **Selected quote** (`src/app/quote-detail/`): shows the selected quote beside the list on wide screens and below it on narrow screens.

## Pagination

The list calls `GET /api/quotes?page=N&size=11`. The backend returns a bare JSON array, with no total count and no pagination headers. It orders quotes by `Id` ascending (`QuoteRepository.GetQuotesAsync`).

- The page shows **10** quotes. The eleventh item is only a probe: if it comes back, Next is enabled. This avoids needing a total count.
- **Previous** is disabled on page 1. **Next** is disabled when no eleventh item comes back.
- **Creating a quote** shows the page with the new quote. The newest quote is on the last page, so the list finds that page with a chunked search (`size=100`, doubling then binary search). It takes about log₂(n) requests, and no backend change is needed. The new card is labelled "Just added".

## Files

- `src/app/header/` — header with the brand, sign-in disclosure and sign-out.
- `src/app/sign-in/` — sign-in form (email and password). Emits `signedIn` on success.
- `src/app/create-quote-form/` — create form (author 2–100, text 3–1000, raw values, whitespace-only rejected). Emits the saved quote.
- `src/app/services/auth.service.ts` — login, refresh with rotation, sign-out, and the in-memory tokens. The only code that holds tokens.
- `src/app/services/quote.service.ts` — quote calls: `getQuotesPage`, `getQuote`, and `createQuote` (sent through `AuthService.authorized`).
- `src/app/quotes-list/` — the paginated list, Previous/Next, and the last-page search.
- `src/app/quote-detail/` — the selected quote.

## Authentication

Endpoints used (base `http://localhost:5183/api/auth`). Request and response fields match the backend (`AuthEndpointExtensions.cs`, `RefreshTokenRequest.cs`, `TokenResponse.cs`).

| Call            | Body                  | Success                                           | Failure                                       |
| --------------- | --------------------- | ------------------------------------------------- | --------------------------------------------- |
| `POST /login`   | `{ email, password }` | 200 `{ access_token, refresh_token, expires_in }` | 401 wrong credentials                         |
| `POST /refresh` | `{ refresh_token }`   | 200, a new pair                                   | 401 invalid, expired, revoked or reused token |
| `POST /logout`  | `{ refresh_token }`   | 204 (also for unknown tokens)                     | 400 if empty                                  |

**Storage.** Both tokens are held in `AuthService` memory only. Nothing is written to `localStorage` or `sessionStorage`. A page reload signs the user out.

**Refresh-token rotation.** Each successful refresh returns a new refresh token and revokes the old one. The app always keeps the latest pair and never sends an old refresh token. Reusing a revoked token makes the server revoke the whole login family, so this matters.

**Flow for creating a quote**

1. `POST /api/quotes` is sent with `Authorization: Bearer <access token>`. With no session, nothing is sent and the user is asked to sign in.
2. If the API answers **401**, `AuthService` refreshes once with the current refresh token and stores the rotated pair.
3. The quote request is retried **once** with the new access token.
4. If the retry also returns 401, the session is cleared, the form shows "Your session has expired. Sign in again.", and the entered values stay.

**Concurrent 401s.** Requests that get 401 while a refresh is running wait for that same refresh (one request, one use of the refresh token). Requests that were sent before the token changed use the new token and do not refresh again.

**Refresh failures**

- Refresh returns 401 (invalid, expired, revoked or reused): the session is cleared. The original request is not retried.
- Refresh fails for another reason (for example a network error): the session is kept so the user can try again. The original request is not retried.

**Sign-out** clears both tokens first, then sends `POST /logout` with the refresh token it captured. The local sign-out succeeds even if the logout request fails.

**Race conditions handled**

- _Sign-out while a refresh is pending._ The refresh response is discarded. Its rotated refresh token was never used, so it is revoked on the server, and the original request is not retried.
- _A new login while an older refresh is pending._ The older response is discarded and cannot overwrite the new session. Its rotated token is revoked. The session being replaced has its refresh token revoked on the server.
- _A request sent before a newer sign-in._ Its 401 is not retried with the new session's token.

**Limitations**

- The access token is a JWT. Sign-out and logout do not revoke it, so a copied access token works until it expires (about 15 minutes).
- If a logout request fails, the refresh token stays valid on the server until it expires (7 days).
- Signing in twice at the same moment: the response that arrives last wins.
- A page reload loses the session.

Tests for this behaviour are in `src/app/services/auth.service.spec.ts` and `src/app/services/quote.service.spec.ts`.

## Validation rules

Values are checked **as typed**. Nothing is trimmed before validation, because the API validates raw values and trims only when saving.

| Field      | Rule                                         | Message                                                                                                                                                    |
| ---------- | -------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Author     | required, not only spaces, 2–100 characters  | "Author is required.", "Author must not be only spaces.", "Author must contain at least 2 characters.", "Author must contain no more than 100 characters." |
| Quote text | required, not only spaces, 3–1000 characters | Same pattern, with "Quote text" and 3–1000.                                                                                                                |

## Accessibility

- Every input has a `<label for>`.
- `aria-invalid="true"` is set only while the error is shown.
- `aria-describedby` points to the always-present hint, plus the error while it is shown. Every referenced id exists.
- Live regions (`role="status"` and `role="alert"`) are always in the page.
- After an unsuccessful submit, focus moves to the first invalid field.
- Visible focus indicator: `:focus-visible` in `src/styles.css`.

## Server responses

| Status           | Create form message                                                                              | Sign-in message                   |
| ---------------- | ------------------------------------------------------------------------------------------------ | --------------------------------- |
| 400              | "The server rejected this quote. Check the values and try again."                                | "Sign-in failed. Try again."      |
| 401              | "Your session has expired. Sign in again." (refresh already tried, session cleared, values kept) | "Email or password is incorrect." |
| 403              | "Your account is not allowed to create quotes."                                                  | "Sign-in failed. Try again."      |
| Other or network | "Something went wrong. Your text is still here. Try again."                                      | "Sign-in failed. Try again."      |

## Running and testing

These are the commands the owner runs. They were not run as part of creating this project.

```
npm install
npm start        # http://localhost:4200
npm test         # Vitest, via ng test
```

## Status

Implementation is complete as files. Build and tests have **not yet been run**. See the verification list in the summary.
