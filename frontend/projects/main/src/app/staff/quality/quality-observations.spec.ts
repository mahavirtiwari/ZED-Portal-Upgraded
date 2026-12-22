import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { setAllLevels } from '../../msme/shared/levels';
import { AttentionService } from '../attention';
import { QualityObservationsPage } from './quality-observations-page';
import { QualityObservationsPanel } from './quality-observations-panel';
import { QoButton } from './qo-button';
import { QoObservation, QoSection, QoTarget, QoUnitView, requirementTargets, severityLabel } from './quality.api';
import { verifyHttp } from '../login-scope.testing';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';

const API = '/api/staff/quality-observations';

function obs(overrides: Partial<QoObservation> = {}): QoObservation {
  return {
    id: 101, zedId: 'ZEDMSME000001', certification: 'Silver', status: 'Open', text: 'No process sheet in the photo.', raisedOn: '2026-11-16T10:00:00',
    raisedBy: 'MASTER1S01', raisedByName: 'Ops One', round: 0, stage: 'Site', refType: 'Requirement', refId: '51', refLabel: '3.2 Process control',
    category: 'Conformance not justified', severity: 'Major', about: 'Lead', aboutUserId: 'SA1', aboutName: 'R Sharma', agencyId: 'AG1', agencyName: 'Acme',
    history: [{ kind: 'Raised', text: null, at: '2026-11-16T10:00:00', by: 'MASTER1S01', byName: 'Ops One' }], replyHours: null, closeHours: null, reopens: 0,
    followUps: 0, ...overrides,
  };
}

/** The picker's options under `within`, their text with the spaces folded. */
function optTexts(el: Element, within: string): string[] {
  return [...el.querySelectorAll(`${within} [data-qo-opt]`)].map((o) => o.textContent!.replace(/\s+/g, ' ').trim());
}

function view(overrides: Partial<QoUnitView> = {}): QoUnitView {
  return { canRaise: true, canRespond: false, canClose: true, items: [], reasons: [{ id: 'conformance', text: 'Conformance not justified', severity: 'Major' }, { id: 'other', text: 'Other', severity: 'Minor' }], ...overrides };
}

@Component({
  imports: [QualityObservationsPanel],
  template: `<zed-qo-panel zedId="ZEDMSME000001" certification="Silver" [targets]="targets" [(target)]="target" />`,
})
class Host {
  targets: QoTarget[] = [{ type: 'Requirement', id: '51', label: '3.2 Process control' }];
  target = signal<QoTarget | null>(null);
}

/** 2026-11-22: a review page with the observations as the History-style side panel and its button. */
@Component({
  imports: [QualityObservationsPanel, QoButton],
  template: `
    @if (qo.shown()) { <zed-qo-button [open]="qo.openCount()" (opened)="open.set(true)" /> }
    <zed-qo-panel #qo [drawer]="true" [(open)]="open" zedId="ZEDMSME000001" certification="Silver" [targets]="targets" [(target)]="target" />`,
})
class DrawerHost {
  targets: QoTarget[] = [{ type: 'Requirement', id: '51', label: '3.2 Process control' }];
  target = signal<QoTarget | null>(null);
  open = signal(false);
}

/** 2026-12-03: a page that names its own sections (the desktop assessment: basic information and ESG compliance). */
@Component({
  imports: [QualityObservationsPanel],
  template: `<zed-qo-panel zedId="ZEDMSME000001" certification="Silver" [targets]="targets" [sections]="sections" />`,
})
class SectionsHost {
  targets: QoTarget[] = [{ type: 'Requirement', id: '51', label: '3.2 Process control' }];
  sections: QoSection[] = ['basic', 'esg'];
}

/** 2026-12-14: the handholding milestone page on the Consultancy portal (it passes no sections). */
@Component({
  imports: [QualityObservationsPanel],
  providers: [{ provide: ASSESSMENT_SYSTEM, useValue: 'consultancy' }],
  template: `<zed-qo-panel zedId="ZEDMSME000001" certification="Silver" [targets]="targets" [sections]="[]" [abouts]="['Lead', 'Co', 'Agency']" />`,
})
class MilestoneHost {
  targets: QoTarget[] = [{ type: 'Requirement', id: '51', label: '3.2 Process control' }];
}

/** 2026-12-15: the requirements under their parameter, as the review pages build them (requirementTargets). */
@Component({
  imports: [QualityObservationsPanel],
  template: `<zed-qo-panel zedId="ZEDMSME000001" certification="Silver" [targets]="targets" [sections]="['basic']" />`,
})
class GroupedHost {
  targets = requirementTargets(
    [{ SectionCode: '2', SectionName: 'Swachh Workplace' }, { SectionCode: '26', ShownAs: '3', SectionName: 'Occupational (Workplace) Safety' }],
    [
      { Id: 21, SectionCode: '2', RequirementCode: '1', RequirementName: 'Processes for cleaning & hygiene are in place addressing the nature of product, processes, customer & regulatory requirements' },
      { Id: 22, SectionCode: '2', RequirementCode: '2', RequirementName: 'All equipment, tools, work spaces & areas are maintained clean' },
      { Id: 31, SectionCode: '26', ShownAs: '3', RequirementCode: '1', RequirementName: 'Safety risks are identified' },
    ]);
}

