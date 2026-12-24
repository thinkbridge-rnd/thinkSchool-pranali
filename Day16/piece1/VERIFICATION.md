# Day 16 – Piece 1: Routing, Lazy Loading and Guards

> **Assignment:** Routing, Lazy Loading and Guards  
> **Frontend:** `Day16/piece1/httpclient-interceptors`  
> **Backend:** Week-1 Quotes API  
> **API Base URL:** `http://localhost:5183`  
> **Overall Status:** ✅ Completed

---

## 1. Automated Verification

### 1.1 Unit Tests

**Command executed:**

```powershell
npm test
```

**Test results:**

| Metric            | Result |
| :---------------- | -----: |
| Test files passed |     14 |
| Total test files  |     14 |
| Tests passed      |    147 |
| Total tests       |    147 |
| Failed test files |      0 |
| Failed tests      |      0 |

**Result: PASS**

All 147 tests passed across 14 test files.

### 1.2 Production Build

**Command executed:**

```powershell
npm run build
```

**Build results:**

| Metric                             |                   Result |
| :--------------------------------- | -----------------------: |
| Build status                       |               Successful |
| Initial bundle size                |                364.83 kB |
| Initial estimated transfer size    |                 97.38 kB |
| Lazy-loaded component              | `quote-detail-component` |
| Lazy chunk size                    |                  4.37 kB |
| Lazy chunk estimated transfer size |                  1.80 kB |

**Lazy-loaded chunk generated:**

```text
chunk-KHAI55IT.js
quote-detail-component
4.37 kB
```

**Result: PASS**

The production build successfully generated a separate JavaScript chunk for the quote detail component.

The separate browser Network-tab verification is documented below.

---

## 2. Manual Browser Verification

The following scenarios were tested in the browser.

|  #  | Scenario        | Action                                            | Expected / Observed Result                          | Status |
| :-: | --------------- | ------------------------------------------------- | --------------------------------------------------- | :----: |
|  1  | Guard redirect  | Opened a protected quote URL while signed out     | Redirected to `/login`                              |   ✅   |
|  2  | Return URL      | Signed in after being redirected from `/quotes/2` | Returned to quote ID 2                              |   ✅   |
|  3  | Guard pass      | Opened a quote detail while signed in             | Quote details displayed                             |   ✅   |
|  4  | Invalid ID      | Opened `/quotes/abc`                              | Invalid quote ID message displayed                  |   ✅   |
|  5  | Zero ID         | Opened `/quotes/0`                                | Invalid quote ID message displayed                  |   ✅   |
|  6  | Out-of-range ID | Opened `/quotes/2147483648`                       | Invalid quote ID message displayed                  |   ✅   |
|  7  | Valid ID        | Opened `/quotes/2` while signed in                | Corresponding quote details displayed               |   ✅   |
|  8  | Lazy loading    | Inspected Chrome DevTools Network tab             | Separate detail component chunk loaded              |   ✅   |
|  9  | Reduced motion  | Enabled `prefers-reduced-motion: reduce`          | Transition animation was removed                    |   ✅   |
| 10  | Quote creation  | Created a quote through the form                  | New quote appeared in the list                      |   ✅   |
| 11  | Pagination      | Used Previous and Next                            | Pagination worked correctly                         |   ✅   |
| 12  | Detail display  | Opened a quote from the list                      | Quote text, author, ID and formatted date displayed |   ✅   |

### View Transition verification

- Navigated from the quote list to a quote detail.
- Observed the native Angular View Transition.
- Navigated back to the quote list.
- Enabled reduced-motion emulation in Chrome DevTools.
- Confirmed that the transition animation was removed while navigation continued to work.

_Note: A still screenshot was not captured for the transition because the animation is temporary._

---

## 3. Angular Route Configuration

**File:** `src/app/app.routes.ts`

