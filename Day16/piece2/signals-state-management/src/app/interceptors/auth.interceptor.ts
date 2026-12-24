import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { QUOTES_API_URL } from '../services/quote.service';
import { AuthService } from '../services/auth.service';

// Adds the in-memory access token to Quotes API requests. It reads the token that AuthService already
// holds and does not refresh it: a 401 is still handled once by AuthService.authorized.
// A request that already has an Authorization header (createQuote sets one) is left as it is, so the
// token is never added twice. Requests to other URLs, such as /api/auth/login, get no token.
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const token = inject(AuthService).accessToken();

  if (token === null || !req.url.startsWith(QUOTES_API_URL) || req.headers.has('Authorization')) {
    return next(req);
  }

  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }));
};