describe('Quality observations (2026-11-16)', () => {
  let http: HttpTestingController;
  const role = signal(7);
  const attention = { refreshed: 0, refresh() { this.refreshed++; return Promise.resolve(null); } };

  async function settle(f: { detectChanges(): void; whenStable(): Promise<unknown> }) {
    f.detectChanges();
    await new Promise((r) => setTimeout(r));
    await f.whenStable();
    f.detectChanges();
  }

  beforeEach(async () => {
    role.set(7);
    attention.refreshed = 0;
    await TestBed.configureTestingModule({
      imports: [Host, DrawerHost, SectionsHost, GroupedHost, QualityObservationsPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId: role() }) } },
        { provide: AttentionService, useValue: attention }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => verifyHttp(http));

  it('lets the ZED team raise an observation on a requirement of the page', async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view());
    await settle(f);
    expect(el.querySelector('[data-qo-panel]')!.textContent).toContain('No observations yet.');

    expect(el.querySelector('[data-qo-form]')).toBeNull();
    // A page's "+ Observation" on requirement 51 opens the pop-up on it.
    f.componentInstance.target.set({ type: 'Requirement', id: '51', label: '3.2 Process control' });
    await settle(f);
    const form = el.querySelector<HTMLFormElement>('[data-qo-form]')!;
    expect(form.querySelector('#qo-target')!.getAttribute('data-value')).toBe('Requirement|51');
    const set = (id: string, v: string) => {
      const e = form.querySelector<HTMLInputElement | HTMLSelectElement>(id)!;
      e.value = v;
      e.dispatchEvent(new Event(e.tagName === 'SELECT' ? 'change' : 'input'));
    };
    expect(form.querySelector('[data-qo-severity]')!.textContent).toContain('Choose the reason');
    set('#qo-category', 'conformance');
    set('#qo-text', 'No process sheet in the photo.');
    await settle(f);
    // 2026-11-17: the severity is the reason's (Admin → Observation reasons), shown, not chosen.
    expect(form.querySelector('#qo-severity')).toBeNull();
    expect(form.querySelector('[data-qo-severity]')!.textContent).toContain('Major');
    // The three severity cards, the reason's one marked; a major one warns that it holds the final submit.
    const cards = [...form.querySelectorAll<HTMLElement>('.qo-sev-card')];
    expect(cards.map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['Minor 1 point', 'Major 3 points', 'Critical 5 points']);
    expect(cards.map((c) => c.getAttribute('aria-checked'))).toEqual(['false', 'true', 'false']);
    expect(form.querySelector('.qo-warn')!.textContent).toContain("holds the agency's final submit");
    form.dispatchEvent(new Event('submit'));
    await settle(f);
    const post = http.expectOne((r) => r.method === 'POST' && r.url === `${API}/ZEDMSME000001/Silver`);
    expect(post.request.body).toEqual({
      refType: 'Requirement', refId: '51', refLabel: '3.2 Process control', category: 'conformance', about: 'Lead',
      text: 'No process sheet in the photo.',
    });
    post.flush({ message: 'Observation raised. The agency has been mailed.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs()] }));
    await settle(f);
    expect(el.querySelector('[data-qo-form]')).toBeNull();
    expect(attention.refreshed).toBe(1);
    expect(el.textContent).toContain('1 awaiting reply · 0 replied · 1 in all');
    expect(el.querySelector('[data-qo="101"]')!.textContent).toContain('About Lead assessor: R Sharma');
  });

  it('opens as a side panel from the page button, raises inside it, and closes (2026-11-22)', async () => {
    const f = TestBed.createComponent(DrawerHost);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs(), obs({ id: 102, status: 'Closed' })] }));
    await settle(f);
    // No card on the page: only the button, with the open count.
    expect(el.querySelector('[data-qo-panel]')).toBeNull();
    expect(el.querySelector('[data-qo-open]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Observations 1');
    el.querySelector<HTMLButtonElement>('[data-qo-open]')!.click();
    await settle(f);
    const drawer = el.querySelector('[data-drawer="qo-drawer"]')!;
    expect(drawer.querySelector('h3')!.textContent).toContain('ZED quality observations');
    expect(drawer.querySelectorAll('[data-qo]').length).toBe(2);
    // "+ Observation" in the footer shows the form inside the panel (no pop-up over it).
    [...drawer.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.trim() === '+ Observation')!.click();
    await settle(f);
    expect(el.querySelector('.modal')).toBeNull();
    expect(drawer.querySelector('h3')!.textContent).toContain('Raise a quality observation');
    expect(drawer.querySelector('[data-qo-form] #qo-target')).not.toBeNull();
    // Esc leaves the form first, then closes the panel.
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(f);
    expect(el.querySelector('[data-drawer="qo-drawer"] [data-qo-form]')).toBeNull();
    expect(el.querySelector('[data-drawer="qo-drawer"]')).not.toBeNull();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle(f);
    expect(el.querySelector('[data-drawer="qo-drawer"]')).toBeNull();
    expect(f.componentInstance.open()).toBe(false);
    // A page item's "+ Observation" opens the panel straight on the form, on that item.
    f.componentInstance.target.set({ type: 'Requirement', id: '51', label: '3.2 Process control' });
    await settle(f);
    expect(el.querySelector('[data-drawer="qo-drawer"] #qo-target')!.getAttribute('data-value')).toBe('Requirement|51');
  });

  it('lets the agency reply, and shows the time history', async () => {
    role.set(2);
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, items: [obs()] }));
    await settle(f);
    expect(el.querySelector('.qo-add')).toBeNull();
    el.querySelector<HTMLButtonElement>('.qo-toggle')!.click();
    await settle(f);
    expect(el.querySelector('[data-qo-history]')!.textContent).toContain('Raised');
    const box = el.querySelector<HTMLTextAreaElement>('[data-qo="101"] textarea')!;
    box.value = 'Re-checked in NC 1.';
    box.dispatchEvent(new Event('input'));
    await settle(f);
    [...el.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.trim() === 'Reply')!.click();
    await settle(f);
    const reply = http.expectOne(`${API}/items/101/respond`);
    expect(reply.request.body).toEqual({ text: 'Re-checked in NC 1.' });
    reply.flush({ message: 'Reply sent.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canRespond: true, items: [obs({ status: 'Responded' })] }));
    await settle(f);
  });

  it('says "Closed without a reply" when an observation was closed with no reply (audit item 9)', async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ status: 'Closed', closeHours: 5 }), obs({ id: 102, status: 'Closed', replyHours: 2, closeHours: 6 })] }));
    await settle(f);
    el.querySelectorAll<HTMLButtonElement>('.qo-toggle').forEach((b) => b.click());
    await settle(f);
    const times = [...el.querySelectorAll('.qo-times')].map((x) => x.textContent!.replace(/\s+/g, ' ').trim());
    expect(times[0]).toBe('Closed without a reply · closed in 5 h');
    expect(times[1]).toBe('Reply in 2 h · closed in 6 h');
  });

  it('raises from the panel with the whose-work switch, and asks for the category and the text first', async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view());
    await settle(f);
    el.querySelector<HTMLButtonElement>('.qo-add')!.click();
    await settle(f);
    const form = el.querySelector<HTMLFormElement>('[data-qo-form]')!;
    expect(form.querySelector('#qo-target')!.getAttribute('data-value')).toBe('Overall|');
    form.querySelector<HTMLButtonElement>('[data-about="Agency"]')!.click();
    await settle(f);
    expect(form.querySelector('[data-about="Agency"]')!.getAttribute('aria-checked')).toBe('true');
    form.dispatchEvent(new Event('submit'));
    await settle(f);
    expect(form.textContent).toContain('Please choose the category.');
    const cat = form.querySelector<HTMLSelectElement>('#qo-category')!;
    cat.value = 'other';
    cat.dispatchEvent(new Event('change'));
    await settle(f);
    // A minor reason does not hold the final submit.
    expect(form.querySelector('.qo-warn')).toBeNull();
    form.dispatchEvent(new Event('submit'));
    await settle(f);
    expect(form.textContent).toContain('Please write the observation.');
    const text = form.querySelector<HTMLTextAreaElement>('#qo-text')!;
    text.value = 'Photo has no date.';
    text.dispatchEvent(new Event('input'));
    form.dispatchEvent(new Event('submit'));
    await settle(f);
    const post = http.expectOne((r) => r.method === 'POST');
    expect(post.request.body).toEqual({ refType: 'Overall', refId: null, refLabel: null, category: 'other', about: 'Agency', text: 'Photo has no date.' });
    post.flush({ message: 'Observation raised.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view());
    await settle(f);
  });

  it("offers the site assessment's sections before the parameters, and raises on one (2026-12-03)", async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view());
    await settle(f);
    el.querySelector<HTMLButtonElement>('.qo-add')!.click();
    await settle(f);
    const form = el.querySelector<HTMLFormElement>('[data-qo-form]')!;
    form.querySelector<HTMLButtonElement>('#qo-target')!.click();
    await settle(f);
    // The whole assessment first, then "Sections" (the sa-details tabs; the page passes none), then "Parameters".
    expect(optTexts(form, '[data-qo-menu]')[0]).toBe('Whole assessment');
    expect([...form.querySelectorAll('.qp-gh')].map((g) => g.textContent!.trim())).toEqual(['Sections', 'Parameters']);
    expect(optTexts(form, '[data-qo-sections]'))
      .toEqual(['Assessment plan', 'Opening meeting', 'Basic information', 'Site tour', 'Closing meeting', 'Attendance']);
    expect(optTexts(form, '[data-qo-parameters]')).toEqual(['3.2 Process control']);
    form.querySelector<HTMLButtonElement>('[data-qo-opt][data-value="Section|siteTour"]')!.click();
    await settle(f);
    // Picking closes the menu; the field shows the choice.
    expect(form.querySelector('[data-qo-menu]')).toBeNull();
    expect(form.querySelector('#qo-target')!.getAttribute('data-value')).toBe('Section|siteTour');
    expect(form.querySelector('#qo-target')!.textContent!.trim()).toBe('Site tour');
    const cat = form.querySelector<HTMLSelectElement>('#qo-category')!;
    cat.value = 'other';
    cat.dispatchEvent(new Event('change'));
    const text = form.querySelector<HTMLTextAreaElement>('#qo-text')!;
    text.value = 'Site tour photos are blurred.';
    text.dispatchEvent(new Event('input'));
    await settle(f);
    form.dispatchEvent(new Event('submit'));
    await settle(f);
    const post = http.expectOne((r) => r.method === 'POST');
    expect(post.request.body).toEqual({ refType: 'Section', refId: 'siteTour', refLabel: 'Site tour', category: 'other', about: 'Lead', text: 'Site tour photos are blurred.' });
    post.flush({ message: 'Observation raised.' });
    await settle(f);
    // The list shows what it is about by the section's code (not a blank requirement).
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ refType: 'Section', refId: 'siteTour', refLabel: null })] }));
    await settle(f);
    expect(el.querySelector('[data-qo="101"] [data-qo-ref]')!.textContent!.trim()).toBe('Site tour');
  });

  it("offers only the page's own sections when it names them (desktop assessment)", async () => {
    const f = TestBed.createComponent(SectionsHost);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ refType: 'Section', refId: 'unknown', refLabel: 'Old part' }), obs({ id: 102, refType: 'Overall', refLabel: null })] }));
    await settle(f);
    // An unknown code shows the wording stored with it; the whole assessment when about no item.
    expect(el.querySelector('[data-qo="101"] [data-qo-ref]')!.textContent!.trim()).toBe('Old part');
    expect(el.querySelector('[data-qo="102"] [data-qo-ref]')!.textContent!.trim()).toBe('Whole assessment');
    el.querySelector<HTMLButtonElement>('.qo-add')!.click();
    await settle(f);
    el.querySelector<HTMLButtonElement>('#qo-target')!.click();
    await settle(f);
    const sections = el.querySelector('[data-qo-sections]')!;
    expect([...sections.querySelectorAll('[data-qo-opt]')].map((o) => o.getAttribute('data-value'))).toEqual(['Section|basic', 'Section|esg']);
    expect(optTexts(el, '[data-qo-sections]')).toEqual(['Basic information', 'ESG compliance']);
  });

  it("offers a handholding milestone's own sections on the Consultancy portal, as numbered steps (2026-12-14)", async () => {
    const f = TestBed.createComponent(MilestoneHost);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [] }));
    await settle(f);
    el.querySelector<HTMLButtonElement>('.qo-add')!.click();
    await settle(f);
    expect(el.querySelector('#qo-target')!.textContent!.trim()).toBe('Whole milestone');
    el.querySelector<HTMLButtonElement>('#qo-target')!.click();
    await settle(f);
    expect(optTexts(el, '[data-qo-menu]')[0]).toBe('Whole milestone');
    expect(optTexts(el, '[data-qo-sections]')).toEqual([
      'Consultancy plan', 'Attendance', 'Opening meeting', 'Basic information', 'Site tour', 'Trainings', 'Owner video bytes', 'Closing meeting']);
    expect(optTexts(el, '[data-qo-parameters]')).toEqual(['3.2 Process control']);
    expect([...el.querySelectorAll('.qo-steps .qo-n')].map((n) => n.textContent!.trim())).toEqual(['1', '2', '3', '4', '5']);
    expect(el.querySelector('[data-qo-count]')!.textContent!.trim()).toBe('0 / 2000');
  });

  it('builds the requirements under their parameter by its shown number (2026-12-15)', () => {
    expect(new GroupedHost().targets.map((x) => [x.id, x.label, x.group])).toEqual([
      ['21', '2.1 Processes for cleaning & hygiene are in place addressing the nature of product, processes, customer & regulatory requirements', '2 · Swachh Workplace'],
      ['22', '2.2 All equipment, tools, work spaces & areas are maintained clean', '2 · Swachh Workplace'],
      ['31', '3.1 Safety risks are identified', '3 · Occupational (Workplace) Safety'],
    ]);
  });

  it('"About" opens one grouped list inside the panel: search, code badges, the choice marked, keys (2026-12-15, Option A)', async () => {
    const f = TestBed.createComponent(GroupedHost);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view());
    await settle(f);
    el.querySelector<HTMLButtonElement>('.qo-add')!.click();
    await settle(f);
    const form = el.querySelector<HTMLFormElement>('[data-qo-form]')!;
    const field = form.querySelector<HTMLButtonElement>('#qo-target')!;
    expect(field.tagName).toBe('BUTTON');
    expect(document.activeElement).toBe(field);
    expect(form.querySelector('[data-qo-menu]')).toBeNull();
    field.click();
    await settle(f);
    // In the form's flow (no pop-up over the page), the search box focused.
    const menu = () => form.querySelector<HTMLElement>('[data-qo-menu]');
    expect(menu()).not.toBeNull();
    expect(field.getAttribute('aria-expanded')).toBe('true');
    expect(document.activeElement).toBe(form.querySelector('[data-qo-search]'));
    expect([...form.querySelectorAll('[data-qo-group]')].map((g) => g.textContent!.trim())).toEqual(['2 · Swachh Workplace', '3 · Occupational (Workplace) Safety']);
    expect([...form.querySelectorAll('[data-qo-parameters] .qp-code')].map((c) => c.textContent!.trim())).toEqual(['2.1', '2.2', '3.1']);
    // The whole assessment is the one chosen.
    expect([...form.querySelectorAll('[data-qo-opt].on')].map((o) => o.getAttribute('data-value'))).toEqual(['Overall|']);
    // Search by words (also a parameter's name) or by code.
    const search = (q: string) => {
      const box = form.querySelector<HTMLInputElement>('[data-qo-search]')!;
      box.value = q;
      box.dispatchEvent(new Event('input'));
    };
    search('safety');
    await settle(f);
    expect(optTexts(form, '[data-qo-menu]')).toEqual(['3.1 Safety risks are identified']);
    search('2.2');
    await settle(f);
    expect(optTexts(form, '[data-qo-menu]')).toEqual(['2.2 All equipment, tools, work spaces & areas are maintained clean']);
    search('nothing like this');
    await settle(f);
    expect(form.querySelector('[data-qo-menu]')!.textContent).toContain('Nothing matches the search.');
    search('hygiene');
    await settle(f);
    // Enter in the search box picks the first match, and does not submit the form.
    form.querySelector('[data-qo-search]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
    await settle(f);
    expect(menu()).toBeNull();
    expect(form.querySelector('.alert')).toBeNull();
    expect(field.getAttribute('data-value')).toBe('Requirement|21');
    // The field shows the choice in full: its code badge and the whole name.
    expect(field.querySelector('.qp-code')!.textContent).toBe('2.1');
    expect(field.querySelector('.qp-t')!.textContent).toBe('Processes for cleaning & hygiene are in place addressing the nature of product, processes, customer & regulatory requirements');
    // Arrows from the search box start at the chosen one; Esc closes the menu only, not the form.
    field.click();
    await settle(f);
    form.querySelector('[data-qo-search]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    expect((document.activeElement as HTMLElement).getAttribute('data-value')).toBe('Requirement|21');
    expect(document.activeElement!.classList).toContain('on');
    document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true, cancelable: true }));
    expect((document.activeElement as HTMLElement).getAttribute('data-value')).toBe('Requirement|22');
    document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
    await settle(f);
    expect(menu()).toBeNull();
    expect(el.querySelector('[data-qo-form]')).not.toBeNull();
    expect(field.getAttribute('data-value')).toBe('Requirement|21');
    // A chip picks a section; a click outside closes the menu.
    field.click();
    await settle(f);
    form.querySelector<HTMLButtonElement>('[data-qo-sections] [data-qo-opt]')!.click();
    await settle(f);
    expect(field.getAttribute('data-value')).toBe('Section|basic');
    field.click();
    await settle(f);
    form.querySelector<HTMLElement>('#qo-text')!.click();
    await settle(f);
    expect(menu()).toBeNull();
    expect(el.querySelector('[data-qo-form]')).not.toBeNull();
  });

  it('sends follow-ups or closes from the side panel, the thread open and each follow-up numbered (2026-12-14)', async () => {
    const f = TestBed.createComponent(DrawerHost);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    const replied = obs({
      status: 'Responded', replyHours: 3, about: 'Agency', aboutUserId: 'AG1', aboutName: 'Acme',
      history: [
        { kind: 'Raised', text: null, at: '2026-12-07T10:00:00', by: 'MASTER1S01', byName: 'Ops One' },
        { kind: 'Responded', text: 'Checked.', at: '2026-12-07T13:00:00', by: 'AG1', byName: 'Acme' },
      ],
    });
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [replied, obs({ id: 102 })] }));
    await settle(f);
    el.querySelector<HTMLButtonElement>('[data-qo-open]')!.click();
    await settle(f);
    const drawer = () => el.querySelector('[data-drawer="qo-drawer"]')!;
    const text = (e: Element | null) => e!.textContent!.replace(/\s+/g, ' ').trim();
    expect(text(drawer().querySelector('[data-qo-counts]'))).toBe('1 awaiting reply · 1 replied · 2 in all');
    const card = () => drawer().querySelector('[data-qo="101"]')!;
    expect(text(card().querySelector('[data-qo-state]'))).toBe('Replied');
    // The thread shows open in the panel, the agency's reply in it.
    expect(text(card().querySelector('[data-qo-history]'))).toContain('Agency replied');
    expect(text(card().querySelector('[data-qo-history]'))).toContain('Checked.');
    expect(text(card().querySelector('[data-qo-wait]'))).toContain('The agency has replied');
    // "Send follow-up" needs the text; Close does not.
    const follow = () => card().querySelector<HTMLButtonElement>('[data-qo-follow]')!;
    expect(follow().disabled).toBe(true);
    expect(card().querySelector<HTMLButtonElement>('[data-qo-close]')!.disabled).toBe(false);
    const box = card().querySelector<HTMLTextAreaElement>('[data-qo-decide] textarea')!;
    box.value = 'Which evidence? Please name the documents.';
    box.dispatchEvent(new Event('input'));
    await settle(f);
    follow().click();
    await settle(f);
    const sent = http.expectOne(`${API}/items/101/follow-up`);
    expect(sent.request.body).toEqual({ text: 'Which evidence? Please name the documents.' });
    sent.flush({ message: 'Follow-up sent. The agency has been mailed.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({
      items: [obs({ ...replied, status: 'Open', followUps: 1, history: [...replied.history,
        { kind: 'FollowUp', text: 'Which evidence? Please name the documents.', at: '2026-12-08T10:00:00', by: 'MASTER1S01', byName: 'Ops One' }] }), obs({ id: 102 })],
    }));
    await settle(f);
    // It stays open, waiting for the agency again; the next one is follow-up 2.
    expect(text(drawer().querySelector('[data-qo-counts]'))).toBe('2 awaiting reply · 0 replied · 2 in all');
    expect(text(card().querySelector('[data-qo-state]'))).toBe('Follow-up 1 · awaiting reply');
    expect(text(card().querySelector('[data-qo-history]'))).toContain('Follow-up 1');
    expect(text(follow())).toBe('Send follow-up 2');
    expect(text(card().querySelector('[data-qo-wait]'))).toContain('Waiting for a reply from the agency');
    expect(attention.refreshed).toBe(1);
    // Close, with the text as the closing remark.
    const box2 = card().querySelector<HTMLTextAreaElement>('[data-qo-decide] textarea')!;
    box2.value = 'Fine now.';
    box2.dispatchEvent(new Event('input'));
    await settle(f);
    card().querySelector<HTMLButtonElement>('[data-qo-close]')!.click();
    await settle(f);
    const close = http.expectOne(`${API}/items/101/close`);
    expect(close.request.body).toEqual({ text: 'Fine now.' });
    close.flush({ message: 'Observation closed.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ ...replied, status: 'Closed', followUps: 1 }), obs({ id: 102 })] }));
    await settle(f);
    expect(card().querySelector('[data-qo-decide]')).toBeNull();
  });

  it('lists what waits on the login first and the closed ones last, folded (2026-12-14: many observations on a case)', async () => {
    const items = [obs({ id: 103, status: 'Closed', history: [...obs().history, { kind: 'Closed', text: null, at: '2026-12-08T10:00:00', by: 'M', byName: 'M' }] }),
      obs({ id: 102 }), obs({ id: 101, status: 'Responded' })];
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items }));
    await settle(f);
    const order = () => [...el.querySelectorAll('[data-qo]')].map((e) => e.getAttribute('data-qo'));
    expect(order()).toEqual(['101', '102', '103']);   // the ZED team: replied first
    f.destroy();
    role.set(2);
    const g = TestBed.createComponent(Host);
    await settle(g);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, items }));
    await settle(g);
    expect([...g.nativeElement.querySelectorAll('[data-qo]')].map((e: Element) => e.getAttribute('data-qo'))).toEqual(['102', '101', '103']);   // the agency: awaiting its reply first
  });

  it("an agency's sub-user reads only: no reply box, no Reply or Add to reply (2026-12-22)", async () => {
    role.set(2);
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    // The server answers canRespond false for a sub-user (and refuses its reply).
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: false, replyIds: [],
      items: [obs({ id: 101, about: 'Agency' }), obs({ id: 102, status: 'Responded', about: 'Agency' })] }));
    await settle(f);
    expect(el.querySelector('[data-qo-answer]')).toBeNull();
    expect(el.querySelector('[data-qo] textarea')).toBeNull();
    expect(el.querySelector('[data-qo-reply]')).toBeNull();
    expect([...el.querySelectorAll('.qo-readonly')].map((p) => p.textContent!.trim()))
      .toEqual(['Waiting for the agency to reply.', 'Replied. The ZED team will close it or send a follow-up.']);
    f.destroy();
    // The agency's own login gets the box on both.
    const g = TestBed.createComponent(Host);
    await settle(g);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, replyIds: [101, 102],
      items: [obs({ id: 101, about: 'Agency' }), obs({ id: 102, status: 'Responded', about: 'Agency' })] }));
    await settle(g);
    expect([...g.nativeElement.querySelectorAll('[data-qo-reply]')].map((b: Element) => b.textContent!.trim())).toEqual(['Reply', 'Add to reply']);
  });

  it('closes the ticked observations together and keeps the others open (2026-12-14)', async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ id: 101 }), obs({ id: 102, status: 'Responded' }), obs({ id: 103 }), obs({ id: 104, status: 'Closed' })] }));
    await settle(f);
    const pick = (id: number) => el.querySelector<HTMLInputElement>(`[data-qo="${id}"] .qo-pick`);
    expect(pick(104)).toBeNull();   // a closed one has no tick box
    expect(el.querySelector('[data-qo-select-all]')!.textContent!.trim()).toBe('Select all open (3)');
    pick(101)!.click();
    pick(102)!.click();
    await settle(f);
    expect(el.querySelector('[data-qo-select] b')!.textContent!.trim()).toBe('2 selected');
    const note = el.querySelector<HTMLInputElement>('[data-qo-select] input[type="text"]')!;
    note.value = 'Accepted in review.';
    note.dispatchEvent(new Event('input'));
    await settle(f);
    el.querySelector<HTMLButtonElement>('[data-qo-close-selected]')!.click();
    await settle(f);
    const first = http.expectOne(`${API}/items/101/close`);
    expect(first.request.body).toEqual({ text: 'Accepted in review.' });
    first.flush({ message: 'Observation closed.' });
    await settle(f);
    http.expectOne(`${API}/items/102/close`).flush({ message: 'Observation closed.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ id: 101, status: 'Closed' }), obs({ id: 102, status: 'Closed' }), obs({ id: 103 }), obs({ id: 104, status: 'Closed' })] }));
    await settle(f);
    // 103 stays open; with one open left there is nothing to tick.
    expect(el.querySelector('[data-qo-select]')).toBeNull();
    expect(el.querySelector('[data-qo="103"] [data-qo-decide]')).not.toBeNull();
  });

  it('keeps Reopen disabled until the reason is typed', async () => {
    const f = TestBed.createComponent(Host);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs({ status: 'Closed' })] }));
    await settle(f);
    const reopen = () => [...el.querySelectorAll<HTMLButtonElement>('[data-qo="101"] button')].find((b) => b.textContent!.trim() === 'Reopen')!;
    expect(reopen().disabled).toBe(true);
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): the reopen reason is a single-line field (staff-14a).
    const box = el.querySelector<HTMLInputElement>('[data-qo="101"] input.qo-note')!;
    box.value = 'Location stamp still missing.';
    box.dispatchEvent(new Event('input'));
    await settle(f);
    expect(reopen().disabled).toBe(false);
    reopen().click();
    await settle(f);
    http.expectOne(`${API}/items/101/reopen`).flush({ message: 'Reopened.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs()] }));
    await settle(f);
    expect(attention.refreshed).toBe(1);
  });

  it("opens the list of open observations from the header bell's link (?status=Open)", async () => {
    await TestBed.inject(Router).navigate([], { queryParams: { status: 'Open' } });
    const f = TestBed.createComponent(QualityObservationsPage);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}?days=90`).flush({ items: [obs(), obs({ id: 102, status: 'Closed' })], canClose: true });
    await settle(f);
    http.expectOne(`${API}/dashboard?days=90`).flush({ agencies: [], assessors: [], total: 2, open: 1, responded: 0, closed: 1, avgReplyHours: null, avgCloseHours: null, categories: [] });
    await settle(f);
    expect(el.querySelectorAll('[data-qo-unit]').length).toBe(1);
    expect(el.querySelector('[data-qo-unit="ZEDMSME000001|Silver"] [data-qo-open-unit]')!.textContent!.trim()).toBe('Observations (1)');
    const on = el.querySelector('.cf-chip.on')!;
    expect(on.textContent!.replace(/\s+/g, ' ').trim()).toBe('Awaiting reply 1');
  });

  it("lists one row per unit; its Observations button opens the case's side panel, where the agency replies (2026-12-14)", async () => {
    role.set(2);
    const f = TestBed.createComponent(QualityObservationsPage);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    const step = (kind: 'Raised' | 'Responded' | 'FollowUp', text: string | null) => ({ kind, text, at: '2026-12-01T10:00:00', by: 'X', byName: 'X' });
    const a203 = obs({ id: 203, status: 'Open', followUps: 2, history: [step('Raised', null), step('FollowUp', 'Any update?'), step('Responded', 'Soon.'), { ...step('FollowUp', 'Send the photo of the sheet.'), at: '2026-12-03T10:00:00' }] });
    const a202 = obs({ id: 202, status: 'Responded', severity: 'Critical', history: [step('Raised', null), step('Responded', 'Re-checked.')] });
    const a201 = obs({ id: 201, status: 'Closed', history: [step('Raised', null), step('Responded', 'Done.')] });
    const b301 = obs({ id: 301, zedId: 'ZEDMSME000002', certification: 'Bronze', status: 'Closed', history: [{ ...step('Raised', null), at: '2026-12-05T10:00:00' }] });
    http.expectOne(`${API}?days=90`).flush({ canClose: false, canRespond: true, units: { ZEDMSME000001: 'Acme Castings' }, items: [b301, a201, a202, a203] });
    await settle(f);
    // One row per unit and level; the one waiting on the agency first even though the other moved later.
    const rows = () => [...el.querySelectorAll<HTMLTableRowElement>('[data-qo-list] tbody tr[data-qo-unit]')];
    expect(rows().map((r) => r.getAttribute('data-qo-unit'))).toEqual(['ZEDMSME000001|Silver', 'ZEDMSME000002|Bronze']);
    expect(rows().map((r) => r.getAttribute('data-turn'))).toEqual(['yours', null]);
    const [a, b] = rows();
    expect(a.querySelector('.qo-uname')!.textContent!.trim()).toBe('Acme Castings');
    expect(a.querySelector('[data-qo-yours]')!.textContent!.trim()).toBe('1 awaiting your reply');
    expect(a.querySelector('.qo-counts small')!.textContent!.trim()).toBe('3 in all · 1 awaiting reply · 1 replied · 1 closed');
    expect(a.querySelector('.qo-sevchip')!.textContent!.trim()).toBe(severityLabel('Critical'));
    expect(a.querySelector('.qo-last')!.textContent).toContain('Follow-up 2');
    expect(a.querySelector('[data-qo-open-unit]')!.textContent!.trim()).toBe('Observations (3)');
    expect(b.querySelector('.qo-uname')!.textContent!.trim()).toBe('ZEDMSME000002');
    expect(b.querySelector('.qo-sevchip')).toBeNull();
    expect(b.querySelector('[data-qo-open-unit]')!.textContent!.trim()).toBe('Observations (1)');
    expect([...el.querySelectorAll('.cf-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim()))
      .toEqual(['All 4', 'Awaiting your reply 1', 'Replied 1', 'Closed 2']);
    // No observation cards on the page itself.
    expect(el.querySelector('[data-qo]')).toBeNull();
    a.querySelector<HTMLButtonElement>('[data-qo-open-unit]')!.click();
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, items: [a201, a202, a203] }));
    await settle(f);
    const drawer = () => el.querySelector('[data-drawer="qo-drawer"]')!;
    expect([...drawer().querySelectorAll('[data-qo]')].map((c) => c.getAttribute('data-qo'))).toEqual(['203', '202', '201']);
    const card = () => drawer().querySelector('[data-qo="203"]')!;
    expect(card().querySelector('[data-qo-quote]')!.textContent).toContain('Send the photo of the sheet.');
    expect(card().querySelector('[data-qo-reply]')!.textContent!.trim()).toBe('Reply to follow-up 2');
    const box = card().querySelector<HTMLTextAreaElement>('textarea')!;
    box.value = 'Photo uploaded.';
    box.dispatchEvent(new Event('input'));
    await settle(f);
    card().querySelector<HTMLButtonElement>('[data-qo-reply]')!.click();
    await settle(f);
    const reply = http.expectOne(`${API}/items/203/respond`);
    expect(reply.request.body).toEqual({ text: 'Photo uploaded.' });
    reply.flush({ message: 'Reply sent.' });
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, items: [a201, a202, { ...a203, status: 'Responded' }] }));
    await settle(f);
    // Closing the side panel refreshes the list.
    el.querySelector<HTMLElement>('.sd-back')!.click();
    await settle(f);
    expect(el.querySelector('[data-drawer="qo-drawer"]')).toBeNull();
    http.expectOne(`${API}?days=90`).flush({ canClose: false, canRespond: true, items: [] });
    await settle(f);
  });

  it('shows an assessor its units, and replies to the observations on its work in the side panel (2026-12-22)', async () => {
    // 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]"): the assessor it is about replies.
    role.set(3);
    const f = TestBed.createComponent(QualityObservationsPage);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}?days=90`).flush({ canClose: false, canRespond: true, replyIds: [101], items: [obs({ followUps: 1 })] });
    await settle(f);
    expect(el.textContent).toContain('Observations of the ZED team on your work. Please reply to each');
    const row = el.querySelector<HTMLTableRowElement>('[data-qo-unit="ZEDMSME000001|Silver"]')!;
    expect(row.getAttribute('data-turn')).toBe('yours');
    row.querySelector<HTMLButtonElement>('[data-qo-open-unit]')!.click();
    await settle(f);
    http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ canRaise: false, canClose: false, canRespond: true, replyIds: [101], items: [obs({ followUps: 1 })] }));
    await settle(f);
    const card = el.querySelector('[data-drawer="qo-drawer"] [data-qo="101"]')!;
    expect(card.querySelector('[data-qo-reply]')!.textContent!.trim()).toBe('Reply to follow-up 1');
    expect(card.querySelector('[data-qo-state]')!.textContent!.trim()).toBe('Follow-up 1 · awaiting your reply');
  });

  it('the reply box follows the "About" chosen: the agency on its own, the assessor on its own, the others read (2026-12-22)', async () => {
    const aboutAgency = obs({ id: 101, about: 'Agency', aboutUserId: 'AG1', aboutName: 'Acme' });
    const aboutLead = obs({ id: 102 });
    const replied = obs({ id: 103, status: 'Responded', history: [...obs().history,
      { kind: 'Responded', text: 'Clearer photo.', at: '2026-11-16T12:00:00', by: 'SA1', byName: 'R Sharma' }] });
    const panel = async (roleId: number, v: Partial<QoUnitView>) => {
      role.set(roleId);
      const g = TestBed.createComponent(Host);
      await settle(g);
      http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view(v));
      await settle(g);
      const el: HTMLElement = g.nativeElement;
      const box = (id: number) => !!el.querySelector(`[data-qo="${id}"] [data-qo-reply]`);
      const wait = (id: number) => el.querySelector(`[data-qo="${id}"] [data-qo-wait]`)?.textContent?.trim();
      return { g, el, box, wait };
    };
    // The agency: the reply box on the one about it; the one about its lead assessor it reads, waiting for that assessor.
    const agency = await panel(2, { canRaise: false, canClose: false, canRespond: true, replyIds: [101], items: [aboutAgency, aboutLead] });
    expect([agency.box(101), agency.box(102)]).toEqual([true, false]);
    expect(agency.wait(102)).toBe('Waiting for the assessor to reply.');
    agency.g.destroy();
    // On its list, the status chip says "your" only when every open one is the agency's to answer.
    const list = TestBed.createComponent(QualityObservationsPage);
    await settle(list);
    http.expectOne(`${API}?days=90`).flush({ canClose: false, canRespond: true, replyIds: [101], items: [aboutAgency, aboutLead] });
    await settle(list);
    expect(list.nativeElement.textContent).toContain('Awaiting reply');
    expect(list.nativeElement.textContent).not.toContain('Awaiting your reply 2');
    list.destroy();
    // The lead assessor: the reply box on its own only.
    const assessor = await panel(3, { canRaise: false, canClose: false, canRespond: true, replyIds: [102], items: [aboutLead] });
    expect(assessor.box(102)).toBe(true);
    assessor.g.destroy();
    // The ZED team: no reply box; the trail and its hint name the assessor who replied.
    const team = await panel(7, { items: [replied] });
    expect(team.box(103)).toBe(false);
    expect(team.wait(103)).toBe('The assessor has replied. Close the observation, or send a follow-up if the reply is not enough.');
    expect(team.el.querySelector('[data-qo="103"]')!.textContent).toContain('Assessor replied');
  });

  describe("the case's assessment details (2026-12-22: the user could not open them from the list)", () => {
    const desk = { kind: 'Desktop' as const, route: '/staff/assessment/da-details/ZEDMSME000001/Silver' };
    const site = { kind: 'Site' as const, route: '/staff/assessment/sa-details/ZEDMSME000001/Silver' };
    const unit = (el: HTMLElement, key: string) => el.querySelector<HTMLTableRowElement>(`[data-qo-unit="${key}"]`)!;

    async function openList(roleId: number, cases: Record<string, unknown>, items = [obs(), obs({ id: 301, zedId: 'ZEDMSME000002', certification: 'Bronze' })]) {
      role.set(roleId);
      const f = TestBed.createComponent(QualityObservationsPage);
      const el: HTMLElement = f.nativeElement;
      await settle(f);
      http.expectOne(`${API}?days=90`).flush({ canClose: roleId === 7, canRespond: roleId === 2, units: { ZEDMSME000001: 'Acme Castings' }, items, cases });
      await settle(f);
      if (roleId === 7) {
        http.expectOne(`${API}/dashboard?days=90`).flush({ agencies: [], assessors: [], total: 2, open: 2, responded: 0, closed: 0, avgReplyHours: null, avgCloseHours: null, categories: [] });
        await settle(f);
        [...el.querySelectorAll<HTMLButtonElement>('.qo-seg button')][1].click();
        await settle(f);
      }
      return { f, el };
    }

    async function openPanel(f: { detectChanges(): void; whenStable(): Promise<unknown> }, el: HTMLElement, key: string, more: Partial<QoUnitView> = {}) {
      unit(el, key).querySelector<HTMLButtonElement>('[data-qo-open-unit]')!.click();
      await settle(f);
      const [zedId, level] = key.split('|');
      http.expectOne(`${API}/${zedId}/${level}`).flush(view({ items: [obs({ zedId, certification: level })], ...more }));
      await settle(f);
      return el.querySelector('[data-drawer="qo-drawer"]')!;
    }

    it('the Master Admin (and its operation admins): the unit opens the later part, both parts listed, also in the side panel', async () => {
      const { f, el } = await openList(7, { 'ZEDMSME000001|Silver': { flow: 'DesktopOnsite', status: 15, links: [desk, site] },
        'ZEDMSME000002|Bronze': { flow: 'Desktop', status: 3, links: [] } });
      const a = unit(el, 'ZEDMSME000001|Silver');
      const name = a.querySelector<HTMLAnchorElement>('a[data-qo-details]')!;
      expect(name.getAttribute('href')).toBe(site.route);
      expect(name.getAttribute('target')).toBe('_blank');
      expect([name.querySelector('.qo-uname')!.textContent!.trim(), name.querySelector('small')!.textContent!.trim()]).toEqual(['Acme Castings', 'ZEDMSME000001']);
      expect([...a.querySelectorAll<HTMLAnchorElement>('.qo-dlinks a')].map((l) => [l.textContent!.trim(), l.getAttribute('href')]))
        .toEqual([['Desktop details', desk.route], ['Site details', site.route]]);
      // A case the server gives no page for: the name only, no link.
      const b = unit(el, 'ZEDMSME000002|Bronze');
      expect(b.querySelector('a')).toBeNull();
      expect(b.querySelector('.qo-uname')!.textContent!.trim()).toBe('ZEDMSME000002');
      const drawer = await openPanel(f, el, 'ZEDMSME000001|Silver');
      expect([...drawer.querySelectorAll<HTMLAnchorElement>('[data-qo-details-bar] a')].map((l) => [l.textContent!.trim(), l.getAttribute('href'), l.className]))
        .toEqual([['Desktop details', desk.route, 'btn btn-primary btn-sm'], ['Site details', site.route, 'btn btn-primary btn-sm']]);
    });

    it('an agency: one part, the unit opens it with no part list', async () => {
      const { el } = await openList(2, { 'ZEDMSME000001|Silver': { flow: 'Remote', status: 9, links: [site] } }, [obs()]);
      const a = unit(el, 'ZEDMSME000001|Silver');
      expect(a.querySelector('a[data-qo-details]')!.getAttribute('href')).toBe(site.route);
      expect(a.querySelector('.qo-dlinks')).toBeNull();
    });

    it("an assessor: the details while its case is open; once completed only the observations", async () => {
      const open = await openList(3, { 'ZEDMSME000001|Silver': { flow: 'DesktopOnsite', status: 9, links: [site] },
        'ZEDMSME000002|Bronze': { flow: 'Desktop', status: 6, links: [] } });
      expect(unit(open.el, 'ZEDMSME000001|Silver').querySelector('a[data-qo-details]')!.getAttribute('href')).toBe(site.route);
      expect(unit(open.el, 'ZEDMSME000002|Bronze').querySelector('a')).toBeNull();
      const drawer = await openPanel(open.f, open.el, 'ZEDMSME000002|Bronze');
      expect(drawer.querySelector('[data-qo-details-bar]')).toBeNull();
      expect(drawer.querySelector('[data-qo="101"]')).not.toBeNull();
    });

    const people: QoUnitView['people'] = {
      flow: 'DesktopRemote',
      agency: { part: 'Agency', userId: 'AGENCY1', name: 'Quality Assurance Services of Western India Private Limited' },
      assessors: [{ part: 'Desktop', userId: 'DA1', name: 'D Verma' }, { part: 'Lead', userId: 'SA1', name: 'R Sharma' },
        { part: 'Co', userId: 'SA2', name: 'K Iyer' }, { part: 'Co', userId: 'SA3', name: null }],
    };
    const rows = (d: Element) => [...d.querySelectorAll('[data-qo-person]')].map((r) =>
      [r.getAttribute('data-qo-person'), r.querySelector('dt')!.textContent!.trim(), r.querySelector('dd')!.textContent!.replace(/\s+/g, ' ').trim()]);

    it('the side panel opens with a case card: the agency, each assessor with its part, and the details links (2026-12-22)', async () => {
      const { f, el } = await openList(7, { 'ZEDMSME000001|Silver': { flow: 'DesktopRemote', status: 9, links: [desk, site] } }, [obs()]);
      const drawer = await openPanel(f, el, 'ZEDMSME000001|Silver', { people });
      const card = drawer.querySelector('[data-qo-case]')!;
      // A remote flow's lead is the remote assessor; a person without a name shows the ID alone.
      expect(rows(card)).toEqual([
        ['Agency', 'Assessment agency', 'Quality Assurance Services of Western India Private Limited AGENCY1'],
        ['Desktop', 'Desktop assessor', 'D Verma DA1'], ['Lead', 'Remote assessor', 'R Sharma SA1'],
        ['Co', 'Co-assessor', 'K Iyer SA2'], ['Co', 'Co-assessor', 'SA3']]);
      expect(card.querySelectorAll('[data-qo-person] svg').length).toBe(5);
      // The details links sit in the same card, above the counts.
      expect([...card.querySelectorAll<HTMLAnchorElement>('[data-qo-details-bar] a')].map((l) => l.getAttribute('href'))).toEqual([desk.route, site.route]);
      expect(card.compareDocumentPosition(drawer.querySelector('[data-qo-counts]')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    it('an onsite flow names the lead assessor; an assessor of a completed case sees the people with no links', async () => {
      const { f, el } = await openList(3, { 'ZEDMSME000002|Bronze': { flow: 'Onsite', status: 16, links: [] } },
        [obs({ id: 301, zedId: 'ZEDMSME000002', certification: 'Bronze' })]);
      const drawer = await openPanel(f, el, 'ZEDMSME000002|Bronze', { canRaise: false, canClose: false,
        people: { flow: 'Onsite', agency: people!.agency, assessors: [{ part: 'Lead', userId: 'SA1', name: 'R Sharma' }] } });
      expect(rows(drawer).map((r) => r[1])).toEqual(['Assessment agency', 'Lead assessor']);
      expect(drawer.querySelector('[data-qo-details-bar]')).toBeNull();
    });

    it('no case card where the server gives no names (names hidden) and no links', async () => {
      const { f, el } = await openList(7, { 'ZEDMSME000002|Bronze': { flow: 'Desktop', status: 3, links: [] } },
        [obs({ id: 301, zedId: 'ZEDMSME000002', certification: 'Bronze' })]);
      const drawer = await openPanel(f, el, 'ZEDMSME000002|Bronze', { people: null });
      expect(drawer.querySelector('[data-qo-case]')).toBeNull();
    });

    it('a details page itself shows no details links in its side panel', async () => {
      const f = TestBed.createComponent(DrawerHost);
      await settle(f);
      http.expectOne(`${API}/ZEDMSME000001/Silver`).flush(view({ items: [obs()], people }));
      f.componentInstance.open.set(true);
      await settle(f);
      expect(f.nativeElement.querySelector('[data-drawer="qo-drawer"]')).not.toBeNull();
      expect(f.nativeElement.querySelector('[data-qo-details-bar]')).toBeNull();
      expect(f.nativeElement.querySelector('[data-qo-case]')).toBeNull();   // the case card is the list's only
    });
  });

  it('asks for nothing when the login cannot see observations (an MSME)', async () => {
    role.set(4);
    const f = TestBed.createComponent(Host);
    await settle(f);
    http.expectNone(`${API}/ZEDMSME000001/Silver`);
  });

  it('shows the Master Admin the dashboard with the ranking of agencies and assessors', async () => {
    const f = TestBed.createComponent(QualityObservationsPage);
    const el: HTMLElement = f.nativeElement;
    await settle(f);
    http.expectOne(`${API}?days=90`).flush({ items: [obs()], canClose: true });
    await settle(f);
    const standing = { kind: 'Agency', userId: 'AG1', name: 'Acme', agencyId: null, assessments: 2, total: 3, open: 1, responded: 1, closed: 1, minor: 1, major: 2,
      critical: 0, reopens: 1, avgReplyHours: 10, avgCloseHours: 72, score: 3.5, rank: 1 };
    http.expectOne(`${API}/dashboard?days=90`).flush({
      agencies: [standing], assessors: [{ ...standing, kind: 'Assessor', userId: 'SA1', name: 'R Sharma', agencyId: 'AG1' }],
      total: 3, open: 1, responded: 1, closed: 1, avgReplyHours: 10, avgCloseHours: 72, categories: [{ category: 'Conformance not justified', total: 3, major: 2 }],
    });
    await settle(f);
    expect(el.querySelector('[data-qo-tiles]')!.textContent).toContain('3 days');
    const cells = [...el.querySelectorAll('[data-qo-rank="Assessment agencies"] tbody tr td')].map((td) => td.textContent!.replace(/\s+/g, ' ').trim());
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): staff-19's eight columns; the average times on the score's tooltip.
    // 2026-12-10 (the page redesign): the minor / major / critical counts as three chips, rank 1 with its gold badge.
    expect(cells).toEqual(['1', 'Acme AG1', '2', '1', '1', '1 2 0', '1', '3.5']);
    expect(el.querySelector('[data-qo-rank="Assessment agencies"] .qo-rk')!.getAttribute('data-rank')).toBe('1');
    expect(el.querySelector('[data-qo-rank="Assessment agencies"] .qo-sev[data-sev="Critical"]')!.classList).toContain('zero');
    expect(el.querySelector('[data-qo-tiles]')!.textContent).toContain('33% of all');
    expect(el.querySelector('[data-qo-rank="Assessment agencies"] td.qo-big')!.getAttribute('title')).toBe('Avg. reply 10 h · avg. close 3 days');
    expect(el.querySelector('[data-qo-rank="Assessors"]')!.textContent).toContain('R Sharma');
    // The open count is coloured; the category is a bar with its major / critical share; the scoring rule has its card.
    expect(el.querySelector('[data-qo-rank="Assessment agencies"] .qo-open.on')!.textContent!.trim()).toBe('1');
    expect(el.querySelector<HTMLElement>('[data-qo-categories] .qo-bar-all')!.style.width).toBe('100%');
    expect(el.querySelector<HTMLElement>('[data-qo-categories] .qo-bar-major')!.style.width).toBe('66.7%');
    expect(el.querySelector('[data-qo-score]')!.textContent).toContain('minor 1, major 3, critical 5');
    expect([...el.querySelectorAll('zed-page-head button')].map((b) => b.textContent!.trim())).toEqual(['Download ranking (CSV)']);
  });

  describe('filters (2026-11-18: date range and certification level)', () => {
    const empty = { agencies: [], assessors: [], total: 0, open: 0, responded: 0, closed: 0, avgReplyHours: null, avgCloseHours: null, categories: [] };
    const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

    /** Answers the list and then the dashboard asked with the query. */
    async function answer(f: { detectChanges(): void; whenStable(): Promise<unknown> }, query: string) {
      await settle(f);
      http.expectOne(`${API}?${query}`).flush({ items: [], canClose: true });
      await settle(f);
      http.expectOne(`${API}/dashboard?${query}`).flush(empty);
      await settle(f);
    }

    async function open() {
      setAllLevels(null);
      const f = TestBed.createComponent(QualityObservationsPage);
      await answer(f, 'days=90');
      return { f, el: f.nativeElement as HTMLElement };
    }

    function pick(el: HTMLElement, id: string, change: (s: HTMLSelectElement) => void) {
      const select = el.querySelector<HTMLSelectElement>(id)!;
      change(select);
      select.dispatchEvent(new Event('change'));
    }

    function type(el: HTMLElement, id: string, value: string) {
      const input = el.querySelector<HTMLInputElement>(id)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }

    it('offers the presets, "Custom range…" and the enabled levels in one row, with no Clear All at first', async () => {
      const { el } = await open();
      const texts = (id: string) => [...el.querySelectorAll<HTMLOptionElement>(`${id} option`)].map((o) => o.textContent!.trim());
      expect(texts('#qo-days')).toEqual(['Last 30 days', 'Last 3 months', 'Last year', 'All time', 'Custom range…']);
      expect(texts('#qo-level')).toEqual(['All levels', 'Bronze', 'Silver', 'Gold', 'ZED-X']);
      expect(el.querySelector('#qo-from')).toBeNull();
      expect(el.querySelector('.qo-reset')).toBeNull();
    });

    it('"Custom range…" shows the From / To dates and sends them; To before From is refused before asking', async () => {
      const { f, el } = await open();
      pick(el, '#qo-days', (s) => (s.selectedIndex = 4));
      const today = new Date();
      const start = new Date();
      start.setDate(start.getDate() - 90);
      // From the preset's start to today.
      await answer(f, `from=${iso(start)}&to=${iso(today)}`);
      const from = el.querySelector<HTMLInputElement>('#qo-from')!;
      const to = el.querySelector<HTMLInputElement>('#qo-to')!;
      expect([from.type, to.type, to.max]).toEqual(['date', 'date', iso(today)]);
      expect(el.querySelector('.qo-reset')!.textContent!.trim()).toBe('Clear All');

      type(el, '#qo-from', '2026-11-01');
      await answer(f, `from=2026-11-01&to=${iso(today)}`);
      type(el, '#qo-to', '2026-10-15');
      await settle(f);
      http.expectNone((r) => r.url.startsWith(API));
      expect(el.querySelector('.qo-range-err')!.textContent).toContain('The To date cannot be before the From date.');
      type(el, '#qo-to', '2026-11-15');
      await answer(f, 'from=2026-11-01&to=2026-11-15');
      expect(el.querySelector('.qo-range-err')).toBeNull();
    });

    it('sends the certification level with the period, and Clear All resets everything', async () => {
      const { f, el } = await open();
      pick(el, '#qo-level', (s) => (s.value = 'Gold'));
      await answer(f, 'days=90&level=Gold');
      pick(el, '#qo-days', (s) => (s.selectedIndex = 0));
      await answer(f, 'days=30&level=Gold');

      el.querySelector<HTMLButtonElement>('.qo-reset')!.click();
      await answer(f, 'days=90');
      expect(el.querySelector<HTMLSelectElement>('#qo-level')!.value).toBe('');
      expect(el.querySelector<HTMLSelectElement>('#qo-days')!.selectedIndex).toBe(1);
      expect(el.querySelector('.qo-reset')).toBeNull();
    });
  });
});
