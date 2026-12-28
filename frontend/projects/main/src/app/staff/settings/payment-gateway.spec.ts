import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PaymentGatewayInfo, PaymentGatewayPage } from './payment-gateway';
import { ConfirmService } from '../confirm-dialog';

describe('PaymentGatewayPage', () => {
  const url = '/api/staff/settings/payment-gateway';
  let fixture: ComponentFixture<PaymentGatewayPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const info = (over: Partial<PaymentGatewayInfo['gateway']> = {}, invoices: Partial<PaymentGatewayInfo['invoices']> = {}): PaymentGatewayInfo => ({
    gateway: {
      inUse: 'file', problem: null, saved: null,
      file: { configured: true, merchantId: '111', mode: 'live', mobileConfigured: true },
      returnBase: 'https://zedv3.qci.org.in', testAllowed: false, ...over,
    },
    invoices: { enabled: false, erpReady: false, examples: ['ZEDM/2627/1', 'ZEDS/2627/1'], ...invoices },
    paymentsOn: true, gstinCheckOn: true,
  });

  async function create(data: PaymentGatewayInfo) {
    await TestBed.configureTestingModule({
      imports: [PaymentGatewayPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(PaymentGatewayPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(url).flush(data);
    await settle();
  }

  const input = (id: string) => el.querySelector(`#${id}`) as HTMLInputElement;
  const type = async (id: string, value: string) => {
    input(id).value = value;
    input(id).dispatchEvent(new Event('input'));
    await settle();
  };
  const forms = () => [...el.querySelectorAll('form')] as HTMLFormElement[];

  afterEach(() => http.verify());

  it('shows the server file in use, no test gateway on the live portal and invoices off', async () => {
    await create(info());
    expect(el.querySelector('[data-testid=gateway-in-use]')!.textContent).toContain('server settings file');
    expect(el.textContent).toContain('merchant 111, live gateway');
    expect((el.querySelector('input[name=mode][value=test]') as HTMLInputElement).disabled).toBe(true);
    expect(el.textContent).toContain('The test gateway cannot be used on the live portal.');
    expect(el.querySelector('[data-testid=invoices-state]')!.textContent!.trim()).toBe('Off');
    expect(el.textContent).toContain('ZEDM/2627/1 (Manufacturing), ZEDS/2627/1 (Services)');
    expect(el.textContent).toContain('Not set up (needed before switching on)');
    // No saved account: nothing to go back from.
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('Use server file again'))).toBe(false);
  });

  it('saves a new account and leaves blank keys out', async () => {
    await create(info());
    await type('pg-merchant', '998877');
    await type('pg-access', 'AVNEW00AA11BB22CC');
    await type('pg-key', '0123456789ABCDEF0123456789ABCDEF');
    await type('pg-rec', '0123456789ABCDEF0123456789ABCDEF');
    forms()[2].dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === url);
    expect(put.request.body).toEqual({
      mode: 'live', merchantId: '998877', accessCode: 'AVNEW00AA11BB22CC',
      workingKey: '0123456789ABCDEF0123456789ABCDEF', reconciliationKey: '0123456789ABCDEF0123456789ABCDEF',
      mobileAccessCode: null, mobileWorkingKey: null,
    });
    put.flush({ message: 'Payment gateway saved. Payments use this account within half a minute.' });
    await settle();
    http.expectOne(url).flush(info({
      inUse: 'page',
      saved: { merchantId: '998877', accessCode: 'AVNEW00AA11BB22CC', mode: 'live', workingKeySet: true, reconciliationKeySet: true, mobileAccessCode: null, mobileWorkingKeySet: false },
    }));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Payment gateway saved.');
    expect(el.querySelector('[data-testid=gateway-in-use]')!.textContent).toContain('the account saved here');
    // The keys are never shown again: the boxes are empty and say a key is saved.
    expect(input('pg-key').value).toBe('');
    expect(input('pg-key').placeholder).toContain('Saved (hidden)');
  });

  const savedAccount = { merchantId: '998877', accessCode: 'AVNEW00AA11BB22CC', mode: 'live' as const, workingKeySet: true, reconciliationKeySet: true, mobileAccessCode: null, mobileWorkingKeySet: false };

  it('switches the GSTIN check off only after a confirmation (2026-12-23)', async () => {
    await create(info());
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false).mockResolvedValue(true);
    expect(el.querySelector('[data-testid=gstin-state]')!.textContent!.trim()).toBe('On');
    const save = () => forms()[1].querySelector('button[type=submit]') as HTMLButtonElement;
    expect(save().disabled).toBe(true);
    ([...el.querySelectorAll('input[name=gstinCheck]')][1] as HTMLInputElement).click();
    await settle();
    expect(save().disabled).toBe(false);
    save().click();
    await settle();
    http.expectNone(`${url}/gstin-check`);
    save().click();
    await settle();
    expect(ask).toHaveBeenCalledTimes(2);
    const put = http.expectOne(`${url}/gstin-check`);
    expect(put.request.body).toEqual({ enabled: false });
    put.flush({ message: 'The GSTIN check is off.' });
    await settle();
    http.expectOne(url).flush({ ...info(), gstinCheckOn: false });
    await settle();
    expect(el.querySelector('[data-testid=gstin-state]')!.textContent!.trim()).toBe('Off');
  });

  it('shows one section at a time, picked on the left (2026-11-15)', async () => {
    await create(info());
    const shown = () => forms().filter((f) => !f.hidden).length;
    expect(shown()).toBe(1);
    expect(forms()[0].hidden).toBe(false);
    const erpButton = [...el.querySelectorAll('.pg-item')].find((b) => b.textContent!.includes('QCI ERP connection')) as HTMLButtonElement;
    erpButton.click();
    await settle();
    expect(shown()).toBe(1);
    expect(forms()[4].hidden).toBe(false);
    expect(el.querySelector('[data-testid=erp-in-use]')!.textContent).toContain('none');
  });

  it('saves the ERP connection and leaves a blank secret out', async () => {
    await create(info({}, {
      erp: { inUse: 'none', problem: null, saved: null, fileConfigured: false,
        defaults: { scope: 'https://api.businesscentral.dynamics.com/.default', customerEndpoint: 'Import_Customer_Data_Excel', invoiceEndpoint: 'Import_Invoice_Data_Excel', receiptEndpoint: 'Import_Receipt_Data_Excel' } },
    }));
    expect(input('erp-invoice').placeholder).toBe('Import_Invoice_Data_Excel');
    await type('erp-tenant', 'qci.onmicrosoft.com');
    await type('erp-client', 'abc-123');
    await type('erp-secret', 's3cret');
    await type('erp-base', 'https://api.example.test/Company/');
    forms()[4].dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/erp`);
    expect(put.request.body).toEqual({
      tenantId: 'qci.onmicrosoft.com', clientId: 'abc-123', clientSecret: 's3cret', companyBaseUrl: 'https://api.example.test/Company/',
      scope: null, customerEndpoint: null, invoiceEndpoint: null, receiptEndpoint: null,
    });
    put.flush({ message: 'ERP connection saved.' });
    await settle();
    http.expectOne(url).flush(info({}, { erpReady: true }));
    await settle();
    expect(input('erp-secret').value).toBe('');
  });

  it('says when invoices are on without the ERP connection, and sends a refused invoice again (2026-12-29)', async () => {
    await create(info({}, { enabled: true, erpReady: false }));
    expect(el.querySelector('[data-testid=invoices-waiting]')!.textContent).toContain('Payments get an invoice number and wait');
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Invoice')) as HTMLButtonElement).click();
    await settle();
    const row = { module: 'CONSULTANCY', paymentId: 7, zedId: 'ZEDM000001', unitName: 'Acme', certification: 'Silver', milestone: 2, invoiceNo: 'ZEDM/2627/7',
      paidOn: '2026-12-29T10:00:00', missing: 'both', status: 'failed', problem: 'BadRequest: Customer is blocked' };
    http.expectOne(`${url}/invoices/unsent`).flush([row, { ...row, module: 'ZED', paymentId: 8, milestone: null, status: 'waiting', problem: null, missing: 'receipt' }]);
    await settle();
    const rows = [...el.querySelectorAll('zed-unsent-invoices tbody tr')];
    expect(rows[0].textContent).toContain('Silver handholding, milestone 2');
    expect(rows[0].textContent).toContain('Customer is blocked');
    expect(rows[1].textContent).toContain('Waiting: sent automatically');
    (rows[0].querySelector('button') as HTMLButtonElement).click();
    await settle();
    const post = http.expectOne(`${url}/invoices/send-again`);
    expect(post.request.body).toEqual({ module: 'CONSULTANCY', paymentId: 7 });
    post.flush({ message: 'Invoice ZEDM/2627/7 sent.' });
    await settle();
    http.expectOne(`${url}/invoices/unsent`).flush([]);
    await settle();
    expect(el.querySelector('zed-unsent-invoices')!.textContent).toContain('Nothing is waiting');
    expect(el.querySelector('zed-unsent-invoices [role=status]')!.textContent).toContain('sent.');
  });

  it('switches invoices off', async () => {
    await create(info({}, { enabled: true, erpReady: true }));
    const save = () => forms()[3].querySelector('button[type=submit]') as HTMLButtonElement;
    expect(save().disabled).toBe(true);
    ([...el.querySelectorAll('input[name=invoices]')][1] as HTMLInputElement).click();
    await settle();
    expect(save().disabled).toBe(false);
    forms()[3].dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/invoices`);
    expect(put.request.body).toEqual({ enabled: false });
    put.flush({ message: 'Invoices are off.' });
    await settle();
    http.expectOne(url).flush(info({}, { enabled: false, erpReady: true }));
    await settle();
    expect(el.querySelector('[data-testid=invoices-state]')!.textContent!.trim()).toBe('Off');
  });

  it('saves the invoice setup with the switch; a default shows as an empty field', async () => {
    const defaults = {
      seriesManufacturing: 'ZEDM', seriesServices: 'ZEDS', board: 'ZED', portal: 'NDIE', locationCode: 'NDIE', feeLedger: 'ASSESSMENT FEE',
      itemBronze: 'ZMS - ZED BRONZE CERTIFICATION', itemSilver: 'ZMS - ZED SILVER CERTIFICATION', itemGold: 'ZMS - ZED GOLD CERTIFICATION',
      excludedUdyam: ['UDYAM-GJ-01-0013310', 'UDYAM-MH-23-0006117', 'UDYAM-UP-29-0003915'],
    };
    await create(info({}, { setup: { values: { ...defaults, board: 'ZEDX' }, defaults } }));
    expect(input('inv-series-m').value).toBe('');
    expect(input('inv-series-m').placeholder).toBe('ZEDM');
    expect(input('inv-board').value).toBe('ZEDX');
    const units = () => [...el.querySelectorAll('[data-testid=inv-units] .inv-tag')].map((t) => t.textContent!.replace('×', '').trim());
    expect(units()).toEqual(defaults.excludedUdyam);

    const set = (id: string, v: string) => { const i = input(id); i.value = v; i.dispatchEvent(new Event('input')); };
    set('inv-series-m', 'qzm');
    (el.querySelector('[aria-label="Remove UDYAM-MH-23-0006117"]') as HTMLButtonElement).click();
    set('inv-unit', 'udyam-12');
    const add = [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Add') as HTMLButtonElement;
    add.click();
    await settle();
    expect(el.querySelector('[role=alert].text-danger')!.textContent).toContain('UDYAM number');
    set('inv-unit', 'udyam-ka-03-0000001');
    add.click();
    await settle();
    expect(units()).toEqual(['UDYAM-GJ-01-0013310', 'UDYAM-UP-29-0003915', 'UDYAM-KA-03-0000001']);
    expect(el.textContent).toContain('e.g. QZM/2627/1');

    forms()[3].dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/invoices`);
    expect(put.request.body).toEqual({
      enabled: false,
      setup: {
        seriesManufacturing: 'qzm', seriesServices: '', board: 'ZEDX', portal: '', locationCode: '', feeLedger: '',
        itemBronze: '', itemSilver: '', itemGold: '', excludedUdyam: ['UDYAM-GJ-01-0013310', 'UDYAM-UP-29-0003915', 'UDYAM-KA-03-0000001'],
      },
    });
    put.flush({ message: 'Invoices are off.' });
    await settle();
    http.expectOne(url).flush(info());
    await settle();
  });

  it('goes back to the server file after confirming', async () => {
    await create(info({ inUse: 'page', saved: savedAccount }));
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const button = [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Use server file again')) as HTMLButtonElement;
    button.click();
    await settle();
    http.expectOne((r) => r.method === 'DELETE' && r.url === url).flush({ message: "Payments use the server file's account again within half a minute." });
    await settle();
    http.expectOne(url).flush(info());
    await settle();
    expect(el.querySelector('[data-testid=gateway-in-use]')!.textContent).toContain('server settings file');
  });

  it('switches online payments off', async () => {
    await create(info());
    expect(el.querySelector('[data-testid=payments-state]')!.textContent!.trim()).toBe('On');
    ([...el.querySelectorAll('input[name=payments]')][1] as HTMLInputElement).click();
    await settle();
    forms()[0].dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/payments`);
    expect(put.request.body).toEqual({ enabled: false });
    put.flush({ message: 'Online payments are off.' });
    await settle();
    http.expectOne(url).flush({ ...info(), paymentsOn: false });
    await settle();
    expect(el.querySelector('[data-testid=payments-state]')!.textContent!.trim()).toBe('Off');
  });
});
