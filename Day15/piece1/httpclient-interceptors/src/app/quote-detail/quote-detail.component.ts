import { Component, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { catchError, concat, map, Observable, of, switchMap } from 'rxjs';
import { Quote } from '../models/quote';
import { clientErrorMessage } from '../services/api-error';
import { QuoteService } from '../services/quote.service';

type DetailState =
  | { status: 'no-selection' }
  | { status: 'loading' }
  | { status: 'success'; quote: Quote }
  | { status: 'not-found' }
  | { status: 'error'; message: string };

// Shown for network and server errors. A 4xx response shows the API's message instead.
const DETAIL_ERROR = 'Could not load this quote. Check that the API is running on port 5183.';

// The state before anything is selected. Typed as DetailState so toSignal infers the full union.
const NO_SELECTION: DetailState = { status: 'no-selection' };

@Component({
  selector: 'app-quote-detail',
  templateUrl: './quote-detail.component.html',
  styleUrl: './quote-detail.component.css'
})
export class QuoteDetailComponent {
  private readonly quoteService = inject(QuoteService);

  // Id of the selected quote, or null. The parent (App) owns this value.
  readonly selectedId = input<number | null>(null);

  // Every new selection goes through switchMap, which unsubscribes from the
  // previous request. A late response for an older selection therefore cannot
  // reach the state.
  private readonly detail$: Observable<DetailState> = toObservable(this.selectedId).pipe(
    switchMap(id => this.loadDetail(id))
  );

  // Signal of the current state. Its type is DetailState (not DetailState | undefined)
  // because initialValue is provided.
  protected readonly state = toSignal(this.detail$, { initialValue: NO_SELECTION });

  private loadDetail(id: number | null): Observable<DetailState> {
    if (id === null) {
      // Nothing selected: no HTTP request is made.
      return of<DetailState>({ status: 'no-selection' });
    }

    // catchError sits inside the inner observable, so an error here does not
    // end the outer stream that watches selectedId.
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
