import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmService } from '../confirm-dialog';
import { AppFieldItem, AppFormDetails, AppFormItem, AppFormsPage } from './app-forms';

describe('AppFormsPage', () => {
  let fixture: ComponentFixture<AppFormsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const url = '/api/staff/settings/app-forms';
  const formUrl = `${url}/msme.basicInfo`;

  const field = (key: string, label: string, more: Partial<AppFieldItem> = {}): AppFieldItem => ({
    key, label, help: null, heading: null, type: 'text', required: true, enabled: true, active: true, custom: false, section: 'basic', order: 10,
    options: null, optionsSource: null, maxItems: null, shownWhen: null, standardLabel: label, standardHelp: null, standardRequired: true,
    customised: false, updatedBy: null, updatedOn: null, columns: null, ...more,
  });
  const forms: AppFormItem[] = [
    { key: 'msme.basicInfo', name: 'Basic Information', app: 'MSME app / Bronze surveillance app', fields: 4, customFields: 1, disabled: 1, updatedOn: null },
    { key: 'assessor.basicInfo', name: 'Basic Information', app: 'Site assessment app', fields: 3, customFields: 0, disabled: 0, updatedOn: '2026-11-18T23:22:10' },
  ];
  const details = (): AppFormDetails => ({
    levels: [{ code: 'Bronze', name: 'Bronze' }, { code: 'ZEDX', name: 'ZED-X' }],
    form: forms[0],
    version: 'abc',
    numbered: false,
    sections: [{ key: 'basic', label: 'Basic Information' }],
    customTypes: ['text', 'number', 'decimal', 'date', 'yesno', 'dropdown', 'multiselect', 'checkboxes', 'photo'],
    fields: [
      field('auditsConducted', 'Audited by a third party?', { type: 'yesno', standardLabel: 'Whether 3rd Party Financial Audits are conducted?', customised: true,
        updatedBy: 'ADMIN1', updatedOn: '2026-11-18T23:22:10' }),
      field('productDetailsList', 'Products', {
        type: 'rows', order: 20,
        columns: [field('productDetailsList/productName', 'Name of Product manufactured'), field('productDetailsList/productPhoto', 'Product Photo', { type: 'photo', enabled: false }),
          field('productDetailsList/internationalCustomers', 'Key International Customers', { shownWhen: 'Whether Exported? is Yes' })],
      }),
      field('cf_sector', 'Sector', { type: 'dropdown', custom: true, order: 25, options: ['Auto', 'Textile'], standardLabel: null, standardRequired: null, customised: true }),
      field('internationalCustomers', 'Key International Customers', { order: 30, active: false, shownWhen: 'Whether Exported? is Yes' }),
    ],
  });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const rows = () => [...el.querySelectorAll('tbody tr')].map((r) => r.textContent!.replace(/\s+/g, ' ').trim());
  const row = (key: string) => el.querySelector(`tr[data-key="${key}"]`) as HTMLElement;
  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button, input[type=button]')].find((b) => (b.textContent || (b as HTMLInputElement).value).trim() === text) as HTMLButtonElement;
  const type = async (input: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };

  async function reloaded(message: string) {
    await settle();
    http.expectOne((r) => r.method === 'GET' && r.url === formUrl).flush(details());
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain(message);
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [AppFormsPage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(AppFormsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(url).flush(forms);
    http.expectOne('/api/staff/masters/sectors').flush([{ id: 1, code: '24', name: 'Basic metals' }, { id: 2, code: '62', name: 'IT services' }]);
    await settle();
    http.expectOne(formUrl).flush(details());
    await settle();
  });

  afterEach(() => http.verify());

  it('shows the change times (saved in UTC) in Indian time', () => {
    // 2026-11-19 (admin audit): "Changed 18-11-2026 23:22" for a change at 04:52 IST on the 19th.
    expect(el.querySelector('.form-tile[data-key="assessor.basicInfo"] .tile-updated')!.textContent!.trim()).toBe('Changed 19-11-2026');
    expect(row('auditsConducted').querySelector('.changed-on')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Changed 19-11-2026 04:52 by ADMIN1');
  });

  it('lists the fields of the first form with their columns, type, required and status', () => {
    // One tile per form, with its counts; the first chosen.
    const tiles = [...el.querySelectorAll('.form-tile')].map((t) => [...t.querySelectorAll('.tile-name, .tile-app, .tile-counts span')].map((x) => x.textContent!.trim()));
    expect(tiles[0]).toEqual(['Basic Information', 'MSME app / Bronze surveillance app', '4 fields', '1 added', '1 disabled']);
    expect(tiles[1]).toEqual(['Basic Information', 'Site assessment app', '3 fields']);
    expect(el.querySelector('.form-tile.active')!.getAttribute('data-key')).toBe('msme.basicInfo');
    const r = rows();
    expect(r.length).toBe(7);
    expect(r[0]).toContain('Audited by a third party?');
    expect(r[0]).toContain('Standard: Whether 3rd Party Financial Audits are conducted?');
    expect(r[0]).toContain('Yes / No');
    expect(r[0]).toContain('All levels');
    expect(r[0]).toContain('All sectors');
    expect(r[2]).toContain('↳ Name of Product manufactured');
    expect(r[3]).toContain('↳ Product Photo');
    expect(r[3]).toContain('Off');
    // 2026-12-29: a detail of the product asked for one answer of the same product.
    expect(r[4]).toContain('↳ ');
    expect(r[4]).toContain('Asked when Whether Exported? is Yes');
    expect(r[5]).toContain('Added');
    expect(r[5]).toContain('Choices: Auto, Textile');
    expect(r[6]).toContain('Asked when Whether Exported? is Yes');
    expect(r[6]).toContain('Not shown (depends on a disabled field)');
    expect(button('Reset', row('auditsConducted'))).toBeTruthy();
    expect(button('Reset', row('cf_sector'))).toBeUndefined();
    expect(button('↑', row('auditsConducted')).disabled).toBe(true);
  });

  it('edits a standard field without changing its type', async () => {
    button('Edit', row('auditsConducted')).click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    expect(dialog.querySelector('.type-grid')).toBeNull();
    expect(dialog.textContent).toContain('The type of a standard field cannot be changed');
    // Every level and every sector until "Only these" opens the list.
    expect(dialog.querySelector('zed-multi-select')).toBeNull();
    await type(dialog.querySelector('#fieldHelp') as HTMLTextAreaElement, 'Statutory audits do not count');
    (dialog.querySelector('#fieldRequired') as HTMLInputElement).click();
    // V4: asked for ZED-X only, of units of NIC sector 62.
    const pick = (id: string, label: string) =>
      ([...dialog.querySelectorAll(`#${id} ~ ul label, zed-multi-select label`)].find((l) => l.textContent!.trim() === label)!.querySelector('input') as HTMLInputElement).click();
    button('Only these levels', dialog).click();
    button('Only these sectors', dialog).click();
    await settle();
    pick('fieldLevels', 'ZED-X');
    pick('fieldSectors', '62 - IT services');
    await settle();
    button('Save', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/fields`);
    expect(put.request.body).toEqual({
      key: 'auditsConducted', label: 'Audited by a third party?', help: 'Statutory audits do not count', type: null, required: false, enabled: true,
      section: null, options: null, levels: ['ZEDX'], nicSectors: ['62'], validationRequired: false, columns: null, maxItems: null, whenField: null, whenEquals: null, maxLength: null, min: null, max: null,
    });
    put.flush({ message: 'Field saved.' });
    await reloaded('Field saved.');
  });

  it('adds repeating entries with their columns (2026-11-16)', async () => {
    (fixture.componentInstance as unknown as { details: { set(d: AppFormDetails): void } }).details.set({ ...details(), customTypes: [...details().customTypes, 'rows'] });
    await settle();
    button('Add field').click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    await type(dialog.querySelector('#fieldLabel') as HTMLInputElement, 'Machines');
    (dialog.querySelector('#type-rows') as HTMLInputElement).click();
    await settle();
    expect(dialog.querySelector('[data-columns]')).toBeTruthy();
    await type(dialog.querySelector('[aria-label="Column 1 label"]') as HTMLInputElement, 'Machine name');
    button('Add column', dialog).click();
    await settle();
    await type(dialog.querySelector('[aria-label="Column 2 label"]') as HTMLInputElement, 'Photo');
    const typeSelect = dialog.querySelector('[aria-label="Column 2 type"]') as HTMLSelectElement;
    typeSelect.value = 'photo';
    typeSelect.dispatchEvent(new Event('change'));
    await settle();
    expect(dialog.querySelector('[aria-label="Column 2 photos"]')).toBeTruthy();
    expect(dialog.querySelector('#fieldValidated')).toBeNull();
    button('Save', dialog).click();
    await settle();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${formUrl}/fields`);
    expect(post.request.body).toEqual(expect.objectContaining({
      label: 'Machines', type: 'rows', validationRequired: false, maxItems: null, whenField: null, whenEquals: null, maxLength: null, min: null, max: null,
      columns: [
        { key: null, label: 'Machine name', type: 'text', required: true, options: null, maxItems: null, help: null },
        { key: null, label: 'Photo', type: 'photo', required: false, options: null, maxItems: 1, help: null },
      ],
    }));
    post.flush({ message: 'Field added.', key: 'cf_machines' });
    await reloaded('Field added.');
  });

  it('adds a photo field asked only for a Yes of another question (2026-12-09)', async () => {
    button('Add field').click();
    await settle();
    const dialog = el.querySelector('[role=dialog]') as HTMLElement;
    await type(dialog.querySelector('#fieldLabel') as HTMLInputElement, 'Representative selfie');
    (dialog.querySelector('#type-text') as HTMLInputElement).click();
    await settle();
    // Text: the most characters; numbers: the allowed range.
    expect(dialog.querySelector('#fieldMaxLength')).toBeTruthy();
    (dialog.querySelector('#type-number') as HTMLInputElement).click();
    await settle();
    expect(dialog.querySelector('#fieldMin')).toBeTruthy();
    (dialog.querySelector('#type-photo') as HTMLInputElement).click();
    await settle();
    await type(dialog.querySelector('#fieldPhotos') as HTMLInputElement, '3');
    expect(dialog.querySelector('#fieldValidated')).toBeNull();
    button('Only for an answer of another question', dialog).click();
    await settle();
    const target = dialog.querySelector('#whenField') as HTMLSelectElement;
    expect([...target.options].map((o) => o.textContent!.trim())).toEqual(['Choose a question', 'Audited by a third party?', 'Sector']);
    target.value = 'auditsConducted';
    target.dispatchEvent(new Event('change'));
    await settle();
    expect([...(dialog.querySelector('#whenEquals') as HTMLSelectElement).options].map((o) => o.value)).toEqual(['Yes', 'No']);
    expect(dialog.querySelector('[data-when-note]')!.textContent).toContain('Only when "Audited by a third party?" is Yes.');
    button('Save', dialog).click();
    await settle();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${formUrl}/fields`);
    expect(post.request.body).toEqual(expect.objectContaining({ type: 'photo', maxItems: 3, whenField: 'auditsConducted', whenEquals: 'Yes', validationRequired: false }));
    post.flush({ message: 'Field added.', key: 'cf_representative_selfie' });
    await reloaded('Field added.');
  });

  it('changes the number of photos of a standard photo field that allows it, and says when it is fixed (2026-12-09)', async () => {
    const d = details();
    d.fields.push(field('siteExteriorPhotos', 'Site Exterior Photos', { type: 'photo', order: 40, maxItems: 2, maxItemsLimit: 5 }));
    (fixture.componentInstance as unknown as { details: { set(v: AppFormDetails): void } }).details.set(d);
    await settle();
    button('Edit', row('siteExteriorPhotos')).click();
    await settle();
    let dialog = el.querySelector('[role=dialog]') as HTMLElement;
    expect((dialog.querySelector('#fieldPhotos') as HTMLInputElement).value).toBe('2');
    await type(dialog.querySelector('#fieldPhotos') as HTMLInputElement, '4');
    button('Save', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/fields`);
    expect(put.request.body).toEqual(expect.objectContaining({ key: 'siteExteriorPhotos', type: null, maxItems: 4 }));
    put.flush({ message: 'Field saved.' });
    await reloaded('Field saved.');
    // The product photo column: one photo per product, fixed.
    button('Edit', row('productDetailsList/productPhoto')).click();
    await settle();
    dialog = el.querySelector('[role=dialog]') as HTMLElement;
    expect(dialog.querySelector('#fieldPhotos')).toBeNull();
    expect(dialog.textContent).toContain('Fixed: the app and the records keep 1 photo here.');
  });

  it('adds a drop-down field with its choices', async () => {
    button('Add field').click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    await type(dialog.querySelector('#fieldLabel') as HTMLInputElement, 'Sector of the unit');
    // The form is not one an assessor checks (canValidate not sent): no "Validation required".
    expect(dialog.querySelector('#fieldValidated')).toBeNull();
    // The type as tiles, text first.
    expect(dialog.querySelector('.type-tile.active')!.textContent).toContain('Text');
    (dialog.querySelector('#type-dropdown') as HTMLInputElement).click();
    await settle();
    expect(dialog.querySelector('.type-tile.active')!.textContent).toContain('Drop-down (one choice)');
    // 2026-12-09: the only choice can be removed too (Save then asks for one).
    (dialog.querySelector('[aria-label="Remove choice 1"]') as HTMLButtonElement).click();
    await settle();
    expect(dialog.querySelector('[aria-label="Choice 1"]')).toBeNull();
    expect(dialog.textContent).toContain('No choices yet. Add at least one before saving.');
    button('Add choice', dialog).click();
    await settle();
    await type(dialog.querySelector('[aria-label="Choice 1"]') as HTMLInputElement, 'Auto');
    button('Add choice', dialog).click();
    await settle();
    await type(dialog.querySelector('[aria-label="Choice 2"]') as HTMLInputElement, ' Textile ');
    // The preview draws the drop-down with its first choice, and who is asked.
    expect(dialog.querySelector('.dialog-preview .pf-select')!.textContent!.trim()).toBe('Auto');
    expect(dialog.querySelector('.dialog-preview')!.textContent).toContain('Asked for every level, of units of every sector.');
    button('Add choice', dialog).click();
    await settle();
    (dialog.querySelector('#fieldRequired') as HTMLInputElement).click();
    await settle();
    button('Save', dialog).click();
    await settle();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${formUrl}/fields`);
    expect(post.request.body).toEqual({
      key: null, label: 'Sector of the unit', help: null, type: 'dropdown', required: true, enabled: true, section: 'basic', options: ['Auto', 'Textile'],
      levels: [], nicSectors: [], validationRequired: false, columns: null, maxItems: null, whenField: null, whenEquals: null, maxLength: null, min: null, max: null,
    });
    post.flush({ title: 'Please add at least one choice.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('[role=dialog] .alert-danger')).toBeTruthy();
    button('Save', el.querySelector('[role=dialog]')!).click();
    await settle();
    http.expectOne((r) => r.method === 'POST').flush({ message: 'Field added.', key: 'cf_sector_of_the_unit' });
    await reloaded('Field added.');
    expect(el.querySelector('[role=dialog]')).toBeNull();
  });

  it('marks an own field "Validation required" (App Forms checked by the assessor, migration 0080)', async () => {
    const withValidation = (): AppFormDetails => {
      const d = details();
      d.canValidate = true;
      d.fields = d.fields.map((f) => (f.key === 'cf_sector' ? { ...f, validationRequired: true }
        : f.key === 'productDetailsList' ? { ...f, noValidation: 'The assessor already checks this answer on the desktop assessment.' } : f));
      return d;
    };
    (fixture.componentInstance as unknown as { details: { set(d: AppFormDetails): void } }).details.set(withValidation());
    await settle();
    expect(row('cf_sector').textContent).toContain('Validated');
    expect(row('auditsConducted').textContent).not.toContain('Validated');

    // 2026-11-16: a standard field with one answer has the switch too (sent with the save).
    button('Edit', row('auditsConducted')).click();
    await settle();
    const std = el.querySelector('[role=dialog] #fieldValidated') as HTMLInputElement;
    expect(std.checked).toBe(false);
    std.click();
    await settle();
    button('Save', el.querySelector('[role=dialog]')!).click();
    await settle();
    const stdPut = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/fields`);
    expect([stdPut.request.body.key, stdPut.request.body.validationRequired]).toEqual(['auditsConducted', true]);
    stdPut.flush({ message: 'Field saved.' });
    await reloaded('Field saved.');
    (fixture.componentInstance as unknown as { details: { set(d: AppFormDetails): void } }).details.set(withValidation());
    await settle();

    // Products: checked on the desktop assessment already; a note instead of the switch.
    button('Edit', row('productDetailsList')).click();
    await settle();
    expect(el.querySelector('[role=dialog] #fieldValidated')).toBeNull();
    expect(el.querySelector('[role=dialog] [data-no-validation]')!.textContent).toContain('already checks');
    button('Cancel', el.querySelector('[role=dialog]')!).click();
    await settle();

    button('Edit', row('cf_sector')).click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    const toggle = dialog.querySelector('#fieldValidated') as HTMLInputElement;
    expect(dialog.textContent).toContain('Not valid raises an NC on this field.');
    expect(toggle.checked).toBe(true);
    toggle.click();
    await settle();
    button('Save', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/fields`);
    expect(put.request.body.validationRequired).toBe(false);
    put.flush({ message: 'Field saved.' });
    await reloaded('Field saved.');
  });

  it('marks an own photo field "Validation required" too (2026-12-21)', async () => {
    (fixture.componentInstance as unknown as { details: { set(d: AppFormDetails): void } }).details.set({ ...details(), canValidate: true });
    await settle();
    button('Add field').click();
    await settle();
    const dialog = el.querySelector('[role=dialog]') as HTMLElement;
    await type(dialog.querySelector('#fieldLabel') as HTMLInputElement, 'Electricity bill');
    (dialog.querySelector('#type-photo') as HTMLInputElement).click();
    await settle();
    await type(dialog.querySelector('#fieldPhotos') as HTMLInputElement, '2');
    const toggle = dialog.querySelector('#fieldValidated') as HTMLInputElement;
    expect(toggle).toBeTruthy();
    expect(dialog.textContent).toContain('Not valid raises an NC on this field.');
    toggle.click();
    await settle();
    button('Save', dialog).click();
    await settle();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${formUrl}/fields`);
    expect(post.request.body).toEqual(expect.objectContaining({ label: 'Electricity bill', type: 'photo', maxItems: 2, validationRequired: true }));
    post.flush({ message: 'Field added.', key: 'cf_electricity_bill' });
    await reloaded('Field added.');
  });

  it('empties the levels when switched back to every level', async () => {
    button('Edit', row('cf_sector')).click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    button('Only these levels', dialog).click();
    await settle();
    ([...dialog.querySelectorAll('zed-multi-select label')].find((l) => l.textContent!.trim() === 'ZED-X')!.querySelector('input') as HTMLInputElement).click();
    await settle();
    expect(dialog.querySelector('.dialog-preview')!.textContent).toContain('Asked for ZED-X');
    button('Every level', dialog).click();
    await settle();
    expect(dialog.querySelector('#fieldLevels')).toBeNull();
    button('Save', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/fields`);
    expect(put.request.body.levels).toEqual([]);
    put.flush({ message: 'Field saved.' });
    await reloaded('Field saved.');
  });

  it('moves a field down, disables a column and resets a field', async () => {
    button('↓', row('auditsConducted')).click();
    await settle();
    const order = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/order`);
    expect(order.request.body).toEqual({ section: 'basic', keys: ['productDetailsList', 'auditsConducted', 'cf_sector', 'internationalCustomers'] });
    order.flush({ message: 'Order saved.' });
    await reloaded('Order saved.');

    (row('productDetailsList/productName').querySelector('[role=switch]') as HTMLInputElement).click();
    await settle();
    const enabled = http.expectOne((r) => r.method === 'PUT' && r.url === `${formUrl}/enabled`);
    expect(enabled.request.body).toEqual({ key: 'productDetailsList/productName', enabled: false });
    enabled.flush({ message: '"Name of Product manufactured" is no longer shown in the apps.' });
    await reloaded('is no longer shown in the apps.');

    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('Reset', row('auditsConducted')).click();
    await settle();
    expect(ask).toHaveBeenCalledWith(expect.objectContaining({ title: 'Reset to the Standard Field?' }));
    const reset = http.expectOne((r) => r.method === 'POST' && r.url === `${formUrl}/reset`);
    expect(reset.request.body).toEqual({ key: 'auditsConducted' });
    reset.flush({ message: 'The standard field is shown again.' });
    await reloaded('The standard field is shown again.');
  });

  // ---------- 2026-12-23: the handholding form (approved design app-forms-sections-design.html) ----------

  const consultant = (): AppFormDetails => ({
    ...details(), canEditSections: true, caseStudyFigures: ['TotalCost'],
    form: { ...forms[0], sections: 3, sectionsOff: 1 },
    sections: [
      { key: 'safety', label: 'Occupational Safety', enabled: false, custom: false, milestone: null, standardLabel: 'Occupational Safety' },
      { key: 'basic', label: 'Energy', enabled: true, custom: false, milestone: null, standardLabel: 'Energy' },
      { key: 'sec_savings', label: 'Savings', enabled: true, custom: true, milestone: 3, standardLabel: null },
    ],
    fields: [...details().fields, field('cf_energy', 'Savings from energy', { type: 'number', custom: true, section: 'sec_savings', milestone: 3, caseStudy: 'saving', caseStudyFigure: 'TotalCost' }),
      field('safety.accidents', 'Accidents', { section: 'safety', active: false })],
  });
  async function openConsultant() {
    (el.querySelector('.form-tile') as HTMLButtonElement).click();
    await settle();
    http.expectOne(formUrl).flush(consultant());
    await settle();
  }
  async function answer(method: string, path: string, body: unknown, reply: Record<string, unknown> = { message: 'Done.' }) {
    await settle();
    const r = http.expectOne((x) => x.method === method && x.url === `${formUrl}${path}`);
    expect(r.request.body).toEqual(body);
    r.flush(reply);
    await settle();
    http.expectOne((x) => x.method === 'GET' && x.url === formUrl).flush(consultant());
    await settle();
  }
  const card = (key: string) => el.querySelector(`article[data-section="${key}"]`) as HTMLElement;

  it('switches a section on, moves it, and shows when each is asked', async () => {
    await openConsultant();
    expect(el.querySelector('.form-tile')!.textContent).toContain('3 sections, 1 switched off');
    expect(card('safety').textContent).toContain('Switched off. New cases are not asked this field.');
    expect(card('sec_savings').textContent).toContain('Milestone 3 only');
    expect(card('sec_savings').querySelector('[data-case-study]')!.textContent).toBe('As a saving');
    (card('safety').querySelector('input[role=switch]') as HTMLInputElement).click();
    await answer('PUT', '/sections/enabled', { key: 'safety', enabled: true });
    (card('safety').querySelector('[aria-label="Move down"]') as HTMLButtonElement).click();
    await answer('PUT', '/sections/order', { keys: ['basic', 'safety', 'sec_savings'] });
    expect((card('sec_savings').querySelector('[aria-label="Move down"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it('adds a section and goes on to its first field, a saving with the figure behind it', async () => {
    await openConsultant();
    button('Add section').click();
    await settle();
    await type(el.querySelector('#sectionName') as HTMLInputElement, 'Savings');
    button('Milestone 3 only').click();
    await settle();
    button('Save and add fields').click();
    await answer('POST', '/sections', { key: null, label: 'Savings', help: null, milestone: 3, after: 'sec_savings' }, { message: 'Section added.', key: 'sec_savings' });
    expect(el.querySelector('#fieldTitle')!.textContent).toContain('Add field');
    expect((el.querySelector('#fieldSection') as HTMLSelectElement).value).toBe('sec_savings');
    expect(el.querySelector('[data-asked-fixed]')!.textContent).toContain('Milestone 3 only');
    const saving = () => el.querySelector('input[name=caseStudy][value=saving]') as HTMLInputElement;
    expect(saving().disabled).toBe(true); // a text field
    await type(el.querySelector('#fieldLabel') as HTMLInputElement, 'Savings from overtime');
    (el.querySelector('#type-number') as HTMLInputElement).click();
    await settle();
    saving().click();
    await settle();
    const figure = el.querySelector('#caseStudyFigure') as HTMLSelectElement;
    figure.value = 'TotalCost';
    figure.dispatchEvent(new Event('change'));
    await settle();
    button('Save').click();
    await settle();
    const post = http.expectOne((x) => x.method === 'POST' && x.url === `${formUrl}/fields`);
    expect(post.request.body).toMatchObject({ label: 'Savings from overtime', type: 'number', section: 'sec_savings', milestone: 3, caseStudy: 'saving', caseStudyBetter: null, caseStudyFigure: 'TotalCost' });
    post.flush({ message: 'Added.' });
    await settle();
    http.expectOne(formUrl).flush(consultant());
    await settle();
  });

  it('a before / after field is asked at both milestones; choosing one milestone takes it out of the case study', async () => {
    await openConsultant();
    button('Add field').click();
    await settle();
    (el.querySelector('#type-decimal') as HTMLInputElement).click();
    const section = el.querySelector('#fieldSection') as HTMLSelectElement;
    section.value = 'basic';
    section.dispatchEvent(new Event('change'));
    await settle();
    const compare = () => el.querySelector('input[name=caseStudy][value=compare]') as HTMLInputElement;
    compare().click();
    await settle();
    expect(button('Lower is better').classList).toContain('active');
    button('Milestone 1 only').click();
    await settle();
    expect(compare().checked).toBe(false);
    expect(button('Lower is better')).toBeUndefined();
    button('Cancel').click();
    await settle();
  });

  it('renames a standard section and deletes an added one after a question', async () => {
    await openConsultant();
    button('Edit', card('basic').querySelector('.mv')!).click();
    await settle();
    expect(button('Delete section')).toBeUndefined();
    await type(el.querySelector('#sectionName') as HTMLInputElement, 'Energy and power');
    button('Save').click();
    await answer('PUT', '/sections', { key: 'basic', label: 'Energy and power', help: null, milestone: null, after: null });
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('Edit', card('sec_savings').querySelector('.mv')!).click();
    await settle();
    button('Delete section').click();
    await answer('POST', '/sections/delete', { key: 'sec_savings' });
  });

  it('switches to another form', async () => {
    (el.querySelector('.form-tile[data-key="assessor.basicInfo"]') as HTMLButtonElement).click();
    await settle();
    http.expectOne(`${url}/assessor.basicInfo`).flush({ ...details(), form: forms[1], numbered: true, fields: [field('auditsConducted', 'Audits?')] });
    await settle();
    expect(rows()).toEqual([expect.stringContaining('Audits?')]);
    expect(el.querySelector('.form-tile.active')!.getAttribute('data-key')).toBe('assessor.basicInfo');
  });
});
