import { Component, inject, output, signal } from '@angular/core';
import {
  FormField,
  form,
  maxLength,
  minLength,
  required,
  submit,
  validate,
} from '@angular/forms/signals';
import { Quote } from '../models/quote';
import { CreateQuoteRequest } from '../models/requests';
import { ApiError, firstFieldMessage } from '../services/api-error';
import { AuthService } from '../services/auth.service';
import { QuoteService } from '../services/quote.service';

type FieldName = 'author' | 'text';
type SubmitStatus = 'idle' | 'submitting' | 'success' | 'error';

interface QuoteDraft {
  author: string;
  text: string;
}

const EMPTY_DRAFT: QuoteDraft = { author: '', text: '' };

// Rejects values made only of spaces. Empty values are left to required(), so only one message shows.
function notBlank(value: string, message: string): { kind: 'blank'; message: string } | undefined {
  return value.length > 0 && value.trim().length === 0 ? { kind: 'blank', message } : undefined;
}

@Component({
  selector: 'app-create-quote-form',
  imports: [FormField],
  templateUrl: './create-quote-form.component.html',
})
export class CreateQuoteFormComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly auth = inject(AuthService);

  // Emits the saved quote. The parent shows the list page that contains it.
  readonly quoteCreated = output<Quote>();

  // The model is the single source of the entered values. The form reads and writes it.
  protected readonly model = signal<QuoteDraft>({ ...EMPTY_DRAFT });

  // Same limits as the API: author 2–100 characters, text 3–1000 characters, raw values.
  // Each message is attached to its rule, so the template shows the rule's own message.
  protected readonly quoteForm = form(this.model, p => {
    required(p.author, { message: 'Author is required.' });
    validate(p.author, ({ value }) =>
      notBlank(value(), 'Author must not be only spaces.'),
    );
    minLength(p.author, 2, { message: 'Author must contain at least 2 characters.' });
    maxLength(p.author, 100, { message: 'Author must contain no more than 100 characters.' });

    required(p.text, { message: 'Quote text is required.' });
    validate(p.text, ({ value }) =>
      notBlank(value(), 'Quote text must not be only spaces.'),
    );
    minLength(p.text, 3, { message: 'Quote text must contain at least 3 characters.' });
    maxLength(p.text, 1000, { message: 'Quote text must contain no more than 1000 characters.' });
  });

  protected readonly isSignedIn = this.auth.isSignedIn;
  protected readonly status = signal<SubmitStatus>('idle');
  protected readonly submitError = signal('');

  // Shows an error once the field is touched. Signal Forms marks every field touched when a submit
  // is attempted, so an invalid submit shows all of its errors.
  protected showError(name: FieldName): boolean {
    const state = this.quoteForm[name]();
    return state.invalid() && state.touched();
  }

  // The hint is always in the page, so the reference is always valid.
  // The error id is added only while the error is shown.
  protected describedBy(name: FieldName): string {
    return this.showError(name) ? `${name}-hint ${name}-error` : `${name}-hint`;
  }

  // The message of the required rule wins over other messages, so an empty field shows "required".
  protected messageFor(name: FieldName): string {
    const errors = this.quoteForm[name]().errors();
    const first = errors.find(error => error.kind === 'required') ?? errors[0];
    return first?.message ?? '';
  }

  // Editing a field after a save removes the success message. Programmatic resets do not trigger this.
  protected clearSuccess(): void {
    if (this.status() === 'success') {
      this.status.set('idle');
    }
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();

    // A second submit while a request is running is ignored.
    if (this.status() === 'submitting') {
      return;
    }

    // A new attempt clears the previous result, so a success or server-error message never
    // stays on screen next to new validation messages.
    this.status.set('idle');
    this.submitError.set('');

    void submit(this.quoteForm, {
      action: () => this.save(),
      onInvalid: () => this.focusFirstInvalid(),
    });
  }

  // Runs only when the form is valid. It resolves when the request has finished, so the
  // submit call knows when the form is free again.
  private save(): Promise<void> {
    if (!this.isSignedIn()) {
      this.status.set('error');
      this.submitError.set('Sign in before you create a quote.');
      return Promise.resolve();
    }

    // The model holds the values exactly as typed. Nothing is trimmed here.
    const request: CreateQuoteRequest = { author: this.model().author, text: this.model().text };
    this.status.set('submitting');

    return new Promise<void>(resolve => {
      this.quoteService.createQuote(request).subscribe({
        next: created => {
          // Clear the form only after the API has accepted the quote.
          this.model.set({ ...EMPTY_DRAFT });
          this.quoteForm().reset();
          this.status.set('success');
          this.quoteCreated.emit(created);
          resolve();
        },
        error: (error: unknown) => {
          // The entered values stay in the form so the user can retry.
          this.status.set('error');
          this.submitError.set(this.messageForError(error));
          resolve();
        },
      });
    });
  }

  // The service passes failures on as ApiError. A 400 adds the first field message the API sent, if any.
  private messageForError(error: unknown): string {
    const status = error instanceof ApiError ? error.status : 0;
    switch (status) {
      case 400: {
        const detail = error instanceof ApiError ? firstFieldMessage(error) : undefined;
        return detail
          ? `The server rejected this quote. ${detail}`
          : 'The server rejected this quote. Check the values and try again.';
      }
      case 401:
        return 'Your session has expired. Sign in again.';
      case 403:
        return 'Your account is not allowed to create quotes.';
      default:
        return 'Something went wrong. Your text is still here. Try again.';
    }
  }

  // Moves focus to the first invalid field, as the Reactive Forms version did.
  private focusFirstInvalid(): void {
    if (this.quoteForm.author().invalid()) {
      this.quoteForm.author().focusBoundControl();
    } else if (this.quoteForm.text().invalid()) {
      this.quoteForm.text().focusBoundControl();
    }
  }
}
