import { DatePipe } from '@angular/common';
import { Component, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, concat, map, Observable, of, switchMap } from 'rxjs';
import { Quote } from '../models/quote';
import { clientErrorMessage } from '../services/api-error';
import { QuoteService } from '../services/quote.service';

type DetailState =
  | { status: 'loading' }
  | { status: 'invalid' }
  | { status: 'success'; quote: Quote }
  | { status: 'not-found' }
  | { status: 'error'; message: string };

// Shown for network and server errors. A 4xx response shows the API's message instead.
const DETAIL_ERROR = 'Could not load this quote. Check that the API is running on port 5183.';

// A quote ID is digits only. Leading zeros are allowed, so "007" is quote 7.
const QUOTE_ID_PATTERN = /^\d+$/;
// The API route is {id:int}, a signed 32-bit integer, so the largest valid ID is 2147483647.
const MAX_QUOTE_ID = 2147483647;

// Returns the quote ID from the route text, or null when the text is not a valid ID.
function parseQuoteId(raw: string | undefined): number | null {
  if (raw === undefined || !QUOTE_ID_PATTERN.test(raw)) {
    return null;
  }
  // Number() rounds very long digit strings, but every such value is far above MAX_QUOTE_ID,
  // so it is rejected here and never reaches the request. Zero is rejected as well.
  const id = Number(raw);
  return id >= 1 && id <= MAX_QUOTE_ID ? id : null;
}

// The state before the first response. Typed as DetailState so toSignal infers the full union.
const LOADING: DetailState = { status: 'loading' };

@Component({
  selector: 'app-quote-detail',
  imports: [RouterLink, DatePipe],
  templateUrl: './quote-detail.component.html',
  styleUrl: './quote-detail.component.css'
})
export class QuoteDetailComponent {
  private readonly quoteService = inject(QuoteService);

  // True when the date text can be parsed. A missing or unreadable date shows "Not available"
  // instead of reaching DatePipe, which throws on an invalid date.
  protected isValidDate(value: string | null | undefined): boolean {
    return !!value && !Number.isNaN(Date.parse(value));
  }

  // The :id route parameter (bound by withComponentInputBinding). It is text, so it is checked
  // before any request is made.
  readonly id = input<string>();

  // Every new ID goes through switchMap, which unsubscribes from the previous request. A late
  // response for an older ID therefore cannot reach the state.
  private readonly detail$: Observable<DetailState> = toObservable(this.id).pipe(
    switchMap(raw => this.loadDetail(raw))
  );

  // Signal of the current state. Its type is DetailState (not DetailState | undefined)
  // because initialValue is provided.
  protected readonly state = toSignal(this.detail$, { initialValue: LOADING });

  private loadDetail(raw: string | undefined): Observable<DetailState> {
    const id = parseQuoteId(raw);
    if (id === null) {
      // Not a valid quote ID: no HTTP request is made.
      return of<DetailState>({ status: 'invalid' });
    }

    // catchError sits inside the inner observable, so an error here does not
    // end the outer stream that watches the route.
    const request$ = this.quoteService.getQuote(id).pipe(
      map((quote): DetailState =>
        quote === null ? { status: 'not-found' } : { status: 'success', quote }
      ),
      catchError((error: unknown): Observable<DetailState> =>
        of<DetailState>({ status: 'error', message: clientErrorMessage(error) ?? DETAIL_ERROR })
      )
    );

    return concat(of<DetailState>({ status: 'loading' }), request$);
  }
}
