import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConsultancyPaymentPage } from './consultancy-payment';
import { GstState } from './payment.api';
import { PaymentStep } from './payment-step';
import { SurveillancePaymentPage } from './surveillance-payment';
import { gstinEntryError, tanEntryError } from './tax-check';

const UP: GstState = { code: '09', name: 'Uttar Pradesh' };
const WRONG_STATE = 'The GSTIN of a unit in Uttar Pradesh starts with 09. Please check the first two digits.';
const WRONG = 'Please enter valid GSTIN.';
const ROW = { Total: 5000, ApplicantContributionAfterSubsidy: 5000, SubsidyLabel: '(0%)' };

/** 2026-12-23 (the user: "Please show the error message at the time of data entry only"), on each of the three payment pages. */
const PAGES = [
  { name: 'certification', page: PaymentStep, level: 'Silver', api: '/api/msme/payments', walk: false },
  { name: 'surveillance', page: SurveillancePaymentPage, level: 'Silver', api: '/api/msme/surveillance-payments', walk: true },
  { name: 'handholding', page: ConsultancyPaymentPage, level: 'Silver', api: '/api/msme/consultancy-payments', walk: true },
];

describe.each(PAGES)('GSTIN and TAN on the $name payment', ({ page, level, api, walk }) => {
  let fixture: ComponentFixture<unknown>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }
  const go = async () => { (el.querySelector('.pd-go') as HTMLButtonElement).click(); await settle(); };

  async function open(gstState: GstState | null = UP) {
    await TestBed.configureTestingModule({ imports: [page], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    window.scrollTo = () => undefined;
    fixture = TestBed.createComponent<unknown>(page);
    fixture.componentRef.setInput('certification', level);
    el = fixture.nativeElement;
    await settle();
    if (walk) {
      http.expectOne(`${api}/${level}/status`).flush({ certification: level, eligible: true, enabled: true, nextMilestone: 2, canPay: true, refusal: null });
      await settle();
      http.expectOne('/api/msme/profile').flush({ msme: {}, basicInfo: {} });
      (el.querySelector('input[name="consent"]') as HTMLInputElement).click();
      await settle();
      await go();
      await go();
    }
    http.expectOne(`${api}/${level}/options`).flush({ certification: level, milestone: 2, withReward: null, withoutReward: ROW, rewardAvailable: false, udyamPan: null, gstState });
    await settle();
  }

  const choose = async (name: string, value: string) => { (el.querySelector(`input[name="${name}"][value="${value}"]`) as HTMLInputElement).click(); await settle(); };
  const box = (name: string) => el.querySelector(`input[name="${name}"]`) as HTMLInputElement;
  const type = async (name: string, value: string) => { box(name).value = value; box(name).dispatchEvent(new Event('input')); await settle(); };
  const leave = async (name: string) => { box(name).dispatchEvent(new Event('blur')); await settle(); };
  const gstinError = () => el.querySelector('[data-gstin-error]')?.textContent ?? null;
  const tanError = () => el.querySelector('[data-tan-error]')?.textContent ?? null;
  const pay = async () => { (el.querySelector('.pay-btn') as HTMLButtonElement).click(); await settle(); };

  afterEach(() => http.verify());

  it('tells a wrong state and a wrong character while typing, and clears once right', async () => {
    await open();
    await choose('unitGstin', 'Yes');
    await type('gstin', '0');
    expect(gstinError()).toBeNull();
    await type('gstin', '07');
    expect(gstinError()).toBe(WRONG_STATE);
    expect(box('gstin').getAttribute('aria-invalid')).toBe('true');
    await type('gstin', '09abc');
    expect(gstinError()).toBeNull();
    expect(box('gstin').value).toBe('09ABC');
    await type('gstin', '09ABC1');
    expect(gstinError()).toBe(WRONG);
    await type('gstin', '09ABCDE1234F1Z5');
    expect(gstinError()).toBeNull();
    expect(box('gstin').getAttribute('aria-invalid')).toBeNull();
  });

  it('tells an unfinished number on leaving the box, until it is right', async () => {
    await open();
    await choose('unitGstin', 'Yes');
    await type('gstin', '09ABCDE');
    expect(gstinError()).toBeNull();
    await leave('gstin');
    expect(gstinError()).toBe(WRONG);
    await type('gstin', '09ABCDE1234F1Z5');
    expect(gstinError()).toBeNull();

    await choose('tdsDeductible', 'Yes');
    await type('tan', 'abcd1');
    expect(tanError()).toBeNull();
    await leave('tan');
    expect(tanError()).toBe('Please enter valid TAN Number.');
    await type('tan', 'abcd12345e');
    expect(tanError()).toBeNull();
    expect(box('tan').value).toBe('ABCD12345E');
    await type('tan', '1');
    expect(tanError()).toBe('Please enter valid TAN Number.');
  });

  it('keeps only the 01 to 38 rule when the state of the unit is not known', async () => {
    await open(null);
    await choose('unitGstin', 'Yes');
    await type('gstin', '3');
    expect(gstinError()).toBeNull();
    await type('gstin', '39');
    expect(gstinError()).toBe(WRONG);
    await type('gstin', '07ABCDE1234F1Z5');
    expect(gstinError()).toBeNull();
  });

  it('does not pay with a wrong number, and brings out no number message of its own', async () => {
    await open();
    await pay();
    expect(el.querySelectorAll('.pst-err').length).toBe(2); // both questions: "This is required."
    await choose('unitGstin', 'Yes');
    await choose('tdsDeductible', 'No');
    await type('gstin', '09ABCDE');
    await pay();
    expect(gstinError()).toBeNull();
    await type('gstin', '07ABCDE1234F1Z5');
    await pay();
    expect(gstinError()).toBe(WRONG_STATE);
    http.expectNone(`${api}/gstin`);
    http.expectNone(`${api}/${level}/checkout`);
  });
});

describe('the number checks', () => {
  it('names no state when the server has no name for it', () => {
    expect(gstinEntryError('07', false, { code: '09', name: '' })).toBe('The GSTIN of this unit starts with 09. Please check the first two digits.');
  });

  it('has no message for an empty box', () => {
    expect(gstinEntryError(' ', true, UP)).toBeNull();
    expect(tanEntryError('', true)).toBeNull();
  });
});
