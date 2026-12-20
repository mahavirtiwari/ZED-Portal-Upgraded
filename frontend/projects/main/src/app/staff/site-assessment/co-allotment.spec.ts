import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CoAllotmentPage } from './co-allotment';

describe('CoAllotmentPage', () => {
  it('shows the consultant details as the old page: each id over its names', async () => {
    await TestBed.configureTestingModule({
      imports: [CoAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(CoAllotmentPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/staff/site-assessment/consultancy/allotments').flush({
      units: [{
        ZedId: 'ZEDMSME000836', Certification: 'Silver', NcCount: 1, SiteAssessorId: 'ZEDCC0015', SaAssessorName: 'Lead One',
        CoAssessorId: 'ZEDCC1019', CoConsultantNames: 'Co One', TechExpert: 'ZEDTE01', TechnicalExpertNames: 'Expert One',
      }],
      consultants: [],
      technicalExperts: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const cell = (fixture.nativeElement as HTMLElement).querySelector('td.consultants')!;
    expect(cell.textContent).toMatch(/^\s*ZEDCC0015\s*Lead One\s*ZEDCC1019\s*Co One\s*ZEDTE01\s*Expert One\s*$/);
    // One block per role, the id over its names.
    expect([...cell.querySelectorAll(':scope > div')].map((d) => d.lastChild!.textContent!.trim())).toEqual(['Lead One', 'Co One', 'Expert One']);
    expect([...cell.querySelectorAll(':scope > div > .muted')].map((d) => d.textContent!.trim())).toEqual(['ZEDCC0015', 'ZEDCC1019', 'ZEDTE01']);
    expect(cell.textContent).not.toContain('Lead:');
    http.verify();
  });
  it('2026-12-10: the status tiles count the chosen milestone, the milestone chips the chosen tile', async () => {
    await TestBed.configureTestingModule({
      imports: [CoAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(CoAllotmentPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/staff/site-assessment/consultancy/allotments').flush({
      units: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', NcCount: 1 },
        { ZedId: 'ZEDMSME000002', Certification: 'Bronze', NcCount: 2, SiteAssessorId: 'ZEDCC0015' },
        { ZedId: 'ZEDMSME000003', Certification: 'Silver', NcCount: 2 },
      ],
      consultants: [],
      technicalExperts: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.componentInstance as unknown as {
      counts: () => { key: string; value: number }[]; milestoneChips: () => { key: string; count: number }[];
      milestone: { set(v: string): void }; stage: { set(v: string | null): void }; shown: () => unknown[];
    };
    const tile = (k: string) => page.counts().find((c) => c.key === k)!.value;
    const chip = (k: string) => page.milestoneChips().find((c) => c.key === k)!.count;
    expect(tile('all')).toBe(3);
    page.milestone.set('2');
    expect(tile('all')).toBe(2);
    expect(tile('allotted')).toBe(1);
    expect(tile('waiting')).toBe(1);
    expect(page.shown().length).toBe(2);
    page.milestone.set('');
    page.stage.set('waiting');
    expect(chip('')).toBe(2);
    expect(chip('1')).toBe(1);
    expect(chip('2')).toBe(1);
    http.verify();
  });
  // 2026-12-20 (migration 0260): the CO, or the Consultancy Master Admin above it, no longer covers the unit: a note, no Allot.
  it('says why a unit the owner chain leaves out cannot get a team, and keeps Allot off', async () => {
    await TestBed.configureTestingModule({
      imports: [CoAllotmentPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(CoAllotmentPage);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/staff/site-assessment/consultancy/allotments').flush({
      units: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 1, OwnerBlocked: true }],
      consultants: [],
      technicalExperts: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    (el.querySelector('button.allot') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('[data-owner-blocked]')?.textContent).toContain('Master Admin above it');
    expect((el.querySelector('button.submit') as HTMLButtonElement).disabled).toBe(true);
    http.verify();
  });
});
