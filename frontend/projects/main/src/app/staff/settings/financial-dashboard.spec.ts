import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { FIN_DASHBOARD_API } from '../financial-dashboard/financial-dashboard.api';
import { FinSettingsResponse, FinancialDashboardSettingsPage } from './financial-dashboard';

/** 2026-12-09 (approved Financial dashboard): Admin → Settings → Financial dashboard. */
describe('FinancialDashboardSettingsPage', () => {
  let fixture: ComponentFixture<FinancialDashboardSettingsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const api = `${FIN_DASHBOARD_API}/settings`;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const settings = (): FinSettingsResponse => ({
    modules: [
      { key: 'fee-assessment', kind: 'subsidy', defaultLabel: 'ZED Certification fee subsidy', label: null, on: true, amounts: ['govt', 'state'], choices: ['govt', 'state'], order: 1 },
      { key: 'fa', kind: 'reimbursement', defaultLabel: 'Financial Assistance reimbursements', label: 'FA', on: true, amounts: ['sanctioned', 'paid', 'pending'], choices: ['sanctioned', 'paid', 'pending'], order: 2 },
      { key: 'payout-agency', kind: 'payout', defaultLabel: 'Agency payouts', label: null, on: false, amounts: ['sanctioned', 'paid', 'pending'], choices: ['sanctioned', 'paid', 'pending'], order: 3 },
    ],
    panels: [{ key: 'card-total', on: true }, { key: 'chart-ageing', on: false }],
    unit: 'lakh', period: 'current-fy', paidWhen: 'status',
    units: ['lakh', 'crore', 'rupees'], periods: ['current-fy', 'previous-fy', 'all'], paidWhens: ['status', 'reference'],
  });

  async function open() {
    await TestBed.configureTestingModule({ imports: [FinancialDashboardSettingsPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(FinancialDashboardSettingsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(api).flush(settings());
    await settle();
  }

  afterEach(() => http.verify());

  it('lists the modules in their order with their labels and amounts', async () => {
    await open();
    const rows = [...el.querySelectorAll('[data-module]')];
    expect(rows.map((r) => r.getAttribute('data-module'))).toEqual(['fee-assessment', 'fa', 'payout-agency']);
    expect((rows[1].querySelector('input[type="text"]') as HTMLInputElement).value).toBe('FA');
    expect(rows[1].textContent).toContain('Standard: Financial Assistance reimbursements');
    expect(rows[2].classList).toContain('off');
    expect((rows[0].querySelector('[data-amount="state"]') as HTMLInputElement).checked).toBe(true);
    expect(el.querySelector('table')!.classList).toContain('table-zed');
    expect((el.querySelector('[data-save]') as HTMLButtonElement).disabled).toBe(true);
  });

  it('saves the order, the switches, the amounts, the panels and the defaults', async () => {
    await open();
    const rows = () => [...el.querySelectorAll('[data-module]')];
    // Move the payouts up, switch them on and count only the paid amount.
    (rows()[2].querySelectorAll('.fs-move')[0] as HTMLButtonElement).click();
    await settle();
    const payouts = rows()[1];
    expect(payouts.getAttribute('data-module')).toBe('payout-agency');
    const on = payouts.querySelector('input[type="checkbox"]') as HTMLInputElement;
    on.checked = true;
    on.dispatchEvent(new Event('change'));
    for (const a of ['sanctioned', 'pending']) {
      const box = payouts.querySelector(`[data-amount="${a}"]`) as HTMLInputElement;
      box.checked = false;
      box.dispatchEvent(new Event('change'));
    }
    const panel = el.querySelector('[data-panel="chart-ageing"] input') as HTMLInputElement;
    panel.checked = true;
    panel.dispatchEvent(new Event('change'));
    const unit = el.querySelector('#fs-unit') as HTMLSelectElement;
    unit.value = 'crore';
    unit.dispatchEvent(new Event('change'));
    await settle();
    (el.querySelector('[data-save]') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.url === api && r.method === 'PUT');
    expect(put.request.body.modules.map((m: { key: string }) => m.key)).toEqual(['fee-assessment', 'payout-agency', 'fa']);
    expect(put.request.body.modules[1]).toEqual({ key: 'payout-agency', on: true, label: null, amounts: ['paid'] });
    expect(put.request.body.modules[2].label).toBe('FA');
    expect(put.request.body.panels).toEqual(['card-total', 'chart-ageing']);
    expect(put.request.body.unit).toBe('crore');
    put.flush({ message: 'Financial dashboard settings saved.' });
    await settle();
    http.expectOne(api).flush(settings());
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('saved');
  });

  it('asks for an amount on a module switched on', async () => {
    await open();
    const fa = el.querySelector('[data-module="fa"]') as HTMLElement;
    for (const a of ['sanctioned', 'paid', 'pending']) {
      const box = fa.querySelector(`[data-amount="${a}"]`) as HTMLInputElement;
      box.checked = false;
      box.dispatchEvent(new Event('change'));
    }
    await settle();
    (el.querySelector('[data-save]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Tick at least one amount for FA');
  });
});
