import { environment } from '../../environments/environment';
import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, Observable, of, throwError } from 'rxjs';
import { Quote } from '../models/quote';
import { CreateQuoteRequest } from '../models/requests';
import { AuthService } from './auth.service';
import { mapApiErrors, toApiError } from './api-error';

// Base URL of the Quotes API (Day 13 Piece 1). Change it here only.
export const QUOTES_API_URL = `${environment.apiBaseUrl}/api/quotes`;

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  // GET /api/quotes?page=&size= returns a bare JSON array of at most `size` quotes, ordered by Id.
  // The API gives no total count. An HTTP error is passed on to the caller as an ApiError.
  getQuotesPage(page: number, size: number): Observable<Quote[]> {
    return this.http
      .get<Quote[]>(QUOTES_API_URL, { params: { page, size } })
      .pipe(mapApiErrors<Quote[]>());
  }

  // GET /api/quotes/{id} returns one quote, or 404 when it does not exist.
  // A 404 becomes null; any other error is passed on to the caller as an ApiError.
  getQuote(id: number): Observable<Quote | null> {
    return this.http.get<Quote>(`${QUOTES_API_URL}/${id}`).pipe(
      catchError((error: unknown): Observable<null> => {
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return of(null);
        }

        return throwError(() => toApiError(error));
      })
    );
  }

  // POST /api/quotes with the Bearer access token. AuthService refreshes the token once if the
  // API answers 401. Fails at once, without a request, when the user is not signed in.
  createQuote(request: CreateQuoteRequest): Observable<Quote> {
    return this.auth
      .authorized(accessToken => {
        const headers = new HttpHeaders({ Authorization: `Bearer ${accessToken}` });
        return this.http.post<Quote>(QUOTES_API_URL, request, { headers });
      })
      .pipe(mapApiErrors<Quote>());
  }
}
