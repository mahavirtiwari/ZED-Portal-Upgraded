import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SchemeOnsiteReportView } from './scheme-parts';
import { SchemeOnsitePhoto, SchemeOnsiteReport, SchemeVisitAnswer } from './scheme-verification.api';

/** 2026-12-30 (rule 64): the onsite visit like a site assessment on the agency's and the Master Admin's page. */
describe('the onsite visit of an incentive claim', () => {
  let fixture: ComponentFixture<SchemeOnsiteReportView>;
  let el: HTMLElement;
  const answer = (path: string, label: string, over: Partial<SchemeVisitAnswer> = {}): SchemeVisitAnswer => ({ path, label, type: 'text', value: 'x', files: [], status: 'Yes', found: null, ...over });
  const photo = (photoId: string, over: Partial<SchemeOnsitePhoto> = {}): SchemeOnsitePhoto => ({ photoId, kind: 'item', title: 'CNC lathe', item: 'technologies/0', point: 'Full front view', url: '/p/' + photoId, timeStamp: null, latitude: null, longitude: null, on: null, ...over });
  const report = (over: Partial<SchemeOnsiteReport> = {}) => ({
    visitStartedOn: '2026-12-30T10:12:00', photosMin: 1, photosMax: 5, remarks: 'Both seen', checks: [], agency: null, assessor: null, verifiedClaim: 400000, eligible: 240000, representativeName: null, representativeMobile: null,
    photos: [photo('s', { kind: 'selfie', item: null, point: null }), photo('o', { kind: 'out', item: null, point: null }), photo('m', { kind: 'meeting', item: null, point: null }), photo('a'), photo('b', { point: 'Serial number' })],
    visit: {
      endedOn: '2026-12-30T12:40:00', endLatitude: null, endLongitude: null, faceIn: 'Match', faceOut: 'NotLive', meetingOn: '2026-12-30T10:22:00', meetingRemarks: 'Purpose explained',
      participants: [{ name: 'Anil Verma', designation: 'DFO Verifier', verifier: true }, { name: 'R. Sharma', designation: 'Owner', verifier: false }],
      checklist: ['I have checked every document.'],
      items: [
        { key: 'technologies/0', title: 'CNC lathe', technology: true, claimed: 420000, verified: 400000, reason: 'Discount', make: 'Alpha', model: 'VX-46', serial: 'VX45-0917', makeMatches: true, modelMatches: false,
          answers: [answer('technologies/0/amount', 'Amount Paid', { type: 'amount', value: '420000' }), answer('technologies/0/ca', 'CA certificate', { value: null, status: 'No', found: 'No signature', files: [{ name: 'ca.pdf', url: '/f/ca.pdf' } as never] })] },
        { key: 'technologies/1', title: 'Laser cutter', technology: true, claimed: 260000, verified: 0, reason: 'Not found', make: null, model: null, serial: null, makeMatches: null, modelMatches: null, answers: [] },
      ],
      bank: [answer('_bank/0/account', 'Account details')],
    },
    ...over,
  }) as unknown as SchemeOnsiteReport;

  async function show(r: SchemeOnsiteReport) {
    await TestBed.configureTestingModule({ imports: [SchemeOnsiteReportView] }).compileComponents();
    fixture = TestBed.createComponent(SchemeOnsiteReportView);
    fixture.componentRef.setInput('report', r);
    fixture.detectChanges();
    el = fixture.nativeElement;
  }

  it('shows who was present, the punches with the face check and the checklist', async () => {
    await show(report());
    expect(el.textContent).toContain('R. Sharma');
    expect(el.querySelector('[data-punch="in"]')!.textContent).toContain('10:12 AM, face matched');
    expect(el.querySelector('[data-punch="out"]')!.textContent).toContain('12:40 PM, not a live photo');
    expect(el.textContent).toContain('Purpose explained');
    expect(el.querySelector('.sv-ticks')!.textContent).toContain('I have checked every document.');
  });

  it('marks a picture of the unit from outside that was not confirmed as real', async () => {
    const site = (id: string, notConfirmed: boolean) => photo(id, { kind: 'site', item: null, point: null, notConfirmed });
    await show(report({ photos: [site('a', false), site('b', true)] }));
    const shown = [...el.querySelectorAll('.sv-photos li')];
    expect(shown.map((li) => li.querySelector('[data-photo-unconfirmed]')?.textContent ?? '')).toEqual(['', 'Not confirmed as real']);
  });

  it('shows the amounts technology by technology with the reason and the total', async () => {
    await show(report());
    const rows = [...el.querySelectorAll('[data-visit-amounts] tbody tr')].map((r) => r.textContent!.replace(/\s+/g, ' ').trim());
    expect(rows[0]).toContain('4,20,000');
    expect(rows[0]).toContain('4,00,000');
    expect(rows[0]).toContain('Discount');
    expect(rows[1]).toContain('Not found');
    expect(el.querySelector('[data-visit-total]')!.textContent).toBe('4,00,000');
  });

  it('shows each technology with its own pictures, label and answers, and the bank account once', async () => {
    await show(report());
    const first = el.querySelector('[data-visit-item="technologies/0"]')!;
    expect([...first.querySelectorAll('.sv-photos span')].map((s) => s.textContent)).toEqual(['Full front view', 'Serial number']);
    expect(first.querySelectorAll('.chip.is-bad').length).toBe(2); // the model and the CA certificate
    expect(first.textContent).toContain('Rs. 4,20,000');
    expect(first.querySelector('tr.sv-no')!.textContent).toContain('No signature');
    expect(first.querySelector('.sv-file')!.getAttribute('href')).toBe('/f/ca.pdf');
    expect(el.querySelector('[data-visit-item="technologies/1"]')!.textContent).toContain('No picture was taken.');
    expect(el.querySelectorAll('[data-visit-bank]').length).toBe(1);
  });

  it('an earlier visit keeps its own view', async () => {
    await show(report({ visit: null }));
    expect(el.querySelector('zed-scheme-visit')).toBeNull();
    expect(el.querySelector('.so-photos')).not.toBeNull();
  });
});
