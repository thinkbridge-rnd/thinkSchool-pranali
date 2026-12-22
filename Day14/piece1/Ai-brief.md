We have completed Day 14, Piece 1: Reactive Forms + Accessibility.

I need you to prepare the final submission documentation for this assignment.

**Project location:**
`Day14/piece1/quote-create-form`

### 1. Assignment requirements

The task was to build a reactive create-a-quote form against the existing Week 1 ASP.NET Core API.

The assignment required:

- Reactive Forms.
- Validation based on the actual POST quote API contract.
- Associated labels.
- `aria-invalid` and `aria-describedby` for validation errors.
- Keyboard-operable controls.
- Moving focus to the first invalid field on submission.
- Handling empty, invalid, submitting and server-error states.
- Accessibility verification using keyboard/screen-reader testing or axe.
- Identifying at least one incorrect assumption or concrete bug and fixing it.
- Explaining what would break if the API quote contract changed.

### 2. Actual API contract

Endpoint: `POST /api/quotes`

Request body:

```json
{
  "author": "Bob",
  "text": "Hello there"
}
```

Validation:

- `author`: required, 2–100 characters, cannot contain only whitespace.
- `text`: required, 3–1000 characters, cannot contain only whitespace.
- No additional request fields.
- The backend generates ID, CreatedByUserId and CreatedAt.

### 3. Implementation details

Inspect the actual source code before documenting.

The implementation includes:

- Angular Reactive Forms.
- Custom validation matching the backend contract.
- Accessible labels and ARIA attributes.
- Focus management for invalid submissions.
- Duplicate-submission prevention.
- API error handling.
- Authentication using the existing backend login, refresh-token and logout endpoints.
- Success and error feedback.
- Refreshing the recent quotes list after successful creation.

Do not assume these details without checking the implementation.

### 4. Actual verification results

These are the results I personally ran:

**Production build**

- Command: `npm run build`
- Result: PASS
- Initial bundle size: 220.24 kB
- Build completed successfully.

**Unit tests**

- Command: `npm test`
- Test files: 8 passed.
- Total tests: 84 passed.
- Failed tests: 0.

**Browser verification**

- Empty form validation: verified.
- Invalid author and quote text: verified.
- Successful quote creation: verified.
- Success message disappears when editing after a successful submission: verified.
- Success message disappears when a new invalid submission occurs: verified.
- Quote creation and recent quotes refresh: verified.
- Server-error handling: previously exercised.

**Accessibility**

- Lighthouse Accessibility score: 100/100.
- Lighthouse automated accessibility scan completed.
- Manual keyboard navigation and screen-reader testing were NOT performed.
- Do not claim that manual accessibility testing was completed.

### 5. Concrete bug identified and fixed

The success message remained visible after a successful submission, even when the user started another invalid submission.

Root cause:
The status remained `success` and was not reset when the user edited the form or attempted another submission.

Fix:

- Reset the status to `idle` at the beginning of a new submission attempt.
- Clear the server-error message.
- Subscribe to form value changes and clear the success state when the user edits the form.
- Added tests for both behaviours.

A second issue involving quote-detail error recovery was investigated. The existing implementation already handled recovery correctly through `switchMap`; a regression test was added without changing the component implementation.

### 6. Files to prepare

Create or update these files inside the Day 14 project:

**A. VERIFICATION.md**

Document:

- What was tested.
- Exact verification steps.
- Expected and actual results.
- Unit test results.
- Production build results.
- Lighthouse accessibility result.
- The manual accessibility checks that were not performed.
- The concrete bug identified and fixed.
- Remaining limitations.

**B. AI_REFLECTION.md**

Prepare a reflection covering:

- How AI assisted in building and reviewing the form.
- How the actual backend contract was used instead of inventing fields or validation rules.
- The incorrect assumption or bug identified.
- How the bug was corrected and tested.
- What I learned about Reactive Forms and accessibility.
- What could break if the backend contract changes.

Keep the reflection natural and understandable for a junior developer. Do not invent personal experiences or claim activities I did not perform. Mark it as a draft for my personal review.

### 7. Strict instructions

- Inspect the existing project and documentation before making changes.
- Do not modify application source code.
- Do not modify backend code.
- Do not modify package.json or package-lock.json.
- Do not install dependencies.
- Do not run builds, tests or application commands.
- Do not perform any Git operations.
- Do not create commits, branches or PRs.
- Only create or update the two documentation files requested above.
- Do not invent screenshots or verification evidence.
- Keep the documentation accurate and concise.

After completing the documentation, report:

1. Files created or updated.
2. A summary of their contents.
3. Any missing evidence or unresolved requirements.
4. Whether the documentation accurately reflects the current implementation.

After your review, identify any unnecessary complexity or overengineering and recommend the simplest approach that satisfies the task requirements.
