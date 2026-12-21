import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { App } from './app';
import { Quote } from './models/quote';

const QUOTES_URL = 'http://localhost:5183/api/quotes?page=1&size=100';

function quote(id: number, author: string): Quote {
  return {
    id,
    author,
    text: `Quote ${id}`,
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  };
}

describe('App', () => {
  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    const httpMock = TestBed.inject(HttpTestingController);

    // Creating App starts loadQuotes(); complete that request with an empty list.
    const req = httpMock.expectOne('http://localhost:5183/api/quotes?page=1&size=100');
    expect(req.request.method).toBe('GET');
    req.flush([]);

    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

 it('should render title', async () => {
  const fixture = TestBed.createComponent(App);
  const httpMock = TestBed.inject(HttpTestingController);

  // Creating App starts loadQuotes(); complete that request with an empty list.
  const req = httpMock.expectOne('http://localhost:5183/api/quotes?page=1&size=100');
  expect(req.request.method).toBe('GET');
  req.flush([]);

  await fixture.whenStable();
  fixture.detectChanges();

  const compiled = fixture.nativeElement as HTMLElement;
  expect(compiled.querySelector('h1')?.textContent).toContain('Quote Explorer');
 });

  it('should show the empty-state message when the API returns no quotes', async () => {
    const fixture = TestBed.createComponent(App);
    const httpMock = TestBed.inject(HttpTestingController);

    const req = httpMock.expectOne('http://localhost:5183/api/quotes?page=1&size=100');
    expect(req.request.method).toBe('GET');
    req.flush([]);

    await fixture.whenStable();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.message')?.textContent).toContain('No quotes are available yet.');
  });

  it('recalculates filteredQuotes when quotes change', async () => {
    const fixture = TestBed.createComponent(App);
    const httpMock = TestBed.inject(HttpTestingController);

    httpMock.expectOne(QUOTES_URL).flush([
      quote(1, 'Oscar Wilde'),
      quote(2, 'Mark Twain'),
      quote(3, 'Oscar Wilde'),
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelectorAll('.card').length).toBe(3);
    expect(compiled.querySelector('.count')?.textContent).toContain('Matching quotes: 3');
  });

  it('recalculates filteredQuotes when selectedAuthor changes', async () => {
    const fixture = TestBed.createComponent(App);
    const httpMock = TestBed.inject(HttpTestingController);

    httpMock.expectOne(QUOTES_URL).flush([
      quote(1, 'Oscar Wilde'),
      quote(2, 'Mark Twain'),
      quote(3, 'Oscar Wilde'),
    ]);
    await fixture.whenStable();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const select = compiled.querySelector('select') as HTMLSelectElement;
    select.value = 'Oscar Wilde';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(compiled.querySelectorAll('.card').length).toBe(2);
    expect(compiled.querySelector('.count')?.textContent).toContain('Matching quotes: 2');
  });
});