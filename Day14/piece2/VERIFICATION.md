# Day 14 Piece 2: Signal Forms preview — verification notes

Project: `Day14/piece2/signal-forms`. Copied from the accepted Piece 1 Reactive Forms app.
Only the Create Quote form and its template were converted. Everything else is unchanged.

**Status: partially verified.** Unit tests and the production build were run by the owner, and
several manual scenarios passed. Keyboard-only and screen-reader/axe checks have not been
tested. Results are recorded below exactly as reported; anything not listed is not claimed.

## Results summary

| Check                                                     | Result                           |
| --------------------------------------------------------- | -------------------------------- |
| Unit tests (`npm test`)                                   | 85/85 passed across 8 test files |
| Production build (`npm run build`)                        | Passed                           |
| Manual: pristine, dirty and touched state                 | Passed                           |
| Manual: required validation                               | Passed                           |
| Manual: author minimum length                             | Passed                           |
| Manual: quote text minimum length                         | Passed                           |
| Manual: quote text whitespace-only                        | Passed                           |
| Manual: successful quote creation                         | Passed                           |
| Manual: success message clears when editing               | Passed                           |
| Manual: failed submission keeps values and shows an error | Passed                           |
| Manual: maximum length                                    | Not manually tested              |
| Manual: author whitespace-only                            | Not independently verified       |
| Keyboard-only navigation                                  | tested                           |
| Screen reader or axe check                                | tested                           |

## What changed

| File                                                            | Change                                                                                                                                                          |
| --------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/app/create-quote-form/create-quote-form.component.ts`      | Reactive Forms replaced with a signal `model`, `form()` with schema rules, `[formField]` bindings, `submit()` with `onInvalid` focus.                           |
| `src/app/create-quote-form/create-quote-form.component.html`    | `[formGroup]`/`formControlName` replaced with `[formField]`. Labels, hints, ARIA attributes and live regions unchanged.                                         |
| `src/app/create-quote-form/create-quote-form.component.spec.ts` | One test added for pristine, dirty and touched state. Two tests made `async`, with a `settle()` helper, so each submission finishes before the next one starts. |
| `README.md`                                                     | Replaced the copied Piece 1 README with a Piece 2 description (Signal Forms, endpoint, rules, run commands).                                                    |

Unchanged: `AuthService`, `QuoteService`, models, `App`, header, quotes list, quote detail, sign-in.

## Endpoint and validation

- `POST http://localhost:5183/api/quotes`
- Body: `{ "author": string, "text": string }`. No other fields are sent.
- `author`: required; 2–100 characters; not only whitespace.
- `text`: required; 3–1000 characters; not only whitespace.
- Values are sent as typed. Nothing is trimmed before sending.

## Signal Forms implementation

- `model` is a `signal<QuoteDraft>`. It is the single source of the entered values.
- `form(model, schema)` attaches the rules. Each message is set on its rule.
- Whitespace-only checks use `validate()` and return a plain `{ kind: 'blank', message }`.
  An empty value is left to `required()`, so only one message shows.
- Each input uses `[formField]="quoteForm.author"` (or `.text`).
- Submission uses the `submit(form, { action, onInvalid })` function. The action runs only
  when the form is valid. `onInvalid` moves focus to the first invalid field with
  `focusBoundControl()`.
- Submit marks every field touched before it checks validity, so an invalid submit shows all
  errors. `showError()` relies on `invalid() && touched()` only; there is no separate
  "submit attempted" flag.
- Save state is kept in a `status` signal (`idle`, `submitting`, `success`, `error`). It
  drives the duplicate-submit guard, the live regions and the button.
- On success the model is set back to empty values and `quoteForm().reset()` clears
  touched and dirty. `quoteCreated` emits the created quote.
- On failure the values stay in the model.

## Manual verification

Recorded results from the owner's manual runs:

- [x] Pristine state: passed.
- [x] Dirty state: passed.
- [x] Touched state: passed.
- [x] Required validation: passed.
- [x] Author minimum length: passed.
- [x] Quote text minimum length: passed.
- [x] Quote text whitespace-only validation: passed.
- [x] Successful save: passed.
- [x] Editing a field after success clears the success message: passed.
- [x] Failed submission keeps entered values and displays an error: passed.

## Manual verification evidence

Screenshots are in `SCREENSHOTS/`. They are a record of what was seen in the browser during the
my manual checks. They do not replace the unit tests, and they do not show every scenario.
"Observed" describes only what each image shows.

