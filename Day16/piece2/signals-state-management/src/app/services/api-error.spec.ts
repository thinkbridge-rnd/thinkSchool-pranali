import { HttpErrorResponse } from '@angular/common/http';
import { ApiError, clientErrorMessage, toApiError } from './api-error';

const URL = 'http://localhost:5183/api/quotes';

function httpError(status: number, error: unknown): HttpErrorResponse {
  return new HttpErrorResponse({ status, statusText: '', url: URL, error });
}

describe('toApiError', () => {
  it('maps a ValidationProblemDetails body and keeps the field messages', () => {
    const response = httpError(400, {
      type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
      title: 'One or more validation errors occurred.',
      status: 400,
      errors: { pagination: ['Page must be positive and size must be between 1 and 100.'] },
    });

    const error = toApiError(response);

    expect(error).toBeInstanceOf(ApiError);
    const api = error as ApiError;
    expect(api.status).toBe(400);
    expect(api.title).toBe('One or more validation errors occurred.');
    expect(api.fieldErrors['pagination']).toEqual([
      'Page must be positive and size must be between 1 and 100.',
    ]);
    expect(api.response).toBe(response);
  });

  it('maps a ProblemDetails body (500) with no field errors', () => {
    const api = toApiError(
      httpError(500, {
        title: 'An unexpected error occurred.',
        detail: 'The server encountered an internal error.',
        status: 500,
      }),
    ) as ApiError;

    expect(api.status).toBe(500);
    expect(api.title).toBe('An unexpected error occurred.');
    expect(api.fieldErrors).toEqual({});
  });

  it('maps a body that is not a ProblemDetails object to empty title and fields', () => {
    const api = toApiError(httpError(502, 'Bad gateway')) as ApiError;

    expect(api.status).toBe(502);
    expect(api.title).toBe('');
    expect(api.fieldErrors).toEqual({});
  });

  it('maps a network failure (status 0) to an ApiError with status 0', () => {
    const api = toApiError(httpError(0, new ProgressEvent('error'))) as ApiError;

    expect(api.status).toBe(0);
  });

  it('passes a non-HTTP error through unchanged', () => {
    const notSignedIn = new Error('Not signed in.');

    expect(toApiError(notSignedIn)).toBe(notSignedIn);
  });
});

describe('clientErrorMessage', () => {
  it('returns the first field message the API sent for a 4xx', () => {
    const error = toApiError(
      httpError(400, {
        errors: { pagination: ['Page must be positive and size must be between 1 and 100.'] },
      }),
    );

    expect(clientErrorMessage(error)).toBe(
      'Page must be positive and size must be between 1 and 100.',
    );
  });

  it('returns a friendly message for a 4xx without field messages', () => {
    expect(clientErrorMessage(toApiError(httpError(401, null)))).toBe(
      'Your session has expired. Sign in again.',
    );
    expect(clientErrorMessage(toApiError(httpError(404, null)))).toBe(
      'This item could not be found.',
    );
    expect(clientErrorMessage(toApiError(httpError(418, null)))).toBe(
      'The request could not be completed. Check the values and try again.',
    );
  });

  it('returns null for server errors and network failures, so the caller keeps its own text', () => {
    expect(clientErrorMessage(toApiError(httpError(500, null)))).toBeNull();
    expect(clientErrorMessage(toApiError(httpError(0, null)))).toBeNull();
  });

  it('returns null for an error that is not an ApiError', () => {
    expect(clientErrorMessage(new Error('Not signed in.'))).toBeNull();
  });
});
