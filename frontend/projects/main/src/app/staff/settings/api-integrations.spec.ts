import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmService } from '../confirm-dialog';
import { ApiIntegrationsPage } from './api-integrations';

describe('ApiIntegrationsPage', () => {
  let fixture: ComponentFixture<ApiIntegrationsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const url = '/api/staff/settings/integrations';

  const clients = [
    { id: 1, name: 'RAMP Dashboard', clientId: '4947838', createdDate: null, baseUrl: null, access: ['Encrypted lists (RAMP dashboard)'], lastTokenOn: null, enabled: true,
      maySubmitIncentives: false, updatedBy: null, updatedOn: null },
    { id: 3, name: 'Andhra Pradesh', clientId: 'AP01', createdDate: null, baseUrl: null, access: ['Incentive submission'], lastTokenOn: null, enabled: false,
      maySubmitIncentives: true, updatedBy: 'ADMIN1', updatedOn: '2026-10-28T10:00:00Z' },
  ];
  const groups = [{ key: 'lookups', name: 'Certificate lookups', usedBy: 'Banks', description: 'Details', endpoints: ['Msme/GetZedDetails'], enabled: true }];
  const outbound = [{ name: 'CCAvenue payment gateway', purpose: 'Payments', managedAt: 'Server', inV4: true }];

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function flushAll() {
    http.expectOne(`${url}/clients`).flush(clients);
    http.expectOne(`${url}/groups`).flush(groups);
    http.expectOne(`${url}/outbound`).flush(outbound);
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [ApiIntegrationsPage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(ApiIntegrationsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    flushAll();
    await settle();
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('lists the partners with what they may call, the API groups and the services ZED calls', () => {
    const rows = [...el.querySelectorAll('section[aria-labelledby="ai-clients"] tbody tr')].map((r) => r.textContent!.replace(/\s+/g, ' '));
    expect(rows[0]).toContain('RAMP Dashboard');
    expect(rows[0]).toContain('Encrypted lists (RAMP dashboard)');
    expect(rows[1]).toContain('Disabled');
    expect(el.querySelector('.ai-group')!.textContent).toContain('Msme/GetZedDetails');
    expect(el.querySelector('section[aria-labelledby="ai-outbound"]')!.textContent).toContain('In use');
  });

  it('enters, tests and removes the Udyami Bharat connection, and says when it is on without it (2026-12-29)', async () => {
    const component = fixture.componentInstance as unknown as { groups: { set(v: unknown): void } };
    const signIn = { ...groups[0], key: 'udyami-signin', name: 'Udyami Bharat sign-in', warning: 'The connection details are missing: client secret.' };
    component.groups.set([groups[0], signIn]);
    await settle();
    expect(el.querySelectorAll('.g-warn').length).toBe(1);
    expect(el.querySelector('.g-warn')!.textContent).toContain('client secret');
    const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === text)!;
    button('Connection details').click();
    await settle();
    const none = { inUse: 'none', problem: null, missing: ['client secret'], saved: null, fileConfigured: false, defaultReturnHosts: 'ubputl.com' };
    http.expectOne(`${url}/udyami`).flush(none);
    await settle();
    expect(el.querySelector('[data-testid=ubp-in-use]')!.textContent).toContain('Not complete');
    expect(button('Test connection')).toBeUndefined();

    const type = (id: string, value: string) => { const i = el.querySelector(`#${id}`) as HTMLInputElement; i.value = value; i.dispatchEvent(new Event('input')); };
    type('ai-ubp-token', 'https://ubp.example.test/token');
    type('ai-ubp-verify', 'https://ubp.example.test/verify');
    type('ai-ubp-client', 'zed');
    type('ai-ubp-secret', 's3cret');
    el.querySelector('.modal form')!.dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${url}/udyami`);
    expect(put.request.body).toEqual({ tokenUrl: 'https://ubp.example.test/token', verifyUrl: 'https://ubp.example.test/verify', clientId: 'zed', clientSecret: 's3cret', returnHosts: '' });
    put.flush({ message: 'Saved.' });
    await settle();
    http.expectOne(`${url}/udyami`).flush({ ...none, inUse: 'page', missing: [], saved: { tokenUrl: 'https://ubp.example.test/token', verifyUrl: 'https://ubp.example.test/verify', clientId: 'zed', clientSecretSet: true, returnHosts: '' } });
    await settle();
    flushAll();
    await settle();
    const secret = el.querySelector('#ai-ubp-secret') as HTMLInputElement;
    expect([secret.value, secret.type, secret.placeholder]).toEqual(['', 'password', 'Saved (hidden): leave blank to keep']);

    button('Test connection').click();
    await settle();
    http.expectOne(`${url}/udyami/test`).flush({ title: 'Udyami Bharat did not accept the client ID or secret.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.modal [role=alert]')!.textContent).toContain('did not accept');

    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('Remove').click();
    await settle();
    http.expectOne((r) => r.method === 'DELETE' && r.url === `${url}/udyami`).flush({ message: 'Removed.' });
    await settle();
    http.expectOne(`${url}/udyami`).flush(none);
    await settle();
    flushAll();
    await settle();
  });

  it('shows the counts, a tab per section and how each partner signs in', async () => {
    // 1 of 2 partners enabled, 1 of 1 API on, no token yet, 1 service in use.
    expect([...el.querySelectorAll('.stat-value')].map((v) => v.textContent!.replace(/\s+/g, ''))).toEqual(['1/2', '1/1', 'Noneyet', '1']);
    const section = (id: string) => el.querySelector(`section[aria-labelledby="${id}"]`) as HTMLElement;
    expect([section('ai-clients').hidden, section('ai-groups').hidden, section('ai-outbound').hidden]).toEqual([false, true, true]);
    ([...el.querySelectorAll('.ai-tab')].find((t) => t.textContent!.includes('Partner APIs')) as HTMLButtonElement).click();
    await settle();
    expect([section('ai-clients').hidden, section('ai-groups').hidden]).toEqual([true, false]);
    expect([...el.querySelectorAll('.ai-group .ep')].map((e) => e.textContent)).toEqual(['Msme/GetZedDetails']);

    const partner = (name: string) => [...el.querySelectorAll('.partner')].find((p) => p.textContent!.includes(name))!;
    expect(partner('RAMP').querySelector('.avatar')!.textContent).toBe('RD');
    expect(partner('RAMP').querySelector('.auth-chip')!.textContent).toBe('Client ID + key');
    expect(partner('Andhra').textContent).toContain('Submits incentives');
  });

  it('copies one value of a new partner on its own', async () => {
    const write = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: write }, configurable: true });
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === '+ Add partner') as HTMLButtonElement).click();
    await settle();
    const name = el.querySelector('#ai-add-name') as HTMLInputElement;
    name.value = 'SIDBI';
    name.dispatchEvent(new Event('input'));
    await settle();
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    http.expectOne((r) => r.method === 'POST').flush({ message: 'SIDBI added.', id: 9, clientId: '4947839', secret: 'ABCDEF0123', aesKey: null, aesIv: null });
    await settle();
    flushAll();
    await settle();
    const copyKey = [...el.querySelectorAll('.ai-secrets dd')].find((d) => d.textContent!.includes('ABCDEF0123'))!.querySelector('.copy-one') as HTMLButtonElement;
    copyKey.click();
    await settle();
    expect(write).toHaveBeenCalledWith('ABCDEF0123');
    expect(copyKey.textContent!.trim()).toBe('Copied');
  });

  it('disables a partner after a confirmation and does nothing when cancelled', async () => {
    const confirm = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    const disable = () => el.querySelector('[aria-label="Disable RAMP Dashboard"]') as HTMLButtonElement;
    expect(disable().textContent!.trim()).toBe('Disable');
    disable().click();
    await settle();
    http.expectNone((r) => r.method === 'PUT');

    expect(confirm).toHaveBeenCalledWith(expect.objectContaining({ title: 'Disable RAMP Dashboard?', danger: true }));
    confirm.mockResolvedValue(true);
    disable().click();
    await settle();
    const put = http.expectOne(`${url}/clients/1`);
    expect(put.request.body).toEqual({ enabled: false });
    put.flush({ message: 'RAMP Dashboard is disabled.' });
    await settle();
    flushAll();
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('is disabled');
  });

  it('enables a partner without asking and shows a refusal', async () => {
    const enable = el.querySelector('[aria-label="Enable Andhra Pradesh"]') as HTMLButtonElement;
    expect(enable.textContent!.trim()).toBe('Enable');
    enable.click();
    await settle();
    http.expectOne(`${url}/clients/3`).flush({ title: 'Not allowed.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Not allowed.');
  });

  it('edits a partner: name, address and incentive submission', async () => {
    (el.querySelector('[aria-label="Edit Andhra Pradesh"]') as HTMLButtonElement).click();
    await settle();
    const name = el.querySelector('#ai-name') as HTMLInputElement;
    const address = el.querySelector('#ai-url') as HTMLInputElement;
    expect(name.value).toBe('Andhra Pradesh');
    expect(el.querySelector('.modal-body')!.textContent).toContain('AP01');
    expect((el.querySelector('input[name="maySubmitIncentives"]') as HTMLInputElement).checked).toBe(true);

    address.value = 'state portal';
    address.dispatchEvent(new Event('input'));
    await settle();
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('.modal .help-block')!.textContent).toContain('http(s)://');
    http.expectNone((r) => r.method === 'PUT');

    address.value = 'https://ap.example.in';
    address.dispatchEvent(new Event('input'));
    name.value = 'Govt. of Andhra Pradesh';
    name.dispatchEvent(new Event('input'));
    (el.querySelector('input[name="maySubmitIncentives"]') as HTMLInputElement).click();
    await settle();
    (el.querySelector('.modal form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne(`${url}/clients/3/details`);
    expect(put.request.body).toEqual({ name: 'Govt. of Andhra Pradesh', baseUrl: 'https://ap.example.in', maySubmitIncentives: false });
    put.flush({ message: 'Govt. of Andhra Pradesh saved.' });
    await settle();
    flushAll();
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
    expect(el.querySelector('.alert-success')!.textContent).toContain('saved.');
  });

  it('adds a partner and shows its new key once', async () => {
    const add = [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === '+ Add partner') as HTMLButtonElement;
    add.click();
    await settle();
    const form = () => el.querySelector('.modal form') as HTMLFormElement;
    form().dispatchEvent(new Event('submit'));
    await settle();
    expect(el.querySelector('.modal .help-block')!.textContent).toContain("partner's name");
    http.expectNone((r) => r.method === 'POST');

    const name = el.querySelector('#ai-add-name') as HTMLInputElement;
    name.value = 'SIDBI';
    name.dispatchEvent(new Event('input'));
    (el.querySelector('input[name="encrypted"]') as HTMLInputElement).click();
    await settle();
    form().dispatchEvent(new Event('submit'));
    await settle();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${url}/clients`);
    expect(post.request.body).toEqual({ name: 'SIDBI', baseUrl: '', kind: 'token', maySubmitIncentives: false, encrypted: true });
    post.flush({ message: 'SIDBI added.', id: 9, clientId: '4947839', secret: 'ABCDEF0123', aesKey: 'a2V5', aesIv: 'aXY=' });
    await settle();
    flushAll();
    await settle();
    const shown = el.querySelector('.ai-secrets')!.textContent!;
    expect(shown).toContain('4947839');
    expect(shown).toContain('ABCDEF0123');
    expect(shown).toContain('a2V5');
    expect(el.querySelector('.modal .alert-warning')!.textContent).toContain('not shown again');
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Done') as HTMLButtonElement).click();
    await settle();
    expect(el.textContent).not.toContain('ABCDEF0123');
  });
});
