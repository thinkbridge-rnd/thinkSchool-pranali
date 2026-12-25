import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { retryInterceptor } from './retry.interceptor';

const QUOTES_URL = 'http://localhost:5183/api/quotes';

describe('retryInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([retryInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.useRealTimers();
  });

  it('retries a GET after a 500 and returns the later success', async () => {
    let result: string[] | undefined;
    http.get<string[]>(QUOTES_URL).subscribe(value => (result = value));

    httpMock.expectOne(QUOTES_URL).flush(null, { status: 500, statusText: 'Internal Server Error' });
    httpMock.expectNone(QUOTES_URL);

    await vi.advanceTimersByTimeAsync(300);
    httpMock.expectOne(QUOTES_URL).flush(['ok']);

    expect(result).toEqual(['ok']);
  });

  it('waits 300 ms and then 600 ms between attempts, and stops after 3 requests', async () => {
    let status: number | undefined;
    http.get(QUOTES_URL).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    // Attempt 1 fails at once.
    httpMock.expectOne(QUOTES_URL).flush(null, { status: 500, statusText: 'Internal Server Error' });

    // The first retry waits 300 ms: nothing is sent before that.
    await vi.advanceTimersByTimeAsync(299);
    httpMock.expectNone(QUOTES_URL);
    await vi.advanceTimersByTimeAsync(1);
    httpMock.expectOne(QUOTES_URL).flush(null, { status: 503, statusText: 'Service Unavailable' });

    // The second retry waits 600 ms.
    await vi.advanceTimersByTimeAsync(599);
    httpMock.expectNone(QUOTES_URL);
    await vi.advanceTimersByTimeAsync(1);
    httpMock.expectOne(QUOTES_URL).flush(null, { status: 500, statusText: 'Internal Server Error' });

    // The limit is reached: no further attempt, and the last error reaches the caller.
    await vi.advanceTimersByTimeAsync(60_000);
    httpMock.expectNone(QUOTES_URL);
    expect(status).toBe(500);
  });

  it('retries a GET that gets no response (status 0)', async () => {
    let result: string[] | undefined;
    http.get<string[]>(QUOTES_URL).subscribe(value => (result = value));

    httpMock.expectOne(QUOTES_URL).error(new ProgressEvent('error'));
    await vi.advanceTimersByTimeAsync(300);
    httpMock.expectOne(QUOTES_URL).flush([]);

    expect(result).toEqual([]);
  });

  it('does not retry a permanent 4xx response (400 or 404)', async () => {
    let status: number | undefined;
    http.get(QUOTES_URL).subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    httpMock.expectOne(QUOTES_URL).flush(null, { status: 400, statusText: 'Bad Request' });
    await vi.advanceTimersByTimeAsync(60_000);

    expect(status).toBe(400);
    httpMock.expectNone(QUOTES_URL);
  });

  it('never retries a POST, even after a 500', async () => {
    let status: number | undefined;
    http
      .post(QUOTES_URL, { author: 'Bob', text: 'Hello there' })
      .subscribe({ error: (e: HttpErrorResponse) => (status = e.status) });

    httpMock.expectOne(QUOTES_URL).flush(null, { status: 500, statusText: 'Internal Server Error' });
    await vi.advanceTimersByTimeAsync(60_000);

    expect(status).toBe(500);
    httpMock.expectNone(QUOTES_URL);
  });
});
