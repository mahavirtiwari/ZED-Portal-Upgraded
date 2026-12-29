import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { PRODUCT_BLOCKS } from '../case-overview/basic-compare.testing';
import { basicRows, filtered } from './basic-info-rows';
import { RemoteAssessmentPage } from './remote-assessment';
import { BasicField, RemoteDetails } from './remote.api';

const BASE = '/api/staff/remote/ZEDM000023/Bronze';

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

/** The unit's form as Admin → App Forms sets it (the API's basicFields): the Admin reworded and moved "outsourced". */
const FIELDS: BasicField[] = [
  { key: 'representativeSelfie', label: 'Representative Selfie', type: 'photo', editable: false },
  { key: 'siteExteriorPhotos', label: 'Site Exterior Photos (max. 2 photos)', type: 'photo', editable: false },
  { key: 'outsourcedProcesses', label: 'Processes outsourced (Admin)', type: 'text', da: 'OutsourcedProcesses', sa: 'SaOutsourcedProcesses', editable: true },
  { key: 'auditsConducted', label: 'Whether 3rd Party Financial Audits are conducted?', type: 'yesno', da: 'AuditsConducted', sa: 'SaAuditsConducted', editable: true },
  { key: 'productDetailsList', label: 'Products', type: 'rows', editable: false },
  { key: 'internationalCustomers', label: 'Key International Customers', type: 'text', whenField: 'productDetailsList/exported', whenEquals: 'Yes', da: 'InternationalCustomers', sa: 'SaInternationalCustomers', editable: true },
  { key: 'rawMaterialImported', label: 'Whether Raw Material is imported?', type: 'yesno', da: 'RawMaterialImported', sa: 'SaRawMaterialImported', editable: false },
  { key: 'rawMaterialsList', label: 'Raw Materials', type: 'rows', whenField: 'rawMaterialImported', whenEquals: 'Yes', editable: false },
  { key: 'monthlyManufacturingCapacityUnits', label: 'What is the unit monthly manufacturing capacity? (unit)', type: 'dropdown', options: ['Metric Ton', 'Litre', 'Meter', 'Number'], da: 'ManufacturingCapacityUnits', sa: 'SaManufacturingCapacityUnits', editable: true },
  { key: 'monthlyManufacturingCapacityValue', label: 'Monthly manufacturing capacity (value)', type: 'number', da: 'ManufacturingCapacityValue', sa: 'SaManufacturingCapacityValue', editable: true },
  { key: 'energySources', label: 'Energy Source(s) used', type: 'checkboxes', options: ['Electricity', 'Petrol', 'Diesel', 'Solar'], da: 'EnergySources', sa: 'SaEnergySources', editable: true },
];

function details(fields: BasicField[] | undefined = FIELDS): RemoteDetails {
  return {
    zedId: 'ZEDM000023',
    certification: 'Bronze',
    msme: {
      ZedId: 'ZEDM000023', CertificationStatus: 9, AuditsConducted: 'Yes', SaAuditsConducted: 'Yes', OutsourcedProcesses: 'Plating',
      RawMaterialImported: 'Yes', ManufacturingCapacityUnits: 'Metric Ton', SaManufacturingCapacityUnits: 'Number',
      ManufacturingCapacityValue: '120', EnergySources: 'Electricity,Diesel', SaEnergySources: 'Diesel, Electricity', IsSaVerified: null,
    },
    products: [{ Id: 31, ProductName: 'Hex bolts', Exported: 'No', IsSaVerified: 'Yes', RemotePhotos: [] }],
    rawMaterials: [{ RawMaterialName: 'Steel wire rod', Percentage: '30', CountryName: 'China' }],
    sections: [], requirements: [], options: [], subOptions: [], evidences: [], daPhotos: [],
    location: null, siteExteriorPhotos: [], siteTourPhotos: [], openMeeting: null, closeMeeting: null, selfies: [],
    permissions: { isLeadAssessor: true, canAssess: true },
    basicFields: fields,
  };
}

