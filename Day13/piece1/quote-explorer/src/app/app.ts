import { Component, computed, effect, inject, signal } from '@angular/core';
import { Quote } from './models/quote';
import { QuoteService } from './services/quote.service';

type LoadStatus = 'loading' | 'success' | 'error';

const SELECTED_AUTHOR_KEY = 'quoteExplorer.selectedAuthor';

@Component({
  selector: 'app-root',
  imports: [],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  private readonly quoteService = inject(QuoteService);

  // State
  protected readonly quotes = signal<Quote[]>([]);
  protected readonly status = signal<LoadStatus>('loading');
  protected readonly selectedAuthor = signal<string | null>(
    localStorage.getItem(SELECTED_AUTHOR_KEY)
  );

  // Derived state: recalculated whenever quotes or selectedAuthor changes
  protected readonly filteredQuotes = computed<Quote[]>(() => {
    const author = this.selectedAuthor();
    const all = this.quotes();
    return author === null ? all : all.filter(q => q.author === author);
  });

  // Unique, sorted author names for the author dropdown
  protected readonly authors = computed<string[]>(() =>
    [...new Set(this.quotes().map(q => q.author))].sort((a, b) => a.localeCompare(b))
  );

  constructor() {
    this.loadQuotes();

    // Side effect: keep localStorage in step with the selected author
    effect(() => {
      const author = this.selectedAuthor();
      if (author === null) {
        localStorage.removeItem(SELECTED_AUTHOR_KEY);
      } else {
        localStorage.setItem(SELECTED_AUTHOR_KEY, author);
      }
    });
  }

  // The dropdown's "All Authors" option has the empty value, which means no filter.
  protected onAuthorChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.selectedAuthor.set(value === '' ? null : value);
  }

  private loadQuotes(): void {
    this.status.set('loading');
    this.quoteService.getQuotes().subscribe({
      next: quotes => {
        this.quotes.set(quotes);

        // If the saved author is no longer in the data, clear the selection so
        // the dropdown shows "All Authors" and the list is not left empty.
        const author = this.selectedAuthor();
        if (author !== null && !quotes.some(q => q.author === author)) {
          this.selectedAuthor.set(null);
        }

        this.status.set('success');
      },
      error: () => this.status.set('error')
    });
  }
}