```typescript
export const routes: Routes = [
  { path: '', redirectTo: 'quotes', pathMatch: 'full' },
  { path: 'quotes', component: QuotesPageComponent },
  {
    path: 'quotes/:id',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./quote-detail/quote-detail.component').then((m) => m.QuoteDetailComponent),
  },
  { path: 'login', component: LoginPageComponent },
  { path: '**', redirectTo: 'quotes' },
];
```

### Route behaviour

| Route         | Component              | Access    |
| ------------- | ---------------------- | --------- |
| `/`           | Redirects to `/quotes` | Public    |
| `/quotes`     | QuotesPageComponent    | Public    |
| `/quotes/:id` | QuoteDetailComponent   | Protected |
| `/login`      | LoginPageComponent     | Public    |
| `**`          | Redirects to `/quotes` | Fallback  |

The quote detail component uses Angular's `loadComponent()` to enable lazy loading.

---

## 4. Functional Authentication Guard

**File:** `src/app/guards/auth.guard.ts`

```typescript
export const authGuard: CanActivateFn = (_route, state) => {
  if (inject(AuthService).isSignedIn()) {
    return true;
  }

  return inject(Router).createUrlTree(['/login'], {
    queryParams: { returnUrl: state.url },
  });
};
```

### How it works

1. The guard checks the existing `AuthService` authentication state.
2. If the user is signed in, it returns `true` and allows navigation.
3. If the user is signed out, it redirects to `/login`.
4. The originally requested URL is preserved in the `returnUrl` query parameter.
5. After successful login, the application navigates back to the requested quote.

The existing authentication service is reused without introducing another authentication mechanism.

---

## 5. Router Configuration and View Transitions

**File:** `src/app/app.config.ts`

```typescript
provideRouter(
  routes,
  withComponentInputBinding(),
  withViewTransitions()
),
```

### Angular Router features used

| Feature                       | Purpose                                    |
| ----------------------------- | ------------------------------------------ |
| `provideRouter()`             | Registers application routes               |
| `withComponentInputBinding()` | Binds route parameters to component inputs |
| `withViewTransitions()`       | Enables native browser View Transitions    |

No third-party animation library was introduced.

---

## 6. Integration with the Real Week-1 API

The frontend integrates with the existing Quotes API.

**Base URL:**

```text
http://localhost:5183
```

### API endpoints

| Operation         | HTTP Method | Endpoint                      |
| ----------------- | ----------- | ----------------------------- |
| List quotes       | GET         | `/api/quotes?page=1&size=...` |
| Get quote details | GET         | `/api/quotes/{id}`            |

### Quote identifier

The backend uses an integer identifier:

```csharp
public int Id { get; set; }
```

The JSON response and Angular model represent this property as:

```typescript
id: number;
```

### Frontend service

**File:** `src/app/services/quote.service.ts`

```typescript
this.http.get<Quote>(`${QUOTES_API_URL}/${id}`);
```

### Navigation using the actual API identifier

The quote list uses the returned `id` property:

```html
[routerLink]="['/quotes', quote.id]"
```

This ensures that selecting a quote navigates to its corresponding detail route.

---

## 7. Concrete Bug Identified and Fixed During Review

### Issue: Insufficient quote ID validation

During the code review, I identified that the initial implementation checked whether the route parameter contained digits but did not validate whether the resulting number was within the backend's supported integer range.

### Why this was incorrect

The real API detail endpoint is:

```http
GET /api/quotes/{id}
```

The backend route uses an integer parameter:

```csharp
/{id:int}
```

Simply checking for digits is insufficient because:

- `0` is not a valid positive quote ID.
- Values greater than `2147483647` exceed the signed 32-bit integer range.
- Very large numeric strings can exceed JavaScript's safe integer precision.

This could result in invalid API requests or an incorrect numeric ID being requested.

### Correction implemented

The route parameter is validated before calling `QuoteService.getQuote()`.

