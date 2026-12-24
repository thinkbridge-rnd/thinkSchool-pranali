import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../services/auth.service';

type SignInStatus = 'idle' | 'submitting' | 'success' | 'error';

@Component({
  selector: 'app-sign-in',
  imports: [ReactiveFormsModule],
  templateUrl: './sign-in.component.html',
  styleUrl: './sign-in.component.css',
})
export class SignInComponent {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(FormBuilder);

  // Emits after a successful sign-in. The header closes the panel.
  readonly signedIn = output<void>();

  protected readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected readonly status = signal<SignInStatus>('idle');
  protected readonly errorMessage = signal('');
  protected readonly submitAttempted = signal(false);

  protected showError(name: 'email' | 'password'): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitAttempted());
  }

  protected describedBy(name: 'email' | 'password'): string | null {
    return this.showError(name) ? `sign-in-${name}-error` : null;
  }

  protected submit(): void {
    this.submitAttempted.set(true);

    // A second submit while a request is running is ignored.
    if (this.status() === 'submitting' || this.form.invalid) {
      return;
    }

    const { email, password } = this.form.getRawValue();
    this.status.set('submitting');
    this.errorMessage.set('');

    this.auth.login(email, password).subscribe({
      next: () => {
        // Clear the form so the password does not stay on the page.
        this.form.reset();
        this.submitAttempted.set(false);
        this.status.set('success');
        this.signedIn.emit();
      },
      error: (error: unknown) => {
        this.status.set('error');
        this.errorMessage.set(
          error instanceof HttpErrorResponse && error.status === 401
            ? 'Email or password is incorrect.'
            : 'Sign-in failed. Try again.',
        );
      },
    });
  }
}
