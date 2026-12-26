import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { Quote } from '../models/quote';
import { clientErrorMessage } from '../services/api-error';
import { QuoteListStateService } from '../services/quote-list-state.service';
import { QuoteService } from '../services/quote.service';

type LoadStatus = 'loading' | 'success' | 'error';

// Shown for network and server errors. A 4xx response shows the API's message instead.
const LOAD_ERROR = 'Could not load quotes. Check that the API is running on port 5183.';

// Quotes shown on one page.
const PAGE_SIZE = 10;
// Requested for each page. The extra item tells us whether a next page exists,
// because the API does not return a total count.
const PROBE_SIZE = PAGE_SIZE + 1;
// Largest size the API accepts. Used when searching for the last page.
const CHUNK_SIZE = 100;

@Component({
  selector: 'app-quotes-list',
  imports: [RouterLink],
  templateUrl: './quotes-list.component.html',
  styleUrl: './quotes-list.component.css',
})
export class QuotesListComponent implements OnInit {
  private readonly quoteService = inject(QuoteService);
  private readonly listState = inject(QuoteListStateService);

  protected readonly quotes = signal<Quote[]>([]);
  protected readonly status = signal<LoadStatus>('loading');
  protected readonly errorMessage = signal(LOAD_ERROR);
  // The current page is shared through the state service, so it survives this component being destroyed.
  protected readonly page = this.listState.page;
  protected readonly hasNext = signal(false);

  // Id of the quote the user just created. It is labelled "Just added".
  protected readonly newQuoteId = signal<number | null>(null);

  // Starts on the page the user was on last, or on page 1 the first time.
  ngOnInit(): void {
    this.loadPage(this.page());
  }

  protected previous(): void {
    if (this.status() === 'loading' || this.page() <= 1) {
      return;
    }
    this.newQuoteId.set(null);
    this.loadPage(this.page() - 1);
  }

  protected next(): void {
    if (this.status() === 'loading' || !this.hasNext()) {
      return;
    }
    this.newQuoteId.set(null);
    this.loadPage(this.page() + 1);
  }

  // Loads the current page again, for example after an error.
  protected reload(): void {
    this.loadPage(this.page());
  }

  // Shows the page that contains a quote just created. The API orders quotes by Id,
  // so the newest quote is on the last page.
  async showNewQuote(id: number): Promise<void> {
    this.newQuoteId.set(id);
    this.status.set('loading');
    try {
      const last = await this.lastPage();
      this.showItems(last.page, last.items, false);
    } catch (error: unknown) {
      this.showError(error);
    }
  }

  private loadPage(page: number): void {
    this.status.set('loading');
    this.quoteService.getQuotesPage(page, PROBE_SIZE).subscribe({
      next: items => this.showItems(page, items.slice(0, PAGE_SIZE), items.length > PAGE_SIZE),
      error: (error: unknown) => this.showError(error),
    });
  }

  private showError(error: unknown): void {
    this.errorMessage.set(clientErrorMessage(error) ?? LOAD_ERROR);
    this.status.set('error');
  }

  private showItems(page: number, items: Quote[], hasNext: boolean): void {
    this.listState.setPage(page);
    this.quotes.set(items);
    this.hasNext.set(hasNext);
    this.status.set('success');
  }

  // Finds the last page without a total count. The API returns chunks of up to CHUNK_SIZE
  // quotes. Chunks are full until the last one, so a doubling search finds a partial chunk,
  // and a binary search finds the boundary. This takes about log2(n) requests.
  private async lastPage(): Promise<{ page: number; items: Quote[] }> {
    let fullChunk = 0; // highest chunk number known to be full; 0 means none
    let fullItems: Quote[] = [];
    let partialChunk = 1; // a chunk that is not full
    let partialItems = await this.fetchChunk(partialChunk);

    while (partialItems.length === CHUNK_SIZE) {
      fullChunk = partialChunk;
      fullItems = partialItems;
      partialChunk *= 2;
      partialItems = await this.fetchChunk(partialChunk);
    }

    while (partialChunk - fullChunk > 1) {
      const middle = Math.floor((fullChunk + partialChunk) / 2);
      const items = await this.fetchChunk(middle);
      if (items.length === CHUNK_SIZE) {
        fullChunk = middle;
        fullItems = items;
      } else {
        partialChunk = middle;
        partialItems = items;
      }
    }

    // Chunks 1 to fullChunk are full, and partialChunk = fullChunk + 1 holds the rest.
    const count = fullChunk * CHUNK_SIZE + partialItems.length;
    if (count === 0) {
      return { page: 1, items: [] };
    }

    // Global position of the first item in `combined`. Items from the full chunk
    // before the partial one come first.
    const base = fullChunk > 0 ? (fullChunk - 1) * CHUNK_SIZE : 0;
    const combined = [...fullItems, ...partialItems];
    const lastPage = Math.ceil(count / PAGE_SIZE);
    const start = (lastPage - 1) * PAGE_SIZE;
    return { page: lastPage, items: combined.slice(start - base) };
  }

  private fetchChunk(page: number): Promise<Quote[]> {
    return firstValueFrom(this.quoteService.getQuotesPage(page, CHUNK_SIZE));
  }
}
