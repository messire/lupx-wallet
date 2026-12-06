import { HttpClientTestingModule, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../../environments/environment';
import { stubNativeDialog } from '@shared/testing/dialog.testing';
import { CreditorsComponent } from './creditors-page.component';

const api = environment.apiBaseUrl;
const page = (data: unknown[]) => ({ data, pagination: { nextCursor: null, hasMore: false } });

describe('CreditorsComponent', () => {
  let httpMock: HttpTestingController;
  let restoreDialog: () => void;

  function setup() {
    TestBed.configureTestingModule({ imports: [CreditorsComponent, HttpClientTestingModule], providers: [provideRouter([])] });
    httpMock = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(CreditorsComponent);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => (restoreDialog = stubNativeDialog()));
  afterEach(() => {
    TestBed.resetTestingModule();
    restoreDialog();
  });

  it('lists creditors (inactive included) with a link to their loans and no debts link', () => {
    const fixture = setup();
    const request = httpMock.expectOne((req) => req.url === `${api}/creditors`);
    expect(request.request.params.get('includeInactive')).toBe('true');
    request.flush(page([{ id: 'cr-1', name: 'Банк', isActive: true }]));
    fixture.detectChanges();

    const element: HTMLElement = fixture.nativeElement;
    const link = element.querySelector('a[href="/obligations/loans?creditorId=cr-1"]');
    expect(link?.textContent?.trim()).toBe('Кредиты');
    expect(element.textContent).not.toContain('Долги');
    expect(httpMock.match((req) => req.url.includes('/debts'))).toHaveLength(0);
  });

  it('adds a creditor and keeps the list sorted by name', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/creditors`).flush(page([{ id: 'cr-2', name: 'Яков', isActive: true }]));
    const component = fixture.componentInstance;
    component.creditorForm.setValue({ name: ' Анна ' });
    component.addCreditor();
    const post = httpMock.expectOne(`${api}/creditors`);
    expect(post.request.body).toEqual({ name: 'Анна' });
    post.flush({ id: 'cr-3', name: 'Анна', isActive: true });
    expect(component.creditors().map((creditor) => creditor.name)).toEqual(['Анна', 'Яков']);
    expect(component.successMessage()).toBe('Кредитор добавлен');
  });

  it('renders the list through slot creditors.list and handles its intents (rename, deactivate, delete)', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/creditors`).flush(page([{ id: 'cr-1', name: 'Банк', isActive: true }]));
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const button = (label: string) => element.querySelector(`app-creditors-list button[aria-label="${label}"]`) as HTMLButtonElement;

    button('Переименовать кредитора: Банк').click();
    expect(fixture.componentInstance.renameCreditor()?.id).toBe('cr-1');
    fixture.componentInstance.closeRename();

    button('Удалить кредитора: Банк').click();
    expect(fixture.componentInstance.deleteCreditorTarget()?.id).toBe('cr-1');
    fixture.componentInstance.closeDeleteCreditor();

    button('Деактивировать кредитора: Банк').click();
    httpMock.expectOne(`${api}/creditors/cr-1/deactivate`).flush({ id: 'cr-1', name: 'Банк', isActive: false });
    fixture.detectChanges();
    expect(element.textContent).toContain('Деактивирован');
  });

  it('shows the load error of the list with a retry that reloads it', () => {
    const fixture = setup();
    httpMock.expectOne((req) => req.url === `${api}/creditors`).flush({ detail: 'Сбой' }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(fixture.componentInstance.creditorsListVm().status).toBe('error');
    fixture.componentInstance.onCreditorsListAction({ type: 'retry' });
    httpMock.expectOne((req) => req.url === `${api}/creditors`).flush(page([]));
    expect(fixture.componentInstance.creditorsListVm().status).toBe('empty');
  });
});
