import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { ApiError } from './api-error';
import { QuoteService } from './quote.service';

// Characterization tests for the Quotes API contract (Day 13 Piece 1, QuotesApi).
// They pin what the client relies on today, before HttpClient configuration and interceptors change anything.
// Sources: Extensions/QuoteEndpointExtensions.cs (list endpoint and its 400 response),
// Models/Quote.cs (fields), Middleware/ExceptionMiddleware.cs (500 body).
// The shapes below were written from that source. They were not captured from a live run.

const LIST_URL = 'http://localhost:5183/api/quotes';

// Quote as ASP.NET Core serializes it (camelCase). createdByUserId is a string for new quotes;
// the Piece 2 run showed "Created by 1" and createdAt "2026-12-23T05:21:52.8958481+00:00".
const apiQuote: Quote = {
  id: 29,
  author: 'natasha',
  text: 'this is my signal form test',
  createdByUserId: '1',
  createdAt: '2026-12-23T05:21:52.8958481+00:00',
};

// Quote created before ownership was tracked: createdByUserId is null (Models/Quote.cs).
const legacyQuote: Quote = {
  id: 1,
  author: 'Oscar Wilde',
  text: 'Be yourself; everyone else is already taken.',
  createdByUserId: null,
  createdAt: '2026-12-14T00:00:00+00:00',
};

// Body returned by Results.ValidationProblem(...) for page < 1 or size outside 1..100.
function paginationProblem(message: string) {
  return {
    type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
    title: 'One or more validation errors occurred.',
    status: 400,
    errors: { pagination: [message] },
  };
}

describe('Quotes API contract (characterization)', () => {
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

  it('GET /api/quotes sends page and size as query parameters', () => {
    service.getQuotesPage(2, 11).subscribe();

    const request = httpMock.expectOne(`${LIST_URL}?page=2&size=11`);
    expect(request.request.method).toBe('GET');
    request.flush([]);
  });

  it('GET /api/quotes returns a bare JSON array of quotes with the documented fields', () => {
    let result: Quote[] | undefined;
    service.getQuotesPage(1, 11).subscribe(quotes => (result = quotes));

    httpMock.expectOne(`${LIST_URL}?page=1&size=11`).flush([apiQuote, legacyQuote]);

    expect(result).toEqual([apiQuote, legacyQuote]);
    expect(Object.keys(result![0]).sort()).toEqual(
      ['author', 'createdAt', 'createdByUserId', 'id', 'text'].sort()
    );
  });

  it('page 0 is answered with 400 and a ValidationProblemDetails body', () => {
    let error: ApiError | undefined;
    service.getQuotesPage(0, 11).subscribe({ error: (e: ApiError) => (error = e) });

    httpMock
      .expectOne(`${LIST_URL}?page=0&size=11`)
      .flush(paginationProblem('Page must be positive and size must be between 1 and 100.'), {
        status: 400,
        statusText: 'Bad Request',
      });

    expect(error?.status).toBe(400);
    expect(error?.response.error).toEqual(
      paginationProblem('Page must be positive and size must be between 1 and 100.')
    );
  });

  it('size 101 is answered with 400 and the same pagination ValidationProblemDetails body', () => {
    let error: ApiError | undefined;
    service.getQuotesPage(1, 101).subscribe({ error: (e: ApiError) => (error = e) });

    httpMock
      .expectOne(`${LIST_URL}?page=1&size=101`)
      .flush(paginationProblem('Page must be positive and size must be between 1 and 100.'), {
        status: 400,
        statusText: 'Bad Request',
      });

    expect(error?.status).toBe(400);
    expect(error?.fieldErrors['pagination']).toEqual([
      'Page must be positive and size must be between 1 and 100.',
    ]);
  });
});
