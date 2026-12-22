import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { Quote } from '../models/quote';
import { CreateQuoteRequest } from '../models/requests';
import { AuthService } from '../services/auth.service';
import { QuoteService } from '../services/quote.service';

type FieldName = 'author' | 'text';
type SubmitStatus = 'idle' | 'submitting' | 'success' | 'error';

// Rejects values made only of spaces. Empty values are left to Validators.required.
// Length checks use the raw value, because the API validates raw values and trims only when saving.
function notBlank(control: AbstractControl): ValidationErrors | null {
  const value = control.value;
  return typeof value === 'string' && value.length > 0 && value.trim().length === 0
    ? { blank: true }
    : null;
}

@Component({
  selector: 'app-create-quote-form',
  imports: [ReactiveFormsModule],
  templateUrl: './create-quote-form.component.html',
})
export class CreateQuoteFormComponent {
  private readonly quoteService = inject(QuoteService);
  private readonly auth = inject(AuthService);
  private readonly fb = inject(FormBuilder);

  // Emits the saved quote. The parent shows the list page that contains it.
  readonly quoteCreated = output<Quote>();

  private readonly authorInput = viewChild.required<ElementRef<HTMLInputElement>>('authorInput');
  private readonly textInput = viewChild.required<ElementRef<HTMLTextAreaElement>>('textInput');

  // Same limits as the API: author 2–100 characters, text 3–1000 characters, both raw.
  protected readonly form = this.fb.nonNullable.group({
    author: ['', [Validators.required, notBlank, Validators.minLength(2), Validators.maxLength(100)]],
    text: ['', [Validators.required, notBlank, Validators.minLength(3), Validators.maxLength(1000)]],
  });

  protected readonly isSignedIn = this.auth.isSignedIn;
  protected readonly status = signal<SubmitStatus>('idle');
  protected readonly submitError = signal('');
  protected readonly submitAttempted = signal(false);

  constructor() {
    // Editing either field after a save removes the success message, so it does not stay on screen.
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      if (this.status() === 'success') {
        this.status.set('idle');
      }
    });
  }

  protected showError(name: FieldName): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitAttempted());
  }

  // The hint is always in the page, so the reference is always valid.
  // The error id is added only while the error is shown.
  protected describedBy(name: FieldName): string {
    return this.showError(name) ? `${name}-hint ${name}-error` : `${name}-hint`;
  }

  protected messageFor(name: FieldName): string {
    const errors: ValidationErrors = this.form.controls[name].errors ?? {};
    const label = name === 'author' ? 'Author' : 'Quote text';
    const [min, max] = name === 'author' ? [2, 100] : [3, 1000];

    if (errors['required']) return `${label} is required.`;
    if (errors['blank']) return `${label} must not be only spaces.`;
    if (errors['minlength']) return `${label} must contain at least ${min} characters.`;
    if (errors['maxlength']) return `${label} must contain no more than ${max} characters.`;
    return '';
  }

  protected submit(): void {
    this.submitAttempted.set(true);

    // A second submit while a request is running is ignored.
    if (this.status() === 'submitting') {
      return;
    }

    // A new attempt clears the previous result, so a success or server-error message never
    // stays on screen next to new validation messages.
    this.status.set('idle');
    this.submitError.set('');

    if (this.form.invalid) {
      this.focusFirstInvalid();
      return;
    }

    if (!this.isSignedIn()) {
      this.status.set('error');
      this.submitError.set('Sign in before you create a quote.');
      return;
    }

    // getRawValue returns the values exactly as typed. Nothing is trimmed here.
    const request: CreateQuoteRequest = this.form.getRawValue();
    this.status.set('submitting');
    this.submitError.set('');

    this.quoteService.createQuote(request).subscribe({
      next: created => {
        // Clear the form only after the API has accepted the quote.
        this.form.reset();
        this.submitAttempted.set(false);
        this.status.set('success');
        this.quoteCreated.emit(created);
      },
      error: (error: unknown) => this.handleError(error),
    });
  }

  private handleError(error: unknown): void {
    const status = error instanceof HttpErrorResponse ? error.status : 0;

    // A 401 here means the session could not be renewed. AuthService has already cleared it.
    // The entered values stay in the form so the user can sign in again and retry.
    this.status.set('error');
    this.submitError.set(this.messageForStatus(status));
  }

  private messageForStatus(status: number): string {
    switch (status) {
      case 400:
        return 'The server rejected this quote. Check the values and try again.';
      case 401:
        return 'Your session has expired. Sign in again.';
      case 403:
        return 'Your account is not allowed to create quotes.';
      default:
        return 'Something went wrong. Your text is still here. Try again.';
    }
  }

  private focusFirstInvalid(): void {
    if (this.form.controls.author.invalid) {
      this.authorInput().nativeElement.focus();
    } else if (this.form.controls.text.invalid) {
      this.textInput().nativeElement.focus();
    }
  }
}
