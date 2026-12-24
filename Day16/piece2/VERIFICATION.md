# Day 16 – Piece 2: State Management with Angular Signals

## 1. Objective

The objective of this task was to implement a small shared state-management feature using Angular Signals and a service.

The selected feature was to preserve the current quotes-list page when navigating from the quotes list to a quote detail page and returning.

Previously, the quotes list always started at page 1 because the current page was stored in a component-level Signal. When the component was destroyed during navigation, its state was lost.

The implementation moves the current page into a root-provided service so that the state survives component recreation.

## 2. Implementation Summary

Created a new service:

`src/app/services/quote-list-state.service.ts`

The service:

- Uses `providedIn: 'root'` to share one service instance across the application.
- Maintains the current page using a private writable Signal.
- Exposes a read-only Signal using `asReadonly()`.
- Provides a `setPage()` method to update the current page.

Updated:

`src/app/quotes-list/quotes-list.component.ts`

Changes:

- Injected `QuoteListStateService`.
- Replaced the component's local page Signal with the shared Signal.
- Updated `ngOnInit()` to load the previously saved page.
- Updated `showItems()` to save the page after a successful load.

Existing pagination behaviour, quote loading, error handling, and the 11-item pagination probe were preserved.

## 3. Automated Test Verification

Updated:

`src/app/quotes-list/quotes-list.component.spec.ts`

Added four tests:

| Test                                        | Expected behaviour                                       |
| ------------------------------------------- | -------------------------------------------------------- |
| Shared page starts at 1                     | The initial page value is 1.                             |
| Changing the page updates shared state      | Navigating to page 2 updates the service state.          |
| New component restores the previous page    | Destroying and recreating the component restores page 2. |
| Restored page sends the correct API request | Restoring page 3 sends `page=3&size=11`.                 |

### Test execution

Command:

`npm test -- --watch=false`

Results:

- Test files passed: 14
- Tests passed: 151
- Tests failed: 0
- Duration: 9.95 seconds

**Result: PASS**

All existing and newly added tests passed.

## 4. Production Build Verification

Command:

`npm run build`

Results:

| Metric                  |        Result |
| ----------------------- | ------------: |
| Build status            |    Successful |
| Initial bundle size     |     365.10 kB |
| Lazy quote-detail chunk |       4.37 kB |
| Compilation time        | 2.943 seconds |
| Build errors            |             0 |

Output directory:

`dist/quote-create-form`

**Result: PASS**

The Angular application compiled successfully with the new state-management service.

## 5. Manual Browser Verification

The application was started and tested in the browser.

### Scenario 1: Navigate back from quote details

Steps:

1. Opened the quotes list.
2. Navigated to page 2.
3. Selected a quote from page 2.
4. The quote detail page opened.
5. Used browser navigation to return to the quotes list.

Expected result:
The application should restore page 2 instead of resetting to page 1.

Actual result:
Page 2 was restored successfully, and its quotes were displayed.

**Result: PASS**

### Scenario 2: Refresh the browser

Steps:

1. Navigated to page 2.
2. Refreshed the browser.

Expected result:
The page should reset to page 1 because the state is stored in memory and is not persisted across browser reloads.

Actual result:
The application returned to page 1.

**Result: PASS**

## 6. Review Findings and Corrections

During the implementation review, an incorrect project-targeting issue was identified.

The initial implementation had been applied to the completed Piece 1 project instead of the intended Piece 2 project.

This was caught by comparing the actual files on disk and checking Git status.

Correction:

- Restored the accidentally modified Piece 1 component and test files.
- Removed the accidentally created Piece 1 state service.
- Applied the implementation to the correct Piece 2 project.
- Verified that the remaining untracked changes belonged to Piece 2.

A test-quality issue was also identified: the original default-page test did not independently verify the service's initial state.

The test was improved to check a newly constructed service instance as well as the shared TestBed instance.

No runtime defect was identified during the final implementation and browser verification.

## 7. API Contract Impact

**No API contract changes were required.**

The implementation continues using the existing endpoint:

`GET /api/quotes?page={page}&size={size}`

The existing API behaviour remains unchanged:

- The API accepts page and size query parameters.
- Page must be at least 1.
- Size must be between 1 and 100.
- The API returns a bare array of quotes.
- The API does not return a total count.

The existing pagination probe remains unchanged:

- 10 quotes are displayed.
- 11 quotes are requested.
- The additional quote indicates whether another page exists.

No backend files, API endpoints, request formats, or response models were modified.

## 8. State Management Decision

A simple Angular Signal service was selected because the shared state consists of one value: the current quotes-list page.

The following practical adoption rule was established:

- **Angular Signals:** Suitable for small, straightforward shared state.
- **Signal Store:** Suitable when state becomes larger and requires more structured state management and reusable operations.
- **NgRx:** Suitable for applications with complex state flows, multiple interactions, effects, and more extensive state-management requirements.

For this feature, introducing Signal Store or NgRx would add unnecessary complexity and dependencies.

## 9. Final Verification Summary

| Verification item                   | Status       |
| ----------------------------------- | ------------ |
| Signal-based service implemented    | PASS         |
| Shared page state integrated        | PASS         |
| Existing pagination preserved       | PASS         |
| Component recreation restores page  | PASS         |
| Correct API request verified        | PASS         |
| Automated tests                     | 151/151 PASS |
| Production build                    | PASS         |
| Browser navigation verification     | PASS         |
| Browser refresh verification        | PASS         |
| API contract unchanged              | PASS         |
| Accidental Piece 1 changes reverted | PASS         |

### Final Conclusion

The quote-list page restoration feature was implemented successfully using Angular Signals and a root-provided service.

The implementation preserves the current page when the quote-list component is destroyed and recreated during navigation.

All 151 automated tests passed, the production build completed successfully, and both manual browser scenarios behaved as expected.

The solution introduces no additional dependencies and requires no backend or API contract changes.
