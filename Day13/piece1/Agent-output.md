# Day 13 – Task 1: Angular 21 Quote Explorer

## 1. Agent Output

The AI agent generated an Angular 21 standalone application that consumes the existing ASP.NET Core 10 Quotes API.

The implementation demonstrates:

- Standalone Angular components without NgModules.
- Signals using `signal()`, `computed()` and `effect()`.
- Dependency injection using `inject()`.
- Zoneless change detection.
- Modern template control flow using `@if`, `@for` and `@switch`.
- HTTP integration with the existing Quotes API.
- Author filtering and matching quote count.
- Loading, success, empty and error states.

## 2. Generated Project Structure

```text
quote-explorer/
└── src/
    └── app/
        ├── models/
        │   └── quote.ts
        ├── services/
        │   └── quote.service.ts
        ├── app.ts
        ├── app.html
        ├── app.css
        ├── app.config.ts
        └── app.spec.ts
```

## 3. Quote Model

**File:** `src/app/models/quote.ts`

```typescript
export interface Quote {
  id: number;
  author: string;
  text: string;
  createdByUserId: string | null;
  createdAt: string;
}
```

The interface represents the actual JSON response returned by the backend API. The `createdAt` property is a string because the backend serializes its DateTimeOffset value into an ISO date string.

## 4. Application Configuration

**File:** `src/app/app.config.ts`

```typescript
import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from "@angular/core";

import { provideHttpClient } from "@angular/common/http";

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    provideHttpClient(),
  ],
};
```

The application uses `provideZonelessChangeDetection()` to enable zoneless change detection and `provideHttpClient()` to configure HTTP communication.

## 5. Quote Service

**File:** `src/app/services/quote.service.ts`

```typescript
import { HttpClient } from "@angular/common/http";
import { inject, Injectable } from "@angular/core";
import { Observable } from "rxjs";
import { Quote } from "../models/quote";

@Injectable({ providedIn: "root" })
export class QuoteService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = "http://localhost:5183/api/quotes";

  getQuotes(): Observable<Quote[]> {
    return this.http.get<Quote[]>(this.apiUrl, {
      params: { page: 1, size: 100 },
    });
  }
}
```

The service uses `HttpClient` to retrieve quotes from the backend.

It requests the first page with a maximum page size of 100 and returns an Observable containing the quote array.

## 6. Main Component

**File:** `src/app/app.ts`

```typescript
import { Component, computed, effect, inject, signal } from "@angular/core";
import { Quote } from "./models/quote";
import { QuoteService } from "./services/quote.service";

type LoadStatus = "loading" | "success" | "error";

const SELECTED_AUTHOR_KEY = "quoteExplorer.selectedAuthor";

@Component({
  selector: "app-root",
  imports: [],
  templateUrl: "./app.html",
  styleUrl: "./app.css",
})
export class App {
  private readonly quoteService = inject(QuoteService);

  // State
  protected readonly quotes = signal<Quote[]>([]);
  protected readonly status = signal<LoadStatus>("loading");

  protected readonly selectedAuthor = signal<string | null>(
    localStorage.getItem(SELECTED_AUTHOR_KEY),
  );

  // Derived state: recalculated whenever quotes or selectedAuthor changes
  protected readonly filteredQuotes = computed<Quote[]>(() => {
    const author = this.selectedAuthor();
    const all = this.quotes();

    return author === null ? all : all.filter((q) => q.author === author);
  });

  // Unique, sorted author names for the author dropdown
  protected readonly authors = computed<string[]>(() =>
    [...new Set(this.quotes().map((q) => q.author))].sort((a, b) =>
      a.localeCompare(b),
    ),
  );

  constructor() {
    this.loadQuotes();

    // Side effect: keep localStorage in step with the selected author
    effect(() => {
      const author = this.selectedAuthor();

      if (author === null) {
        localStorage.removeItem(SELECTED_AUTHOR_KEY);
      } else {
        localStorage.setItem(SELECTED_AUTHOR_KEY, author);
      }
    });
  }

  // The dropdown's "All Authors" option has the empty value, which means no filter.
  protected onAuthorChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;

    this.selectedAuthor.set(value === "" ? null : value);
  }

  private loadQuotes(): void {
    this.status.set("loading");

    this.quoteService.getQuotes().subscribe({
      next: (quotes) => {
        this.quotes.set(quotes);

        // If the saved author is no longer in the data, clear the selection.
        const author = this.selectedAuthor();
        if (author !== null && !quotes.some((q) => q.author === author)) {
          this.selectedAuthor.set(null);
        }

        this.status.set("success");
      },
      error: () => this.status.set("error"),
    });
  }
}
```

