import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, Observable, of, throwError } from 'rxjs';
import { Quote } from '../models/quote';

// Base URL of the Piece 1 Quotes API. Change it here only.
const QUOTES_API_URL = 'http://localhost:5183/api/quotes';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);

  // GET /api/quotes?page=1&size=100 returns a bare JSON array.
  // Any HTTP error is passed on to the caller.
  getQuotes(): Observable<Quote[]> {
    return this.http.get<Quote[]>(QUOTES_API_URL, {
      params: { page: 1, size: 100 }
    });
  }

  // GET /api/quotes/{id} returns one quote, or 404 when it does not exist.
  // A 404 becomes null; any other error is rethrown to the caller.
  getQuote(id: number): Observable<Quote | null> {
    return this.http.get<Quote>(`${QUOTES_API_URL}/${id}`).pipe(
      catchError((error: unknown): Observable<null> => {
        if (error instanceof HttpErrorResponse && error.status === 404) {
          return of(null);
        }

        return throwError(() => error);
      })
    );
  }
}
