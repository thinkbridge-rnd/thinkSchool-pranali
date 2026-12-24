import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { retry, throwError, timer } from 'rxjs';

// A GET is sent at most 3 times: the first request and 2 retries.
const MAX_RETRIES = 2;
// Waits 300 ms before the first retry and 600 ms before the second (doubles each time).
const BASE_DELAY_MS = 300;

// Failures that can succeed on a later attempt: no response (status 0), 408 Request Timeout,
// 429 Too Many Requests and 5xx server errors. Other 4xx responses are permanent for the same request.
function isTransient(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse)) {
    return false;
  }
  return error.status === 0 || error.status === 408 || error.status === 429 || error.status >= 500;
}

// Retries GET requests only. POST, PUT, PATCH and DELETE are sent once: a retry of a POST could create
// the same quote twice.
export const retryInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'GET') {
    return next(req);
  }

  return next(req).pipe(
    retry({
      count: MAX_RETRIES,
      // retryCount is 1 for the first retry, so the delay is 300 ms, then 600 ms.
      delay: (error: unknown, retryCount: number) =>
        isTransient(error)
          ? timer(BASE_DELAY_MS * 2 ** (retryCount - 1))
          : throwError(() => error),
    })
  );
};
