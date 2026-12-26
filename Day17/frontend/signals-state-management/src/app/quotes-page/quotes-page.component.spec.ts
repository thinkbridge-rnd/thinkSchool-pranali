import { HttpRequest, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Quote } from '../models/quote';
import { AuthService } from '../services/auth.service';
import { QuotesPageComponent } from './quotes-page.component';

const API_URL = 'http://localhost:5183/api/quotes';
const LOGIN_URL = 'http://localhost:5183/api/auth/login';

// Matches the first page request of the list (10 quotes plus one probe).
const firstPage = (req: HttpRequest<unknown>): boolean =>
  req.method === 'GET' &&
  req.url === API_URL &&
  req.params.get('page') === '1' &&
  req.params.get('size') === '11';

const quotes: Quote[] = [
  {
    id: 1,
    author: 'Oscar Wilde',
    text: 'Be yourself; everyone else is already taken.',
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  },
  {
    id: 2,
    author: 'Mark Twain',
    text: 'The secret of getting ahead is getting started.',
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  },
];

describe('QuotesPageComponent', () => {
  let fixture: ComponentFixture<QuotesPageComponent>;
  let httpMock: HttpTestingController;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [QuotesPageComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuotesPageComponent);
    // The first change detection runs the list's ngOnInit, which requests the first page.
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('after a quote is created, shows the last page with the new quote labelled "Just added"', async () => {
    httpMock.expectOne(firstPage).flush(quotes);
    await fixture.whenStable();
    fixture.detectChanges();

    // Sign in through the service, then fill in and submit the create form.
    TestBed.inject(AuthService).login('user@example.com', 'test-password').subscribe();
    httpMock.expectOne(LOGIN_URL).flush({
      access_token: 'test-access-token',
      refresh_token: 'test-refresh-token',
      expires_in: 900,
    });
    fixture.detectChanges();

    const setValue = (selector: string, value: string): void => {
      const input = element().querySelector<HTMLInputElement | HTMLTextAreaElement>(selector);
      if (!input) throw new Error(`Missing ${selector}`);
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };
    setValue('#quote-author', 'Bob');
    setValue('#quote-text', 'Hello there');
    element()
      .querySelector('app-create-quote-form form')
      ?.dispatchEvent(new Event('submit', { cancelable: true }));
    fixture.detectChanges();

    // The create request succeeds. The list then looks for the last page with one chunk request
    // (fewer than 100 quotes), and no other request is made.
    const created: Quote = { ...quotes[0], id: 3, author: 'Bob', text: 'Hello there' };
    httpMock.expectOne(API_URL).flush(created);
    httpMock
      .expectOne(req => req.method === 'GET' && req.params.get('size') === '100')
      .flush([...quotes, created]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelectorAll('.card').length).toBe(3);
    expect(element().querySelector('.card.new .badge')?.textContent).toContain('Just added');
    expect(
      element().querySelector('app-create-quote-form [role="status"]')?.textContent,
    ).toContain('Quote created.');
  });
});
