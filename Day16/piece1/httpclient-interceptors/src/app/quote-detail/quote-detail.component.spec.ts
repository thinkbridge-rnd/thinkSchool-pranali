import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Quote } from '../models/quote';
import { QuoteDetailComponent } from './quote-detail.component';

const DETAIL_URL = (id: number): string => `http://localhost:5183/api/quotes/${id}`;

const quote1: Quote = {
  id: 1,
  author: 'Oscar Wilde',
  text: 'Be yourself; everyone else is already taken.',
  createdByUserId: null,
  createdAt: '2026-12-14T00:00:00+00:00',
};

const quote2: Quote = {
  id: 2,
  author: 'Mark Twain',
  text: 'The secret of getting ahead is getting started.',
  createdByUserId: 'user-42',
  // A local time, so the formatted text is the same in every timezone: 15 Dec 2026, 2:05 PM.
  createdAt: new Date(2026, 11, 15, 14, 5).toISOString(),
};

describe('QuoteDetailComponent', () => {
  let fixture: ComponentFixture<QuoteDetailComponent>;
  let httpMock: HttpTestingController;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  // Sets the route parameter and waits for the signal-to-observable conversion to run.
  async function select(id: string): Promise<void> {
    fixture.componentRef.setInput('id', id);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [QuoteDetailComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteDetailComponent);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows an invalid-ID message and sends no request for a non-numeric ID', async () => {
    await select('abc');

    expect(element().querySelector('.message.error')?.textContent).toContain('not valid');
    httpMock.expectNone(() => true);
  });

  it('shows an invalid-ID message and sends no request for an ID with letters or a dash', async () => {
    await select('12-3');

    expect(element().querySelector('.message.error')?.textContent).toContain('not valid');
    httpMock.expectNone(() => true);
  });

  // Digit strings that are not valid IDs: zero (also with leading zeros), past the 32-bit limit,
  // past the safe-integer range (Number() would round it), and exponent notation.
  it.each(['0', '000', '2147483648', '9007199254740993', '1e21', '9'.repeat(30)])(
    'shows an invalid-ID message and sends no request for the ID "%s"',
    async raw => {
      await select(raw);

      expect(element().querySelector('.message.error')?.textContent).toContain('not valid');
      httpMock.expectNone(() => true);
    },
  );

  it('accepts a leading zero: "007" sends the request for quote 7', async () => {
    await select('007');
    httpMock.expectOne(DETAIL_URL(7)).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message')?.textContent).toContain('could not be found');
  });

  it('sends the request for 2147483647, the largest valid 32-bit ID', async () => {
    await select('2147483647');
    httpMock.expectOne(DETAIL_URL(2147483647)).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message')?.textContent).toContain('could not be found');
  });

  it('shows a back link to the quote list', () => {
    const back = element().querySelector('a.back');

    expect(back?.textContent?.trim()).toBe('← Back to quotes');
    expect(back?.getAttribute('href')).toBe('/quotes');
  });

  it('shows the loading message while the request is pending', async () => {
    await select('1');

    expect(element().querySelector('.message')?.textContent).toContain('Loading quote…');

    // Complete the request so httpMock.verify() passes.
    httpMock.expectOne(DETAIL_URL(1)).flush(quote1);
  });

  it('shows the quote text, author, ID, date and creator when the response succeeds', async () => {
    await select('2');
    httpMock.expectOne(DETAIL_URL(2)).flush(quote2);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.detail .text')?.textContent).toContain(quote2.text);

    const values = Array.from(element().querySelectorAll('.detail dd')).map(
      dd => dd.textContent?.trim(),
    );
    expect(values).toEqual([quote2.author, '2', '15 Dec 2026, 2:05 PM', 'user-42']);
  });

  it.each(['', 'not-a-date'])('shows "Not available" for the created date "%s"', async createdAt => {
    await select('1');
    httpMock.expectOne(DETAIL_URL(1)).flush({ ...quote1, createdAt });
    await fixture.whenStable();
    fixture.detectChanges();

    const created = element().querySelectorAll('.detail dd')[2];
    expect(created.textContent?.trim()).toBe('Not available');
  });

  it('shows "Not recorded" when the quote has no creator', async () => {
    await select('1');
    httpMock.expectOne(DETAIL_URL(1)).flush(quote1);
    await fixture.whenStable();
    fixture.detectChanges();

    const creator = element().querySelectorAll('.detail dd')[3];
    expect(creator.textContent?.trim()).toBe('Not recorded');
  });

  it('shows the not-found message when the API responds with 404', async () => {
    await select('99');
    httpMock.expectOne(DETAIL_URL(99)).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message')?.textContent).toContain(
      'could not be found',
    );
    expect(element().querySelector('.detail')).toBeNull();
  });

  it('shows the error message when the API responds with HTTP 500', async () => {
    await select('1');
    httpMock
      .expectOne(DETAIL_URL(1))
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message.error')?.textContent).toContain(
      'Could not load this quote',
    );
    expect(element().querySelector('.detail')).toBeNull();
  });

  it('cancels the request for Quote 1 when the route changes to Quote 2, and shows only Quote 2', async () => {
    await select('1');
    const firstRequest = httpMock.expectOne(DETAIL_URL(1));

    // Quote 1 has not responded yet when the route changes to Quote 2.
    await select('2');

    expect(firstRequest.cancelled).toBe(true);

    httpMock.expectOne(DETAIL_URL(2)).flush(quote2);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.detail .text')?.textContent).toContain(quote2.text);
    expect(element().querySelector('.detail .text')?.textContent).not.toContain(quote1.text);
  });

  it('shows a friendly message for a 4xx response that is not 404', async () => {
    await select('1');
    httpMock.expectOne(DETAIL_URL(1)).flush(
      {
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { id: ['The quote ID is not valid.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    const message = element().querySelector('.message.error')?.textContent ?? '';
    expect(message).toContain('The quote ID is not valid.');
    expect(message).not.toContain('Check that the API is running');
  });

  it('clears the error message when another quote is opened and its request succeeds', async () => {
    await select('1');
    httpMock
      .expectOne(DETAIL_URL(1))
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(element().querySelector('.message.error')?.textContent).toContain(
      'Could not load this quote',
    );

    await select('2');
    httpMock.expectOne(DETAIL_URL(2)).flush(quote2);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message.error')).toBeNull();
    expect(element().querySelector('.detail .text')?.textContent).toContain(quote2.text);
  });
});
