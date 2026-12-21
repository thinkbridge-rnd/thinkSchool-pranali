import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { QuoteService } from './quote.service';

const LIST_URL = 'http://localhost:5183/api/quotes?page=1&size=100';
const DETAIL_URL = 'http://localhost:5183/api/quotes/1';

const quote: Quote = {
  id: 1,
  author: 'Oscar Wilde',
  text: 'Be yourself; everyone else is already taken.',
  createdByUserId: null,
  createdAt: '2026-12-14T00:00:00+00:00',
};

describe('QuoteService', () => {
  let service: QuoteService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(QuoteService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('getQuotes returns the list from a successful response', () => {
    let result: Quote[] | undefined;
    service.getQuotes().subscribe(quotes => (result = quotes));

    httpMock.expectOne(LIST_URL).flush([quote]);

    expect(result).toEqual([quote]);
  });

  it('getQuotes passes an HTTP error to the caller', () => {
    let status: number | undefined;
    service.getQuotes().subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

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
});
