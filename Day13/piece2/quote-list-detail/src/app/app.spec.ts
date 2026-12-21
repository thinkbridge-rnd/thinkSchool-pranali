import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { App } from './app';
import { Quote } from './models/quote';

const LIST_URL = 'http://localhost:5183/api/quotes?page=1&size=100';
const DETAIL_URL = (id: number): string => `http://localhost:5183/api/quotes/${id}`;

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

describe('App', () => {
  let fixture: ComponentFixture<App>;
  let httpMock: HttpTestingController;

  const element = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(App);
    fixture.detectChanges();
  });

  afterEach(() => httpMock.verify());

  it('loads the list, selects a quote and shows its detail', async () => {
    httpMock.expectOne(LIST_URL).flush(quotes);
    await fixture.whenStable();
    fixture.detectChanges();

    element().querySelectorAll<HTMLButtonElement>('.card')[1].click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    httpMock.expectOne(DETAIL_URL(2)).flush(quotes[1]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(element().querySelector('.detail .text')?.textContent).toContain(quotes[1].text);
    expect(element().querySelector('.card.selected .author')?.textContent).toContain(
      'Mark Twain',
    );
  });
});