describe('Remote assessment Basic Info (2026-12-01, option A: one comparison table)', () => {
  let fixture: ComponentFixture<RemoteAssessmentPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function create(data: RemoteDetails) {
    await TestBed.configureTestingModule({
      imports: [RemoteAssessmentPage],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ zedId: 'ZEDM000023', certification: 'Bronze' }) } } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(RemoteAssessmentPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle(fixture);
    http.expectOne(BASE).flush(data);
    await settle(fixture);
    [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Basic Info')!.click();
    await settle(fixture);
  }

  const row = (key: string) => el.querySelector(`tr[data-basic="${key}"]`) as HTMLTableRowElement | null;
  const cells = (key: string) => [...row(key)!.querySelectorAll('td')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim());

  afterEach(() => {
    for (const r of http.match((req) => req.url.endsWith('/form-checks'))) r.flush({ applies: false, canCheck: false, round: 0, ncRound: false, items: [] });
    for (const r of http.match((req) => req.url.endsWith('/same-pan'))) r.flush({ pan: null, this: null, others: [] });
    for (const r of http.match((req) => req.url.startsWith('/api/staff/app-form-values/'))) r.flush([]);
    // 2026-12-04: the page's edit lease (staff/edit-guard.ts).
    for (const r of http.match((req) => req.url.endsWith('/lease'))) r.flush({ editing: true, token: 'x', heartbeatSeconds: 60 });
    http.verify();
  });

  it('lists the App Forms questions in groups, numbered, with both answers side by side and the match', async () => {
    // A remote case (held on a meeting link); an onsite case heads the column "Onsite answer" (remote-assessment.spec).
    await create({ ...details(), meetingLink: 'https://meet.example.test/abc' });
    expect([...el.querySelectorAll('.bi-cmp thead th')].map((h) => h.textContent!.trim()).slice(0, 5))
      .toEqual(['No.', 'Question', "Unit's answer (desktop)", 'Remote answer', 'Match']);
    expect([...el.querySelectorAll('tr.bi-group')].map((g) => g.textContent!.trim())).toEqual(['Photos', 'Products', 'Business details']);
    // No nested tables any more.
    expect(el.querySelector('.bi-cmp td table')).toBeNull();

    expect(cells('outsourcedProcesses').slice(0, 5)).toEqual(['4', 'Processes outsourced (Admin)', 'Plating', 'Not captured', 'To capture']);
    // 2026-12-03 (the user): no Same / Differs marks.
    expect(cells('auditsConducted').slice(2, 5)).toEqual(['Yes', 'Yes', '']);
    expect(cells('monthlyManufacturingCapacityUnits').slice(2, 5)).toEqual(['Metric Ton', 'Number', '']);
    expect(row('monthlyManufacturingCapacityUnits')!.classList).not.toContain('bi-differs');
    // Several answers compare as a set and show with ", ".
    expect(cells('energySources').slice(2, 5)).toEqual(['Electricity, Diesel', 'Diesel, Electricity', '']);
    expect(cells('productDetailsList')[1]).toContain('Hex bolts');
    expect(cells('productDetailsList')[4]).toBe('Valid');

    // No exported product and no answer: "Key International Customers" is not asked. Raw materials sit under "imported".
    expect(row('internationalCustomers')).toBeNull();
    expect(row('rawMaterialsList')).toBeNull();
    expect(cells('rawMaterialImported')[2]).toContain('Steel wire rod · 30% · China');
    expect(row('rawMaterialImported')!.querySelector('.edit-basic')).toBeNull();
    expect(cells('rawMaterialImported')[3]).toBe('Not asked in the remote assessment');
  });

  it('filters to the answers still to capture (no Differs filter since 2026-12-03)', async () => {
    await create(details());
    const chip = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('.bi-filter')].find((b) => b.textContent!.includes(label))!;
    expect(chip('Differs from unit')).toBeUndefined();
    chip('Not captured').click();
    await settle(fixture);
    expect([...el.querySelectorAll('tr[data-basic]')].map((r) => r.getAttribute('data-basic')))
      .toEqual(['siteExteriorPhotos', 'outsourcedProcesses', 'monthlyManufacturingCapacityValue']);
  });

  it("edits a list answer with the Admin's options and the unit's answer, and saves the same remote column", async () => {
    await create(details());
    (row('monthlyManufacturingCapacityUnits')!.querySelector('.edit-basic') as HTMLButtonElement).click();
    await settle(fixture);
    const select = el.querySelector('.modal select') as HTMLSelectElement;
    expect([...select.options].map((o) => o.value)).toEqual(['', 'Metric Ton', 'Litre', 'Meter', 'Number']);
    expect(el.querySelector('.bi-unit')!.textContent).toContain('Metric Ton');
    (el.querySelector('.use-unit') as HTMLButtonElement).click();
    await settle(fixture);
    (el.querySelector('.modal input[type=submit]') as HTMLInputElement).click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/basic-info');
    expect(req.request.body).toEqual({ column: 'SaManufacturingCapacityUnits', value: 'Metric Ton' });
    req.flush({ message: 'Data Updated' });
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === BASE).flush(details());
    await settle(fixture);
  });

  it('edits energy sources as checkboxes and a number answer as a number', async () => {
    await create(details());
    (row('energySources')!.querySelector('.edit-basic') as HTMLButtonElement).click();
    await settle(fixture);
    const boxes = [...el.querySelectorAll<HTMLInputElement>('.bi-checks input')];
    expect(boxes.map((b) => b.checked)).toEqual([true, false, true, false]);
    boxes[3].checked = true;
    boxes[3].dispatchEvent(new Event('change'));
    await settle(fixture);
    (el.querySelector('.modal input[type=submit]') as HTMLInputElement).click();
    await settle(fixture);
    const req = http.expectOne(BASE + '/basic-info');
    expect(req.request.body).toEqual({ column: 'SaEnergySources', value: 'Diesel,Electricity,Solar' });
    req.flush({ message: 'Data Updated' });
    await settle(fixture);
    http.expectOne((r) => r.method === 'GET' && r.url === BASE).flush(details());
    await settle(fixture);

    (row('monthlyManufacturingCapacityValue')!.querySelector('.edit-basic') as HTMLButtonElement).click();
    await settle(fixture);
    const input = el.querySelector('.modal input[name=textValue]') as HTMLInputElement;
    input.value = 'about 90';
    input.dispatchEvent(new Event('input'));
    await settle(fixture);
    (el.querySelector('.modal input[type=submit]') as HTMLInputElement).click();
    await settle(fixture);
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please enter a number.');
    http.expectNone(BASE + '/basic-info');
  });

  it('falls back to the standard form when the API sends no fields', () => {
    const rows = basicRows(details([]));
    expect(rows.map((r) => r.field.label)).toContain('Whether 3rd Party Financial Audits are conducted?');
    expect(rows.find((r) => r.field.key === 'auditsConducted')!.status).toBe('same');
    expect(filtered(rows, 'differs').map((r) => r.field.key)).toEqual(['monthlyManufacturingCapacityUnits']);
  });
});

describe('Details of each product at a remote assessment (2026-12-29)', () => {
  it('lists each detail under its product, to capture until the assessor answered it', () => {
    const block = { ...PRODUCT_BLOCKS[1], da: { ...PRODUCT_BLOCKS[1].da!, id: 31 } };
    const rows = basicRows({ ...details(), productDetails: { blocks: [block], fields: [] } });
    const lines = rows.filter((r) => r.line);
    expect(lines.map((r) => [r.field.label, r.line!.da, r.status, r.group])).toEqual([['Monthly manufacturing capacity', '2000 Number', 'capture', 'products']]);
    expect(rows.indexOf(lines[0])).toBe(rows.findIndex((r) => r.field.key === 'productDetailsList') + 1);
    expect(filtered(rows, 'capture')).toContain(lines[0]);
    // A case paid before has no such rows.
    expect(basicRows(details()).some((r) => r.line)).toBe(false);
  });
});
