import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SamePanDrawer, SamePanResponse } from './same-pan';

/** 2026-12-10: the Handholding Master Admin's panel: each unit's ZED ID, Handholding level and status, and its certification. */
describe('SamePanDrawer on Handholding', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SamePanDrawer], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
  });

  function render(data: SamePanResponse): HTMLElement {
    const fixture = TestBed.createComponent(SamePanDrawer);
    fixture.componentRef.setInput('data', data);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('says which units are in Handholding, at which level and status, and their certification', () => {
    const el = render({
      pan: 'ABCDE1234F',
      this: { unitName: 'Acme', address: 'Plot 4', zedId: 'ZEDMSME000001', status: 'Silver · Milestone 1 paid', handholding: true, certification: 'Bronze · Certified', duplicate: false },
      others: [
        { unitName: 'Acme Two', address: 'Plot 4', zedId: 'ZEDMSME000002', status: 'Gold · Consultants allotted', handholding: true, certification: null, duplicate: true },
        { unitName: 'Acme Three', address: '12 MG Road', zedId: 'ZEDMSME000003', status: null, handholding: false, certification: 'Silver · Certified', duplicate: false },
      ],
    });
    const meta = [...el.querySelectorAll('.spd-meta')].map((m) => [...m.querySelectorAll('span')].map((s) => s.textContent!.trim()));
    expect(meta).toEqual([
      ['ZEDMSME000001', 'Handholding: Silver · Milestone 1 paid', 'Certification: Bronze · Certified'],
      ['ZEDMSME000002', 'Handholding: Gold · Consultants allotted', 'No certification yet'],
      ['ZEDMSME000003', 'Not in Handholding', 'Certification: Silver · Certified'],
    ]);
    expect(el.querySelector('[data-duplicate="yes"] b')!.textContent).toContain('Acme Two');
  });

  it('keeps the main portal look: the status alone, no Handholding or certification line', () => {
    const el = render({
      pan: 'ABCDE1234F',
      this: { unitName: 'Acme', address: 'Plot 4', zedId: 'ZEDMSME000001', status: 'Silver · Site assessment' },
      others: [{ unitName: 'Acme Two', address: 'Plot 4', zedId: 'ZEDMSME000002', status: 'Registered' }],
    });
    expect(el.querySelector('[data-same-pan-handholding]')).toBeNull();
    expect(el.querySelector('[data-same-pan-certification]')).toBeNull();
    expect([...el.querySelectorAll('.spd-meta')].map((m) => [...m.querySelectorAll('span')].map((x) => x.textContent!.trim())))
      .toEqual([['ZEDMSME000001', 'Silver · Site assessment'], ['ZEDMSME000002', 'Registered']]);
  });
});