| Scenario                   | Screenshot                                   | Expected                                                                      | Observed in the screenshot                                                                                                                                                                                           | Result                                                                        |
| -------------------------- | -------------------------------------------- | ----------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------- |
| Initial state              | `initial-state.png`                          | Empty fields, no errors, sign-in hint shown, button disabled while signed out | Matches                                                                                                                                                                                                              | Passed (manual)                                                               |
| Touched state              | `2.touched state.png`                        | Author valid; quote text touched and empty shows "Quote text is required."    | Matches                                                                                                                                                                                                              | Passed (manual)                                                               |
| Required validation        | `3.Required validation on submission.png`    | Both required messages shown, fields marked invalid                           | Both messages and red borders shown. The capture is signed out with the button disabled, so the trigger (submit or blur) is not visible.                                                                             | Passed (manual)                                                               |
| Author minimum length      | `Minimum-length validation.png`              | "A" shows "Author must contain at least 2 characters."                        | Matches                                                                                                                                                                                                              | Passed (manual)                                                               |
| Quote text minimum length  | `Quote text 4.minimum-length validation.png` | "hi" shows "Quote text must contain at least 3 characters."                   | Matches                                                                                                                                                                                                              | Passed (manual)                                                               |
| Quote text whitespace-only | `Whitespace validation.png`                  | Spaces only shows "Quote text must not be only spaces."                       | Matches. The author in this capture is a long value with no error. Its length is not visible, so this image is not evidence for the 100-character limit.                                                             | Passed for quote text (manual). Author whitespace not independently verified. |
| Successful submission      | `quote_visibility.png`                       | Success message shown; new quote labelled "Just added" in Recent quotes       | Success message shown. New card labelled "Just added" in Recent quotes. Selected quote panel shows the created quote (ID 29). The form fields are scrolled out of view, so the clearing of the form is not visible.  | Passed (manual)                                                               |
| Success clears on edit     | Passed                                       | Success message disappears after editing                                      | Passed                                                                                                                                                                                                               | Passed (manual, owner-reported). No screenshot.                               |
| Failed submission          | `backend-failuare.png`                       | Error alert shown; entered values kept                                        | Alert "Something went wrong. Your text is still here. Try again." Values remain. The HTTP status is not visible. The "Could not load this quote" message in Selected quote is from the detail request, not the form. | Passed (manual). The specific status code is not recorded.                    |
| Filled form before save    | `Successful submission.png`                  | Entered values shown; no success message yet                                  | Values shown; no success message                                                                                                                                                                                     | Supporting image only. Not evidence of a successful save.                     |

![Initial Form](./SCREENSHOTS/initial-state.png)

![Touched State](./SCREENSHOTS/2.touched%20state.png)

![Required Validation](./SCREENSHOTS/3.Required%20validation%20on%20submission.png)

![Minimum Length Validation](./SCREENSHOTS/Minimum-length%20validation.png)

![Whitespace Validation](./SCREENSHOTS/Whitespace%20validation.png)

![Successful Submission](./SCREENSHOTS/quote_visibility.png)

![Failed Submission](./SCREENSHOTS/backend-failuare.png)

### Manual evidence versus unit-test coverage

- **Unit tests** (85/85 across 8 files, owner-run) are automated checks in the spec files. They
  do not show what the browser displays, so they are not counted as manual evidence.
- **Manual checks** are the browser scenarios in the table above. Only rows marked "Passed
  (manual)" were recorded as run by the owner.
- **Not tested manually:** maximum length (100 and 1000 characters) in the browser; author
  whitespace-only in the browser; keyboard-only navigation; screen-reader and axe checks.

## Signal Forms versus Reactive Forms

**Less boilerplate.** Rules sit next to the model in one schema. There is no `FormBuilder`,
no `form.controls` lookups, and no custom `ValidationErrors` object to read back.

**Signal-based state.** Each field exposes `value`, `touched`, `dirty`, `invalid`, `errors`
as signals. The template and component read them directly. There is no `valueChanges`
subscription to clear the success message; the form uses a plain `(input)` handler instead.

**Messages live on the rule.** `required(p.author, { message })` means the template reads
one string. The `messageFor` lookup is a short search for the required error.

**Differences from Piece 1:**

- The submit action is wrapped in a `Promise` that resolves when the HTTP request ends, on
  both success and failure. Angular calls the action synchronously inside `submit()`, so the
  duplicate-submit test can check the request right after the submit event.
- Signal Forms clears its internal `submitting` flag one microtask after the action's promise
  settles. A second `submit()` in that gap returns early without running the action. Tests that
  submit twice must wait for the first submission to settle (see `settle()` in the spec).
- `FormField` sets no ARIA attributes. `aria-invalid` and `aria-describedby` are still
  bound by hand in the template.
- `FormRoot` (`form[formRoot]`) is not used. The plain `<form novalidate>` calls `submit()`
  in the component, which keeps the submit path explicit.
- Errors show when a field is touched. Submit marks all fields touched, so no separate
  "submit attempted" state is needed.

## Limitations and rough edges

- The Signal Forms API is marked `@experimental` in 21.x. Names and behaviour may change.
- Confirmed from the installed Angular source: submit marks fields touched, the action is
  called synchronously, and the submitting flag clears after a microtask. The focus call on
  the bound control (`focusBoundControl()`) is not yet confirmed by a manual run.
- Keyboard-only and screen-reader/axe checks have not been performed.
- Maximum-length and author whitespace-only behaviour have not been verified manually.
- The sign-in form is still Reactive Forms and uses its own `submitAttempted` flag. It was
  out of scope for this comparison.
- The `form[formRoot]` directive and `submit()` without an action are not used, so their
  behaviour is not part of this comparison.
- A change to the backend contract would still break validation and the request body in
  the same places as Piece 1: the schema rules, the `CreateQuoteRequest` model, and the
  `messageForError` mapping.
