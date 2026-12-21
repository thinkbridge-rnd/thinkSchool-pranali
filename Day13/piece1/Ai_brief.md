# Day 13 – Task 1: Angular 21 Signals, Zoneless and Standalone Components

## 1. Objective

Build a small Quote Explorer application using Angular 21 that consumes my existing ASP.NET Core 10 Quotes API.

The purpose is to demonstrate:

- Standalone Angular components without NgModules.
- Angular Signals: `signal()`, `computed()` and `effect()`.
- Modern template control flow: `@if`, `@for` and `@switch`.
- Dependency injection using `inject()`.
- Zoneless change detection.

Keep the application simple, beginner-friendly and easy to explain in an interview. Avoid unnecessary abstractions and libraries.

## 2. Backend API

Backend location:

`Day13/piece1/QuotesApi`

This project is a copy of the Week 1 API from `Day7/QuotesApi`.

### Endpoint

```http
GET http://localhost:5183/api/quotes?page=1&size=10
```

Both query parameters are required.

- `page`: minimum value 1.
- `size`: between 1 and 100.
- Successful responses return a bare JSON array.
- Invalid parameters return HTTP 400.
- The GET endpoint does not require authentication.

### Response model

Use the actual API contract:

```typescript
export interface Quote {
  id: number;
  author: string;
  text: string;
  createdByUserId: string | null;
  createdAt: string;
}
```

Do not assume the API returns a paginated response envelope or introduce different property names.

## 3. Application requirements

Build a simple Quote Explorer that:

1. Retrieves quotes from the actual backend API.
2. Displays the quotes.
3. Allows filtering by author.
4. Displays the number of matching quotes.
5. Handles loading, empty, success and error states.

Use the actual API as the application's data source rather than hardcoded sample quotes.

## 4. Angular Signals

Demonstrate all three signal APIs:

- `signal()` to store application state, including quotes and selected author.
- `computed()` to derive filtered quotes from two separate signals.
- `effect()` for a meaningful side effect.

The computed value must update automatically when either of its source signals changes.

Use `computed()` for derived state rather than maintaining duplicate state manually.

Explain the purpose of the effect and why it is appropriate for that use case.

## 5. Modern Angular features

### Standalone components

Use standalone components throughout the application. Do not introduce NgModules.

### Dependency injection

Use `inject()` instead of constructor injection.

### Template control flow

Demonstrate:

- `@if` for conditional rendering.
- `@for` for displaying quotes.
- `@switch` for handling request states.

The quote list must track items using their unique IDs:

```html
@for (quote of filteredQuotes(); track quote.id) {
<!-- Display quote -->
}
```

## 6. Zoneless change detection

Configure the application for zoneless change detection using the supported Angular 21 API.

Explain briefly:

- What Zone.js traditionally does.
- What changes when Angular runs without Zone.js.
- How Signals notify Angular about state changes.

Avoid introducing unnecessary Zone.js dependencies.

## 7. Backend CORS configuration

The backend currently does not have CORS configured.

Configure the Day13 API copy to allow requests from:

`http://localhost:4200`

Requirements:

- Allow the Angular development origin only.
- Make only the necessary CORS changes.
- Preserve existing API endpoints, authentication and business logic.
- Do not modify the original Day7 API.

## 8. Verification requirements

Verify the following scenarios:

1. Quotes load successfully from the API.
2. An empty API response is handled correctly.
3. API errors are handled correctly.
4. Filtering works when the selected author changes.
5. The computed result updates when the quotes signal changes.
6. The computed result updates when the selected-author signal changes.

Also identify at least one actual mistake or incorrect assumption during implementation, explain how it was corrected, and describe what could break if the backend API contract changes.

## 9. Implementation approach

Before making changes:

1. Inspect the existing repository structure.
2. Check the existing backend configuration.
3. Propose a simple Angular application structure.
4. Explain the implementation approach.

After reviewing the proposal, implement the application in small, logical steps.

Do not unnecessarily modify existing backend functionality.

### Execution restrictions

You may inspect and edit project files.

Do not:

- Execute terminal commands.
- Install packages.
- Run the application.
- Build or test projects.
- Perform Git operations.
