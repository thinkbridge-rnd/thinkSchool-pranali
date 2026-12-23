import { Component, signal, viewChild } from '@angular/core';
import { CreateQuoteFormComponent } from './create-quote-form/create-quote-form.component';
import { HeaderComponent } from './header/header.component';
import { QuoteDetailComponent } from './quote-detail/quote-detail.component';
import { QuotesListComponent } from './quotes-list/quotes-list.component';
import { Quote } from './models/quote';

@Component({
  selector: 'app-root',
  imports: [
    HeaderComponent,
    CreateQuoteFormComponent,
    QuotesListComponent,
    QuoteDetailComponent,
  ],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App {
  // Owned here so the list (which selects a quote) and the detail (which shows it) share one value.
  protected readonly selectedId = signal<number | null>(null);

  private readonly quotesList = viewChild.required(QuotesListComponent);

  // After a quote is saved, the list shows the page that contains it.
  protected onQuoteCreated(quote: Quote): void {
    void this.quotesList().showNewQuote(quote.id);
  }
}
