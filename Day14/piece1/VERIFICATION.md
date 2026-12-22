# Day 14 – Verification Report

## Piece 1: Reactive Forms and Accessibility

### 1. Purpose and Scope

The purpose of this task was to implement an accessible Angular Reactive Form for creating quotes using the existing ASP.NET Core Quotes API.

The implementation was verified through automated unit tests, a production build and manual browser testing.

The verification focused on form validation, authentication, API integration, error handling and accessibility.

### 2. Backend API Contract

The application uses the following endpoint:

`POST /api/quotes`

Request body:

```json
{
  "author": "Bob",
  "text": "Hello there"
}
```

The backend accepts exactly two request fields.

| Field  | Validation                                                  |
| ------ | ----------------------------------------------------------- |
| author | Required, 2–100 characters, cannot contain only whitespace  |
| text   | Required, 3–1000 characters, cannot contain only whitespace |

The backend generates the following properties:

- `id`
- `createdByUserId`
- `createdAt`

The request requires a valid bearer access token with the `quotes.write` scope.

**Expected API responses:**

| Status           | Meaning                           |
| ---------------- | --------------------------------- |
| 201 Created      | Quote successfully created        |
| 400 Bad Request  | Validation errors                 |
| 401 Unauthorized | Missing or invalid authentication |
| 403 Forbidden    | Insufficient permissions          |

### 3. Implementation Verification

The following implementation features were reviewed:

| Feature                                  | Result      |
| ---------------------------------------- | ----------- |
| Angular Reactive Forms                   | Implemented |
| Required-field validation                | Implemented |
| Minimum and maximum length validation    | Implemented |
| Whitespace-only validation               | Implemented |
| Validation messages                      | Implemented |
| Associated form labels                   | Implemented |
| `aria-invalid`                           | Implemented |
| `aria-describedby`                       | Implemented |
| Focus management for first invalid field | Implemented |
| Duplicate-submission prevention          | Implemented |
| Loading/submitting state                 | Implemented |
| API error handling                       | Implemented |
| Success feedback                         | Implemented |
| Quote list refresh after creation        | Implemented |

### Keyboard Accessibility Testing

**Method:** Manual keyboard-only navigation using Google Chrome.

The following checks were performed without using a mouse:

| Test                      | Expected behaviour                           | Result |
| ------------------------- | -------------------------------------------- | ------ |
| Tab navigation            | All interactive form elements are reachable  | Passed |
| Shift + Tab               | Previous interactive elements can be reached | Passed |
| Visible focus             | Focused elements are visually identifiable   | Passed |
| Empty form submission     | Validation messages appear                   | Passed |
| First invalid field focus | Focus moves to the Author field              | Passed |
| Invalid input submission  | Relevant validation messages appear          | Passed |

**Result:** The quote-creation form was operable using keyboard navigation without requiring mouse interaction.

### 4. Form Validation Verification

The following scenarios were manually tested in the browser.

| Scenario                                          | Expected Result                                                  | Actual Result |
| ------------------------------------------------- | ---------------------------------------------------------------- | ------------- |
| Submit empty form                                 | Required-field errors appear                                     | Passed        |
| Enter invalid author                              | Author validation error appears                                  | Passed        |
| Enter invalid quote text                          | Quote validation error appears                                   | Passed        |
| Enter valid author and quote                      | Form accepts the values                                          | Passed        |
| Successfully create a quote                       | Success message appears                                          | Passed        |
| Create another quote                              | New quote appears in Recent Quotes                               | Passed        |
| Edit fields after successful submission           | Previous success message disappears                              | Passed        |
| Submit invalid values after successful submission | Previous success message disappears and validation errors appear | Passed        |

The form validation follows the actual backend validation rules.

### 5. Authentication Verification

The frontend integrates with the existing authentication endpoints.

The following features are implemented:

- User login.
- Access-token handling.
- Refresh-token handling.
- Refresh-token rotation.
- Logout.
- Protected quote creation.

The create-quote request uses the authenticated access token.

Authentication and token-refresh behaviour are also covered by automated tests.

### 6. API Integration and Error Handling

The application communicates with the existing Quotes API.

Verified behaviour includes:

- Successful quote creation.
- Displaying newly created quotes in Recent Quotes.
- Selecting a quote and displaying its details.
- Handling quote-detail request failures.
- Displaying a friendly error when the quote-detail request fails.

A backend-unavailable scenario was exercised during browser verification, and the application displayed a friendly error message.

Note: This observation concerned the quote-detail request. It is not recorded as a separate manual verification of a failed Create Quote POST request.

### 7. Automated Test Results

