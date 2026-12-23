import { TestBed } from '@angular/core/testing';
import type { ReportPage } from '../report/report.api';
import { ROOM, blockHeight, dayText, daysText, openItems, parameterPages, results, rowPages, timePlan } from './milestone-layout';
import { MilestoneReport } from './milestone-report';
import type { MilestoneDetail, MilestoneParameter } from './milestone-report.api';
import { sampleDetail } from './milestone-report.sample';

const report = (number: number, detail: MilestoneDetail, more: Partial<ReportPage> = {}) => ({
  kind: 'milestone', draft: false, rejected: false, unit: { name: 'Sample Unit' }, milestone: { number, existing: 'Bronze', detail }, ...more,
}) as unknown as ReportPage;

async function show(r: ReportPage): Promise<HTMLElement> {
  const fixture = TestBed.createComponent(MilestoneReport);
  fixture.componentRef.setInput('report', r);
  fixture.componentRef.setInput('level', 'ZED Silver');
  await fixture.whenStable();
  return fixture.nativeElement;
}
const text = (e: Element | null) => (e?.textContent ?? '').replace(/\s+/g, ' ').trim();

describe('MilestoneReport', () => {
  it('starts with a cover without figures, then the disclaimer and the unit', async () => {
    const el = await show(report(1, sampleDetail(1)));
    expect([...el.querySelectorAll('.ms-sheet')].slice(0, 3).map((s) => s.id)).toEqual(['ms-cover', 'ms-disclaimer', 'ms-unit']);
    const cover = text(el.querySelector('#ms-cover'));
    for (const x of ['Milestone 1 report', 'Handholding for ZED Silver', 'Sample Unit', 'Plot 12, Sample Estate', '18.6298', '73.8478', '20 Dec 2026']) expect(cover).toContain(x);
    expect(cover).not.toContain('checkpoints');
    expect(el.querySelectorAll('#ms-disclaimer .ms-dz li').length).toBe(9);
  });

  it('shows each checkpoint with its conformance, gap, remarks and action plan, and no evidence picture', async () => {
    const el = await show(report(1, sampleDetail(1)));
    const rows = [...el.querySelector('.ms-cpc')!.querySelectorAll('.ms-rw')].map(text);
    expect(rows).toEqual(['ConformanceNo', 'Gap identified Not displayed', 'Remarks—', 'Handholding action planDisplay the policyTrain supervisors']);
    expect(text(el.querySelectorAll('.ms-cpc')[1])).toContain('No gap');
    expect(text(el.querySelector('.ms-en'))).toContain('Time needed45 days');
    expect(el.querySelectorAll('#ms-parameters .ms-cpc img').length).toBe(0);
    expect(text(el.querySelector('#ms-parameters'))).toContain('Time plan');
  });

  it('shows the progress and what is still open at a later milestone', async () => {
    const el = await show(report(2, sampleDetail(2)));
    expect(text(el.querySelector('.ms-cpc .ms-tr'))).toMatch(/^M1 No\s?›\s?M2 No$/);
    expect(text(el.querySelector('.ms-cpc .ms-st'))).toBe('Display the policyPendingTrain supervisorsCompleted');
    const open = el.querySelector('.ms-tb tbody')!;
    expect(text(open)).toContain('Display the policy');
    expect(text(open)).not.toContain('Train supervisors');
    expect(text(el.querySelector('.ms-fl'))).toContain('Milestone 2');
  });

  it('2026-12-23: Milestone 3 lists the savings with their total', async () => {
    const savings = { items: [{ key: 'cf_energy', label: 'Savings from energy', amount: 420000, figure: null }], total: 420000, monthly: 35000, turnoverShare: null, figures: [], headline: true };
    const el = await show(report(3, { ...sampleDetail(3), savings }));
    const page = [...el.querySelectorAll('.ms-sheet')].find((s) => s.id.startsWith('ms-figures') && text(s).includes('Total savings in a year'))!;
    expect(text(page)).toContain('Savings from energy');
    expect(text(page)).toContain('₹4,20,000');
    expect(text(await show(report(3, sampleDetail(3))))).not.toContain('Total savings in a year');
  });

  it('gives no next steps on a rejected report and says so on the cover', async () => {
    const el = await show(report(3, sampleDetail(3), { rejected: true }));
    expect(text(el.querySelector('#ms-cover .ms-cf'))).toContain('StatusRejected');
    expect(el.querySelector('.ms-ns')).toBeNull();
    expect(text(el.querySelector('#ms-next h2'))).toBe('Close of the milestone');
  });

  it('numbers the pages on from the cover', async () => {
    const el = await show(report(2, sampleDetail(2)));
    const sheets = [...el.querySelectorAll('.ms-sheet')];
    sheets.slice(1, -1).forEach((s, i) => expect(text(s.querySelector('.ms-ft b'))).toBe(String(i + 2)));
  });
});

describe('milestone-layout', () => {
  it('writes the days of a visit', () => {
    expect(dayText('2026-12-17')).toBe('17 Dec 2026');
    expect(dayText('last week')).toBe('last week');
    expect(daysText(['2026-12-17', '2026-12-18'])).toBe('17 and 18 Dec 2026');
  });

  it('counts the checkpoints, requirements and actions', () => {
    const r = results(sampleDetail(3), 3);
    expect(r.counts[0]).toMatchObject({ yes: 2, partial: 0, no: 1, total: 3 });
    expect(r.counts[2]).toMatchObject({ yes: 2, partial: 1, no: 0, total: 3 });
    expect([r.requirements, r.conform, r.actions, r.done]).toEqual([2, 1, 2, 1]);
    expect(timePlan(sampleDetail(1)).map((x) => x.number)).toEqual(['1.1']);
    expect(openItems(sampleDetail(2)).map((x) => x.items)).toEqual([['Display the policy']]);
  });

  it('keeps every page within its room and repeats a requirement that runs on', () => {
    const [p] = sampleDetail(3).parameters;
    const long: MilestoneParameter = {
      ...p, requirements: [{ ...p.requirements[0], checkpoints: Array.from({ length: 30 }, (_, i) => ({ ...p.requirements[0].checkpoints[0], number: `1.1.${i + 1}` })) }],
    };
    const pages = parameterPages([long, p], 3);
    expect(pages.length).toBeGreaterThan(3);
    for (const page of pages) expect(page.blocks.reduce((h, b) => h + blockHeight(b, 3), 0)).toBeLessThanOrEqual(ROOM);
    expect(pages[1].blocks[0]).toMatchObject({ kind: 'requirement', again: true });
    expect(pages.flatMap((x) => x.blocks).filter((b) => b.kind === 'checkpoint').length).toBe(33);
    // A heading never ends a page.
    for (const page of pages) expect(['checkpoint', 'end']).toContain(page.blocks[page.blocks.length - 1].kind);
  });

  it('puts rows on as many pages as they need', () => {
    expect(rowPages([1, 2, 3, 4], () => 40, 80, 100).map((x) => x.rows)).toEqual([[1, 2], [3, 4]]);
  });
});