### Signals implementation

- `quotes` stores the quotes retrieved from the API.
- `selectedAuthor` stores the currently selected author.
- `status` stores the current API request state.
- `filteredQuotes` derives the filtered list from both `quotes` and `selectedAuthor`.
- `authors` derives a unique, sorted list of author names.

The `effect()` synchronises the selected author with browser localStorage so that the selection persists after refreshing the page. If the saved author is not in the loaded quotes, `loadQuotes()` clears the selection, so the dropdown shows "All Authors".

## 7. Application Template

**File:** `src/app/app.html`

```html
<main class="page">
  <h1>Quote Explorer</h1>

  @switch (status()) { @case ('loading') {
  <p class="message">Loading quotes…</p>
  } @case ('error') {
  <p class="message error">
    Could not load quotes. Check that the API is running on port 5183.
  </p>
  } @case ('success') { @if (quotes().length === 0) {
  <p class="message">No quotes are available yet.</p>
  } @else {
  <div class="toolbar">
    <label for="author">Author</label>

    <select id="author" (change)="onAuthorChange($event)">
      <option value="" [selected]="selectedAuthor() === null">
        All Authors
      </option>

      @for (author of authors(); track author) {
      <option [value]="author" [selected]="author === selectedAuthor()">
        {{ author }}
      </option>
      }
    </select>

    <p class="count">Matching quotes: {{ filteredQuotes().length }}</p>
  </div>

  @if (quotes().length === 100) {
  <p class="message">Showing up to 100 quotes.</p>
  } @if (filteredQuotes().length === 0) {
  <p class="message">No quotes match this author.</p>
  } @else {
  <ul class="cards">
    @for (quote of filteredQuotes(); track quote.id) {
    <li class="card">
      <p class="text">"{{ quote.text }}"</p>
      <p class="author">— {{ quote.author }}</p>
    </li>
    }
  </ul>
  } } } }
</main>
```

The template uses:

- `@switch` to display the API request state.
- `@if` to handle empty responses and filtering results.
- `@for` to display authors and quotes.
- `track quote.id` to track quote items using their unique IDs.

## 8. Styling

**File:** `src/app/app.css`

The application uses a simple two-colour theme:

- Deep Navy: `#16324f`
- Soft Blue: `#e8f1f5`

The styling provides a responsive quote-card layout, a dark filter toolbar, readable typography and hover effects.

The final CSS is maintained in the application's `src/app/app.css` file.

## 9. Backend CORS Configuration

The Day13 API copy was configured to allow requests from the Angular development origin:

```csharp
builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDev", policy => policy
        .WithOrigins("http://localhost:4200")
        .WithMethods("GET")
        .WithHeaders("Content-Type", "Accept"));
});
```

The policy is applied using:

```csharp
app.UseCors("AngularDev");
```

This allows the Angular application to make GET requests to the backend during development without changing the original Day7 API.

The CORS middleware is placed first in the pipeline, before the exception middleware, so that CORS headers are also present on error responses. This ordering was corrected during code review, not through a failed runtime test. See `VERIFICATION_LOG.md`.

## 10. Implementation Summary

The resulting application retrieves real quote data from the existing ASP.NET Core API and displays it through a standalone Angular component.

Signals manage application state and derived filtering results. The effect persists the selected author, while zoneless change detection and modern Angular template syntax demonstrate the requested Angular 21 features.

The implementation keeps the architecture small and avoids unnecessary libraries and abstractions.
