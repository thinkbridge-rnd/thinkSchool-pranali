# Day 16 – Piece 2: Signals State Management

## Overview

This piece demonstrates state management in Angular using **Angular Signals** and a shared service.

The objective was to preserve the quote-list pagination state when navigating between the quotes list and quote detail pages.

## Problem

Previously, the quotes-list component stored its current page number in a local signal.

When the user navigated to a quote detail page and returned to the list, Angular recreated the list component. Its local state was reset to page 1.

## Solution

Implemented a shared `QuoteListStateService` using Angular Signals.

**File:** `src/app/services/quote-list-state.service.ts`

The service:

- Uses `signal(1)` to store the current page.
- Exposes the page through `asReadonly()` so components cannot directly modify the signal.
- Provides `setPage()` to update the current page.
- Uses `providedIn: 'root'` to maintain one shared service instance throughout the application.

The quotes-list component reads the saved page during initialization and updates the shared state after successful page loads.

## How It Works

1. The user opens the quotes list.
2. The service provides the current page number.
3. The user navigates to another page.
4. The component updates the shared state.
5. The user opens a quote's detail page.
6. When the user returns to the list, the component is recreated.
7. The component reads the saved page from the service and loads that page again.

**Note:** The state is stored in memory. Refreshing the browser resets it to page 1.

## API Integration

The implementation uses the existing Week-1 Quotes API.

- **Endpoint:** `GET /api/quotes?page=1&size=11`
- **Base URL:** `http://localhost:5183`
- **Pagination:** Requests 11 records, displays 10, and uses the additional record to determine whether another page exists.

The existing API contract and backend implementation were not changed.

## State Management Decision

| Approach        | When to Use                                                                                   |
| --------------- | --------------------------------------------------------------------------------------------- |
| Angular Signals | Simple local or shared application state                                                      |
| Signal Store    | More structured shared state with multiple related operations                                 |
| NgRx            | Complex application-wide state, predictable transitions, and extensive side-effect management |

For this feature, Angular Signals were sufficient because only one small piece of shared state—the current page number—needed to be preserved.

## Testing and Verification

### Automated Tests

- 14 test files passed.
- 151 tests passed.
- 0 test failures.

### Build

- Production build completed successfully.
- Initial bundle size: 365.10 kB.
- Lazy-loaded quote-detail chunk: 4.37 kB.

### Manual Verification

- Navigated to page 2.
- Opened a quote from page 2.
- Returned to the quotes list.
- Confirmed that page 2 was restored.
- Refreshed the browser and confirmed that the in-memory state reset to page 1.

### Edge Cases

Existing tests also cover:

- Loading state.
- API errors and retry.
- Empty quote lists.
- Empty later pages.
- Invalid API responses.

## Review Finding

During review, an incorrect project target was identified: the initial implementation was applied to Piece 1 instead of Piece 2.

This was caught and corrected. The final implementation was applied to Piece 2, and Piece 1 was restored to its original state.

## Key Learnings

- Implemented shared state management using Angular Signals.
- Used `signal()`, `asReadonly()`, and `setPage()`.
- Understood how root-provided services preserve state across component recreation.
- Integrated shared state with existing API pagination.
- Learned when to use Signals, Signal Store, or NgRx based on application complexity.

## Conclusion

This piece demonstrates how Angular Signals can manage simple shared application state without introducing additional state-management libraries or changing the existing backend API.
