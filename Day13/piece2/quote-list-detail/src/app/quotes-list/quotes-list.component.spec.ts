import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { QuotesListComponent } from './quotes-list.component';

const LIST_URL = 'http://localhost:5183/api/quotes?page=1&size=100';

const quotes: Quote[] = [
  {
    id: 1,
    author: 'Oscar Wilde',
    text: 'Be yourself; everyone else is already taken.',
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  },
  {
    id: 2,
    author: 'Mark Twain',
    text: 'The secret of getting ahead is getting started.',
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  },
];

describe('QuotesListComponent', () => {
  let fixture: ComponentFixture<QuotesListComponent>;
  let httpMock: HttpTestingController;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [QuotesListComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuotesListComponent);
    fixture.componentRef.setInput('selectedId', null);
    // The first change detection runs ngOnInit, which sends the list request.
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('shows the loading message while the request is pending', () => {
    expect(element().querySelector('.message')?.textContent).toContain('Loading quotes…');

    // Complete the request so httpMock.verify() passes.
    httpMock.expectOne(LIST_URL).flush([]);
  });

  it('shows one card per quote with its author and text', async () => {
    httpMock.expectOne(LIST_URL).flush(quotes);
    await fixture.whenStable();
    fixture.detectChanges();

    const cards = element().querySelectorAll('.card');
    expect(cards.length).toBe(2);
    expect(cards[0].querySelector('.author')?.textContent).toContain('Oscar Wilde');
    expect(cards[0].querySelector('.text')?.textContent).toContain('Be yourself');
    expect(cards[1].querySelector('.author')?.textContent).toContain('Mark Twain');
  });

  it('shows the empty message when the API returns no quotes', async () => {
    httpMock.expectOne(LIST_URL).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message')?.textContent).toContain(
      'No quotes are available yet.',
    );
    expect(element().querySelectorAll('.card').length).toBe(0);
  });

  it('shows the error message when the request fails', async () => {
    httpMock
      .expectOne(LIST_URL)
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    const message = element().querySelector('.message.error');
    expect(message?.textContent).toContain('Could not load quotes');
    expect(element().querySelectorAll('.card').length).toBe(0);
  });

  it('emits the quote ID of the card that was clicked', async () => {
    const quoteSelected = vi.fn();
    fixture.componentInstance.quoteSelected.subscribe(quoteSelected);

    httpMock.expectOne(LIST_URL).flush(quotes);
    await fixture.whenStable();
    fixture.detectChanges();

    element().querySelectorAll<HTMLButtonElement>('.card')[1].click();

    expect(quoteSelected).toHaveBeenCalledOnce();
    expect(quoteSelected).toHaveBeenCalledWith(2);
  });

  it('marks only the selected card with the selected class and aria-pressed="true"', async () => {
    httpMock.expectOne(LIST_URL).flush(quotes);
    await fixture.whenStable();

    fixture.componentRef.setInput('selectedId', 2);
    fixture.detectChanges();

    const cards = element().querySelectorAll('.card');
    expect(cards[0].classList.contains('selected')).toBe(false);
    expect(cards[0].getAttribute('aria-pressed')).toBe('false');
    expect(cards[1].classList.contains('selected')).toBe(true);
    expect(cards[1].getAttribute('aria-pressed')).toBe('true');
  });
});
