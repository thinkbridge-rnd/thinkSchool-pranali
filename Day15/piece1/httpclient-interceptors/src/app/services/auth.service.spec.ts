import { HttpClient, HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { AuthService } from './auth.service';

const AUTH_URL = 'http://localhost:5183/api/auth';
const LOGIN_URL = `${AUTH_URL}/login`;
const REFRESH_URL = `${AUTH_URL}/refresh`;
const LOGOUT_URL = `${AUTH_URL}/logout`;
const CREATE_URL = 'http://localhost:5183/api/quotes';

function tokens(access: string, refresh: string) {
  return { access_token: access, refresh_token: refresh, expires_in: 900 };
}

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpClient;
  let httpMock: HttpTestingController;

  // A quote POST that uses whichever access token AuthService passes in.
  const sendQuote = (token: string) =>
    http.post<Quote>(
      CREATE_URL,
      { author: 'Ada', text: 'Analytical engines.' },
      { headers: { Authorization: `Bearer ${token}` } },
    );

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  // Signs in through the login request.
  function loginAs(access = 'access-1', refresh = 'refresh-1'): void {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush(tokens(access, refresh));
  }

  // Calls the quote endpoint through authorized() and records the outcome.
  function createQuote(): { result?: Quote; error?: unknown } {
    const outcome: { result?: Quote; error?: unknown } = {};
    auth.authorized(sendQuote).subscribe({
      next: q => (outcome.result = q),
      error: e => (outcome.error = e),
    });
    return outcome;
  }

  describe('login', () => {
    it('sends email and password to /api/auth/login', () => {
      auth.login('user@example.com', 'test-password').subscribe();

      const request = httpMock.expectOne(LOGIN_URL);
      expect(request.request.method).toBe('POST');
      expect(request.request.body).toEqual({
        email: 'user@example.com',
        password: 'test-password',
      });
      request.flush(tokens('access-1', 'refresh-1'));

      expect(auth.isSignedIn()).toBe(true);
    });

    it('stores the access token and uses it as the Bearer token', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock
        .expectOne(CREATE_URL)
        .flush({ id: 1, author: 'Ada', text: 'x', createdByUserId: null, createdAt: '' });

      expect(outcome.result).toBeDefined();
      expect(auth.accessToken()).toBe('access-1');
    });

    it('a failed login leaves the user signed out', () => {
      let status: number | undefined;
      auth.login('user@example.com', 'wrong').subscribe({
        error: (e: HttpErrorResponse) => (status = e.status),
      });

      httpMock.expectOne(LOGIN_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

      expect(status).toBe(401);
      expect(auth.isSignedIn()).toBe(false);
      expect(auth.accessToken()).toBeNull();
    });

    it('never writes tokens to localStorage or sessionStorage', () => {
      const setItem = vi.spyOn(Storage.prototype, 'setItem');
      try {
        loginAs('access-1', 'refresh-1');
        auth.signOut();
        httpMock.expectOne(LOGOUT_URL).flush(null, { status: 204, statusText: 'No Content' });

        expect(setItem).not.toHaveBeenCalled();
      } finally {
        setItem.mockRestore();
      }
    });
  });

  describe('authorized', () => {
    it('fails without sending a request when signed out', () => {
      const outcome = createQuote();

      expect((outcome.error as Error).message).toBe('Not signed in.');
      httpMock.expectNone(CREATE_URL);
    });

    it('sends the access token as a Bearer header', () => {
      loginAs('access-1', 'refresh-1');

      createQuote();

      const request = httpMock.expectOne(CREATE_URL);
      expect(request.request.headers.get('Authorization')).toBe('Bearer access-1');
      request.flush({});
    });

    it('on 401 refreshes with the current refresh token and retries once with the new access token', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

      const refresh = httpMock.expectOne(REFRESH_URL);
      expect(refresh.request.body).toEqual({ refresh_token: 'refresh-1' });
      refresh.flush(tokens('access-2', 'refresh-2'));

      const retry = httpMock.expectOne(CREATE_URL);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer access-2');
      retry.flush({ id: 1, author: 'Ada', text: 'x', createdByUserId: null, createdAt: '' });

      expect(outcome.result).toBeDefined();
      expect(auth.isSignedIn()).toBe(true);
    });

    it('rotation: a later refresh sends the refresh token returned by the previous refresh', () => {
      loginAs('access-1', 'refresh-1');

      // First 401: refresh with refresh-1, which rotates to refresh-2.
      createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      const first = httpMock.expectOne(REFRESH_URL);
      expect(first.request.body).toEqual({ refresh_token: 'refresh-1' });
      first.flush(tokens('access-2', 'refresh-2'));
      httpMock.expectOne(CREATE_URL).flush({});

      // Second 401: the next refresh must use refresh-2, not the revoked refresh-1.
      createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      const second = httpMock.expectOne(REFRESH_URL);
      expect(second.request.body).toEqual({ refresh_token: 'refresh-2' });
      second.flush(tokens('access-3', 'refresh-3'));
      httpMock.expectOne(CREATE_URL).flush({});
    });

    it('retries only once: a second 401 ends the session without another refresh', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      httpMock.expectOne(REFRESH_URL).flush(tokens('access-2', 'refresh-2'));
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

      expect((outcome.error as HttpErrorResponse).status).toBe(401);
      expect(auth.isSignedIn()).toBe(false);
      httpMock.expectNone(CREATE_URL);
      httpMock.expectNone(REFRESH_URL);
    });

    it('concurrent 401s share one refresh request', () => {
      loginAs('access-1', 'refresh-1');

      const first = createQuote();
      const second = createQuote();

      // Both requests are pending with access-1. Both are rejected.
      const originals = httpMock.match(CREATE_URL);
      expect(originals.length).toBe(2);
      originals.forEach(r => r.flush(null, { status: 401, statusText: 'Unauthorized' }));

      // One refresh, using one refresh token.
      const refreshes = httpMock.match(REFRESH_URL);
      expect(refreshes.length).toBe(1);
      expect(refreshes[0].request.body).toEqual({ refresh_token: 'refresh-1' });
      refreshes[0].flush(tokens('access-2', 'refresh-2'));

      // Both requests are retried once, with the new token.
      const retries = httpMock.match(CREATE_URL);
      expect(retries.length).toBe(2);
      retries.forEach(r => {
        expect(r.request.headers.get('Authorization')).toBe('Bearer access-2');
        r.flush({});
      });
      expect(first.result).toBeDefined();
      expect(second.result).toBeDefined();
    });

    it('a 401 for a token that was already refreshed retries without a second refresh', () => {
      loginAs('access-1', 'refresh-1');

      createQuote();
      createQuote();
      const [first, second] = httpMock.match(CREATE_URL);

      first.flush(null, { status: 401, statusText: 'Unauthorized' });
      httpMock.expectOne(REFRESH_URL).flush(tokens('access-2', 'refresh-2'));
      // The first retry has been sent with access-2. The second request is still rejected.
      const firstRetry = httpMock.expectOne(CREATE_URL);
      expect(firstRetry.request.headers.get('Authorization')).toBe('Bearer access-2');
      firstRetry.flush({});

      second.flush(null, { status: 401, statusText: 'Unauthorized' });
      const secondRetry = httpMock.expectOne(CREATE_URL);
      expect(secondRetry.request.headers.get('Authorization')).toBe('Bearer access-2');
      secondRetry.flush({});

      httpMock.expectNone(REFRESH_URL);
    });

    it('does not retry a request that was sent before a newer sign-in', () => {
      loginAs('access-1', 'refresh-1');
      const outcome = createQuote();

      loginAs('access-9', 'refresh-9');
      httpMock.expectOne(LOGOUT_URL).flush(null, { status: 204, statusText: 'No Content' });
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

      expect((outcome.error as HttpErrorResponse).status).toBe(401);
      httpMock.expectNone(REFRESH_URL);
      httpMock.expectNone(CREATE_URL);
      expect(auth.accessToken()).toBe('access-9');
    });
  });

  describe('refresh failures', () => {
    it('a refresh returning 401 (expired, revoked or reused) clears the session', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      httpMock
        .expectOne(REFRESH_URL)
        .flush({ title: 'Invalid refresh token.' }, { status: 401, statusText: 'Unauthorized' });

      expect((outcome.error as HttpErrorResponse).status).toBe(401);
      expect(auth.isSignedIn()).toBe(false);
      expect(auth.accessToken()).toBeNull();

      // The original request is not retried, and later calls are refused.
      httpMock.expectNone(CREATE_URL);
      const later = createQuote();
      expect((later.error as Error).message).toBe('Not signed in.');
      httpMock.expectNone(CREATE_URL);
    });

    it('a network error during refresh keeps the session and does not retry the request', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      httpMock.expectOne(REFRESH_URL).error(new ProgressEvent('error'));

      expect((outcome.error as HttpErrorResponse).status).toBe(0);
      expect(auth.isSignedIn()).toBe(true);
      expect(auth.accessToken()).toBe('access-1');
      httpMock.expectNone(CREATE_URL);
    });

    it('a 401 on the retry after a successful refresh clears the session', () => {
      loginAs('access-1', 'refresh-1');

      createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      httpMock.expectOne(REFRESH_URL).flush(tokens('access-2', 'refresh-2'));
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });

      expect(auth.isSignedIn()).toBe(false);
    });
  });

  describe('sign-out', () => {
    it('clears both tokens and sends the captured refresh token to logout', () => {
      loginAs('access-1', 'refresh-1');

      auth.signOut();

      expect(auth.isSignedIn()).toBe(false);
      expect(auth.accessToken()).toBeNull();
      const logout = httpMock.expectOne(LOGOUT_URL);
      expect(logout.request.body).toEqual({ refresh_token: 'refresh-1' });
      logout.flush(null, { status: 204, statusText: 'No Content' });
    });

    it('local tokens are cleared even when logout fails', () => {
      loginAs('access-1', 'refresh-1');

      auth.signOut();
      httpMock
        .expectOne(LOGOUT_URL)
        .flush('Server error', { status: 500, statusText: 'Internal Server Error' });

      expect(auth.isSignedIn()).toBe(false);
      expect(auth.accessToken()).toBeNull();
    });

    it('signing out while signed out sends no request', () => {
      auth.signOut();

      httpMock.expectNone(LOGOUT_URL);
    });

    it('sign-out while a refresh is pending: the refresh result is discarded and its token is revoked', () => {
      loginAs('access-1', 'refresh-1');

      const outcome = createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      const refresh = httpMock.expectOne(REFRESH_URL);

      auth.signOut();
      httpMock.expectOne(LOGOUT_URL).flush(null, { status: 204, statusText: 'No Content' });

      refresh.flush(tokens('access-2', 'refresh-2'));

      // The session stays ended and the original request is not retried.
      expect(auth.isSignedIn()).toBe(false);
      expect(auth.accessToken()).toBeNull();
      expect(outcome.error).toBeDefined();
      httpMock.expectNone(CREATE_URL);

      // The rotated refresh token that nobody will use is revoked on the server.
      const revoke = httpMock.expectOne(LOGOUT_URL);
      expect(revoke.request.body).toEqual({ refresh_token: 'refresh-2' });
      revoke.flush(null, { status: 204, statusText: 'No Content' });
    });
  });

  describe('login while a refresh is pending', () => {
    it('an older refresh response does not overwrite a newer login', () => {
      loginAs('access-1', 'refresh-1');

      createQuote();
      httpMock.expectOne(CREATE_URL).flush(null, { status: 401, statusText: 'Unauthorized' });
      const oldRefresh = httpMock.expectOne(REFRESH_URL);

      // The user signs in again while the old refresh is still running.
      loginAs('access-9', 'refresh-9');
      // The old session's refresh token is revoked when it is replaced.
      httpMock.expectOne(LOGOUT_URL).flush(null, { status: 204, statusText: 'No Content' });

      oldRefresh.flush(tokens('access-old', 'refresh-old'));

      expect(auth.accessToken()).toBe('access-9');
      expect(auth.isSignedIn()).toBe(true);
      // The rotated token from the old refresh is revoked, not kept.
      const revoke = httpMock.expectOne(LOGOUT_URL);
      expect(revoke.request.body).toEqual({ refresh_token: 'refresh-old' });
      revoke.flush(null, { status: 204, statusText: 'No Content' });
    });

    it('a new login revokes the refresh token of the session it replaces', () => {
      loginAs('access-1', 'refresh-1');

      auth.login('user@example.com', 'test-password').subscribe();
      httpMock.expectOne(LOGIN_URL).flush(tokens('access-2', 'refresh-2'));

      const logout = httpMock.expectOne(LOGOUT_URL);
      expect(logout.request.body).toEqual({ refresh_token: 'refresh-1' });
      logout.flush(null, { status: 204, statusText: 'No Content' });
      expect(auth.accessToken()).toBe('access-2');
    });
  });
});
