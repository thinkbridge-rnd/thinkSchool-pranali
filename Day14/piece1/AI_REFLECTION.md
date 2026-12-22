# AI Reflection – Day 14: Reactive Forms and Accessibility

For this assignment, I used AI assistance to understand and implement an Angular Reactive Form for creating quotes using the existing ASP.NET Core API.

One important thing I learned was the importance of checking the actual backend API contract before implementing frontend validation. The create-quote endpoint accepts only two fields: `author` and `text`. The author must contain between 2 and 100 characters, while the quote text must contain between 3 and 1000 characters. Both fields are required and cannot contain only whitespace. Matching these rules on the frontend helps prevent invalid requests from reaching the backend.

AI helped me review the form implementation, validation logic, accessibility attributes and error-handling behaviour. I also learned how labels, `aria-invalid`, `aria-describedby` and focus management improve the experience for users who rely on assistive technologies.

During testing, I identified a concrete issue: the success message remained visible even when a user started another submission with invalid data. The form status was not being reset after a successful submission. With AI assistance, I corrected this by clearing the success state when the user edits the form or starts another submission. I also added tests to verify both behaviours.

Another useful learning experience was reviewing the quote-detail error handling. The existing implementation already handled recovery correctly, so a regression test was added without unnecessarily changing the component.

The final test suite passed all 84 tests across 8 test files, and the production build completed successfully. Lighthouse also reported an accessibility score of 100/100. However, manual keyboard and screen-reader testing was not performed.

I learned that AI-generated code should not be accepted without reviewing its assumptions and testing its behaviour. If the backend contract changes, frontend validators, request models, error messages and related tests may also need updating.
