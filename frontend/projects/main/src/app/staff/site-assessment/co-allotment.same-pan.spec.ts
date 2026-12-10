import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CoAllotmentPage } from './co-allotment';

/** 2026-12-10 (the user: "duplicate cases like in assessment is not being shown ... before acceptance"): the same-PAN chip. */
describe('CoAllotmentPage same PAN', () => {
  it('shows "Same PAN: N other units" on the row and in the Accept dialog, and opens the side panel', async () => {
    await TestBed.configureTestingModule({
      imports: [CoAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(CoAllotmentPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/staff/site-assessment/consultancy/allotments').flush({
      units: [
        { ZedId: 'ZEDMSME000836', Certification: 'Silver', NcCount: 1, PUnitName: 'Acme', SamePanCount: 2 },
        { ZedId: 'ZEDMSME000900', Certification: 'Gold', NcCount: 1, PUnitName: 'Alone', SamePanCount: 0 },
      ],
      consultants: [],
      technicalExperts: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows[0].querySelector('td.unit [data-same-pan-count]')!.textContent).toContain('Same PAN: 2 other units');
    // A unit alone on its PAN shows nothing (and asks nothing).
    expect(rows[1].querySelector('[data-same-pan-count]')).toBeNull();

    (rows[0].querySelector('button.allot') as HTMLButtonElement).click();
    fixture.detectChanges();
    const dialog = el.querySelector('.co-pop')!;
    expect(dialog.querySelector('[data-same-pan-count]')!.textContent).toContain('Same PAN: 2 other units');
    expect(dialog.textContent).toContain('Check that this is a different plant.');

    // The chip asks for the units only when opened, and the panel lists them.
    (dialog.querySelector('[data-same-pan-count]') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne('/api/staff/msme-profile/ZEDMSME000836/same-pan').flush({
      pan: 'ABCDE1234F',
      this: { unitName: 'Acme', address: 'Plot 4, Kanpur Nagar, UTTAR PRADESH 208001' },
      others: [
        { unitName: 'Acme Two', address: 'Plot 4, Kanpur Nagar, UTTAR PRADESH 208001' },
        { unitName: 'Acme Three', address: '12 MG Road, Lucknow, UTTAR PRADESH 226001' },
      ],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const drawer = el.querySelector('[data-drawer="same-pan-drawer"]')!;
    expect(drawer.textContent).toContain('PAN ABCDE1234F');
    expect([...drawer.querySelectorAll('[data-same-pan-list] li b')].map((b) => b.textContent!.trim())).toEqual(['Acme', 'Acme Two', 'Acme Three']);
    http.verify();
  });
});
