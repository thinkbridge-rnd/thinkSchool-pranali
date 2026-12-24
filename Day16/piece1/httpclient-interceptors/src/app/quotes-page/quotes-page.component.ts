import { Component, viewChild } from '@angular/core';
import { CreateQuoteFormComponent } from '../create-quote-form/create-quote-form.component';
import { Quote } from '../models/quote';
import { QuotesListComponent } from '../quotes-list/quotes-list.component';

// The /quotes page: the create form and the recent list. They share one page so that a saved quote
// can be shown in the list straight away.
@Component({
  selector: 'app-quotes-page',
  imports: [CreateQuoteFormComponent, QuotesListComponent],
  templateUrl: './quotes-page.component.html',
  styleUrl: './quotes-page.component.css',
})
export class QuotesPageComponent {
  private readonly quotesList = viewChild.required(QuotesListComponent);

  // After a quote is saved, the list shows the page that contains it.
  protected onQuoteCreated(quote: Quote): void {
    void this.quotesList().showNewQuote(quote.id);
  }
}
