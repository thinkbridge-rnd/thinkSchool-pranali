import { Injectable, signal } from '@angular/core';

// The page the quote list is showing. It lives in a root service, so it survives the list being
// destroyed and created again, for example when the user opens a quote and comes back.
@Injectable({ providedIn: 'root' })
export class QuoteListStateService {
  private readonly currentPage = signal(1);

  // Read-only for components. Only setPage() changes it.
  readonly page = this.currentPage.asReadonly();

  setPage(page: number): void {
    this.currentPage.set(page);
  }
}
