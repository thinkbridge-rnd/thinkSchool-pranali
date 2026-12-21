import { Component, signal } from '@angular/core';
import { QuoteDetailComponent } from './quote-detail/quote-detail.component';
import { QuotesListComponent } from './quotes-list/quotes-list.component';

@Component({
  selector: 'app-root',
  imports: [QuotesListComponent, QuoteDetailComponent],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  // Owned here so the list (which selects a quote) and the detail (which shows it) share one value.
  protected readonly selectedId = signal<number | null>(null);
}
