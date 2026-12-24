import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';
import { Quote } from './models/quote';
import { QuoteDetailComponent } from './quote-detail/quote-detail.component';
import { AuthService } from './services/auth.service';

const API_URL = 'http://localhost:5183/api/quotes';
const DETAIL_URL = (id: number): string => `${API_URL}/${id}`;
const LOGIN_URL = 'http://localhost:5183/api/auth/login';

const quote2: Quote = {
  id: 2,
  author: 'Mark Twain',
  text: 'The secret of getting ahead is getting started.',
  createdByUserId: null,
  createdAt: '2026-12-14T00:00:00+00:00',
};

// The routing tests use the real route table, so they check the guard and the lazy route as configured.
describe('App routing', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter(routes, withComponentInputBinding()),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('sends a signed-out visit to /quotes/:id to /login, and keeps the quote in returnUrl', async () => {
    await RouterTestingHarness.create('/quotes/1');

    const router = TestBed.inject(Router);
    expect(router.url.startsWith('/login')).toBe(true);
    expect(router.parseUrl(router.url).queryParams['returnUrl']).toBe('/quotes/1');
    httpMock.expectNone(() => true);
  });

  it('lets a signed-in user open /quotes/:id, and loads that quote', async () => {
    TestBed.inject(AuthService).login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/quotes/2', QuoteDetailComponent);

    httpMock.expectOne(DETAIL_URL(2)).flush(quote2);
    await harness.fixture.whenStable();
    harness.fixture.detectChanges();

    expect(harness.fixture.nativeElement.querySelector('.detail .text')?.textContent).toContain(
      quote2.text,
    );
  });

  it('shows the quote list at /quotes without signing in', async () => {
    await RouterTestingHarness.create('/quotes');

    httpMock
      .expectOne(req => req.url === API_URL && req.params.get('page') === '1' && req.params.get('size') === '11')
      .flush([]);
  });
});
