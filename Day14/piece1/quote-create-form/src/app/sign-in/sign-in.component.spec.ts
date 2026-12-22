import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../services/auth.service';
import { SignInComponent } from './sign-in.component';

const LOGIN_URL = 'http://localhost:5183/api/auth/login';

describe('SignInComponent', () => {
  let fixture: ComponentFixture<SignInComponent>;
  let httpMock: HttpTestingController;
  let auth: AuthService;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const byId = (id: string): HTMLElement | null => element().querySelector<HTMLElement>(`#${id}`);

  function type(id: string, value: string): void {
    const input = byId(id) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit(): void {
    element().querySelector('form')?.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SignInComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    fixture = TestBed.createComponent(SignInComponent);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows required messages and sends no request when the empty form is submitted', () => {
    submit();

    expect(byId('sign-in-email-error')?.textContent).toContain('Enter your email address.');
    expect(byId('sign-in-password-error')?.textContent).toContain('Enter your password.');
    httpMock.expectNone(LOGIN_URL);
  });

  it('ignores a second submit while the login request is running', () => {
    type('sign-in-email', 'user@example.com');
    type('sign-in-password', 'test-password');

    submit();
    submit();

    // expectOne fails if there is more than one request.
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
  });

  it('on success emits signedIn, clears the form and keeps the token out of browser storage', () => {
    const signedIn = vi.fn();
    fixture.componentInstance.signedIn.subscribe(signedIn);

    type('sign-in-email', 'user@example.com');
    type('sign-in-password', 'test-password');
    submit();

    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();

    expect(signedIn).toHaveBeenCalledOnce();
    expect(auth.isSignedIn()).toBe(true);
    expect((byId('sign-in-email') as HTMLInputElement).value).toBe('');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('rejects a malformed email with the email message', () => {
    type('sign-in-email', 'not-an-email');
    type('sign-in-password', 'test-password');
    submit();

    expect(byId('sign-in-email-error')?.textContent).toContain('Enter your email address.');
    httpMock.expectNone(LOGIN_URL);
  });

  it('shows "Email or password is incorrect." on 401 and keeps the email', () => {
    type('sign-in-email', 'user@example.com');
    type('sign-in-password', 'wrong');
    submit();

    httpMock.expectOne(LOGIN_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain(
      'Email or password is incorrect.',
    );
    expect(auth.isSignedIn()).toBe(false);
    expect((byId('sign-in-email') as HTMLInputElement).value).toBe('user@example.com');
  });

  it('shows the generic message for other failures', () => {
    type('sign-in-email', 'user@example.com');
    type('sign-in-password', 'test-password');
    submit();

    httpMock
      .expectOne(LOGIN_URL)
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain(
      'Sign-in failed. Try again.',
    );
  });

  it('links each error to its field with aria-describedby and aria-invalid', () => {
    submit();

    const email = byId('sign-in-email') as HTMLInputElement;
    expect(email.getAttribute('aria-invalid')).toBe('true');
    expect(email.getAttribute('aria-describedby')).toBe('sign-in-email-error');
    expect(byId('sign-in-email-error')).not.toBeNull();
    expect(element().querySelector('label[for="sign-in-email"]')).not.toBeNull();
    expect(element().querySelector('label[for="sign-in-password"]')).not.toBeNull();
  });
});
