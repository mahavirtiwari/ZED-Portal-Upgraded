import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { BasicCellTemplate, BasicCompare, BasicInfo, BasicRow, BasicSideData, SA_FORM, basicGroups, basicRows, normalise, tidyCountry } from './basic-compare';
import { BeforeAccept } from './before-accept';
import { BASIC_INFO } from './basic-compare.testing';

function side(columns: Record<string, string>, extra: Partial<BasicSideData> = {}): BasicSideData {
  return { column: (c) => columns[c] ?? '', products: [], raw: [], custom: {}, ...extra };
}

describe('Basic information from App Forms (2026-12-02)', () => {
  it('lists the questions in App Forms order with the Admin\'s labels, numbered, the site-only fields last', () => {
    const info: BasicInfo = {
      ...BASIC_INFO,
      forms: [
        { ...BASIC_INFO.forms[0], fields: BASIC_INFO.forms[0].fields.map((f) => (f.key === 'domesticCustomers' ? { ...f, label: 'Main buyers in India' } : f)) },
        { ...BASIC_INFO.forms[1], fields: [...BASIC_INFO.forms[1].fields, { key: 'cf_shift', label: 'Shifts worked', type: 'number', custom: true }] },
      ],
      values: { [SA_FORM]: { cf_shift: { value: '2' } } },
    };
    const rows = basicRows(info, side({}), side({}), true);
    expect(rows[0]).toMatchObject({ no: 1, key: 'siteExteriorPhotos', label: 'Site Exterior Photos (max. 2 photos)' });
    expect(rows.find((r) => r.key === 'domesticCustomers')!.label).toBe('Main buyers in India');
    const last = rows.at(-1)!;
    expect(last).toMatchObject({ key: 'cf_shift', no: rows.length });
    expect(last.da.asked).toBe(false);
    expect(last.sa.text).toBe('2');
    // The site form has no site exterior photos.
    expect(rows[0].sa.asked).toBe(false);
  });

  it('asks a question only when its condition is met, as the apps do (per side)', () => {
    const none = basicRows(BASIC_INFO, side({ RawMaterialImported: 'No' }), side({ SaRawMaterialImported: 'No' }), true).map((r) => r.key);
    expect(none).not.toContain('internationalCustomers');
    expect(none).not.toContain('rawMaterialsList');
    const rows = basicRows(BASIC_INFO,
      side({ RawMaterialImported: 'Yes', InternationalCustomers: 'Bosch' }, { products: [{ name: 'Bolt', exported: 'Yes' }] }),
      side({ SaRawMaterialImported: 'No' }, { products: [{ name: 'Bolt', exported: 'No' }] }), true);
    const intl = rows.find((r) => r.key === 'internationalCustomers')!;
    expect([intl.da.asked, intl.sa.asked]).toEqual([true, false]);
    expect(intl.da.text).toBe('Bosch');
    expect(intl.differs).toBe(false);
    const raw = rows.find((r) => r.key === 'rawMaterialsList')!;
    expect([raw.da.asked, raw.sa.asked]).toEqual([true, false]);
  });

  it('marks a site answer that differs, ignoring case, spaces, list order and the record\'s "-"', () => {
    const rows = basicRows(BASIC_INFO,
      side({ DomesticCustomers: 'Tata,  Mahindra', EnergySources: 'Solar, Electricity', InternationalCustomers: '-', OutsourcedProcesses: 'Painting' }),
      side({ SaDomesticCustomers: 'mahindra, TATA', SaEnergySources: 'Electricity', SaOutsourcedProcesses: '' }), true);
    const differs = (key: string) => rows.find((r) => r.key === key)!.differs;
    expect(differs('domesticCustomers')).toBe(false);
    expect(differs('energySources')).toBe(true);
    // A blank site answer is not a difference.
    expect(differs('outsourcedProcesses')).toBe(false);
    expect(differs('siteExteriorPhotos')).toBe(false);
    expect(normalise(' A , b ')).toBe('a,b');
    // Before the site visit nothing differs.
    expect(basicRows(BASIC_INFO, side({ EnergySources: 'Solar' }), side({}), false).some((r) => r.differs)).toBe(false);
  });

  it('compares the repeating rows by their texts in any order, not by position', () => {
    const steel = { rawMaterialName: 'Steel', rawMaterialPercentage: '20', countryName: 'China, Japan' };
    const copper = { rawMaterialName: 'Copper', rawMaterialPercentage: '5', countryName: 'Chile' };
    const same = basicRows(BASIC_INFO, side({ RawMaterialImported: 'Yes' }, { raw: [steel, copper] }),
      side({ SaRawMaterialImported: 'Yes' }, { raw: [{ ...copper }, { ...steel, countryName: 'japan, china' }] }), true);
    expect(same.find((r) => r.key === 'rawMaterialsList')!.differs).toBe(false);
    const other = basicRows(BASIC_INFO, side({ RawMaterialImported: 'Yes' }, { raw: [steel] }), side({ SaRawMaterialImported: 'Yes' }, { raw: [copper] }), true);
    expect(other.find((r) => r.key === 'rawMaterialsList')!.differs).toBe(true);
  });

  it('groups the questions into the approved sections and reads a capacity value with its unit as one line (2026-12-15)', () => {
    const rows = basicRows(BASIC_INFO, side({ AuditsConducted: 'Yes', ManufacturingCapacityUnits: 'Litre', ManufacturingCapacityValue: '28' }), side({}), false);
    const groups = basicGroups(rows);
    expect(groups.map((g) => g.id)).toEqual(groups.map((g) => g.id).slice().sort((x, y) =>
      ['photos', 'products', 'business', 'raw', 'capacity', 'other', 'more'].indexOf(x) - ['photos', 'products', 'business', 'raw', 'capacity', 'other', 'more'].indexOf(y)));
    const capacity = groups.find((g) => g.id === 'capacity')!;
    expect(capacity.items.map((it) => [it.row.key, it.unit?.key])).toEqual([
      ['monthlyManufacturingCapacityValue', 'monthlyManufacturingCapacityUnits'], ['monthlyUtilizationValue', 'monthlyUtilizationUnits']]);
    expect(capacity.items.map((it) => it.no)).toEqual([`${capacity.no}.1`, `${capacity.no}.2`]);
    expect(tidyCountry('AndorrA, USA, India')).toBe('Andorra, USA, India');
  });

  it('gives nothing without the forms', () => {
    expect(basicRows(null, side({}), side({}), true)).toEqual([]);
  });
});