```typescript
const QUOTE_ID_PATTERN = /^\d+$/;
const MAX_QUOTE_ID = 2147483647;

function parseQuoteId(raw: string | undefined): number | null {
  if (raw === undefined || !QUOTE_ID_PATTERN.test(raw)) {
    return null;
  }

  const id = Number(raw);

  return id >= 1 && id <= MAX_QUOTE_ID ? id : null;
}
```

### Validation behaviour

| Input                     | Expected behaviour |
| ------------------------- | ------------------ |
| `abc`                     | Rejected           |
| `0`                       | Rejected           |
| `000`                     | Rejected           |
| `007`                     | Accepted as ID 7   |
| `2147483647`              | Accepted           |
| `2147483648`              | Rejected           |
| `9007199254740993`        | Rejected           |
| Very large numeric string | Rejected           |

Invalid IDs are rejected before an HTTP request is made.

The corresponding unit tests were added/updated, and the complete test suite passed.

---

## 8. Impact of Changes to the API Contract

Understanding the dependency between frontend routing and the backend API is important.

### 8.1 If the detail endpoint changes

Current endpoint:

```http
GET /api/quotes/{id}
```

If the backend changes the endpoint to something different, such as:

```http
GET /api/quote/{id}
```

The existing `QuoteService.getQuote()` method will continue requesting the old URL.

This could result in a 404 response, and the detail page would fail to load the requested quote.

**Required changes:**

- Update the endpoint URL in `QuoteService`.
- Review the existing 404 and API error handling.
- Verify that the detail component can retrieve the quote using the updated endpoint.

### 8.2 If the ID property changes

Current API property:

```typescript
id: number;
```

If the backend renames it to `quoteId` without updating the frontend:

- `quote.id` will no longer contain the expected identifier.
- Quote navigation could generate an invalid URL such as `/quotes/undefined`.
- The detail component would receive an invalid route parameter.
- The corresponding API request would fail or never execute.

**Required changes:**

- Update the Angular Quote model.
- Update quote list navigation.
- Update any other references to `quote.id`.
- Verify detail navigation again.

### 8.3 If the ID type changes

The current implementation expects a positive integer.

If the backend changes the identifier to a GUID or string:

- The current numeric validation will reject the new identifier.
- The `Quote` model will need a different ID type.
- The detail service and route parameter validation must be updated.
- The 32-bit integer restriction will no longer be appropriate.

The frontend and backend must maintain the same API contract.

---

## 9. Final Assignment Checklist

| Assignment requirement               | Status |
| ------------------------------------ | :----: |
| AI agent brief prepared              |   ✅   |
| Angular routing implemented          |   ✅   |
| Public quote list route              |   ✅   |
| Protected quote detail route         |   ✅   |
| Public login route                   |   ✅   |
| Lazy-loaded detail component         |   ✅   |
| Functional authentication guard      |   ✅   |
| Route parameter binding              |   ✅   |
| Invalid route parameter handling     |   ✅   |
| Native View Transitions              |   ✅   |
| Reduced-motion support               |   ✅   |
| Guard pass verified                  |   ✅   |
| Guard redirect verified              |   ✅   |
| Return URL preservation verified     |   ✅   |
| Lazy chunk verified in Network tab   |   ✅   |
| Concrete bug identified and fixed    |   ✅   |
| API contract change impact explained |   ✅   |
| Unit tests: 147/147 passed           |   ✅   |
| Production build successful          |   ✅   |

---

## 10. Conclusion

Day 16 – Piece 1: Routing, Lazy Loading and Guards has been implemented and verified using the existing Week-1 Quotes API.

The implementation includes Angular routing, a functional authentication guard, lazy loading of the quote detail component, route parameter validation and native View Transitions.

The implementation was reviewed, an incorrect assumption regarding quote ID validation was identified and corrected, and the required authentication and lazy-loading scenarios were manually exercised.

**Final automated results:**

- 14/14 test files passed.
- 147/147 tests passed.
- Production build successful.
- Separate quote-detail lazy chunk generated and observed in the browser Network tab.

**Overall result: COMPLETE ✅**