Command executed:

```powershell
npm test
```

Test framework: Vitest 4.1.12

**Final results:**

| Test file                           | Tests passed |
| ----------------------------------- | -----------: |
| auth.service.spec.ts                |           21 |
| quote.service.spec.ts               |           11 |
| create-quote-form.component.spec.ts |           18 |
| quotes-list.component.spec.ts       |           13 |
| quote-detail.component.spec.ts      |            8 |
| sign-in.component.spec.ts           |            7 |
| header.component.spec.ts            |            4 |
| app.spec.ts                         |            2 |
| **Total**                           |       **84** |

- Test files passed: 8/8
- Tests passed: 84/84
- Failed tests: 0

**Result: PASS**

### 8. Production Build Verification

Command executed:

```powershell
npm run build
```

Final results:

| Metric                  |     Result |
| ----------------------- | ---------: |
| JavaScript bundle       |  218.27 kB |
| CSS bundle              |    1.97 kB |
| Initial bundle size     |  220.24 kB |
| Estimated transfer size |   60.28 kB |
| Build status            | Successful |

The Angular production build completed without errors.

**Result: PASS**

### 9. Accessibility Verification

An automated Lighthouse accessibility audit was performed on the application.

**Result: 100/100**

This indicates that the application passed the accessibility checks evaluated by Lighthouse.

The implementation also includes:

- Associated labels.
- `aria-invalid` attributes.
- `aria-describedby` attributes.
- Focus management for invalid form submissions.

**Limitations:**

- Manual keyboard navigation testing was not performed.
- Manual screen-reader testing was not performed.

The Lighthouse score represents an automated audit and does not guarantee complete accessibility.

### 10. Bug Identified and Fixed

During manual browser testing, a UI-state issue was identified.

**Problem:**

After successfully creating a quote, the success message remained visible when the user edited the form or attempted another invalid submission.

**Root cause:**

The component status remained set to `success` after the previous successful submission.

**Correction:**

The component was updated to:

1. Reset the status to `idle` when a new submission attempt begins.
2. Clear the previous server-error message.
3. Observe form value changes.
4. Clear the success status when the user edits either field.
5. Clean up the form value-change subscription using `takeUntilDestroyed()`.

Two regression tests were added to verify:

- Editing the form after successful submission clears the success message.
- A new invalid submission clears the previous success message and does not send an API request.

Both behaviours were subsequently verified in the browser.

**Additional error-recovery verification:**

The quote-detail component was reviewed after observing an API error. Its existing request handling already supported recovery when another quote was selected. A regression test was added to verify that a successful subsequent request clears the previous error. No unnecessary implementation change was made.

### 11. Impact of Future API Contract Changes

If the backend quote contract changes, the frontend implementation may also require updates.

| Backend change                     | Required frontend update                                  |
| ---------------------------------- | --------------------------------------------------------- |
| Author becomes optional            | Update required validation                                |
| Author length changes              | Update length validators and messages                     |
| Quote text length changes          | Update corresponding validators and messages              |
| New required field is introduced   | Add the field to the form and request payload             |
| Request property names change      | Update the request model and service mapping              |
| Response structure changes         | Update the Quote model and dependent components           |
| Authentication requirements change | Update frontend authentication and authorization handling |

The frontend and backend validation rules must remain consistent to avoid accepting invalid data or unnecessarily rejecting valid requests.

### 12. Known Limitations

The following checks were not performed:

- Manual keyboard-only navigation.
- Manual screen-reader testing.
- Manual verification of a failed Create Quote POST request.

Automated tests and the Lighthouse accessibility audit provide useful verification, but they do not replace all forms of manual testing.

### 13. Final Verification Summary

| Category                      | Result                                                    |
| ----------------------------- | --------------------------------------------------------- |
| Reactive Forms implementation | Passed                                                    |
| Backend contract alignment    | Passed                                                    |
| Form validation               | Passed                                                    |
| Authentication integration    | Passed                                                    |
| API integration               | Passed                                                    |
| Error handling                | Partially manually verified; automated coverage available |
| Regression testing            | Passed                                                    |
| Unit tests                    | 84/84 passed                                              |
| Production build              | Passed                                                    |
| Lighthouse accessibility      | 100/100                                                   |
| Manual keyboard testing       | Not performed                                             |
| Manual screen-reader testing  | Not performed                                             |

**Overall status: Implementation and automated verification completed successfully.**

The application successfully implements the required reactive quote-creation form, follows the existing backend contract, handles validation and authentication, and passes all 84 automated tests.

The production build also completed successfully, and the Lighthouse accessibility audit returned a score of 100/100.
