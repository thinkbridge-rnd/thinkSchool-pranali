# Day 13 – Piece 2: Quotes List and Detail Component

## 1. Objective

Build an Angular application that displays a list of quotes and allows users to select a quote and view its individual details.
Use the existing Quotes API from Day 13, Piece 1.
The Angular implementation must be independent of the Piece 1 Angular frontend. Reuse only the Piece 1 backend.
The objective is to demonstrate that I can direct an AI coding agent, review its implementation, identify incorrect assumptions, and verify the delivered code.

## 2. Project Structure

Create the new Angular application inside:
`Day13/piece2/quote-list-detail/`
The existing backend is located at:
`Day13/piece1/QuotesApi/`

Do not duplicate the backend or create another API project.
Do not modify the existing Piece 1 Angular application.
Do not make unnecessary changes to the existing backend.

## 3. Existing API Contract

Use the existing Quotes API.

Base URL:

`http://localhost:5183`

### Get Quotes

Method: GET

Endpoint:

`/api/quotes?page=1&size=100`

The list endpoint returns a bare JSON array of quote objects.

### Quote Model

Use the actual API fields:

- `id`: number
- `author`: string
- `text`: string
- `createdByUserId`: string | null
- `createdAt`: string

Use a properly typed TypeScript interface.

Do not use `any`.

### Get Individual Quote

Inspect the existing Piece 1 backend source code to confirm the actual route for retrieving an individual quote by ID.

Do not invent or assume an endpoint.

Verify its HTTP method, route, response structure and not-found behaviour before implementing the detail functionality.

## 4. Technical Requirements

### Angular

- Use standalone components.
- Use Angular Signals.
- Use `signal()` for component state.
- Use `computed()` wherever derived state is needed.
- Use `inject()` for dependency injection.
- Use modern Angular control flow: `@if`, `@for` and `@switch`.
- Do not use NgModules.
- Do not introduce unnecessary dependencies.

### Service

Create a separate QuoteService responsible for HTTP communication.

The service should provide methods to:

1. Fetch the list of quotes.
2. Fetch an individual quote by ID.

Keep HTTP logic out of the component.Use typed return values and proper error handling.

### Components

Build:

**Quotes List**

- Display available quotes.
- Show quote author and text.
- Allow the user to select a quote.
- Handle loading, error and empty states.

**Quote Detail**

- Display the selected quote's complete information.
- Handle its own loading and error states.
- Display an appropriate message when a quote cannot be found.

## 5. Signals and State Management

Use Angular Signals to manage:

- List data.
- Selected quote.
- Loading state.
- Error state.
- Detail loading state.
- Detail error state.
  Keep the implementation simple and readable.
  Avoid unnecessary abstractions or complicated state-management libraries.

## 6. Race Condition Handling

Consider the following scenario:

A user selects Quote 1 and then quickly selects Quote 2.
If the request for Quote 1 finishes after the request for Quote 2, the application must not display Quote 1 as the currently selected detail.
Implement an appropriate solution to prevent stale responses from overwriting newer selections.
If the implementation uses RxJS operators, explain why the selected operator is appropriate.

## 7. Verification Requirements

The implementation must support testing of these scenarios:

1. Loading: Verify that the loading indicator appears while requests are pending.
2. Error: Verify that an appropriate error message appears when the API request fails.
3. Empty: Verify that the correct empty-state message appears when the API returns an empty list.
4. Detail: Verify that selecting a quote displays the correct quote details.
5. Race condition: Verify that an older request cannot overwrite the result of a newer selection.
   Use Angular testing utilities and mock HTTP responses where appropriate.
   Do not claim that a scenario was manually verified unless it was actually tested.

## 8. Code Review Expectations

After implementation, review the generated code for:

- Incorrect API endpoint assumptions.
- Incorrect property names.
- Incorrect response types.
- Usage of `any`.
- Swallowed HTTP errors.
- Missing loading or error handling.
- Race conditions.
- Unnecessary complexity.
- Duplicate or unused code.
  If an incorrect assumption or implementation is identified, correct it and explain the change.

## 9. Deliverables

Prepare the implementation and supporting documentation:

1. Angular component files.
2. Quote service.
3. Typed quote model.
4. Appropriate tests.
5. `README.md` explaining the implementation and how to run it.

Keep the implementation independent of Piece 1's Angular frontend.
The existing Piece 1 backend must remain the source of API data.

## 10. Important Working Instructions

First inspect the existing Piece 1 backend and understand its actual API contract.
Do not guess endpoint names, response properties or data structures.
Do not modify unrelated projects or existing exercises.
Do not perform Git operations.
Do not execute terminal commands, install packages, start applications or run tests. I will perform all terminal operations, builds, application execution, testing and Git operations myself.
You may inspect and edit the relevant project files as required.
After your review, identify any unnecessary complexity or overengineering and recommend the simplest approach that satisfies the task requirements.