@Component({
  imports: [BasicCompare, BasicCellTemplate],
  template: `
    <zed-basic-compare title="Basic Information" [rows]="rows()" [showSa]="showSa()" [saCaptured]="captured()">
      <ng-template zedBasicCell="siteExteriorPhotos" side="da"><span class="own-cell">photos here</span></ng-template>
    </zed-basic-compare>
  `,
})
class CompareHost {
  readonly showSa = signal(true);
  readonly captured = signal(false);
  readonly rows = signal<BasicRow[]>(basicRows(BASIC_INFO,
    side({ RawMaterialImported: 'Yes', DomesticCustomers: 'Tata' }, { raw: [{ rawMaterialName: 'Steel', rawMaterialPercentage: '20', countryName: 'AndorrA' }] }),
    side({}), false));
}

describe('zed-basic-compare', () => {
  it('shows three columns with separators, the page\'s own cells, the app\'s column labels and "Not captured yet"', async () => {
    const fixture = TestBed.createComponent(CompareHost);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.zb-title')).toBeNull(); // 2026-12-03: the tab's heading names it
    expect(el.querySelector('.zb-card')!.getAttribute('aria-label')).toBe('Basic Information');
    // 2026-12-15 (the user, approved design): the questions in sections listed on the left, one section shown at a time.
    expect([...el.querySelectorAll('[data-nav]')].map((b) => b.getAttribute('data-nav'))).toEqual([...el.querySelectorAll('[data-group]')].map((q) => q.getAttribute('data-group')));
    expect([...el.querySelectorAll('[data-group]')].filter((q) => !(q as HTMLElement).hidden).length).toBe(1);
    expect(el.querySelector('[data-q="siteExteriorPhotos"] .zb-da .own-cell')!.textContent).toBe('photos here');
    expect(el.querySelector('[data-q="domesticCustomers"] .zb-da .zb-text')!.textContent!.trim()).toBe('Tata');
    // 2026-12-20: answers kept as points ("• point" per line) show a line each.
    expect(el.querySelector('[data-q="domesticCustomers"] .zb-da .zb-text')!.classList).toContain('zed-lines');
    expect([...el.querySelectorAll('[data-q="rawMaterialsList"] .zb-da th')].map((h) => h.textContent!.trim())).toEqual(['#', 'Name of Raw Material', '% of raw material imported', 'Name of Country']);
    // The imported share with "%", a country typed "AndorrA" as "Andorra".
    expect([...el.querySelectorAll('[data-q="rawMaterialsList"] .zb-da td')].map((h) => h.textContent!.trim())).toEqual(['1', 'Steel', '20%', 'Andorra']);
    // Before the site visit it opens on Desktop, without a side label; Compare shows both sides, each labelled.
    const first = el.querySelector<HTMLElement>('[data-group]')!;
    expect(first.querySelector<HTMLElement>('.zb-sa')!.hidden).toBe(true);
    expect(el.querySelector('.zb-side')).toBeNull();
    first.querySelector<HTMLButtonElement>('[data-view="compare"]')!.click();
    fixture.detectChanges();
    expect(first.querySelector<HTMLElement>('.zb-sa')!.hidden).toBe(false);
    expect([...el.querySelectorAll('.zb-side')].slice(0, 2).map((h) => h.textContent!.trim())).toEqual(['Desktop (DA) · ZED MSME app', 'Site (SA) · ZED SA app']);
    expect(el.querySelector('[data-q="domesticCustomers"] .zb-sa [data-pending]')!.textContent!.trim()).toBe('Not captured yet');
    // Next moves to the next section.
    first.querySelector<HTMLButtonElement>('[data-move="next"]')!.click();
    fixture.detectChanges();
    expect(first.hidden).toBe(true);
    expect(el.querySelectorAll('[data-group]')[1].hasAttribute('hidden')).toBe(false);
    expect(el.querySelector('[data-nav].on')!.getAttribute('data-nav')).toBe(el.querySelectorAll('[data-group]')[1].getAttribute('data-group'));
    fixture.componentInstance.showSa.set(false);
    fixture.detectChanges();
    expect(el.querySelector('.zb-sa')).toBeNull();
    expect(el.querySelector('.zb-grid')!.classList).toContain('zb-two');
  });
});

