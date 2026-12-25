import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { AuthService } from './auth.service';
import { QuoteService } from './quote.service';

const LIST_URL = 'http://localhost:5183/api/quotes?page=1&size=11';
const DETAIL_URL = 'http://localhost:5183/api/quotes/1';
const CREATE_URL = 'http://localhost:5183/api/quotes';
const LOGIN_URL = 'http://localhost:5183/api/auth/login';
const REFRESH_URL = 'http://localhost:5183/api/auth/refresh';
const LOGOUT_URL = 'http://localhost:5183/api/auth/logout';

const quote: Quote = {
  id: 1,
  author: 'Oscar Wilde',
  text: 'Be yourself; everyone else is already taken.',
  createdByUserId: null,
  createdAt: '2026-12-14T00:00:00+00:00',
};

const tokenResponse = {
  access_token: 'test-access-token',
  refresh_token: 'test-refresh-token',
  expires_in: 900,
};

describe('QuoteService', () => {
  let service: QuoteService;
  let auth: AuthService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(QuoteService);
    auth = TestBed.inject(AuthService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  // Signs in through the login request.
  function signIn(): void {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush(tokenResponse);
  }

  it('getQuotesPage returns the page from a successful response', () => {
    let result: Quote[] | undefined;
    service.getQuotesPage(1, 11).subscribe(quotes => (result = quotes));

    httpMock.expectOne(LIST_URL).flush([quote]);

    expect(result).toEqual([quote]);
  });

  it('getQuotesPage passes an HTTP error to the caller', () => {
    let status: number | undefined;
    service.getQuotesPage(1, 11).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    httpMock
      .expectOne(LIST_URL)
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });

    expect(status).toBe(500);
  });

  it('getQuote returns the quote from a successful response', () => {
    let result: Quote | null | undefined;
    service.getQuote(1).subscribe(q => (result = q));

    httpMock.expectOne(DETAIL_URL).flush(quote);

    expect(result).toEqual(quote);
  });

  it('getQuote returns null when the API responds with 404', () => {
    let result: Quote | null | undefined;
    let error: unknown;
    service.getQuote(1).subscribe({
      next: q => (result = q),
      error: e => (error = e),
    });

    httpMock.expectOne(DETAIL_URL).flush(null, { status: 404, statusText: 'Not Found' });

    expect(result).toBeNull();
    expect(error).toBeUndefined();
  });

  it('getQuote rethrows an HTTP 500 error', () => {
    let status: number | undefined;
    let emitted = false;
    service.getQuote(1).subscribe({
      next: () => (emitted = true),
      error: (e: HttpErrorResponse) => (status = e.status),
    });

    httpMock
      .expectOne(DETAIL_URL)
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });

    expect(status).toBe(500);
    expect(emitted).toBe(false);
  });

  it('getQuote rethrows a network error with status 0', () => {
    let status: number | undefined;
    service.getQuote(1).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    httpMock.expectOne(DETAIL_URL).error(new ProgressEvent('error'));

    expect(status).toBe(0);
  });

  it('createQuote sends the body with a Bearer access token', () => {
    signIn();

    let result: Quote | undefined;
    service.createQuote({ author: 'Bob', text: 'Hello there' }).subscribe(q => (result = q));

    const request = httpMock.expectOne(CREATE_URL);
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-access-token');
    expect(request.request.body).toEqual({ author: 'Bob', text: 'Hello there' });
    request.flush(quote);

    expect(result).toEqual(quote);
  });

  it('createQuote fails without sending a request when the user is not signed in', () => {
    let message: string | undefined;
    service.createQuote({ author: 'Bob', text: 'Hello there' }).subscribe({
      error: (e: Error) => (message = e.message),
    });

    httpMock.expectNone(CREATE_URL);
    expect(message).toBe('Not signed in.');
  });

  it('createQuote fails without a request after sign-out', () => {
    signIn();
    auth.signOut();
    // Sign-out revokes the refresh token on the server. Answer that request so nothing is left open.
    httpMock.expectOne(LOGOUT_URL).flush(null, { status: 204, statusText: 'No Content' });

    let message: string | undefined;
    service.createQuote({ author: 'Bob', text: 'Hello there' }).subscribe({
      error: (e: Error) => (message = e.message),
    });

    httpMock.expectNone(CREATE_URL);
    expect(message).toBe('Not signed in.');
  });

  it('createQuote refreshes once after a 401 and retries with the new access token', () => {
    signIn();

    let result: Quote | undefined;
    service.createQuote({ author: 'Bob', text: 'Hello there' }).subscribe(q => (result = q));

    httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    httpMock.expectOne(REFRESH_URL).flush({
      access_token: 'new-access-token',
      refresh_token: 'new-refresh-token',
      expires_in: 900,
    });

    const retry = httpMock.expectOne(CREATE_URL);
    expect(retry.request.headers.get('Authorization')).toBe('Bearer new-access-token');
    retry.flush(quote);

    expect(result).toEqual(quote);
  });

  it('createQuote retries only once: a second 401 fails and ends the session', () => {
    signIn();

    let status: number | undefined;
    service
      .createQuote({ author: 'Bob', text: 'Hello there' })
      .subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
    httpMock.expectOne(REFRESH_URL).flush({
      access_token: 'new-access-token',
      refresh_token: 'new-refresh-token',
      expires_in: 900,
    });
    httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(status).toBe(401);
    expect(auth.isSignedIn()).toBe(false);
    httpMock.expectNone(CREATE_URL);
    httpMock.expectNone(REFRESH_URL);
  });
});
