import { Routes } from '@angular/router';
import { authGuard } from './guards/auth.guard';
import { LoginPageComponent } from './login-page/login-page.component';
import { QuotesPageComponent } from './quotes-page/quotes-page.component';

export const routes: Routes = [
  { path: '', redirectTo: 'quotes', pathMatch: 'full' },
  { path: 'quotes', component: QuotesPageComponent },
  {
    path: 'quotes/:id',
    canActivate: [authGuard],
    // Lazy: the detail component is downloaded only when this route is opened.
    loadComponent: () =>
      import('./quote-detail/quote-detail.component').then(m => m.QuoteDetailComponent),
  },
  { path: 'login', component: LoginPageComponent },
  { path: '**', redirectTo: 'quotes' },
];
