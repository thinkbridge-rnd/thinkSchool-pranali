import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Quote } from '../models/quote';

@Injectable({ providedIn: 'root' })
export class QuoteService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = 'http://localhost:5183/api/quotes';

  getQuotes(): Observable<Quote[]> {
    return this.http.get<Quote[]>(this.apiUrl, {
      params: { page: 1, size: 100 }
    });
  }
}
