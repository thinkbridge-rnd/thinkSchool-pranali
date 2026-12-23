import { HttpRequest, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Quote } from '../models/quote';
import { QuotesListComponent } from './quotes-list.component';

const API_URL = 'http://localhost:5183/api/quotes';

// Matches a GET for one page. The component asks for 11 items per page (10 plus one probe).
const pageRequest =
  (page: number, size: number) =>
  (req: HttpRequest<unknown>): boolean =>
    req.method === 'GET' &&
    req.url === API_URL &&
    req.params.get('page') === String(page) &&
    req.params.get('size') === String(size);

// Builds quotes with ids from `first` to `first + count - 1`.
function makeQuotes(first: number, count: number): Quote[] {
  return Array.from({ length: count }, (_, i) => ({
    id: first + i,
    author: `Author ${first + i}`,
    text: `Quote ${first + i}`,
    createdByUserId: null,
    createdAt: '2026-12-14T00:00:00+00:00',
  }));
}

// Lets pending promise continuations run. The component sends the next chunk request only after
// `await` resumes, which happens after the current test code has returned from flush().
const settle = (): Promise<void> => new Promise(resolve => setTimeout(resolve));

describe('QuotesListComponent', () => {
  let fixture: ComponentFixture<QuotesListComponent>;
  let httpMock: HttpTestingController;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(element().querySelectorAll('button')).find(
      b => b.textContent?.trim() === label,
    ) as HTMLButtonElement | undefined;

  const cardIds = (): number[] =>
    Array.from(element().querySelectorAll('.card')).map(card =>
      Number((card.querySelector('.text')?.textContent ?? '').replace(/\D/g, '')),
    );

  // Completes the request for the first page and waits for the view to update.
  async function flushFirstPage(items: Quote[]): Promise<void> {
    httpMock.expectOne(pageRequest(1, 11)).flush(items);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [QuotesListComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuotesListComponent);
    fixture.componentRef.setInput('selectedId', null);
    // The first change detection runs ngOnInit, which sends the first page request.
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('sends one request for the first page when created (10 quotes plus one probe)', () => {
    const requests = httpMock.match(pageRequest(1, 11));
    expect(requests.length).toBe(1);

    requests[0].flush([]);
  });

  it('shows the loading message while the request is pending', () => {
    expect(element().querySelector('.message')?.textContent).toContain('Loading quotes…');

    httpMock.expectOne(pageRequest(1, 11)).flush([]);
  });

  it('shows at most 10 cards and enables Next when an 11th item comes back', async () => {
    await flushFirstPage(makeQuotes(1, 11));

    expect(element().querySelectorAll('.card').length).toBe(10);
    expect(button('Next')?.disabled).toBe(false);
    expect(button('Previous')?.disabled).toBe(true);
    expect(element().querySelector('.page-indicator')?.textContent).toContain('Page 1');
  });

  it('shows every quote and disables Next when fewer than 11 come back', async () => {
    await flushFirstPage(makeQuotes(1, 3));

    expect(element().querySelectorAll('.card').length).toBe(3);
    expect(button('Next')?.disabled).toBe(true);
  });

  it('Next loads page 2, and Previous returns to page 1', async () => {
    await flushFirstPage(makeQuotes(1, 11));

    button('Next')?.click();
    httpMock.expectOne(pageRequest(2, 11)).flush(makeQuotes(11, 2));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.page-indicator')?.textContent).toContain('Page 2');
    expect(cardIds()).toEqual([11, 12]);
    expect(button('Previous')?.disabled).toBe(false);
    expect(button('Next')?.disabled).toBe(true);

    button('Previous')?.click();
    httpMock.expectOne(pageRequest(1, 11)).flush(makeQuotes(1, 11));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.page-indicator')?.textContent).toContain('Page 1');
    expect(button('Previous')?.disabled).toBe(true);
  });

  it('shows the empty message when the API returns no quotes', async () => {
    await flushFirstPage([]);

    expect(element().querySelector('.message')?.textContent).toContain(
      'No quotes are available yet.',
    );
    expect(element().querySelectorAll('.card').length).toBe(0);
  });

  it('shows the empty-page message on a later page with no items', async () => {
    await flushFirstPage(makeQuotes(1, 11));

    button('Next')?.click();
    httpMock.expectOne(pageRequest(2, 11)).flush([]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.message')?.textContent).toContain(
      'No quotes on this page.',
    );
    expect(button('Previous')?.disabled).toBe(false);
  });

  it('shows an alert with Try again, which requests the same page again', async () => {
    httpMock
      .expectOne(pageRequest(1, 11))
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain(
      'Could not load quotes',
    );

    button('Try again')?.click();
    httpMock.expectOne(pageRequest(1, 11)).flush(makeQuotes(1, 2));
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelectorAll('.card').length).toBe(2);
  });

  it('shows the API validation message for a 4xx response instead of the server-error text', async () => {
    httpMock.expectOne(pageRequest(1, 11)).flush(
      {
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { pagination: ['Page must be positive and size must be between 1 and 100.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();
    fixture.detectChanges();

    const alert = element().querySelector('[role="alert"]')?.textContent ?? '';
    expect(alert).toContain('Page must be positive and size must be between 1 and 100.');
    expect(alert).not.toContain('Check that the API is running');
  });

  it('emits the quote ID of the card that was clicked', async () => {
    const quoteSelected = vi.fn();
    fixture.componentInstance.quoteSelected.subscribe(quoteSelected);

    await flushFirstPage(makeQuotes(1, 2));

    element().querySelectorAll<HTMLButtonElement>('.card')[1].click();

    expect(quoteSelected).toHaveBeenCalledOnce();
    expect(quoteSelected).toHaveBeenCalledWith(2);
  });

  it('marks only the selected card with the selected class and aria-pressed="true"', async () => {
    await flushFirstPage(makeQuotes(1, 2));

    fixture.componentRef.setInput('selectedId', 2);
    fixture.detectChanges();

    const cards = element().querySelectorAll('.card');
    expect(cards[0].classList.contains('selected')).toBe(false);
    expect(cards[0].getAttribute('aria-pressed')).toBe('false');
    expect(cards[1].classList.contains('selected')).toBe(true);
    expect(cards[1].getAttribute('aria-pressed')).toBe('true');
  });

  it('showNewQuote shows the last page with the new quote labelled "Just added"', async () => {
    await flushFirstPage(makeQuotes(1, 3));

    const done = fixture.componentInstance.showNewQuote(3);
    // With fewer than 100 quotes, one chunk request covers everything.
    httpMock.expectOne(pageRequest(1, 100)).flush(makeQuotes(1, 3));
    await done;
    fixture.detectChanges();

    expect(cardIds()).toEqual([1, 2, 3]);
    const newCard = element().querySelector('.card.new');
    expect(newCard?.textContent).toContain('Just added');
    expect(newCard?.querySelector('.text')?.textContent).toContain('Quote 3');
    expect(button('Next')?.disabled).toBe(true);
  });

  it('showNewQuote finds the last page of 150 quotes with two chunk requests', async () => {
    await flushFirstPage(makeQuotes(1, 11));

    const done = fixture.componentInstance.showNewQuote(150);
    httpMock.expectOne(pageRequest(1, 100)).flush(makeQuotes(1, 100));
    // Chunk 1 is full, so the search continues with chunk 2 once the first response has been handled.
    await settle();
    httpMock.expectOne(pageRequest(2, 100)).flush(makeQuotes(101, 50));
    await done;
    fixture.detectChanges();

    expect(element().querySelector('.page-indicator')?.textContent).toContain('Page 15');
    expect(cardIds()).toEqual([141, 142, 143, 144, 145, 146, 147, 148, 149, 150]);
    expect(button('Next')?.disabled).toBe(true);
  });

  it('showNewQuote shows an error alert when a lookup request fails', async () => {
    await flushFirstPage(makeQuotes(1, 3));

    const done = fixture.componentInstance.showNewQuote(3);
    httpMock
      .expectOne(pageRequest(1, 100))
      .flush('Server error', { status: 500, statusText: 'Internal Server Error' });
    await done;
    fixture.detectChanges();

    expect(element().querySelector('[role="alert"]')?.textContent).toContain(
      'Could not load quotes',
    );
  });
});
