import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { AuthService } from '../services/auth.service';
import { CreateQuoteFormComponent } from './create-quote-form.component';

const CREATE_URL = 'http://localhost:5183/api/quotes';
const LOGIN_URL = 'http://localhost:5183/api/auth/login';
const REFRESH_URL = 'http://localhost:5183/api/auth/refresh';

const VALID_TEXT = 'A valid quote.';

const createdQuote: Quote = {
  id: 10,
  author: 'Bob',
  text: VALID_TEXT,
  createdByUserId: 'user-1',
  createdAt: '2026-12-22T00:00:00+00:00',
};

describe('CreateQuoteFormComponent', () => {
  let fixture: ComponentFixture<CreateQuoteFormComponent>;
  let httpMock: HttpTestingController;
  let auth: AuthService;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const byId = (id: string): HTMLElement | null => element().querySelector<HTMLElement>(`#${id}`);

  // Types into an input or textarea and runs change detection.
  function type(id: string, value: string): void {
    const input = byId(id) as HTMLInputElement | HTMLTextAreaElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  // Moves focus out of a field, which marks it as touched.
  function blur(id: string): void {
    byId(id)?.dispatchEvent(new Event('blur'));
    fixture.detectChanges();
  }

  // Submits the form the way the browser does when the submit button is pressed.
  function submit(): void {
    element().querySelector('form')?.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();
  }

  // Waits for the microtasks that follow a completed request. Signal Forms' submit() clears its
  // `submitting` state in a `finally` block after the action's promise settles. Until then, a new
  // submit() call returns early without running the action.
  const settle = (): Promise<void> => new Promise(resolve => setTimeout(resolve));

  // Signs the service in through the login request.
  function signIn(): void {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CreateQuoteFormComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    fixture = TestBed.createComponent(CreateQuoteFormComponent);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows required messages and sends no request when the empty form is submitted', () => {
    signIn();
    submit();

    expect(byId('author-error')?.textContent).toContain('Author is required.');
    expect(byId('text-error')?.textContent).toContain('Quote text is required.');
    httpMock.expectNone(CREATE_URL);
  });

  it('accepts author lengths 2 to 100 and rejects 1 and 101 characters', () => {
    signIn();
    const cases: [string, boolean][] = [
      ['A', true],
      ['AB', false],
      ['A'.repeat(100), false],
      ['A'.repeat(101), true],
    ];

    for (const [value, expectError] of cases) {
      type('quote-author', value);
      blur('quote-author');
      expect(byId('author-error') !== null).toBe(expectError);
    }
  });

  it('accepts text lengths 3 to 1000 and rejects 2 and 1001 characters', () => {
    signIn();
    const cases: [string, boolean][] = [
      ['ab', true],
      ['abc', false],
      ['x'.repeat(1000), false],
      ['x'.repeat(1001), true],
    ];

    for (const [value, expectError] of cases) {
      type('quote-text', value);
      blur('quote-text');
      expect(byId('text-error') !== null).toBe(expectError);
    }
  });

  it('rejects whitespace-only values with a specific message', () => {
    signIn();
    type('quote-author', '     ');
    blur('quote-author');
    type('quote-text', '   ');
    blur('quote-text');

    expect(byId('author-error')?.textContent).toContain('Author must not be only spaces.');
    expect(byId('text-error')?.textContent).toContain('Quote text must not be only spaces.');
  });

  it('sends the values as typed, without trimming, and shows the success status', () => {
    signIn();
    type('quote-author', '  Bob  ');
    type('quote-text', VALID_TEXT);

    submit();

    const request = httpMock.expectOne(CREATE_URL);
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-access-token');
    expect(request.request.body).toEqual({ author: '  Bob  ', text: VALID_TEXT });
    request.flush(createdQuote);
    fixture.detectChanges();

    expect(element().querySelector('[role="status"]')?.textContent).toContain('Quote created.');
  });

  it('clears the form and emits quoteCreated once after a successful save', () => {
    signIn();
    const emitted = vi.fn();
    fixture.componentInstance.quoteCreated.subscribe(emitted);

    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);
    submit();
    httpMock.expectOne(CREATE_URL).flush(createdQuote);
    fixture.detectChanges();

    expect(emitted).toHaveBeenCalledOnce();
    expect((byId('quote-author') as HTMLInputElement).value).toBe('');
    expect((byId('quote-text') as HTMLTextAreaElement).value).toBe('');
  });

  it('sends only one request when the form is submitted twice', () => {
    signIn();
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);

    submit();
    submit();

    // expectOne fails if there is more than one request.
    const request = httpMock.expectOne(CREATE_URL);
    fixture.detectChanges();
    expect(
      (element().querySelector('button[type="submit"]') as HTMLButtonElement).disabled,
    ).toBe(true);

    request.flush(createdQuote);
  });

  it('keeps the entered values after a 400, 403 or 500 response and shows a message', async () => {
    signIn();
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);

    const cases: [number, string][] = [
      [400, 'The server rejected this quote.'],
      [403, 'Your account is not allowed to create quotes.'],
      [500, 'Something went wrong.'],
    ];

    for (const [status, message] of cases) {
      submit();
      httpMock
        .expectOne(CREATE_URL)
        .flush('error', { status, statusText: 'Error' });
      // Let the failed submission settle before the next attempt.
      await settle();
      fixture.detectChanges();

      expect(element().querySelector('[role="alert"]')?.textContent).toContain(message);
      expect((byId('quote-author') as HTMLInputElement).value).toBe('Bob');
      expect((byId('quote-text') as HTMLTextAreaElement).value).toBe(VALID_TEXT);
    }
  });

  it('on 401 shows the session-expired message after a failed refresh and keeps the entered values', () => {
    signIn();
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);
    submit();

    httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    // AuthService tries one refresh. The refresh is rejected, so the session is cleared.
    httpMock.expectOne(REFRESH_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain(
      'Your session has expired. Sign in again.',
    );
    expect(auth.isSignedIn()).toBe(false);
    expect(byId('sign-in-required')).not.toBeNull();
    expect((byId('quote-author') as HTMLInputElement).value).toBe('Bob');
    expect((byId('quote-text') as HTMLTextAreaElement).value).toBe(VALID_TEXT);
  });

  it('on 401 refreshes once, retries the quote with the new token and reports success', () => {
    signIn();
    const emitted = vi.fn();
    fixture.componentInstance.quoteCreated.subscribe(emitted);
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);
    submit();

    httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    httpMock.expectOne(REFRESH_URL).flush({
      access_token: 'new-access-token',
      refresh_token: 'new-refresh-token',
      expires_in: 900,
    });
    const retry = httpMock.expectOne(CREATE_URL);
    expect(retry.request.headers.get('Authorization')).toBe('Bearer new-access-token');
    retry.flush(createdQuote);
    fixture.detectChanges();

    expect(emitted).toHaveBeenCalledOnce();
    expect(element().querySelector('[role="status"]')?.textContent).toContain('Quote created.');
    expect(auth.isSignedIn()).toBe(true);
  });

  it('clears the success message when the user edits a field after a save', () => {
    signIn();
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);
    submit();
    httpMock.expectOne(CREATE_URL).flush(createdQuote);
    fixture.detectChanges();
    expect(element().querySelector('[role="status"]')?.textContent).toContain('Quote created.');

    type('quote-author', 'Bobby');

    expect(element().querySelector('[role="status"]')?.textContent).not.toContain('Quote created.');
  });

  it('a new invalid submit clears the success message and shows only validation messages', async () => {
    signIn();
    type('quote-author', 'Bob');
    type('quote-text', VALID_TEXT);
    submit();
    httpMock.expectOne(CREATE_URL).flush(createdQuote);
    // Let the successful submission settle before the next attempt.
    await settle();
    fixture.detectChanges();

    // The form was reset after the save, so this submit is invalid.
    submit();

    expect(element().querySelector('[role="status"]')?.textContent).not.toContain('Quote created.');
    expect(element().querySelector('[role="alert"]')?.textContent?.trim()).toBe('');
    expect(byId('author-error')?.textContent).toContain('Author is required.');
    httpMock.expectNone(CREATE_URL);
  });

  it('starts pristine and untouched, and becomes dirty and touched after input and blur', () => {
    // Signal Forms field state. Read through a narrow type because the member is protected.
    const author = () =>
      (fixture.componentInstance as unknown as {
        quoteForm: { author: () => { dirty(): boolean; touched(): boolean } };
      }).quoteForm.author();

    signIn();
    expect(author().dirty()).toBe(false);
    expect(author().touched()).toBe(false);

    type('quote-author', 'Bob');
    blur('quote-author');

    expect(author().dirty()).toBe(true);
    expect(author().touched()).toBe(true);
  });

  it('disables the submit button and explains the need to sign in when signed out', () => {
    const button = element().querySelector('button[type="submit"]') as HTMLButtonElement;

    expect(button.disabled).toBe(true);
    expect(byId('sign-in-required')?.textContent).toContain('Sign in from the header');
  });

  it('moves focus to the first invalid field after an unsuccessful submit', () => {
    signIn();
    submit();

    expect(document.activeElement).toBe(byId('quote-author'));
  });

  it('moves focus to the text field when only the text is invalid', () => {
    signIn();
    type('quote-author', 'Bob');
    submit();

    expect(document.activeElement).toBe(byId('quote-text'));
  });

  it('sets aria-invalid and aria-describedby, and every referenced id exists', () => {
    signIn();
    submit();

    const author = byId('quote-author') as HTMLInputElement;
    expect(author.getAttribute('aria-invalid')).toBe('true');
    const describedBy = (author.getAttribute('aria-describedby') ?? '').split(' ');
    expect(describedBy).toEqual(['author-hint', 'author-error']);
    for (const id of describedBy) {
      expect(byId(id)).not.toBeNull();
    }

    // Labels are associated with their inputs.
    expect(element().querySelector('label[for="quote-author"]')).not.toBeNull();
    expect(element().querySelector('label[for="quote-text"]')).not.toBeNull();
  });

  it('removes aria-invalid and the error reference when the field becomes valid', () => {
    signIn();
    submit();
    type('quote-author', 'Bob');

    const author = byId('quote-author') as HTMLInputElement;
    expect(author.getAttribute('aria-invalid')).toBeNull();
    expect(author.getAttribute('aria-describedby')).toBe('author-hint');
    expect(byId('author-error')).toBeNull();
  });

  it('always renders the live regions so new messages are announced', () => {
    expect(element().querySelector('[role="status"]')).not.toBeNull();
    expect(element().querySelector('[role="alert"]')).not.toBeNull();
  });
});
