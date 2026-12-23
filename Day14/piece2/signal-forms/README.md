# Quote Create Form (Day 14, Piece 2): Signal Forms preview

The Piece 1 app with its **Create a quote** form converted from Reactive Forms to Angular
**Signal Forms** (`@angular/forms/signals`). Everything else is unchanged. This is a comparison
exercise, not a new application.

> **Experimental.** Signal Forms is marked `@experimental` in Angular 21 (21.2.x typings).
> Names and behaviour may change in later releases.

## Application screenshots

Captured from the running app during manual checks. For the scenario mapping, see
[VERIFICATION.md](../VERIFICATION.md).

**Initial state.** Signed out: empty fields, no error messages, submit button disabled.

![Initial state](../SCREENSHOTS/initial-state.png)

**Touched state.** Quote text was touched and left empty, so "Quote text is required." shows.

![Touched state](../SCREENSHOTS/2.touched%20state.png)

**Required validation.** Both fields empty after submit; each shows its required message.

![Required validation on submission](../SCREENSHOTS/3.Required%20validation%20on%20submission.png)

**Author minimum length.** Author "A" shows "Author must contain at least 2 characters."

![Minimum-length validation](../SCREENSHOTS/Minimum-length%20validation.png)

**Quote text minimum length.** Quote text "hi" shows "Quote text must contain at least 3 characters."

![Quote text 4.minimum-length validation](../SCREENSHOTS/Quote%20text%204.minimum-length%20validation.png)

**Whitespace validation.** Quote text of spaces only shows "Quote text must not be only spaces."

![Whitespace validation](../SCREENSHOTS/Whitespace%20validation.png)

**Form filled before submit.** Signed in, fields filled, no success message yet.

![Successful submission (form filled)](../SCREENSHOTS/Successful%20submission.png)

**Successful submission.** "Quote created. It is shown in Recent quotes." appears, and the new
quote is labelled "Just added" in Recent quotes.

![Quote visibility](../SCREENSHOTS/quote_visibility.png)

**Failed submission.** Signed in, the server error "Something went wrong. Your text is still
here. Try again." shows, and the entered values stay in the form.

![Backend failure](../SCREENSHOTS/backend-failuare.png)

## Quote endpoint and request

`POST http://localhost:5183/api/quotes`

```json
{ "author": "Bob", "text": "Hello there" }
```

Only these two fields are accepted. The server generates the ID, creator and creation time.
Values are sent exactly as typed. Nothing is trimmed before sending; the API trims on save.

## Validation rules

| Field      | Rules                                            |
| ---------- | ------------------------------------------------ |
| Author     | required; 2–100 characters; not only whitespace  |
| Quote text | required; 3–1000 characters; not only whitespace |

## How the form is built

- `model` is a `signal<QuoteDraft>` holding the entered values.
- `form(model, schema)` attaches the rules. Each rule carries its own message.
- Each input is bound with `[formField]="quoteForm.author"` (or `.text`).
- `submit(form, { action, onInvalid })` runs the action only when the form is valid.
  `onInvalid` moves focus to the first invalid field.
- Submit marks every field touched, so an error shows once its field is touched or a submit
  has been attempted.
- A `status` signal (`idle`, `submitting`, `success`, `error`) drives the duplicate-submit guard,
  the live regions and the button. HTTP errors are shown through `status` and `submitError`.
  A failed request keeps the entered values; a successful one resets the form and emits `quoteCreated`.

The sign-in form still uses Reactive Forms. Authentication, `QuoteService` and the models are
unchanged; see the [Piece 1 README](../../piece1/quote-create-form/README.md) for the sign-in and
token flow.

## Running

```
npm install
npm start        # http://localhost:4200
npm test         # Vitest, via ng test
npm run build    # production build
```

The Quotes API must be running on `http://localhost:5183`, with the CORS policy that allows
`http://localhost:4200` (see Piece 1).

## Key files

- `src/app/create-quote-form/` — the Signal Forms create form (component and template).
- `src/app/sign-in/` — sign-in form (still Reactive Forms).
- `src/app/services/` — authentication and quote API calls (unchanged from Piece 1).

## Verification

Unit tests (85/85 across 8 files) and the production build passed in the owner's runs. Several
manual scenarios passed. Keyboard-only and screen-reader/axe checks have not been tested. See
[VERIFICATION.md](../VERIFICATION.md) for the results and the screenshot evidence.