@Component({
  imports: [BeforeAccept],
  template: `<zed-before-accept zedId="ZEDMSME000005" [validate]="validate()" (openBasic)="opened = opened + 1" />`,
})
class AcceptHost {
  readonly validate = signal(false);
  opened = 0;
}

describe('zed-before-accept', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(others: { unitName: string; address: string }[], validate: boolean) {
    const fixture = TestBed.createComponent(AcceptHost);
    fixture.componentInstance.validate.set(validate);
    fixture.detectChanges();
    http.expectOne('/api/staff/msme-profile/ZEDMSME000005/same-pan').flush({ pan: 'ABCDE1234F', this: null, others });
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('is hidden when there is nothing to check', async () => {
    const fixture = await render([], false);
    expect(fixture.nativeElement.querySelector('[data-before-accept]')).toBeNull();
  });

  it('lists the same PAN units and "Validate the photos", which asks for Basic information', async () => {
    const fixture = await render([{ unitName: 'Pump Two', address: 'Plot 2, Guntur' }], true);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.zc-ba-head')!.textContent!.trim()).toBe('Before you accept · 2 checks');
    expect(el.querySelector('[data-check="same-pan"] b')!.textContent!.trim()).toBe('Same PAN: 1 other ZED unit is registered with PAN ABCDE1234F');
    expect(el.querySelector('[data-check="same-pan"] .zc-ba-muted')!.textContent!.trim()).toBe('Check that this is a different plant.');
    expect(el.querySelector('[data-check="photos"] b')!.textContent!.trim()).toBe('Validate the photos');
    expect(el.querySelector('zed-same-pan-drawer')).toBeNull();
    el.querySelector<HTMLButtonElement>('[data-check="photos"] .zc-ba-link')!.click();
    expect(fixture.componentInstance.opened).toBe(1);
    el.querySelector<HTMLButtonElement>('[data-check="same-pan"] .zc-ba-link')!.click();
    fixture.detectChanges();
    expect(el.querySelector('zed-same-pan-drawer')).not.toBeNull();
  });

  it('shows only the photos row when the PAN has no other unit', async () => {
    const fixture = await render([], true);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.zc-ba-head')!.textContent!.trim()).toBe('Before you accept · 1 check');
    expect(el.querySelector('[data-check="same-pan"]')).toBeNull();
  });
});

