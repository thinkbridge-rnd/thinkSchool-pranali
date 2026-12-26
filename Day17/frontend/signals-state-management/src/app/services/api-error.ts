import { HttpErrorResponse } from '@angular/common/http';
import { catchError, Observable, throwError } from 'rxjs';

// ASP.NET Core ProblemDetails, as the Quotes API sends it (application/problem+json).
// Only the members the client reads are listed. The API does not send `instance` on every error.
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
}

// ValidationProblemDetails: ProblemDetails plus `errors`, keyed by field name (or 'pagination').
// Sent by Results.ValidationProblem(...), for example for page < 1 or size outside 1..100.
export interface ValidationProblemDetails extends ProblemDetails {
  errors?: Record<string, string[]>;
}

// A failed call to the Quotes API. `status` is 0 for a network failure. `fieldErrors` is empty when
// the body is not a validation response (for example the 500 ProblemDetails from ExceptionMiddleware).
// `response` keeps the original HttpErrorResponse.
export class ApiError extends Error {
  readonly status: number;
  readonly title: string;
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;
  readonly response: HttpErrorResponse;

  constructor(response: HttpErrorResponse) {
    const body: ValidationProblemDetails = isObject(response.error)
      ? (response.error as ValidationProblemDetails)
      : {};
    super(body.title ?? response.message);
    this.name = 'ApiError';
    this.status = response.status;
    this.title = typeof body.title === 'string' ? body.title : '';
    this.fieldErrors = isObject(body.errors) ? body.errors : {};
    this.response = response;
  }
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

// Converts an HttpErrorResponse to ApiError. Other errors (for example "Not signed in.") are returned unchanged.
export function toApiError(error: unknown): unknown {
  return error instanceof HttpErrorResponse ? new ApiError(error) : error;
}

// Put at the end of a service pipe, after any catchError that still needs the raw HttpErrorResponse.
export function mapApiErrors<T>(): (source: Observable<T>) => Observable<T> {
  return catchError((error: unknown): Observable<T> => throwError(() => toApiError(error)));
}

// The first message the API sent for a field, or undefined when there is none.
export function firstFieldMessage(error: ApiError): string | undefined {
  return Object.values(error.fieldErrors).flat()[0];
}

// A friendly message for a 4xx response. Returns null for network and server errors, so the caller
// keeps its own wording for those.
export function clientErrorMessage(error: unknown): string | null {
  if (!(error instanceof ApiError) || error.status < 400 || error.status >= 500) {
    return null;
  }

  const detail = firstFieldMessage(error);
  if (detail) {
    return detail;
  }

  switch (error.status) {
    case 401:
      return 'Your session has expired. Sign in again.';
    case 403:
      return 'You are not allowed to do this.';
    case 404:
      return 'This item could not be found.';
    default:
      return 'The request could not be completed. Check the values and try again.';
  }
}
