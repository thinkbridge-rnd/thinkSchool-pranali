import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../services/auth.service';
import { authInterceptor } from './auth.interceptor';

const QUOTES_URL = 'http://localhost:5183/api/quotes';
const LOGIN_URL = 'http://localhost:5183/api/auth/login';

describe('authInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => httpMock.verify());

  // Signs in through the login request, which the interceptor must not decorate.
  function signIn(): void {
    auth.login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
  }

  it('adds the Bearer access token to a Quotes API GET when signed in', () => {
    signIn();

    http.get(QUOTES_URL).subscribe();

    const request = httpMock.expectOne(QUOTES_URL);
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-access-token');
    request.flush([]);
  });

  it('sends a Quotes API GET without an Authorization header when signed out', () => {
    http.get(QUOTES_URL).subscribe();

    const request = httpMock.expectOne(QUOTES_URL);
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush([]);
  });

  it('does not add a token to an auth request, even when signed in', () => {
    signIn();

    auth.login('other@example.com', 'another-password').subscribe();

    const request = httpMock.expectOne(LOGIN_URL);
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush({ access_token: 'x', refresh_token: 'y', expires_in: 900 });
    // Signing in again revokes the previous refresh token. Answer that request so nothing is left open.
    httpMock
      .expectOne('http://localhost:5183/api/auth/logout')
      .flush(null, { status: 204, statusText: 'No Content' });
  });

  it('keeps an Authorization header that the caller already set, so the token is not added twice', () => {
    signIn();

    http
      .post(QUOTES_URL, { author: 'Bob', text: 'Hello there' }, {
        headers: { Authorization: 'Bearer caller-token' },
      })
      .subscribe();

    const request = httpMock.expectOne(QUOTES_URL);
    expect(request.request.headers.getAll('Authorization')).toEqual(['Bearer caller-token']);
    request.flush({});
  });
});
