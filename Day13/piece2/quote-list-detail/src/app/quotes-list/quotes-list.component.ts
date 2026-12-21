import { Component, inject, input, OnInit, output, signal } from '@angular/core';
import { Quote } from '../models/quote';
import { QuoteService } from '../services/quote.service';

type LoadStatus = 'loading' | 'success' | 'error';

@Component({
  selector: 'app-quotes-list',
  templateUrl: './quotes-list.component.html',
  styleUrl: './quotes-list.component.css'
})
export class QuotesListComponent implements OnInit {
  private readonly quoteService = inject(QuoteService);

  protected readonly quotes = signal<Quote[]>([]);
  protected readonly status = signal<LoadStatus>('loading');

  // Id of the selected quote. The parent (App) owns this value.
  readonly selectedId = input<number | null>(null);

  // Emits the id of a quote when its card is clicked.
  readonly quoteSelected = output<number>();

  ngOnInit(): void {
    this.loadQuotes();
  }

  private loadQuotes(): void {
    this.quoteService.getQuotes().subscribe({
      next: quotes => {
        this.quotes.set(quotes);
        this.status.set('success');
      },
      error: () => this.status.set('error')
    });
  }
}
